using System.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace BaterieZarizeni;

internal sealed record DeviceBattery(string Id, string Name, int? Percent = null, string? Status = null, bool Estimated = false)
{
    public string Value => Percent is { } percent
        ? $"{percent} %"
        : Status ?? "Bez údaje";
}

internal static class BatteryReader
{
    private const string ContainerProperty = "System.Devices.ContainerId";
    private const string AepContainerProperty = "System.Devices.Aep.ContainerId";
    private const string AddressProperty = "System.Devices.Aep.DeviceAddress";

    public static async Task<DeviceBattery[]> ReadAsync(CancellationToken cancellation)
    {
        var sources = await Task.WhenAll(
            ReadBluetoothAsync(cancellation),
            ReadSafelyAsync(() => DualSenseReader.ReadAsync(cancellation)),
            ReadSafelyAsync(() => LogitechReader.ReadAsync(cancellation)));

        return sources.SelectMany(source => source)
            .GroupBy(device => device.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(device => device.Percent is null).ThenBy(device => device.Estimated).First())
            .OrderBy(device => device.Percent is null)
            .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static async Task<DeviceBattery[]> ReadBluetoothAsync(CancellationToken cancellation)
    {
        var nodes = DeviceNode.Enumerate("BTHENUM")
            .Concat(DeviceNode.Enumerate("BTHLE"))
            .Concat(DeviceNode.Enumerate("BTHLEDEVICE"))
            .Concat(DeviceNode.Enumerate("BTHHFENUM"))
            .ToArray();

        var cached = nodes.Select(node => (node.Container, node.BatteryPercent))
            .Where(item => item.Container != Guid.Empty && item.BatteryPercent.HasValue)
            .ToLookup(item => item.Container, item => item.BatteryPercent);

        var radios = nodes.Where(node => node.Id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase)
                                       || node.Id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var classic = radios.Where(node => node.IsConnected)
            .Select(node => new DeviceBattery(ContainerId(node.Container, node.Id),
                node.Name ?? "Zařízení Bluetooth", node.BatteryPercent ?? cached[node.Container].FirstOrDefault()));

        var bluetoothLe = await ReadSafelyAsync(async () =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            var devices = await DeviceInformation.FindAllAsync(
                    BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
                    new[] { ContainerProperty, AepContainerProperty, AddressProperty },
                    DeviceInformationKind.AssociationEndpoint)
                .AsTask(timeout.Token);

            return await Task.WhenAll(devices.Select(async device =>
            {
                var address = device.Properties.TryGetValue(AddressProperty, out var value)
                    ? (value as string)?.Replace(":", "", StringComparison.Ordinal)
                    : null;
                var matchingRadio = string.IsNullOrEmpty(address) ? default : radios.FirstOrDefault(node =>
                    node.Id.Contains($"\\DEV_{address}\\", StringComparison.OrdinalIgnoreCase));
                var container = matchingRadio.Id is not null ? matchingRadio.Container : Guid.Empty;
                if (container == Guid.Empty)
                    container = ReadContainer(device);

                int? percent = cached[container].FirstOrDefault();
                if (percent is null)
                    percent = await ReadGattPercentAsync(device.Id, timeout.Token);

                return new DeviceBattery(ContainerId(container, device.Id),
                    string.IsNullOrWhiteSpace(device.Name) ? "Zařízení Bluetooth LE" : device.Name, percent);
            }));
        });

        return classic.Concat(bluetoothLe).ToArray();
    }

    private static async Task<int?> ReadGattPercentAsync(string deviceId, CancellationToken cancellation)
    {
        try
        {
            using var device = await BluetoothLEDevice.FromIdAsync(deviceId).AsTask(cancellation);
            if (device is null || device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return null;

            var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery)
                .AsTask(cancellation);
            int? best = null;
            try
            {
                foreach (var service in services.Services)
                {
                    var characteristics = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel)
                        .AsTask(cancellation);
                    foreach (var characteristic in characteristics.Characteristics)
                    {
                        var result = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(cancellation);
                        if (result.Status != GattCommunicationStatus.Success || result.Value.Length != 1)
                            continue;

                        using var data = DataReader.FromBuffer(result.Value);
                        var percent = data.ReadByte();
                        if (percent <= 100)
                            best = Math.Min(best ?? percent, percent);
                    }
                }
            }
            finally
            {
                foreach (var service in services.Services)
                    service.Dispose();
            }

            return best;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
            return null;
        }
    }

    internal static Guid ReadContainer(DeviceInformation device)
    {
        foreach (var key in new[] { ContainerProperty, AepContainerProperty })
        {
            if (device.Properties.TryGetValue(key, out var value) && value is Guid guid && guid != Guid.Empty)
                return guid;
        }

        return Guid.Empty;
    }

    internal static string ContainerId(Guid container, string fallback) =>
        container == Guid.Empty ? fallback : container.ToString("D");

    private static async Task<DeviceBattery[]> ReadSafelyAsync(Func<Task<DeviceBattery[]>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
            return [];
        }
    }
}

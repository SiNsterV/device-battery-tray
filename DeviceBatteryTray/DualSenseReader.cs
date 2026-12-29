using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;

namespace DeviceBatteryTray;

internal static class DualSenseReader
{
    private const ushort SonyVendorId = 0x054C;
    private const byte FirmwareFeatureReport = 0x20;
    private const string BluetoothHidService = "{00001124-0000-1000-8000-00805f9b34fb}";
    private static readonly (ushort Product, string Name)[] Models =
        [(0x0CE6, "DualSense Wireless Controller"), (0x0DF2, "DualSense Edge Wireless Controller")];

    public static async Task<bool> EnableBluetoothReportsAsync(CancellationToken cancellation)
    {
        var enabled = false;
        foreach (var (product, _) in Models)
        {
            var devices = await FindControllersAsync(product, cancellation);
            foreach (var device in devices.Where(device =>
                         device.Id.Contains(BluetoothHidService, StringComparison.OrdinalIgnoreCase)))
            {
                cancellation.ThrowIfCancellationRequested();
                using var handle = HidAccess.Open(device.Id);
                if (handle.IsInvalid)
                    continue;

                var (_, _, featureLength) = HidAccess.ReportLengths(handle);
                if (featureLength == 0)
                    continue;

                // Requesting the firmware report also enables extended Bluetooth input until power-off.
                var report = new byte[featureLength];
                report[0] = FirmwareFeatureReport;
                enabled |= HidAccess.HidD_GetFeature(handle, report, featureLength);
            }
        }

        return enabled;
    }

    public static async Task<DeviceBattery[]> ReadAsync(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        var readings = new List<DeviceBattery>();
        foreach (var (product, name) in Models)
        {
            var devices = await FindControllersAsync(product, timeout.Token);
            readings.AddRange(await Task.WhenAll(devices.Select(device => ReadControllerAsync(device, name, timeout.Token))));
        }

        return readings.ToArray();
    }

    private static Task<DeviceInformationCollection> FindControllersAsync(ushort product, CancellationToken cancellation) =>
        DeviceInformation.FindAllAsync(HidDevice.GetDeviceSelector(1, 5, SonyVendorId, product),
            new[] { "System.Devices.ContainerId" }).AsTask(cancellation);

    private static async Task<DeviceBattery> ReadControllerAsync(
        DeviceInformation device, string name, CancellationToken cancellation)
    {
        var id = BatteryReader.ContainerId(BatteryReader.ReadContainer(device), device.Id);
        var unavailable = new DeviceBattery(id, name);
        // Share the input handle with games and other controller software.
        using var handle = HidAccess.Open(device.Id);
        if (handle.IsInvalid)
            return unavailable;

        try
        {
            var (inputLength, _, _) = HidAccess.ReportLengths(handle);
            if (inputLength < 64)
                return unavailable;

            using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1, isAsync: true);
            var report = new byte[inputLength];
            var length = await stream.ReadAsync(report, cancellation);
            // Windows pads simple Bluetooth reports to 78 bytes even though they have no battery byte.
            var offset = report[0] switch
            {
                0x01 when length == 64 => 53,
                0x31 when length >= 78 => 54,
                _ => -1,
            };
            if (offset < 0)
                return unavailable;

            var chargeState = report[offset] >> 4;
            var level = report[offset] & 15;
            if (chargeState == 2 || (chargeState <= 1 && level == 10))
                return new DeviceBattery(id, name, 100);
            if (chargeState > 1 || level > 9)
                return unavailable;

            // The controller reports ten-point ranges. Display their midpoint as an estimate.
            return new DeviceBattery(id, name, level * 10 + 5, Estimated: true);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return unavailable;
        }
    }
}

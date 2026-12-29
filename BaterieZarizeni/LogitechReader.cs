using System.Text;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;

namespace BaterieZarizeni;

internal static class LogitechReader
{
    private const byte LongReportId = 0x11;
    private const byte SoftwareId = 0x0C;
    private static readonly byte[] DeviceAddresses = [1, 2, 3, 4, 5, 6, 0xFF];

    public static async Task<DeviceBattery[]> ReadAsync(CancellationToken cancellation)
    {
        var selector = HidDevice.GetDeviceSelector(0xFF00, 2);
        var interfaces = await DeviceInformation.FindAllAsync(selector, new[] { "System.Devices.ContainerId" })
            .AsTask(cancellation);
        var readings = await Task.WhenAll(interfaces
            .Where(item => item.Id.Contains("VID_046D&", StringComparison.OrdinalIgnoreCase))
            .Select(item => ReadInterfaceAsync(item, cancellation)));
        return readings.SelectMany(group => group).ToArray();
    }

    private static async Task<DeviceBattery[]> ReadInterfaceAsync(DeviceInformation device, CancellationToken cancellation)
    {
        using var handle = HidAccess.Open(device.Id, write: true);
        if (handle.IsInvalid)
            return [];

        var (inputLength, outputLength, _) = HidAccess.ReportLengths(handle);
        if (inputLength < 20 || outputLength < 20)
            return [];

        using var stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 1, isAsync: true);
        var readings = new List<DeviceBattery>();
        foreach (var address in DeviceAddresses)
        {
            byte? unified = await FindFeatureAsync(address, 0x1004);
            int? percent = null;
            string? status = null;
            if (unified is { } feature)
            {
                var capabilities = await QueryAsync(address, feature, 0);
                var battery = await QueryAsync(address, feature, 1);
                if (capabilities is not null && battery is not null)
                {
                    if ((capabilities[5] & 2) != 0 && battery[4] <= 100)
                        percent = battery[4];
                    else
                        status = battery[5] switch
                        {
                            1 => "Kritická",
                            2 => "Nízká",
                            4 => "Dobrá",
                            8 => "Plná",
                            _ => null,
                        };
                }
            }
            else if (await FindFeatureAsync(address, 0x1000) is { } legacy)
            {
                var battery = await QueryAsync(address, legacy, 0);
                if (battery is not null && battery[4] <= 100)
                    percent = battery[4];
            }

            if (percent is null && status is null)
                continue;

            var id = BatteryReader.ContainerId(BatteryReader.ReadContainer(device), device.Id);
            var name = await ReadNameAsync(address) ?? (address == 0xFF ? "Logitech" : $"Logitech · zařízení {address}");
            readings.Add(new DeviceBattery($"{id}/{address}", name, percent, status));
        }

        return readings.ToArray();

        async Task<byte?> FindFeatureAsync(byte address, int feature)
        {
            var reply = await QueryAsync(address, 0, 0, [(byte)(feature >> 8), (byte)feature]);
            return reply is not null && reply[4] != 0 ? reply[4] : null;
        }

        async Task<string?> ReadNameAsync(byte address)
        {
            if (await FindFeatureAsync(address, 5) is not { } feature)
                return null;

            var length = (await QueryAsync(address, feature, 0))?[4] ?? 0;
            if (length is 0 or > 96)
                return null;

            var name = new byte[length];
            for (var index = 0; index < length;)
            {
                var chunk = await QueryAsync(address, feature, 1, [(byte)index]);
                if (chunk is null)
                    return null;

                var count = Math.Min(16, length - index);
                chunk.AsSpan(4, count).CopyTo(name.AsSpan(index));
                index += count;
            }

            var decoded = Encoding.UTF8.GetString(name).Trim('\0', ' ');
            return decoded.Length > 0 ? decoded : null;
        }

        async Task<byte[]?> QueryAsync(byte address, byte feature, byte function, byte[]? parameters = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(225));
            var command = (byte)((function << 4) | SoftwareId);
            var request = new byte[outputLength];
            request[0] = LongReportId;
            request[1] = address;
            request[2] = feature;
            request[3] = command;
            parameters?.CopyTo(request, 4);

            try
            {
                await stream.WriteAsync(request, timeout.Token);
                var reply = new byte[inputLength];
                int length;
                while ((length = await stream.ReadAsync(reply, timeout.Token)) > 0)
                {
                    if (length < 7 || reply[1] != address)
                        continue;
                    if (reply[2] is 0x8F or 0xFF && reply[3] == feature && reply[4] == command)
                        return null;
                    if (reply[0] == LongReportId && length >= 20 && reply[2] == feature && reply[3] == command)
                        return reply;
                }
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException)
            {
                cancellation.ThrowIfCancellationRequested();
            }
            return null;
        }
    }
}

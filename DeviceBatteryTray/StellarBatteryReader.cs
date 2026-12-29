using System.Diagnostics;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace DeviceBatteryTray;

internal static class StellarBatteryReader
{
    public const string DeviceName = "Niceboy Stellar";
    private static readonly Guid HandsFreeUuid = new("0000111e-0000-1000-8000-00805f9b34fb");

    public static async Task<DeviceBattery?> ReadAsync(DeviceBattery target, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        var token = timeout.Token;
        try
        {
            var endpoints = await DeviceInformation.FindAllAsync(
                    BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
                    new[] { "System.Devices.Aep.DeviceAddress" },
                    DeviceInformationKind.AssociationEndpoint)
                .AsTask(token);
            var nodes = DeviceNode.Enumerate("BTHENUM").ToArray();
            var node = nodes.FirstOrDefault(candidate =>
                candidate.Id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) &&
                candidate.IsConnected && BatteryReader.ContainerId(candidate.Container, candidate.Id) == target.Id);
            if (node.Id is null)
                return null;

            // Leave the control channel to Windows when its hands-free driver is installed.
            if (nodes.Any(candidate => candidate.Id.StartsWith($@"BTHENUM\{HandsFreeUuid:B}",
                        StringComparison.OrdinalIgnoreCase) && candidate.Container == node.Container))
                return null;

            var address = node.Id.Split('\\')[1]["DEV_".Length..];
            var endpoint = endpoints.FirstOrDefault(device =>
                device.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out var value) &&
                string.Equals((value as string)?.Replace(":", "", StringComparison.Ordinal), address,
                    StringComparison.OrdinalIgnoreCase));
            if (endpoint is null)
                return null;

            using var headset = await BluetoothDevice.FromIdAsync(endpoint.Id).AsTask(token);
            if (headset is null || headset.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return null;

            var services = await headset.GetRfcommServicesForIdAsync(
                    RfcommServiceId.FromUuid(HandsFreeUuid), BluetoothCacheMode.Cached)
                .AsTask(token);
            try
            {
                var service = services.Services.FirstOrDefault();
                if (service is null)
                    return null;

                using var socket = new StreamSocket();
                // Open the HFP control channel for indicators. Audio links use a separate connection.
                await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName,
                    SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(token);

                using var reader = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
                using var writer = new DataWriter(socket.OutputStream);
                var line = new StringBuilder();
                var commands = 0;
                while (commands < 40 && await reader.LoadAsync(128).AsTask(token) > 0)
                {
                    while (reader.UnconsumedBufferLength > 0)
                    {
                        var next = (char)reader.ReadByte();
                        if (next is not ('\r' or '\n'))
                        {
                            if (line.Length >= 256)
                                return null;
                            line.Append(next);
                            continue;
                        }

                        if (line.Length == 0)
                            continue;

                        var command = line.ToString();
                        line.Clear();
                        commands++;
                        writer.WriteString($"\r\n{Reply(command)}\r\n");
                        await writer.StoreAsync().AsTask(token);

                        if (ReadIndicator(command) is { } reading)
                            return target with { Percent = reading.Percent, Estimated = reading.Estimated };
                    }
                }
            }
            finally
            {
                foreach (var service in services.Services)
                    service.Dispose();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
        }

        return null;
    }

    private static string Reply(string command) => command switch
    {
        "AT+CIND=?" => "+CIND: (\"service\",(0,1)),(\"call\",(0,1)),(\"callsetup\",(0-3)),"
            + "(\"callheld\",(0-2)),(\"signal\",(0-5)),(\"roam\",(0,1)),(\"battchg\",(0-5))\r\n\r\nOK",
        "AT+CIND?" => "+CIND: 0,0,0,0,0,0,5\r\n\r\nOK",
        "AT+BIND=?" => "+BIND: (2)\r\n\r\nOK",
        "AT+BIND?" => "+BIND: 2,1\r\n\r\nOK",
        "AT+APLSIRI?" => "OK",
        _ => command.Split('=')[0] switch
        {
            "AT+BRSF" => "+BRSF: 1024\r\n\r\nOK",
            "AT+XAPL" => "+XAPL=iPhone,2\r\n\r\nOK",
            "AT+CMER" or "AT+BIND" or "AT+VGS" or "AT+VGM" or "AT+CMEE" or "AT+CLIP"
                or "AT+CCWA" or "AT+BAC" or "AT+BIEV" or "AT+IPHONEACCEV" => "OK",
            _ => "ERROR",
        },
    };

    private static (int Percent, bool Estimated)? ReadIndicator(string command)
    {
        const string standard = "AT+BIEV=";
        const string accessory = "AT+IPHONEACCEV=";
        if (command.StartsWith(standard, StringComparison.Ordinal))
        {
            var parts = command[standard.Length..].Split(',', StringSplitOptions.TrimEntries);
            if (parts is ["2", var percent] && int.TryParse(percent, out var value) && value is >= 0 and <= 100)
                return (value, false);
        }

        if (command.StartsWith(accessory, StringComparison.Ordinal))
        {
            var parts = command[accessory.Length..].Split(',', StringSplitOptions.TrimEntries);
            if (int.TryParse(parts[0], out var count) && count == (parts.Length - 1) / 2 && parts.Length % 2 == 1)
            {
                for (var index = 1; index < parts.Length; index += 2)
                {
                    if (parts[index] == "1" && int.TryParse(parts[index + 1], out var level) && level is >= 0 and <= 9)
                        return ((level + 1) * 10, true);
                }
            }
        }

        return null;
    }
}

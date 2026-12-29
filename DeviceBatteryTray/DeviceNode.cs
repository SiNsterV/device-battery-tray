using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace DeviceBatteryTray;

internal readonly record struct DeviceNode(string Id, uint Handle)
{
    private const uint Success = 0, BufferSmall = 0x1A;
    private const uint PresentByEnumerator = 0x101;
    private static readonly PropertyKey NameKey = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
    private static readonly PropertyKey DescriptionKey = new("A45C254E-DF1C-4EFD-8020-67D146A850E0", 2);
    private static readonly PropertyKey ContainerKey = new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2);
    private static readonly PropertyKey ConnectedKey = new("83DA6326-97A6-4088-9453-A1923F573B29", 15);
    private static readonly PropertyKey BatteryKey = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);

    public string? Name => GetString(NameKey) ?? GetString(DescriptionKey);
    public Guid Container => GetProperty(ContainerKey, out var type) is { Length: 16 } bytes && type == 13
        ? new Guid(bytes)
        : Guid.Empty;
    public bool IsConnected => GetProperty(ConnectedKey, out var type) is [var value] && type == 17 && value != 0;

    public int? BatteryPercent
    {
        get
        {
            var bytes = GetProperty(BatteryKey, out var type);
            return (type, bytes) switch
            {
                (3, [var value]) when value <= 100 => value,
                (6 or 7, { Length: 4 }) when BinaryPrimitives.ReadUInt32LittleEndian(bytes) is <= 100 and var percent
                    => (int)percent,
                _ => null,
            };
        }
    }

    public static IEnumerable<DeviceNode> Enumerate(string enumerator)
    {
        // A device can arrive between the size query and the list query.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetIdListSize(out var length, enumerator, PresentByEnumerator) != Success || length <= 1)
                yield break;

            var buffer = new char[length];
            var result = GetIdList(enumerator, buffer, length, PresentByEnumerator);
            if (result == BufferSmall)
                continue;
            if (result != Success)
                yield break;

            foreach (var id in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Locate(out var handle, id, 0) == Success)
                    yield return new DeviceNode(id, handle);
            }

            yield break;
        }
    }

    private string? GetString(PropertyKey key) => GetProperty(key, out var type) is { } bytes && type == 18
        ? Encoding.Unicode.GetString(bytes).TrimEnd('\0')
        : null;

    private byte[]? GetProperty(PropertyKey key, out uint type)
    {
        var buffer = new byte[512];
        var length = (uint)buffer.Length;
        var result = GetDevNodeProperty(Handle, in key, out type, buffer, ref length, 0);
        if (result == BufferSmall)
        {
            buffer = new byte[length];
            result = GetDevNodeProperty(Handle, in key, out type, buffer, ref length, 0);
        }

        return result == Success ? buffer[..(int)length] : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(string format, uint id)
    {
        public readonly Guid Format = new(format);
        public readonly uint Id = id;
    }

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_List_SizeW", CharSet = CharSet.Unicode)]
    private static extern uint GetIdListSize(out int length, string filter, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_ID_ListW", CharSet = CharSet.Unicode)]
    private static extern uint GetIdList(string filter, [Out] char[] list, int length, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
    private static extern uint Locate(out uint node, string id, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern uint GetDevNodeProperty(
        uint node, in PropertyKey key, out uint type, [Out] byte[] value, ref uint length, uint flags);
}

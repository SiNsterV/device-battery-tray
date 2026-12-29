using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DeviceBatteryTray;

internal static class HidAccess
{
    public static SafeFileHandle Open(string path, bool write = false) =>
        CreateFile(path, write ? 0xC0000000 : 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);

    public static (int Input, int Output, int Feature) ReportLengths(SafeFileHandle handle)
    {
        if (!HidD_GetPreparsedData(handle, out var data))
            return default;

        try
        {
            return HidP_GetCaps(data, out var caps) == 0x00110000
                ? (caps.Input, caps.Output, caps.Feature)
                : default;
        }
        finally
        {
            HidD_FreePreparsedData(data);
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct Capabilities
    {
        [FieldOffset(4)] public ushort Input;
        [FieldOffset(6)] public ushort Output;
        [FieldOffset(8)] public ushort Feature;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(
        string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr data);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr data, out Capabilities caps);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] report, int reportLength);
}

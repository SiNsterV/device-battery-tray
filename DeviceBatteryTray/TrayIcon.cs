using System.Runtime.InteropServices;

namespace DeviceBatteryTray;

internal sealed class TrayIcon : NativeWindow, IDisposable
{
    private const int CallbackMessage = 0x8001;
    private const uint Add = 0, Delete = 2, SetFocus = 3, SetVersion = 4;
    private const uint MessageFlag = 1, IconFlag = 2, TipFlag = 4;
    private const int PopupOpen = 0x406, Select = 0x400, KeySelect = 0x401, ContextMenu = 0x007B;
    private const int IconId = 1;
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Icon icon;

    public event Action<Point, bool>? ShowRequested;
    public event Action<Point>? MenuRequested;

    public TrayIcon(Icon icon)
    {
        this.icon = icon;
        CreateHandle(new CreateParams { Caption = "Device Battery Tray" });
        Register();
    }

    private void Register()
    {
        var data = CreateData();
        data.Flags = MessageFlag | IconFlag | TipFlag;
        data.Callback = CallbackMessage;
        data.Icon = icon.Handle;
        data.Tip = "Device Battery Tray";
        if (!ShellNotifyIcon(Add, ref data))
            return;

        data.Version = 4;
        ShellNotifyIcon(SetVersion, ref data);
    }

    public Rectangle Bounds
    {
        get
        {
            var identifier = new IconIdentifier
            {
                Size = Marshal.SizeOf<IconIdentifier>(),
                Window = Handle,
                Id = IconId,
            };
            return ShellNotifyIconGetRect(ref identifier, out var rect) == 0
                ? Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom)
                : Rectangle.Empty;
        }
    }

    public void ReturnFocus()
    {
        var data = CreateData();
        ShellNotifyIcon(SetFocus, ref data);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == TaskbarCreated)
            Register();
        else if (message.Msg == CallbackMessage)
        {
            var code = unchecked((int)message.LParam.ToInt64()) & 0xFFFF;
            var packed = unchecked((int)message.WParam.ToInt64());
            var point = new Point(unchecked((short)packed), unchecked((short)(packed >> 16)));
            if (code is PopupOpen or Select or KeySelect)
                ShowRequested?.Invoke(point, code == KeySelect);
            else if (code == ContextMenu)
                MenuRequested?.Invoke(point);
        }

        base.WndProc(ref message);
    }

    private IconData CreateData() => new()
    {
        Size = Marshal.SizeOf<IconData>(),
        Window = Handle,
        Id = IconId,
    };

    public void Dispose()
    {
        if (Handle == IntPtr.Zero)
            return;

        var data = CreateData();
        ShellNotifyIcon(Delete, ref data);
        DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint Callback;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid GuidItem;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconIdentifier
    {
        public int Size;
        public IntPtr Window;
        public uint Id;
        public Guid GuidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint operation, ref IconData data);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
    private static extern int ShellNotifyIconGetRect(ref IconIdentifier identifier, out Rect rect);

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr icon);
}

namespace DeviceBatteryTray;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Share the instance lock with the original release.
        using var mutex = new Mutex(true, @"Local\BaterieZarizeni", out var firstInstance);
        if (!firstInstance)
            return;

        ApplicationConfiguration.Initialize();
        using var tray = new BatteryTray();
        Application.Run(tray);
    }
}

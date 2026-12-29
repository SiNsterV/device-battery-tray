using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace DeviceBatteryTray;

internal sealed class BatteryTray : ApplicationContext
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 30_000 };
    private readonly System.Windows.Forms.Timer hideTimer = new() { Interval = 120 };
    private readonly ContextMenuStrip menu = new();
    private readonly ToolStripMenuItem dualSenseMenu = new("Read DualSense battery over Bluetooth…");
    private readonly Icon icon = CreateBatteryIcon();
    private readonly BatteryPopup popup = new();
    private readonly TrayIcon tray;
    private DeviceBattery[] devices = [];
    private DeviceBattery? stellarReading;
    private string? stellarId;
    private long stellarCheckedAt;
    private Task? refresh;
    private bool loaded;
    private bool checkStellar;
    private bool failed;
    private bool disposed;
    private Point anchor;
    private Rectangle iconBounds;
    private long hideAt;
    private long lastRefresh;

    public BatteryTray()
    {
        System.Threading.SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        tray = new TrayIcon(icon);
        tray.ShowRequested += ShowPopup;
        tray.MenuRequested += ShowMenu;
        menu.Items.Add("Refresh", null, (_, _) => _ = RefreshAsync(checkHeadphones: true, force: true));
        dualSenseMenu.Click += (_, _) => _ = EnableDualSenseAsync();
        menu.Items.Add(dualSenseMenu);
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        menu.Closed += (_, _) => tray.ReturnFocus();
        refreshTimer.Tick += (_, _) => _ = RefreshAsync();
        hideTimer.Tick += (_, _) => CheckPointer();
        refreshTimer.Start();
        _ = RefreshAsync();
    }

    private Task RefreshAsync(bool checkHeadphones = false, bool force = false)
    {
        if (disposed || lifetime.IsCancellationRequested)
            return Task.CompletedTask;

        checkStellar |= checkHeadphones;
        if (force)
            stellarCheckedAt = 0;

        return refresh is { IsCompleted: false } ? refresh : refresh = RefreshCoreAsync();
    }

    private bool ShouldCheckStellar => stellarId is not null
        && (stellarCheckedAt == 0 || Environment.TickCount64 - stellarCheckedAt >= 60_000);

    private async Task RefreshCoreAsync()
    {
        var cancellation = lifetime.Token;
        try
        {
            var readings = await Task.Run(() => BatteryReader.ReadAsync(cancellation), cancellation);
            if (cancellation.IsCancellationRequested)
                return;

            var stellar = readings.FirstOrDefault(device => device.Percent is null &&
                device.Name.Equals(StellarBatteryReader.DeviceName, StringComparison.OrdinalIgnoreCase));
            if (stellar?.Id != stellarId)
            {
                stellarId = stellar?.Id;
                stellarReading = null;
                stellarCheckedAt = 0;
            }

            bool readStellar = checkStellar || popup.Visible;
            checkStellar = false;
            PublishReadings(readings);
            if (readStellar && stellar is not null && ShouldCheckStellar)
            {
                stellarCheckedAt = Environment.TickCount64;
                stellarReading = await Task.Run(() => StellarBatteryReader.ReadAsync(stellar, cancellation), cancellation);
                if (!cancellation.IsCancellationRequested)
                    PublishReadings(readings);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
            if (cancellation.IsCancellationRequested)
                return;

            devices = [];
            loaded = true;
            failed = true;
            if (popup.Visible)
                UpdatePopup();
        }
        finally
        {
            lastRefresh = Environment.TickCount64;
        }
    }

    private void PublishReadings(DeviceBattery[] readings)
    {
        if (stellarReading is { } battery)
            readings = readings.Select(device => device.Id == battery.Id ? battery : device)
                .OrderBy(device => device.Percent is null)
                .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();

        var changed = !loaded || failed || !devices.SequenceEqual(readings);
        devices = readings;
        loaded = true;
        failed = false;
        if (changed && popup.Visible)
            UpdatePopup();
    }

    private async Task EnableDualSenseAsync()
    {
        const string title = "DualSense Battery";
        var enable = new TaskDialogButton("Enable");
        var cancel = new TaskDialogButton("Cancel");
        var confirmation = new TaskDialogPage
        {
            Caption = title,
            Heading = "Enable enhanced Bluetooth reports?",
            Text = "Some games that use DirectInput may stop recognizing the controller. "
                + "Turning the controller off and back on restores its standard reporting mode.",
            Buttons = { enable, cancel },
            DefaultButton = cancel,
            AllowCancel = true,
        };
        if (TaskDialog.ShowDialog(confirmation) != enable)
            return;

        var cancellation = lifetime.Token;
        dualSenseMenu.Enabled = false;
        try
        {
            var enabled = await Task.Run(() => DualSenseReader.EnableBluetoothReportsAsync(cancellation), cancellation);
            if (cancellation.IsCancellationRequested)
                return;

            if (!enabled)
            {
                MessageBox.Show("Could not enable enhanced Bluetooth reports on a connected DualSense controller.", title);
                return;
            }

            if (refresh is { IsCompleted: false } current)
                await current;
            await RefreshAsync();
            if (!cancellation.IsCancellationRequested)
                ShowPopup(Cursor.Position, keyboard: true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
            if (!cancellation.IsCancellationRequested)
                MessageBox.Show("Could not read the controller's battery level.", title);
        }
        finally
        {
            if (!cancellation.IsCancellationRequested)
                dualSenseMenu.Enabled = true;
        }
    }

    private void ShowPopup(Point point, bool keyboard)
    {
        if (menu.Visible)
            return;

        iconBounds = tray.Bounds;
        anchor = point;
        if (iconBounds.IsEmpty && !keyboard)
        {
            anchor = Cursor.Position;
            iconBounds = new Rectangle(anchor.X - 12, anchor.Y - 12, 24, 24);
        }

        UpdatePopup();
        popup.Open();

        hideAt = Environment.TickCount64 + (keyboard ? 10_000 : 750);
        hideTimer.Start();
        if (!loaded || ShouldCheckStellar || Environment.TickCount64 - lastRefresh > 12_000)
            _ = RefreshAsync(checkHeadphones: true);
    }

    private void UpdatePopup()
    {
        var message = !loaded ? "Checking battery levels…"
            : failed ? "Could not read battery levels."
            : "No supported devices connected.";
        popup.ShowReadings(devices, message, iconBounds, anchor);
    }

    private void CheckPointer()
    {
        var position = Cursor.Position;
        if (iconBounds.Contains(position) || popup.Bounds.Contains(position))
            hideAt = Math.Max(hideAt, Environment.TickCount64 + 300);
        else if (Environment.TickCount64 >= hideAt)
            HidePopup();
    }

    private void HidePopup(bool animate = true)
    {
        hideTimer.Stop();
        popup.Dismiss(animate);
    }

    private void ShowMenu(Point point)
    {
        HidePopup(animate: false);
        TrayIcon.SetForegroundWindow(tray.Handle);
        menu.Show(point);
    }

    private static Icon CreateBatteryIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var outline = new Pen(Color.White, 2.5f);
        using var body = new SolidBrush(Color.FromArgb(25, 45, 50));
        using var charge = new SolidBrush(Color.FromArgb(112, 235, 185));
        g.FillRectangle(outline.Brush, 26, 12, 4, 8);
        g.FillRectangle(body, 3, 8, 24, 16);
        g.DrawRectangle(outline, 3, 8, 24, 16);
        g.FillRectangle(charge, 7, 12, 14, 8);
        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            TrayIcon.DestroyIcon(handle);
        }
    }

    protected override void ExitThreadCore()
    {
        lifetime.Cancel();
        refreshTimer.Stop();
        HidePopup(animate: false);
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !disposed)
        {
            disposed = true;
            lifetime.Cancel();
            menu.Dispose();
            tray.Dispose();
            popup.Dispose();
            refreshTimer.Dispose();
            hideTimer.Dispose();
            icon.Dispose();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}

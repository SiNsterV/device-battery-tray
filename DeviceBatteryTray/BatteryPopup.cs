using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace DeviceBatteryTray;

internal sealed class BatteryPopup : Form
{
    private const double OpenDuration = 170;
    private const double CloseDuration = 115;
    private const double ChargeDuration = 240;
    private readonly UISettings uiSettings = new();
    private readonly System.Windows.Forms.Timer animationTimer = new() { Interval = 15 };
    private readonly Dictionary<string, ChargeBar> chargeBars = new(StringComparer.OrdinalIgnoreCase);
    private readonly Panel list = new() { AutoScroll = true };
    private readonly Font titleFont = new("Segoe UI", 13, FontStyle.Bold);
    private readonly Font bodyFont = new("Segoe UI", 9.5f);
    private readonly Font valueFont = new("Segoe UI", 9.5f, FontStyle.Bold);
    private readonly Label title;
    private DeviceBattery[] devices = [];
    private string emptyText = "";
    private Rectangle icon;
    private Point anchor;
    private Rectangle restingBounds;
    private int travel;
    private bool motionEnabled;
    private double reveal = 1;
    private double revealFrom = 1;
    private double revealTo = 1;
    private long revealStarted;
    private long chargeStarted;

    public BatteryPopup()
    {
        Text = "Device Battery Tray";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        title = new Label { Text = Text, Font = titleFont, TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(list);
        Controls.Add(title);
        animationTimer.Tick += (_, _) => RenderAnimations();
        DpiChanged += (_, args) =>
        {
            args.Cancel = true;
            Arrange(args.DeviceDpiNew);
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            parameters.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs args)
    {
        base.OnHandleCreated(args);
        var roundSmall = 3;
        DwmSetWindowAttribute(Handle, 33, ref roundSmall, sizeof(int));
    }

    public void ShowReadings(DeviceBattery[] readings, string message, Rectangle iconBounds, Point pointer)
    {
        motionEnabled = !SystemInformation.HighContrast && uiSettings.AnimationsEnabled;
        devices = readings;
        emptyText = message;
        icon = iconBounds.IsEmpty ? new Rectangle(pointer, Size.Empty) : iconBounds;
        anchor = iconBounds.IsEmpty ? pointer : new Point(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2);
        Arrange(DeviceDpi);
    }

    public void Open()
    {
        if (!motionEnabled)
        {
            revealStarted = 0;
            reveal = revealTo = 1;
            RenderReveal();
            Show();
            return;
        }

        if (!Visible)
        {
            reveal = 0;
            StartReveal(1);
            RenderReveal();
            Show();
            StartChargeAnimation(fromEmpty: true);
        }
        else if (revealTo == 0)
        {
            StartReveal(1);
        }
    }

    public void Dismiss(bool animate)
    {
        if (!Visible)
            return;

        if (!animate || !motionEnabled || reveal <= 0)
        {
            FinishDismissal();
            return;
        }

        if (revealTo != 0)
            StartReveal(0);
    }

    private void StartReveal(double target)
    {
        revealFrom = reveal;
        revealTo = target;
        revealStarted = Stopwatch.GetTimestamp();
        animationTimer.Start();
    }

    private void StartChargeAnimation(bool fromEmpty)
    {
        foreach (var bar in chargeBars.Values)
        {
            bar.Start = fromEmpty ? 0 : bar.Progress;
            bar.Progress = bar.Start;
        }

        if (chargeBars.Values.Any(bar => bar.Start != bar.Target))
        {
            chargeStarted = Stopwatch.GetTimestamp();
            animationTimer.Start();
        }
        else
        {
            chargeStarted = 0;
        }
    }

    private void RenderAnimations()
    {
        var now = Stopwatch.GetTimestamp();
        if (revealStarted != 0)
        {
            double duration = revealTo == 1 ? OpenDuration : CloseDuration;
            var time = Math.Clamp(Stopwatch.GetElapsedTime(revealStarted, now).TotalMilliseconds / duration, 0, 1);
            var eased = revealTo == 1 ? EaseOut(time) : time * time;
            reveal = revealFrom + (revealTo - revealFrom) * eased;
            RenderReveal();
            if (time == 1)
            {
                revealStarted = 0;
                if (revealTo == 0)
                {
                    FinishDismissal();
                    return;
                }
            }
        }

        if (chargeStarted != 0)
        {
            var elapsed = Stopwatch.GetElapsedTime(chargeStarted, now).TotalMilliseconds;
            var index = 0;
            var running = false;
            foreach (var bar in chargeBars.Values)
            {
                if (bar.Start == bar.Target)
                    continue;

                var delay = Math.Min(index++, 5) * 12;
                var time = Math.Clamp((elapsed - delay) / ChargeDuration, 0, 1);
                bar.Progress = bar.Start + (bar.Target - bar.Start) * EaseOut(time);
                running |= time < 1;
            }

            if (!running)
                chargeStarted = 0;
        }

        if (revealStarted == 0 && chargeStarted == 0)
            animationTimer.Stop();
    }

    private void RenderReveal()
    {
        if (!motionEnabled)
            Opacity = 1;
        else
            Opacity = Math.Clamp(reveal, 0, 1);

        var bounds = restingBounds;
        bounds.Offset(0, motionEnabled ? (int)Math.Round((1 - reveal) * travel) : 0);
        Bounds = bounds;
    }

    private void FinishDismissal()
    {
        animationTimer.Stop();
        revealStarted = chargeStarted = 0;
        Hide();
    }

    private static double EaseOut(double progress)
    {
        var remaining = 1 - progress;
        return 1 - remaining * remaining * remaining;
    }

    private void Arrange(int dpi)
    {
        int Scale(int value) => (int)Math.Round(value * dpi / 96d);
        var highContrast = SystemInformation.HighContrast;
        var dark = !highContrast && Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 1) is 0;
        var background = highContrast ? SystemColors.Window : dark ? Color.FromArgb(33, 37, 39) : Color.FromArgb(250, 252, 251);
        var foreground = highContrast ? SystemColors.WindowText : dark ? Color.FromArgb(244, 249, 246) : Color.FromArgb(24, 35, 29);
        var secondary = highContrast ? foreground : dark ? Color.FromArgb(174, 191, 181) : Color.FromArgb(76, 96, 84);
        var green = highContrast ? foreground : dark ? Color.FromArgb(121, 227, 173) : Color.FromArgb(7, 103, 65);
        var red = highContrast ? foreground : dark ? Color.FromArgb(255, 162, 162) : Color.FromArgb(163, 40, 40);
        var track = highContrast ? SystemColors.ControlDark : dark ? Color.FromArgb(64, 77, 70) : Color.FromArgb(223, 233, 227);
        var work = Screen.FromPoint(anchor).WorkingArea;
        var gap = Scale(7);
        var padding = Scale(17);
        var rowHeight = Scale(43);
        var headerHeight = Scale(48);
        var width = Math.Min(Scale(354), work.Width - gap * 2);
        var maxListHeight = Math.Max(rowHeight, Math.Min(rowHeight * 6, work.Height - headerHeight - padding - gap * 2));
        var listHeight = devices.Length == 0 ? Scale(52) : Math.Min(devices.Length * rowHeight, maxListHeight);
        var height = headerHeight + listHeight + Scale(12);

        SuspendLayout();
        list.SuspendLayout();
        BackColor = background;
        ForeColor = foreground;
        title.SetBounds(padding, Scale(9), width - padding * 2, Scale(32));
        list.SetBounds(padding, headerHeight, width - padding * 2, listHeight);
        list.AutoScrollPosition = Point.Empty;
        var animateChanges = Visible && motionEnabled && revealTo == 1;
        var previousCharge = chargeBars.ToDictionary(pair => pair.Key, pair => pair.Value.Progress, chargeBars.Comparer);
        chargeBars.Clear();
        while (list.Controls.Count > 0)
            list.Controls[0].Dispose();

        if (devices.Length == 0)
        {
            list.Controls.Add(new Label
            {
                Font = bodyFont,
                ForeColor = secondary,
                Text = emptyText,
                Bounds = new Rectangle(0, 0, list.Width, listHeight),
            });
        }
        else
        {
            var rowWidth = list.Width - (devices.Length * rowHeight > listHeight ? SystemInformation.VerticalScrollBarWidth : 0);
            var valueWidth = Scale(77);
            var nameWidth = Math.Max(0, rowWidth - valueWidth - Scale(9));
            for (var index = 0; index < devices.Length; index++)
            {
                var device = devices[index];
                var top = index * rowHeight;
                var valueColor = device.Percent is null ? secondary : device.Percent <= 20 ? red : green;
                list.Controls.Add(new Label
                {
                    Font = bodyFont,
                    Text = device.Name,
                    AutoEllipsis = true,
                    Bounds = new Rectangle(0, top, nameWidth, Scale(23)),
                    TextAlign = ContentAlignment.MiddleLeft,
                });
                list.Controls.Add(new Label
                {
                    Font = device.Percent is null ? bodyFont : valueFont,
                    ForeColor = valueColor,
                    Text = device.Value,
                    Bounds = new Rectangle(rowWidth - valueWidth, top, valueWidth, Scale(23)),
                    TextAlign = ContentAlignment.MiddleRight,
                });

                if (device.Percent is { } percent)
                {
                    var target = percent / 100d;
                    var bar = new ChargeBar(track, valueColor, target)
                    {
                        Bounds = new Rectangle(Scale(3), top + Scale(26), Math.Max(0, rowWidth - Scale(6)), Scale(4)),
                        Progress = animateChanges ? previousCharge.GetValueOrDefault(device.Id) : target,
                    };
                    chargeBars.Add(device.Id, bar);
                    list.Controls.Add(bar);
                }
            }
        }

        var x = Math.Clamp(anchor.X - width / 2, work.Left + gap, work.Right - width - gap);
        var y = icon.Top - gap - height;
        if (y < work.Top + gap)
            y = icon.Bottom + gap;
        y = Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - height - gap));
        restingBounds = new Rectangle(x, y, width, height);
        travel = y + height <= icon.Top ? Scale(8) : -Scale(8);
        RenderReveal();
        list.ResumeLayout();
        ResumeLayout();

        if (animateChanges)
            StartChargeAnimation(fromEmpty: false);
        else
            chargeStarted = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            animationTimer.Dispose();
            titleFont.Dispose();
            bodyFont.Dispose();
            valueFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ChargeBar : Control
    {
        private readonly Color track;
        private readonly Color fill;
        private double progress;

        public ChargeBar(Color track, Color fill, double target)
        {
            this.track = track;
            this.fill = fill;
            Target = target;
            DoubleBuffered = true;
            TabStop = false;
        }

        internal double Target { get; }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal double Start { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal double Progress
        {
            get => progress;
            set
            {
                if (progress == value)
                    return;

                progress = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            PaintPill(e.Graphics, track, Width, Height);
            PaintPill(e.Graphics, fill, (float)(Width * Progress), Height);
        }

        private static void PaintPill(Graphics graphics, Color color, float width, float height)
        {
            if (width <= 0 || height <= 0)
                return;

            using var brush = new SolidBrush(color);
            var diameter = Math.Min(width, height);
            graphics.FillEllipse(brush, 0, 0, diameter, height);
            graphics.FillEllipse(brush, width - diameter, 0, diameter, height);
            graphics.FillRectangle(brush, diameter / 2, 0, width - diameter, height);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}

using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace SnapButtons;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\SnapButtons_SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
            return;

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayContext());
    }
}

/// <summary>Runs in the notification area (tray): no main window.</summary>
internal sealed class TrayContext : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SnapButtons";

    private readonly OverlayForm _overlay;
    private readonly Tracker _tracker;
    private readonly NotifyIcon _tray;
    private readonly Icon _icon;

    public TrayContext()
    {
        _overlay = new OverlayForm();
        _tracker = new Tracker(_overlay);
        _icon = CreateTrayIcon();

        var enabledItem = new ToolStripMenuItem("Pulsanti attivi") { Checked = true, CheckOnClick = true };
        enabledItem.CheckedChanged += (_, _) => _tracker.Enabled = enabledItem.Checked;

        var startupItem = new ToolStripMenuItem("Avvia con Windows") { Checked = IsStartupEnabled(), CheckOnClick = true };
        startupItem.CheckedChanged += (_, _) => SetStartup(startupItem.Checked);

        var menu = new ContextMenuStrip();
        menu.Items.Add(enabledItem);
        menu.Items.Add(startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Esci", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = _icon,
            Text = "SnapButtons – pulsanti per le finestre",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) enabledItem.Checked = !enabledItem.Checked;
        };
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is string;
    }

    private static void SetStartup(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enable) key.SetValue(RunValue, $"\"{Environment.ProcessPath ?? Application.ExecutablePath}\"");
        else key.DeleteValue(RunValue, throwOnMissingValue: false);
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var pen = new Pen(Color.White, 2.5f);
            using var left = new SolidBrush(Color.FromArgb(0, 120, 212));
            using var right = new SolidBrush(Color.FromArgb(96, 205, 255));
            g.FillRectangle(left, 3, 6, 13, 20);
            g.FillRectangle(right, 16, 6, 13, 20);
            g.DrawRectangle(pen, 3, 6, 26, 20);
            g.DrawLine(pen, 16, 6, 16, 26);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _tracker.Dispose();
        _overlay.Dispose();
        _icon.Dispose();
        base.ExitThreadCore();
    }
}

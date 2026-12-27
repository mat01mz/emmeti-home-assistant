using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace SnapButtons;

internal static class Program
{
    public static readonly string Version =
        typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";

    private const string MutexName = @"Local\SnapButtons_SingleInstance";
    private const string QuitEventName = @"Local\SnapButtons_Quit";

    [STAThread]
    private static void Main()
    {
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        using var mutex = new Mutex(false, MutexName);

        // If another copy is already running (e.g. an older version), ask it to close and take its place.
        if (!Acquire(mutex, TimeSpan.Zero))
        {
            quit.Set();
            if (!Acquire(mutex, TimeSpan.FromSeconds(10)))
                return;
        }

        try
        {
            ApplicationConfiguration.Initialize();
            var sync = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(sync);
            var context = new TrayContext();
            ThreadPool.RegisterWaitForSingleObject(quit,
                (_, _) => sync.Post(_ => context.ExitThread(), null), null, Timeout.Infinite, executeOnlyOnce: true);
            Application.Run(context);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static bool Acquire(Mutex mutex, TimeSpan timeout)
    {
        try { return mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; } // previous copy ended without releasing it
    }
}

/// <summary>Runs in the notification area (tray): no main window.</summary>
internal sealed class TrayContext : ApplicationContext
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SnapButtons";
    private const string SettingsKey = @"Software\SnapButtons";

    private readonly Tracker _tracker;
    private readonly MiddleClickHook _middleClick;
    private readonly NotifyIcon _tray;
    private readonly Icon _icon;

    public TrayContext()
    {
        AppFiles.EnsureFolder();
        AppFiles.Log($"Avviato SnapButtons {Program.Version}");
        _tracker = new Tracker(allWindows: ReadSetting("AllWindows"));
        _middleClick = new MiddleClickHook(_tracker.TargetOfOverlay) { Enabled = ReadSetting("MiddleClick") };
        _icon = CreateTrayIcon();

        var enabledItem = new ToolStripMenuItem("Pulsanti attivi") { Checked = true, CheckOnClick = true };
        enabledItem.CheckedChanged += (_, _) => _tracker.Enabled = enabledItem.Checked;

        var allWindowsItem = new ToolStripMenuItem("Su tutte le finestre") { Checked = _tracker.AllWindows, CheckOnClick = true };
        allWindowsItem.CheckedChanged += (_, _) =>
        {
            _tracker.AllWindows = allWindowsItem.Checked;
            WriteSetting("AllWindows", allWindowsItem.Checked);
        };

        var middleClickItem = new ToolStripMenuItem("Clic centrale sulla barra del titolo: cambia monitor")
        {
            Checked = _middleClick.Enabled,
            CheckOnClick = true,
        };
        middleClickItem.CheckedChanged += (_, _) =>
        {
            _middleClick.Enabled = middleClickItem.Checked;
            WriteSetting("MiddleClick", middleClickItem.Checked);
        };

        var diagnosticsItem = new ToolStripMenuItem("Registro diagnostico del clic centrale") { CheckOnClick = true };
        diagnosticsItem.CheckedChanged += (_, _) => _middleClick.Diagnostics = diagnosticsItem.Checked;

        var advanced = new ToolStripMenuItem("Avanzate");
        advanced.DropDownItems.Add("Programmi con barra del titolo personalizzata…", null,
            (_, _) => Open("notepad.exe", AppFiles.TitleStripListPath));
        advanced.DropDownItems.Add(diagnosticsItem);
        advanced.DropDownItems.Add("Apri il registro diagnostico", null, (_, _) =>
        {
            if (!File.Exists(AppFiles.LogPath)) AppFiles.Log("Registro creato.");
            Open("notepad.exe", AppFiles.LogPath);
        });

        var startupItem = new ToolStripMenuItem("Avvia con Windows") { Checked = IsStartupEnabled(), CheckOnClick = true };
        startupItem.CheckedChanged += (_, _) => SetStartup(startupItem.Checked);

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"SnapButtons versione {Program.Version}") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(enabledItem);
        menu.Items.Add(allWindowsItem);
        menu.Items.Add(middleClickItem);
        menu.Items.Add(startupItem);
        menu.Items.Add(advanced);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Esci", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = _icon,
            Text = $"SnapButtons {Program.Version}",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) enabledItem.Checked = !enabledItem.Checked;
        };
    }

    /// <summary>On/off settings stored in HKCU\Software\SnapButtons (default: on).</summary>
    private static bool ReadSetting(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
        return key?.GetValue(name) is not int v || v != 0;
    }

    private static void WriteSetting(string name, bool value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(SettingsKey);
        key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
    }

    private static void Open(string program, string argument)
    {
        try { System.Diagnostics.Process.Start(program, $"\"{argument}\""); }
        catch { /* ignore */ }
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
        _middleClick.Dispose();
        _tracker.Dispose();
        _icon.Dispose();
        base.ExitThreadCore();
    }
}

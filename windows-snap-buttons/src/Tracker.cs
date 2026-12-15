using static SnapButtons.Native;

namespace SnapButtons;

/// <summary>
/// Follows the active (foreground) window and keeps the overlay glued to its title bar.
/// Uses WinEvent hooks for instant reaction plus a slow timer as a safety net.
/// </summary>
internal sealed class Tracker : IDisposable
{
    private readonly OverlayForm _overlay;
    private readonly WinEventDelegate _callback; // keep a reference: the GC must not collect it
    private readonly List<IntPtr> _hooks = new();
    private readonly System.Windows.Forms.Timer _timer;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private IntPtr _target;
    private bool _enabled = true;

    public Tracker(OverlayForm overlay)
    {
        _overlay = overlay;
        _overlay.ButtonClicked += OnButtonClicked;
        _callback = OnWinEvent;

        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Hook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE);
        Hook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE);
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED);

        _timer = new System.Windows.Forms.Timer { Interval = 300 };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();

        Refresh();
    }

    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; Refresh(); }
    }

    private void Hook(uint min, uint max)
    {
        IntPtr h = SetWinEventHook(min, max, IntPtr.Zero, _callback, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (h != IntPtr.Zero) _hooks.Add(h);
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild,
        uint thread, uint time)
    {
        if (eventType == EVENT_SYSTEM_FOREGROUND)
        {
            Refresh();
            return;
        }

        // All the other events are interesting only when they concern the tracked window itself.
        if (hwnd != _target || idObject != OBJID_WINDOW || idChild != 0)
            return;

        Refresh();
    }

    public void Refresh()
    {
        if (!_enabled)
        {
            _target = IntPtr.Zero;
            _overlay.HideOverlay();
            return;
        }

        IntPtr fg = GetForegroundWindow();
        if (fg == _overlay.Handle)
            return;

        if (!WindowHelper.IsEligible(fg, _ownPid) ||
            !WindowHelper.TryGetOverlayBounds(fg, OverlayForm.ButtonCount, out Rectangle bounds, out float scale))
        {
            _target = IntPtr.Zero;
            _overlay.HideOverlay();
            return;
        }

        _target = fg;
        _overlay.ShowAt(bounds, scale);
    }

    private void OnButtonClicked(OverlayButton button)
    {
        IntPtr hwnd = _target;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            return;

        switch (button)
        {
            case OverlayButton.OtherMonitor: WindowActions.MoveToNextMonitor(hwnd); break;
            case OverlayButton.LeftHalf: WindowActions.SnapHalf(hwnd, left: true); break;
            case OverlayButton.RightHalf: WindowActions.SnapHalf(hwnd, left: false); break;
        }

        Refresh();
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (IntPtr h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }
}

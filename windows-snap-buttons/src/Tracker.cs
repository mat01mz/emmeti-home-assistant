using static SnapButtons.Native;

namespace SnapButtons;

/// <summary>
/// Keeps one overlay on the title bar of every open application window (or only on the
/// active one, depending on the setting).
///
/// It is event-driven to stay light: WinEvent hooks tell us when a window moves (only that
/// overlay is repositioned) or when windows appear, disappear, change activation or z-order
/// (one coalesced re-sync of all overlays). A slow timer is only a safety net.
/// </summary>
internal sealed class Tracker : IDisposable
{
    private const int MaxOverlays = 40;

    private readonly WinEventDelegate _callback; // keep a reference: the GC must not collect it
    private readonly List<IntPtr> _hooks = new();
    private readonly System.Windows.Forms.Timer _timer;
    private readonly SynchronizationContext _ui;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Dictionary<IntPtr, OverlayForm> _overlays = new();
    private readonly Stack<OverlayForm> _pool = new();
    private bool _syncPending;
    private bool _enabled = true;
    private bool _allWindows;

    public Tracker(bool allWindows)
    {
        _allWindows = allWindows;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _callback = OnWinEvent;

        Hook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        Hook(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND);
        Hook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Hook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_REORDER); // destroy, show, hide, reorder
        Hook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE);
        Hook(EVENT_OBJECT_CLOAKED, EVENT_OBJECT_UNCLOAKED); // virtual desktops

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => Sync();
        _timer.Start();

        Sync();
    }

    public bool Enabled
    {
        get => _enabled;
        set { _enabled = value; Sync(); }
    }

    /// <summary>True: buttons on every window. False: only on the active window.</summary>
    public bool AllWindows
    {
        get => _allWindows;
        set { _allWindows = value; Sync(); }
    }

    /// <summary>If <paramref name="handle"/> is one of our overlays, the window it belongs to; else zero.</summary>
    public IntPtr TargetOfOverlay(IntPtr handle)
    {
        foreach (var (target, overlay) in _overlays)
            if (overlay.Handle == handle && overlay.IsOverlayVisible) return target;
        return IntPtr.Zero;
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
        if (eventType == EVENT_OBJECT_LOCATIONCHANGE)
        {
            // Very frequent event (also fired for the mouse cursor): handle only tracked windows.
            if (idObject == OBJID_WINDOW && idChild == 0 && _overlays.TryGetValue(hwnd, out var overlay))
                Place(hwnd, overlay, changeZOrder: false);
            return;
        }

        if (eventType != EVENT_SYSTEM_FOREGROUND && eventType != EVENT_OBJECT_REORDER && idObject != OBJID_WINDOW)
            return;

        ScheduleSync();
    }

    /// <summary>Coalesces bursts of events into a single re-sync.</summary>
    private void ScheduleSync()
    {
        if (_syncPending) return;
        _syncPending = true;
        _ui.Post(_ => Sync(), null);
    }

    private void Sync()
    {
        _syncPending = false;
        IntPtr fg = GetForegroundWindow();

        // Top-level windows, from the top of the z-order to the bottom.
        var targets = new List<IntPtr>();
        if (_enabled)
        {
            if (_allWindows)
            {
                EnumWindows((h, _) =>
                {
                    if (WindowHelper.IsEligible(h, _ownPid)) targets.Add(h);
                    return targets.Count < MaxOverlays;
                }, IntPtr.Zero);
            }
            else if (WindowHelper.IsEligible(fg, _ownPid))
            {
                targets.Add(fg);
            }
        }

        // Release the overlays of windows that are gone, minimized, hidden...
        var wanted = new HashSet<IntPtr>(targets);
        foreach (IntPtr stale in _overlays.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            OverlayForm o = _overlays[stale];
            _overlays.Remove(stale);
            o.HideOverlay();
            o.Target = IntPtr.Zero;
            _pool.Push(o);
        }

        foreach (IntPtr h in targets)
        {
            if (!_overlays.TryGetValue(h, out OverlayForm? o))
            {
                o = _pool.Count > 0 ? _pool.Pop() : CreateOverlay();
                o.Target = h;
                _overlays[h] = o;
            }
            o.IsTargetActive = h == fg;
            Place(h, o, changeZOrder: true);
        }
    }

    private OverlayForm CreateOverlay()
    {
        var o = new OverlayForm();
        o.ButtonClicked += OnButtonClicked;
        return o;
    }

    private void Place(IntPtr hwnd, OverlayForm overlay, bool changeZOrder)
    {
        if (!WindowHelper.TryGetOverlayBounds(hwnd, OverlayForm.ButtonCount, out Rectangle bounds, out float scale))
        {
            overlay.HideOverlay();
            return;
        }

        overlay.ShowAt(bounds, scale, changeZOrder ? InsertAfterFor(hwnd, overlay) : null);
    }

    /// <summary>
    /// Where the overlay must go in the z-order so that it sits directly above its window:
    /// null if it is already there.
    /// </summary>
    private static IntPtr? InsertAfterFor(IntPtr target, OverlayForm overlay)
    {
        bool targetTopmost = (GetWindowLong(target, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        bool overlayTopmost = overlay.IsTopmost;
        IntPtr above = GetWindow(target, GW_HWNDPREV);

        if (above == overlay.Handle && targetTopmost == overlayTopmost)
            return null;

        if (targetTopmost)
            return HWND_TOPMOST;

        if (overlayTopmost)
            SetWindowPos(overlay.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        // The window is the highest normal window: just go to the top of the normal band.
        if (above == IntPtr.Zero || (GetWindowLong(above, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0)
            return HWND_TOP;

        // Otherwise slot in between the window and whatever is right above it.
        return above;
    }

    private void OnButtonClicked(OverlayForm overlay, OverlayButton button)
    {
        IntPtr hwnd = overlay.Target;
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
            return;

        switch (button)
        {
            case OverlayButton.OtherMonitor: WindowActions.MoveToNextMonitor(hwnd); break;
            case OverlayButton.LeftHalf: WindowActions.SnapHalf(hwnd, left: true); break;
            case OverlayButton.RightHalf: WindowActions.SnapHalf(hwnd, left: false); break;
        }

        // A click on the buttons of a background window also brings that window to the front.
        if (GetForegroundWindow() != hwnd)
            SetForegroundWindow(hwnd);

        Sync();
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (IntPtr h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
        foreach (OverlayForm o in _overlays.Values.Concat(_pool)) o.Dispose();
        _overlays.Clear();
        _pool.Clear();
    }
}

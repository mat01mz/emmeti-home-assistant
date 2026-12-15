using System.Runtime.InteropServices;
using static SnapButtons.Native;

namespace SnapButtons;

/// <summary>
/// Middle click on the title bar of a window → the window moves to the other monitor.
///
/// A low-level mouse hook sees every click, but does real work only for the middle button:
/// it asks the window under the cursor what is at that point (WM_NCHITTEST) and reacts only
/// when the answer is "title bar" (HTCAPTION). In that case the click is swallowed, so the
/// application does not see it; everywhere else (tabs, links, page content…) the middle click
/// keeps working as usual.
/// </summary>
internal sealed class MiddleClickHook : IDisposable
{
    private readonly LowLevelMouseProc _proc; // keep a reference: the GC must not collect it
    private readonly IntPtr _hook;
    private readonly SynchronizationContext _ui;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Func<IntPtr, IntPtr> _overlayTarget;
    private bool _swallowUp;

    /// <param name="overlayTarget">Returns the target window when the handle is one of our overlays, else zero.</param>
    public MiddleClickHook(Func<IntPtr, IntPtr> overlayTarget)
    {
        _overlayTarget = overlayTarget;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _proc = HookProc;
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
    }

    public bool Enabled { get; set; } = true;

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && Enabled)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_MBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                IntPtr window = TitleBarWindowAt(info.pt);
                if (window != IntPtr.Zero)
                {
                    _swallowUp = true;
                    _ui.Post(_ => WindowActions.MoveToNextMonitor(window), null);
                    return (IntPtr)1; // swallow the click
                }
            }
            else if (msg == WM_MBUTTONUP && _swallowUp)
            {
                _swallowUp = false;
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>The window whose title bar is at <paramref name="pt"/>, or zero.</summary>
    private IntPtr TitleBarWindowAt(POINT pt)
    {
        IntPtr hit = WindowFromPoint(pt);
        if (hit == IntPtr.Zero) return IntPtr.Zero;
        IntPtr root = GetAncestor(hit, GA_ROOT);

        // Middle click on our own buttons: they sit on the title bar, so it counts.
        IntPtr overlayTarget = _overlayTarget(root);
        if (overlayTarget != IntPtr.Zero) return overlayTarget;

        if (!WindowHelper.IsEligible(root, _ownPid)) return IntPtr.Zero;

        // Ask the application itself what is under the cursor (short timeout: never block the mouse).
        IntPtr lParam = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
        IntPtr ok = SendMessageTimeout(root, WM_NCHITTEST, IntPtr.Zero, lParam, SMTO_ABORTIFHUNG, 80, out IntPtr result);
        if (ok == IntPtr.Zero) return IntPtr.Zero;

        return result.ToInt64() == HTCAPTION ? root : IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
    }
}

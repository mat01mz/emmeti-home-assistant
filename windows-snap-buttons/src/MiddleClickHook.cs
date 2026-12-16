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

    /// <summary>Writes every middle click on a window to the diagnostic log.</summary>
    public bool Diagnostics { get; set; }

    private const int HTCLIENT = 1, HTSYSMENU = 3, HTMINBUTTON = 8, HTMAXBUTTON = 9, HTCLOSE = 20, HTHELP = 21;
    private readonly Dictionary<uint, string> _exeNames = new();

    /// <summary>The window whose title bar is at <paramref name="pt"/>, or zero.</summary>
    private IntPtr TitleBarWindowAt(POINT pt)
    {
        IntPtr hit = WindowFromPoint(pt);
        if (hit == IntPtr.Zero) return IntPtr.Zero;
        IntPtr root = GetAncestor(hit, GA_ROOT);

        // Middle click on our own buttons: they sit on the title bar, so it counts.
        IntPtr overlayTarget = _overlayTarget(root);
        if (overlayTarget != IntPtr.Zero) return overlayTarget;

        GetWindowThreadProcessId(root, out uint pid);
        if (pid == _ownPid) return IntPtr.Zero;
        string exe = ExeName(pid);

        if (!WindowHelper.IsEligible(root, _ownPid))
        {
            Diag(exe, root, pt, "finestra non gestita (desktop, barra delle applicazioni, schermo intero…)");
            return IntPtr.Zero;
        }

        // 1) Ask the application what is under the cursor (short timeouts: never block the mouse).
        //    The question goes first to the exact window under the cursor and then up to the main
        //    window: modern title bars (Explorer on Windows 11, WinUI apps…) are drawn by a child
        //    window placed over the main one, and only that child knows it is a title bar.
        IntPtr lParam = (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
        int code = int.MinValue, error = 0;   // answer of the main window (int.MinValue = no answer)
        var trail = new List<string>();
        int depth = 0;
        for (IntPtr w = hit; w != IntPtr.Zero && depth < 8; depth++)
        {
            int c = int.MinValue;
            if (SendMessageTimeout(w, WM_NCHITTEST, IntPtr.Zero, lParam, SMTO_ABORTIFHUNG, 50, out IntPtr result) == IntPtr.Zero)
                error = Marshal.GetLastWin32Error();
            else
                c = (int)result.ToInt64();
            if (Diagnostics) trail.Add($"{WindowHelper.GetClassName(w)}={Describe(c, error)}");

            if (c == HTCAPTION)
            {
                Diag(exe, root, pt, $"barra del titolo (risposta del programma: {string.Join(", ", trail)}) → cambio monitor");
                return root;
            }

            if (w == root) { code = c; break; }
            if (c == int.MinValue && error == 1460) break; // busy: do not wait for every parent
            w = GetAncestor(w, GA_PARENT);
        }
        string answers = trail.Count > 0 ? string.Join(", ", trail) : Describe(code, error);

        bool onWindowButton = code is HTSYSMENU or HTMINBUTTON or HTMAXBUTTON or HTCLOSE or HTHELP;

        // 2) Classic title bar outside the client area, but the program did not answer
        //    (busy, or started as administrator).
        if (code == int.MinValue && IsAboveClientArea(root, pt))
        {
            Diag(exe, root, pt, $"sopra l'area interna (hit-test {answers}) → cambio monitor");
            return root;
        }

        // 3) Programs that draw their own title bar (AutoCAD…): the whole top strip counts.
        if (!onWindowButton && AppFiles.IsTitleStripProgram(exe) && IsInTopStrip(root, pt))
        {
            Diag(exe, root, pt, $"striscia in alto di un programma in elenco (hit-test {answers}) → cambio monitor");
            return root;
        }

        Diag(exe, root, pt, $"nessuna azione (hit-test {answers})");
        return IntPtr.Zero;
    }

    private static bool IsAboveClientArea(IntPtr hwnd, POINT pt)
    {
        if (!GetClientRect(hwnd, out RECT client)) return false;
        var origin = new POINT();
        if (!ClientToScreen(hwnd, ref origin)) return false;
        Rectangle frame = WindowHelper.GetFrame(hwnd);
        return pt.X >= frame.Left && pt.X < frame.Right && pt.Y >= frame.Top && pt.Y < origin.Y;
    }

    /// <summary>Top strip of the window, as tall as its title bar (at least 32 px at 100%).</summary>
    private static bool IsInTopStrip(IntPtr hwnd, POINT pt)
    {
        Rectangle frame = WindowHelper.GetFrame(hwnd);
        float scale = WindowHelper.GetScale(hwnd);
        int bottom = frame.Top + (int)Math.Round(32 * scale);

        if (DwmGetWindowAttribute(hwnd, DWMWA_CAPTION_BUTTON_BOUNDS, out RECT cb, Marshal.SizeOf<RECT>()) == 0 &&
            cb.Bottom > cb.Top && cb.Bottom - cb.Top < 80 * scale)
        {
            Rectangle window = WindowHelper.GetWindowRectangle(hwnd);
            bottom = Math.Max(bottom, window.Top + cb.Bottom);
        }

        return pt.X >= frame.Left && pt.X < frame.Right && pt.Y >= frame.Top && pt.Y < bottom;
    }

    private static string Describe(int code, int error) => code != int.MinValue
        ? code switch
        {
            -1 => "-1 = trasparente",
            HTCLIENT => "1 = area interna",
            HTCAPTION => "2 = barra del titolo",
            _ => code.ToString(),
        }
        : error switch
        {
            5 => "nessuna risposta: accesso negato, il programma è avviato come amministratore?",
            1460 => "nessuna risposta: il programma è occupato",
            _ => $"nessuna risposta (errore {error})",
        };

    private string ExeName(uint pid)
    {
        if (_exeNames.TryGetValue(pid, out string? name)) return name;
        name = "?";
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != IntPtr.Zero)
        {
            var sb = new System.Text.StringBuilder(1024);
            int size = sb.Capacity;
            if (QueryFullProcessImageName(h, 0, sb, ref size)) name = Path.GetFileName(sb.ToString());
            CloseHandle(h);
        }
        if (_exeNames.Count > 500) _exeNames.Clear();
        _exeNames[pid] = name;
        return name;
    }

    private void Diag(string exe, IntPtr hwnd, POINT pt, string outcome)
    {
        if (!Diagnostics) return;
        Rectangle frame = WindowHelper.GetFrame(hwnd);
        string cls = WindowHelper.GetClassName(hwnd);
        string line = $"{exe}  [{cls}]  punto a {pt.Y - frame.Top}px dal bordo alto → {outcome}";
        _ui.Post(_ => AppFiles.Log(line), null); // file I/O outside the mouse hook
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
    }
}

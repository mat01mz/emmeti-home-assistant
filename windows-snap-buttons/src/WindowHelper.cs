using System.Text;
using static SnapButtons.Native;

namespace SnapButtons;

/// <summary>Reads information about top-level windows of other applications.</summary>
internal static class WindowHelper
{
    // Shell / system windows that must never get the buttons.
    private static readonly HashSet<string> ExcludedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW",
        "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow", "MultitaskingViewFrame", "ForegroundStaging",
    };

    public static bool IsEligible(IntPtr hwnd, uint ownPid)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            return false;

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == ownPid)
            return false;

        long style = GetWindowLong(hwnd, GWL_STYLE);
        long exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        if ((style & WS_CHILD) != 0 || (exStyle & WS_EX_TOOLWINDOW) != 0)
            return false;

        // Only windows that have a title bar (or at least are resizable app windows).
        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        if (!hasCaption && !IsResizable(hwnd))
            return false;

        if (ExcludedClasses.Contains(GetClassName(hwnd)) || IsCloaked(hwnd))
            return false;

        Rectangle frame = GetFrame(hwnd);
        if (frame.Width < 200 || frame.Height < 60)
            return false;

        // Full-screen (video, games, presentations): no buttons.
        if (!IsZoomed(hwnd))
        {
            Rectangle monitor = Screen.FromHandle(hwnd).Bounds;
            if (frame.Left <= monitor.Left && frame.Top <= monitor.Top &&
                frame.Right >= monitor.Right && frame.Bottom >= monitor.Bottom)
                return false;
        }

        return true;
    }

    public static bool IsResizable(IntPtr hwnd) => (GetWindowLong(hwnd, GWL_STYLE) & WS_THICKFRAME) != 0;

    public static string GetClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        Native.GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>Full window rectangle, including the invisible resize borders.</summary>
    public static Rectangle GetWindowRectangle(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out RECT r);
        return r.ToRectangle();
    }

    /// <summary>The visible frame of the window (without the invisible borders of Windows 10/11).</summary>
    public static Rectangle GetFrame(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) == 0)
            return r.ToRectangle();
        return GetWindowRectangle(hwnd);
    }

    public static float GetScale(IntPtr hwnd)
    {
        uint dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 1f : dpi / 96f;
    }

    /// <summary>
    /// Computes where the overlay must be placed: immediately to the left of the
    /// minimize / maximize / close buttons of the window.
    /// </summary>
    public static bool TryGetOverlayBounds(IntPtr hwnd, int buttonCount, out Rectangle bounds, out float scale)
    {
        scale = GetScale(hwnd);
        Rectangle window = GetWindowRectangle(hwnd);
        Rectangle frame = GetFrame(hwnd);

        int minH = (int)Math.Round(24 * scale);
        int maxH = (int)Math.Round(48 * scale);
        int captionLeft = 0, captionTop = 0, captionHeight = 0;

        // DWM knows where the system caption buttons are (coordinates relative to the window rect).
        bool ok = DwmGetWindowAttribute(hwnd, DWMWA_CAPTION_BUTTON_BOUNDS, out RECT cb,
                      System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) == 0
                  && cb.Right > cb.Left && cb.Bottom > cb.Top;

        if (ok)
        {
            captionLeft = window.Left + cb.Left;
            captionTop = window.Top + cb.Top;
            captionHeight = cb.Bottom - cb.Top;
            // Sanity check: the buttons must lie in the top-right part of the visible frame.
            ok = captionLeft > frame.Left && captionLeft < frame.Right &&
                 captionTop >= frame.Top - 2 && captionTop < frame.Top + maxH;
        }

        if (!ok)
        {
            // Fallback: standard Windows 10/11 caption buttons are 46 px (at 100%) wide.
            captionHeight = (int)Math.Round(30 * scale);
            captionLeft = frame.Right - (int)Math.Round(3 * 46 * scale);
            captionTop = frame.Top + (IsZoomed(hwnd) ? 0 : 1);
        }
        else
        {
            captionTop = Math.Max(captionTop, frame.Top);
        }

        int height = Math.Clamp(captionHeight, minH, maxH);
        int buttonWidth = (int)Math.Round(36 * scale);
        int width = buttonWidth * buttonCount;
        int gap = (int)Math.Round(2 * scale);

        bounds = new Rectangle(captionLeft - gap - width, captionTop, width, height);

        // Window too narrow to host the buttons without covering the left edge.
        return bounds.Left > frame.Left + (int)Math.Round(40 * scale);
    }
}

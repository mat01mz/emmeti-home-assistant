using System.Media;
using static SnapButtons.Native;

namespace SnapButtons;

/// <summary>The three window commands offered by the overlay.</summary>
internal static class WindowActions
{
    /// <summary>Puts the window on the left or right half of the monitor it is on.</summary>
    public static void SnapHalf(IntPtr hwnd, bool left)
    {
        Rectangle work = Screen.FromHandle(hwnd).WorkingArea;
        int half = work.Width / 2;
        Rectangle target = left
            ? new Rectangle(work.Left, work.Top, half, work.Height)
            : new Rectangle(work.Left + half, work.Top, work.Width - half, work.Height);

        if (!WindowHelper.IsResizable(hwnd))
        {
            // Fixed-size window (dialogs): keep its size, just align it to that side.
            Rectangle f = WindowHelper.GetFrame(hwnd);
            int x = left ? target.Left : target.Right - f.Width;
            int y = Math.Clamp(f.Top, work.Top, Math.Max(work.Top, work.Bottom - f.Height));
            target = new Rectangle(x, y, f.Width, f.Height);
        }

        PlaceFrame(hwnd, target);
    }

    /// <summary>Moves the window to the next monitor, keeping its relative position and size.</summary>
    public static void MoveToNextMonitor(IntPtr hwnd)
    {
        var screens = Screen.AllScreens
            .OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top)
            .ToList();
        if (screens.Count < 2)
        {
            SystemSounds.Beep.Play();
            return;
        }

        Screen current = Screen.FromHandle(hwnd);
        int index = screens.FindIndex(s => s.DeviceName == current.DeviceName);
        Screen next = screens[(index + 1) % screens.Count];

        bool wasMaximized = IsZoomed(hwnd);
        if (wasMaximized)
            ShowWindow(hwnd, SW_RESTORE);

        Rectangle frame = WindowHelper.GetFrame(hwnd);
        Rectangle target = Map(frame, current.WorkingArea, next.WorkingArea, WindowHelper.IsResizable(hwnd));
        PlaceFrame(hwnd, target);

        if (wasMaximized)
            ShowWindow(hwnd, SW_MAXIMIZE);
    }

    /// <summary>Maps a rectangle from one work area to another, proportionally.</summary>
    private static Rectangle Map(Rectangle r, Rectangle from, Rectangle to, bool resize)
    {
        double sx = (double)to.Width / from.Width;
        double sy = (double)to.Height / from.Height;

        int width = resize ? (int)Math.Round(r.Width * sx) : r.Width;
        int height = resize ? (int)Math.Round(r.Height * sy) : r.Height;
        width = Math.Min(width, to.Width);
        height = Math.Min(height, to.Height);

        int left = to.Left + (int)Math.Round((r.Left - from.Left) * sx);
        int top = to.Top + (int)Math.Round((r.Top - from.Top) * sy);
        left = Math.Clamp(left, to.Left, to.Right - width);
        top = Math.Clamp(top, to.Top, to.Bottom - height);

        return new Rectangle(left, top, width, height);
    }

    /// <summary>
    /// Moves/resizes the window so that its <b>visible</b> frame matches <paramref name="target"/>,
    /// compensating for the invisible resize borders that Windows 10/11 add around windows.
    /// </summary>
    private static void PlaceFrame(IntPtr hwnd, Rectangle target)
    {
        if (IsZoomed(hwnd))
            ShowWindow(hwnd, SW_RESTORE);

        // Done twice: when the window lands on a monitor with a different DPI the application
        // may rescale itself in response to WM_DPICHANGED, and its borders can change size.
        for (int pass = 0; pass < 2; pass++)
        {
            Rectangle window = WindowHelper.GetWindowRectangle(hwnd);
            Rectangle frame = WindowHelper.GetFrame(hwnd);
            int insetLeft = frame.Left - window.Left;
            int insetTop = frame.Top - window.Top;
            int insetRight = window.Right - frame.Right;
            int insetBottom = window.Bottom - frame.Bottom;

            SetWindowPos(hwnd, IntPtr.Zero,
                target.Left - insetLeft,
                target.Top - insetTop,
                target.Width + insetLeft + insetRight,
                target.Height + insetTop + insetBottom,
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
    }
}

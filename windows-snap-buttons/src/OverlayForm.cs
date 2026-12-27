using System.Drawing.Drawing2D;
using Microsoft.Win32;
using static SnapButtons.Native;

namespace SnapButtons;

internal enum OverlayButton
{
    OtherMonitor = 0,
    LeftHalf = 1,
    RightHalf = 2,
}

/// <summary>
/// Small borderless window that never takes focus. It is placed on the title bar of one
/// application window, right next to its minimize / maximize / close buttons, and is kept
/// in the z-order immediately above that window (so windows in front of it also cover it).
/// </summary>
internal sealed class OverlayForm : Form
{
    public const int ButtonCount = 3;

    private static readonly string[] Tips =
    {
        "Sposta sull'altro monitor",
        "Metà sinistra dello schermo",
        "Metà destra dello schermo",
    };

    public event Action<OverlayForm, OverlayButton>? ButtonClicked;

    /// <summary>The application window this overlay belongs to.</summary>
    public IntPtr Target { get; set; }

    private readonly ToolTip _toolTip = new() { ShowAlways = true };
    private readonly System.Windows.Forms.Timer _tipTimer = new() { Interval = 600 };
    private int _hover = -1;
    private int _pressed = -1;
    private float _scale = 1f;
    private Rectangle _lastBounds;
    private bool _shown;
    private bool _active = true;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Text = "SnapButtons";

        _tipTimer.Tick += (_, _) =>
        {
            _tipTimer.Stop();
            if (_hover >= 0 && _shown)
                _toolTip.Show(Tips[_hover], this, ButtonRect(_hover).Left, Height + 4, 2500);
        };

        CreateHandle();
    }

    public bool IsOverlayVisible => _shown;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_MOUSEACTIVATE:
                // Clicking the buttons must not steal the focus from the target window.
                m.Result = MA_NOACTIVATE;
                return;
            case WM_DPICHANGED:
                // Size and scale are handled by ShowAt(): ignore WinForms' automatic rescaling.
                m.Result = IntPtr.Zero;
                return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Drawn normally when the target is the active window, greyed out otherwise.</summary>
    public bool IsTargetActive
    {
        get => _active;
        set { if (_active != value) { _active = value; Invalidate(); } }
    }

    public bool IsTopmost => (GetWindowLong(Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;

    /// <summary>
    /// Shows the overlay at <paramref name="bounds"/>. When <paramref name="insertAfter"/> is given
    /// the overlay is also moved in the z-order (placed right below that window).
    /// </summary>
    public void ShowAt(Rectangle bounds, float scale, IntPtr? insertAfter)
    {
        bool rescaled = Math.Abs(scale - _scale) > 0.001f;
        _scale = scale;

        bool move = !_shown || bounds != _lastBounds;
        if (move || insertAfter.HasValue)
        {
            uint flags = SWP_NOACTIVATE | SWP_SHOWWINDOW;
            if (!move) flags |= SWP_NOMOVE | SWP_NOSIZE;
            if (!insertAfter.HasValue) flags |= SWP_NOZORDER;
            SetWindowPos(Handle, insertAfter ?? IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags);
            _lastBounds = bounds;
            _shown = true;
        }

        if (move || rescaled) Invalidate();
    }

    public void HideOverlay()
    {
        if (!_shown) return;
        _shown = false;
        _hover = _pressed = -1;
        _tipTimer.Stop();
        _toolTip.Hide(this);
        ShowWindow(Handle, SW_HIDE);
    }

    // ---- Mouse ----------------------------------------------------------------------------------

    private Rectangle ButtonRect(int i)
    {
        int w = Width / ButtonCount;
        return new Rectangle(i * w, 0, i == ButtonCount - 1 ? Width - i * w : w, Height);
    }

    private int HitTest(Point p)
    {
        if (!ClientRectangle.Contains(p)) return -1;
        return Math.Clamp(p.X / Math.Max(1, Width / ButtonCount), 0, ButtonCount - 1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.Location);
        if (hit == _hover) return;
        _hover = hit;
        _toolTip.Hide(this);
        _tipTimer.Stop();
        if (hit >= 0) _tipTimer.Start();
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = _pressed = -1;
        _tipTimer.Stop();
        _toolTip.Hide(this);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressed = HitTest(e.Location);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        int pressed = _pressed;
        _pressed = -1;
        Invalidate();
        _toolTip.Hide(this);
        if (e.Button == MouseButtons.Left && pressed >= 0 && pressed == HitTest(e.Location))
            ButtonClicked?.Invoke(this, (OverlayButton)pressed);
    }

    // ---- Painting -------------------------------------------------------------------------------

    private static bool IsDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { /* everything in OnPaint */ }

    protected override void OnPaint(PaintEventArgs e)
    {
        bool dark = IsDarkTheme();
        Color background = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
        Color hover = dark ? Color.FromArgb(61, 61, 61) : Color.FromArgb(222, 222, 222);
        Color pressed = dark ? Color.FromArgb(80, 80, 80) : Color.FromArgb(200, 200, 200);
        Color foreground = _active || _hover >= 0
            ? (dark ? Color.White : Color.FromArgb(28, 28, 28))
            : (dark ? Color.FromArgb(150, 150, 150) : Color.FromArgb(140, 140, 140));

        Graphics g = e.Graphics;
        g.Clear(background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        for (int i = 0; i < ButtonCount; i++)
        {
            Rectangle r = ButtonRect(i);
            if (i == _pressed) { using var b = new SolidBrush(pressed); g.FillRectangle(b, r); }
            else if (i == _hover) { using var b = new SolidBrush(hover); g.FillRectangle(b, r); }

            float size = 14f * _scale;
            var icon = new RectangleF(r.Left + (r.Width - size) / 2f, r.Top + (r.Height - size) / 2f, size, size);
            DrawIcon(g, (OverlayButton)i, icon, foreground, i == _hover || i == _pressed ? hover : background);
        }
    }

    private void DrawIcon(Graphics g, OverlayButton button, RectangleF box, Color fg, Color bg)
    {
        float stroke = Math.Max(1f, 1.1f * _scale);
        using var pen = new Pen(fg, stroke) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var fill = new SolidBrush(fg);
        using var erase = new SolidBrush(bg);

        switch (button)
        {
            case OverlayButton.LeftHalf:
            case OverlayButton.RightHalf:
            {
                // Screen outline with one half filled in.
                var screen = new RectangleF(box.Left, box.Top + box.Height * 0.12f, box.Width, box.Height * 0.76f);
                float half = screen.Width / 2f;
                var filled = button == OverlayButton.LeftHalf
                    ? new RectangleF(screen.Left, screen.Top, half, screen.Height)
                    : new RectangleF(screen.Left + half, screen.Top, half, screen.Height);
                g.FillRectangle(fill, filled);
                g.DrawRectangle(pen, screen.X, screen.Y, screen.Width, screen.Height);
                break;
            }

            case OverlayButton.OtherMonitor:
            {
                // Two monitors, with an arrow from the back one to the front one.
                float w = box.Width * 0.62f, h = box.Height * 0.46f;
                var back = new RectangleF(box.Left, box.Top + box.Height * 0.06f, w, h);
                var front = new RectangleF(box.Right - w, box.Bottom - h - box.Height * 0.1f, w, h);
                g.DrawRectangle(pen, back.X, back.Y, back.Width, back.Height);
                g.FillRectangle(erase, front.X - stroke, front.Y - stroke, front.Width + 2 * stroke, front.Height + 2 * stroke);
                g.DrawRectangle(pen, front.X, front.Y, front.Width, front.Height);
                // Stand of the front monitor.
                g.DrawLine(pen, front.Left + front.Width * 0.3f, box.Bottom, front.Right - front.Width * 0.3f, box.Bottom);
                // Small arrow inside the front monitor.
                float cy = front.Top + front.Height / 2f;
                float x1 = front.Left + front.Width * 0.25f, x2 = front.Right - front.Width * 0.25f;
                float a = front.Height * 0.25f;
                g.DrawLine(pen, x1, cy, x2, cy);
                g.DrawLine(pen, x2 - a, cy - a, x2, cy);
                g.DrawLine(pen, x2 - a, cy + a, x2, cy);
                break;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
            _tipTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}

// The small always-on-top session timer: one line per account that is in a game. It never takes focus, and it lets clicks
// through to the game except while the panel is open (then it can be dragged to a new spot).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class TimerRow { public string Name, Clock; public bool Main; }

class OverlayTimer : Form
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int h2, uint flags);
    const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20;

    public event Action<Point> PositionChanged;
    List<TimerRow> rows = new List<TimerRow>(); bool draggable; Point grab; bool dragging;
    const int PadV = 8; Font fn, fb; int fsize = -1;
    static readonly double[] Scale = { 0.8, 1.0, 1.3 };   // small / mid / large
    double K { get { return Scale[Math.Max(0, Math.Min(2, S.TimerSize))]; } }
    int W { get { return (int)(214 * K); } }
    int RowH { get { return (int)(26 * K); } }

    public OverlayTimer()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Bg; DoubleBuffered = true; Size = new Size(W, 2 * PadV + RowH);
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8 | 0x80000; return cp; } }   // NOACTIVATE | TOOLWINDOW | TOPMOST

    // draggable while the panel is open; otherwise every click goes to the window underneath
    public bool Draggable
    {
        get { return draggable; }
        set
        {
            if (draggable == value) return;   // the 1 s tick sets it again: that must not cancel a drag
            if (dragging && PositionChanged != null) PositionChanged(Location);   // panel closed mid-drag: keep where it was dropped
            draggable = value; dragging = false; ApplyClickThrough();
            Invalidate();
        }
    }
    void ApplyClickThrough() { if (IsHandleCreated) { int ex = GetWindowLong(Handle, GWL_EXSTYLE); SetWindowLong(Handle, GWL_EXSTYLE, draggable ? ex & ~WS_EX_TRANSPARENT : ex | WS_EX_TRANSPARENT); } }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyClickThrough(); }

    public void SetRows(List<TimerRow> r)
    {
        rows = r; int h = 2 * PadV + Math.Max(1, r.Count) * RowH;
        if (fsize != S.TimerSize) { fsize = S.TimerSize; fn = Theme.F((float)(9 * K), false); fb = Theme.F((float)(9.5 * K), true); }
        if (Height != h || Width != W) Size = new Size(W, h);
        Invalidate();
    }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); ApplyRegion(); }
    void ApplyRegion() { Region old = Region; using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width, Height), 12)) Region = new Region(p); if (old != null) old.Dispose(); }
    public void PlaceAt(Point p) { Location = p; }
    public void Raise() { if (Visible) SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }   // HWND_TOPMOST, NOSIZE | NOMOVE | NOACTIVATE

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g);
        using (GraphicsPath bp = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 12))
        {
            using (SolidBrush b = new SolidBrush(Theme.Bg)) g.FillPath(b, bp);
            using (Pen pe = new Pen(draggable ? Theme.AccentHi : Theme.Border, draggable ? 2f : 1f)) g.DrawPath(pe, bp);
        }
        if (fn == null) { fsize = S.TimerSize; fn = Theme.F((float)(9 * K), false); fb = Theme.F((float)(9.5 * K), true); }
        TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        for (int i = 0; i < rows.Count; i++)
        {
            Rectangle r = new Rectangle(12, PadV + i * RowH, Width - 24, RowH);
            TextRenderer.DrawText(g, rows[i].Name, fn, new Rectangle(r.X, r.Y, r.Width - (int)(74 * K), r.Height), rows[i].Main ? Theme.AccentHi : Theme.Text, f | TextFormatFlags.Left);
            TextRenderer.DrawText(g, rows[i].Clock, fb, new Rectangle(r.Right - (int)(72 * K), r.Y, (int)(72 * K), r.Height), Theme.Text, f | TextFormatFlags.Right);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e) { if (draggable && e.Button == MouseButtons.Left) { dragging = true; grab = e.Location; } base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging) Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y);
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragging) { dragging = false; if (PositionChanged != null) PositionChanged(Location); }
        base.OnMouseUp(e);
    }
}

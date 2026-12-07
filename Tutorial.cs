// First-run guided tour: the app is dimmed, one control is highlighted, and a small card explains it. Pure demonstration, nothing is added or launched.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class TourStep
{
    public string Title, Body; public int Page = -1;          // Page: tab shown while this step is up
    public Func<Control> Target;                               // control to highlight (null = centered card, no highlight)
    public bool ClickAdvance;                                  // clicking the highlighted tab moves on
    public bool Blocked;                                       // action button: shown but its click is swallowed
}

// One per-pixel-alpha window laid over the main window. It paints the dim, the hole around the target, the glow ring and the card in a single bitmap,
// so edges are antialiased and the hole is truly click-through (unless the step is Blocked, where the hole is almost-invisible but still catches clicks).
class TourOverlay : Form
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr hdcDst, ref Point pDst, ref Size sz, IntPtr hdcSrc, ref Point pSrc, int key, ref BLEND b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    readonly TourStep[] steps; readonly Action<int> showPage; readonly Action done;
    int idx = -1; Bitmap bmp; Timer tm; DateTime t0 = DateTime.UtcNow, hintUntil = DateTime.MinValue;
    Control clickCtl; EventHandler clickH;
    Rectangle hole, rNext, rBack, rSkip; bool hasHole; Point mouse = new Point(-1, -1); bool finished;

    public TourOverlay(Form owner, TourStep[] s, Action<int> page, Action onDone)
    {
        steps = s; showPage = page; done = onDone; Owner = owner;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; KeyPreview = true;
        tm = new Timer { Interval = 40 }; tm.Tick += delegate { Tick(); };
    }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80; return cp; } }   // LAYERED | TOOLWINDOW

    public void Begin() { Go(0); tm.Start(); Tick(); }

    void Go(int i)
    {
        if (clickCtl != null && clickH != null) clickCtl.Click -= clickH; clickCtl = null; clickH = null;
        if (i >= steps.Length) { Finish(); return; }
        idx = Math.Max(0, i); TourStep st = steps[idx];
        if (st.Page >= 0) showPage(st.Page);
        if (st.ClickAdvance && st.Target != null)
        {
            Control c = st.Target(); int mine = idx;
            if (c != null) { clickCtl = c; clickH = delegate { if (!finished && idx == mine) BeginInvoke((Action)delegate { if (idx == mine) Go(idx + 1); }); }; c.Click += clickH; }
        }
        t0 = DateTime.UtcNow;
    }
    void Finish() { if (finished) return; finished = true; tm.Stop(); if (clickCtl != null && clickH != null) clickCtl.Click -= clickH; try { done(); } catch { } Close(); }

    void Tick()
    {
        if (finished || Owner == null || Owner.IsDisposed) return;
        if (!Owner.Visible || !Owner.Enabled || Owner.WindowState == FormWindowState.Minimized || OtherFormOpen()) {   // hidden while a dialog (What's New, add account...) is open
             if (Visible) Hide(); return; }
        if (!Visible) Show(Owner);
        Render();
    }

    bool OtherFormOpen() { foreach (Form f in Application.OpenForms) if (f != this && f != Owner && f.Visible && !(f is TourOverlay)) return true; return false; }
    static Rectangle ScreenRect(Control c) { return c.RectangleToScreen(c.ClientRectangle); }

    void Render()
    {
        Rectangle cr = Owner.RectangleToScreen(Owner.ClientRectangle); int W = cr.Width, H = cr.Height;
        if (W < 100 || H < 100) return;
        if (Bounds != cr) Bounds = cr;
        if (bmp == null || bmp.Width != W || bmp.Height != H) { if (bmp != null) bmp.Dispose(); bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb); }
        TourStep st = steps[idx]; double tt = (DateTime.UtcNow - t0).TotalSeconds, pulse = (Math.Sin(tt * 3.2) + 1) / 2;

        hasHole = false; Control tc = st.Target != null ? st.Target() : null;
        if (tc != null && tc.IsHandleCreated && tc.Visible && tc.Width > 4 && tc.Height > 4)
        {
            Rectangle r = ScreenRect(tc); r.Offset(-cr.X, -cr.Y); r.Inflate(5, 5); hole = Rectangle.Intersect(r, new Rectangle(0, 0, W, H)); hasHole = hole.Width > 8 && hole.Height > 8;
        }
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.CompositingMode = CompositingMode.SourceCopy; g.Clear(Color.FromArgb(188, 4, 7, 16));
            if (hasHole)
            {
                using (GraphicsPath hp = Theme.Round(hole, 12)) using (SolidBrush b = new SolidBrush(Color.FromArgb(st.Blocked ? 1 : 0, 0, 0, 0))) g.FillPath(b, hp);
                g.CompositingMode = CompositingMode.SourceOver;
                Rectangle gr = hole; gr.Inflate(2, 2);
                using (GraphicsPath rp = Theme.Round(gr, 13))
                {
                    int[] gw = { 16, 10, 5 };
                    for (int k = 0; k < gw.Length; k++) using (Pen p = new Pen(Color.FromArgb((int)((16 + 26 * pulse) * (k + 1) / 2), Theme.AccentHi), gw[k]) { LineJoin = LineJoin.Round }) g.DrawPath(p, rp);
                    using (Pen p = new Pen(Color.FromArgb(255, Theme.AccentHi), 3f)) g.DrawPath(p, rp);
                }
            }
            g.CompositingMode = CompositingMode.SourceOver;
            DrawCard(g, st, W, H, pulse);
        }
        Push();
    }

    void DrawCard(Graphics g, TourStep st, int W, int H, double pulse)
    {
        const int cw = 350; Font ft = Theme.F(13.5f, true), fb = Theme.F(10f, false), fs = Theme.F(8f, true), fbtn = Theme.F(9.5f, true);
        float bw = cw - 44; SizeF bs = g.MeasureString(st.Body, fb, (int)bw);
        int ch = 18 + 16 + 8 + 28 + 8 + (int)Math.Ceiling(bs.Height) + 20 + 38 + 18;
        Rectangle card;
        if (!hasHole) card = new Rectangle((W - cw) / 2, (H - ch) / 2, cw, ch);
        else
        {
            Rectangle hh = hole; hh.Inflate(10, 10); Rectangle best = Rectangle.Empty;
            Point[] cand = { new Point(hole.X + hole.Width / 2 - cw / 2, hole.Bottom + 18), new Point(hole.X + hole.Width / 2 - cw / 2, hole.Y - 18 - ch),
                             new Point(hole.Right + 18, hole.Y + hole.Height / 2 - ch / 2), new Point(hole.X - 18 - cw, hole.Y + hole.Height / 2 - ch / 2) };
            foreach (Point c in cand)
            {
                Rectangle r = new Rectangle(Math.Max(12, Math.Min(W - cw - 12, c.X)), Math.Max(12, Math.Min(H - ch - 12, c.Y)), cw, ch);
                if (!r.IntersectsWith(hh)) { best = r; break; }
            }
            card = best.IsEmpty ? new Rectangle(Math.Max(12, Math.Min(W - cw - 12, hole.X)), Math.Max(12, H - ch - 12), cw, ch) : best;
        }
        using (GraphicsPath sp = Theme.Round(new Rectangle(card.X - 1, card.Y + 4, card.Width + 2, card.Height + 2), 18))
            for (int k = 3; k >= 1; k--) using (Pen p = new Pen(Color.FromArgb(18, 0, 0, 0), k * 5)) g.DrawPath(p, sp);
        using (GraphicsPath cp = Theme.Round(card, 16))
        {
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, cp);
            using (Pen p = new Pen(Color.FromArgb(150, Theme.AccentHi), 1.5f)) g.DrawPath(p, cp);
        }
        bool hint = DateTime.UtcNow < hintUntil;
        string head = hint ? "JUST A DEMO. PRESS NEXT." : "STEP " + (idx + 1) + " OF " + steps.Length + (st.ClickAdvance ? "   -   CLICK THE HIGHLIGHT" : "");
        using (SolidBrush b = new SolidBrush(hint ? Theme.Amber : Theme.AccentHi)) g.DrawString(head, fs, b, card.X + 22, card.Y + 18);
        using (SolidBrush b = new SolidBrush(Color.White)) g.DrawString(st.Title, ft, b, new RectangleF(card.X + 22, card.Y + 42, bw, 30));
        using (SolidBrush b = new SolidBrush(Color.FromArgb(205, 214, 235))) g.DrawString(st.Body, fb, b, new RectangleF(card.X + 22, card.Y + 78, bw, bs.Height + 4));
        int by = card.Bottom - 18 - 38; bool last = idx == steps.Length - 1;
        rNext = new Rectangle(card.Right - 22 - (last ? 130 : 96), by, last ? 130 : 96, 38);
        rBack = idx > 0 ? new Rectangle(rNext.X - 8 - 80, by, 80, 38) : Rectangle.Empty;
        rSkip = last ? Rectangle.Empty : new Rectangle(card.X + 22, by, 80, 38);
        Btn(g, rNext, last ? "Finish" : "Next", true, fbtn);
        if (!rBack.IsEmpty) Btn(g, rBack, "Back", false, fbtn);
        if (!rSkip.IsEmpty)
        {
            using (StringFormat sf = new StringFormat { LineAlignment = StringAlignment.Center }) using (SolidBrush b = new SolidBrush(rSkip.Contains(mouse) ? Color.White : Theme.Muted))
                g.DrawString("Skip tour", Theme.F(9f, false), b, rSkip, sf);
        }
    }
    void Btn(Graphics g, Rectangle r, string t, bool primary, Font f)
    {
        bool hov = r.Contains(mouse);
        using (GraphicsPath p = Theme.Round(r, 10))
        {
            using (SolidBrush b = new SolidBrush(primary ? (hov ? Theme.AccentHi : Theme.Accent) : (hov ? Theme.Tint(Theme.AccentHi, 40) : Theme.Side))) g.FillPath(b, p);
            if (!primary) using (Pen pn = new Pen(Theme.Border)) g.DrawPath(pn, p);
        }
        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) using (SolidBrush b = new SolidBrush(Color.White)) g.DrawString(t, f, b, r, sf);
    }

    void Push()
    {
        IntPtr scr = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(scr), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
        try
        {
            Size sz = new Size(bmp.Width, bmp.Height); Point src = Point.Empty, dst = Location; BLEND bl = new BLEND { Op = 0, Flags = 0, Alpha = 255, Format = 1 };
            UpdateLayeredWindow(Handle, scr, ref dst, ref sz, mem, ref src, 0, ref bl, 2);
        }
        finally { SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, scr); }
    }

    protected override void OnMouseMove(MouseEventArgs e) { mouse = e.Location; Cursor = rNext.Contains(mouse) || rBack.Contains(mouse) || rSkip.Contains(mouse) ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (rNext.Contains(e.Location)) Go(idx + 1);
            else if (!rBack.IsEmpty && rBack.Contains(e.Location)) Go(idx - 1);
            else if (!rSkip.IsEmpty && rSkip.Contains(e.Location)) Finish();
            else if (hasHole && steps[idx].Blocked && hole.Contains(e.Location)) hintUntil = DateTime.UtcNow.AddSeconds(2.5);
        }
        base.OnMouseDown(e);
    }
    protected override bool ProcessCmdKey(ref Message m, Keys k)
    {
        if (k == Keys.Escape) { Finish(); return true; }
        if (k == Keys.Right || k == Keys.Enter) { Go(idx + 1); return true; }
        if (k == Keys.Left) { if (idx > 0) Go(idx - 1); return true; }
        return base.ProcessCmdKey(ref m, k);
    }
    protected override void Dispose(bool d) { if (d) { tm.Dispose(); if (bmp != null) bmp.Dispose(); } base.Dispose(d); }
}

partial class Program
{
    static Control tAddAcct, tAddGame, tLaunch, tArr;   // set where the buttons are built, so the tour can find them
    static TourOverlay tour;

    static TourStep[] TourSteps()
    {
        return new TourStep[] {
            new TourStep { Page = 0, Title = "Welcome to MultiRbx", Body = "Here is a quick tour. The app will dim and one thing at a time lights up. Nothing gets added or launched, so just click along." },
            new TourStep { Page = 0, Target = delegate { return navs[1]; }, ClickAdvance = true, Title = "Accounts", Body = "This is where your Roblox accounts live. Click Accounts to open it." },
            new TourStep { Page = 1, Target = delegate { return tAddAcct; }, Blocked = true, Title = "Add an account", Body = "This opens a Roblox sign-in window. You do it once per account. We will skip it for now, it is only a demo." },
            new TourStep { Page = 1, Target = delegate { return navs[2]; }, ClickAdvance = true, Title = "Games", Body = "Next, the Games tab. Click it." },
            new TourStep { Page = 2, Target = delegate { return tAddGame; }, Blocked = true, Title = "Add a game", Body = "Paste a game link or Place ID here. Or turn on Auto-add games in Settings and games add themselves when an account joins." },
            new TourStep { Page = 2, Target = delegate { return navs[0]; }, ClickAdvance = true, Title = "Back to the Dashboard", Body = "Click Dashboard to see the quick controls." },
            new TourStep { Page = 0, Target = delegate { return tLaunch; }, Blocked = true, Title = "Launch Selected", Body = "Tick your accounts, then this launches them all at once, each in its own Roblox window." },
            new TourStep { Page = 0, Target = delegate { return tArr; }, Blocked = true, Title = "Arrange windows", Body = "Lines every Roblox window up neatly on your screen. Pick the layout in Settings." },
            new TourStep { Page = 0, Target = delegate { return lockCard; }, Title = "Multi-instance", Body = "This needs to say Active to run several accounts. If it says OFF, click Take over (it closes Roblox) and then launch." },
            new TourStep { Page = 0, Target = delegate { return navs[3]; }, ClickAdvance = true, Title = "Playtime", Body = "Playtime counts itself, and Wrapped turns it into a story you can share. Click Playtime to open it." },
            new TourStep { Page = 3, Target = delegate { return navs[6]; }, ClickAdvance = true, Title = "Codes", Body = "When you join a game, MultiRbx quietly looks for its working codes and lets you know. Click Codes to open it." },
            new TourStep { Page = 6, Target = delegate { return navs[5]; }, ClickAdvance = true, Title = "Settings", Body = "Launch options, notifications and this tour live here. Click Settings." },
            new TourStep { Page = 5, Title = "You're all set!", Body = "MultiRbx updates itself: a banner appears when a new version is out. Closing the window keeps playtime counting in the tray. Replay this tour any time from Settings > Show tutorial." } };
    }

    static void ShowTutorial()
    {
        if (tour != null && !tour.IsDisposed) return;
        tour = new TourOverlay(form, TourSteps(), delegate(int p) { if (curPage != p) ShowPage(p); }, delegate
        {
            if (Environment.GetEnvironmentVariable("MULTIRBX_TEST") != "1") { S.TutorialDone = true; SaveSettings(); }
            tour = null;
        });
        tour.Begin();
    }

    // everyone gets the tour once on first run (replayable from Settings)
    static void MaybeShowTutorial()
    {
        bool force = Environment.GetEnvironmentVariable("MULTIRBX_TUTORIAL") == "1";
        if (force || !S.TutorialDone) ShowTutorial();
    }
}

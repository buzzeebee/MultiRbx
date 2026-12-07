// The in-game panel window. Drawn by hand like the rest of MultiRbx; it only draws and reports clicks,
// everything it does goes through the callbacks Program sets (see Overlay.cs).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

enum PanelMode { Cards, Codes, Settings }
class CodeRow { public string Code, Tag, Reward; public bool Used; }
class CodesPage { public string Game = "", Note = ""; public List<CodeRow> Rows = new List<CodeRow>(); }

class OverlayPanel : Form
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    struct RECT { public int L, T, R, B; }

    public Func<List<Account>> Accounts; public Func<Account> Main;
    public Action<Account> OnPlay, OnLeave; public Action OnJoinAll, OnCopyLink, OnManage, OnLeaveAll;
    public Func<Account, CodesPage> CodesFor; public Action<string> OnCopyCode; public Action<int> OnTimerPlace;   // corner 0 TL 1 TR 2 BL 3 BR, -1 = reset
    public Action<bool> OnSettingChanged;   // true = save now (mouse released / toggle), false = live change while a slider moves
    public Image Logo; public Point? ForceAt; public PanelMode Mode = PanelMode.Cards;
    double MaxOp { get { return OverlayLogic.ClampAlpha(S.OverlayAlpha) / 100.0; } }
    public void ApplyOpacity() { if (anim == null || !anim.Enabled) Opacity = MaxOp; }
    bool pinned;
    // pinned = stays up through Esc and Home and never takes the game's keys (OverlayHook reads PanelPinned); unpin or X to close
    public bool Pinned { get { return pinned; } set { pinned = value; OverlayHook.PanelPinned = value; } }
    public bool IsOpen { get { return Visible && !closing; } }

    const int HeaderH = 60, BarH = 70, CardH = 92, Gap = 12, Pad = 16;
    IntPtr rb = IntPtr.Zero; string msg = ""; Color msgCol = Theme.Red; DateTime msgUntil = DateTime.MinValue;
    Size regionSize; bool collapsed, listMode, activatedOnce; int rowOffset; Point mouse = new Point(-1, -1);
    readonly List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>();
    List<Account> view = new List<Account>(); int total;
    TextBox search; Timer tick; Rectangle searchBox;
    int codeOff; Action<int> sliderDrag; CodesPage codesPage;
    readonly List<KeyValuePair<Rectangle, Action<int>>> sliders = new List<KeyValuePair<Rectangle, Action<int>>>();
    int PageH { get { return 2 * CardH + Gap; } }   // Codes and Settings pages are two card rows tall, whatever the account count
    int Cols { get { return listMode ? 1 : 3; } }
    int VisRows { get { return listMode ? Math.Min(6, Math.Max(1, view.Count)) : Math.Min(2, Math.Max(1, (view.Count + 2) / 3)); } }
    public bool HasSearch { get { return false; } }   // a text box needs keyboard focus, which the panel never takes

    public OverlayPanel()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Bg; DoubleBuffered = true; KeyPreview = true;
        search = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Row, ForeColor = Theme.Text, Font = Theme.F10, Visible = false };
        search.TextChanged += delegate { rowOffset = 0; Rebuild(); };
        search.HandleCreated += delegate { SendMessage(search.Handle, 0x1501, (IntPtr)1, "Search accounts..."); };   // EM_SETCUEBANNER
        Controls.Add(search);
        tick = new Timer { Interval = 600 };
        tick.Tick += delegate
        {
            if (!Visible) return;
            if (msg.Length > 0 && DateTime.Now > msgUntil) msg = "";
            // the player alt-tabbed or closed the game: an unpinned panel goes away (two checks in a row, so a focus blip does not close it)
            if (rb != IntPtr.Zero && !Pinned && OverlayHook.RobloxWindow() == IntPtr.Zero) { if (++missed >= 2) { Dismiss(); return; } } else missed = 0;
            Rebuild();
        };
    }

    // The panel never takes focus: the game stays the foreground window (so fullscreen games do not minimize and other overlays
    // such as Discord's stay up). Keys reach it through OverlayHook (HandleKey), the mouse works as long as the game frees the cursor.
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8; return cp; } }   // NOACTIVATE | TOOLWINDOW | TOPMOST
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int h2, uint flags);
    int missed, finalTop, bottomEdge; bool closing; Timer anim; DateTime animStart; const int SlideIn = 28, SlideOut = 14, InMs = 190, OutMs = 120;

    // ---- open / close
    public void Open(IntPtr robloxWindow)
    {
        rb = robloxWindow; rowOffset = 0; codeOff = 0; Mode = PanelMode.Cards; search.Text = ""; closing = false; if (anim != null) anim.Stop();
        Rectangle rect = Rectangle.Empty; RECT r; bool got = false;
        if (rb != IntPtr.Zero && (got = GetWindowRect(rb, out r))) rect = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        Screen scr = rect.IsEmpty ? Screen.PrimaryScreen : Screen.FromRectangle(rect);   // the monitor the game is on, not the game window
        Width = Math.Max(600, Math.Min(1180, Math.Min((int)(scr.Bounds.Width * 0.92), scr.Bounds.Width - 20))); Height = 0; bottomEdge = 0; Rebuild();
        Point p = ForceAt ?? OverlayLogic.PanelPos(scr.Bounds, scr.WorkingArea, rect, Width, Height);
        Left = p.X; finalTop = p.Y; bottomEdge = p.Y + Height; Top = S.OverlayAnim ? finalTop + SlideIn : finalTop;
        missed = 0; tick.Start(); Opacity = S.OverlayAnim ? 0 : MaxOp; Show(); OverlayHook.PanelOpen = true;
        SetWindowPos(Handle, (IntPtr)(-1), Left, Top, Width, Height, 0x10 | 0x40);   // HWND_TOPMOST, NOACTIVATE | SHOWWINDOW
        if (S.OverlayAnim) StartAnim();
        Program.OverlayDiag("open: roblox=" + (rb != IntPtr.Zero) + " rect=" + rect + " monitor=" + scr.Bounds + " panel=" + Bounds + " visible=" + Visible);
    }

    void StartAnim()
    {
        if (anim == null) { anim = new Timer { Interval = 15 }; anim.Tick += delegate { Step(); }; }
        animStart = DateTime.UtcNow; anim.Start();
    }

    // pop-up: slides up and fades in; closing fades out. Both ease out.
    void Step()
    {
        double ms = (DateTime.UtcNow - animStart).TotalMilliseconds, t = ms / (closing ? OutMs : InMs), e = OverlayLogic.Ease(t);
        if (closing) { Opacity = MaxOp * (1 - e); Top = finalTop + (int)(SlideOut * e); }
        else { Opacity = MaxOp * e; Top = finalTop + (int)(SlideIn * (1 - e)); }
        if (t < 1) return;
        anim.Stop();
        if (closing) { closing = false; tick.Stop(); Hide(); Opacity = MaxOp; }
        else { Opacity = MaxOp; Top = finalTop; }
    }

    public void Dismiss()
    {
        if (sliderDrag != null) { sliderDrag = null; if (OnSettingChanged != null) OnSettingChanged(true); }
        OverlayHook.PanelOpen = false; if (!Visible || closing) return;
        if (!S.OverlayAnim) { tick.Stop(); Hide(); return; }
        closing = true; StartAnim();
    }

    // X: close for good, even when pinned
    public void CloseAndUnpin() { Pinned = false; Dismiss(); }

    // keys the hook forwards while the panel is open and unpinned (it swallowed them, so the game does not also act on them)
    public void HandleKey(int vk)
    {
        if (Pinned) return;
        if (vk == 0x1B || vk == S.OverlayKey) { Dismiss(); return; }
        if (vk == 0x0D) { if (OnJoinAll != null) OnJoinAll(); return; }
        int n = vk >= 0x31 && vk <= 0x39 ? vk - 0x31 : vk >= 0x61 && vk <= 0x69 ? vk - 0x61 : -1;
        if (n >= 0 && n < view.Count && OnPlay != null) OnPlay(view[n]);
    }

    public void AfterAction() { if (!Pinned && S.OverlayAutoClose) Dismiss(); }

    public void Say(string s, bool error)
    {
        msg = s; msgCol = error ? Theme.Red : Theme.Green; msgUntil = DateTime.Now.AddSeconds(6); Rebuild();
    }


    // ---- state -> size
    void Rebuild()
    {
        List<Account> all = Accounts != null ? Accounts() : new List<Account>(); total = all.Count;
        string q = search.Text.Trim().ToLowerInvariant();
        view = q.Length == 0 ? all : all.FindAll(delegate(Account a) { return a.Name.ToLowerInvariant().Contains(q); });
        Account mn = Main != null ? Main() : null;   // the main is always the first card, top left
        long[] ids = new long[view.Count]; for (int i = 0; i < ids.Length; i++) ids[i] = view[i].Id;
        int[] ord = OverlayLogic.MainFirst(mn != null ? mn.Id : 0, ids); List<Account> sorted = new List<Account>();
        foreach (int i in ord) sorted.Add(view[i]); view = sorted;
        int maxOff = Math.Max(0, (view.Count + Cols - 1) / Cols - VisRows); if (rowOffset > maxOff) rowOffset = maxOff;
        int body = Mode == PanelMode.Cards ? VisRows * CardH + (VisRows - 1) * Gap : PageH;
        int h = HeaderH + (msg.Length > 0 ? 30 : 0) + (collapsed ? 0 : body + Pad) + BarH;
        if (Height != h)
        {
            Height = h;
            if (bottomEdge != 0) { finalTop = bottomEdge - h; if (anim == null || !anim.Enabled) Top = finalTop; }   // the bottom edge stays put when the panel grows or shrinks
        }
        if (Region == null || regionSize != Size)   // rebuilt only when the size changes: this runs every 600 ms
        {
            Region old = Region; using (GraphicsPath rp = Theme.Round(new Rectangle(0, 0, Width, Height), 18)) Region = new Region(rp);
            regionSize = Size; if (old != null) old.Dispose();
        }
        search.Visible = HasSearch;
        if (Mode == PanelMode.Codes) codesPage = CodesFor != null ? CodesFor(mn) : null;
        Invalidate();
    }

    // ---- drawing
    static void T(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags fl)
    {
        TextRenderer.DrawText(g, s, f, r, c, fl | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
    const TextFormatFlags L = TextFormatFlags.Left | TextFormatFlags.VerticalCenter, C = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;

    void Hit(Rectangle r, Action a) { hits.Add(new KeyValuePair<Rectangle, Action>(r, a)); }
    bool Hov(Rectangle r) { return r.Contains(mouse); }

    void Btn(Graphics g, Rectangle r, string text, string glyph, bool on, Action a)
    {
        Color bg = on ? Theme.Accent : (Hov(r) ? Theme.Hover : Theme.Row);
        using (GraphicsPath p = Theme.Round(r, 12)) { using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, p); using (Pen pe = new Pen(Theme.Border)) g.DrawPath(pe, p); }
        int x = r.X + 16;
        if (glyph != null) { Theme.DrawIcon(g, glyph, 12f, Theme.Text, new Rectangle(x, r.Y, 22, r.Height)); x += 30; }
        T(g, text, Theme.F95b, Theme.Text, new Rectangle(x, r.Y, r.Right - x - 8, r.Height), L);
        Hit(r, a);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); hits.Clear(); sliders.Clear();
        Rectangle all = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath bp = Theme.Round(all, 18)) { using (SolidBrush b = new SolidBrush(Theme.Bg)) g.FillPath(b, bp); using (Pen pe = new Pen(Theme.Border, 1.5f)) g.DrawPath(pe, bp); }
        DrawHeader(g);
        int y = HeaderH;
        if (msg.Length > 0) { T(g, msg, Theme.F95b, msgCol, new Rectangle(Pad + 4, y - 2, Width - 2 * Pad, 28), L); y += 30; }
        if (!collapsed) { if (Mode == PanelMode.Codes) DrawCodes(g, y); else if (Mode == PanelMode.Settings) DrawSettings(g, y); else DrawCards(g, y); }
        DrawBar(g, Height - BarH);
    }

    void DrawHeader(Graphics g)
    {
        int x = Pad;
        if (Logo != null) { lock (Theme.ImgLock) g.DrawImage(Logo, new Rectangle(x, 14, 34, 34)); }
        int mw = TextRenderer.MeasureText(g, "Multi", Theme.F13b, new Size(200, 40), TextFormatFlags.NoPadding).Width;
        T(g, "Multi", Theme.F13b, Theme.Text, new Rectangle(x + 44, 12, mw + 2, 38), L);
        T(g, "Rbx", Theme.F13b, Theme.AccentHi, new Rectangle(x + 44 + mw - 2, 12, 50, 38), L);
        x += 188; g.DrawLine(Pens.DimGray, x - 12, 16, x - 12, 44);
        Rectangle pill = new Rectangle(x, 14, 150, 32);
        using (GraphicsPath p = Theme.Round(pill, 16)) using (SolidBrush b = new SolidBrush(Theme.Row)) g.FillPath(b, p);
        using (SolidBrush b = new SolidBrush(Theme.Green)) g.FillEllipse(b, pill.X + 14, pill.Y + 11, 10, 10);
        T(g, total + (total == 1 ? " Account" : " Accounts"), Theme.F95b, Theme.Text, new Rectangle(pill.X + 32, pill.Y, 110, 32), L);
        int right = Width - Pad;
        Rectangle close = new Rectangle(right - 36, 12, 36, 36); right -= 46;
        Rectangle gear = new Rectangle(right - 36, 12, 36, 36); right -= 46;
        Rectangle lst = new Rectangle(right - 36, 12, 36, 36); right -= 46;
        Rectangle grd = new Rectangle(right - 36, 12, 36, 36); right -= 46;
        Theme.DrawIcon(g, Theme.Cancel, 13f, Hov(close) ? Theme.Red : Theme.Text, close); Hit(close, delegate { CloseAndUnpin(); });
        Theme.DrawIcon(g, Theme.Gear, 13f, Hov(gear) || Mode == PanelMode.Settings ? Theme.AccentHi : Theme.Text, gear); Hit(gear, delegate { SetMode(PanelMode.Settings); });
        Color lc = listMode ? Theme.AccentHi : Theme.Muted, gc = listMode ? Theme.Muted : Theme.AccentHi;
        using (Pen pe = new Pen(lc, 2f)) for (int k = 0; k < 3; k++) g.DrawLine(pe, lst.X + 9, lst.Y + 10 + k * 8, lst.Right - 9, lst.Y + 10 + k * 8);
        using (SolidBrush b = new SolidBrush(gc)) for (int k = 0; k < 4; k++) g.FillRectangle(b, grd.X + 9 + (k % 2) * 10, grd.Y + 9 + (k / 2) * 10, 8, 8);
        Hit(lst, delegate { listMode = true; rowOffset = 0; Mode = PanelMode.Cards; Rebuild(); }); Hit(grd, delegate { listMode = false; rowOffset = 0; Mode = PanelMode.Cards; Rebuild(); });
        if (!listMode) using (Pen pe = new Pen(Theme.AccentHi, 2f)) g.DrawLine(pe, grd.X + 6, grd.Bottom, grd.Right - 6, grd.Bottom); else using (Pen pe = new Pen(Theme.AccentHi, 2f)) g.DrawLine(pe, lst.X + 6, lst.Bottom, lst.Right - 6, lst.Bottom);
        int sx = x + 170, sw = right - sx - 6;
        if (HasSearch && sw > 120)
        {
            searchBox = new Rectangle(sx, 12, sw, 36);
            using (GraphicsPath p = Theme.Round(searchBox, 18)) { using (SolidBrush b = new SolidBrush(Theme.Row)) g.FillPath(b, p); using (Pen pe = new Pen(Theme.Border)) g.DrawPath(pe, p); }
            Theme.DrawIcon(g, Theme.Search, 12f, Theme.Muted, new Rectangle(searchBox.X + 10, searchBox.Y, 28, 36));
            search.SetBounds(searchBox.X + 44, searchBox.Y + 9, searchBox.Width - 60, 20);
        }
    }

    void DrawCards(Graphics g, int top)
    {
        Account main = Main != null ? Main() : null; int cw = (Width - 2 * Pad - (Cols - 1) * Gap) / Cols;
        if (view.Count == 0) { T(g, total == 0 ? "No accounts yet. Add one in MultiRbx." : "No account matches that.", Theme.F10, Theme.Muted, new Rectangle(Pad, top, Width - 2 * Pad, CardH), C); return; }
        for (int i = 0; i < VisRows * Cols; i++)
        {
            int idx = rowOffset * Cols + i; if (idx >= view.Count) break;
            Account a = view[idx]; bool isMain = main != null && a.Id == main.Id;
            Rectangle r = new Rectangle(Pad + (i % Cols) * (cw + Gap), top + (i / Cols) * (CardH + Gap), cw, CardH);
            Rel rel = OverlayLogic.Relation(a.PType, a.GameKey, main != null ? main.GameKey : "", Program.IsJoining(a));
            Color sc = rel == Rel.YourServer ? Theme.Green : rel == Rel.OtherGame || rel == Rel.Joining ? Theme.Amber : rel == Rel.Online ? Theme.Blue : Theme.Muted;
            string label = isMain && a.PType == 2 ? "In game" : OverlayLogic.Label(rel);
            if (isMain && a.PType == 2) sc = Theme.Green;
            using (GraphicsPath p = Theme.Round(r, 16))
            {
                using (SolidBrush b = new SolidBrush(Hov(r) ? Theme.Hover : Theme.Card)) g.FillPath(b, p);
                using (Pen pe = new Pen(isMain ? Theme.AccentHi : Theme.Border, isMain ? 2f : 1f)) g.DrawPath(pe, p);
            }
            Rectangle av = new Rectangle(r.X + 16, r.Y + (CardH - 58) / 2, 58, 58);
            Image im = a.Avatar ?? Theme.DefaultAvatar(a.Name);
            GraphicsState st = g.Save(); using (GraphicsPath cp = new GraphicsPath()) { cp.AddEllipse(av); g.SetClip(cp); lock (Theme.ImgLock) g.DrawImage(im, av); } g.Restore(st);
            int tx = av.Right + 14;
            T(g, a.Name, Theme.F12b, Theme.Text, new Rectangle(tx, r.Y + 20, r.Width - (tx - r.X) - (isMain ? 76 : 150), 26), L);
            using (SolidBrush b = new SolidBrush(sc)) g.FillEllipse(b, tx, r.Y + 56, 10, 10);
            T(g, label, Theme.F9, sc, new Rectangle(tx + 16, r.Y + 50, 130, 22), L);
            if (a.PType == 2 && a.Since != DateTime.MinValue)   // time in the current game, from presence
            {
                int lw = TextRenderer.MeasureText(g, label, Theme.F9, new Size(200, 22), TextFormatFlags.NoPadding).Width;
                T(g, OverlayLogic.SessionShort((DateTime.UtcNow - a.Since).TotalSeconds), Theme.F8, Theme.Muted, new Rectangle(tx + 16 + lw + 8, r.Y + 50, 50, 22), L);
            }
            if (idx < 9) T(g, (idx + 1).ToString(), Theme.F8, Theme.Muted, new Rectangle(r.Right - 18, r.Y + 6, 12, 14), C);
            Rectangle play = new Rectangle(r.Right - 62, r.Y + (CardH - 44) / 2, 44, 44);
            Color pbg = isMain ? Theme.Accent : (Hov(play) ? Theme.AccentHi : Theme.Row);
            using (GraphicsPath pp = Theme.Round(play, 12)) using (SolidBrush b = new SolidBrush(pbg)) g.FillPath(b, pp);
            Theme.DrawIcon(g, Theme.Play, 13f, Theme.Text, play);
            Account ca = a; Hit(play, delegate { if (OnPlay != null) OnPlay(ca); });
            Rectangle crown = new Rectangle(av.X - 4, av.Y - 6, 24, 19);   // sits on the avatar's corner so long names never run into it
            if (isMain || Hov(r)) { DrawCrown(g, crown, isMain ? Theme.Amber : Theme.Muted); Hit(crown, delegate { Program.SetMain(ca); Rebuild(); }); }
            if (!isMain)
            {
                Rectangle tk = new Rectangle(play.X - 34, r.Y + 14, 24, 24); bool on = Program.InFarm(a);
                using (GraphicsPath tp = Theme.Round(tk, 7)) { using (SolidBrush b = new SolidBrush(on ? Theme.Accent : Theme.Row)) g.FillPath(b, tp); using (Pen pe = new Pen(on ? Theme.AccentHi : Theme.Border)) g.DrawPath(pe, tp); }
                if (on) Theme.DrawIcon(g, Theme.Check, 10f, Theme.Text, tk);
                Hit(tk, delegate { Program.SetFarm(ca, !Program.InFarm(ca)); Invalidate(); });
                if (a.PType == 2 || a.Pid != 0)   // something to leave: the alt is in a game or has a Roblox window we launched
                {
                    Rectangle lv = new Rectangle(play.X - 68, r.Y + 52, 58, 26);
                    using (GraphicsPath lp = Theme.Round(lv, 13)) using (SolidBrush b = new SolidBrush(Hov(lv) ? Color.FromArgb(120, 248, 100, 100) : Color.FromArgb(55, 248, 100, 100))) g.FillPath(b, lp);
                    T(g, "Leave", Theme.F85b, Theme.Red, lv, C);
                    Hit(lv, delegate { if (OnLeave != null) OnLeave(ca); });
                }
            }
        }
    }

    static void DrawCrown(Graphics g, Rectangle r, Color c)
    {
        PointF[] pts = { new PointF(r.X, r.Bottom), new PointF(r.X, r.Y + 4), new PointF(r.X + r.Width * 0.27f, r.Y + 9), new PointF(r.X + r.Width * 0.5f, r.Y),
            new PointF(r.X + r.Width * 0.73f, r.Y + 9), new PointF(r.Right, r.Y + 4), new PointF(r.Right, r.Bottom) };
        using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, pts);
    }

    void DrawBar(Graphics g, int y)
    {
        Rectangle join = new Rectangle(Pad, y + 12, 250, 46);
        using (GraphicsPath p = Theme.Round(join, 23)) { using (SolidBrush b = new SolidBrush(Hov(join) ? Theme.Hover : Theme.Row)) g.FillPath(b, p); using (Pen pe = new Pen(Theme.Border)) g.DrawPath(pe, p); }
        Theme.DrawIcon(g, Theme.People, 14f, Theme.Text, new Rectangle(join.X + 14, join.Y, 34, 46));
        T(g, "Join All", Theme.F12b, Theme.Text, new Rectangle(join.X + 60, join.Y, 100, 46), L);
        Rectangle pb = new Rectangle(join.Right - 56, join.Y + 5, 36, 36);
        using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, pb);
        Theme.DrawIcon(g, Theme.Play, 11f, Theme.Text, pb);
        Hit(join, delegate { if (OnJoinAll != null) OnJoinAll(); });
        int x = join.Right + 20; g.DrawLine(Pens.DimGray, x, y + 18, x, y + 52); x += 20;
        T(g, "Quick Actions:", Theme.F9, Theme.Muted, new Rectangle(x, y + 12, 110, 46), L); x += 118;
        Btn(g, new Rectangle(x, y + 12, 124, 46), "Copy Link", Theme.Add, false, delegate { if (OnCopyLink != null) OnCopyLink(); }); x += 132;
        Btn(g, new Rectangle(x, y + 12, 106, 46), "Codes", Theme.Bolt, Mode == PanelMode.Codes, delegate { SetMode(PanelMode.Codes); }); x += 114;
        Btn(g, new Rectangle(x, y + 12, 114, 46), "Manage", Theme.People, false, delegate { if (OnManage != null) OnManage(); }); x += 122;
        Btn(g, new Rectangle(x, y + 12, 112, 46), Pinned ? "Pinned" : "Pin", Theme.Layout, Pinned, delegate { Pinned = !Pinned; Invalidate(); }); x += 120;
        Btn(g, new Rectangle(x, y + 12, 124, 46), "Leave All", Theme.Cancel, false, delegate { if (OnLeaveAll != null) OnLeaveAll(); }); x += 132;
        Rectangle col = new Rectangle(Width - Pad - 46, y + 12, 46, 46);
        if (col.X > x)
        {
            using (GraphicsPath p = Theme.Round(col, 14)) { using (SolidBrush b = new SolidBrush(Hov(col) ? Theme.Hover : Theme.Row)) g.FillPath(b, p); using (Pen pe = new Pen(Theme.Border)) g.DrawPath(pe, p); }
            Theme.DrawIcon(g, Theme.Chevron, 11f, Theme.Text, col); Hit(col, delegate { collapsed = !collapsed; Rebuild(); });
        }
    }


    // ---- pages
    void SetMode(PanelMode m) { Mode = Mode == m ? PanelMode.Cards : m; rowOffset = 0; codeOff = 0; Rebuild(); }

    const int CodeCols = 2, CodeRowsVis = 4, CodeRowH = 40;
    void DrawCodes(Graphics g, int top)
    {
        CodesPage pg = codesPage; int w = Width - 2 * Pad;
        string title = pg != null && pg.Game.Length > 0 ? "Codes for " + pg.Game : "Codes";
        T(g, title, Theme.F10, Theme.Text, new Rectangle(Pad + 4, top, w, 26), L);
        if (pg == null || pg.Rows.Count == 0)
        {
            T(g, pg != null && pg.Note.Length > 0 ? pg.Note : "No codes to show.", Theme.F10, Theme.Muted, new Rectangle(Pad, top + 30, w, 100), C); return;
        }
        int cw = (w - Gap) / CodeCols, n = pg.Rows.Count;
        for (int i = 0; i < CodeCols * CodeRowsVis; i++)
        {
            int idx = codeOff + i; if (idx >= n) break;
            CodeRow cr = pg.Rows[idx];
            Rectangle r = new Rectangle(Pad + (i % CodeCols) * (cw + Gap), top + 30 + (i / CodeCols) * (CodeRowH + 2), cw, CodeRowH);
            using (GraphicsPath p = Theme.Round(r, 10)) using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            Color tc = cr.Used ? Theme.Muted : cr.Tag == "Working" ? Theme.Green : cr.Tag == "Expired" ? Theme.Red : Theme.Amber;
            T(g, cr.Code, Theme.F10, cr.Used ? Theme.Muted : Theme.Text, new Rectangle(r.X + 12, r.Y, 150, r.Height), L);
            T(g, cr.Used ? "Used" : cr.Tag, Theme.F85b, tc, new Rectangle(r.X + 166, r.Y, 62, r.Height), L);
            T(g, cr.Reward ?? "", Theme.F9, Theme.Muted, new Rectangle(r.X + 232, r.Y, r.Width - 232 - 78, r.Height), L);
            Rectangle cb = new Rectangle(r.Right - 68, r.Y + 7, 58, 26);
            using (GraphicsPath p = Theme.Round(cb, 13)) using (SolidBrush b = new SolidBrush(Hov(cb) ? Theme.AccentHi : Theme.Accent)) g.FillPath(b, p);
            T(g, "Copy", Theme.F85b, Theme.Text, cb, C);
            string code = cr.Code; Hit(cb, delegate { if (OnCopyCode != null) OnCopyCode(code); });
        }
        if (n > CodeCols * CodeRowsVis) T(g, (codeOff + 1) + "-" + Math.Min(n, codeOff + CodeCols * CodeRowsVis) + " of " + n + "  (scroll)", Theme.F8, Theme.Muted, new Rectangle(Width - Pad - 220, top, 216, 26), TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }

    void Toggle(Graphics g, Rectangle r, string label, bool on, Action<bool> set)
    {
        T(g, label, Theme.F95b, Theme.Text, new Rectangle(r.X, r.Y, r.Width - 60, r.Height), L);
        Rectangle t = new Rectangle(r.Right - 48, r.Y + (r.Height - 22) / 2, 44, 22);
        using (GraphicsPath p = Theme.Round(t, 11)) using (SolidBrush b = new SolidBrush(on ? Theme.Accent : Theme.Row)) g.FillPath(b, p);
        using (SolidBrush b = new SolidBrush(Theme.Text)) g.FillEllipse(b, on ? t.Right - 20 : t.X + 2, t.Y + 2, 18, 18);
        Hit(r, delegate { set(!on); if (OnSettingChanged != null) OnSettingChanged(true); Invalidate(); });
    }

    void Slider(Graphics g, Rectangle r, string label, int val, int min, int max, Action<int> set)
    {
        T(g, label, Theme.F95b, Theme.Text, new Rectangle(r.X, r.Y, 150, r.Height), L);
        int left = r.X + 160, wd = r.Width - 160 - 52; int cy = r.Y + r.Height / 2;
        using (SolidBrush b = new SolidBrush(Theme.Row)) g.FillRectangle(b, left, cy - 3, wd, 6);
        int kx = left + (int)((long)wd * (val - min) / (max - min));
        using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, left, cy - 3, kx - left, 6);
        using (SolidBrush b = new SolidBrush(Theme.AccentHi)) g.FillEllipse(b, kx - 8, cy - 8, 16, 16);
        T(g, val + "%", Theme.F9, Theme.Muted, new Rectangle(r.Right - 46, r.Y, 46, r.Height), TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        sliders.Add(new KeyValuePair<Rectangle, Action<int>>(new Rectangle(left - 8, r.Y, wd + 16, r.Height), delegate(int x) { set(OverlayLogic.SliderPct(x, left, wd, min, max)); ApplyOpacity(); if (OnSettingChanged != null) OnSettingChanged(false); Invalidate(); }));
    }

    void Small(Graphics g, Rectangle r, string text, bool on, Action a)
    {
        using (GraphicsPath p = Theme.Round(r, 10)) { using (SolidBrush b = new SolidBrush(on ? Theme.Accent : (Hov(r) ? Theme.Hover : Theme.Row))) g.FillPath(b, p); using (Pen pe = new Pen(Theme.Border)) g.DrawPath(pe, p); }
        T(g, text, Theme.F9, Theme.Text, r, C); Hit(r, delegate { a(); if (OnSettingChanged != null) OnSettingChanged(true); Invalidate(); });
    }

    void DrawSettings(Graphics g, int top)
    {
        int cw = (Width - 2 * Pad - 40) / 2, lx = Pad + 4, rx = Pad + 4 + cw + 40, rh = 32;
        Func<int, int, Rectangle> R = delegate(int x, int row) { return new Rectangle(x, top + row * rh, cw, rh - 2); };
        Slider(g, R(lx, 0), "Panel transparency", OverlayLogic.ClampAlpha(S.OverlayAlpha), 30, 100, delegate(int v) { S.OverlayAlpha = v; });
        Toggle(g, R(lx, 1), "Pop-up animation", S.OverlayAnim, delegate(bool v) { S.OverlayAnim = v; });
        Toggle(g, R(lx, 2), "Close after sending", S.OverlayAutoClose, delegate(bool v) { S.OverlayAutoClose = v; });
        Rectangle hk = R(lx, 3);
        T(g, "Open key", Theme.F95b, Theme.Text, new Rectangle(hk.X, hk.Y, 150, hk.Height), L);
        Small(g, new Rectangle(hk.X + 160, hk.Y + 2, 30, hk.Height - 4), "<", false, delegate { S.OverlayKey = OverlayLogic.NextHotkey(S.OverlayKey, -1); });
        T(g, OverlayLogic.HotkeyName(S.OverlayKey), Theme.F95b, Theme.AccentHi, new Rectangle(hk.X + 194, hk.Y, 100, hk.Height), C);
        Small(g, new Rectangle(hk.X + 298, hk.Y + 2, 30, hk.Height - 4), ">", false, delegate { S.OverlayKey = OverlayLogic.NextHotkey(S.OverlayKey, 1); });
        Toggle(g, R(lx, 4), "Session timer window", S.TimerOn, delegate(bool v) { S.TimerOn = v; });
        Toggle(g, R(lx, 5), "Show alts in timer", S.TimerAlts, delegate(bool v) { S.TimerAlts = v; });
        Slider(g, R(rx, 0), "Timer transparency", OverlayLogic.ClampAlpha(S.TimerAlpha), 30, 100, delegate(int v) { S.TimerAlpha = v; });
        Rectangle cr = R(rx, 1);
        T(g, "Timer corner", Theme.F95b, Theme.Text, new Rectangle(cr.X, cr.Y, 150, cr.Height), L);
        string[] cn = { "TL", "TR", "BL", "BR" };
        for (int k = 0; k < 4; k++) { int c = k; Small(g, new Rectangle(cr.X + 160 + k * 50, cr.Y + 2, 44, cr.Height - 4), cn[k], false, delegate { if (OnTimerPlace != null) OnTimerPlace(c); }); }
        Rectangle rs = R(rx, 2);
        T(g, "Timer size", Theme.F95b, Theme.Text, new Rectangle(rs.X, rs.Y, 150, rs.Height), L);
        string[] sn = { "Small", "Mid", "Large" };
        for (int k = 0; k < 3; k++) { int z = k; Small(g, new Rectangle(rs.X + 160 + k * 66, rs.Y + 2, 60, rs.Height - 4), sn[k], S.TimerSize == k, delegate { S.TimerSize = z; }); }
        Rectangle rp = R(rx, 3);
        Small(g, new Rectangle(rp.X + 160, rp.Y + 2, 194, rp.Height - 4), "Reset position", false, delegate { if (OnTimerPlace != null) OnTimerPlace(-1); });
        T(g, "Drag the timer while this panel is open.", Theme.F85b, Theme.Muted, new Rectangle(rx, top + 4 * rh + 4, cw, 24), L);
    }

    // ---- input
    protected override void OnMouseMove(MouseEventArgs e) { mouse = e.Location; if (sliderDrag != null && e.Button == MouseButtons.Left) sliderDrag(e.X); Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Mode == PanelMode.Codes)
        {
            int cn = codesPage != null ? codesPage.Rows.Count : 0;
            codeOff = Math.Max(0, Math.Min(Math.Max(0, cn - CodeCols * CodeRowsVis), codeOff + (e.Delta > 0 ? -CodeCols : CodeCols))); Invalidate(); return;
        }
        if (Mode == PanelMode.Settings) return;
        int step = e.Delta > 0 ? -1 : 1; int max = Math.Max(0, (view.Count + Cols - 1) / Cols - VisRows);
        int n = Math.Max(0, Math.Min(max, rowOffset + step)); if (n != rowOffset) { rowOffset = n; Invalidate(); }
        base.OnMouseWheel(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (sliderDrag != null) { sliderDrag = null; if (OnSettingChanged != null) OnSettingChanged(true); }
        base.OnMouseUp(e);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            foreach (KeyValuePair<Rectangle, Action<int>> sl in sliders) if (sl.Key.Contains(e.Location)) { sliderDrag = sl.Value; sl.Value(e.X); return; }
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Key.Contains(e.Location)) { hits[i].Value(); return; }
        }
        base.OnMouseDown(e);
    }

    protected override void Dispose(bool d) { if (d) tick.Dispose(); base.Dispose(d); }
}

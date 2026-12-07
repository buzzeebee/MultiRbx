// Codes tab: lists the codes found for each game, with Copy, a per-account "Used" mark, and what each code gives.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

class CodesView : Control
{
    public Func<long> Uid; public Func<long, Image> IconOf; public Action<string> Say; public string Info = "";
    int scroll, contentH; Point mouse = new Point(-1, -1); long pendingFocus;
    readonly List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>();
    readonly HashSet<string> open = new HashSet<string>(); readonly HashSet<long> collapsed = new HashSet<long>(), showExp = new HashSet<long>();
    static readonly Font Mono = new Font("Consolas", 11.5f, FontStyle.Bold), Chip = Theme.F(7.5f, true);

    public CodesView() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true); }
    public void FocusGame(long place) { collapsed.Remove(place); pendingFocus = place; Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { SetScroll(scroll - e.Delta / 2); base.OnMouseWheel(e); }
    void SetScroll(int v) { v = Math.Max(0, Math.Min(Math.Max(0, contentH - Height), v)); if (v != scroll) { scroll = v; Invalidate(); } }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        int was = HitAt(mouse); mouse = e.Location; int now = HitAt(mouse); Cursor = now >= 0 ? Cursors.Hand : Cursors.Default; if (now != was) Invalidate(); base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { int i = HitAt(e.Location); if (i >= 0) hits[i].Value(); } base.OnMouseDown(e); }
    int HitAt(Point p) { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Key.Contains(p)) return i; return -1; }
    void Hit(Rectangle r, Action a) { hits.Add(new KeyValuePair<Rectangle, Action>(r, a)); }

    static string Ago(DateTime utc)
    {
        TimeSpan t = DateTime.UtcNow - utc;
        if (t.TotalMinutes < 1) return "just now"; if (t.TotalHours < 1) return (int)t.TotalMinutes + "m ago"; if (t.TotalDays < 1) return (int)t.TotalHours + "h ago"; return (int)t.TotalDays + "d ago";
    }
    static Color StatusColor(string s) { return s == "Working" ? Theme.Green : s == "Expired" ? Theme.Red : Theme.Amber; }
    static int Rank(CodeGame g, CodeItem c, long uid, out string st)
    {
        st = CodeBook.Status(g, c); bool used = uid != 0 && CodeBook.IsUsed(uid, g.Place, c.Code);
        if (st == "Expired") return 3; if (used) return 2; return st == "Working" ? 0 : 1;
    }

    // a small rounded label (status, NEW); returns its width so the next one can follow
    int Pill(Graphics g, int x, int cy, string text, Color tone)
    {
        int w = TextRenderer.MeasureText(text, Chip, new Size(400, 20), TextFormatFlags.NoPadding).Width + 14; Rectangle r = new Rectangle(x, cy - 9, w, 18);
        using (GraphicsPath p = Theme.Round(r, 8)) { using (SolidBrush b = new SolidBrush(Theme.Tint(tone, 36))) g.FillPath(b, p); using (Pen pen = new Pen(Theme.Tint(tone, 130))) g.DrawPath(pen, p); }
        TextRenderer.DrawText(g, text, Chip, r, tone, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        return w + 6;
    }
    void Button(Graphics g, Rectangle r, string text, bool primary, bool on, Action act)
    {
        bool hot = r.Contains(mouse); Color fill = primary ? (hot ? Theme.AccentHi : Theme.Accent) : (hot ? Theme.Hover : Theme.Card);
        using (GraphicsPath p = Theme.Round(r, 8))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            if (!primary) using (Pen pen = new Pen(on ? Theme.Green : Theme.Border)) g.DrawPath(pen, p);
        }
        TextRenderer.DrawText(g, text, Theme.F(9f, true), r, primary ? Color.White : on ? Theme.Green : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        Hit(r, act);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this)); hits.Clear();
        List<CodeGame> games = new List<CodeGame>(); Dictionary<long, List<CodeItem>> items = new Dictionary<long, List<CodeItem>>();
        lock (CodeBook.Sync) foreach (CodeGame cg in CodeBook.Games.Values) { games.Add(cg); items[cg.Place] = new List<CodeItem>(cg.Items); }
        long uid = Uid != null ? Uid() : 0; int W = Width - 12, y = -scroll;
        if (Info.Length > 0) { TextRenderer.DrawText(g, Info, Theme.F(9f, false), new Rectangle(4, y, W, 20), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis); y += 28; }
        if (games.Count == 0)
        {
            TextRenderer.DrawText(g, "No codes yet.", Theme.F(13f, true), new Rectangle(0, Height / 2 - 50, Width, 30), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "Join a game and MultiRbx quietly looks for its codes in the background.\nOr add games on the Games tab and press Check now.", Theme.F(10f, false), new Rectangle(40, Height / 2 - 14, Width - 80, 60), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            contentH = 0; return;
        }
        // games with codes you have not used yet come first
        Dictionary<long, int> unused = new Dictionary<long, int>();
        foreach (CodeGame cg in games) { int n = 0; foreach (CodeItem c in items[cg.Place]) { string s; if (Rank(cg, c, uid, out s) == 0) n++; } unused[cg.Place] = n; }
        games.Sort(delegate(CodeGame a, CodeGame b) { int d = unused[b.Place].CompareTo(unused[a.Place]); return d != 0 ? d : b.Checked.CompareTo(a.Checked); });
        foreach (CodeGame cg in games)
        {
            List<CodeItem> list = items[cg.Place]; int work = 0, fresh = 0, exp = 0;
            Dictionary<CodeItem, string> st = new Dictionary<CodeItem, string>(); Dictionary<CodeItem, int> rk = new Dictionary<CodeItem, int>();
            foreach (CodeItem c in list) { string s; int r = Rank(cg, c, uid, out s); st[c] = s; rk[c] = r; if (r == 0) work++; if (s == "Expired") exp++; else if (c.IsNew) fresh++; }
            list.Sort(delegate(CodeItem a, CodeItem b) { int d = rk[a].CompareTo(rk[b]); if (d != 0) return d; d = b.IsNew.CompareTo(a.IsNew); return d != 0 ? d : b.Active.CompareTo(a.Active); });
            if (pendingFocus == cg.Place) { int target = y + scroll - 4; pendingFocus = 0; scroll = Math.Max(0, target); Invalidate(); return; }   // jump to this game, then repaint

            bool col = collapsed.Contains(cg.Place); Rectangle hr = new Rectangle(0, y, W, 56);
            using (GraphicsPath p = Theme.Round(hr, 12)) { using (SolidBrush b = new SolidBrush(Theme.Row)) g.FillPath(b, p); using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
            Rectangle ic = new Rectangle(12, y + 10, 36, 36); Image im = IconOf != null ? IconOf(cg.Place) : null;
            using (GraphicsPath ip = Theme.Round(ic, 9))
            {
                if (im != null) { GraphicsState gs = g.Save(); g.SetClip(ip, CombineMode.Intersect); lock (Theme.ImgLock) g.DrawImage(im, ic); g.Restore(gs); }
                else using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.ColorFromName(cg.Name), 60))) g.FillPath(b, ip);
            }
            TextRenderer.DrawText(g, cg.Name, Theme.F(11f, true), new Rectangle(58, y + 8, W - 200, 22), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            string sub = (work > 0 ? work + " to use" : "nothing to use") + (fresh > 0 ? "  -  " + fresh + " new" : "") + "  -  checked " + Ago(cg.Checked) + (cg.Sites > 0 ? "  -  " + cg.Sites + " sites" : "");
            TextRenderer.DrawText(g, sub, Theme.F(8.5f, false), new Rectangle(58, y + 30, W - 200, 18), work > 0 ? Theme.Green : Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            // chevron
            int cx = W - 28, cy = y + 28; using (Pen pen = new Pen(Theme.Muted, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            { if (col) g.DrawLines(pen, new Point[] { new Point(cx - 4, cy - 3), new Point(cx, cy + 2), new Point(cx + 4, cy - 3) }); else g.DrawLines(pen, new Point[] { new Point(cx - 4, cy + 3), new Point(cx, cy - 2), new Point(cx + 4, cy + 3) }); }
            long place = cg.Place; Hit(hr, delegate { if (collapsed.Contains(place)) collapsed.Remove(place); else collapsed.Add(place); Invalidate(); });
            y += 62;
            if (col) continue;

            if (list.Count == 0) { TextRenderer.DrawText(g, "No codes found for this game right now.", Theme.F(9.5f, false), new Rectangle(16, y, W - 32, 26), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); y += 34; }
            bool seeExp = showExp.Contains(cg.Place);
            foreach (CodeItem c in list)
            {
                string s = st[c]; bool expired = s == "Expired", used = uid != 0 && CodeBook.IsUsed(uid, cg.Place, c.Code); if (expired && !seeExp) continue;
                string key = cg.Place + "|" + c.Code; bool ex = open.Contains(key); int rh = ex ? 78 : 52; Rectangle rr = new Rectangle(12, y, W - 12, rh);
                using (GraphicsPath p = Theme.Round(rr, 10)) { using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p); using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p); }
                Hit(rr, delegate { if (open.Contains(key)) open.Remove(key); else open.Add(key); Invalidate(); });
                bool dim = expired || used; Color txt = dim ? Theme.Muted : Theme.Text; int mid = y + 26;
                // chevron for the reward drop-down
                int dx = rr.X + 16; using (Pen pen = new Pen(Theme.Muted, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                { if (ex) g.DrawLines(pen, new Point[] { new Point(dx - 4, mid - 2), new Point(dx, mid + 2), new Point(dx + 4, mid - 2) }); else g.DrawLines(pen, new Point[] { new Point(dx - 2, mid - 4), new Point(dx + 2, mid), new Point(dx - 2, mid + 4) }); }
                int tx = rr.X + 34; Size ts = TextRenderer.MeasureText(c.Code, Mono, new Size(600, 30), TextFormatFlags.NoPadding);
                int maxCode = Math.Max(80, W - 12 - 34 - 200 - 190); int cw = Math.Min(ts.Width, maxCode);
                TextRenderer.DrawText(g, c.Code, Mono, new Rectangle(tx, y + 12, cw, 28), txt, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                int px = tx + cw + 10; px += Pill(g, px, mid, s, StatusColor(s));
                if (c.IsNew && !expired) px += Pill(g, px, mid, "NEW", Theme.AccentHi);
                if (used) px += Pill(g, px, mid, "USED", Theme.Muted);
                // right side: Used toggle + Copy
                Rectangle copy = new Rectangle(rr.Right - 14 - 84, y + 11, 84, 30), usedR = new Rectangle(copy.X - 8 - 92, y + 11, 92, 30); string code = c.Code; long pl = cg.Place;
                if (uid != 0) Button(g, usedR, used ? "Used  ✓" : "Mark used", false, used, delegate { CodeBook.SetUsed(uid, pl, code, !used); Invalidate(); });
                Button(g, copy, "Copy", true, false, delegate { try { Clipboard.SetText(code); if (Say != null) Say(code); } catch { } });
                if (ex) TextRenderer.DrawText(g, "Gives:  " + (c.Reward.Length > 0 ? c.Reward : "not listed on the sites"), Theme.F(9f, false), new Rectangle(tx, y + 48, rr.Right - tx - 14, 22), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                y += rh + 6;
            }
            if (exp > 0)
            {
                Rectangle lr = new Rectangle(12, y, 240, 26); long pl2 = cg.Place;
                TextRenderer.DrawText(g, (seeExp ? "Hide " : "Show ") + exp + " expired code" + (exp == 1 ? "" : "s"), Theme.F(9f, true), lr, lr.Contains(mouse) ? Theme.Text : Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                Hit(lr, delegate { if (showExp.Contains(pl2)) showExp.Remove(pl2); else showExp.Add(pl2); Invalidate(); }); y += 30;
            }
            y += 12;
        }
        TextRenderer.DrawText(g, "Working: several sites list it and none say it expired.   Unknown: too few sites to be sure.   Expired: sites list it as expired, or it disappeared.\nCodes are read from public pages, so a code can still fail in game. Redeem them in the game itself. \"Used\" is remembered per account.",
            Theme.F(8.5f, false), new Rectangle(4, y, W - 8, 52), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        contentH = y + scroll + 64; if (scroll > Math.Max(0, contentH - Height)) scroll = Math.Max(0, contentH - Height);
    }
}

partial class Program
{
    const string CodesGlyph = "";
    static CodesView codesView; static FlatBtn codesAcctBtn, codesCheckBtn; static long codesUid; static bool codesBusy; static Action balloonAction;

    static void CLog(string m) { if (Environment.GetEnvironmentVariable("MULTIRBX_TEST") == "1") try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mrx_codes.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + m + Environment.NewLine); } catch { } }
    static long CodesUid()
    {
        List<Account> l = Accts();
        if (codesUid == 0 || !l.Exists(delegate(Account x) { return x.Id == codesUid; })) codesUid = l.Count > 0 ? l[0].Id : 0;
        return codesUid;
    }
    static void RefreshCodes()
    {
        RunUi(delegate
        {
            if (codesView == null) return;
            long u = CodesUid(); Account a = Accts().Find(delegate(Account x) { return x.Id == u; });
            codesAcctBtn.Text = a != null ? "For: " + a.Name : "No account"; codesAcctBtn.Invalidate(); codesView.Invalidate();
        });
    }

    static Panel BuildCodesPage()
    {
        Panel p = new Panel { BackColor = Theme.Bg };
        CardPanel c = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 70, 16, 14) };
        codesView = new CodesView { Dock = DockStyle.Fill, Uid = delegate { return CodesUid(); }, IconOf = IconOf, Say = delegate(string code) { ToastShow("Copied", code + " is on your clipboard. Paste it into the game's code box.", Theme.Green); } };
        c.Controls.Add(codesView);
        c.Controls.Add(IconLabel(CodesGlyph, 13f, Theme.AccentHi, 16, 16)); c.Controls.Add(Title("Codes", 44, 16));
        codesAcctBtn = new FlatBtn("For: ...", false) { Width = 230, Height = 38, Font = Theme.F9, Top = 12 };
        codesCheckBtn = new FlatBtn("Check now", true) { Width = 130, Height = 38, Font = Theme.F9, Top = 12, Glyph = Theme.Refresh };
        codesAcctBtn.Click += delegate
        {
            ContextMenuStrip m = new ContextMenuStrip { ImageScalingSize = new Size(20, 20) };
            foreach (Account a in Accts()) { Account x = a; ToolStripMenuItem it = new ToolStripMenuItem(x.Name) { Checked = x.Id == codesUid, ForeColor = Theme.Text }; it.Click += delegate { codesUid = x.Id; RefreshCodes(); }; m.Items.Add(it); }
            if (m.Items.Count > 0) m.Show(codesAcctBtn, new Point(0, codesAcctBtn.Height));
        };
        codesCheckBtn.Click += delegate { CodesCheckAll(); };
        c.Controls.Add(codesAcctBtn); c.Controls.Add(codesCheckBtn);
        c.Resize += delegate { codesCheckBtn.Left = c.Width - codesCheckBtn.Width - 16; codesAcctBtn.Left = codesCheckBtn.Left - 10 - codesAcctBtn.Width; };
        p.Controls.Add(c); p.VisibleChanged += delegate { if (p.Visible) RefreshCodes(); };
        return p;
    }

    // an account joined a game: look the game up in the background (cached for a few hours) and say if there are codes it has not used
    static void CodesOnJoin(Account a)
    {
        long place = a.RootPlaceId != 0 ? a.RootPlaceId : a.PlaceId; string name = CodeNet.CleanName(CleanGameTitle(a.GameName)); long uid = a.Id;
        if (place == 0 || name.Length < 3) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { CLog("join " + name); if (!CodeBook.Fresh(place)) { string er = CodeBook.Check(place, name); CLog("checked: " + (er ?? "ok")); } CodesNotify(place, name, uid); } catch (Exception ex) { CLog("failed " + ex.Message); }
        });
    }

    // tells the user about working codes this account has not used and has not been told about yet
    static void CodesNotify(long place, string name, long uid)
    {
        List<CodeItem> fresh = new List<CodeItem>(); bool told = false; CodeGame g;
        lock (CodeBook.Sync)
        {
            if (!CodeBook.Games.TryGetValue(place, out g)) return;
            foreach (CodeItem c in g.Items)
            {
                if (CodeBook.IsNotified(uid, place, c.Code)) told = true;
                if (CodeBook.Status(g, c) == "Working" && !CodeBook.Used.Contains(uid + "|" + place + "|" + c.Code.ToUpperInvariant()) && !CodeBook.IsNotified(uid, place, c.Code)) fresh.Add(c);
            }
        }
        RefreshCodes();
        CLog("fresh=" + fresh.Count); if (fresh.Count == 0) return;
        lock (CodeBook.Sync) foreach (CodeItem c in fresh) CodeBook.SetNotified(uid, place, c.Code);
        CodeBook.Save();
        string title = told ? "New codes found: " + name : "Codes found in " + name, sub = fresh.Count + (fresh.Count == 1 ? " working code" : " working codes") + ". Click to open the Codes tab.";
        Action open = delegate { if (!form.Visible) ShowFromTray(); ShowPage(6); codesView.FocusGame(place); };
        RunUi(delegate { CLog("toast shown"); toast.ShowToast(title, sub, Theme.Green, open); });
        if (S.NotifyAll) RunUi(delegate { balloonAction = open; tray.BalloonTipTitle = Redact(title); tray.BalloonTipText = sub; tray.BalloonTipIcon = ToolTipIcon.Info; tray.ShowBalloonTip(8000); });
    }

    static void CodesCheckAll()
    {
        if (codesBusy) return; codesBusy = true; RunUi(delegate { codesCheckBtn.Enabled = false; codesCheckBtn.Invalidate(); });
        new Thread(delegate()
        {
            try
            {
                List<KeyValuePair<long, string>> todo = new List<KeyValuePair<long, string>>(); HashSet<long> seen = new HashSet<long>();
                lock (CodeBook.Sync) foreach (CodeGame g in CodeBook.Games.Values) if (seen.Add(g.Place)) todo.Add(new KeyValuePair<long, string>(g.Place, g.Name));
                foreach (Game gm in Games())
                {
                    string nm = CodeNet.CleanName(CleanGameTitle(!string.IsNullOrEmpty(gm.Name) ? gm.Name : gm.Label));
                    if (gm.PlaceId != 0 && nm.Length >= 3 && seen.Add(gm.PlaceId)) todo.Add(new KeyValuePair<long, string>(gm.PlaceId, nm));
                }
                if (todo.Count > 12) todo = todo.GetRange(0, 12);
                if (todo.Count == 0) { codesView.Info = "No games yet. Join a game, or add one on the Games tab."; RefreshCodes(); return; }
                long uid = CodesUid(); int bad = 0;
                for (int i = 0; i < todo.Count; i++)
                {
                    codesView.Info = "Checking " + todo[i].Value + " (" + (i + 1) + " of " + todo.Count + ")..."; RefreshCodes();
                    string err = CodeBook.Check(todo[i].Key, todo[i].Value); if (err != null && err != "busy") bad++;
                    CodesNotify(todo[i].Key, todo[i].Value, uid);
                }
                codesView.Info = bad == 0 ? "Checked " + todo.Count + (todo.Count == 1 ? " game" : " games") + " just now." : "Checked " + (todo.Count - bad) + " of " + todo.Count + " games. Some could not be reached, try again later.";
            }
            catch (Exception e) { codesView.Info = "Could not check: " + Redact(e.Message); }
            finally { codesBusy = false; RunUi(delegate { codesCheckBtn.Enabled = true; codesCheckBtn.Invalidate(); }); RefreshCodes(); }
        }) { IsBackground = true }.Start();
    }
}

partial class Program
{
    // test hook: MULTIRBX_CODETEST="Game name" pretends a made-up account just joined that game (nothing is launched)
    static void CodesSelfTest()
    {
        string n = Environment.GetEnvironmentVariable("MULTIRBX_CODETEST"); if (string.IsNullOrEmpty(n)) return;
        long place = 2753915549; long.TryParse(Environment.GetEnvironmentVariable("MULTIRBX_CODEPLACE") ?? "", out place); if (place == 0) place = 2753915549;
        CodesOnJoin(new Account { Id = 1, Name = "TestAccount", GameName = n, RootPlaceId = place, PlaceId = place });
        // later, press the toast from inside the app (no mouse involved), to prove clicking it opens the Codes tab
        new Thread(delegate() { Thread.Sleep(50000); RunUi(delegate { typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(toast, new object[] { EventArgs.Empty }); }); }) { IsBackground = true }.Start();
    }
}

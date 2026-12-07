// MultiRbx UI kit: theme + custom-painted controls (C# 5, built by build.ps1).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Account
{
    public string Name, Cookie; public long Id, RootPlaceId; public Image Avatar; public bool AvatarFallback, Expired, Checked;
    public int AuthFails, NetFails; public DateTime LastOk = DateTime.MinValue;
    public string AssignedKey = "";             // "placeId|code" of the game assigned to this account, "" = use selected game
    public int PType = -1;                      // -1 unknown, 0 offline, 1 online, 2 in game
    public string GameName, GameKey; public long PlaceId;
    public DateTime Since, LeftAt = DateTime.MinValue, LaunchedAt = DateTime.MinValue, LastOnline = DateTime.MinValue;
    public Game LastGame;                      // what we last launched / saw it in, for relaunch
    public int Pid; public DateTime PidStart;  // Roblox client we launched for this account this session (0 = unknown) and when that process started
    public bool Disconnected; public string DisconnectMsg = "";
    public string State; public Color StateColor = Color.Gray;   // transient launch state ("Launching...")
    public bool Stale { get { return LastOk != DateTime.MinValue && (DateTime.UtcNow - LastOk).TotalSeconds > 60; } }
}

class Game
{
    public string Label = "", Name = "", Code = "", JobId = ""; public long PlaceId; public Image Icon;   // JobId: join this exact server (transient, never saved)
    public string Title { get { return Label.Length > 0 ? Label : Name.Length > 0 ? Name : "Place " + PlaceId; } }
    public string Key { get { return PlaceId + "|" + Code; } }
}

class ActivityEntry { public DateTime Time; public Account Acc; public string Name, Text; public Color Col; }

static class Theme
{
    public static readonly object ImgLock = new object();   // cached icons are shared by the UI thread and the video export thread; GDI+ forbids drawing one image from two threads at once
    public static Color Bg = Color.FromArgb(10, 14, 27), Side = Color.FromArgb(13, 18, 34), Card = Color.FromArgb(17, 24, 43),
        Row = Color.FromArgb(21, 30, 53), Hover = Color.FromArgb(28, 39, 68), Border = Color.FromArgb(32, 44, 74),
        Text = Color.FromArgb(236, 240, 249), Muted = Color.FromArgb(136, 150, 180),
        Accent = Color.FromArgb(38, 105, 245), AccentHi = Color.FromArgb(72, 132, 255),
        Green = Color.FromArgb(52, 211, 153), Red = Color.FromArgb(248, 100, 100), Amber = Color.FromArgb(251, 191, 36), Blue = Color.FromArgb(96, 165, 250);

    public static Font F(float size, bool bold) { return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular); }
    public static Font F8 = F(8f, false), F85b = F(8.5f, true), F9 = F(9f, false), F95b = F(9.5f, true), F10 = F(10f, false),
        F105b = F(10.5f, true), F12b = F(12f, true), F13b = F(13f, true), F16b = F(16f, true), F22b = F(22f, true);

    static string iconFamily;
    static Dictionary<float, Font> iconFonts = new Dictionary<float, Font>();
    public static Font Icon(float size)
    {
        if (iconFamily == null)
        {
            iconFamily = "Segoe MDL2 Assets";
            foreach (FontFamily f in FontFamily.Families) if (f.Name == "Segoe Fluent Icons") iconFamily = f.Name;
        }
        Font fo;
        if (!iconFonts.TryGetValue(size, out fo)) { fo = new Font(iconFamily, size); iconFonts[size] = fo; }
        return fo;
    }
    public static void DrawIcon(Graphics g, string glyph, float size, Color c, Rectangle r)
    {
        TextRenderer.DrawText(g, glyph, Icon(size), r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    // glyph names (Segoe Fluent / MDL2 icon font)
    public const string Home = "", Person = "", Gamepad = "", History = "", Gear = "", People = "",
        Refresh = "", Search = "", Check = "", Chevron = "", Clock = "", Bolt = "", Filter = "",
        Sort = "", Monitor = "", Add = "", Delete = "", Folder = "", Save = "", Info = "",
        Bell = "", Warn = "", Shield = "", Play = "", Layout = "", Cancel = "";

    public static Color BgOf(Control c)
    {
        while (c != null) { if (c.BackColor.A == 255) return c.BackColor; c = c.Parent; }
        return Bg;
    }
    public static GraphicsPath Round(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath(); int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }
    public static string Fmt(TimeSpan t)
    {
        return t.TotalHours >= 1 ? string.Format("{0}h {1:00}m", (int)t.TotalHours, t.Minutes)
                                 : string.Format("{0}m {1:00}s", (int)t.TotalMinutes, t.Seconds);
    }
    public static string Ago(DateTime t)
    {
        TimeSpan d = DateTime.Now - t;
        if (d.TotalSeconds < 45) return "now";
        if (d.TotalMinutes < 60) return (int)d.TotalMinutes + "m ago";
        if (d.TotalHours < 24) return (int)d.TotalHours + "h ago";
        return (int)d.TotalDays + "d ago";
    }
    public static Color ColorFromName(string s)
    {
        int h = 0; foreach (char c in s) h = h * 31 + c;
        double sat = 0.55, v = 0.78, hp = (Math.Abs(h) % 360) / 60.0; int i = (int)hp % 6; double f = hp - Math.Floor(hp);
        double p = v * (1 - sat), q = v * (1 - f * sat), t = v * (1 - (1 - f) * sat); double r, gg, b;
        switch (i) { case 0: r = v; gg = t; b = p; break; case 1: r = q; gg = v; b = p; break; case 2: r = p; gg = v; b = t; break;
            case 3: r = p; gg = q; b = v; break; case 4: r = t; gg = p; b = v; break; default: r = v; gg = p; b = q; break; }
        return Color.FromArgb((int)(r * 255), (int)(gg * 255), (int)(b * 255));
    }
    public static Image DefaultAvatar(string name)
    {
        Bitmap b = new Bitmap(150, 150);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; Color c = ColorFromName(name);
            using (LinearGradientBrush bg = new LinearGradientBrush(new Rectangle(0, 0, 150, 150), Tint(c, 255), Color.FromArgb(255, c.R / 2, c.G / 2, c.B / 2), 70f)) g.FillRectangle(bg, 0, 0, 150, 150);
            using (SolidBrush w = new SolidBrush(Color.FromArgb(235, 255, 255, 255)))
            {
                g.FillEllipse(w, 49, 24, 52, 52);
                g.SetClip(new Rectangle(0, 0, 150, 150)); g.FillEllipse(w, 24, 86, 102, 110);
            }
        }
        return b;
    }
    public static Color Tint(Color c, int alpha) { return Color.FromArgb(alpha, c.R, c.G, c.B); }
}

class DarkColors : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
    public override Color MenuBorder { get { return Theme.Border; } }
    public override Color MenuItemBorder { get { return Theme.Border; } }
    public override Color MenuItemSelected { get { return Theme.Hover; } }
    public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
    public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
    public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
    public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
    public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
    public override Color CheckBackground { get { return Theme.Accent; } }
    public override Color CheckSelectedBackground { get { return Theme.Accent; } }
    public override Color SeparatorDark { get { return Theme.Border; } }
}

class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        BackColor = Theme.Card;
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g);
        g.Clear(Parent != null ? Theme.BgOf(Parent) : Theme.Bg);
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 14))
        {
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
        }
    }
}

class FlatBtn : Control
{
    public bool Primary, Danger, Toggle, On; public string Glyph; bool hot, down;
    public FlatBtn(string text, bool primary)
    {
        Text = text; Primary = primary; Height = 38; Cursor = Cursors.Hand; Font = Theme.F95b;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g);
        g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        bool lit = Toggle && On;
        Color fill = Primary ? (hot ? Theme.AccentHi : Theme.Accent) : Danger ? (hot ? Color.FromArgb(62, 30, 40) : Theme.Row) : (hot ? Theme.Hover : Theme.Row);
        if (down) fill = ControlPaint.Dark(fill, 0.1f);
        if (!Enabled) fill = Theme.Row;
        using (GraphicsPath p = Theme.Round(r, 9))
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
            if (!Primary) using (Pen pen = new Pen(Danger ? Theme.Tint(Theme.Red, 130) : lit ? Theme.Accent : Theme.Border)) g.DrawPath(pen, p);
        }
        Color fc = !Enabled ? Theme.Muted : Primary ? Color.White : Danger ? Theme.Red : lit ? Theme.AccentHi : Theme.Text;
        Size ts = TextRenderer.MeasureText(Text, Font, new Size(10000, 100), TextFormatFlags.NoPadding);
        int gw = Glyph != null ? 22 : 0, total = gw + ts.Width, x = Math.Max(6, (Width - total) / 2);
        if (Glyph != null) Theme.DrawIcon(g, Glyph, 11f, fc, new Rectangle(x - 2, 0, 20, Height));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + gw, 0, Width - x - gw, Height), fc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

class SwitchCtl : Control
{
    bool on; public event EventHandler Changed;
    public bool On { get { return on; } set { if (on != value) { on = value; Invalidate(); } } }
    public SwitchCtl() { Width = 46; Height = 26; Cursor = Cursors.Hand; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnClick(EventArgs e) { on = !on; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); base.OnClick(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 2, Width - 1, Height - 5), 10))
        using (SolidBrush b = new SolidBrush(on ? Theme.Accent : Theme.Border)) g.FillPath(b, p);
        using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, on ? Width - 23 : 3, 3, 20, 20);
    }
}

class DropBtn : Control
{
    public string[] Items = new string[0]; public string Glyph; int index; bool hot; public event EventHandler Changed;
    public int Index { get { return index; } set { index = value; Invalidate(); } }
    public DropBtn() { Height = 38; Width = 150; Cursor = Cursors.Hand; Font = Theme.F9; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        ContextMenuStrip m = new ContextMenuStrip { ShowImageMargin = false, MinimumSize = new Size(Width, 0) };
        for (int i = 0; i < Items.Length; i++)
        {
            int k = i;
            ToolStripMenuItem it = new ToolStripMenuItem(Items[i]) { Checked = i == index, ForeColor = Theme.Text };
            it.Click += delegate { index = k; Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); };
            m.Items.Add(it);
        }
        m.Show(this, new Point(0, Height + 2));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 9))
        {
            using (SolidBrush b = new SolidBrush(hot ? Theme.Hover : Theme.Row)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
        }
        int x = 12;
        if (Glyph != null) { Theme.DrawIcon(g, Glyph, 10.5f, Theme.Muted, new Rectangle(8, 0, 20, Height)); x = 32; }
        string t = index >= 0 && index < Items.Length ? Items[index] : "";
        TextRenderer.DrawText(g, t, Font, new Rectangle(x, 0, Width - x - 28, Height), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        Theme.DrawIcon(g, Theme.Chevron, 8f, Theme.Muted, new Rectangle(Width - 26, 0, 18, Height));
    }
}

class NavItem : Control
{
    public string Glyph; public bool Selected; bool hot;
    public NavItem(string text, string glyph) { Text = text; Glyph = glyph; Height = 50; Cursor = Cursors.Hand; Font = Theme.F(10.5f, false); SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Side);
        Rectangle r = new Rectangle(0, 3, Width, Height - 6);
        if (Selected)
        {
            using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(34, 80, 190), Color.FromArgb(16, 28, 62), 0f)) g.FillRectangle(b, r);
            using (SolidBrush b = new SolidBrush(Theme.AccentHi)) g.FillRectangle(b, 0, r.Y, 3, r.Height);
        }
        else if (hot) using (SolidBrush b = new SolidBrush(Theme.Hover)) g.FillRectangle(b, r);
        Theme.DrawIcon(g, Glyph, 14f, Selected ? Theme.Text : Theme.Muted, new Rectangle(18, 0, 32, Height));
        TextRenderer.DrawText(g, Text, Font, new Rectangle(62, 0, Width - 70, Height), Selected ? Theme.Text : Theme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

class StatCard : Control
{
    public string Caption, Glyph; public int Value; public Color Tone;
    public StatCard(string caption, string glyph, Color tone) { Caption = caption; Glyph = glyph; Tone = tone; Height = 80; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 14))
        {
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
        }
        Rectangle ic = new Rectangle(18, Height / 2 - 24, 48, 48);
        using (GraphicsPath ip = Theme.Round(ic, 12)) using (SolidBrush b = new SolidBrush(Theme.Tint(Tone, 38))) g.FillPath(b, ip);
        Theme.DrawIcon(g, Glyph, 17f, Tone, ic);
        // size the two lines from the real font heights so bigger/scaled fonts never clip or overlap
        int vh = TextRenderer.MeasureText("0", Theme.F22b, new Size(200, 100), TextFormatFlags.NoPadding).Height, ch = TextRenderer.MeasureText("Ag", Theme.F95b, new Size(200, 100), TextFormatFlags.NoPadding).Height;
        int top = Math.Max(2, (Height - (vh + ch)) / 2);
        TextRenderer.DrawText(g, Value.ToString(), Theme.F22b, new Rectangle(80, top, Width - 90, vh), Theme.Text, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Caption, Theme.F95b, new Rectangle(81, top + vh, Width - 90, ch + 2), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

class AccountRow : Control
{
    public Account Acc; public Game AssignedGame;
    public event Action<AccountRow> LaunchClicked, MenuClicked, SelectionChanged;
    bool hot; int hotBtn; Rectangle launchR, menuR;

    public AccountRow(Account a)
    {
        Acc = a; Height = 68; Cursor = Cursors.Default; Margin = new Padding(0, 0, 0, 8);
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; hotBtn = 0; Cursor = Cursors.Default; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = launchR.Contains(e.Location) ? 1 : menuR.Contains(e.Location) ? 2 : 0;
        if (h != hotBtn) { hotBtn = h; Cursor = h != 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (launchR.Contains(e.Location)) { if (LaunchClicked != null) LaunchClicked(this); return; }
        if (menuR.Contains(e.Location)) { if (MenuClicked != null) MenuClicked(this); return; }
        Acc.Checked = !Acc.Checked; Invalidate();
        if (SelectionChanged != null) SelectionChanged(this);
    }
    public Point MenuPoint { get { return new Point(menuR.Left, menuR.Bottom + 2); } }

    void Status(out string pill, out Color pc, out string detail, out Color dc, out string time, out Color tc)
    {
        time = ""; tc = Theme.Muted;
        if (Acc.Expired) { pill = "Expired"; pc = Theme.Red; detail = "Cookie expired - remove and add the account again"; dc = Theme.Red; return; }
        if (Acc.State != null) { pill = Acc.State; pc = Acc.StateColor; detail = Acc.LastGame != null ? Acc.LastGame.Title : ""; dc = Theme.Muted; return; }
        if (Acc.Disconnected) { pill = "Lost"; pc = Theme.Red; detail = Acc.DisconnectMsg; dc = Theme.Red; return; }
        if (Acc.Stale && Acc.PType >= 0) { pill = "Unknown"; pc = Theme.Muted; detail = "Status unavailable (network issue)"; dc = Theme.Muted; return; }
        if (Acc.PType == 2)
        {
            TimeSpan t = DateTime.UtcNow - Acc.Since; if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            tc = t.TotalMinutes < 10 ? Theme.Green : t.TotalMinutes < 15 ? Theme.Amber : Theme.Red;
            pill = "In Game"; pc = Theme.Blue; detail = "Playing: " + (string.IsNullOrEmpty(Acc.GameName) ? "unknown game" : Acc.GameName); dc = Theme.Text;
            time = Theme.Fmt(t); return;
        }
        if ((DateTime.UtcNow - Acc.LaunchedAt).TotalSeconds < 120) { pill = "Joining"; pc = Theme.Amber; detail = "Joining game..."; dc = Theme.Amber; return; }
        string seen = Acc.LastOnline != DateTime.MinValue ? "Last online: " + Theme.Ago(Acc.LastOnline) : "";
        if (Acc.PType == 1) { pill = "Online"; pc = Theme.Green; detail = "Online - not in a game"; dc = Theme.Muted; return; }
        if (Acc.PType == 0) { pill = "Offline"; pc = Theme.Muted; detail = seen; dc = Theme.Muted; return; }
        pill = "..."; pc = Theme.Muted; detail = "Checking status..."; dc = Theme.Muted;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 11))
        {
            using (SolidBrush b = new SolidBrush(hot ? Theme.Hover : Theme.Row)) g.FillPath(b, p);
            using (Pen pen = new Pen(Acc.Checked ? Theme.Accent : Theme.Border, Acc.Checked ? 1.5f : 1f)) g.DrawPath(pen, p);
        }
        // checkbox
        Rectangle cb = new Rectangle(16, Height / 2 - 9, 18, 18);
        using (GraphicsPath p = Theme.Round(cb, 5))
        {
            if (Acc.Checked) using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillPath(b, p);
            else using (Pen pen = new Pen(Theme.Muted, 1.4f)) g.DrawPath(pen, p);
        }
        if (Acc.Checked) Theme.DrawIcon(g, Theme.Check, 9f, Color.White, cb);

        // avatar
        Rectangle av = new Rectangle(46, Height / 2 - 23, 46, 46);
        if (Acc.Avatar != null)
        {
            using (SolidBrush b = new SolidBrush(Theme.Hover)) g.FillEllipse(b, av);
            using (GraphicsPath gp = new GraphicsPath()) { gp.AddEllipse(av); g.SetClip(gp); g.DrawImage(Acc.Avatar, av); g.ResetClip(); }
        }
        else
        {
            using (SolidBrush b = new SolidBrush(Theme.ColorFromName(Acc.Name))) g.FillEllipse(b, av);
            TextRenderer.DrawText(g, Acc.Name.Substring(0, 1).ToUpper(), Theme.F12b, av, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        string pill, detail, time; Color pc, dc, tc; Status(out pill, out pc, out detail, out dc, out time, out tc);

        // right block: launch + menu
        menuR = new Rectangle(Width - 12 - 30, Height / 2 - 17, 30, 34);
        launchR = new Rectangle(menuR.Left - 6 - 84, Height / 2 - 17, 84, 34);
        int timeW = 96, timeX = launchR.Left - 10 - timeW;
        bool relaunch = Acc.Disconnected && Acc.State == null;
        Color lb = relaunch ? (hotBtn == 1 ? Color.FromArgb(205, 70, 80) : Color.FromArgb(185, 55, 65)) : (hotBtn == 1 ? Theme.AccentHi : Theme.Accent);
        using (GraphicsPath p = Theme.Round(launchR, 9)) using (SolidBrush b = new SolidBrush(lb)) g.FillPath(b, p);
        TextRenderer.DrawText(g, relaunch ? "Relaunch" : "Launch", Theme.F95b, launchR, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        using (GraphicsPath p = Theme.Round(menuR, 9))
        {
            using (SolidBrush b = new SolidBrush(hotBtn == 2 ? Theme.Hover : Theme.Card)) g.FillPath(b, p);
            using (Pen pen = new Pen(AssignedGame != null ? Theme.Accent : Theme.Border)) g.DrawPath(pen, p);
        }
        Theme.DrawIcon(g, Theme.Chevron, 8.5f, AssignedGame != null ? Theme.AccentHi : Theme.Muted, menuR);

        // time
        if (time.Length > 0)
        {
            Theme.DrawIcon(g, Theme.Clock, 10f, tc, new Rectangle(timeX, 0, 18, Height));
            TextRenderer.DrawText(g, time, Theme.F95b, new Rectangle(timeX + 22, 0, timeW - 22, Height), tc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // name / id, pill, game
        int nameX = 104, avail = timeX - 8 - nameX, nameW = Math.Max(110, Math.Min(250, avail * 45 / 100));
        TextRenderer.DrawText(g, Acc.Name, Theme.F105b, new Rectangle(nameX, Height / 2 - 21, nameW, 22), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Acc.Id != 0 ? "ID: " + Acc.Id : "ID: ...", Theme.F8, new Rectangle(nameX, Height / 2 + 2, nameW, 18), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        int pillW = 92, pillX = nameX + nameW + 8;
        if (pillX + pillW < timeX)
        {
            Rectangle pr = new Rectangle(pillX, Height / 2 - 13, pillW, 26);
            using (GraphicsPath p = Theme.Round(pr, 13)) using (SolidBrush b = new SolidBrush(Theme.Tint(pc, 36))) g.FillPath(b, p);
            using (SolidBrush b = new SolidBrush(pc)) g.FillEllipse(b, pr.X + 11, pr.Y + 9, 8, 8);
            TextRenderer.DrawText(g, pill, Theme.F85b, new Rectangle(pr.X + 24, pr.Y, pr.Width - 28, pr.Height), pc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            int gx = pillX + pillW + 14;
            if (timeX - 8 - gx > 60)
            {
                Image gi = Acc.PType == 2 ? Program.FindGameIcon(Acc.PlaceId) : null;
                Rectangle gr = new Rectangle(gx, Height / 2 - 18, 36, 36);
                if (gi != null) using (GraphicsPath gp = Theme.Round(gr, 8)) { g.SetClip(gp); g.DrawImage(gi, gr); g.ResetClip(); }
                else if (Acc.PType == 2) { using (GraphicsPath gp = Theme.Round(gr, 8)) using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Blue, 40))) g.FillPath(b, gp); Theme.DrawIcon(g, Theme.Gamepad, 13f, Theme.Blue, gr); }
                int tx = gi != null || Acc.PType == 2 ? gx + 46 : gx;
                TextRenderer.DrawText(g, detail, Theme.F9, new Rectangle(tx, 0, timeX - 8 - tx, Height), dc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
        }
    }
}

class GameRow : Control
{
    public Game G; public bool Selected; public int Assigned; bool hot;
    public GameRow(Game g) { G = g; Height = 74; Cursor = Cursors.Hand; Margin = new Padding(0, 0, 0, 8); SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 11))
        {
            using (SolidBrush b = new SolidBrush(hot ? Theme.Hover : Theme.Row)) g.FillPath(b, p);
            using (Pen pen = new Pen(Selected ? Theme.Accent : Theme.Border, Selected ? 1.5f : 1f)) g.DrawPath(pen, p);
        }
        Rectangle rb = new Rectangle(18, Height / 2 - 9, 18, 18);
        using (Pen pen = new Pen(Selected ? Theme.Accent : Theme.Muted, 1.6f)) g.DrawEllipse(pen, rb);
        if (Selected) using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, rb.X + 5, rb.Y + 5, 8, 8);
        Rectangle ic = new Rectangle(52, Height / 2 - 26, 52, 52);
        using (GraphicsPath gp = Theme.Round(ic, 11))
        {
            if (G.Icon != null) { g.SetClip(gp); g.DrawImage(G.Icon, ic); g.ResetClip(); }
            else
            {
                using (SolidBrush b = new SolidBrush(Theme.ColorFromName(G.Title))) g.FillPath(b, gp);
                TextRenderer.DrawText(g, G.Title.Substring(0, 1).ToUpper(), Theme.F12b, ic, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            using (Pen pen = new Pen(Color.FromArgb(50, 255, 255, 255))) g.DrawPath(pen, gp);
        }
        int rw = 150;
        TextRenderer.DrawText(g, G.Title, Theme.F105b, new Rectangle(118, 14, Width - 118 - rw - 12, 24), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        string sub = (G.Code.Length > 0 ? "Private server" : "Public server") + "  -  Place " + G.PlaceId;
        TextRenderer.DrawText(g, sub, Theme.F9, new Rectangle(118, 40, Width - 118 - rw - 12, 20), G.Code.Length > 0 ? Theme.AccentHi : Theme.Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Assigned == 0 ? "No accounts assigned" : Assigned + " account" + (Assigned == 1 ? "" : "s") + " assigned", Theme.F85b,
            new Rectangle(Width - rw - 14, 0, rw, Height), Assigned == 0 ? Theme.Muted : Theme.Green, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

class ActivityView : Control
{
    public int Limit; int scroll;   // Limit 0 = show all (scrollable)
    public ActivityView(int limit) { Limit = limit; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    protected override void OnMouseWheel(MouseEventArgs e) { if (Limit == 0) { scroll = Math.Max(0, scroll - Math.Sign(e.Delta) * 2); Invalidate(); } base.OnMouseWheel(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        List<ActivityEntry> items = Program.ActivitySnapshot();
        if (items.Count == 0)
        {
            TextRenderer.DrawText(g, "Nothing yet. Launches, joins and disconnects show up here.", Theme.F9, new Rectangle(20, 0, Width - 40, Limit > 0 ? Math.Min(Height, 80) : Math.Min(Height, 200)), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        int rh = 56, max = Limit > 0 ? Limit : Math.Max(1, Height / rh + 1);
        if (Limit == 0) scroll = Math.Min(scroll, Math.Max(0, items.Count - max + 1));
        int start = Limit > 0 ? 0 : scroll;
        for (int i = 0; i < max && start + i < items.Count; i++)
        {
            ActivityEntry a = items[start + i]; int y = i * rh;
            Rectangle av = new Rectangle(2, y + 9, 36, 36);
            if (a.Acc != null && a.Acc.Avatar != null) using (GraphicsPath gp = new GraphicsPath()) { gp.AddEllipse(av); g.SetClip(gp); g.DrawImage(a.Acc.Avatar, av); g.ResetClip(); }
            else
            {
                using (SolidBrush b = new SolidBrush(a.Acc != null ? Theme.ColorFromName(a.Name) : Theme.Hover)) g.FillEllipse(b, av);
                if (a.Acc != null) TextRenderer.DrawText(g, a.Name.Substring(0, 1).ToUpper(), Theme.F95b, av, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                else Theme.DrawIcon(g, Theme.Info, 12f, Theme.Muted, av);
            }
            using (SolidBrush b = new SolidBrush(a.Col)) { g.FillEllipse(b, av.Right - 10, av.Bottom - 10, 11, 11); }
            using (Pen pen = new Pen(Theme.BgOf(Parent != null ? Parent : this), 2f)) g.DrawEllipse(pen, av.Right - 10, av.Bottom - 10, 11, 11);
            string ago = Theme.Ago(a.Time);
            Size ags = TextRenderer.MeasureText(ago, Theme.F8, new Size(200, 20), TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, ago, Theme.F8, new Rectangle(Width - ags.Width - 2, y + 12, ags.Width, 16), Theme.Muted, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, a.Name, Theme.F95b, new Rectangle(48, y + 9, Width - 56 - ags.Width, 20), Theme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, a.Text, Theme.F9, new Rectangle(48, y + 30, Width - 52, 20), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }
}

class ToastCtl : Control
{
    string title, sub; Color tone; System.Windows.Forms.Timer tm;
    public ToastCtl() { Width = 360; Height = 84; Visible = false; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        tm = new System.Windows.Forms.Timer { Interval = 6500 }; tm.Tick += delegate { tm.Stop(); Visible = false; }; Cursor = Cursors.Hand; }
    Action open;   // set when clicking the toast should do something (open a tab)
    protected override void OnClick(EventArgs e) { tm.Stop(); Visible = false; Action a = open; open = null; if (a != null) a(); base.OnClick(e); }
    Bitmap behind;
    // copy what is under the toast so its rounded corners blend into the page instead of a flat colour
    void GrabBehind()
    {
        if (behind != null) { behind.Dispose(); behind = null; }
        if (Parent == null || Parent.Width < 1 || Parent.Height < 1) return;
        try
        {
            bool was = Visible; Visible = false;
            using (Bitmap full = new Bitmap(Parent.Width, Parent.Height)) { Parent.DrawToBitmap(full, new Rectangle(0, 0, Parent.Width, Parent.Height)); behind = full.Clone(new Rectangle(Math.Max(0, Left), Math.Max(0, Top), Math.Min(Width, Parent.Width - Math.Max(0, Left)), Math.Min(Height, Parent.Height - Math.Max(0, Top))), full.PixelFormat); }
            Visible = was;
        }
        catch { behind = null; }
    }
    public void ShowToast(string t, string s, Color c, Action onClick) { ShowToast(t, s, c); open = onClick; }
    public void ShowToast(string t, string s, Color c) { open = null; title = t; sub = s; tone = c; GrabBehind(); Visible = true; BringToFront(); Invalidate(); tm.Stop(); tm.Start(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        if (behind != null) g.DrawImageUnscaled(behind, 0, 0);
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 14))
        {
            using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(18, 28, 52), Color.FromArgb(14, 36, 90), 20f)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Tint(tone, 140))) g.DrawPath(pen, p);
        }
        Rectangle ic = new Rectangle(18, Height / 2 - 14, 28, 28);
        using (SolidBrush b = new SolidBrush(Theme.Tint(tone, 50))) g.FillEllipse(b, ic);
        using (Pen pen = new Pen(tone, 1.6f)) g.DrawEllipse(pen, ic);
        if (tone == Theme.Green || tone == Theme.Red) Theme.DrawIcon(g, tone == Theme.Green ? Theme.Check : Theme.Warn, 11f, tone, ic);
        else TextRenderer.DrawText(g, "i", Theme.F(12f, true), new Rectangle(ic.X, ic.Y - 1, ic.Width, ic.Height), tone, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, title ?? "", Theme.F95b, new Rectangle(58, 12, Width - 70, 22), tone == Theme.Muted ? Theme.Text : tone, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, sub ?? "", Theme.F85b, new Rectangle(58, 36, Width - 70, 38), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
    }
}

class TitleCtl : Control
{
    public TitleCtl() { Height = 84; Width = 520; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.BgOf(Parent != null ? Parent : this));
        Font f = Theme.F(28f, true);
        Size sAll = TextRenderer.MeasureText("MultiRbx", f, new Size(1000, 100), TextFormatFlags.NoPadding);
        Size s2 = TextRenderer.MeasureText("Rbx", f, new Size(1000, 100), TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Multi", f, new Point(0, 2), Theme.Text, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Rbx", f, new Point(sAll.Width - s2.Width, 2), Theme.AccentHi, TextFormatFlags.NoPadding);
        Rectangle chip = new Rectangle(sAll.Width + 12, 14, 52, 22);
        using (GraphicsPath p = Theme.Round(chip, 8)) { using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Amber, 32))) g.FillPath(b, p); using (Pen pen = new Pen(Theme.Tint(Theme.Amber, 150))) g.DrawPath(pen, p); }
        TextRenderer.DrawText(g, "BETA", Theme.F85b, chip, Theme.Amber, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Your Roblox Multi-Account Manager", Theme.F(11f, false), new Point(2, 52), Theme.Muted, TextFormatFlags.NoPadding);
    }
}

class SideLogo : Control
{
    public Image Logo;
    public SideLogo() { Height = 78; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Side);
        if (Logo != null) g.DrawImage(Logo, new Rectangle(18, 20, 40, 40));
        TextRenderer.DrawText(g, "MultiRbx", Theme.F(13f, true), new Point(66, 14), Theme.Text, TextFormatFlags.NoPadding);
        Rectangle chip = new Rectangle(67, 42, 40, 16);
        using (GraphicsPath p = Theme.Round(chip, 6)) { using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Amber, 32))) g.FillPath(b, p); using (Pen pen = new Pen(Theme.Tint(Theme.Amber, 150))) g.DrawPath(pen, p); }
        TextRenderer.DrawText(g, "BETA", Theme.F(7f, true), chip, Theme.Amber, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

class SideCard : Control
{
    public string Title, Sub, Glyph; public Color Tone = Theme.Muted;
    public SideCard() { Height = 70; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Side);
        using (GraphicsPath p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 12))
        {
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Border)) g.DrawPath(pen, p);
        }
        Rectangle ic = new Rectangle(12, Height / 2 - 20, 40, 40);
        using (GraphicsPath p = Theme.Round(ic, 10)) using (SolidBrush b = new SolidBrush(Theme.Tint(Tone, 40))) g.FillPath(b, p);
        Theme.DrawIcon(g, Glyph ?? Theme.Info, 14f, Tone, ic);
        TextRenderer.DrawText(g, Title ?? "", Theme.F95b, new Rectangle(62, Height / 2 - 20, Width - 68, 20), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Sub ?? "", Theme.F8, new Rectangle(62, Height / 2, Width - 68, 20), Tone, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

// ---------------------------------------------------------------- playtime
class PlayRec { public long Uid, PlaceId; public string Game = ""; public DateTime S, E; }   // S/E are UTC

class PlayView : Control
{
    public List<PlayRec> Recs = new List<PlayRec>(); public Func<long, string> NameOf;
    public int Mode, Period = 1, Scroll; public Func<long, Image> IconOf;   // Mode: 0 overview, 1 games, 2 statistics, 3 sessions, 4 wrapped
    int contentH;
    static readonly Font Big = Theme.F(30f, true);

    public class Agg
    {
        public double Total, LongestSess; public int Sessions; public PlayRec LongestRec;
        public Dictionary<string, double> Games = new Dictionary<string, double>(), Accts = new Dictionary<string, double>();
        public Dictionary<string, DateTime> Last = new Dictionary<string, DateTime>(); public Dictionary<string, int> Sess = new Dictionary<string, int>();
        public Dictionary<DateTime, double> Days = new Dictionary<DateTime, double>();
        public Dictionary<string, long> Place = new Dictionary<string, long>(); public double[] Hours = new double[24];   // seconds played per local hour of day
    }

    public PlayView() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); BackColor = Theme.Card; }
    protected override void OnMouseEnter(EventArgs e) { Focus(); base.OnMouseEnter(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { SetScroll(Scroll - e.Delta / 2); base.OnMouseWheel(e); }
    public void SetScroll(int v) { int max = Math.Max(0, contentH - Height); v = Math.Max(0, Math.Min(max, v)); if (v != Scroll) { Scroll = v; Invalidate(); } }

    // ---------------------------------------------------------------- data
    // A game is identified by its place id, not its title: updates rename games ("[UPD] ...", "[NEW] ..."), and each place shows its newest title with those leading tags removed.
    static Dictionary<long, string> canon = new Dictionary<long, string>();
    static string CleanTitle(string n)
    {
        string c = System.Text.RegularExpressions.Regex.Replace(n, @"^(\s*\[[^\]]*\]\s*)+", "").Trim();
        return c.Length > 0 ? c : n.Trim();
    }
    public static void Canon(List<PlayRec> recs)
    {
        Dictionary<long, string> d = new Dictionary<long, string>(); Dictionary<long, DateTime> when = new Dictionary<long, DateTime>();
        foreach (PlayRec r in recs)
        {
            if (r.PlaceId == 0 || r.Game.Length == 0) continue;
            DateTime w; if (!when.TryGetValue(r.PlaceId, out w) || r.E >= w) { when[r.PlaceId] = r.E; d[r.PlaceId] = CleanTitle(r.Game); }
        }
        canon = d;
    }
    public static string GName(PlayRec r)
    {
        string c; Dictionary<long, string> m = canon;
        if (r.PlaceId != 0 && m.TryGetValue(r.PlaceId, out c)) return c;
        return r.Game.Length > 0 ? CleanTitle(r.Game) : "Place " + r.PlaceId;
    }
    string AName(long u) { return NameOf != null ? NameOf(u) : "User " + u; }
    static string D(double s) { return Theme.Fmt(TimeSpan.FromSeconds(Math.Round(s))); }
    static double Ov(PlayRec r, DateTime f, DateTime t) { DateTime s = r.S > f ? r.S : f, e = r.E < t ? r.E : t; return e > s ? (e - s).TotalSeconds : 0; }
    static void Add<K>(Dictionary<K, double> d, K k, double v) { double x; d.TryGetValue(k, out x); d[k] = x + v; }

    Agg Build(DateTime f, DateTime t) { return Build(Recs, NameOf, f, t); }
    public static Agg Build(List<PlayRec> recs, Func<long, string> nameOf, DateTime f, DateTime t)
    {
        Agg a = new Agg(); Canon(recs);
        foreach (PlayRec r in recs)
        {
            double s = Ov(r, f, t); if (s <= 0) continue;
            string gn = GName(r);
            if (r.PlaceId != 0) a.Place[gn] = r.PlaceId;
            a.Total += s; a.Sessions++; Add(a.Games, gn, s); Add(a.Accts, nameOf != null ? nameOf(r.Uid) : "User " + r.Uid, s);
            DateTime l; if (!a.Last.TryGetValue(gn, out l) || r.E > l) a.Last[gn] = r.E;
            int c; a.Sess.TryGetValue(gn, out c); a.Sess[gn] = c + 1;
            if (s > a.LongestSess) { a.LongestSess = s; a.LongestRec = r; }
            DateTime cs = (r.S > f ? r.S : f).ToLocalTime(), ce = (r.E < t ? r.E : t).ToLocalTime();
            while (cs < ce) { DateTime nd = cs.Date.AddDays(1), seg = nd < ce ? nd : ce; Add(a.Days, cs.Date, (seg - cs).TotalSeconds); cs = seg; }
            cs = (r.S > f ? r.S : f).ToLocalTime();
            while (cs < ce) { DateTime nh = cs.Date.AddHours(cs.Hour + 1), seg = nh < ce ? nh : ce; a.Hours[cs.Hour] += (seg - cs).TotalSeconds; cs = seg; }
        }
        return a;
    }
    public static List<KeyValuePair<string, double>> Sorted(Dictionary<string, double> d)
    {
        List<KeyValuePair<string, double>> l = new List<KeyValuePair<string, double>>(d);
        l.Sort(delegate(KeyValuePair<string, double> x, KeyValuePair<string, double> y) { return y.Value.CompareTo(x.Value); });
        return l;
    }
    public static void Streaks(Dictionary<DateTime, double> days, out int longest, out int current)
    {
        List<DateTime> ds = new List<DateTime>(); foreach (KeyValuePair<DateTime, double> k in days) if (k.Value > 0) ds.Add(k.Key); ds.Sort();
        longest = 0; current = 0; int run = 0; DateTime prev = DateTime.MinValue;
        foreach (DateTime d in ds) { run = (prev != DateTime.MinValue && Math.Round((d - prev).TotalDays) == 1) ? run + 1 : 1; if (run > longest) longest = run; prev = d; }
        if (ds.Count > 0 && (DateTime.Today - ds[ds.Count - 1]).TotalDays < 1.5) current = run;
    }
    static void PRange(int p, out DateTime f, out DateTime t, out string label)
    {
        t = DateTime.MaxValue; DateTime td = DateTime.Today;
        if (p == 0) { f = td.ToUniversalTime(); label = "Today"; }
        else if (p == 1) { f = td.AddDays(-6).ToUniversalTime(); label = "Last 7 days"; }
        else if (p == 2) { f = td.AddDays(-29).ToUniversalTime(); label = "Last 30 days"; }
        else { f = DateTime.MinValue; label = "All time"; }
    }
    double[] Buckets(DateTime[] bs)
    {
        double[] v = new double[bs.Length - 1];
        foreach (PlayRec r in Recs)
        {
            DateTime cs = r.S.ToLocalTime(), ce = r.E.ToLocalTime();
            if (ce <= bs[0] || cs >= bs[bs.Length - 1]) continue;
            for (int i = 0; i < v.Length; i++) { DateTime s = cs > bs[i] ? cs : bs[i], e = ce < bs[i + 1] ? ce : bs[i + 1]; if (e > s) v[i] += (e - s).TotalSeconds; }
        }
        return v;
    }

    // ---------------------------------------------------------------- drawing helpers (content coords; Scroll applied here)
    Rectangle O(Rectangle r) { r.Y -= Scroll; return r; }
    void Card(Graphics g, Rectangle r, bool hi)
    {
        using (GraphicsPath p = Theme.Round(O(r), 12))
        {
            using (SolidBrush b = new SolidBrush(Theme.Row)) g.FillPath(b, p);
            using (Pen pen = new Pen(hi ? Theme.Accent : Theme.Border)) g.DrawPath(pen, p);
        }
    }
    void Txt(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags fl)
    {
        TextRenderer.DrawText(g, s, f, O(r), c, fl | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
    void Bar(Graphics g, Rectangle tr, double frac, Color c)
    {
        Rectangle o = O(tr);
        using (GraphicsPath tp = Theme.Round(o, o.Height / 2)) using (SolidBrush b = new SolidBrush(Theme.Hover)) g.FillPath(b, tp);
        int w = Math.Max(o.Height, (int)(o.Width * Math.Min(1.0, frac)));
        using (GraphicsPath bp = Theme.Round(new Rectangle(o.X, o.Y, w, o.Height), o.Height / 2)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, bp);
    }
    void Tile(Graphics g, Rectangle r, string name, long place)
    {
        Rectangle o = O(r); Image im = place != 0 && IconOf != null ? IconOf(place) : null;
        using (GraphicsPath p = Theme.Round(o, 10))
        {
            if (im != null) { GraphicsState st = g.Save(); g.SetClip(p, CombineMode.Intersect); lock (Theme.ImgLock) g.DrawImage(im, o); g.Restore(st); return; }
            Color c = Theme.ColorFromName(name);
            using (SolidBrush b = new SolidBrush(Theme.Tint(c, 70))) g.FillPath(b, p);
            TextRenderer.DrawText(g, FirstLetter(name), Theme.F13b, o, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
    static long PL(Agg a, string name) { long p; return a.Place.TryGetValue(name, out p) ? p : 0; }
    static string FirstLetter(string n) { foreach (char ch in n) if (char.IsLetterOrDigit(ch)) return ch.ToString().ToUpper(); return "?"; }
    void Head(Graphics g, string s, int y, int W, string right)
    {
        Txt(g, s, Theme.F105b, Theme.Text, new Rectangle(2, y, W - 200, 22), TextFormatFlags.Left);
        if (right != null) Txt(g, right, Theme.F9, Theme.Muted, new Rectangle(W - 200, y + 2, 198, 20), TextFormatFlags.Right);
    }
    int Tiles(Graphics g, int W, int y)
    {
        string[] nm = { "Today", "Last 7 days", "Last 30 days", "All time" }; int gap = 12, tw = (W - 3 * gap) / 4;
        for (int i = 0; i < 4; i++)
        {
            DateTime f, t; string lb; PRange(i, out f, out t, out lb); double tot = 0; foreach (PlayRec r in Recs) tot += Ov(r, f, t);
            Rectangle rc = new Rectangle(i * (tw + gap), y, tw, 82); Card(g, rc, i == Period && Mode != 1);
            Txt(g, nm[i], Theme.F9, Theme.Muted, new Rectangle(rc.X + 16, rc.Y + 12, rc.Width - 24, 20), TextFormatFlags.Left);
            Txt(g, D(tot), Theme.F16b, Theme.Text, new Rectangle(rc.X + 16, rc.Y + 38, rc.Width - 24, 30), TextFormatFlags.Left);
        }
        return y + 98;
    }
    int GameRows(Graphics g, int W, int y, Agg a, int max)
    {
        List<KeyValuePair<string, double>> l = Sorted(a.Games);
        if (l.Count == 0) { Txt(g, "Nothing recorded for this period yet.", Theme.F9, Theme.Muted, new Rectangle(2, y + 4, W, 22), TextFormatFlags.Left); return y + 34; }
        for (int i = 0; i < l.Count && i < max; i++, y += 70)
        {
            Rectangle rc = new Rectangle(0, y, W, 62); Card(g, rc, false);
            Tile(g, new Rectangle(12, y + 11, 40, 40), l[i].Key, PL(a, l[i].Key));
            string sub = "Last played " + Theme.Ago(a.Last[l[i].Key].ToLocalTime()) + "  -  " + a.Sess[l[i].Key] + (a.Sess[l[i].Key] == 1 ? " session" : " sessions");
            Txt(g, l[i].Key, Theme.F95b, Theme.Text, new Rectangle(64, y + 9, W - 230, 20), TextFormatFlags.Left);
            Txt(g, sub, Theme.F9, Theme.Muted, new Rectangle(64, y + 31, W - 230, 18), TextFormatFlags.Left);
            Txt(g, D(l[i].Value), Theme.F95b, Theme.Text, new Rectangle(W - 160, y + 9, 148, 20), TextFormatFlags.Right);
            Txt(g, (int)Math.Round(100 * l[i].Value / a.Total) + "%", Theme.F9, Theme.Muted, new Rectangle(W - 160, y + 31, 148, 18), TextFormatFlags.Right);
            Bar(g, new Rectangle(64, y + 53, W - 80, 4), l[i].Value / l[0].Value, Theme.Accent);
        }
        return y;
    }
    void Chart(Graphics g, Rectangle r, string title, string[] lab, double[] v)
    {
        Card(g, r, false);
        Txt(g, title, Theme.F95b, Theme.Text, new Rectangle(r.X + 18, r.Y + 14, r.Width - 36, 20), TextFormatFlags.Left);
        double max = 0; foreach (double d in v) if (d > max) max = d; double top = max <= 0 ? 1 : max;
        Rectangle pl = new Rectangle(r.X + 66, r.Y + 50, r.Width - 84, r.Height - 50 - 34);
        for (int k = 0; k <= 2; k++)
        {
            int gy = pl.Y + pl.Height - pl.Height * k / 2; Rectangle o = O(new Rectangle(pl.X, gy, pl.Width, 1));
            using (Pen pen = new Pen(Theme.Border)) g.DrawLine(pen, o.X, o.Y, o.Right, o.Y);
            Txt(g, max <= 0 ? (k == 0 ? "0" : "") : (k == 0 ? "0" : D(top * k / 2)), Theme.F8, Theme.Muted, new Rectangle(r.X + 10, gy - 8, 50, 16), TextFormatFlags.Right);
        }
        int n = v.Length, step = (int)Math.Ceiling(n / Math.Max(1.0, pl.Width / 46.0)); double slot = pl.Width / (double)n, bw = Math.Max(3, slot * 0.62);
        for (int i = 0; i < n; i++)
        {
            int h = v[i] <= 0 ? 0 : Math.Max(3, (int)(pl.Height * v[i] / top)); int bx = pl.X + (int)(i * slot + (slot - bw) / 2);
            if (h > 0)
            {
                Rectangle o = O(new Rectangle(bx, pl.Bottom - h, (int)bw, h));
                using (GraphicsPath p = Theme.Round(o, Math.Min(3, (int)bw / 2))) using (SolidBrush b = new SolidBrush(v[i] == max ? Theme.AccentHi : Theme.Accent)) g.FillPath(b, p);
            }
            if (i % step == 0) Txt(g, lab[i], Theme.F8, Theme.Muted, new Rectangle(pl.X + (int)(i * slot + slot / 2) - 30, pl.Bottom + 8, 60, 16), TextFormatFlags.HorizontalCenter);
        }
    }

    // ---------------------------------------------------------------- pages
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Card); Canon(Recs);
        int W = Math.Max(300, Width - 14), y;
        switch (Mode) { case 0: y = Overview(g, W); break; case 1: y = GamesPage(g, W); break; case 2: y = Stats(g, W); break; case 3: y = SessionsPage(g, W); break; default: y = Overview(g, W); break; }
        contentH = y + 8; int mx = Math.Max(0, contentH - Height); if (Scroll > mx) Scroll = mx;
        if (contentH > Height)
        {
            int th = Math.Max(30, Height * Height / contentH), ty = (int)((Height - th) * (double)Scroll / mx);
            using (GraphicsPath p = Theme.Round(new Rectangle(Width - 6, ty, 4, th), 2)) using (SolidBrush b = new SolidBrush(Theme.Border)) g.FillPath(b, p);
        }
    }

    int Overview(Graphics g, int W)
    {
        int y = Tiles(g, W, 0);
        Rectangle np = new Rectangle(0, y, W, 58); Card(g, np, false);
        string now = null; DateTime utc = DateTime.UtcNow;
        foreach (PlayRec r in Recs) if ((utc - r.E).TotalSeconds < 100) now = (now == null ? "" : now + "   |   ") + AName(r.Uid) + " in " + GName(r);
        Txt(g, now == null ? "Not currently playing." : "Playing now:  " + now, Theme.F95b, now == null ? Theme.Muted : Theme.Green, new Rectangle(18, y + 18, W - 36, 22), TextFormatFlags.Left);
        y += 76;
        DateTime f, t; string lb; PRange(Period, out f, out t, out lb); Agg a = Build(f, t);
        Head(g, "Most played games - " + lb.ToLower(), y, W, a.Games.Count + (a.Games.Count == 1 ? " game" : " games")); y += 32;
        return GameRows(g, W, y, a, 8);
    }
    int GamesPage(Graphics g, int W)
    {
        Agg a = Build(DateTime.MinValue, DateTime.MaxValue);
        Head(g, "All games", 0, W, a.Games.Count + (a.Games.Count == 1 ? " game" : " games") + "  -  " + D(a.Total) + " total");
        return GameRows(g, W, 32, a, 200);
    }
    int Stats(Graphics g, int W)
    {
        DateTime f, t; string lb; PRange(Period, out f, out t, out lb); Agg a = Build(f, t);
        Rectangle sm = new Rectangle(0, 0, W, 150); Card(g, sm, false);
        Txt(g, lb.ToUpper(), Theme.F85b, Theme.AccentHi, new Rectangle(20, 18, 300, 18), TextFormatFlags.Left);
        Txt(g, D(a.Total), Big, Theme.Text, new Rectangle(20, 42, 400, 48), TextFormatFlags.Left);
        Txt(g, "total playtime", Theme.F9, Theme.Muted, new Rectangle(20, 92, 300, 18), TextFormatFlags.Left);
        int lg, cur; Streaks(a.Days, out lg, out cur); double best = 0; foreach (KeyValuePair<DateTime, double> d in a.Days) if (d.Value > best) best = d.Value;
        string[] sl = { "Games played", "Sessions", "Current streak", "Best day" }, sv = { a.Games.Count.ToString(), a.Sessions.ToString(), cur + (cur == 1 ? " day" : " days"), best > 0 ? D(best) : "-" };
        int cw = Math.Min(170, (W - 460) / 2); if (cw < 100) cw = 100;
        for (int i = 0; i < 4; i++)
        {
            int cx = W - 20 - (2 - i % 2) * cw - 10, cy = i < 2 ? 22 : 82;
            Txt(g, sl[i], Theme.F9, Theme.Muted, new Rectangle(cx, cy, cw, 18), TextFormatFlags.Left);
            Txt(g, sv[i], Theme.F13b, Theme.Text, new Rectangle(cx, cy + 20, cw, 24), TextFormatFlags.Left);
        }
        int y = 166;
        List<KeyValuePair<string, double>> top = Sorted(a.Games);
        Card(g, new Rectangle(0, y, W, 66), false); Tile(g, new Rectangle(14, y + 13, 40, 40), top.Count > 0 ? top[0].Key : "?", top.Count > 0 ? PL(a, top[0].Key) : 0);
        Txt(g, "Most played", Theme.F9, Theme.Muted, new Rectangle(68, y + 12, 200, 18), TextFormatFlags.Left);
        Txt(g, top.Count > 0 ? top[0].Key : "Nothing yet", Theme.F95b, Theme.Text, new Rectangle(68, y + 32, W - 260, 22), TextFormatFlags.Left);
        Txt(g, top.Count > 0 ? D(top[0].Value) : "", Theme.F13b, Theme.Text, new Rectangle(W - 170, y + 21, 156, 24), TextFormatFlags.Right);
        y += 82;
        DateTime td = DateTime.Today; DateTime[] bs; string[] lab; string title;
        if (Period == 0) { bs = new DateTime[25]; lab = new string[24]; for (int i = 0; i <= 24; i++) bs[i] = td.AddHours(i); for (int i = 0; i < 24; i++) lab[i] = bs[i].ToString("h tt").ToLower(); title = "By hour"; }
        else if (Period == 3) { DateTime m0 = new DateTime(td.Year, td.Month, 1).AddMonths(-11); bs = new DateTime[13]; lab = new string[12]; for (int i = 0; i <= 12; i++) bs[i] = m0.AddMonths(i); for (int i = 0; i < 12; i++) lab[i] = bs[i].ToString("MMM"); title = "By month - last 12 months"; }
        else { int n = Period == 1 ? 7 : 30; DateTime d0 = td.AddDays(-(n - 1)); bs = new DateTime[n + 1]; lab = new string[n]; for (int i = 0; i <= n; i++) bs[i] = d0.AddDays(i); for (int i = 0; i < n; i++) lab[i] = n == 7 ? bs[i].ToString("ddd") : bs[i].Day.ToString(); title = "By day"; }
        Chart(g, new Rectangle(0, y, W, 250), title, lab, Buckets(bs)); y += 268;
        Head(g, "Breakdown by game", y, W, a.Games.Count + (a.Games.Count == 1 ? " game" : " games")); y += 32;
        return GameRows(g, W, y, a, 20);
    }
    int SessionsPage(Graphics g, int W)
    {
        List<PlayRec> l = new List<PlayRec>(); foreach (PlayRec r in Recs) if ((r.E - r.S).TotalSeconds >= 1) l.Add(r);
        l.Sort(delegate(PlayRec x, PlayRec y2) { return y2.E.CompareTo(x.E); });
        Head(g, "Recent sessions", 0, W, l.Count + (l.Count == 1 ? " session" : " sessions"));
        int y = 32; DateTime lastDay = DateTime.MinValue;
        if (l.Count == 0) { Txt(g, "No sessions yet. They appear here once an account is in a game.", Theme.F9, Theme.Muted, new Rectangle(2, y + 14, W, 22), TextFormatFlags.HorizontalCenter); return y + 54; }
        for (int i = 0; i < l.Count && i < 150; i++)
        {
            PlayRec r = l[i]; DateTime s = r.S.ToLocalTime(), e2 = r.E.ToLocalTime();
            if (s.Date != lastDay)
            {
                lastDay = s.Date; int dd = (int)Math.Round((DateTime.Today - s.Date).TotalDays);
                Txt(g, dd == 0 ? "Today" : dd == 1 ? "Yesterday" : s.ToString("dddd, MMM d"), Theme.F95b, Theme.AccentHi, new Rectangle(2, y + 6, W, 20), TextFormatFlags.Left); y += 32;
            }
            Card(g, new Rectangle(0, y, W, 58), false); Tile(g, new Rectangle(12, y + 9, 40, 40), GName(r), r.PlaceId);
            Txt(g, GName(r), Theme.F95b, Theme.Text, new Rectangle(64, y + 9, W - 200, 20), TextFormatFlags.Left);
            Txt(g, s.ToString("h:mm tt") + " - " + e2.ToString("h:mm tt") + "   -   " + AName(r.Uid), Theme.F9, Theme.Muted, new Rectangle(64, y + 31, W - 200, 18), TextFormatFlags.Left);
            Txt(g, D((r.E - r.S).TotalSeconds), Theme.F13b, Theme.Text, new Rectangle(W - 130, y + 17, 118, 24), TextFormatFlags.Right);
            y += 66;
        }
        return y;
    }
}

static class Native
{
    [DllImport("user32.dll")] static extern bool ShowScrollBar(IntPtr h, int bar, bool show);
    public static void NoHScroll(ScrollableControl c)
    {
        try { c.HorizontalScroll.Enabled = false; c.HorizontalScroll.Visible = false; if (c.IsHandleCreated) ShowScrollBar(c.Handle, 0, false); } catch { }
    }
}

// ---------------------------------------------------------------- Wrapped (story slides, Spotify style)
class WrappedView : Control
{
    public List<PlayRec> Recs = new List<PlayRec>(); public Func<long, string> NameOf;
    public bool Year, Hold; public int YearNum = DateTime.Now.Year; public Func<long, Image> IconOf;
    public void Go(int i) { cur = Math.Max(0, Math.Min(slides.Count - 1, i)); slideStart = sw.Elapsed.TotalSeconds; }
    PlayView.Agg a = new PlayView.Agg(); string title = ""; int spanDays = 30;
    List<int> slides = new List<int>(); int cur; System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); double slideStart;
    System.Windows.Forms.Timer tm;
    const int VW = 540, VH = 840; const double SlideSecs = 6.5, AnimSecs = 2.2;
    static readonly Color[][] Pal = new Color[][] {
        new Color[] { Color.FromArgb(38, 105, 245), Color.FromArgb(124, 84, 255) }, new Color[] { Color.FromArgb(20, 160, 200), Color.FromArgb(38, 80, 235) },
        new Color[] { Color.FromArgb(104, 70, 240), Color.FromArgb(214, 70, 180) }, new Color[] { Color.FromArgb(30, 60, 200), Color.FromArgb(20, 170, 190) },
        new Color[] { Color.FromArgb(70, 60, 220), Color.FromArgb(40, 140, 255) }, new Color[] { Color.FromArgb(150, 70, 235), Color.FromArgb(50, 100, 245) } };
    static Dictionary<string, Font> fonts = new Dictionary<string, Font>();

    public WrappedView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); BackColor = Theme.Card; Cursor = Cursors.Hand;
        tm = new System.Windows.Forms.Timer { Interval = 33 };
        tm.Tick += delegate
        {
            if (!Visible) return;
            if (!Hold && cur < slides.Count - 1 && sw.Elapsed.TotalSeconds - slideStart > SlideSecs) { cur++; slideStart = sw.Elapsed.TotalSeconds; }
            Invalidate();
        };
    }
    protected override void OnVisibleChanged(EventArgs e) { tm.Enabled = Visible; if (Visible && !Hold) Restart(); if (Visible) { if (!Hold) Music.Start(); } else Music.Stop(); base.OnVisibleChanged(e); }
    public string Credit { get { return Music.Current != null && !Music.Muted ? Music.Credit(Music.Current) : null; } }
    protected override void Dispose(bool d) { if (d) tm.Dispose(); base.Dispose(d); }
    public void Restart() { cur = 0; slideStart = sw.Elapsed.TotalSeconds; Invalidate(); }

    // slide ids: 0 intro, 1 hours, 2 top game, 3 top 5, 4 main account, 5 biggest day, 6 longest session, 7 streak, 8 summary, 9 no data, 10 personality
    public void Rebuild()
    {
        DateTime f, t;
        if (Year) { f = new DateTime(YearNum, 1, 1).ToUniversalTime(); t = new DateTime(YearNum + 1, 1, 1).ToUniversalTime(); title = YearNum.ToString(); spanDays = YearNum == DateTime.Now.Year ? DateTime.Now.DayOfYear : (DateTime.IsLeapYear(YearNum) ? 366 : 365); }
        else { f = DateTime.Today.AddDays(-29).ToUniversalTime(); t = DateTime.MaxValue; title = "Last 30 days"; spanDays = 30; }
        a = PlayView.Build(Recs, NameOf, f, t);
        slides.Clear(); slides.Add(0);
        if (a.Total <= 0) slides.Add(9);
        else
        {
            slides.Add(1); slides.Add(2); if (a.Games.Count >= 2) slides.Add(3); if (a.Accts.Count >= 2) slides.Add(4);
            slides.Add(5); slides.Add(6); slides.Add(7); slides.Add(10); slides.Add(8);
        }
        Restart();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        double sc = Math.Min((Width - 20) / (double)VW, (Height - 16) / (double)VH), left = (Width - VW * sc) / 2;
        if (e.X < left + VW * sc / 3) { if (cur > 0) cur--; } else if (cur < slides.Count - 1) cur++;
        slideStart = sw.Elapsed.TotalSeconds; Invalidate(); base.OnMouseDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.Clear(Theme.Card);
        if (slides.Count == 0) return;
        double sc = Math.Min((Width - 20) / (double)VW, (Height - 16) / (double)VH);
        g.TranslateTransform((float)((Width - VW * sc) / 2), (float)((Height - VH * sc) / 2)); g.ScaleTransform((float)sc, (float)sc);
        double el = sw.Elapsed.TotalSeconds - slideStart;
        Draw(g, slides[cur], Math.Min(1.0, el / AnimSecs), sw.Elapsed.TotalSeconds, true, Math.Min(1.0, el / SlideSecs), cur, Credit);
    }

    public static string FindFfmpeg()
    {
        try
        {
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) { try { string p = System.IO.Path.Combine(d.Trim(), "ffmpeg.exe"); if (d.Trim().Length > 0 && System.IO.File.Exists(p)) return p; } catch { } }
            string la = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
            string link = System.IO.Path.Combine(la, "Microsoft\\WinGet\\Links\\ffmpeg.exe"); if (System.IO.File.Exists(link)) return link;
            string pk = System.IO.Path.Combine(la, "Microsoft\\WinGet\\Packages");
            if (System.IO.Directory.Exists(pk)) foreach (string f in System.IO.Directory.GetFiles(pk, "ffmpeg.exe", System.IO.SearchOption.AllDirectories)) return f;
        }
        catch { }
        return null;
    }

    // renders the whole story to an MP4 (30 fps, 540x840) by piping raw frames into ffmpeg
    public bool ExportVideo(string outPath, string music, string credit, int crf, out string error)
    {
        error = null; string ff = FindFfmpeg();
        if (ff == null) { error = "ffmpeg was not found on this PC."; return false; }
        if (slides.Count == 0) { error = "Nothing to render yet."; return false; }
        List<int> sl = new List<int>(slides); int fps = 30; double per = 4.6, hold = 3.0; int total = 0; int[] frames = new int[sl.Count];
        for (int i = 0; i < sl.Count; i++) { frames[i] = (int)((i == sl.Count - 1 ? per + hold : per) * fps); total += frames[i]; }
        double dur = total / (double)fps; System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
        string args = "-y -loglevel error -f rawvideo -pix_fmt bgra -s " + VW + "x" + VH + " -r " + fps + " -i - "
            + (music != null ? "-i \"" + music + "\" -af \"afade=t=in:d=1,afade=t=out:st=" + (dur - 2).ToString("0.00", ic) + ":d=2,volume=0.18\" -c:a aac -b:a 128k " : "-an ")
            + "-c:v libx264 -preset veryfast -crf " + crf + " -pix_fmt yuv420p -t " + dur.ToString("0.00", ic) + " -movflags +faststart \"" + outPath + "\"";
        System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(ff, args) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true };
        System.Text.StringBuilder err = new System.Text.StringBuilder();
        using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
        {
            p.ErrorDataReceived += delegate(object o, System.Diagnostics.DataReceivedEventArgs e) { if (e.Data != null) err.AppendLine(e.Data); }; p.BeginErrorReadLine();
            try
            {
                using (Bitmap bmp = new Bitmap(VW, VH, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    byte[] buf = new byte[VW * VH * 4]; double phase = 0; System.IO.Stream so = p.StandardInput.BaseStream;
                    for (int si = 0; si < sl.Count; si++)
                        for (int f = 0; f < frames[si]; f++, phase += 1.0 / fps)
                        {
                            g.ResetTransform(); g.ResetClip(); g.Clear(Color.FromArgb(10, 14, 27));
                            Draw(g, sl[si], Math.Min(1.0, f / (double)fps / AnimSecs), phase, true, Math.Min(1.0, f / (double)(per * fps)), si, credit);
                            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, VW, VH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                            System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, buf, 0, buf.Length); bmp.UnlockBits(bd);
                            so.Write(buf, 0, buf.Length);
                        }
                }
                p.StandardInput.Close();
            }
            catch (Exception ex) { error = ex.Message; try { p.Kill(); } catch { } return false; }
            if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } error = "ffmpeg timed out."; return false; }
            if (p.ExitCode != 0) { error = "ffmpeg failed: " + err.ToString().Trim(); return false; }
        }
        return System.IO.File.Exists(outPath);
    }

    public Bitmap Render(int scale)
    {
        Bitmap bmp = new Bitmap(VW * scale, VH * scale);
        using (Graphics g = Graphics.FromImage(bmp)) { g.ScaleTransform(scale, scale); Draw(g, slides[slides.Count - 1], 1.0, 3.0, false, 0, slides.Count - 1, null); }
        return bmp;
    }

    // ---- drawing (virtual 540x840 canvas; DrawString so it scales cleanly for the export)
    static double Ease(double x) { x = Math.Max(0, Math.Min(1, x)); return 1 - Math.Pow(1 - x, 3); }
    static double Seg(double t, double d, double len) { return Ease((t - d) / len); }
    static Font F(float px, bool bold)
    {
        string k = px + (bold ? "b" : "r"); Font f;
        lock (fonts) { if (!fonts.TryGetValue(k, out f)) { f = new Font("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); fonts[k] = f; } }
        return f;
    }
    static void T(Graphics g, string s, float px, bool bold, Color c, double a, float x, float y, float w, float h, StringAlignment al)
    {
        if (a <= 0.01) return;
        s = Clean(s);
        using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(c.A * Math.Min(1, a)), c)))
        using (StringFormat sf = new StringFormat { Alignment = al, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord })
            g.DrawString(s, F(px, bold), b, new RectangleF(x, y + (float)((1 - Math.Min(1, a)) * 26), w, h), sf);
    }
    void Ico(Graphics g, string name, Rectangle r, double al)
    {
        long pl; Image im = null; if (a.Place.TryGetValue(name, out pl) && IconOf != null) im = IconOf(pl);
        using (GraphicsPath p = Theme.Round(r, Math.Max(8, r.Width / 5)))
        {
            if (im != null)
            {
                GraphicsState st = g.Save(); g.SetClip(p, CombineMode.Intersect);
                using (ImageAttributes ia = new ImageAttributes()) { ColorMatrix cm = new ColorMatrix(); cm.Matrix33 = (float)Math.Min(1, al); ia.SetColorMatrix(cm); lock (Theme.ImgLock) g.DrawImage(im, r, 0, 0, im.Width, im.Height, GraphicsUnit.Pixel, ia); }
                g.Restore(st); return;
            }
            Color gc = Theme.ColorFromName(name);
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, al)), (int)(gc.R * 0.55), (int)(gc.G * 0.55), (int)(gc.B * 0.55)))) g.FillPath(b, p);
        }
        T(g, FirstLetter(name), r.Height * 0.58f, true, Color.White, al, r.X, r.Y + r.Height * 0.16f, r.Width, r.Height, StringAlignment.Center);
    }
    // GDI+ DrawString has no emoji fallback, so drop emoji/symbol characters (they would show as empty boxes)
    static string Clean(string s)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        foreach (char ch in s)
        {
            System.Globalization.UnicodeCategory k = char.GetUnicodeCategory(ch);
            if (k == System.Globalization.UnicodeCategory.Surrogate || k == System.Globalization.UnicodeCategory.OtherSymbol || k == System.Globalization.UnicodeCategory.PrivateUse || k == System.Globalization.UnicodeCategory.Format || ch == '️') continue;
            sb.Append(ch);
        }
        string r = sb.ToString().Replace("[ ", "[").Replace("  ", " ").Trim();
        return r.Length > 0 ? r : s;
    }
    // the first rule that fits wins; each gives a name, a one-line tagline and the stat that earned it
    void Personality(out string name, out string tag, out string why)
    {
        double tot = a.Total, night = 0, morn = 0; for (int h = 0; h < 24; h++) { if (h >= 22 || h < 4) night += a.Hours[h]; if (h >= 5 && h < 11) morn += a.Hours[h]; }
        List<KeyValuePair<string, double>> gl = PlayView.Sorted(a.Games); double top = gl[0].Value / tot; int lg, cu; PlayView.Streaks(a.Days, out lg, out cu);
        double avg = tot / Math.Max(1, a.Sessions);
        if (night / tot >= 0.4) { name = "The Night Owl"; tag = "The server list looks best after dark."; why = (int)Math.Round(100 * night / tot) + "% of your playtime was between 10pm and 4am"; }
        else if (morn / tot >= 0.35) { name = "The Early Bird"; tag = "Up before everyone else, already in a game."; why = (int)Math.Round(100 * morn / tot) + "% of your playtime was before 11am"; }
        else if (a.LongestSess >= 4 * 3600 || avg >= 90 * 60) { name = "The Marathoner"; tag = "One more round turns into an afternoon."; why = "Your longest session ran " + D(a.LongestSess); }
        else if (lg >= 7 && a.Days.Count >= spanDays * 0.6) { name = "The Streaker"; tag = "Showing up every single day."; why = "You played " + a.Days.Count + " of " + spanDays + " days"; }
        else if (a.Games.Count >= 8 && top < 0.4) { name = "The Explorer"; tag = "Always on to the next game."; why = "You tried " + a.Games.Count + " different games"; }
        else if (top >= 0.6) { name = "The Loyalist"; tag = "You know what you like."; why = (int)Math.Round(100 * top) + "% of your time went to " + gl[0].Key; }
        else if (a.Accts.Count >= 3) { name = "The Multitasker"; tag = "Why play on one account?"; why = "You played across " + a.Accts.Count + " accounts"; }
        else { name = "The Cruiser"; tag = "Easy sessions, no pressure."; why = "About " + D(avg) + " per session on average"; }
    }
    static string D(double s) { return Theme.Fmt(TimeSpan.FromSeconds(Math.Round(s))); }
    static string GN(PlayRec r) { return PlayView.GName(r); }

    void Draw(Graphics g, int id, double t, double phase, bool progress, double slideFrac, int curIdx, string credit)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        Rectangle full = new Rectangle(0, 0, VW, VH);
        Color c1 = Pal[(id == 8 ? 0 : id) % Pal.Length][0], c2 = Pal[(id == 8 ? 0 : id) % Pal.Length][1];
        Color W = Color.White, Soft = Color.FromArgb(215, 255, 255, 255);
        using (GraphicsPath clip = Theme.Round(full, 28))
        {
            g.SetClip(clip);
            using (LinearGradientBrush b = new LinearGradientBrush(full, c1, c2, 62f)) g.FillRectangle(b, full);
            for (int k = 0; k < 3; k++)
            {
                float r = 150 + 45 * k, cx = (float)(VW * (0.15 + 0.35 * k) + 46 * Math.Sin(phase * 0.55 + k * 2.1)), cy = (float)(VH * (0.2 + 0.28 * k) + 46 * Math.Cos(phase * 0.45 + k * 1.3));
                using (SolidBrush b = new SolidBrush(Color.FromArgb(22, 255, 255, 255))) g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
            }
            StringAlignment C = StringAlignment.Center;
            double total = a.Total;
            List<KeyValuePair<string, double>> gl = PlayView.Sorted(a.Games);
            switch (id)
            {
                case 0:
                    T(g, "MULTIRBX", 22, true, Soft, Seg(t, 0.0, 0.4), 0, 250, VW, 30, C);
                    T(g, "Wrapped", 96, true, W, Seg(t, 0.12, 0.5), 0, 290, VW, 120, C);
                    T(g, title, 38, true, W, Seg(t, 0.3, 0.5), 0, 430, VW, 50, C);
                    T(g, "Your Roblox, by the numbers.", 21, false, Soft, Seg(t, 0.5, 0.5), 0, 500, VW, 30, C);
                    break;
                case 1:
                    {
                        double v = total * Seg(t, 0.15, 0.85); int h = (int)(v / 3600), m = (int)(v / 60) % 60;
                        T(g, "You spent", 30, false, Soft, Seg(t, 0, 0.4), 0, 190, VW, 40, C);
                        T(g, h > 0 ? h.ToString() : m.ToString(), 190, true, W, Seg(t, 0.05, 0.4), 0, 250, VW, 230, C);
                        T(g, h > 0 ? (h == 1 ? "hour" : "hours") : (m == 1 ? "minute" : "minutes"), 40, true, W, Seg(t, 0.25, 0.4), 0, 480, VW, 50, C);
                        if (h > 0) T(g, "and " + m + (m == 1 ? " minute" : " minutes"), 28, false, Soft, Seg(t, 0.4, 0.4), 0, 540, VW, 40, C);
                        T(g, "playing Roblox across " + a.Sessions + (a.Sessions == 1 ? " session" : " sessions"), 20, false, Soft, Seg(t, 0.6, 0.4), 40, 640, VW - 80, 30, C);
                    }
                    break;
                case 2:
                    {
                        T(g, "Your #1 game", 30, true, Soft, Seg(t, 0, 0.4), 0, 120, VW, 40, C);
                        double pa = Seg(t, 0.12, 0.5); Color gc = Theme.ColorFromName(gl[0].Key);
                        float sz = (float)(220 * (0.7 + 0.3 * pa)), sx = (VW - sz) / 2, sy = 200 + (220 - sz) / 2;
                        Ico(g, gl[0].Key, new Rectangle((int)sx, (int)sy, (int)sz, (int)sz), pa);
                        T(g, gl[0].Key, 36, true, W, Seg(t, 0.3, 0.5), 40, 450, VW - 80, 110, C);
                        T(g, D(gl[0].Value * Seg(t, 0.4, 0.7)), 48, true, W, Seg(t, 0.4, 0.5), 0, 590, VW, 60, C);
                        T(g, (int)Math.Round(100 * gl[0].Value / total) + "% of your playtime", 22, false, Soft, Seg(t, 0.6, 0.5), 0, 660, VW, 30, C);
                    }
                    break;
                case 3:
                    T(g, "Your top games", 34, true, W, Seg(t, 0, 0.4), 0, 90, VW, 44, C);
                    for (int i = 0; i < gl.Count && i < 5; i++)
                    {
                        double ra = Seg(t, 0.15 + 0.13 * i, 0.5); float y = 180 + i * 118;
                        T(g, (i + 1).ToString(), 40, true, Color.FromArgb(150, 255, 255, 255), ra, 24, y + 12, 50, 50, StringAlignment.Near);
                        Ico(g, gl[i].Key, new Rectangle(76, (int)y, 78, 78), ra);
                        T(g, gl[i].Key, 25, true, W, ra, 168, y, VW - 208, 34, StringAlignment.Near);
                        T(g, D(gl[i].Value), 20, false, Soft, ra, 168, y + 38, VW - 208, 26, StringAlignment.Near);
                        Rectangle tr = new Rectangle(168, (int)(y + 74), VW - 208, 8);
                        using (GraphicsPath tp = Theme.Round(tr, 4)) using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(60 * ra), 255, 255, 255))) g.FillPath(b, tp);
                        int bw = Math.Max(8, (int)(tr.Width * gl[i].Value / gl[0].Value * ra));
                        using (GraphicsPath bp = Theme.Round(new Rectangle(tr.X, tr.Y, bw, tr.Height), 4)) using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * ra), 255, 255, 255))) g.FillPath(b, bp);
                    }
                    break;
                case 4:
                    {
                        List<KeyValuePair<string, double>> al = PlayView.Sorted(a.Accts);
                        T(g, "Your main account", 30, true, Soft, Seg(t, 0, 0.4), 0, 210, VW, 40, C);
                        T(g, al[0].Key, 56, true, W, Seg(t, 0.15, 0.5), 30, 290, VW - 60, 140, C);
                        T(g, D(al[0].Value * Seg(t, 0.3, 0.7)), 44, true, W, Seg(t, 0.3, 0.5), 0, 450, VW, 60, C);
                        T(g, (int)Math.Round(100 * al[0].Value / total) + "% of your playtime", 22, false, Soft, Seg(t, 0.5, 0.5), 0, 520, VW, 30, C);
                    }
                    break;
                case 5:
                    {
                        double bd = 0; DateTime bday = DateTime.Today; foreach (KeyValuePair<DateTime, double> d in a.Days) if (d.Value > bd) { bd = d.Value; bday = d.Key; }
                        T(g, "Your biggest day", 30, true, Soft, Seg(t, 0, 0.4), 0, 200, VW, 40, C);
                        T(g, bday.ToString("MMM d"), 80, true, W, Seg(t, 0.12, 0.5), 0, 260, VW, 110, C);
                        T(g, bday.ToString("dddd"), 30, false, Soft, Seg(t, 0.25, 0.5), 0, 380, VW, 40, C);
                        T(g, D(bd * Seg(t, 0.35, 0.7)), 76, true, W, Seg(t, 0.35, 0.5), 0, 470, VW, 100, C);
                        T(g, "of non-stop Roblox", 22, false, Soft, Seg(t, 0.6, 0.5), 0, 590, VW, 30, C);
                    }
                    break;
                case 6:
                    {
                        PlayRec lr = a.LongestRec;
                        T(g, "Your longest session", 30, true, Soft, Seg(t, 0, 0.4), 0, 200, VW, 40, C);
                        T(g, D(a.LongestSess * Seg(t, 0.15, 0.8)), 96, true, W, Seg(t, 0.15, 0.5), 0, 270, VW, 130, C);
                        T(g, "in " + GN(lr), 30, true, W, Seg(t, 0.4, 0.5), 40, 440, VW - 80, 110, C);
                        T(g, lr.S.ToLocalTime().ToString("dddd, MMM d"), 22, false, Soft, Seg(t, 0.55, 0.5), 0, 570, VW, 30, C);
                    }
                    break;
                case 7:
                    {
                        int lg, cur2; PlayView.Streaks(a.Days, out lg, out cur2);
                        T(g, "Your longest streak", 30, true, Soft, Seg(t, 0, 0.4), 0, 190, VW, 40, C);
                        T(g, ((int)Math.Round(lg * Seg(t, 0.1, 0.8))).ToString(), 200, true, W, Seg(t, 0.05, 0.4), 0, 240, VW, 240, C);
                        T(g, lg == 1 ? "day in a row" : "days in a row", 38, true, W, Seg(t, 0.35, 0.4), 0, 490, VW, 50, C);
                        T(g, "You played on " + a.Days.Count + " of " + spanDays + " days", 22, false, Soft, Seg(t, 0.55, 0.5), 0, 580, VW, 30, C);
                    }
                    break;
                case 10:
                    {
                        string pn, pt, pw; Personality(out pn, out pt, out pw);
                        T(g, "Your Roblox personality", 28, true, Soft, Seg(t, 0, 0.4), 0, 230, VW, 40, C);
                        T(g, pn, 64, true, W, Seg(t, 0.15, 0.5), 20, 300, VW - 40, 160, C);
                        T(g, pt, 26, false, W, Seg(t, 0.4, 0.5), 50, 470, VW - 100, 80, C);
                        T(g, pw, 21, false, Soft, Seg(t, 0.6, 0.5), 50, 590, VW - 100, 70, C);
                    }
                    break;
                case 8:
                    {
                        int lg, cur2; PlayView.Streaks(a.Days, out lg, out cur2);
                        T(g, "MULTIRBX WRAPPED", 20, true, Soft, Seg(t, 0, 0.3), 0, 52, VW, 28, C);
                        T(g, title, 52, true, W, Seg(t, 0.05, 0.4), 0, 84, VW, 70, C);
                        T(g, D(total), 84, true, W, Seg(t, 0.12, 0.5), 0, 170, VW, 110, C);
                        T(g, "of playtime", 22, false, Soft, Seg(t, 0.2, 0.4), 0, 282, VW, 30, C);
                        T(g, "TOP GAMES", 17, true, Soft, Seg(t, 0.28, 0.4), 50, 350, VW - 100, 24, StringAlignment.Near);
                        for (int i = 0; i < gl.Count && i < 3; i++)
                        {
                            double ra = Seg(t, 0.32 + 0.1 * i, 0.4); float y = 388 + i * 74;
                            Ico(g, gl[i].Key, new Rectangle(50, (int)y - 4, 62, 62), ra);
                            T(g, gl[i].Key, 25, true, W, ra, 126, y - 2, VW - 176, 34, StringAlignment.Near);
                            T(g, D(gl[i].Value), 19, false, Soft, ra, 126, y + 32, VW - 176, 26, StringAlignment.Near);
                        }
                        double[] sv = { a.Sessions, a.Games.Count, lg }; string[] sl = { "sessions", "games", lg == 1 ? "day streak" : "day streak" };
                        for (int i = 0; i < 3; i++)
                        {
                            double ra = Seg(t, 0.6 + 0.08 * i, 0.4); float x = 50 + i * ((VW - 100) / 3f);
                            T(g, sv[i].ToString(), 46, true, W, ra, x, 640, 150, 60, StringAlignment.Near);
                            T(g, sl[i], 18, false, Soft, ra, x, 700, 150, 26, StringAlignment.Near);
                        }
                        T(g, "Made with MultiRbx", 17, false, Color.FromArgb(180, 255, 255, 255), Seg(t, 0.8, 0.3), 0, 778, VW, 24, C);
                    }
                    break;
                default:
                    T(g, "Nothing here yet", 40, true, W, Seg(t, 0.1, 0.5), 0, 330, VW, 56, C);
                    T(g, "Play for a while and your Wrapped will fill in.", 22, false, Soft, Seg(t, 0.3, 0.5), 50, 400, VW - 100, 60, C);
                    break;
            }
            if (progress)
            {
                int n = slides.Count; float gap = 6, w = (VW - 40 - gap * (n - 1)) / n;
                for (int i = 0; i < n; i++)
                {
                    RectangleF r = new RectangleF(20 + i * (w + gap), 18, w, 4);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(80, 255, 255, 255))) g.FillRectangle(b, r);
                    double fr = i < curIdx ? 1 : i == curIdx ? slideFrac : 0;
                    using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, r.X, r.Y, (float)(r.Width * fr), r.Height);
                }
            }
            if (!string.IsNullOrEmpty(credit)) T(g, "Music: " + credit + (credit.StartsWith("MultiRbx") ? "" : " - NoCopyrightSounds"), 14, false, Color.FromArgb(190, 255, 255, 255), 1, 20, 806, VW - 40, 20, StringAlignment.Center);
            g.ResetClip();
        }
    }
    static string FirstLetter(string n) { foreach (char ch in n) if (char.IsLetterOrDigit(ch)) return ch.ToString().ToUpper(); return "?"; }
}


// ---------------------------------------------------------------- background music for Wrapped (MP3s in the "music" folder next to the exe)
static class Music
{
    public static string Current, last; public static bool Muted, Playing; static Random rnd = new Random(); static System.Windows.Media.MediaPlayer mp;
    // the music folder lives in %APPDATA%\MultiRbx\music so it works wherever the exe is copied; a "music" folder next to the exe is also read
    public static string Dir { get { return System.IO.Path.Combine(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MultiRbx"), "music"); } }
    static string NextToExe { get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "music"); } }
    // files named "... ft. Someone" / "feat." have a singer, and Wrapped should have no words, so those are skipped
    // the built-in tracks are embedded in the exe and unpacked to musicundled the first time they are needed
    static bool unpacked;
    static void Unpack()
    {
        if (unpacked) return; unpacked = true;
        try
        {
            string bd = System.IO.Path.Combine(Dir, "bundled"); System.IO.Directory.CreateDirectory(bd);
            System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
            foreach (string rn in asm.GetManifestResourceNames())
            {
                if (!rn.StartsWith("music/")) continue;
                string dest = System.IO.Path.Combine(bd, rn.Substring(6).Replace("_", " "));
                if (System.IO.File.Exists(dest)) continue;
                using (System.IO.Stream s = asm.GetManifestResourceStream(rn)) using (System.IO.FileStream fs = System.IO.File.Create(dest)) s.CopyTo(fs);
            }
        }
        catch { }
    }
    public static string[] Files()
    {
        try
        {
            Unpack();
            List<string> l = new List<string>();
            foreach (string dir in new string[] { Dir, System.IO.Path.Combine(Dir, "bundled"), NextToExe })
                if (System.IO.Directory.Exists(dir))
                    foreach (string f in System.IO.Directory.GetFiles(dir, "*.mp3")) if (!System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetFileName(f), @"(^|[^A-Za-z])(ft|feat)([^A-Za-z]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) l.Add(f);
            return l.ToArray();
        }
        catch { return new string[0]; }
    }
    // "Artist - Title [NCS Release].mp3" -> "Artist - Title"
    public static string Credit(string f) { return System.Text.RegularExpressions.Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(f), @"\s*[\[(].*?[\])]", "").Trim(); }
    public static void Pick()
    {
        string[] fs = Files(); if (fs.Length == 0) { Current = null; return; }
        string c; int n = 0; do { c = fs[rnd.Next(fs.Length)]; } while (fs.Length > 1 && c == last && ++n < 20);
        Current = c; last = c;
    }
    public static void Start()
    {
        Stop(); if (Muted) return; Pick(); if (Current == null) return;
        try
        {
            mp = new System.Windows.Media.MediaPlayer { Volume = 0.10 };
            System.Windows.Media.MediaPlayer m = mp; m.MediaEnded += delegate { m.Position = TimeSpan.Zero; m.Play(); };
            m.Open(new Uri(Current)); m.Play(); Playing = true;
        }
        catch { Playing = false; }
    }
    public static void Stop() { if (mp != null) { try { mp.Stop(); mp.Close(); } catch { } mp = null; } Playing = false; }
}

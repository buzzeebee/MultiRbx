// The "What's new" window: a hero panel (logo, version) on the left and a scrolling list of added / improved / fixed items on the right.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

class NoteItem { public bool Header; public string Ver = "", Kind = "New", Title = "", Desc = "", Glyph = ""; public Color Tone; public int Y, H; }

// scrolling list of notes; wheel and a thin draggable scrollbar
class ChangeList : Control
{
    List<NoteItem> items = new List<NoteItem>(); int scroll, total; bool drag; int dragOff;
    public ChangeList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.AllPaintingInWmPaint, true);
        BackColor = Theme.Side;
    }
    public void Load(List<NoteItem> l) { items = l; scroll = 0; Relayout(); Invalidate(); }
    int ContentW { get { return Math.Max(100, Width - 22); } }
    void Relayout()
    {
        int w = ContentW, y = 0;
        foreach (NoteItem n in items)
        {
            n.Y = y;
            if (n.Header) n.H = 40;
            else
            {
                Size s = TextRenderer.MeasureText(n.Desc, Theme.F9, new Size(w - 68, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                n.H = Math.Max(58, 8 + 24 + 2 + s.Height + 12);
            }
            y += n.H + (n.Header ? 0 : 6);
        }
        total = y; ClampScroll();
    }
    void ClampScroll() { scroll = Math.Max(0, Math.Min(Math.Max(0, total - Height), scroll)); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (!Focused) Focus(); }
    protected override void OnMouseWheel(MouseEventArgs e) { scroll -= e.Delta / 120 * 70; ClampScroll(); Invalidate(); }
    Rectangle Thumb()
    {
        if (total <= Height) return Rectangle.Empty;
        int th = Math.Max(34, Height * Height / total);
        int ty = (int)((long)scroll * (Height - th) / Math.Max(1, total - Height));
        return new Rectangle(Width - 8, ty, 6, th);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (total <= Height || e.X < Width - 18) return;
        Rectangle t = Thumb(); drag = true; dragOff = t.Contains(e.Location) ? e.Y - t.Y : t.Height / 2; OnMouseMove(e);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!drag) return;
        Rectangle t = Thumb(); int th = t.Height, span = Math.Max(1, Height - th);
        int ty = Math.Max(0, Math.Min(span, e.Y - dragOff));
        scroll = (int)((long)ty * (total - Height) / span); ClampScroll(); Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e) { drag = false; }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Side);
        int w = ContentW;
        foreach (NoteItem n in items)
        {
            int y = n.Y - scroll; if (y + n.H < 0 || y > Height) continue;
            if (n.Header)
            {
                TextRenderer.DrawText(g, "Version " + n.Ver, Theme.F12b, new Rectangle(0, y + 8, w, 24), Theme.AccentHi, TextFormatFlags.Left | TextFormatFlags.NoPadding);
                using (Pen p = new Pen(Theme.Tint(Theme.Border, 200))) g.DrawLine(p, 0, y + 36, w, y + 36);
                continue;
            }
            Rectangle tile = new Rectangle(0, y + 6, 46, 46);
            using (GraphicsPath tp = Theme.Round(tile, 12))
            {
                using (SolidBrush b = new SolidBrush(Theme.Tint(n.Tone, 34))) g.FillPath(b, tp);
                using (Pen p = new Pen(Theme.Tint(n.Tone, 80))) g.DrawPath(p, tp);
            }
            Theme.DrawIcon(g, n.Glyph, 15f, n.Tone, tile);
            Size ts = TextRenderer.MeasureText(n.Title, Theme.F105b, new Size(w, 24), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, n.Title, Theme.F105b, new Rectangle(62, y + 8, w - 62, 22), Theme.Text, TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            // badge
            Size bs = TextRenderer.MeasureText(n.Kind, Theme.F8, new Size(200, 20), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            Rectangle badge = new Rectangle(Math.Min(62 + ts.Width + 10, w - bs.Width - 18), y + 10, bs.Width + 16, 18);
            using (GraphicsPath bp = Theme.Round(badge, 9))
            {
                using (SolidBrush b = new SolidBrush(Theme.Tint(n.Tone, 48))) g.FillPath(b, bp);
                using (Pen p = new Pen(Theme.Tint(n.Tone, 120))) g.DrawPath(p, bp);
            }
            TextRenderer.DrawText(g, n.Kind, Theme.F8, badge, n.Tone, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, n.Desc, Theme.F9, new Rectangle(62, y + 32, w - 68, n.H - 34), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        }
        if (total > Height)
        {
            using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Border, 150))) g.FillRectangle(b, Width - 6, 0, 3, Height);
            Rectangle t = Thumb();
            using (GraphicsPath tp = Theme.Round(new Rectangle(t.X, t.Y, 5, t.Height), 2))
            using (SolidBrush b = new SolidBrush(Theme.Tint(Theme.Muted, drag ? 230 : 150))) g.FillPath(b, tp);
        }
    }
}

// left panel: gradient, orbit around the logo, sparkles, pill, big version number
class HeroPanel : Control
{
    public Image Logo; public string Pill = "New Update", Version = "", Tagline = "A bigger, better MultiRbx.", Sub = "", Foot = "";
    public HeroPanel() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint, true); }
    static void Sparkle(Graphics g, float cx, float cy, float r, int alpha)
    {
        PointF[] p = { new PointF(cx, cy - r), new PointF(cx + r * 0.22f, cy - r * 0.22f), new PointF(cx + r, cy), new PointF(cx + r * 0.22f, cy + r * 0.22f),
                       new PointF(cx, cy + r), new PointF(cx - r * 0.22f, cy + r * 0.22f), new PointF(cx - r, cy), new PointF(cx - r * 0.22f, cy - r * 0.22f) };
        using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 150, 190, 255))) g.FillPolygon(b, p);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); Rectangle r = ClientRectangle;
        using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(9, 16, 46), Color.FromArgb(24, 72, 205), 72f)) g.FillRectangle(b, r);
        // soft diagonal light bands
        GraphicsState st = g.Save(); g.SetClip(r);
        using (SolidBrush b = new SolidBrush(Color.FromArgb(18, 120, 170, 255)))
        {
            g.FillPolygon(b, new Point[] { new Point(Width / 2, 0), new Point(Width, 0), new Point(Width, 150), new Point(Width / 2 + 60, 330) });
            g.FillPolygon(b, new Point[] { new Point(0, 240), new Point(90, 170), new Point(150, 560), new Point(0, 560) });
        }
        g.Restore(st);
        float cx = Width / 2f, cy = 150f;
        // glow
        using (GraphicsPath gp = new GraphicsPath())
        {
            gp.AddEllipse(cx - 150, cy - 130, 300, 260);
            using (PathGradientBrush pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(120, 70, 130, 255), SurroundColors = new Color[] { Color.FromArgb(0, 70, 130, 255) } }) g.FillPath(pg, gp);
        }
        // orbit: back half, logo, front half
        GraphicsState os = g.Save(); g.TranslateTransform(cx, cy); g.RotateTransform(-18f);
        using (Pen pen = new Pen(Color.FromArgb(150, 90, 160, 255), 4f)) g.DrawArc(pen, -128, -40, 256, 80, 180, 180);
        g.Restore(os);
        if (Logo != null)
        {
            Rectangle lr = new Rectangle((int)cx - 56, (int)cy - 56, 112, 112);
            using (GraphicsPath sp = new GraphicsPath()) { sp.AddEllipse(lr.X + 6, lr.Bottom - 6, lr.Width - 12, 16); using (SolidBrush sb = new SolidBrush(Color.FromArgb(70, 0, 0, 20))) g.FillPath(sb, sp); }
            lock (Theme.ImgLock) g.DrawImage(Logo, lr);
        }
        os = g.Save(); g.TranslateTransform(cx, cy); g.RotateTransform(-18f);
        using (Pen pen = new Pen(Color.FromArgb(235, 120, 180, 255), 4f)) g.DrawArc(pen, -128, -40, 256, 80, 0, 180);
        g.Restore(os);
        Sparkle(g, 52, 78, 11, 230); Sparkle(g, Width - 52, 118, 7, 200); Sparkle(g, 40, 224, 6, 170); Sparkle(g, Width - 70, 232, 9, 210);
        // pill
        Rectangle pill = new Rectangle((int)cx - 78, 262, 156, 36);
        using (GraphicsPath pp = Theme.Round(pill, 18))
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(70, 20, 60, 170))) g.FillPath(b, pp);
            using (Pen p = new Pen(Color.FromArgb(220, 110, 160, 255), 1.5f)) g.DrawPath(p, pp);
        }
        Theme.DrawIcon(g, Theme.Bolt, 11f, Color.White, new Rectangle(pill.X + 12, pill.Y, 24, pill.Height));
        TextRenderer.DrawText(g, Pill, Theme.F105b, new Rectangle(pill.X + 36, pill.Y, pill.Width - 40, pill.Height), Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        // name + version
        StringFormat sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Near };
        using (Font f = new Font("Segoe UI", 28f, FontStyle.Bold))
        {
            SizeF a = g.MeasureString("Multi", f, 400, sf), b2 = g.MeasureString("Rbx", f, 400, sf);
            float x = cx - (a.Width + b2.Width - 4) / 2f;
            using (SolidBrush wb = new SolidBrush(Color.White)) g.DrawString("Multi", f, wb, x, 314, sf);
            using (SolidBrush bb = new SolidBrush(Color.FromArgb(120, 170, 255))) g.DrawString("Rbx", f, bb, x + a.Width - 4, 314, sf);
        }
        using (Font f = new Font("Segoe UI", 34f, FontStyle.Bold))
        {
            SizeF vs = g.MeasureString(Version, f, 400, sf);
            RectangleF vr = new RectangleF(cx - vs.Width / 2f, 362, vs.Width, vs.Height + 4);
            using (LinearGradientBrush vb = new LinearGradientBrush(vr, Color.FromArgb(150, 205, 255), Color.FromArgb(60, 130, 255), 90f)) g.DrawString(Version, f, vb, vr.X, vr.Y, sf);
        }
        TextRenderer.DrawText(g, Tagline, Theme.F13b, new Rectangle(10, 438, Width - 20, 26), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Sub, Theme.F10, new Rectangle(34, 468, Width - 68, 48), Color.FromArgb(190, 215, 255), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        if (Foot.Length > 0) TextRenderer.DrawText(g, Foot, Theme.F9, new Rectangle(10, Height - 34, Width - 20, 20), Color.FromArgb(150, 180, 235), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
    }
}

class ThanksCard : Control
{
    public ThanksCard() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Height = 64; }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Side);
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath p = Theme.Round(r, 14))
        {
            using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(34, 38, 105, 245), Color.FromArgb(30, 124, 84, 255), 0f)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Tint(Theme.Accent, 110))) g.DrawPath(pen, p);
        }
        Theme.DrawIcon(g, Theme.Info, 17f, Theme.AccentHi, new Rectangle(10, 0, 44, Height));
        TextRenderer.DrawText(g, "Thanks for using MultiRbx!", Theme.F105b, new Rectangle(62, 10, Width - 72, 22), Theme.Text, TextFormatFlags.Left | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Found a bug or have an idea? Tell whoever sent you this app.", Theme.F9, new Rectangle(62, 33, Width - 72, 20), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

partial class Program
{
    static void StyleNote(NoteItem n)
    {
        string k = (n.Title + " " + n.Desc).ToLowerInvariant();
        n.Tone = n.Kind == "Fixed" ? Theme.Amber : n.Kind == "Improved" ? Theme.Green : Theme.AccentHi;
        string g = n.Kind == "Fixed" ? Theme.Shield : Theme.Bolt;
        string[][] map = {
            new string[] { Theme.Clock, "tray", "start with" }, new string[] { Theme.Play, "music", "video", "audio" }, new string[] { Theme.Refresh, "update", "download" },
            new string[] { Theme.Gamepad, "game" }, new string[] { Theme.Person, "account", "avatar", "login", "cookie" },
            new string[] { Theme.Bell, "notif" }, new string[] { Theme.Layout, "arrange", "gap" },
            new string[] { Theme.Clock, "playtime", "wrapped", "tray", "start with" }, new string[] { Theme.Save, "clipboard", "copy", "backup", "save" },
            new string[] { Theme.Gear, "setting" }, new string[] { Theme.Home, "redesign", "dashboard", "tab" } };
        foreach (string[] m in map) { bool hit = false; for (int i = 1; i < m.Length; i++) if (k.Contains(m[i])) { hit = true; break; } if (hit) { g = m[0]; break; } }
        n.Glyph = g;
    }

    // "+ Title | description" (new), "~ ..." (improved), "! ..." (fixed); a line without " | " is shown as a plain description
    static NoteItem ParseNote(string ln)
    {
        NoteItem n = new NoteItem(); char c = ln[0];
        n.Kind = c == '!' ? "Fixed" : c == '~' ? "Improved" : "New";
        string rest = (c == '!' || c == '+' || c == '~') ? ln.Substring(1).Trim() : ln.Trim();
        int i = rest.IndexOf(" | ");
        if (i > 0) { n.Title = rest.Substring(0, i).Trim(); n.Desc = rest.Substring(i + 3).Trim(); }
        else { n.Title = n.Kind == "Fixed" ? "Bug fix" : n.Kind == "Improved" ? "Improvement" : "New"; n.Desc = rest; }
        StyleNote(n); return n;
    }

    static List<NoteItem> BuildNotes(List<ChangeEntry> list)
    {
        List<NoteItem> l = new List<NoteItem>();
        foreach (ChangeEntry en in list)
        {
            if (list.Count > 1) l.Add(new NoteItem { Header = true, Ver = en.Ver });
            foreach (string ln in en.Lines) if (ln.Length > 1) l.Add(ParseNote(ln));
        }
        return l;
    }

    // since == null && preview == null: whole history (version card). since != null: after an update. preview != null: an update that is available
    static void ShowChangelog(string since, string preview, List<string> previewNotes)
    {
        bool history = since == null && preview == null;
        string ver = preview != null ? preview : AppVersion;
        List<ChangeEntry> list = new List<ChangeEntry>();
        if (preview != null) { ChangeEntry pe = new ChangeEntry { Ver = preview }; pe.Lines.AddRange(previewNotes); list.Add(pe); }
        else foreach (ChangeEntry en in Changes) if (since == null || VerCmp(en.Ver, since) > 0) list.Add(en);
        using (Form d = new Form { Text = history ? "What's new in MultiRbx" : preview != null ? "MultiRbx " + preview + " is available" : "MultiRbx was updated", ClientSize = new Size(880, 560), StartPosition = FormStartPosition.CenterParent, BackColor = Theme.Side, ForeColor = Theme.Text, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false })
        {
            d.HandleCreated += delegate { int on = 1; DwmSetWindowAttribute(d.Handle, 20, ref on, 4); };
            HeroPanel hero = new HeroPanel { Dock = DockStyle.Left, Width = 330, Logo = logo, Version = "v" + ver };
            hero.Pill = history ? "Changelog" : preview != null ? "Update available" : "New Update";
            hero.Tagline = history ? "Everything so far." : "A bigger, better MultiRbx.";
            hero.Sub = history ? "Every version, newest first." : "Packed with new features, improvements and fixes.";
            hero.Foot = preview != null ? "You have version " + AppVersion : "";
            Panel right = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Side };
            Label h1 = new Label { Text = "What's New?", Font = Theme.F22b, ForeColor = Color.White, BackColor = Theme.Side, AutoSize = true, Left = 30, Top = 22 };
            Label h2 = new Label { Text = history ? "Everything added, improved and fixed:" : "Here's everything new in this update:", Font = Theme.F10, ForeColor = Theme.AccentHi, BackColor = Theme.Side, AutoSize = true, Left = 32, Top = 66 };
            Panel sep = new Panel { Left = 32, Top = 96, Width = 486, Height = 1, BackColor = Theme.Border };
            ChangeList cl = new ChangeList { Left = 32, Top = 106, Width = 494, Height = 304 }; cl.Load(BuildNotes(list));
            ThanksCard tc = new ThanksCard { Left = 32, Top = 420, Width = 486 };
            FlatBtn got = new FlatBtn(history ? "Close" : "Got it!", true) { Width = 140, Height = 42, Font = Theme.F10, Left = 518 - 140, Top = 498 };
            got.Click += delegate { d.Close(); };
            right.Controls.AddRange(new Control[] { h1, h2, sep, cl, tc, got });
            if (history)
            {
                FlatBtn chk = new FlatBtn("Check for updates", false) { Width = 180, Height = 42, Font = Theme.F9, Left = 32, Top = 498 };
                chk.Click += delegate { new Thread(delegate() { CheckForUpdate(true); }) { IsBackground = true }.Start(); };
                right.Controls.Add(chk);
                Label you = new Label { Text = "You have version " + AppVersion, Font = Theme.F9, ForeColor = Theme.Muted, BackColor = Theme.Side, AutoSize = true, Left = 226, Top = 510 };
                right.Controls.Add(you);
            }
            d.Controls.Add(right); d.Controls.Add(hero); d.AcceptButton = null;
            d.ShowDialog(form);
        }
    }
}

// MultiRbx updater: checks a GitHub release for a newer version, shows a banner, installs it with one click,
// and shows "what's new" after the update. The changelog (changelog.txt) is embedded in the exe and is the single source for the version number.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

class ChangeEntry { public string Ver; public List<string> Lines = new List<string>(); }

class UpdateBar : Control
{
    public string Title = "", Sub = ""; public FlatBtn Go, Notes;
    public UpdateBar()
    {
        Height = 70; Visible = false; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Go = new FlatBtn("Update now", true) { Width = 132, Height = 40, Font = Theme.F95b };
        Notes = new FlatBtn("What's new", false) { Width = 112, Height = 40, Font = Theme.F9 };
        Controls.Add(Go); Controls.Add(Notes);
        Resize += delegate { Go.Left = Width - Go.Width - 16; Notes.Left = Go.Left - Notes.Width - 8; Go.Top = Notes.Top = (Height - 8 - Go.Height) / 2; };
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; Theme.Smooth(g); g.Clear(Theme.Bg);
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 9);
        using (GraphicsPath p = Theme.Round(r, 14))
        {
            using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(40, 38, 105, 245), Color.FromArgb(46, 124, 84, 255), 0f)) g.FillPath(b, p);
            using (Pen pen = new Pen(Theme.Tint(Theme.Accent, 160))) g.DrawPath(pen, p);
        }
        Theme.DrawIcon(g, Theme.Bolt, 15f, Theme.AccentHi, new Rectangle(18, 0, 30, Height - 8));
        TextRenderer.DrawText(g, Title, Theme.F105b, new Rectangle(58, 11, Width - 340, 22), Theme.Text, TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Sub, Theme.F9, new Rectangle(58, 34, Width - 340, 20), Theme.Muted, TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

partial class Program
{
    // GitHub repository ("owner/name") whose releases carry latest.json + the zip. Updates stay off until this is set (or update_url in settings.txt).
    const string UpdateRepo = "buzzeebee/MultiRbx";
    static readonly string[] updateFiles = { "MultiRbx.exe", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll", "WebView2Loader.dll" };

    static UpdateBar updBar; static string upVer, upZip, upSha; static List<string> upNotes = new List<string>(); static bool updBusy;
    static List<ChangeEntry> changes;

    static List<ChangeEntry> Changes
    {
        get
        {
            if (changes != null) return changes;
            List<ChangeEntry> l = new List<ChangeEntry>();
            try
            {
                using (Stream st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("changelog.txt"))
                using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                {
                    string line; ChangeEntry cur = null;
                    while ((line = sr.ReadLine()) != null)
                    {
                        line = line.Trim(); if (line.Length == 0) continue;
                        if (line.StartsWith("## ")) { cur = new ChangeEntry { Ver = line.Substring(3).Trim() }; l.Add(cur); }
                        else if (cur != null) cur.Lines.Add(line);
                    }
                }
            }
            catch { }
            changes = l; return l;
        }
    }
    static string AppVersion { get { return Changes.Count > 0 ? Changes[0].Ver : "0.0"; } }
    static int VerCmp(string a, string b)
    {
        Version x, y; if (!Version.TryParse(a, out x) || !Version.TryParse(b, out y)) return 0;
        return x.CompareTo(y);
    }

    static string UpdateUrl
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("MULTIRBX_UPDATE_URL"); if (!string.IsNullOrEmpty(env)) return env;   // test hook
            if (S.UpdateUrl.Length > 0) return S.UpdateUrl;   // developer override (settings.txt: update_url=...)
            return UpdateRepo == "OWNER/REPO" ? "" : "https://github.com/" + UpdateRepo + "/releases/latest/download/latest.json";
        }
    }

    static void BuildUpdateBar(Panel content)
    {
        updBar = new UpdateBar(); updBar.Dock = DockStyle.Top;
        updBar.Go.Click += delegate { InstallUpdate(); };
        updBar.Notes.Click += delegate { ShowChangelog(null, upVer, upNotes); };
        content.Controls.Add(updBar);   // added after the header, so it docks above it
    }

    static void CleanOldFiles()
    {
        try { foreach (string f in Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "*.old")) { try { File.Delete(f); } catch { } } } catch { }
    }

    static void UpdateLoop()
    {
        Thread.Sleep(4000);
        while (true) { CheckForUpdate(false); Thread.Sleep(TimeSpan.FromHours(4)); }
    }

    static void CheckForUpdate(bool manual)
    {
        string url = UpdateUrl;
        if (url.Length == 0) { if (manual) RunUi(delegate { ToastShow("Updates not set up", "No update source is configured in this build yet.", Theme.Amber); }); return; }
        try
        {
            string txt; using (WebClient wc = new WebClient()) { wc.Headers["User-Agent"] = "MultiRbx/" + AppVersion; txt = wc.DownloadString(url); }
            Dictionary<string, object> d = J(txt);
            string v = (string)d["version"], zip = (string)d["zip"], sha = ((string)d["sha256"]).ToLowerInvariant();
            List<string> notes = new List<string>(); if (d.ContainsKey("notes")) foreach (object o in (object[])d["notes"]) notes.Add(Convert.ToString(o));
            bool dev = S.UpdateUrl.Length > 0 || Environment.GetEnvironmentVariable("MULTIRBX_TEST") == "1";
            if (!(zip.StartsWith("https://github.com/") || (dev && zip.StartsWith("file:")))) throw new Exception("the update points somewhere untrusted");
            if (VerCmp(v, AppVersion) > 0)
            {
                upVer = v; upZip = zip; upSha = sha; upNotes = notes;
                RunUi(delegate
                {
                    updBar.Title = "MultiRbx " + upVer + " is available";
                    updBar.Sub = "You have " + AppVersion + ". Installing keeps your accounts, games and settings.";
                    updBar.Visible = true; updBar.Invalidate();
                    if (manual) ToastShow("Update available", "Version " + upVer + " is ready to install.", Theme.Green);
                });
            }
            else if (manual) RunUi(delegate { ToastShow("You're up to date", "MultiRbx " + AppVersion + " is the newest version.", Theme.Green); });
        }
        catch (Exception e) { if (Environment.GetEnvironmentVariable("MULTIRBX_TEST") == "1") File.AppendAllText(Path.Combine(Path.GetTempPath(), "mrx_upd.log"), e.ToString()); if (manual) { string m = Redact(e.Message); RunUi(delegate { ToastShow("Could not check for updates", m, Theme.Red); }); } }
    }

    static void InstallUpdate()
    {
        if (updBusy || upZip == null) return; updBusy = true;
        updBar.Go.Text = "Downloading..."; updBar.Go.Enabled = false; updBar.Go.Invalidate();
        string ver = upVer, zipUrl = upZip, sha = upSha;
        new Thread(delegate()
        {
            string err = null, zipPath = Path.Combine(Path.GetTempPath(), "MultiRbx-update-" + ver + ".zip"), stage = Path.Combine(Path.GetTempPath(), "MultiRbx-stage-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (WebClient wc = new WebClient()) { wc.Headers["User-Agent"] = "MultiRbx/" + AppVersion; wc.DownloadFile(zipUrl, zipPath); }
                string got; using (FileStream fs = File.OpenRead(zipPath)) got = BitConverter.ToString(SHA256.Create().ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                if (got != sha) throw new Exception("the download did not match its checksum, so it was not installed");

                Directory.CreateDirectory(stage);
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                    foreach (ZipArchiveEntry en in z.Entries)
                    {
                        // only the app's own files, flat in the zip: nothing else can be written, and no paths (zip-slip) are honoured
                        if (en.FullName != en.Name || Array.FindIndex(updateFiles, delegate(string n) { return string.Equals(n, en.Name, StringComparison.OrdinalIgnoreCase); }) < 0) continue;
                        en.ExtractToFile(Path.Combine(stage, en.Name), true);
                    }
                if (!File.Exists(Path.Combine(stage, "MultiRbx.exe"))) throw new Exception("the update package is missing MultiRbx.exe");

                string exe = Application.ExecutablePath, baseDir = Path.GetDirectoryName(exe);
                foreach (string f in Directory.GetFiles(stage))
                    SwapFile(f, string.Equals(Path.GetFileName(f), "MultiRbx.exe", StringComparison.OrdinalIgnoreCase) ? exe : Path.Combine(baseDir, Path.GetFileName(f)));
            }
            catch (Exception e) { err = Redact(e.Message); }
            try { File.Delete(zipPath); } catch { }
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
            RunUi(delegate
            {
                if (err != null) { updBusy = false; updBar.Go.Text = "Update now"; updBar.Go.Enabled = true; updBar.Go.Invalidate(); ToastShow("Update failed", err, Theme.Red); return; }
                SaveSettings(); SavePlays();
                bool hidden = form == null || form.IsDisposed || !form.Visible;   // updated while sitting in the tray: come back in the tray
                try { Process.Start(Application.ExecutablePath, hidden ? "--minimized" : ""); } catch { }
                Environment.Exit(0);
            });
        }) { IsBackground = true }.Start();
    }

    // a running exe can be renamed but not overwritten: move the old file aside (deleted on the next start), then drop the new one in
    static void SwapFile(string src, string dest)
    {
        string old = dest + ".old"; bool moved = false;
        if (File.Exists(dest))
        {
            try { if (File.Exists(old)) File.Delete(old); } catch { old = dest + "." + DateTime.Now.Ticks + ".old"; }
            File.Move(dest, old); moved = true;
        }
        try { File.Move(src, dest); }
        catch { if (moved) { try { File.Move(old, dest); } catch { } } throw; }
    }

    static void AfterStart()
    {
        // first run after an update: show everything added/fixed since the version the user had before
        bool test = Environment.GetEnvironmentVariable("MULTIRBX_TEST") == "1";
        string lv = Environment.GetEnvironmentVariable("MULTIRBX_LASTVERSION"); if (test && !string.IsNullOrEmpty(lv)) S.LastVersion = lv;
        if (S.LastVersion.Length > 0 && VerCmp(AppVersion, S.LastVersion) > 0) ShowChangelog(S.LastVersion, null, null);
        if (!test && S.LastVersion != AppVersion) { S.LastVersion = AppVersion; SaveSettings(); }
    }
}

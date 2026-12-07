// MultiRbx (beta) - multi-account Roblox launcher. Build: build.ps1 (built-in .NET Framework csc, C# 5).
using System;
using System.Collections.Specialized;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

static class S   // user settings
{
    public static bool[] Notify = { true, true, true, true, true };   // 0 cookie, 1 disconnect, 2 launch, 3 join, 4 crash
    public static bool NotifyAll = true, AutoArrange = false, AutoRetry = true, Remember = true, TrayClose = true, TutorialDone = false, AutoAddGames = false, AutoStartAsked = false, CodeCheck = true;
    public static int Layout = 0, Monitor = 0, Gap = 0, ArrangeDelay = 20, LaunchDelay = 5, Mode = 0;   // Mode 0 simultaneous, 1 sequential
    public static string Checked = "", UpdateUrl = "", LastVersion = "";
    public static bool Overlay = true;          // in-game panel on Home
    public static long MainId = 0;              // the account the panel sends alts to (0 = whoever is in a game)
    public static string FarmOff = "";          // account ids NOT in the farm set, "3,5"
    public static int OverlayKey = 0x24;        // VK_HOME
    public static bool OverlayAnim = true, OverlayAutoClose = true, TimerOn = true, TimerAlts = true, TimerSet = false;
    public static int OverlayAlpha = 100, TimerAlpha = 85, TimerX = 0, TimerY = 0, TimerSize = 1;   // percents; the timer window's saved screen position
}

class AccountList
{
    public FlowLayoutPanel Panel; public Label Empty, CountLbl;
    public List<AccountRow> View = new List<AccountRow>();
    public Dictionary<Account, AccountRow> RowOf = new Dictionary<Account, AccountRow>();
    public AccountList()
    {
        Panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Card };
        Empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted, Font = Theme.F10, BackColor = Theme.Card };
        Panel.Resize += delegate { Fit(); }; Panel.Layout += delegate { Native.NoHScroll(Panel); }; Panel.HandleCreated += delegate { Native.NoHScroll(Panel); };
    }
    public void Fit()
    {
        int content = 0; foreach (AccountRow r in View) content += r.Height + r.Margin.Vertical;
        int w = Panel.ClientSize.Width - 2 - (content > Panel.ClientSize.Height && !Panel.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0);
        foreach (AccountRow r in View) r.Width = Math.Max(300, w);
        Native.NoHScroll(Panel);
    }
    public void Apply(bool force)
    {
        List<Account> v = Program.ViewAccounts();
        List<AccountRow> nr = new List<AccountRow>();
        foreach (Account a in v)
        {
            AccountRow r;
            if (!RowOf.TryGetValue(a, out r))
            {
                r = new AccountRow(a);
                r.LaunchClicked += Program.OnRowLaunch; r.MenuClicked += Program.ShowGameMenu; r.SelectionChanged += Program.OnSelectionChanged;
                RowOf[a] = r;
            }
            r.AssignedGame = Program.ResolveAssigned(a); nr.Add(r);
        }
        bool same = nr.Count == View.Count;
        for (int i = 0; same && i < nr.Count; i++) if (nr[i] != View[i]) same = false;
        if (same && !force) return;
        View = nr;
        List<Account> all = Program.Accts(), stale = new List<Account>();
        foreach (Account a in RowOf.Keys) if (!all.Contains(a)) stale.Add(a);
        foreach (Account a in stale) { RowOf[a].Dispose(); RowOf.Remove(a); }
        Panel.SuspendLayout(); Panel.Controls.Clear();
        foreach (AccountRow r in nr) Panel.Controls.Add(r);
        Fit(); Panel.ResumeLayout();
        Empty.Text = all.Count == 0 ? "No accounts yet.\nClick  + Add account  on the Accounts tab to sign in." : "No accounts match this filter.";
        Empty.Visible = nr.Count == 0; Panel.Visible = nr.Count > 0;
    }
}

partial class Program
{
    // ---- state (guarded by sync where shared with background threads)
    static readonly object sync = new object(), fileLock = new object(), pidLock = new object();
    static List<Account> accounts = new List<Account>();
    static List<Game> games = new List<Game>();
    static List<ActivityEntry> activity = new List<ActivityEntry>();
    static List<AccountList> lists = new List<AccountList>();
    static List<GameRow> gameRows = new List<GameRow>();
    static List<Action> syncs = new List<Action>();
    static HashSet<int> claimed = new HashSet<int>();
    static int selectedGame = 0, filter = 0, sortMode = 0, launchBusy = 0, clients = 0;
    static string search = "";
    static DateTime suppressUntil = DateTime.MinValue, lastClientLoss = DateTime.MinValue;
    static AutoResetEvent pollNow = new AutoResetEvent(false);
    static bool syncing;
    static List<PlayRec> plays = new List<PlayRec>(); static Dictionary<long, PlayRec> openPlay = new Dictionary<long, PlayRec>();
    static bool playDirty; static DateTime lastPlaySave = DateTime.UtcNow; static PlayView playView; static WrappedView wrapView; static int playPeriod = 1;

    static Mutex mtx; static EventWaitHandle evt; static bool mtxOwned, evtOwned;
    static bool Held { get { return mtxOwned && evtOwned; } }

    static readonly string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MultiRbx");
    static string store = Path.Combine(dir, "accounts.dat"), gameStore = Path.Combine(dir, "games.dat"), settingsFile = Path.Combine(dir, "settings.txt"), playStore = Path.Combine(dir, "playtime.dat"), backupRoot = Path.Combine(dir, "backups");
    static JavaScriptSerializer js = new JavaScriptSerializer();

    static readonly int[] delayVals = { 0, 2, 5, 10, 15, 30 }, arrDelayVals = { 10, 20, 30, 45 }, gapVals = { 0, 4, 8, 16 };

    // ---- ui
    static Form form; static Image logo; static ToastCtl toast; static NotifyIcon tray;
    static StatCard stTotal, stOnline, stInGame, stClients;
    static Label quickSel; static SideCard lockCard, betaCard; static FlatBtn takeOver;
    static FlowLayoutPanel glist; static Label gempty;
    static ActivityView actRecent, actFull;
    static Panel[] pages; static NavItem[] navs;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT r, int size);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    // =====================================================================  helpers: snapshots, redaction, errors
    public static List<Account> Accts() { lock (sync) return new List<Account>(accounts); }
    public static List<Game> Games() { lock (sync) return new List<Game>(games); }

    // never let a cookie / ticket reach the UI, a dialog or a notification
    public static string Redact(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        s = Regex.Replace(s, @"\.ROBLOSECURITY=[^;\s""']+", ".ROBLOSECURITY=<hidden>", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"_\|WARNING:[^\s""']+", "<hidden>");
        s = Regex.Replace(s, @"gameinfo:[^+\s]+", "gameinfo:<hidden>");
        foreach (Account a in Accts()) if (a.Cookie != null && a.Cookie.Length > 20) s = s.Replace(a.Cookie, "<hidden>");
        return s;
    }
    static void Msg(string text) { MessageBox.Show(form, Redact(text), "MultiRbx"); }

    enum Fail { None, Auth, Net }
    static Fail Classify(Exception e)
    {
        WebException we = e as WebException;
        if (we != null)
        {
            HttpWebResponse r = we.Response as HttpWebResponse;
            if (r != null && r.StatusCode == HttpStatusCode.Unauthorized) return Fail.Auth;
        }
        return Fail.Net;   // timeouts, DNS, 429, 5xx ... all temporary: never marks a cookie as expired
    }

    public static Game ResolveAssigned(Account a)
    {
        if (string.IsNullOrEmpty(a.AssignedKey)) return null;
        lock (sync) return games.Find(delegate(Game g) { return g.Key == a.AssignedKey; });
    }
    public static Image FindGameIcon(long placeId)
    {
        if (placeId == 0) return null;
        lock (sync) { Game g = games.Find(delegate(Game x) { return x.PlaceId == placeId; }); return g != null ? g.Icon : null; }
    }

    static void RunUi(Action a) { if (form != null && form.IsHandleCreated && !form.IsDisposed) { try { form.BeginInvoke(a); } catch { } } }

    // =====================================================================  main + layout
    // Asks any other running MultiRbx to close (it saves its data and frees the Roblox locks), and kills it if it does not.
    static void CloseOtherInstances()
    {
        int me = Process.GetCurrentProcess().Id; bool found = false;
        foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Process.GetCurrentProcess().MainModule.FileName)))
        {
            if (p.Id == me) continue;
            try
            {
                found = true;
                // newer copies keep running in the tray when their window closes, so they are asked to quit with an event; older ones just get a window close
                using (EventWaitHandle qe = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName)) qe.Set();
                p.CloseMainWindow(); if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(3000); }
            }
            catch { }
        }
        if (found) { try { using (EventWaitHandle qe = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName)) qe.Reset(); } catch { } }   // so this copy does not quit itself
    }

    [STAThread]
    static void Main(string[] args)
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
        if (Environment.GetEnvironmentVariable("MULTIRBX_TEST") != "1") CloseOtherInstances();   // opening MultiRbx again replaces the old window instead of piling up
        TryAcquire();
        CleanOldFiles();
        LoadSettings(); DefaultAutoStart(); Load(); LoadGames(); LoadPlays(); CodeBook.FilePath = Path.Combine(dir, "codes.dat"); CodeBook.Load();
        Application.EnableVisualStyles();
        ToolStripManager.Renderer = new ToolStripProfessionalRenderer(new DarkColors());
        logo = new Bitmap(System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"));

        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        form = new Form { Text = "MultiRbx (beta)", ClientSize = new Size(Math.Min(1340, wa.Width - 30), Math.Min(860, wa.Height - 70)), MinimumSize = new Size(1020, 660),
            StartPosition = FormStartPosition.CenterScreen, BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Theme.F(9.5f, false) };
        form.Icon = Icon.FromHandle(new Bitmap(logo, 32, 32).GetHicon());
        form.HandleCreated += delegate { int on = 1; DwmSetWindowAttribute(form.Handle, 20, ref on, 4); };

        // ---------- content
        Panel content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(28, 18, 28, 20) };
        Panel pageHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        pages = new Panel[] { BuildDashboard(), BuildAccountsPage(), BuildGamesPage(), BuildPlaytimePage(), BuildActivityPage(), BuildSettingsPage(), BuildCodesPage() };
        foreach (Panel p in pages) { p.Dock = DockStyle.Fill; p.Visible = false; pageHost.Controls.Add(p); }

        Panel header = new Panel { Dock = DockStyle.Top, Height = 98, BackColor = Theme.Bg };
        TitleCtl title = new TitleCtl { Left = 0, Top = 0 };
        FlatBtn refresh = new FlatBtn("", false) { Glyph = Theme.Refresh, Width = 46, Height = 46 };
        refresh.Click += delegate { pollNow.Set(); new Thread(FetchInfo) { IsBackground = true }.Start(); ToastShow("Refreshing", "Updating account status...", Theme.Muted); };
        Panel searchBox = new Panel { Width = 330, Height = 46, BackColor = Theme.Border, Padding = new Padding(1) };
        Panel sin = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card, Padding = new Padding(44, 13, 12, 0) };
        TextBox tbs = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.F(10.5f, false) };
        tbs.HandleCreated += delegate { SendMessage(tbs.Handle, 0x1501, (IntPtr)1, "Search accounts..."); };
        tbs.TextChanged += delegate { search = tbs.Text.Trim(); ApplyAll(true); };
        sin.Controls.Add(tbs); searchBox.Controls.Add(sin);
        Label sico = new Label { AutoSize = false, Left = 12, Top = 11, Width = 26, Height = 24, BackColor = Theme.Card, ForeColor = Theme.Muted, Font = Theme.Icon(12f), Text = Theme.Search, TextAlign = ContentAlignment.MiddleCenter };
        searchBox.Controls.Add(sico); sico.BringToFront();
        header.Controls.AddRange(new Control[] { title, searchBox, refresh });
        header.Resize += delegate { refresh.Left = header.ClientSize.Width - refresh.Width; refresh.Top = 12; searchBox.Left = refresh.Left - 12 - searchBox.Width; searchBox.Top = 12; };

        content.Controls.Add(pageHost); content.Controls.Add(header); BuildUpdateBar(content);
        toast = new ToastCtl(); content.Controls.Add(toast); toast.BringToFront();
        content.Resize += delegate { toast.Left = content.ClientSize.Width - toast.Width - 30; toast.Top = content.ClientSize.Height - toast.Height - 26; };

        // ---------- sidebar
        Panel side = new Panel { Dock = DockStyle.Left, Width = 214, BackColor = Theme.Side };
        side.Paint += delegate(object s, PaintEventArgs pe) { using (Pen pen = new Pen(Theme.Border)) pe.Graphics.DrawLine(pen, side.Width - 1, 0, side.Width - 1, side.Height); };
        string[] nn = { "Dashboard", "Accounts", "Games", "Playtime", "Activity", "Settings", "Codes" };
        string[] ni = { Theme.Home, Theme.Person, Theme.Gamepad, Theme.Clock, Theme.History, Theme.Gear, CodesGlyph };
        navs = new NavItem[7];
        Panel navHost = new Panel { Dock = DockStyle.Top, Height = 7 * 48 + 8, BackColor = Theme.Side };
        foreach (int i in new int[] { 5, 6, 4, 3, 2, 1, 0 })   // added bottom-up: Codes sits above Settings
        {
            int k = i; navs[i] = new NavItem(nn[i], ni[i]) { Dock = DockStyle.Top, Height = 48 };
            navs[i].Click += delegate { ShowPage(k); };
            navHost.Controls.Add(navs[i]);
        }
        Panel sideBottom = new Panel { Dock = DockStyle.Bottom, Height = 214, BackColor = Theme.Side };
        lockCard = new SideCard { Glyph = Theme.Shield }; betaCard = new SideCard { Glyph = Theme.Warn, Tone = Theme.Amber, Title = "Beta version " + AppVersion, Sub = "See what's new", Cursor = Cursors.Hand };
        takeOver = new FlatBtn("Take over (close Roblox)", true) { Height = 34, Font = Theme.F85b };
        takeOver.Click += delegate { TakeOverClicked(); };
        betaCard.Click += delegate { ShowChangelog(null, null, null); };
        sideBottom.Controls.AddRange(new Control[] { lockCard, takeOver, betaCard });
        sideBottom.Resize += delegate
        {
            int w = sideBottom.ClientSize.Width - 28;
            lockCard.SetBounds(14, 8, w, 72); takeOver.SetBounds(14, 88, w, 34); betaCard.SetBounds(14, sideBottom.ClientSize.Height - 86, w, 70);
        };
        side.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Theme.Side });
        side.Controls.Add(sideBottom); side.Controls.Add(navHost); side.Controls.Add(new SideLogo { Dock = DockStyle.Top, Logo = logo });

        form.Controls.Add(content); form.Controls.Add(side);

        tray = new NotifyIcon { Icon = form.Icon, Text = "MultiRbx", Visible = true };
        tray.BalloonTipClicked += delegate { if (balloonAction != null) { Action ba = balloonAction; balloonAction = null; ba(); return; } if (trayHint && !form.Visible) { ShowFromTray(); return; } OfferRelaunch(); };
        SetupTray(); RepairAutoStart();
        form.FormClosing += delegate(object fs, FormClosingEventArgs fe)
        {
            if (S.TrayClose && !quitting && (fe.CloseReason == CloseReason.UserClosing || fe.CloseReason == CloseReason.TaskManagerClosing)) { fe.Cancel = true; HideToTray(); return; }   // keep running so playtime keeps counting
            SaveSettings(); SavePlays(); Music.Stop(); tray.Visible = false; tray.Dispose();
        };

        RestoreChecked();
        startHidden = Array.IndexOf(args, "--minimized") >= 0;
        if (startHidden) form.WindowState = FormWindowState.Minimized;
        int startPage = 0; if (args.Length > 0) int.TryParse(args[0], out startPage);   // "MultiRbx.exe 4" opens Settings (handy for testing)
        ShowPage(Math.Max(0, Math.Min(6, startPage)));
        int pmode; if (args.Length > 1 && int.TryParse(args[1], out pmode)) { playView.Mode = pmode; if (pmode == 4) { wrapView.Year = args.Length > 2 && args[2] == "y"; playView.Visible = false; wrapView.Visible = true; RefreshPlay(); wrapView.Rebuild(); int sl; if (args.Length > 3 && int.TryParse(args[3], out sl)) { wrapView.Hold = true; wrapView.Go(sl); }
            if (args.Length > 5 && args[4] == "video") { string xo = args[5], xm = args.Length > 6 ? args[6] : null; new Thread(delegate() { string xe; bool xk = wrapView.ExportVideo(xo, xm, xm != null ? "Test Artist - Test Song" : null, 27, out xe); File.WriteAllText(xo + ".txt", xk ? "ok" : "fail " + xe); Environment.Exit(0); }) { IsBackground = true }.Start(); } } else RefreshPlay(); }   // test hook: MultiRbx.exe 3 <mode> [y] [slide] [video <out.mp4> [music.mp3]]
        form.Shown += delegate { ApplyAll(true); RefreshGames(); UpdateStats(); UpdateLockUi(); };   // RunUi ignores calls made before the window exists, so the games list needs this
        if (Held) ToastShow("All systems ready!", "Multi-instance is active. Ready to launch your accounts.", Theme.Green);
        else ToastShow("Roblox is already open", "Click \"Take over\" in the sidebar before launching, or launching will close it.", Theme.Red);

        System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 }; int ticks = 0;
        tick.Tick += delegate
        {
            foreach (AccountList l in lists) foreach (AccountRow r in l.View) if (r.Acc.PType == 2 || r.Acc.State != null) r.Invalidate();
            SyncMusic();
            if (ticks % 5 == 0 && playView != null && playView.Visible) RefreshPlay();
            if (++ticks % 15 == 0) { if (actRecent != null) actRecent.Invalidate(); if (actFull != null) actFull.Invalidate(); }
        };
        tick.Start();

        new Thread(FetchInfo) { IsBackground = true }.Start();
        new Thread(FetchGameInfo) { IsBackground = true }.Start();
        new Thread(PresenceLoop) { IsBackground = true }.Start();
        new Thread(MonitorLoop) { IsBackground = true }.Start();
        form.Shown += delegate { OverlayApply(); new Thread(UpdateLoop) { IsBackground = true }.Start(); if (startHidden) { form.Hide(); pendingAfter = true; } else { form.BeginInvoke((Action)AfterStart); form.BeginInvoke((Action)MaybeShowTutorial); form.BeginInvoke((Action)CodesSelfTest); form.BeginInvoke((Action)OverlaySelfTest); } };
        Application.Run(form);
    }

    static int curPage;
    // music belongs to the Wrapped view only: stop it whenever another page or Playtime tab is showing
    static void SyncMusic() { if (Music.Playing && (!form.Visible || curPage != 3 || playView == null || playView.Mode != 4 || !wrapView.Visible)) Music.Stop(); }
    static void ShowPage(int i)
    {
        curPage = i;
        for (int k = 0; k < pages.Length; k++) { pages[k].Visible = k == i; navs[k].Selected = k == i; navs[k].Invalidate(); }
        if (i <= 1) ApplyAll(true);
        SyncMusic();
        if (i == 3) RefreshPlay();
    }

    static Label IconLabel(string glyph, float size, Color c, int x, int y)
    {
        return new Label { Text = glyph, Font = Theme.Icon(size), ForeColor = c, BackColor = Color.Transparent, AutoSize = false, Left = x, Top = y, Width = 28, Height = 28, TextAlign = ContentAlignment.MiddleCenter };
    }
    static Label Title(string text, int x, int y)
    {
        Font f = Theme.F(13f, true);   // sized to the text so the (transparent) label never covers buttons beside it
        return new Label { Text = text, Font = f, ForeColor = Theme.Text, BackColor = Color.Transparent, AutoSize = false, Left = x, Top = y, Width = TextRenderer.MeasureText(text, f).Width * 4 / 3 + 12, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
    }
    static Label Muted(string text, int x, int y, int w, int h)
    {
        return new Label { Text = text, Font = Theme.F9, ForeColor = Theme.Muted, BackColor = Color.Transparent, AutoSize = false, Left = x, Top = y, Width = w, Height = h };
    }

    // ---- shared controls that mirror a setting (kept in sync across Dashboard + Settings)
    static DropBtn MkDrop(string[] items, Func<int> get, Action<int> set, int width)
    {
        DropBtn d = new DropBtn { Items = items, Width = width, Index = get() };
        d.Changed += delegate { if (syncing) return; set(d.Index); SaveSettings(); SyncUi(); };
        syncs.Add(delegate { d.Index = get(); });
        return d;
    }
    static SwitchCtl MkSwitch(Func<bool> get, Action<bool> set)
    {
        SwitchCtl s = new SwitchCtl { On = get() };
        s.Changed += delegate { if (syncing) return; set(s.On); SaveSettings(); SyncUi(); };
        syncs.Add(delegate { s.On = get(); });
        return s;
    }
    static void SyncUi() { syncing = true; try { foreach (Action a in syncs) a(); } finally { syncing = false; } }
    static int IndexOf(int[] arr, int v) { for (int i = 0; i < arr.Length; i++) if (arr[i] == v) return i; return 0; }
    static string[] Labels(int[] v, string suffix) { string[] r = new string[v.Length]; for (int i = 0; i < v.Length; i++) r[i] = v[i] + suffix; return r; }

    static DropBtn DelayDrop(int w) { return MkDrop(Labels(delayVals, "s"), delegate { return IndexOf(delayVals, S.LaunchDelay); }, delegate(int i) { S.LaunchDelay = delayVals[i]; }, w); }
    static DropBtn ModeDrop(int w) { return MkDrop(new string[] { "Simultaneous", "Sequential" }, delegate { return S.Mode; }, delegate(int i) { S.Mode = i; }, w); }
    static SwitchCtl RetrySwitch() { return MkSwitch(delegate { return S.AutoRetry; }, delegate(bool b) { S.AutoRetry = b; }); }
    static SwitchCtl RememberSwitch() { return MkSwitch(delegate { return S.Remember; }, delegate(bool b) { S.Remember = b; }); }

    // ---------- dashboard
    static Panel BuildDashboard()
    {
        Panel dash = new Panel { BackColor = Theme.Bg };

        Panel stats = new Panel { Dock = DockStyle.Top, Height = 98, BackColor = Theme.Bg };
        stTotal = new StatCard("Accounts", Theme.People, Theme.AccentHi); stOnline = new StatCard("Online", Theme.Check, Theme.Green);
        stInGame = new StatCard("In Game", Theme.Gamepad, Theme.Blue); stClients = new StatCard("Clients", Theme.Bolt, Theme.Amber);
        StatCard[] cards = { stTotal, stOnline, stInGame, stClients };
        stats.Controls.AddRange(cards);
        stats.Resize += delegate { int cw = (stats.ClientSize.Width - 3 * 16) / 4; for (int i = 0; i < 4; i++) { cards[i].SetBounds(i * (cw + 16), 0, cw, 80); } };

        Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        // right column
        Panel right = new Panel { Dock = DockStyle.Right, Width = 350, BackColor = Theme.Bg, Padding = new Padding(18, 0, 0, 0) };
        Panel recentHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(0, 18, 0, 0) };
        CardPanel recent = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 60, 20, 12) };
        recent.Controls.Add(IconLabel(Theme.History, 13f, Theme.Muted, 16, 16)); recent.Controls.Add(Title("Recent Activity", 44, 16));
        FlatBtn viewAll = new FlatBtn("View All", false) { Width = 84, Height = 30, Font = Theme.F85b, Top = 16 };
        viewAll.Click += delegate { ShowPage(4); };
        recent.Controls.Add(viewAll); viewAll.BringToFront();
        recent.Resize += delegate { viewAll.Left = recent.Width - viewAll.Width - 16; };
        actRecent = new ActivityView(5) { Dock = DockStyle.Fill }; recent.Controls.Add(actRecent);
        recentHost.Controls.Add(recent);

        CardPanel quick = new CardPanel { Dock = DockStyle.Top, Height = 300 };
        quick.Controls.Add(IconLabel(Theme.Bolt, 13f, Theme.AccentHi, 16, 16)); quick.Controls.Add(Title("Quick Launch", 44, 16));
        PictureBox pb = new PictureBox { Image = logo, SizeMode = PictureBoxSizeMode.Zoom, Width = 76, Height = 76, BackColor = Theme.Card };
        Label qd = new Label { Text = "Launch all ticked accounts at once.", ForeColor = Theme.Muted, Font = Theme.F9, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, AutoSize = false, Height = 40 };
        quickSel = new Label { Text = "0 selected", ForeColor = Theme.AccentHi, Font = Theme.F95b, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, AutoSize = false, Height = 22 };
        FlatBtn qgo = new FlatBtn("Launch Selected", true) { Glyph = Theme.Play, Height = 46, Font = Theme.F(10.5f, true) };
        FlatBtn qarr = new FlatBtn("Arrange windows", false) { Height = 36, Font = Theme.F(8f, true), Glyph = Theme.Layout };
        FlatBtn qkill = new FlatBtn("Close all Roblox", false) { Height = 36, Font = Theme.F(8f, true), Danger = true, Glyph = Theme.Cancel };
        quick.Controls.AddRange(new Control[] { pb, qd, quickSel, qgo, qarr, qkill }); tLaunch = qgo; tArr = qarr;
        quick.Resize += delegate
        {
            int w = quick.Width; pb.SetBounds((w - 76) / 2, 58, 76, 76); qd.SetBounds(20, 138, w - 40, 22); quickSel.SetBounds(20, 160, w - 40, 22);
            qgo.SetBounds(20, 192, w - 40, 46); int hw = (w - 40 - 10) / 2; qarr.SetBounds(20, 248, hw, 36); qkill.SetBounds(30 + hw, 248, hw, 36);
        };
        qgo.Click += delegate { LaunchChecked(); }; qarr.Click += delegate { ArrangeWindows(); }; qkill.Click += delegate { KillRoblox(true); };
        right.Controls.Add(recentHost); right.Controls.Add(quick);

        // left column
        Panel left = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
        AccountList al; CardPanel accCard = BuildAccountsCard(false, out al);
        Panel setHost = new Panel { Dock = DockStyle.Bottom, Height = 150, BackColor = Theme.Bg, Padding = new Padding(0, 18, 0, 0) };
        CardPanel setCard = new CardPanel { Dock = DockStyle.Fill };
        setCard.Controls.Add(IconLabel(Theme.Gear, 13f, Theme.Muted, 16, 14)); setCard.Controls.Add(Title("Launch Settings", 44, 14));
        Label c1 = Muted("Launch Delay", 0, 0, 160, 18), c2 = Muted("Launch Mode", 0, 0, 160, 18), c3 = Muted("Auto Retry", 0, 0, 160, 18), c4 = Muted("Remember Selection", 0, 0, 180, 18);
        DropBtn dd = DelayDrop(150), md = ModeDrop(170); SwitchCtl sr = RetrySwitch(), sm = RememberSwitch();
        setCard.Controls.AddRange(new Control[] { c1, c2, c3, c4, dd, md, sr, sm });
        left.Resize += delegate { setHost.Height = left.Width < 640 ? 204 : 150; };
        setCard.Resize += delegate
        {
            int x = 24, y1 = 48, y2 = 68; bool wrap = left.Width < 640;
            c1.SetBounds(x, y1, 150, 18); dd.SetBounds(x, y2, 150, 38); x += 174;
            c2.SetBounds(x, y1, 170, 18); md.SetBounds(x, y2, 170, 38); x += 194;
            if (wrap) { x = 24; y1 = 112; y2 = 130; }
            c3.SetBounds(x, y1, 120, 18); sr.SetBounds(x, y2 + 6, 46, 26); x += wrap ? 174 : 140;
            c4.SetBounds(x, y1, 170, 18); sm.SetBounds(x, y2 + 6, 46, 26);
        };
        setHost.Controls.Add(setCard);
        left.Controls.Add(accCard); left.Controls.Add(setHost);

        body.Controls.Add(left); body.Controls.Add(right);
        dash.Controls.Add(body); dash.Controls.Add(stats);
        return dash;
    }

    // accounts card (Dashboard = compact, Accounts page = with add/paste/remove)
    static CardPanel BuildAccountsCard(bool manage, out AccountList al)
    {
        CardPanel c = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 70, 16, 14) };
        al = new AccountList(); lists.Add(al);
        c.Controls.Add(al.Panel); c.Controls.Add(al.Empty);
        c.Controls.Add(IconLabel(Theme.People, 13f, Theme.AccentHi, 16, 16)); Label ttl = Title("Your Accounts", 44, 16); c.Controls.Add(ttl);
        FlatBtn selAll = new FlatBtn("Select All", false) { Glyph = Theme.Check, Width = 112, Height = 38, Font = Theme.F9 };
        DropBtn fd = MkDrop(new string[] { "All accounts", "Online", "In game", "Offline" }, delegate { return filter; }, delegate(int i) { filter = i; ApplyAll(true); }, 150); fd.Glyph = Theme.Filter;
        DropBtn sd = MkDrop(new string[] { "Name", "Status", "Time in game" }, delegate { return sortMode; }, delegate(int i) { sortMode = i; ApplyAll(true); }, 150); sd.Glyph = Theme.Sort;
        selAll.Click += delegate
        {
            List<Account> v = ViewAccounts(); bool allOn = v.Count > 0 && v.TrueForAll(delegate(Account a) { return a.Checked; });
            foreach (Account a in v) a.Checked = !allOn;
            OnSelectionChanged(null); InvalidateRows();
            selAll.Text = allOn ? "Select All" : "Clear";
        };
        List<Control> rightBtns = new List<Control>();
        if (manage)
        {
            FlatBtn add = new FlatBtn("Add account", true) { Glyph = Theme.Add, Width = 140, Height = 38, Font = Theme.F9 };
            FlatBtn paste = new FlatBtn("Paste cookie", false) { Width = 118, Height = 38, Font = Theme.F9 };
            FlatBtn rem = new FlatBtn("Remove", false) { Danger = true, Glyph = Theme.Delete, Width = 108, Height = 38, Font = Theme.F9 };
            add.Click += delegate { AddAccount(); }; paste.Click += delegate { AddAccountPaste(); }; rem.Click += delegate { RemoveChecked(); };
            rightBtns.AddRange(new Control[] { rem, paste, add }); tAddAcct = add;
        }
        rightBtns.AddRange(new Control[] { sd, fd, selAll });
        foreach (Control b in rightBtns) { b.Top = 12; c.Controls.Add(b); }
        foreach (Control b in rightBtns) b.BringToFront();   // the title label is wider than its text, so keep it behind the buttons
        bool fitting = false;
        c.Layout += delegate
        {
            if (fitting || c.Width < 50) return; fitting = true;
            try {
            // fit the toolbar beside the title: shrink the dropdowns, then drop Select All, then the filter, then the sort
            int avail = c.Width - 16 - (ttl.Left + TextRenderer.MeasureText(ttl.Text, ttl.Font).Width + 16);   // room left of the real title text, so it works at any DPI/scaling
             Control[] drop = { selAll, fd, sd };
            fd.Width = sd.Width = 150; foreach (Control b in rightBtns) b.Visible = true;
            Func<int> used = delegate { int u = 0; foreach (Control b in rightBtns) if (b.Visible) u += b.Width + 8; return u; };
            if (used() > avail) fd.Width = sd.Width = 118;
            foreach (Control d in drop) { if (used() <= avail) break; d.Visible = false; }
            int x = c.Width - 16; foreach (Control b in rightBtns) { if (!b.Visible) continue; b.Left = x - b.Width; x = b.Left - 8; }
            } finally { fitting = false; }
        };
        return c;
    }

    static Panel BuildAccountsPage()
    {
        Panel p = new Panel { BackColor = Theme.Bg }; AccountList al; p.Controls.Add(BuildAccountsCard(true, out al)); return p;
    }

    // ---------- games page
    static Panel BuildGamesPage()
    {
        Panel p = new Panel { BackColor = Theme.Bg };
        CardPanel c = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 70, 16, 14) };
        glist = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Card };
        gempty = new Label { Text = "Add a game so you can launch into it.", ForeColor = Theme.Muted, Font = Theme.F10, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill, BackColor = Theme.Card };
        glist.Resize += delegate { int w = glist.ClientSize.Width - 2; foreach (GameRow r in gameRows) r.Width = w; Native.NoHScroll(glist); };
        c.Controls.Add(glist); c.Controls.Add(gempty);
        c.Controls.Add(IconLabel(Theme.Gamepad, 13f, Theme.AccentHi, 16, 16)); c.Controls.Add(Title("Your Games", 44, 16));
        FlatBtn add = new FlatBtn("Add game", true) { Glyph = Theme.Add, Width = 130, Height = 38, Font = Theme.F9 };
        FlatBtn assign = new FlatBtn("Assign to selected accounts", false) { Width = 210, Height = 38, Font = Theme.F9 };
        FlatBtn rem = new FlatBtn("Remove", false) { Danger = true, Glyph = Theme.Delete, Width = 108, Height = 38, Font = Theme.F9 };
        tAddGame = add; add.Click += delegate { AddGame(); }; rem.Click += delegate { RemoveGame(); }; assign.Click += delegate { AssignToSelected(); };
        Control[] bs = { rem, assign, add };
        foreach (Control b in bs) { b.Top = 12; c.Controls.Add(b); }
        c.Resize += delegate { int x = c.Width - 16; foreach (Control b in bs) { b.Left = x - b.Width; x = b.Left - 8; } };
        p.Controls.Add(c);
        return p;
    }

    // ---------- activity page
    static Panel BuildActivityPage()
    {
        Panel p = new Panel { BackColor = Theme.Bg };
        CardPanel c = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 70, 24, 14) };
        actFull = new ActivityView(0) { Dock = DockStyle.Fill };
        c.Controls.Add(actFull);
        c.Controls.Add(IconLabel(Theme.History, 13f, Theme.AccentHi, 16, 16)); c.Controls.Add(Title("Activity", 44, 16));
        FlatBtn clear = new FlatBtn("Clear", false) { Width = 90, Height = 38, Font = Theme.F9, Top = 12 };
        clear.Click += delegate { lock (sync) activity.Clear(); RefreshActivity(); };
        c.Controls.Add(clear); c.Resize += delegate { clear.Left = c.Width - clear.Width - 16; };
        p.Controls.Add(c);
        return p;
    }

    // ---------- settings page
    static int Srow(CardPanel card, int y, string title, string desc, Control ctl)
    {
        card.Controls.Add(new Label { Text = title, Font = Theme.F95b, ForeColor = Theme.Text, BackColor = Color.Transparent, AutoSize = false, Left = 24, Top = y, Width = 520, Height = 22 });
        card.Controls.Add(new Label { Text = desc, Font = Theme.F9, ForeColor = Theme.Muted, BackColor = Color.Transparent, AutoSize = false, Left = 24, Top = y + 22, Width = 520, Height = 20 });
        ctl.Top = y + (ctl.Height >= 36 ? 4 : 8); card.Controls.Add(ctl);
        card.Resize += delegate { ctl.Left = card.Width - 24 - ctl.Width; };
        return y + 62;
    }
    static CardPanel SettingsCard(string title, string glyph, Color tone, Panel host, ref int top)
    {
        CardPanel c = new CardPanel { Left = 0, Top = top, Height = 200 };
        c.Controls.Add(IconLabel(glyph, 13f, tone, 16, 16)); c.Controls.Add(Title(title, 44, 16));
        host.Controls.Add(c); return c;
    }

    static Panel BuildSettingsPage()
    {
        Panel host = new Panel { BackColor = Theme.Bg, AutoScroll = true };
        List<CardPanel> cs = new List<CardPanel>(); int top = 0, y;

        CardPanel n = SettingsCard("Notifications", Theme.Bell, Theme.AccentHi, host, ref top); y = 64;
        y = Srow(n, y, "Pop-up notifications", "Show Windows notifications. Everything is still recorded in Activity.", MkSwitch(delegate { return S.NotifyAll; }, delegate(bool b) { S.NotifyAll = b; }));
        string[] nt = { "Cookie expired", "Account disconnected", "Launch success / failure", "Account joined a game", "Roblox client crashed" };
        string[] nd = { "An account was logged out and needs to be added again.", "An account left its game unexpectedly (offers a relaunch).", "Tells you whether a launch started and joined.", "An account entered a game.", "A Roblox window closed or crashed." };
        for (int i = 0; i < 5; i++) { int k = i; y = Srow(n, y, nt[i], nd[i], MkSwitch(delegate { return S.Notify[k]; }, delegate(bool b) { S.Notify[k] = b; })); }
        n.Height = y + 10; cs.Add(n); top += n.Height + 18;

        CardPanel w = SettingsCard("Window arrangement", Theme.Monitor, Theme.Green, host, ref top); y = 64;
        y = Srow(w, y, "Auto-arrange after launch", "Tile all Roblox windows once a launch finishes.", MkSwitch(delegate { return S.AutoArrange; }, delegate(bool b) { S.AutoArrange = b; }));
        y = Srow(w, y, "Layout", "How windows are laid out on the screen.", MkDrop(new string[] { "Grid", "Side by side", "Stacked" }, delegate { return S.Layout; }, delegate(int i) { S.Layout = i; }, 190));
        List<string> mons = new List<string>(); mons.Add("Same monitor as MultiRbx"); mons.Add("Primary monitor");
        for (int i = 0; i < Screen.AllScreens.Length; i++) mons.Add("Monitor " + (i + 1));
        y = Srow(w, y, "Monitor", "Which screen the windows are placed on.", MkDrop(mons.ToArray(), delegate { return Math.Min(S.Monitor, mons.Count - 1); }, delegate(int i) { S.Monitor = i; }, 230));
        y = Srow(w, y, "Spacing", "Gap between windows.", MkDrop(Labels(gapVals, " px"), delegate { return IndexOf(gapVals, S.Gap); }, delegate(int i) { S.Gap = gapVals[i]; }, 150));
        y = Srow(w, y, "Wait after launch", "Roblox windows take a while to appear; wait this long before arranging.", MkDrop(Labels(arrDelayVals, " seconds"), delegate { return IndexOf(arrDelayVals, S.ArrangeDelay); }, delegate(int i) { S.ArrangeDelay = arrDelayVals[i]; }, 160));
        FlatBtn arrNow = new FlatBtn("Arrange now", false) { Width = 150, Height = 36, Glyph = Theme.Layout }; arrNow.Click += delegate { ArrangeWindows(); };
        y = Srow(w, y, "Arrange windows now", "Tile the windows that are open right now.", arrNow);
        w.Height = y + 10; cs.Add(w); top += w.Height + 18;

        CardPanel l = SettingsCard("Launching", Theme.Bolt, Theme.Amber, host, ref top); y = 64;
        y = Srow(l, y, "Launch delay", "Wait between starting each account.", DelayDrop(150));
        y = Srow(l, y, "Launch mode", "Simultaneous starts accounts one after another without waiting. Sequential waits for each to join first.", ModeDrop(170));
        y = Srow(l, y, "Auto retry", "Try once more when a client fails to start.", RetrySwitch());
        y = Srow(l, y, "Remember selection", "Re-check the accounts you had selected next time.", RememberSwitch());
        y = Srow(l, y, "Look for codes", "When an account joins a game, quietly look for its codes and tell you if there are new ones (Codes tab).", MkSwitch(delegate { return S.CodeCheck; }, delegate(bool b) { S.CodeCheck = b; }));
        y = Srow(l, y, "In-game panel (Home key)", "Press Home while Roblox is open to bring your alts into your main's server.", MkSwitch(delegate { return S.Overlay; }, delegate(bool b) { S.Overlay = b; OverlayApply(); }));
        y = Srow(l, y, "Auto-add games","Add a game to your Games tab the first time any account joins it.", MkSwitch(delegate { return S.AutoAddGames; }, delegate(bool b) { S.AutoAddGames = b; }));
        l.Height = y + 10; cs.Add(l); top += l.Height + 18;

        CardPanel bgc = SettingsCard("Background", Theme.Clock, Theme.Blue, host, ref top); y = 64;
        y = Srow(bgc, y, "Keep running in the tray when closed", "Closing the window keeps MultiRbx running so playtime keeps counting. Use Quit in the tray menu to exit.", MkSwitch(delegate { return S.TrayClose; }, delegate(bool b) { S.TrayClose = b; }));
        y = Srow(bgc, y, "Start with Windows", "Opens MultiRbx hidden in the tray when you sign in, so no playtime is missed after a restart.", MkSwitch(delegate { return AutoStartOn; }, delegate(bool b) { SetAutoStart(b); }));
        FlatBtn tut = new FlatBtn("Show tutorial", false) { Width = 150, Height = 36, Glyph = Theme.Info }; tut.Click += delegate { ShowTutorial(); };
        y = Srow(bgc, y, "Quick start guide", "A short step-by-step guide to using MultiRbx.", tut);
        bgc.Height = y + 10; cs.Add(bgc); top += bgc.Height + 18;

        CardPanel d = SettingsCard("Data & security", Theme.Shield, Theme.Red, host, ref top); y = 64;
        FlatBtn bk = new FlatBtn("Back up now", false) { Width = 150, Height = 36, Glyph = Theme.Save }; bk.Click += delegate { BackupNow(true); ToastShow("Backup saved", "Your accounts, games and settings were backed up.", Theme.Green); };
        FlatBtn op = new FlatBtn("Open folder", false) { Width = 150, Height = 36, Glyph = Theme.Folder }; op.Click += delegate { try { Directory.CreateDirectory(backupRoot); Process.Start("explorer.exe", "\"" + backupRoot + "\""); } catch { } };
        y = Srow(d, y, "Automatic backups", "Saved data is backed up before it changes (newest 15 kept).", bk);
        y = Srow(d, y, "Backup folder", backupRoot.Length > 70 ? "..." + backupRoot.Substring(backupRoot.Length - 67) : backupRoot, op);
        d.Controls.Add(new Label { Text = "Cookies are stored encrypted for your Windows user only (DPAPI). They are never written to logs, shown in errors or sent anywhere except roblox.com.", Font = Theme.F9, ForeColor = Theme.Muted, BackColor = Color.Transparent, AutoSize = false, Left = 24, Top = y, Width = 640, Height = 40 });
        d.Height = y + 54; cs.Add(d); top += d.Height + 18;

        host.Resize += delegate { int cw = Math.Min(960, host.ClientSize.Width - 24); foreach (CardPanel c in cs) c.Width = cw; };
        return host;
    }

    // =====================================================================  views, stats, lock status
    static bool Match(Account a)
    {
        if (search.Length > 0 && a.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) return false;
        switch (filter) { case 1: return a.PType >= 1; case 2: return a.PType == 2; case 3: return a.PType <= 0; }
        return true;
    }
    static int Rank(Account a) { return a.PType == 2 ? 0 : a.PType == 1 ? 1 : 2; }
    static int Compare(Account a, Account b)
    {
        int c = 0;
        if (sortMode == 1) c = Rank(a).CompareTo(Rank(b));
        else if (sortMode == 2) c = (a.PType == 2 && b.PType == 2) ? a.Since.CompareTo(b.Since) : Rank(a).CompareTo(Rank(b));
        return c != 0 ? c : string.Compare(a.Name, b.Name, true);
    }
    public static List<Account> ViewAccounts() { List<Account> v = Accts().FindAll(Match); v.Sort(Compare); return v; }

    static void ApplyAll(bool force) { foreach (AccountList l in lists) l.Apply(force); }
    static void InvalidateRows() { foreach (AccountList l in lists) foreach (AccountRow r in l.View) r.Invalidate(); }
    static void Repaint()
    {
        RunUi(delegate { InvalidateRows(); foreach (GameRow g in gameRows) g.Invalidate(); UpdateStats(); ApplyAll(false); });
    }
    static void RefreshActivity() { RunUi(delegate { if (actRecent != null) actRecent.Invalidate(); if (actFull != null) actFull.Invalidate(); }); }

    static void UpdateStats()
    {
        int on = 0, ing = 0; List<Account> all = Accts();
        foreach (Account a in all) { if (a.PType >= 1) on++; if (a.PType == 2) ing++; }
        stTotal.Value = all.Count; stOnline.Value = on; stInGame.Value = ing; stClients.Value = clients;
        stTotal.Invalidate(); stOnline.Invalidate(); stInGame.Invalidate(); stClients.Invalidate();
        int sel = all.FindAll(delegate(Account a) { return a.Checked && Match(a); }).Count;
        quickSel.Text = sel + " selected";
    }

    static void UpdateLockUi()
    {
        lockCard.Title = "Multi-instance"; lockCard.Sub = Held ? "Active" : "OFF - Roblox open"; lockCard.Tone = Held ? Theme.Green : Theme.Red;
        takeOver.Visible = !Held; lockCard.Invalidate();
    }

    public static void OnSelectionChanged(AccountRow r) { UpdateStats(); SaveSettings(); }

    // =====================================================================  Roblox single-instance locks
    // Roblox closes the running client when a new one starts, unless we already own these two objects.
    static void TryAcquire()
    {
        if (!mtxOwned) { bool c; Mutex m = new Mutex(true, "ROBLOX_singletonMutex", out c); if (c) { mtx = m; mtxOwned = true; } else m.Dispose(); }
        if (!evtOwned) { try { bool c; EventWaitHandle e = new EventWaitHandle(false, EventResetMode.ManualReset, "ROBLOX_singletonEvent", out c); if (c) { evt = e; evtOwned = true; } else e.Dispose(); } catch { } }
    }

    static HashSet<int> ClientPids()
    {
        HashSet<int> s = new HashSet<int>();
        foreach (Process p in Process.GetProcessesByName("RobloxPlayerBeta")) { try { s.Add(p.Id); } catch { } p.Dispose(); }
        return s;
    }

    // closes the Roblox client MultiRbx launched for this account (Pid), if it is still a Roblox client
    public static void CloseClient(Account a)
    {
        int pid = a.Pid; if (pid == 0) return;
        suppressUntil = DateTime.UtcNow.AddSeconds(30);   // we are closing it on purpose, so it is not a crash
        // the start time must still match the one we saw at launch, so a reused pid is never killed
        try { using (Process p = Process.GetProcessById(pid)) if (p.ProcessName == "RobloxPlayerBeta" && Math.Abs((p.StartTime - a.PidStart).TotalSeconds) < 2) { p.Kill(); p.WaitForExit(3000); } }
        catch { }
        a.Pid = 0; lock (pidLock) claimed.Remove(pid);
    }

    // returns true when launching is safe (our locks held); offers to close open clients otherwise
    static bool EnsureLocks()
    {
        TryAcquire(); UpdateLockUi();
        if (Held) return true;
        int n = ClientPids().Count;
        if (n == 0) { Msg("MultiRbx could not take Roblox's single-instance lock. Another program (or a second MultiRbx) may be holding it."); return false; }
        if (MessageBox.Show(form, "Roblox is already open (" + n + " window" + (n == 1 ? "" : "s") + ") and MultiRbx was not started first, so it does not control Roblox's single-instance lock.\n\nLaunching another account now would close the open one.\n\nClose all Roblox now so MultiRbx can take over?", "MultiRbx", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
        KillRoblox(false);
        for (int i = 0; i < 20 && ClientPids().Count > 0; i++) Thread.Sleep(250);
        Thread.Sleep(500); TryAcquire(); UpdateLockUi();
        if (!Held) { Msg("Roblox is closed but MultiRbx still could not take the lock. Restart MultiRbx."); return false; }
        ToastShow("Multi-instance active", "MultiRbx took over. You can launch your accounts now.", Theme.Green);
        return true;
    }

    static void TakeOverClicked() { if (EnsureLocks()) { } }

    // =====================================================================  activity + notifications
    public static List<ActivityEntry> ActivitySnapshot() { lock (sync) return new List<ActivityEntry>(activity); }

    static void Log(Account a, string text, Color c)
    {
        text = Redact(text);
        lock (sync) { activity.Insert(0, new ActivityEntry { Time = DateTime.Now, Acc = a, Name = a != null ? a.Name : "MultiRbx", Text = text, Col = c }); if (activity.Count > 300) activity.RemoveRange(300, activity.Count - 300); }
        RefreshActivity();
    }

    static void ToastShow(string title, string sub, Color c)
    {
        title = Redact(title); sub = Redact(sub);
        RunUi(delegate { toast.ShowToast(title, sub, c); });
    }
    static void SetStatus(string s) { ToastShow("MultiRbx", s, Theme.Muted); }

    // kind: 0 cookie expired, 1 disconnected, 2 launch, 3 joined, 4 client crashed
    static void Notify(int kind, Account a, string title, string text, ToolTipIcon icon)
    {
        Color c = icon == ToolTipIcon.Error ? Theme.Red : icon == ToolTipIcon.Warning ? Theme.Amber : Theme.Green;
        Log(a, text, c);
        ToastShow(title, (a != null ? a.Name + ": " : "") + text, c);
        if (!S.NotifyAll || !S.Notify[kind]) return;
        string body = Redact((a != null ? a.Name + ": " : "") + text), t = Redact(title);
        RunUi(delegate { balloonAction = null; tray.BalloonTipTitle = t; tray.BalloonTipText = body; tray.BalloonTipIcon = icon; tray.ShowBalloonTip(6000); });
    }

    static void OfferRelaunch()
    {
        List<Account> dc = Accts().FindAll(delegate(Account a) { return a.Disconnected; });
        if (dc.Count == 0) return;
        StringBuilder sb = new StringBuilder();
        foreach (Account a in dc) sb.Append("  " + a.Name + "\n");
        if (MessageBox.Show(form, "Relaunch these accounts?\n\n" + sb, "MultiRbx", MessageBoxButtons.YesNo) == DialogResult.Yes) LaunchAccounts(dc, true);
    }

    static void SetExpired(Account a)
    {
        if (a.Expired) return;
        a.Expired = true;
        Notify(0, a, "Cookie expired", "was logged out. Remove the account and add it again.", ToolTipIcon.Warning);
    }

    // =====================================================================  storage: DPAPI, atomic writes, backups
    static string ReadSecure(string path)
    {
        if (!File.Exists(path)) return "";
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
    }
    static void AtomicWrite(string path, byte[] data)
    {
        string tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }
    static void WriteSecure(string path, string text)
    {
        lock (fileLock)
        {
            Directory.CreateDirectory(dir);
            BackupNow(false);   // back up the previous version before overwriting it
            AtomicWrite(path, ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));
        }
    }

    // force = always; otherwise at most one backup per 10 minutes
    static void BackupNow(bool force)
    {
        lock (fileLock)
        {
            try
            {
                Directory.CreateDirectory(backupRoot);
                string[] subs = Directory.GetDirectories(backupRoot); Array.Sort(subs);
                if (!force && subs.Length > 0 && (DateTime.UtcNow - Directory.GetCreationTimeUtc(subs[subs.Length - 1])).TotalMinutes < 10) return;
                bool any = false;
                foreach (string f in new string[] { store, gameStore, settingsFile, playStore }) if (File.Exists(f)) any = true;
                if (!any) return;
                string dst = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss")); int n = 1;
                while (Directory.Exists(dst)) dst = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + (n++));
                Directory.CreateDirectory(dst);
                foreach (string f in new string[] { store, gameStore, settingsFile, playStore }) if (File.Exists(f)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)));
                subs = Directory.GetDirectories(backupRoot); Array.Sort(subs);
                for (int i = 0; i < subs.Length - 15; i++) try { Directory.Delete(subs[i], true); } catch { }
            }
            catch { }
        }
    }

    static string NewestBackupWith(string file)
    {
        try
        {
            string[] subs = Directory.GetDirectories(backupRoot); Array.Sort(subs);
            for (int i = subs.Length - 1; i >= 0; i--) { string f = Path.Combine(subs[i], file); if (File.Exists(f)) return f; }
        }
        catch { }
        return null;
    }

    static void ParseAccounts(string text)
    {
        List<Account> loaded = new List<Account>();
        foreach (string line in text.Split('\n'))
        {
            string[] p = line.Split('\t');
            if (p.Length < 2) continue;
            Account a = new Account { Name = p[0], Cookie = p[1].Trim() };
            if (p.Length >= 3) long.TryParse(p[2].Trim(), out a.Id);
            if (p.Length >= 4) a.AssignedKey = p[3].Trim();
            loaded.Add(a);
        }
        lock (sync) { accounts.Clear(); accounts.AddRange(loaded); }
    }

    static void Load()
    {
        try { ParseAccounts(ReadSecure(store)); return; } catch { }
        // saved file unreadable: fall back to the newest backup instead of losing everything
        string b = NewestBackupWith("accounts.dat");
        try
        {
            if (b != null)
            {
                ParseAccounts(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(b), null, DataProtectionScope.CurrentUser)));
                lock (fileLock) { File.Copy(b, store, true); }
                MessageBox.Show("Your account file could not be read, so MultiRbx restored the latest backup.", "MultiRbx");
                return;
            }
        }
        catch { }
        MessageBox.Show("Could not read saved accounts (different Windows user?). Your old file was left untouched.", "MultiRbx");
    }

    static void Save()
    {
        StringBuilder sb = new StringBuilder();
        foreach (Account a in Accts()) sb.Append(a.Name + "\t" + a.Cookie + "\t" + a.Id + "\t" + a.AssignedKey + "\n");
        WriteSecure(store, sb.ToString());
    }

    static void LoadGames()
    {
        try
        {
            string[] lines = ReadSecure(gameStore).Split('\n');
            if (lines.Length > 0) int.TryParse(lines[0].Trim(), out selectedGame);
            lock (sync)
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] p = lines[i].Split('\t'); long pid;
                    if (p.Length >= 4 && long.TryParse(p[1], out pid)) games.Add(new Game { Label = p[0], PlaceId = pid, Code = p[2], Name = p[3].Trim() });
                }
        }
        catch { }
    }

    // the games file is tab/newline delimited: a name from the Roblox API must never add a field or a row
    static string GameField(string v) { return (v ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
    static void SaveGames()
    {
        StringBuilder sb = new StringBuilder(selectedGame + "\n");
        foreach (Game g in Games()) sb.Append(GameField(g.Label) + "\t" + g.PlaceId + "\t" + GameField(g.Code) + "\t" + GameField(g.Name) + "\n");
        WriteSecure(gameStore, sb.ToString());
    }

    // ---- playtime: time counts only between consecutive successful polls that both show the same game (gap <= 90s)
    static void TrackPlay(Account a, int type)
    {
        if (a.Id == 0) return;
        DateTime now = DateTime.UtcNow;
        lock (sync)
        {
            PlayRec rec;
            if (type != 2) { openPlay.Remove(a.Id); return; }
            long place = a.RootPlaceId != 0 ? a.RootPlaceId : a.PlaceId;   // root place = the game itself, so teleports between its places stay one session
            if (openPlay.TryGetValue(a.Id, out rec) && rec.PlaceId == place && (now - rec.E).TotalSeconds <= 90) { rec.E = now; if (a.GameName != null) rec.Game = a.GameName; }
            else
            {
                rec = new PlayRec { Uid = a.Id, PlaceId = place, Game = a.GameName ?? "", S = now, E = now };
                plays.Add(rec); openPlay[a.Id] = rec;
            }
            playDirty = true;
        }
    }

    static string PlayName(long uid)
    {
        foreach (Account a in Accts()) if (a.Id == uid) return a.Name;
        return "User " + uid;
    }

    static void SavePlays()
    {
        try
        {
            StringBuilder sb = new StringBuilder();
            lock (sync)
            {
                foreach (PlayRec r in plays) if (r.E > r.S) sb.Append(r.Uid + "\t" + r.PlaceId + "\t" + r.S.Ticks + "\t" + r.E.Ticks + "\t" + r.Game.Replace('\t', ' ').Replace('\n', ' ') + "\n");
                playDirty = false; lastPlaySave = DateTime.UtcNow;
            }
            WriteSecure(playStore, sb.ToString());
        }
        catch { }
    }

    static void LoadPlays()
    {
        try
        {
            string t = ReadSecure(playStore);
            lock (sync)
                foreach (string line in t.Split('\n'))
                {
                    string[] p = line.Split('\t'); long u, pl, s, e;
                    if (p.Length >= 5 && long.TryParse(p[0], out u) && long.TryParse(p[1], out pl) && long.TryParse(p[2], out s) && long.TryParse(p[3], out e))
                        plays.Add(new PlayRec { Uid = u, PlaceId = pl, S = new DateTime(s, DateTimeKind.Utc), E = new DateTime(e, DateTimeKind.Utc), Game = p[4].Trim() });
                }
        }
        catch { }
    }

    static void RefreshPlay()
    {
        if (playView == null) return;
        List<PlayRec> snap; lock (sync) snap = new List<PlayRec>(plays);
        playView.Recs = snap; playView.Period = playPeriod; playView.Invalidate();
        if (wrapView != null) wrapView.Recs = snap;
    }

    // Import from the Roblox Playtime Tracker extension: its {playData, gameCache} JSON, copied to the clipboard
    static void ImportTracker()
    {
        string txt = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        int added = 0;
        try
        {
            js.MaxJsonLength = int.MaxValue;
            Dictionary<string, object> d = J(txt);
            Dictionary<string, object> pd = (Dictionary<string, object>)d["playData"];
            Dictionary<string, object> gc = d.ContainsKey("gameCache") ? d["gameCache"] as Dictionary<string, object> : null;
            HashSet<string> have = new HashSet<string>();
            lock (sync) foreach (PlayRec r in plays) have.Add(r.Uid + "|" + r.S.Ticks + "|" + r.E.Ticks);
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            List<PlayRec> add = new List<PlayRec>();
            foreach (KeyValuePair<string, object> u in pd)
            {
                Dictionary<string, object> ud = u.Value as Dictionary<string, object>; long uid;
                if (ud == null || !ud.ContainsKey("sessions") || !long.TryParse(u.Key, out uid)) continue;
                foreach (object o in (object[])ud["sessions"])
                {
                    Dictionary<string, object> se = (Dictionary<string, object>)o;
                    string un = Convert.ToString(se["u"]); long pl = 0; string name = "Game " + un;
                    Dictionary<string, object> c = gc != null && gc.ContainsKey(un) ? gc[un] as Dictionary<string, object> : null;
                    if (c != null) { if (c.ContainsKey("name") && c["name"] is string) name = (string)c["name"]; if (c.ContainsKey("rootPlaceId") && c["rootPlaceId"] != null) long.TryParse(Convert.ToString(c["rootPlaceId"]), out pl); }
                    PlayRec r = new PlayRec { Uid = uid, PlaceId = pl, Game = name, S = epoch.AddMilliseconds(Convert.ToDouble(se["s"])), E = epoch.AddMilliseconds(Convert.ToDouble(se["e"])) };
                    if (have.Add(r.Uid + "|" + r.S.Ticks + "|" + r.E.Ticks)) add.Add(r);
                }
            }
            lock (sync) plays.AddRange(add);
            added = add.Count;
        }
        catch { MessageBox.Show(form, "The clipboard does not hold the tracker's data. Copy it first, then click Import again.", "MultiRbx"); return; }
        BackupNow(true); SavePlays(); RefreshPlay();
        ToastShow("Import done", added + " session(s) imported.", Theme.Green);
    }

    static Panel BuildPlaytimePage()
    {
        Panel p = new Panel { BackColor = Theme.Bg };
        CardPanel c = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 126, 24, 14) };
        playView = new PlayView { Dock = DockStyle.Fill, NameOf = PlayName, Period = playPeriod, IconOf = IconOf };
        wrapView = new WrappedView { Dock = DockStyle.Fill, NameOf = PlayName, IconOf = IconOf, Visible = false };
        c.Controls.Add(wrapView); c.Controls.Add(playView);
        c.Controls.Add(IconLabel(Theme.Clock, 13f, Theme.AccentHi, 16, 16)); c.Controls.Add(Title("Playtime", 44, 16));

        string[] tn = { "Overview", "Games", "Statistics", "Sessions", "Wrapped" }, pn = { "Today", "7 days", "30 days", "All time" };
        List<FlatBtn> tabs = new List<FlatBtn>(), per = new List<FlatBtn>(); List<Control> wrap = new List<Control>();
        Action upd = null;
        for (int i = 0; i < 5; i++)
        {
            int k = i; FlatBtn b = new FlatBtn(tn[i], false) { Width = 98, Height = 38, Font = Theme.F9, Top = 12, Toggle = true, On = i == 0 };
            b.Click += delegate { playView.Mode = k; playView.Scroll = 0; upd(); if (k == 4) wrapView.Rebuild(); };
            tabs.Add(b); c.Controls.Add(b);
        }
        for (int i = 0; i < 4; i++)
        {
            int k = i; FlatBtn b = new FlatBtn(pn[i], false) { Width = 86, Height = 36, Font = Theme.F9, Top = 68, Left = 24 + i * 92, Toggle = true, On = i == playPeriod };
            b.Click += delegate { playPeriod = k; playView.Period = k; playView.Scroll = 0; upd(); };
            per.Add(b); c.Controls.Add(b);
        }
        FlatBtn mBtn = new FlatBtn("Last 30 days", false) { Width = 120, Height = 36, Font = Theme.F9, Top = 68, Left = 24, Toggle = true, On = true };
        FlatBtn yBtn = new FlatBtn("Year", false) { Width = 86, Height = 36, Font = Theme.F9, Top = 68, Left = 150, Toggle = true };
        FlatBtn prev = new FlatBtn("<", false) { Width = 40, Height = 36, Top = 68, Left = 256 }, next = new FlatBtn(">", false) { Width = 40, Height = 36, Top = 68, Left = 392 };
        Label wl = new Label { Top = 68, Left = 300, Width = 88, Height = 36, TextAlign = ContentAlignment.MiddleCenter, Font = Theme.F95b, ForeColor = Theme.Text, BackColor = Theme.Card };
        FlatBtn share = new FlatBtn("Copy image", true) { Width = 120, Height = 36, Font = Theme.F9, Top = 68, Glyph = Theme.Save };
        FlatBtn vid = new FlatBtn("Copy video", true) { Width = 126, Height = 36, Font = Theme.F9, Top = 68, Glyph = Theme.Play };
        FlatBtn mute = new FlatBtn("Music: on", false) { Width = 104, Height = 36, Font = Theme.F9, Top = 68 };
        vid.Click += delegate { ShareVideo(); };
        mute.Click += delegate { if (Music.Files().Length == 0) { try { Directory.CreateDirectory(Music.Dir); Process.Start("explorer.exe", "\"" + Music.Dir + "\""); } catch { } ToastShow("No music yet", "Drop MP3 files into the folder that just opened, then reopen Wrapped.", Theme.Amber); return; }
            Music.Muted = !Music.Muted; mute.Text = Music.Muted ? "Music: off" : "Music: on"; mute.Invalidate(); if (Music.Muted) Music.Stop(); else Music.Start(); };
        share.Click += delegate { ShareWrapped(); };
        mBtn.Click += delegate { wrapView.Year = false; wrapView.Rebuild(); upd(); };
        yBtn.Click += delegate { wrapView.Year = true; wrapView.Rebuild(); upd(); };
        prev.Click += delegate { wrapView.YearNum--; wrapView.Rebuild(); upd(); };
        next.Click += delegate { if (wrapView.YearNum < DateTime.Now.Year) { wrapView.YearNum++; wrapView.Rebuild(); upd(); } };
        wrap.AddRange(new Control[] { mBtn, yBtn, share, vid, mute }); foreach (Control w in wrap) c.Controls.Add(w);
        c.Controls.AddRange(new Control[] { prev, wl, next });
        FlatBtn imp = new FlatBtn("Import tracker data", false) { Width = 170, Height = 36, Font = Theme.F9, Top = 68 };
        imp.Click += delegate { ImportTracker(); };
        c.Controls.Add(imp);
        upd = delegate
        {
            int m = playView.Mode;
            for (int i = 0; i < 5; i++) { tabs[i].On = i == m; tabs[i].Invalidate(); }
            for (int i = 0; i < 4; i++) { per[i].On = i == playPeriod; per[i].Visible = m == 0 || m == 2; per[i].Invalidate(); }
            foreach (Control w in wrap) w.Visible = m == 4;
            bool yr = wrapView.Year; prev.Visible = wl.Visible = next.Visible = m == 4 && yr; wl.Text = wrapView.YearNum.ToString();
            mBtn.On = !yr; yBtn.On = yr; mBtn.Invalidate(); yBtn.Invalidate();
            mute.Text = Music.Files().Length == 0 ? "Add music" : Music.Muted ? "Music: off" : "Music: on"; mute.Invalidate();
            playView.Visible = m != 4; wrapView.Visible = m == 4; SyncMusic(); imp.Visible = m != 4; RefreshPlay();
        };
        c.Resize += delegate
        {
            imp.Left = c.Width - imp.Width - 16; share.Left = c.Width - share.Width - 16; vid.Left = share.Left - 8 - vid.Width; mute.Left = vid.Left - 8 - mute.Width;
            for (int i = 0; i < 5; i++) tabs[i].Left = c.Width - 16 - (5 - i) * 104 + 6;
        };
        upd();
        p.Controls.Add(c);
        return p;
    }

    static bool videoBusy;
    static void ShareVideo()
    {
        if (videoBusy) return; videoBusy = true;
        string music = Music.Muted ? null : Music.Current, credit = music != null ? Music.Credit(music) : null;
        ToastShow("Rendering video", "About 15-30 seconds. You can keep using the app.", Theme.Blue);
        new Thread(delegate()
        {
            string err = null, outp = null; bool ok = false;
            try
            {
                string vd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "MultiRbx Wrapped"); Directory.CreateDirectory(vd);
                outp = Path.Combine(vd, "Wrapped-" + (wrapView.Year ? wrapView.YearNum.ToString() : "30days") + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".mp4");
                ok = wrapView.ExportVideo(outp, music, credit, 27, out err);
                if (ok && new FileInfo(outp).Length > 9500000) ok = wrapView.ExportVideo(outp, music, credit, 34, out err);   // Discord's free upload limit is about 10 MB
            }
            catch (Exception e) { err = e.Message; }
            RunUi(delegate
            {
                videoBusy = false;
                if (!ok) { ToastShow("Video failed", Redact(err ?? "unknown error"), Theme.Red); return; }
                bool copied = false;
                for (int tries = 0; tries < 8 && !copied; tries++)   // another app (Discord, clipboard history) can hold the clipboard for a moment
                {
                    try
                    {
                        System.Collections.Specialized.StringCollection sc = new System.Collections.Specialized.StringCollection(); sc.Add(outp);
                        DataObject dobj = new DataObject(); dobj.SetFileDropList(sc);
                        Clipboard.SetDataObject(dobj, true, 5, 100);
                        StringCollection chk = Clipboard.GetFileDropList(); copied = chk != null && chk.Count == 1 && string.Equals(chk[0], outp, StringComparison.OrdinalIgnoreCase);
                    }
                    catch { }
                    if (!copied) Thread.Sleep(150);
                }
                if (!copied)
                {
                    try { Process.Start("explorer.exe", "/select,\"" + outp + "\""); } catch { }
                    ToastShow("Video saved, not copied", "Windows would not take it on the clipboard. The folder opened: drag the video into Discord.", Theme.Amber); return;
                }
                ToastShow("Video copied", music == null ? "Copied WITHOUT sound: the music folder is empty. Click \"Add music\", drop MP3s in, and copy again." : "Copied with sound. Paste it in Discord with Ctrl+V.", music == null ? Theme.Amber : Theme.Green);
            });
        }) { IsBackground = true }.Start();
    }

    static void ShareWrapped()
    {
        try
        {
            using (Bitmap bmp = wrapView.Render(2))
            {
                string pics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MultiRbx Wrapped"); Directory.CreateDirectory(pics);
                string fp = Path.Combine(pics, "Wrapped-" + (wrapView.Year ? wrapView.YearNum.ToString() : "30days") + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
                bmp.Save(fp, System.Drawing.Imaging.ImageFormat.Png);
                Clipboard.SetDataObject(new Bitmap(bmp), true);
                ToastShow("Wrapped copied", "Paste it in Discord with Ctrl+V. Also saved in Pictures/MultiRbx Wrapped.", Theme.Green);
            }
        }
        catch (Exception e) { ToastShow("Could not share", Redact(e.Message), Theme.Red); }
    }

    static void LoadSettings()
    {
        try
        {
            if (!File.Exists(settingsFile)) return;
            foreach (string l in File.ReadAllLines(settingsFile))
            {
                int eq = l.IndexOf('='); if (eq < 0) continue;
                string k = l.Substring(0, eq), v = l.Substring(eq + 1).Trim(); int n; int.TryParse(v, out n);
                switch (k)
                {
                    case "notifyAll": S.NotifyAll = n != 0; break;
                    case "n0": S.Notify[0] = n != 0; break; case "n1": S.Notify[1] = n != 0; break; case "n2": S.Notify[2] = n != 0; break;
                    case "n3": S.Notify[3] = n != 0; break; case "n4": S.Notify[4] = n != 0; break;
                    case "autoArrange": S.AutoArrange = n != 0; break; case "autoRetry": S.AutoRetry = n != 0; break; case "remember": S.Remember = n != 0; break; case "trayClose": S.TrayClose = n != 0; break; case "tutorialDone": S.TutorialDone = n != 0; break; case "autoAddGames": S.AutoAddGames = n != 0; break; case "autoStartAsked": S.AutoStartAsked = n != 0; break; case "codeCheck": S.CodeCheck = n != 0; break;
                    case "layout": S.Layout = n; break; case "monitor": S.Monitor = n; break; case "gap": S.Gap = n; break;
                    case "arrangeDelay": S.ArrangeDelay = n; break; case "launchDelay": S.LaunchDelay = n; break; case "mode": S.Mode = n; break;
                    case "checked": S.Checked = v; break;
                    case "overlay": S.Overlay = n != 0; break; case "overlayKey": if (n > 0) S.OverlayKey = n; break;
                    case "mainId": long.TryParse(v, out S.MainId); break; case "farmOff": S.FarmOff = v; break;
                    case "ovAlpha": S.OverlayAlpha = OverlayLogic.ClampAlpha(n); break; case "ovAnim": S.OverlayAnim = n != 0; break; case "ovAutoClose": S.OverlayAutoClose = n != 0; break;
                    case "timerOn": S.TimerOn = n != 0; break; case "timerAlts": S.TimerAlts = n != 0; break; case "timerSize": S.TimerSize = Math.Max(0, Math.Min(2, n)); break; case "timerAlpha": S.TimerAlpha = OverlayLogic.ClampAlpha(n); break;
                    case "timerX": int.TryParse(v, out S.TimerX); break; case "timerY": int.TryParse(v, out S.TimerY); break; case "timerSet": S.TimerSet = n != 0; break;
                    case "update_url": S.UpdateUrl = v; break; case "lastVersion": S.LastVersion = v; break;
                }
            }
        }
        catch { }
    }

    static void SaveSettings()
    {
        if (fakeAccts != null) return;   // the panel self-test uses made-up accounts and ids: never write them to settings.txt
        try
        {
            if (S.Remember) { StringBuilder cb = new StringBuilder(); foreach (Account a in Accts()) if (a.Checked) cb.Append((cb.Length > 0 ? "," : "") + a.Name); S.Checked = cb.ToString(); } else S.Checked = "";
            StringBuilder sb = new StringBuilder();
            sb.Append("notifyAll=" + (S.NotifyAll ? 1 : 0) + "\n");
            for (int i = 0; i < 5; i++) sb.Append("n" + i + "=" + (S.Notify[i] ? 1 : 0) + "\n");
            sb.Append("autoArrange=" + (S.AutoArrange ? 1 : 0) + "\nautoRetry=" + (S.AutoRetry ? 1 : 0) + "\nremember=" + (S.Remember ? 1 : 0) + "\ntrayClose=" + (S.TrayClose ? 1 : 0) + "\ntutorialDone=" + (S.TutorialDone ? 1 : 0) + "\nautoAddGames=" + (S.AutoAddGames ? 1 : 0) + "\nautoStartAsked=" + (S.AutoStartAsked ? 1 : 0) + "\ncodeCheck=" + (S.CodeCheck ? 1 : 0) + "\n");
            sb.Append("layout=" + S.Layout + "\nmonitor=" + S.Monitor + "\ngap=" + S.Gap + "\narrangeDelay=" + S.ArrangeDelay + "\nlaunchDelay=" + S.LaunchDelay + "\nmode=" + S.Mode + "\nchecked=" + S.Checked + "\noverlay=" + (S.Overlay ? 1 : 0) + "\noverlayKey=" + S.OverlayKey + "\nmainId=" + S.MainId + "\nfarmOff=" + S.FarmOff + "\novAlpha=" + S.OverlayAlpha + "\novAnim=" + (S.OverlayAnim ? 1 : 0) + "\novAutoClose=" + (S.OverlayAutoClose ? 1 : 0)
                + "\ntimerOn=" + (S.TimerOn ? 1 : 0) + "\ntimerAlts=" + (S.TimerAlts ? 1 : 0) + "\ntimerSize=" + S.TimerSize + "\ntimerAlpha=" + S.TimerAlpha + "\ntimerX=" + S.TimerX + "\ntimerY=" + S.TimerY + "\ntimerSet=" + (S.TimerSet ? 1 : 0) + "\nlastVersion=" + S.LastVersion + "\n" + (S.UpdateUrl.Length > 0 ? "update_url=" + S.UpdateUrl + "\n" : ""));
            lock (fileLock) { Directory.CreateDirectory(dir); AtomicWrite(settingsFile, Encoding.UTF8.GetBytes(sb.ToString())); }
        }
        catch { }
    }

    static void RestoreChecked()
    {
        if (!S.Remember || S.Checked.Length == 0) return;
        List<string> names = new List<string>(S.Checked.Split(','));
        foreach (Account a in Accts()) a.Checked = names.Contains(a.Name);
    }

    // =====================================================================  HTTP
    static string CleanCookie(string c)
    {
        c = c.Trim().Trim('"');
        int i = c.IndexOf(".ROBLOSECURITY=");
        if (i >= 0) c = c.Substring(i + 15);
        return c.Split(';')[0].Trim();
    }

    static HttpWebRequest Req(string url, string method, string cookie)
    {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
        r.Method = method; r.UserAgent = "Mozilla/5.0"; r.AllowAutoRedirect = false; r.Timeout = 15000;
        if (cookie != null) r.Headers["Cookie"] = ".ROBLOSECURITY=" + cookie;
        return r;
    }
    static string Body(WebResponse resp) { using (StreamReader s = new StreamReader(resp.GetResponseStream())) return s.ReadToEnd(); }
    static string Get(string url, string cookie) { using (WebResponse r = Req(url, "GET", cookie).GetResponse()) return Body(r); }

    static string PostJson(string url, string json, string cookie)
    {
        string csrf = "";
        for (int t = 0; t < 2; t++)
        {
            HttpWebRequest r = Req(url, "POST", cookie);
            r.ContentType = "application/json"; r.Headers["X-CSRF-TOKEN"] = csrf;
            byte[] b = Encoding.UTF8.GetBytes(json); r.ContentLength = b.Length;
            using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length);
            try { using (WebResponse resp = r.GetResponse()) return Body(resp); }
            catch (WebException we)
            {
                string c = we.Response == null ? null : we.Response.Headers["x-csrf-token"];
                if (string.IsNullOrEmpty(c) || t == 1) throw;
                csrf = c;
            }
        }
        return null;
    }

    static Dictionary<string, object> J(string s) { return (Dictionary<string, object>)js.DeserializeObject(s); }

    static Image LoadImage(string url)
    {
        using (WebClient wc = new WebClient())
        using (MemoryStream ms = new MemoryStream(wc.DownloadData(url)))
        using (Image im = Image.FromStream(ms)) return new Bitmap(im);
    }

    static Fail GetUser(string cookie, out string name, out long id)
    {
        name = null; id = 0;
        try
        {
            Dictionary<string, object> d = J(Get("https://users.roblox.com/v1/users/authenticated", cookie));
            name = (string)d["name"]; id = Convert.ToInt64(d["id"]); return Fail.None;
        }
        catch (Exception e) { return Classify(e); }
    }

    // =====================================================================  background work
    static void FetchInfo()
    {
        bool changed = false;
        foreach (Account a in Accts())
        {
            if (a.Id != 0 || a.Expired) continue;
            string n; long id; Fail f = GetUser(a.Cookie, out n, out id);
            if (f == Fail.None) { a.Id = id; changed = true; a.LastOk = DateTime.UtcNow; }
            else if (f == Fail.Auth && ++a.AuthFails >= 2) SetExpired(a);
        }
        if (changed) try { Save(); } catch { }
        List<Account> need = Accts().FindAll(delegate(Account a) { return a.Id != 0 && (a.Avatar == null || a.AvatarFallback); });
        if (need.Count > 0)
        {
            try
            {
                foreach (string kind in new string[] { "avatar-headshot", "avatar-bust" })
                {
                    List<Account> left = need.FindAll(delegate(Account x) { return x.Avatar == null || x.AvatarFallback; });
                    if (left.Count == 0) break;
                    StringBuilder ids = new StringBuilder(); foreach (Account a in left) ids.Append((ids.Length > 0 ? "," : "") + a.Id);
                    Dictionary<string, object> d = J(Get("https://thumbnails.roblox.com/v1/users/" + kind + "?userIds=" + ids + "&size=150x150&format=Png&isCircular=false", null));
                    foreach (object o in (object[])d["data"])
                    {
                        Dictionary<string, object> it = (Dictionary<string, object>)o;
                        long tid = Convert.ToInt64(it["targetId"]); string url = it["imageUrl"] as string;
                        if (string.IsNullOrEmpty(url)) continue;   // Roblox reports "Blocked"/"Pending" for some accounts
                        foreach (Account a in left) if (a.Id == tid) { try { a.Avatar = LoadImage(url); a.AvatarFallback = false; } catch { } }
                    }
                }
                // Roblox has no picture for this account (blocked/pending): show a generic avatar and keep retrying
                foreach (Account a in need) if (a.Avatar == null) { a.Avatar = Theme.DefaultAvatar(a.Name); a.AvatarFallback = true; }
            }
            catch { }
        }
        Repaint();
    }

    // game icons for the playtime lists, cached per place id and fetched in the background
    static Dictionary<long, Image> placeIcons = new Dictionary<long, Image>(); static HashSet<long> iconPending = new HashSet<long>(); static Dictionary<long, DateTime> iconFail = new Dictionary<long, DateTime>();
    static Image IconOf(long place)
    {
        if (place == 0) return null;
        lock (sync)
        {
            foreach (Game g in games) if (g.PlaceId == place && g.Icon != null) return g.Icon;
            Image im; if (placeIcons.TryGetValue(place, out im)) return im;
            DateTime ft; if (iconPending.Contains(place) || (iconFail.TryGetValue(place, out ft) && (DateTime.UtcNow - ft).TotalMinutes < 10)) return null;
            iconPending.Add(place);
        }
        ThreadPool.QueueUserWorkItem(delegate { FetchPlaceIcon(place); });
        return null;
    }
    static void FetchPlaceIcon(long place)
    {
        Image im = null;
        try
        {
            Dictionary<string, object> u = J(Get("https://apis.roblox.com/universes/v1/places/" + place + "/universe", null));
            string uid = Convert.ToString(u["universeId"]);
            Dictionary<string, object> th = J(Get("https://thumbnails.roblox.com/v1/games/icons?universeIds=" + uid + "&returnPolicy=PlaceHolder&size=256x256&format=Png&isCircular=false", null));
            object[] td = (object[])th["data"];
            if (td.Length > 0) { string url = ((Dictionary<string, object>)td[0])["imageUrl"] as string; if (!string.IsNullOrEmpty(url)) im = LoadImage(url); }
        }
        catch { }
        lock (sync) { iconPending.Remove(place); if (im != null) placeIcons[place] = im; else iconFail[place] = DateTime.UtcNow; }
        RunUi(delegate { if (playView != null) playView.Invalidate(); });
    }

    static void FetchGameInfo() { foreach (Game g in Games()) FetchOneGame(g); }

    static void FetchOneGame(Game g)
    {
        try
        {
            Dictionary<string, object> u = J(Get("https://apis.roblox.com/universes/v1/places/" + g.PlaceId + "/universe", null));
            string uid = Convert.ToString(u["universeId"]);
            Dictionary<string, object> info = J(Get("https://games.roblox.com/v1/games?universeIds=" + uid, null));
            object[] data = (object[])info["data"];
            if (data.Length > 0) g.Name = (string)((Dictionary<string, object>)data[0])["name"];
            Dictionary<string, object> th = J(Get("https://thumbnails.roblox.com/v1/games/icons?universeIds=" + uid + "&returnPolicy=PlaceHolder&size=256x256&format=Png&isCircular=false", null));
            object[] td = (object[])th["data"];
            if (td.Length > 0) { string url = ((Dictionary<string, object>)td[0])["imageUrl"] as string; if (url != null) g.Icon = LoadImage(url); }
            SaveGames();
        }
        catch { }
        Repaint();
    }

    static void PresenceLoop()
    {
        int loops = 0;
        while (true)
        {
            bool rate = false;
            foreach (Account a in Accts())
            {
                if (a.Id == 0 || a.Expired) continue;
                try
                {
                    Dictionary<string, object> d = J(PostJson("https://presence.roblox.com/v1/presence/users", "{\"userIds\":[" + a.Id + "]}", a.Cookie));
                    object[] arr = (object[])d["userPresences"];
                    if (arr.Length == 0) continue;
                    Dictionary<string, object> p = (Dictionary<string, object>)arr[0];
                    int type = Convert.ToInt32(p["userPresenceType"]), prev = a.PType;
                    // presence lags a few seconds behind a Leave we did on purpose: still showing "in game" then is stale, not a rejoin
                    if (type == 2 && a.LeftAt > a.LaunchedAt && (DateTime.UtcNow - a.LeftAt).TotalSeconds < 120) type = 0;
                    a.LastOk = DateTime.UtcNow; a.AuthFails = 0; a.NetFails = 0;
                    DateTime lo; if (p.ContainsKey("lastOnline") && p["lastOnline"] is string && DateTime.TryParse((string)p["lastOnline"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out lo)) a.LastOnline = lo.ToLocalTime();
                    if (type == 2)
                    {
                        string key = (p.ContainsKey("gameId") ? Convert.ToString(p["gameId"]) : "") + "|" + (p.ContainsKey("placeId") ? Convert.ToString(p["placeId"]) : "");
                        string oldKey = a.GameKey;
                        if (prev != 2 || a.GameKey != key) { a.GameKey = key; a.Since = DateTime.UtcNow; }
                        a.GameName = p.ContainsKey("lastLocation") ? p["lastLocation"] as string : null;
                        if (p.ContainsKey("placeId") && p["placeId"] != null) a.PlaceId = Convert.ToInt64(p["placeId"]);
                        a.RootPlaceId = p.ContainsKey("rootPlaceId") && p["rootPlaceId"] != null ? Convert.ToInt64(p["rootPlaceId"]) : 0;
                        if (a.LastGame == null && a.PlaceId != 0) a.LastGame = new Game { PlaceId = a.PlaceId, Name = a.GameName ?? "" };
                        if (S.AutoAddGames && (prev != 2 || a.GameKey != oldKey)) { long ap = a.RootPlaceId != 0 ? a.RootPlaceId : a.PlaceId; string an = a.GameName; RunUi(delegate { AddCurrentGame(ap, an, true); }); }
                        if (S.CodeCheck && (prev != 2 || a.GameKey != oldKey)) CodesOnJoin(a);
                        if (prev != 2)
                        {
                            a.Disconnected = false;
                            if (prev != -1 || (DateTime.UtcNow - a.LaunchedAt).TotalMinutes < 5)
                                Notify(3, a, "Joined a game", "joined " + (a.GameName ?? "a game"), ToolTipIcon.Info);
                        }
                    }
                    else if (prev == 2 && DateTime.UtcNow > suppressUntil)
                    {
                        bool crashed = (DateTime.UtcNow - lastClientLoss).TotalSeconds < 90;
                        a.Disconnected = true;
                        a.DisconnectMsg = crashed ? "Roblox client closed or crashed" : "Disconnected from the game";
                        Notify(crashed ? 4 : 1, a, crashed ? "Roblox client crashed" : "Account disconnected", "left the game (" + (crashed ? "client closed" : "disconnected") + "). Click to relaunch.", ToolTipIcon.Warning);
                    }
                    a.PType = type;
                    TrackPlay(a, type);
                }
                catch (Exception e)
                {
                    // only a real 401 (twice in a row) means the cookie is dead; network trouble just keeps the last good state
                    if (Classify(e) == Fail.Auth) { if (++a.AuthFails >= 2) SetExpired(a); }
                    else
                    {
                        a.NetFails++;
                        WebException we = e as WebException; HttpWebResponse hr = we != null ? we.Response as HttpWebResponse : null;
                        if (hr != null && (int)hr.StatusCode == 429) rate = true;
                    }
                }
            }
            Repaint();
            if (playDirty && (DateTime.UtcNow - lastPlaySave).TotalSeconds > 60) SavePlays();
            pollNow.WaitOne(rate ? 30000 : 8000);
            // retry avatars / ids that failed the first time
            if (++loops % 8 == 0 && Accts().Exists(delegate(Account x) { return !x.Expired && (x.Avatar == null || x.AvatarFallback || x.Id == 0); })) FetchInfo();
        }
    }

    // counts Roblox clients, notices vanished ones, keeps trying to take the locks
    static void MonitorLoop()
    {
        HashSet<int> prev = new HashSet<int>();
        while (true)
        {
            HashSet<int> cur = ClientPids();
            foreach (int id in prev) if (!cur.Contains(id) && DateTime.UtcNow > suppressUntil) lastClientLoss = DateTime.UtcNow;
            if (cur.Count != clients) { clients = cur.Count; RunUi(UpdateStats); }
            if (!Held) RunUi(delegate { TryAcquire(); UpdateLockUi(); });
            prev = cur;
            Thread.Sleep(2000);
        }
    }

    // =====================================================================  accounts
    static string LoginWindow()
    {
        string cookie = null;
        string tmpDir = Path.Combine(Path.GetTempPath(), "MultiRbx_login_" + Guid.NewGuid().ToString("N"));
        using (Form d = new Form { Text = "Log in to Roblox (window closes itself when done)", Width = 520, Height = 720, StartPosition = FormStartPosition.CenterScreen })
        {
            Microsoft.Web.WebView2.WinForms.WebView2 wv = new Microsoft.Web.WebView2.WinForms.WebView2 { Dock = DockStyle.Fill };
            wv.CreationProperties = new Microsoft.Web.WebView2.WinForms.CoreWebView2CreationProperties { UserDataFolder = tmpDir };
            d.Controls.Add(wv);
            System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer { Interval = 1000 };
            bool busy = false;
            poll.Tick += async delegate
            {
                if (busy || wv.CoreWebView2 == null) return;
                busy = true;
                try
                {
                    var cs = await wv.CoreWebView2.CookieManager.GetCookiesAsync("https://www.roblox.com");
                    foreach (var c in cs)
                        if (c.Name == ".ROBLOSECURITY" && c.Value.Length > 100) { cookie = c.Value; d.Close(); return; }
                }
                catch { }
                busy = false;
            };
            d.Shown += async delegate
            {
                try
                {
                    await wv.EnsureCoreWebView2Async(null);
                    wv.CoreWebView2.Navigate("https://www.roblox.com/login");
                    poll.Start();
                }
                catch (Exception e) { MessageBox.Show("WebView2 failed to start: " + Redact(e.Message)); d.Close(); }
            };
            d.ShowDialog();
            poll.Stop();
            wv.Dispose();
        }
        try { Directory.Delete(tmpDir, true); } catch { }
        return cookie;
    }

    static void AddCookieAccount(string cookie)
    {
        string name; long id; Fail f = GetUser(cookie, out name, out id);
        if (f == Fail.Auth) { Msg("That cookie is invalid or expired."); return; }
        if (f == Fail.Net) { Msg("Could not reach Roblox. Check your internet connection and try again."); return; }
        lock (sync) { accounts.RemoveAll(delegate(Account a) { return a.Name == name; }); accounts.Add(new Account { Name = name, Cookie = cookie, Id = id, LastOk = DateTime.UtcNow }); }
        Save(); ApplyAll(true); UpdateStats();
        Log(null, "Added account " + name, Theme.Green);
        new Thread(FetchInfo) { IsBackground = true }.Start();
    }

    static void AddAccount() { string lc = LoginWindow(); if (lc != null) AddCookieAccount(lc); }

    static Panel Field(out TextBox tb, int top, int width)
    {
        Panel box = new Panel { Left = 0, Top = top, Width = width, Height = 38, BackColor = Theme.Border, Padding = new Padding(1) };
        Panel inner = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card, Padding = new Padding(12, 9, 12, 0) };
        tb = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.F(10f, false) };
        inner.Controls.Add(tb); box.Controls.Add(inner);
        return box;
    }
    static Label Cap(string text, int x, int y) { return new Label { Text = text, Font = Theme.F85b, ForeColor = Theme.Muted, AutoSize = true, Left = x, Top = y }; }
    static Form Dlg(string title, int w, int h)
    {
        Form d = new Form { Text = title, ClientSize = new Size(w, h), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, BackColor = Theme.Bg, ForeColor = Theme.Text, Font = Theme.F(9.5f, false) };
        d.HandleCreated += delegate { int on = 1; DwmSetWindowAttribute(d.Handle, 20, ref on, 4); };
        return d;
    }

    static void AddAccountPaste()
    {
        using (Form d = Dlg("Paste cookie", 500, 210))
        {
            Label t = new Label { Left = 24, Top = 18, Width = 452, Height = 48, ForeColor = Theme.Muted, Text = "Paste the .ROBLOSECURITY cookie of an account you own. It is stored encrypted for your Windows user only. Never share it." };
            TextBox tb; Panel f = Field(out tb, 76, 452); f.Left = 24; tb.UseSystemPasswordChar = true;
            FlatBtn ok = new FlatBtn("Add", true) { Left = 366, Top = 140, Width = 110 };
            FlatBtn cancel = new FlatBtn("Cancel", false) { Left = 246, Top = 140, Width = 110 };
            ok.Click += delegate { d.DialogResult = DialogResult.OK; }; cancel.Click += delegate { d.DialogResult = DialogResult.Cancel; };
            d.Controls.AddRange(new Control[] { t, f, ok, cancel });
            bool go = d.ShowDialog(form) == DialogResult.OK;
            string cookie = go ? CleanCookie(tb.Text) : null;
            tb.Text = "";   // don't leave the cookie in the textbox
            if (cookie != null) AddCookieAccount(cookie);
        }
    }

    static void RemoveChecked()
    {
        List<Account> sel = Accts().FindAll(delegate(Account a) { return a.Checked && Match(a); });
        if (sel.Count == 0) { ToastShow("Nothing selected", "Tick the accounts you want to remove first.", Theme.Muted); return; }
        if (MessageBox.Show(form, "Remove " + sel.Count + " account(s) from MultiRbx?\n\nA backup is saved first.", "MultiRbx", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        BackupNow(true);
        lock (sync) foreach (Account a in sel) accounts.Remove(a);
        Save(); ApplyAll(true); UpdateStats();
    }

    // per-account game assignment + row actions
    static string CleanGameTitle(string t) { return Regex.Replace(t ?? "", @"^\s*(\[[^\]]*\]\s*)+", "").Trim(); }
    // adds a game by place id (UI thread); a place already saved, with or without a private-server code, is skipped
    static void AddCurrentGame(long place, string rawName, bool auto)
    {
        if (place == 0) return;
        Game g = new Game { PlaceId = place, Code = "" };
        lock (sync) { if (games.Exists(delegate(Game x) { return x.PlaceId == place; })) return; games.Add(g); }
        SaveGames(); RefreshGames();
        new Thread(delegate() { FetchOneGame(g); }) { IsBackground = true }.Start();
        ToastShow(auto ? "Game auto-added" : "Game added", (string.IsNullOrEmpty(rawName) ? "Place " + place : CleanGameTitle(rawName)) + " is now in your Games tab.", Theme.Green);
    }
    public static void ShowGameMenu(AccountRow row)
    {
        ContextMenuStrip m = new ContextMenuStrip { ImageScalingSize = new Size(20, 20) };
        // one-click add: the account is in a game right now and it is not in the Games tab yet
        long curPlace = row.Acc.RootPlaceId != 0 ? row.Acc.RootPlaceId : row.Acc.PlaceId;
        if (row.Acc.PType == 2 && curPlace != 0)
        {
            bool have = Games().Exists(delegate(Game x) { return x.PlaceId == curPlace; });
            string gn = string.IsNullOrEmpty(row.Acc.GameName) ? "Place " + curPlace : CleanGameTitle(row.Acc.GameName);
            ToolStripMenuItem addCur = new ToolStripMenuItem(have ? "Already in your Games: " + gn : "Add current game: " + gn) { Enabled = !have, ForeColor = Theme.Text };
            long cp = curPlace; string gname = row.Acc.GameName;
            addCur.Click += delegate { AddCurrentGame(cp, gname, false); };
            m.Items.Add(addCur); m.Items.Add(new ToolStripSeparator());
        }
        ToolStripMenuItem def = new ToolStripMenuItem("Default game (the selected one)") { Checked = string.IsNullOrEmpty(row.Acc.AssignedKey), ForeColor = Theme.Text };
        def.Click += delegate { Assign(row.Acc, null); };
        m.Items.Add(def);
        List<Game> gs = Games();
        if (gs.Count > 0) m.Items.Add(new ToolStripSeparator());
        foreach (Game g in gs)
        {
            Game gg = g;
            ToolStripMenuItem it = new ToolStripMenuItem(g.Title) { Checked = row.Acc.AssignedKey == g.Key, ForeColor = Theme.Text };
            if (g.Icon != null) it.Image = new Bitmap(g.Icon, 20, 20);
            it.Click += delegate { Assign(row.Acc, gg); };
            m.Items.Add(it);
        }
        if (row.Acc.Disconnected)
        {
            m.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem dis = new ToolStripMenuItem("Dismiss alert") { ForeColor = Theme.Text };
            dis.Click += delegate { row.Acc.Disconnected = false; Repaint(); };
            m.Items.Add(dis);
        }
        m.Show(row, row.MenuPoint);
    }

    static void Assign(Account a, Game g) { a.AssignedKey = g == null ? "" : g.Key; Save(); ApplyAll(true); RefreshGames(); }

    public static void OnRowLaunch(AccountRow row)
    {
        if (Games().Count == 0 && ResolveAssigned(row.Acc) == null && !(row.Acc.Disconnected && row.Acc.LastGame != null)) { ToastShow("Add a game first", "Go to the Games tab and add one to launch into.", Theme.Amber); return; }
        LaunchAccounts(new List<Account> { row.Acc }, row.Acc.Disconnected);
    }

    // =====================================================================  games
    static void ParseGameInput(string s, out long placeId, out string code)
    {
        placeId = 0; code = "";
        int i = s.IndexOf("privateServerLinkCode=");
        if (i >= 0) code = s.Substring(i + 22).Split('&', '#')[0];
        int g = s.IndexOf("/games/");
        string digits = g >= 0 ? s.Substring(g + 7) : s.Trim();
        StringBuilder sb = new StringBuilder();
        foreach (char c in digits) { if (char.IsDigit(c)) sb.Append(c); else break; }
        if (sb.Length > 0) long.TryParse(sb.ToString(), out placeId);
    }

    static string ShareCode(string s)
    {
        if (s.IndexOf("share?code=") < 0 || s.IndexOf("type=Server", StringComparison.OrdinalIgnoreCase) < 0) return null;
        string c = s.Substring(s.IndexOf("share?code=") + 11).Split('&', '#')[0].Trim();
        return c.Length > 0 ? c : null;
    }

    static bool ResolveShare(string share, out long placeId, out string linkCode, out string err)
    {
        placeId = 0; linkCode = ""; err = "Add an account first (needed to look up the link).";
        foreach (Account a in Accts())
        {
            if (a.Expired) continue;
            try
            {
                string resp = PostJson("https://apis.roblox.com/sharelinks/v1/resolve-link", "{\"linkId\":\"" + share.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",\"linkType\":\"Server\"}", a.Cookie);
                Dictionary<string, object> d = J(resp);
                if (d.ContainsKey("privateServerInviteData") && d["privateServerInviteData"] != null)
                {
                    Dictionary<string, object> p = (Dictionary<string, object>)d["privateServerInviteData"];
                    placeId = Convert.ToInt64(p["placeId"]); linkCode = Convert.ToString(p["linkCode"]);
                    if (placeId != 0 && linkCode.Length > 0) return true;
                }
                err = "Roblox said: " + resp; return false;
            }
            catch (WebException we) { err = Redact(we.Message); try { if (we.Response != null) err += "\n" + Redact(Body(we.Response)); } catch { } }
            catch (Exception e) { err = Redact(e.Message); }
        }
        return false;
    }

    static void AddGame()
    {
        using (Form d = Dlg("Add game", 520, 370))
        {
            TextBox t1, t2, t3;
            Label c1 = Cap("GAME LINK OR PLACE ID", 24, 20); Panel f1 = Field(out t1, 42, 472); f1.Left = 24;
            Label c2 = Cap("PRIVATE SERVER LINK  (optional - also accepts roblox.com/share links)", 24, 96); Panel f2 = Field(out t2, 118, 472); f2.Left = 24;
            Label c3 = Cap("LABEL  (optional, e.g. \"My VIP server\")", 24, 172); Panel f3 = Field(out t3, 194, 472); f3.Left = 24;
            FlatBtn ok = new FlatBtn("Add game", true) { Left = 376, Top = 290, Width = 120 };
            FlatBtn cancel = new FlatBtn("Cancel", false) { Left = 256, Top = 290, Width = 110 };
            ok.Click += delegate { d.DialogResult = DialogResult.OK; }; cancel.Click += delegate { d.DialogResult = DialogResult.Cancel; };
            d.Controls.AddRange(new Control[] { c1, f1, c2, f2, c3, f3, ok, cancel });
            if (d.ShowDialog(form) != DialogResult.OK) return;
            long pid, pid2; string code, code2;
            ParseGameInput(t1.Text, out pid, out code);
            if (t2.Text.Trim().Length > 0) { ParseGameInput(t2.Text, out pid2, out code2); if (code2.Length > 0) code = code2; if (pid == 0) pid = pid2; }
            if (pid == 0 || code.Length == 0)
            {
                string share = ShareCode(t1.Text); if (share == null) share = ShareCode(t2.Text);
                if (share != null)
                {
                    long rp; string rc, err;
                    if (!ResolveShare(share, out rp, out rc, out err)) { Msg("Could not resolve that share link.\n" + err); return; }
                    pid = rp; code = rc;
                }
            }
            if (pid == 0) { Msg("Could not find a Place ID. Paste a roblox.com/games/... link or the number."); return; }
            Game g = new Game { PlaceId = pid, Code = code, Label = t3.Text.Trim().Replace("\t", " ") };
            lock (sync) { games.Add(g); selectedGame = games.Count - 1; }
            SaveGames(); RefreshGames();
            new Thread(delegate() { FetchOneGame(g); }) { IsBackground = true }.Start();
        }
    }

    static void RemoveGame()
    {
        List<Game> gs = Games(); if (gs.Count == 0) return;
        Game g = gs[Math.Min(selectedGame, gs.Count - 1)];
        if (MessageBox.Show(form, "Remove \"" + g.Title + "\" from your games?\n\nA backup is saved first.", "MultiRbx", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        BackupNow(true);
        lock (sync) { games.Remove(g); selectedGame = 0; }
        SaveGames(); RefreshGames(); ApplyAll(true);
    }

    static void AssignToSelected()
    {
        List<Game> gs = Games(); if (gs.Count == 0) return;
        Game g = gs[Math.Min(selectedGame, gs.Count - 1)];
        List<Account> sel = Accts().FindAll(delegate(Account a) { return a.Checked; });
        if (sel.Count == 0) { ToastShow("No accounts selected", "Tick accounts on the Accounts tab first.", Theme.Amber); return; }
        foreach (Account a in sel) a.AssignedKey = g.Key;
        Save(); RefreshGames(); ApplyAll(true);
        ToastShow("Game assigned", sel.Count + " account(s) will launch into " + g.Title + ".", Theme.Green);
    }

    static void RefreshGames()
    {
        RunUi(delegate
        {
            List<Game> gs = Games(); List<Account> all = Accts();
            glist.SuspendLayout(); glist.Controls.Clear(); gameRows.Clear();
            if (selectedGame >= gs.Count || selectedGame < 0) selectedGame = 0;
            for (int i = 0; i < gs.Count; i++)
            {
                Game g = gs[i];
                GameRow r = new GameRow(g) { Selected = i == selectedGame, Assigned = all.FindAll(delegate(Account a) { return a.AssignedKey == g.Key; }).Count };
                int idx = i;
                r.Click += delegate { selectedGame = idx; foreach (GameRow x in gameRows) { x.Selected = x == r; x.Invalidate(); } SaveGames(); };
                gameRows.Add(r); glist.Controls.Add(r);
            }
            int w = glist.ClientSize.Width - 2; foreach (GameRow r in gameRows) r.Width = w; Native.NoHScroll(glist);
            glist.ResumeLayout();
            gempty.Visible = gs.Count == 0; glist.Visible = gs.Count > 0;
        });
    }

    // =====================================================================  window manager
    static void ArrangeWindows()
    {
        // find each client's real top-level window (Process.MainWindowHandle is often 0 for Roblox)
        Dictionary<uint, DateTime> pids = new Dictionary<uint, DateTime>();
        foreach (Process p in Process.GetProcessesByName("RobloxPlayerBeta"))
        {
            try { pids[(uint)p.Id] = p.StartTime; } catch { pids[(uint)p.Id] = DateTime.MinValue; }
        }
        List<KeyValuePair<IntPtr, DateTime>> found = new List<KeyValuePair<IntPtr, DateTime>>();
        EnumWindows(delegate(IntPtr wnd, IntPtr l)
        {
            uint pid; GetWindowThreadProcessId(wnd, out pid);
            DateTime st; RECT rc;
            if (pids.TryGetValue(pid, out st) && IsWindowVisible(wnd) && GetWindowRect(wnd, out rc) && rc.R - rc.L > 200 && rc.B - rc.T > 150)
                found.Add(new KeyValuePair<IntPtr, DateTime>(wnd, st));
            return true;
        }, IntPtr.Zero);
        if (found.Count == 0) { SetStatus("No Roblox windows to arrange."); return; }
        found.Sort(delegate(KeyValuePair<IntPtr, DateTime> a, KeyValuePair<IntPtr, DateTime> b) { return a.Value.CompareTo(b.Value); });

        Screen scr = S.Monitor == 0 ? Screen.FromControl(form) : S.Monitor == 1 ? Screen.PrimaryScreen : Screen.AllScreens[Math.Min(S.Monitor - 2, Screen.AllScreens.Length - 1)];
        Rectangle wa = scr.WorkingArea;
        int n = found.Count;
        int cols = S.Layout == 1 ? n : S.Layout == 2 ? 1 : (int)Math.Ceiling(Math.Sqrt(n));
        int rws = (int)Math.Ceiling(n / (double)cols);
        int gap = S.Gap, w = wa.Width / cols, h = wa.Height / rws;
        for (int i = 0; i < n; i++)
        {
            IntPtr hw = found[i].Key;
            ShowWindow(hw, 9); // restore if maximized
            int x = wa.X + (i % cols) * w + gap / 2, y = wa.Y + (i / cols) * h + gap / 2, cw = w - gap, ch = h - gap;
            // Windows adds an invisible ~8px resize border around each window; measure it and grow the rect so the VISIBLE edges touch
            SetWindowPos(hw, IntPtr.Zero, x, y, cw, ch, 0x0004 | 0x0040);
            RECT outer, vis;
            if (GetWindowRect(hw, out outer) && DwmGetWindowAttribute(hw, 9, out vis, 16) == 0)
            {
                int bl = vis.L - outer.L, bt = vis.T - outer.T, br = outer.R - vis.R, bb = outer.B - vis.B;
                SetWindowPos(hw, IntPtr.Zero, x - bl, y - bt, cw + bl + br, ch + bt + bb, 0x0004 | 0x0040);
            }
        }
        Log(null, "Arranged " + n + " Roblox window(s)", Theme.Green);
        SetStatus("Arranged " + n + " Roblox window(s).");
    }

    // =====================================================================  close all
    static void KillRoblox(bool ask)
    {
        List<Process> ps = new List<Process>(Process.GetProcessesByName("RobloxPlayerBeta"));
        if (ps.Count == 0) { SetStatus("No Roblox clients are running."); return; }
        if (ask && MessageBox.Show(form, "Close " + ps.Count + " Roblox window(s)? Unsaved progress in those games is lost.", "MultiRbx", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        suppressUntil = DateTime.UtcNow.AddSeconds(90); // our own kill is not a crash
        foreach (Process p in ps) { try { p.Kill(); } catch { } }
        foreach (Process p in Process.GetProcessesByName("RobloxCrashHandler")) { try { p.Kill(); } catch { } }
        foreach (Account a in Accts()) { a.PType = 0; a.LaunchedAt = DateTime.MinValue; a.Disconnected = false; a.State = null; a.Pid = 0; }
        lock (pidLock) claimed.Clear();
        Log(null, "Closed " + ps.Count + " Roblox client(s)", Theme.Muted);
        UpdateStats(); ApplyAll(false); InvalidateRows();
        SetStatus("Closed " + ps.Count + " Roblox client(s).");
    }

    // =====================================================================  launching
    static void LaunchChecked()
    {
        List<Account> todo = Accts().FindAll(delegate(Account a) { return a.Checked && Match(a); });
        if (todo.Count == 0) { ToastShow("Nothing selected", "Tick at least one account first.", Theme.Amber); return; }
        bool needDefault = todo.Exists(delegate(Account a) { return ResolveAssigned(a) == null; });
        if (needDefault && Games().Count == 0) { ToastShow("Add a game first", "Add a game on the Games tab (or assign one to each account).", Theme.Amber); return; }
        LaunchAccounts(todo, false);
    }

    // relaunch = true: go back to the game each account was last in
    // every account goes to the same game (and server, when target.JobId is set)
    // prep runs on the launch worker once the launch is certain to start (e.g. closing the old clients), never before
    public static bool LaunchAccountsTo(List<Account> todo, Game target, Action prep) { return LaunchAccounts(todo, false, target, prep); }

    static void LaunchAccounts(List<Account> todo, bool relaunch) { LaunchAccounts(todo, relaunch, null, null); }

    static bool LaunchAccounts(List<Account> todo, bool relaunch, Game forced, Action prep)
    {
        if (!EnsureLocks()) return false;   // launching without our locks would make Roblox close the other clients
        if (Interlocked.CompareExchange(ref launchBusy, 1, 0) != 0) { ToastShow("Busy", "A launch is already running.", Theme.Amber); return false; }
        List<Game> gs = Games();
        Game dflt = gs.Count > 0 ? gs[Math.Min(selectedGame, gs.Count - 1)] : null;
        foreach (Account a in todo) { SetAcctState(a, "Queued", Theme.Muted); a.Disconnected = false; }
        new Thread(delegate()
        {
            try { if (prep != null) prep(); RunLaunch(todo, relaunch, dflt, forced); }
            catch (Exception e) { ToastShow("Launch error", Redact(e.Message), Theme.Red); }
            finally { Interlocked.Exchange(ref launchBusy, 0); }
        }) { IsBackground = true }.Start();
        return true;
    }

    static void RunLaunch(List<Account> todo, bool relaunch, Game dflt, Game forced)
    {
        int delayMs = S.LaunchDelay * 1000; bool seq = S.Mode == 1;
        List<Thread> workers = new List<Thread>(); int ok = 0, bad = 0, total = todo.Count;
        for (int i = 0; i < todo.Count; i++)
        {
            Account a = todo[i];
            Game game = forced ?? (relaunch && a.LastGame != null ? a.LastGame : (ResolveAssigned(a) ?? dflt));
            if (game == null) { SetAcctState(a, "No game", Theme.Red); bad++; continue; }
            Thread t = new Thread(delegate() { if (LaunchOne(a, game, false)) Interlocked.Increment(ref ok); else Interlocked.Increment(ref bad); }) { IsBackground = true };
            t.Start(); workers.Add(t);
            if (seq) t.Join();
            if (i < todo.Count - 1 && delayMs > 0) Thread.Sleep(delayMs);
        }
        foreach (Thread t in workers) t.Join();
        if (total > 1) ToastShow("Launch finished", ok + " joined, " + bad + " not confirmed.", bad == 0 ? Theme.Green : Theme.Amber);
        if (S.AutoArrange && ok > 0) { Thread.Sleep(S.ArrangeDelay * 1000); RunUi(ArrangeWindows); }
    }

    static void SetAcctState(Account a, string s, Color c) { a.State = s; a.StateColor = c; Repaint(); }

    // Start one account and verify it: client process appears, then presence shows it in a game.
    static bool LaunchOne(Account a, Game game, bool retried)
    {
        HashSet<int> before; lock (pidLock) { before = ClientPids(); }
        HashSet<int> running = new HashSet<int>(before);   // clients that must survive this launch
        SetAcctState(a, "Launching", Theme.Amber);
        try { Launch(a, game.PlaceId.ToString(), game.Code.Length > 0 ? game.Code : null, game.JobId); }
        catch (Exception e) { return LaunchFailed(a, game, retried, "could not start: " + Redact(e.Message)); }
        a.LaunchedAt = DateTime.UtcNow; a.PType = -1;
        // a later "relaunch" should return to the game, not to a server that may be gone
        a.LastGame = game.JobId.Length == 0 ? game : new Game { Label = game.Label, Name = game.Name, Code = game.Code, PlaceId = game.PlaceId, Icon = game.Icon };

        // 1. wait for a new Roblox client process
        SetAcctState(a, "Starting", Theme.Amber);
        int pid = 0; DateTime end = DateTime.UtcNow.AddSeconds(45); bool warned = false;
        while (DateTime.UtcNow < end && pid == 0)
        {
            HashSet<int> cur = ClientPids();
            lock (pidLock) foreach (int p in cur) if (!before.Contains(p) && !claimed.Contains(p)) { claimed.Add(p); pid = p; a.Pid = p; try { using (Process pp = Process.GetProcessById(p)) a.PidStart = pp.StartTime; } catch { a.Pid = 0; } break; }
            if (pid == 0 && !warned && !Held) { }
            Thread.Sleep(400);
        }
        if (pid == 0) return LaunchFailed(a, game, retried, "Roblox did not start a client within 45 seconds");

        // 2. wait for the account to actually be in a game
        SetAcctState(a, "Joining", Theme.Amber);
        end = DateTime.UtcNow.AddSeconds(120); DateTime nextPoll = DateTime.UtcNow;
        while (DateTime.UtcNow < end)
        {
            if (a.PType == 2) { SetAcctState(a, null, Theme.Muted); return true; }
            HashSet<int> cur = ClientPids();
            if (!cur.Contains(pid)) return LaunchFailed(a, game, retried, "the client closed while joining");
            // an older client that vanished right after our launch = Roblox closed it (single-instance kick)
            foreach (int r in running) if (!cur.Contains(r) && !warned && DateTime.UtcNow > suppressUntil)
            { warned = true; Notify(4, a, "Another window closed", "A running Roblox window closed right after this launch. Multi-instance may not be holding.", ToolTipIcon.Warning); }
            if (DateTime.UtcNow >= nextPoll) { pollNow.Set(); nextPoll = DateTime.UtcNow.AddSeconds(4); }
            Thread.Sleep(500);
        }
        SetAcctState(a, null, Theme.Muted);
        Notify(2, a, "Join not confirmed", "started but did not show as in-game after 2 minutes.", ToolTipIcon.Warning);
        return false;
    }

    static bool LaunchFailed(Account a, Game game, bool retried, string why)
    {
        if (S.AutoRetry && !retried)
        {
            Log(a, "Launch problem (" + why + "), retrying once...", Theme.Amber);
            SetAcctState(a, "Retrying", Theme.Amber); Thread.Sleep(3000);
            return LaunchOne(a, game, true);
        }
        SetAcctState(a, "Failed", Theme.Red);
        Notify(2, a, "Launch failed", why, ToolTipIcon.Error);
        return false;
    }

    static string GetTicket(string cookie, string pid)
    {
        string csrf = "";
        for (int tries = 0; tries < 2; tries++)
        {
            HttpWebRequest r = Req("https://auth.roblox.com/v1/authentication-ticket", "POST", cookie);
            r.ContentType = "application/json"; r.ContentLength = 0;
            r.Referer = "https://www.roblox.com/games/" + pid;
            r.Headers["X-CSRF-TOKEN"] = csrf;
            try
            {
                using (WebResponse resp = r.GetResponse())
                {
                    string t = resp.Headers["rbx-authentication-ticket"];
                    if (!string.IsNullOrEmpty(t)) return t;
                }
            }
            catch (WebException we)
            {
                if (we.Response == null) throw new Exception("network error talking to Roblox");
                string c = we.Response.Headers["x-csrf-token"];
                HttpWebResponse hr = we.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.Unauthorized) throw new Exception("Roblox refused the login (cookie expired?)");
                if (string.IsNullOrEmpty(c) || tries == 1) throw new Exception("Roblox refused the launch ticket");
                csrf = c;
            }
        }
        throw new Exception("no launch ticket received");
    }

    static void Launch(Account a, string pid, string code, string jobId)
    {
        string ticket = GetTicket(a.Cookie, pid);
        if (string.IsNullOrEmpty(ticket) || ticket.IndexOfAny(new[] { '+', ' ', '\r', '\n', '\t' }) >= 0) throw new Exception("Roblox returned an unexpected launch ticket");   // '+' separates the launch fields
        long ts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
        Random rnd = new Random(); string tracker = rnd.Next(100000, 175000).ToString() + rnd.Next(10000, 99999);
        string url = OverlayLogic.LauncherUrl(pid, jobId, code, tracker);
        string uri = "roblox-player:1+launchmode:play+gameinfo:" + ticket + "+launchtime:" + ts
            + "+placelauncherurl:" + Uri.EscapeDataString(url) + "+browsertrackerid:" + tracker
            + "+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }
}

// In-game panel: press Home while Roblox is in front and your alts can join your main's server.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

partial class Program
{
    // the account alts follow: the one the user crowned, else the only account in a game (never a guess between several)
    public static Account MainAccount()
    {
        List<Account> all = PanelAccounts(); long[] ids = new long[all.Count]; int[] pt = new int[all.Count];
        for (int i = 0; i < all.Count; i++) { ids[i] = all[i].Id; pt[i] = all[i].PType; }
        int k = OverlayLogic.PickMain(S.MainId, ids, pt);
        return k < 0 ? null : all[k];
    }

    // true while this account is starting up, including a launch whose presence has not reported yet
    public static bool IsJoining(Account a)
    {
        if (a.State == "Joining" || a.State == "Launching" || a.State == "Starting" || a.State == "Queued") return true;
        return a.PType == -1 && (DateTime.UtcNow - a.LaunchedAt).TotalMinutes < 3;
    }
    // seconds the launch guard sees; an alt presence already reports in a game is past starting up, whatever LaunchedAt says
    static double SinceLaunch(Account a) { return a.PType == 2 ? double.MaxValue : (DateTime.UtcNow - a.LaunchedAt).TotalSeconds; }
    public static bool InFarm(Account a) { return OverlayLogic.InFarm(S.FarmOff, a.Id); }
    public static void SetFarm(Account a, bool on) { S.FarmOff = OverlayLogic.FarmSet(S.FarmOff, a.Id, on); SaveSettings(); }
    public static void SetMain(Account a) { S.MainId = S.MainId == a.Id ? 0 : a.Id; SaveSettings(); }

    // installs or removes the Home-key hook to match the setting
    static void OverlayApply()
    {
        if (S.Overlay) OverlayHook.Install(OverlayToggle); else OverlayHook.Uninstall();
        if (hudTick == null) { hudTick = new System.Windows.Forms.Timer { Interval = 1000 }; hudTick.Tick += delegate { TimerTick(); }; hudTick.Start(); }
        OLog("hook installed=" + OverlayHook.Installed + " key=" + S.OverlayKey);
    }

    public static void OverlayKey(int vk) { if (panel != null && panel.Visible) panel.HandleKey(vk); }

    // always-on, tiny log of what the panel did (only written when Home is pressed), so a problem in a real game can be diagnosed
    static readonly object diagLock = new object();
    public static void OverlayDiag(string m)
    {
        if (Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYTEST") == "1") return;
        try
        {
            string f = System.IO.Path.Combine(dir, "overlay.log");
            lock (diagLock)
            {
                if (System.IO.File.Exists(f) && new System.IO.FileInfo(f).Length > 60000) System.IO.File.Delete(f);
                System.IO.File.AppendAllText(f, DateTime.Now.ToString("HH:mm:ss.fff ") + m + Environment.NewLine);
            }
        }
        catch { }
    }

    public static void OverlayRun(Action a) { RunUi(a); }   // lets OverlayHook reach the private UI marshaller
    public static void OverlayLog(string m) { OLog(m); }
    static void OLog(string m) { if (Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYTEST") == "1") try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mrx_overlay.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + m + Environment.NewLine); } catch { } }

    static OverlayPanel panel; static List<Account> fakeAccts;   // fakeAccts: only set by the screenshot self-test

    static List<Account> PanelAccounts()
    {
        return fakeAccts != null ? fakeAccts : Accts().FindAll(delegate(Account a) { return !a.Expired; });
    }

    static OverlayPanel Panel()
    {
        if (panel != null && !panel.IsDisposed) return panel;
        panel = new OverlayPanel { Logo = logo, Accounts = PanelAccounts, Main = MainAccount };
        panel.OnPlay = delegate(Account a)
        {
            Account m = MainAccount();
            if (m != null && a.Id == m.Id) { panel.Say("That's your main", true); return; }
            OverlaySend(new List<Account> { a });
        };
        panel.OnJoinAll = delegate { OverlaySend(PanelAccounts().FindAll(InFarm)); };
        panel.OnCopyLink = OverlayCopyLink;
        panel.OnLeave = delegate(Account a) { OverlayLeave(new List<Account> { a }); };
        panel.OnLeaveAll = delegate { OverlayLeave(PanelAccounts().FindAll(InFarm)); };
        panel.OnManage = delegate { OverlayManage(0); };
        panel.CodesFor = OverlayCodes;
        panel.OnCopyCode = delegate(string c) { try { Clipboard.SetText(c); panel.Say("Copied " + c, false); } catch { panel.Say("Could not copy", true); } };
        panel.OnSettingChanged = delegate(bool save) { OverlayPrefs(save); };
        panel.OnTimerPlace = OverlayTimerPlace;
        return panel;
    }

    // codes for the game the main is in right now (the Codes tab of the main app has the full list)
    static CodesPage OverlayCodes(Account main)
    {
        CodesPage pg = new CodesPage();
        if (main == null) { pg.Note = "Set a main account (the crown) first."; return pg; }
        if (main.PType != 2) { pg.Note = main.Name + " isn't in a game."; return pg; }
        long place = main.RootPlaceId != 0 ? main.RootPlaceId : main.PlaceId; CodeGame g;
        pg.Game = main.GameName ?? "";
        lock (CodeBook.Sync)
        {
            if (!CodeBook.Games.TryGetValue(place, out g) || g.Items.Count == 0) { pg.Note = "No codes found for this game yet. Check the Codes tab."; return pg; }
            if (g.Name.Length > 0) pg.Game = g.Name;
            foreach (CodeItem c in g.Items)
            {
                string st = CodeBook.Status(g, c); if (st == "Expired") continue;
                pg.Rows.Add(new CodeRow { Code = c.Code, Tag = st, Reward = c.Reward, Used = CodeBook.IsUsed(main.Id, place, c.Code) });
            }
        }
        List<CodeRow> ord = new List<CodeRow>();   // working first, then unknown, used last; the list's own order inside each group
        for (int k = 0; k < 3; k++) foreach (CodeRow r in pg.Rows) if ((r.Used ? 2 : r.Tag == "Working" ? 0 : 1) == k) ord.Add(r);
        pg.Rows = ord;
        if (pg.Rows.Count == 0) pg.Note = "No working codes right now.";
        return pg;
    }

    static void OverlayPrefs(bool save)
    {
        if (panel != null) panel.ApplyOpacity();
        if (save) SaveSettings();
    }

    // ---- session timer window
    static OverlayTimer hud; static System.Windows.Forms.Timer hudTick; static int hudCorner = -1;   // hudCorner: a corner the player picked, kept when the window grows

    static List<TimerRow> TimerRows()
    {
        List<Account> all = PanelAccounts().FindAll(delegate(Account a) { return a.PType == 2; });
        Account m = MainAccount(); long[] ids = new long[all.Count]; for (int i = 0; i < ids.Length; i++) ids[i] = all[i].Id;
        List<TimerRow> rows = new List<TimerRow>();
        foreach (int i in OverlayLogic.MainFirst(m != null ? m.Id : 0, ids))
        {
            Account a = all[i]; bool isMain = m != null && a.Id == m.Id;
            if (!isMain && !S.TimerAlts) continue;
            double secs = a.Since == DateTime.MinValue ? 0 : (DateTime.UtcNow - a.Since).TotalSeconds;
            rows.Add(new TimerRow { Name = a.Name, Main = isMain, Clock = OverlayLogic.SessionClock(secs) });
        }
        return rows;
    }

    static Rectangle[] AllScreens() { Screen[] sc = Screen.AllScreens; Rectangle[] r = new Rectangle[sc.Length]; for (int i = 0; i < r.Length; i++) r[i] = sc[i].Bounds; return r; }

    static Point HudHome(Size sz)
    {
        if (hudCorner >= 0) { IntPtr rw = OverlayHook.RobloxWindow(); Screen sc = rw != IntPtr.Zero ? Screen.FromHandle(rw) : Screen.PrimaryScreen; return OverlayLogic.HudCorner(sc.WorkingArea, sz, hudCorner, 16); }
        Rectangle prim = Screen.PrimaryScreen.WorkingArea;
        return S.TimerSet ? OverlayLogic.HudPos(new Point(S.TimerX, S.TimerY), sz, AllScreens(), prim) : OverlayLogic.HudCorner(prim, sz, 1, 16);
    }

    static void TimerTick()
    {
        if (fakeAccts != null) return;   // the screenshot test never shows a real window
        try
        {
            bool open = panel != null && !panel.IsDisposed && panel.IsOpen; List<TimerRow> rows = S.TimerOn ? TimerRows() : new List<TimerRow>();
            bool show = rows.Count > 0 && (open || OverlayHook.RobloxWindow() != IntPtr.Zero);
            if (!show) { if (hud != null && hud.Visible) hud.Hide(); return; }
            if (hud == null || hud.IsDisposed)
            {
                hud = new OverlayTimer();
                hud.PositionChanged += delegate(Point p) { hudCorner = -1; S.TimerX = p.X; S.TimerY = p.Y; S.TimerSet = true; SaveSettings(); };
            }
            hud.Opacity = Math.Min(0.99, OverlayLogic.ClampAlpha(S.TimerAlpha) / 100.0);   // a layered window at exactly 1.0 never gets its alpha set and stays invisible
            hud.SetRows(rows); hud.Draggable = open;
            if (!hud.Visible) { hud.Location = HudHome(hud.Size); hud.Show(); }
            else if (!open) hud.Location = HudHome(hud.Size);   // follows a changed size / monitor; never fights a drag
            hud.Raise();
        }
        catch (Exception ex) { OverlayDiag("timer: " + ex); }
    }

    static void OverlayTimerPlace(int corner)
    {
        if (corner < 0) { S.TimerSet = false; hudCorner = -1; }
        else
        {
            hudCorner = corner; Point p = HudHome(hud != null ? hud.Size : new Size(214, 42)); S.TimerX = p.X; S.TimerY = p.Y; S.TimerSet = true;
        }
        SaveSettings(); TimerTick();
        if (hud != null && hud.Visible) hud.Location = HudHome(hud.Size);
    }

    static bool OverlayDry { get { return fakeAccts != null && Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYTEST") == "1"; } }

    // sends these accounts into the main's current server: alts already there are skipped, alts in another game are closed first
    static void OverlaySend(List<Account> who)
    {
        Account main = MainAccount();
        string why = OverlayLogic.SendBlock(main != null, main != null ? main.PType : 0, main != null ? OverlayLogic.ServerId(main.GameKey) : "", launchBusy != 0);
        if (why != null) { panel.Say(why, true); return; }
        List<Account> go = new List<Account>(), toClose = new List<Account>(); string note = null; int already = 0;
        foreach (Account a in who)
        {
            if (a.Id == main.Id || a.Expired) continue;
            double secs = SinceLaunch(a);
            bool together = OverlayLogic.Relation(a.PType, a.GameKey, main.GameKey, false) == Rel.YourServer;
            switch (OverlayLogic.SendAction(together, IsJoining(a), a.Pid, OverlayLogic.CanClose(a.Id, main.Id, a.Pid, main.Pid, secs), a.PType == 2))
            {
                case SendAct.Skip: already++; break;
                case SendAct.Blocked: note = a.Pid == 0 ? "Close " + a.Name + "'s Roblox window first" : a.Name + ": " + OverlayLogic.LeaveBlock(a.Id, main.Id, a.Pid, main.Pid, secs); break;
                case SendAct.CloseThenSend: toClose.Add(a); go.Add(a); break;   // a window of this account we launched is closed first, so Roblox never sees two sessions (error 276)
                default: go.Add(a); break;
            }
        }
        if (go.Count == 0) { panel.Say(note ?? (already > 0 ? "Everyone is already in your server" : "No alts to send. Tick some in the panel"), note != null); return; }
        Game g = new Game { PlaceId = main.PlaceId, JobId = OverlayLogic.ServerId(main.GameKey), Name = main.GameName ?? "" };
        foreach (Account a in go) OLog("send " + a.Name + " -> place " + g.PlaceId + " job " + g.JobId + (a.PType == 2 ? " (closing pid " + a.Pid + ")" : ""));
        // the old clients are closed on the launch worker after the launch is certain to start, so a refused launch loses nothing
        if (!OverlayDry && !LaunchAccountsTo(go, g, delegate { foreach (Account c in toClose) CloseClient(c); })) { panel.Say("Could not start the launch", true); return; }
        panel.Say(go.Count + (go.Count == 1 ? " alt joining" : " alts joining") + (note != null ? " · " + note : ""), false);
        panel.AfterAction();
    }

    // closes the Roblox windows MultiRbx launched for these alts; the work runs off the UI thread (each close can wait up to 3 s)
    static void OverlayLeave(List<Account> who)
    {
        Account main = MainAccount(); long mid = main != null ? main.Id : 0; int mpid = main != null ? main.Pid : 0;
        List<Account> go = new List<Account>(); string note = null;
        foreach (Account a in who)
        {
            if (a.Id == mid || a.Expired || (a.Pid == 0 && a.PType != 2)) continue;   // nothing to leave
            string why = OverlayLogic.LeaveBlock(a.Id, mid, a.Pid, mpid, SinceLaunch(a));
            if (why != null) note = a.Name + ": " + why; else go.Add(a);
        }
        if (go.Count == 0) { panel.Say(note ?? "No alts are in a game", note != null); return; }
        foreach (Account a in go) OLog("leave " + a.Name + " (closing pid " + a.Pid + ")");
        if (OverlayDry) { panel.Say(go.Count + " leaving", false); return; }
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            foreach (Account a in go) { CloseClient(a); a.LeftAt = DateTime.UtcNow; a.PType = 0; a.GameKey = ""; a.State = null; }
            RunUi(delegate { panel.Say(go.Count + (go.Count == 1 ? " alt left" : " alts left") + (note != null ? " · " + note : ""), false); Repaint(); });
        });
    }

    static void OverlayCopyLink()
    {
        Account main = MainAccount();
        string why = OverlayLogic.SendBlock(main != null, main != null ? main.PType : 0, main != null ? OverlayLogic.ServerId(main.GameKey) : "", false);
        if (why != null) { panel.Say(why, true); return; }
        try { Clipboard.SetText(OverlayLogic.ShareLink(main.PlaceId.ToString(), OverlayLogic.ServerId(main.GameKey))); panel.Say("Link copied", false); }
        catch { panel.Say("Could not copy the link", true); }
    }

    // brings the main window forward (optionally on a page) and closes the panel
    static void OverlayManage(int page)
    {
        panel.Dismiss(); form.Show(); if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal; form.Activate();
    }

    static void OverlayToggle()
    {
        OverlayPanel p = Panel();
        OverlayDiag("toggle: open=" + p.IsOpen + " pinned=" + p.Pinned);
        if (p.IsOpen) { if (!p.Pinned) p.Dismiss(); return; }   // a pinned panel ignores Home
        try { p.Open(OverlayHook.RobloxWindow()); }
        catch (Exception e) { OverlayDiag("open failed: " + e); return; }
        System.Windows.Forms.Timer chk = new System.Windows.Forms.Timer { Interval = 700 };   // what is on screen a moment later?
        chk.Tick += delegate { chk.Stop(); chk.Dispose(); OverlayDiag("after: panelVisible=" + p.Visible + " robloxFront=" + (OverlayHook.RobloxWindow() != IntPtr.Zero)); };
        chk.Start();
    }

    // MULTIRBX_OVERLAYTEST=1 + MULTIRBX_OVERLAYFAKE=<n>: draws the panel off-screen with n fake accounts and saves a PNG
    static void OverlaySelfTest()
    {
        int n; if (Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYTEST") != "1" || !int.TryParse(Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYFAKE") ?? "", out n) || n <= 0) return;
        fakeAccts = new List<Account>(); int[] pt = { 2, 2, 1, 0, 2, 0, 1, 2, 0, 1 };
        for (int i = 0; i < n; i++)
        {
            int t = pt[i % pt.Length];
            fakeAccts.Add(new Account { Id = 1000 + i, Name = i == 0 ? "thereal_buzzeebee" : "Alt" + i, PType = t, GameKey = t == 2 ? (i == 4 ? "other|9" : "jobA|1") : "", PlaceId = 1, GameName = "Test", Since = t == 2 ? DateTime.UtcNow.AddMinutes(-(7 + i * 41)) : DateTime.MinValue });
        }
        panel = null;   // main = first fake account in a game unless a case below crowns it
        string cs = Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYCASE") ?? "", act = Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYACT") ?? "";
        S.MainId = cs == "nomain" || cs == "single" ? 0 : 1000;   // the first fake account is the crowned main; settings are never saved in this mode
        if (cs == "single") foreach (Account fa in fakeAccts) if (fa.Id != 1000) { fa.PType = 0; fa.GameKey = ""; }
        if (cs == "mainoff") { fakeAccts[0].PType = 1; fakeAccts[0].GameKey = ""; }
        if (cs == "private") fakeAccts[0].GameKey = "|1";
        if (cs == "pid" && n > 4) fakeAccts[4].Pid = 4242;
        if (cs == "busy") launchBusy = 1;
        if (cs == "codes")   // fake code data, in memory only
        {
            CodeGame cg = new CodeGame { Place = 1, Name = "Test Simulator", Sites = 3 };
            string[] cc = { "WELCOME", "UPDATE5", "FREEGEMS", "THANKS10", "SPRING", "OLDONE", "LUCKY777", "BOOST" };
            for (int i = 0; i < cc.Length; i++) cg.Items.Add(new CodeItem { Code = cc[i], Reward = i % 2 == 0 ? "500 Gems" : "2x Luck 15m", Active = i == 3 ? 1 : 3, Expired = i == 5 ? 3 : 0 });
            lock (CodeBook.Sync) CodeBook.Games[1] = cg;
            fakeAccts[0].GameName = "Test Simulator";
        }
        OverlayPanel p = Panel(); p.ForceAt = new Point(-20000, 0); p.Open(IntPtr.Zero);
        if (cs == "codes") p.Mode = PanelMode.Codes; else if (cs == "settings") p.Mode = PanelMode.Settings;
        if (act == "leaveall") p.OnLeaveAll(); else if (act.StartsWith("leave")) p.OnLeave(fakeAccts[int.Parse(act.Substring(5))]);
        else if (act == "pin") { p.Pinned = true; OLog("pinned=" + p.Pinned + " hookPinned=" + OverlayHook.PanelPinned); }
        else if (act == "joinall") p.OnJoinAll(); else if (act == "copy") p.OnCopyLink(); else if (act.StartsWith("play")) p.OnPlay(fakeAccts[int.Parse(act.Substring(4))]);
        System.Windows.Forms.Timer t2 = new System.Windows.Forms.Timer { Interval = 1200 };
        t2.Tick += delegate
        {
            t2.Stop(); Bitmap bmp = new Bitmap(p.Width, p.Height); p.DrawToBitmap(bmp, new Rectangle(0, 0, p.Width, p.Height));
            bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mrx_overlay.png")); OLog("saved png " + p.Width + "x" + p.Height);
            S.MainId = 0; launchBusy = 0;   // test values must never outlive the test
            if (Environment.GetEnvironmentVariable("MULTIRBX_OVERLAYFAKE_EXIT") != "0") Environment.Exit(0);
        };
        t2.Start();
        if (cs == "timer")
        {
            OverlayTimer ht = new OverlayTimer(); ht.SetRows(TimerRows()); ht.CreateControl(); Bitmap tb = new Bitmap(ht.Width, ht.Height); ht.DrawToBitmap(tb, new Rectangle(0, 0, ht.Width, ht.Height));
            tb.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "mrx_timer.png")); OLog("saved timer png " + ht.Size);
        }
    }
}

// A low-level keyboard hook (our own process only, nothing is injected into Roblox). Swallows the panel key only when
// Roblox is in front and no modifier is held; every other key press goes through untouched. It cannot see whether
// Roblox chat has focus, so a bare Home while typing in chat also opens the panel.
static class OverlayHook
{
    delegate IntPtr Proc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, Proc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);

    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    static IntPtr hook = IntPtr.Zero; static Proc keep; static Action onKey; static bool swallowUp; static uint hookThread;
    public static volatile bool PanelOpen, PanelPinned;          // set by the panel; open + unpinned: the hook also takes the panel's keys. Pinned: every key goes to the game
    static readonly HashSet<int> heldKeys = new HashSet<int>();   // panel keys we swallowed the key-down of

    public static bool Installed { get { return hook != IntPtr.Zero; } }

    // The hook lives on its own thread with its own message loop: a low-level hook stalls every key press on the PC
    // while its thread is busy, so it must never share the UI thread.
    public static void Install(Action cb)
    {
        onKey = cb; if (hookThread != 0) return;
        System.Threading.ManualResetEvent ready = new System.Threading.ManualResetEvent(false);
        keep = Hook;   // static field so the delegate is not collected while Windows holds it
        System.Threading.Thread t = new System.Threading.Thread(delegate()
        {
            hookThread = GetCurrentThreadId();
            using (Process me = Process.GetCurrentProcess()) using (ProcessModule m = me.MainModule) hook = SetWindowsHookEx(13, keep, GetModuleHandle(m.ModuleName), 0);
            ready.Set();
            if (hook != IntPtr.Zero) Application.Run();   // returns on WM_QUIT from Uninstall
            if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
            hookThread = 0;
        }) { IsBackground = true };
        t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start(); ready.WaitOne(2000);
    }

    public static void Uninstall() { uint t = hookThread; if (t != 0) PostThreadMessage(t, 0x12, IntPtr.Zero, IntPtr.Zero); }

    // the foreground window, when it belongs to a Roblox client; else Zero
    public static IntPtr RobloxWindow()
    {
        IntPtr h = GetForegroundWindow(); if (h == IntPtr.Zero) return IntPtr.Zero;
        uint pid; GetWindowThreadProcessId(h, out pid);
        try { using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName == "RobloxPlayerBeta" ? h : IntPtr.Zero; }
        catch { return IntPtr.Zero; }
    }

    static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

    static IntPtr Hook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            int msg = (int)w, vk = Marshal.ReadInt32(l);
            bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
            // while the panel is open and Roblox is in front, the panel's own keys are taken from the game and sent to the panel
            if (PanelOpen && PanelPinned) return CallNextHookEx(hook, code, w, l);   // a pinned panel is a HUD: it never takes the game's keys, Home included
            if (PanelOpen && (up || down) && (vk == 0x1B || vk == 0x0D || (vk >= 0x31 && vk <= 0x39) || (vk >= 0x61 && vk <= 0x69)))
            {
                if (up) { if (heldKeys.Remove(vk)) return (IntPtr)1; }
                else if (heldKeys.Contains(vk)) return (IntPtr)1;   // auto-repeat
                else if (RobloxWindow() != IntPtr.Zero && !Down(0x11) && !Down(0x12))
                {
                    heldKeys.Add(vk); int k2 = vk; Program.OverlayRun(delegate { Program.OverlayKey(k2); }); return (IntPtr)1;
                }
            }
            if (up && swallowUp && vk == S.OverlayKey) { swallowUp = false; return (IntPtr)1; }
            if (down && vk == S.OverlayKey && swallowUp) return (IntPtr)1;   // key held down: auto-repeat must not flip the panel open and shut
            if (down && vk == S.OverlayKey)
            {
                bool rb = RobloxWindow() != IntPtr.Zero;
                bool take = OverlayLogic.ShouldHandle(vk, Down(0x12), Down(0x11), Down(0x10), Down(0x5B) || Down(0x5C), rb, S.OverlayKey);
                Program.OverlayDiag("hook: Home handled=" + take + " roblox=" + rb);
                if (take) { swallowUp = true; Action cb = onKey; if (cb != null) Program.OverlayRun(cb); return (IntPtr)1; }
            }
        }
        return CallNextHookEx(hook, code, w, l);
    }
}

using System;

// Pure decision logic for the in-game panel (no WinForms), so tests\run-overlay-tests.ps1 can compile it alone.
enum Rel { Offline, Online, OtherGame, YourServer, Joining }
enum SendAct { Skip, Send, CloseThenSend, Blocked }

static class OverlayLogic
{
    // gameKey is "gameId|placeId" (see PresenceLoop)
    public static string ServerId(string gameKey)
    {
        if (gameKey == null) return "";
        int i = gameKey.IndexOf('|');
        return i < 0 ? gameKey : gameKey.Substring(0, i);
    }

    public static Rel Relation(int ptype, string gameKey, string mainKey, bool joining)
    {
        if (joining) return Rel.Joining;
        if (ptype == 2) return ServerId(gameKey).Length > 0 && gameKey == mainKey ? Rel.YourServer : Rel.OtherGame;
        return ptype == 1 ? Rel.Online : Rel.Offline;
    }

    public static string Label(Rel r)
    {
        switch (r)
        {
            case Rel.YourServer: return "In your server";
            case Rel.OtherGame: return "In other game";
            case Rel.Online: return "Online";
            case Rel.Joining: return "Joining";
            default: return "Offline";
        }
    }

    public static string LauncherUrl(string placeId, string jobId, string code, string tracker)
    {
        string b = "https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=";
        if (!string.IsNullOrEmpty(jobId))
            return b + "RequestGameJob&browserTrackerId=" + tracker + "&placeId=" + placeId + "&gameId=" + Uri.EscapeDataString(jobId) + "&isPlayTogetherGame=false";
        if (code != null)
            return b + "RequestPrivateGame&browserTrackerId=" + tracker + "&placeId=" + placeId + "&accessCode=&linkCode=" + Uri.EscapeDataString(code);
        return b + "RequestGame&browserTrackerId=" + tracker + "&placeId=" + placeId + "&isPlayTogetherGame=false";
    }

    // farm set is stored as the account ids switched OFF ("3,5"); empty = every account is in
    static System.Collections.Generic.List<long> Ids(string csv)
    {
        System.Collections.Generic.List<long> l = new System.Collections.Generic.List<long>(); long v;
        if (csv != null) foreach (string s in csv.Split(',')) if (long.TryParse(s.Trim(), out v) && !l.Contains(v)) l.Add(v);
        return l;
    }
    public static bool InFarm(string off, long id) { return !Ids(off).Contains(id); }
    public static string FarmSet(string off, long id, bool on)
    {
        System.Collections.Generic.List<long> l = Ids(off);
        if (on) l.Remove(id); else if (!l.Contains(id)) l.Add(id);
        return string.Join(",", l.ConvertAll<string>(delegate(long x) { return x.ToString(); }).ToArray());
    }

    // the panel opens on the bare key only, so Home in chat or with a shortcut held is left alone
    public static bool ShouldHandle(int vk, bool alt, bool ctrl, bool shift, bool win, bool robloxForeground, int wantVk)
    {
        return vk == wantVk && !alt && !ctrl && !shift && !win && robloxForeground;
    }

    // a client is only closed when it is surely this alt's: Roblox hands the first new process to whichever launch is waiting,
    // so a fresh launch may hold another account's pid, and pids get reused after a client exits
    public static bool CanClose(long accId, long mainId, int pid, int mainPid, double secondsSinceLaunch)
    {
        return LeaveBlock(accId, mainId, pid, mainPid, secondsSinceLaunch) == null;
    }

    // why a Roblox client may not be closed for this alt (null = it may)
    public static string LeaveBlock(long accId, long mainId, int pid, int mainPid, double secondsSinceLaunch)
    {
        if (accId == mainId) return "That's your main";
        if (pid == 0) return "Can't find this alt's Roblox window. Close it yourself";
        if (secondsSinceLaunch < 120) return "Still starting up. Try again in a minute";
        if (mainPid != 0 && pid == mainPid) return "Can't tell this window from your main's";
        return null;
    }

    // what a send does with one alt; "inGame" is presence type 2
    public static SendAct SendAction(bool together, bool joining, int pid, bool canClose, bool inGame)
    {
        if (together || joining) return SendAct.Skip;
        if (pid != 0) return canClose ? SendAct.CloseThenSend : SendAct.Blocked;
        return inGame ? SendAct.Blocked : SendAct.Send;
    }

    // top-left of the panel: bottom of the monitor, centred on the monitor (not on the Roblox window, which may be half the screen)
    public static System.Drawing.Point PanelPos(System.Drawing.Rectangle monitor, System.Drawing.Rectangle work, System.Drawing.Rectangle roblox, int w, int h)
    {
        bool full = roblox.Width >= monitor.Width - 8 && roblox.Height >= monitor.Height - 8;
        System.Drawing.Rectangle a = full ? monitor : work;
        return new System.Drawing.Point(a.Left + (a.Width - w) / 2, a.Bottom - h - (full ? 24 : 16));
    }

    // "1h 23m" for the cards
    public static string SessionShort(double s)
    {
        long m = s <= 0 ? 0 : (long)(s / 60);
        return m < 60 ? m + "m" : (m / 60) + "h " + (m % 60).ToString("00") + "m";
    }

    // "1:23:05" for the timer window
    public static string SessionClock(double s)
    {
        long t = s <= 0 ? 0 : (long)s;
        return (t / 3600) + ":" + ((t / 60) % 60).ToString("00") + ":" + (t % 60).ToString("00");
    }

    // card order: the main first, everyone else in their original order
    public static int[] MainFirst(long mainId, long[] ids)
    {
        System.Collections.Generic.List<int> o = new System.Collections.Generic.List<int>();
        int m = mainId == 0 ? -1 : Array.IndexOf(ids, mainId);
        if (m >= 0) o.Add(m);
        for (int i = 0; i < ids.Length; i++) if (i != m) o.Add(i);
        return o.ToArray();
    }

    static readonly int[] Keys = { 0x24, 0x2D, 0x23, 0x21, 0x22, 0x77, 0x78, 0x79 };
    static readonly string[] KeyNames = { "Home", "Insert", "End", "Page Up", "Page Down", "F8", "F9", "F10" };
    public static int NextHotkey(int vk, int dir)
    {
        int i = Array.IndexOf(Keys, vk); if (i < 0) return Keys[0];
        return Keys[((i + (dir < 0 ? -1 : 1)) % Keys.Length + Keys.Length) % Keys.Length];
    }
    public static string HotkeyName(int vk) { int i = Array.IndexOf(Keys, vk); return i < 0 ? "Key " + vk : KeyNames[i]; }

    public static int ClampAlpha(int pct) { return Math.Max(30, Math.Min(100, pct)); }

    // value for a slider dragged to x
    public static int SliderPct(int x, int left, int width, int min, int max)
    {
        double f = width <= 0 ? 0 : Math.Max(0, Math.Min(1, (double)(x - left) / width));
        return (int)Math.Round(min + f * (max - min));
    }

    // timer window corners: 0 top left, 1 top right, 2 bottom left, 3 bottom right
    public static System.Drawing.Point HudCorner(System.Drawing.Rectangle screen, System.Drawing.Size sz, int corner, int margin)
    {
        int x = (corner == 1 || corner == 3) ? screen.Right - sz.Width - margin : screen.Left + margin;
        int y = corner >= 2 ? screen.Bottom - sz.Height - margin : screen.Top + margin;
        return new System.Drawing.Point(x, y);
    }

    // a saved timer position is kept only while enough of the window is still on some monitor
    public static System.Drawing.Point HudPos(System.Drawing.Point p, System.Drawing.Size sz, System.Drawing.Rectangle[] screens, System.Drawing.Rectangle fallback)
    {
        System.Drawing.Rectangle r = new System.Drawing.Rectangle(p, sz);
        foreach (System.Drawing.Rectangle s in screens)
        {
            System.Drawing.Rectangle i = System.Drawing.Rectangle.Intersect(r, s);
            if (i.Width >= 40 && i.Height >= 40) return p;
        }
        return HudCorner(fallback, sz, 1, 16);
    }

    // ease-out for the pop-up, t in 0..1
    public static double Ease(double t)
    {
        if (t <= 0) return 0; if (t >= 1) return 1;
        double u = 1 - t; return 1 - u * u * u;
    }

    // index of the main account, or -1. The crown wins; without one only a single in-game account is unambiguous.
    public static int PickMain(long mainId, long[] ids, int[] ptypes)
    {
        if (mainId != 0) return Array.IndexOf(ids, mainId);
        int found = -1;
        for (int i = 0; i < ids.Length; i++) if (ptypes[i] == 2) { if (found >= 0) return -1; found = i; }
        return found;
    }

    public static string SendBlock(bool hasMain, int mainPType, string mainServerId, bool busy)
    {
        if (!hasMain) return "Set a main account first";
        if (mainPType != 2) return "Your main isn't in a game";
        if (string.IsNullOrEmpty(mainServerId)) return "Can't join this server by id";
        if (busy) return "A launch is already running";
        return null;
    }

    public static string ShareLink(string placeId, string jobId)
    {
        return "roblox://experiences/start?placeId=" + placeId + "&gameInstanceId=" + jobId;
    }
}

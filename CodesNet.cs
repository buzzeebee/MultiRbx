// Game codes: finds code lists on public pages (a web search, then the pages themselves, all in the background, no browser window),
// agrees on them across sites, and remembers what is new / used. No WinForms in here so it can be tested on its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

class CodeHit { public string Code, Reward = ""; public bool Expired; }

class CodeItem
{
    public string Code, Reward = ""; public int Active, Expired; public bool Gone;
    public DateTime First, Seen;   // First == MinValue: it was already there on the first look, so it is not "new"
    public bool IsNew { get { return First != DateTime.MinValue && (DateTime.UtcNow - First).TotalDays < 7; } }
}

class CodeGame
{
    public long Place; public string Name = ""; public DateTime Checked = DateTime.MinValue; public int Sites;
    public List<string> Hosts = new List<string>(); public List<CodeItem> Items = new List<CodeItem>();
}

static class CodeNet
{
    // sites that list Roblox codes and let a plain request through (checked one by one; the list can grow)
    static readonly string[] Allowed = { "beebom.com", "pockettactics.com", "gamerant.com", "pcgamesn.com", "pcgamer.com", "dexerto.com", "robloxden.com",
        "game.guide", "gamer-guides.com", "fandom.com", "thegamer.com", "ign.com", "gamesradar.com", "vg247.com", "mmos.com", "gamepur.com" };
    public const int MaxSites = 10;
    public static string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36";

    static readonly TimeSpan RxTime = TimeSpan.FromSeconds(2);   // page text is untrusted: a regex must never run unbounded

    // follows at most 3 redirects, each https and on an allowed site (or staying on the start host), so an open redirect cannot send the request elsewhere
    public static string Get(string url, int ms)
    {
        string startHost = HostOf(url);
        for (int hop = 0; hop < 4; hop++)
        {
            HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(url);
            rq.UserAgent = UA; rq.Accept = "text/html,application/xhtml+xml"; rq.Timeout = ms; rq.ReadWriteTimeout = ms; rq.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; rq.AllowAutoRedirect = false;
            using (HttpWebResponse rs = (HttpWebResponse)rq.GetResponse())
            {
                int code = (int)rs.StatusCode; string loc = rs.Headers["Location"];
                if (code >= 300 && code < 400 && !string.IsNullOrEmpty(loc))
                {
                    Uri next = new Uri(new Uri(url), loc);
                    if (next.Scheme != "https" || (next.Host != startHost && SiteKey(next.Host) == null)) throw new WebException("redirect to a site that is not allowed");
                    url = next.AbsoluteUri; continue;
                }
                using (Stream st = rs.GetResponseStream())
                {
                    byte[] buf = new byte[16384]; MemoryStream ms2 = new MemoryStream(); int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0) { ms2.Write(buf, 0, n); if (ms2.Length > 3000000) break; }
                    return Encoding.UTF8.GetString(ms2.ToArray());
                }
            }
        }
        throw new WebException("too many redirects");
    }

    public static string CleanName(string n)
    {
        n = Regex.Replace(n ?? "", @"\[[^\]]*\]|\([^\)]*\)", " ");
        n = Regex.Replace(n, @"[^\p{L}\p{N} '&:!\-]", " ");
        return Regex.Replace(n, @"\s+", " ").Trim();
    }

    static string HostOf(string url)
    {
        try { string h = new Uri(url).Host.ToLowerInvariant(); return h.StartsWith("www.") ? h.Substring(4) : h; } catch { return ""; }
    }
    static string SiteKey(string host) { foreach (string a in Allowed) if (host == a || host.EndsWith("." + a)) return a; return null; }

    // page addresses the code sites use, built from the game's name ("Blox Fruits" -> blox-fruits)
    public static List<string> Candidates(string name)
    {
        string s = Regex.Replace(Regex.Replace(name.ToLowerInvariant().Replace("'", ""), @"[^a-z0-9]+", "-"), @"^-+|-+$", "");
        List<string> u = new List<string>();
        if (s.Length < 2) return u;
        u.Add("https://beebom.com/roblox-" + s + "-codes/"); u.Add("https://www.pockettactics.com/" + s + "/codes"); u.Add("https://www.pcgamesn.com/" + s + "/codes");
        u.Add("https://robloxden.com/game-codes/" + s); u.Add("https://www.game.guide/roblox-codes/" + s); u.Add("https://gamer-guides.com/roblox/" + s + "-codes/");
        u.Add("https://" + s + ".fandom.com/wiki/Codes"); u.Add("https://gamerant.com/roblox-" + s + "-codes/"); u.Add("https://www.pcgamer.com/games/roblox/" + s + "-codes/");
        u.Add("https://www.thegamer.com/roblox-" + s + "-codes/"); u.Add("https://www.pcgamesn.com/roblox/" + s + "-codes"); u.Add("https://beebom.com/" + s + "-codes/");
        return u;
    }

    // a web search finds code pages the patterns miss; only known code sites are kept, one per site
    public static List<string> Search(string query)
    {
        string html = Get("https://www.bing.com/search?q=" + Uri.EscapeDataString(query), 6000);
        List<string> urls = new List<string>(); HashSet<string> seenSites = new HashSet<string>();
        foreach (Match m in Regex.Matches(html, @"[?&;]u=a1([A-Za-z0-9_\-]+)"))
        {
            string b64 = m.Groups[1].Value; b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=').Replace('-', '+').Replace('_', '/'); string url;
            try { url = Encoding.UTF8.GetString(Convert.FromBase64String(b64)); } catch { continue; }
            if (!url.StartsWith("https://")) continue;
            string key = SiteKey(HostOf(url)); if (key == null || seenSites.Contains(key) || url.EndsWith("/") && new Uri(url).AbsolutePath == "/") continue;
            seenSites.Add(key); urls.Add(url); if (urls.Count >= MaxSites) break;
        }
        return urls;
    }

    // the page has to be about this game: most words of the game's name appear in its title or address
    static bool Relevant(string html, string url, string name)
    {
        Match t = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase, RxTime);
        string hay = ((t.Success ? WebUtility.HtmlDecode(t.Groups[1].Value) : "") + " " + url).ToLowerInvariant().Replace("-", " ").Replace("_", " ");
        List<string> toks = new List<string>();
        foreach (string w in Regex.Split(name.ToLowerInvariant(), @"[^\p{L}\p{N}]+")) if (w.Length >= 3 && w != "the" && w != "roblox" && w != "codes" && w != "code") toks.Add(w);
        if (toks.Count == 0) return true;
        int hit = 0; foreach (string w in toks) if (hay.Contains(w)) hit++;
        return hit >= Math.Max(1, (int)Math.Ceiling(toks.Count * 0.7));
    }

    // ---------------------------------------------------------------- parsing a page
    static readonly HashSet<string> Stop = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "roblox", "codes", "code", "active", "expired", "inactive", "new", "note", "tip", "update", "working", "reward", "rewards",
        "free", "redeem", "click", "here", "yes", "none", "date", "status", "name", "item", "items", "gems", "gold", "coins", "cash", "boost", "boosts", "spins", "details", "source", "price", "level", "rarity" };
    static string Txt(string h)
    {
        h = Regex.Replace(h, @"<br\s*/?>", " ", RegexOptions.IgnoreCase); h = Regex.Replace(h, @"<[^>]+>", "");
        h = WebUtility.HtmlDecode(h).Replace('\u00a0', ' ').Replace("\u200b", "");
        return Regex.Replace(h, @"\s+", " ").Trim();
    }
    static bool IsCode(string s)
    {
        if (s.Length < 3 || s.Length > 32) return false;
        if (!Regex.IsMatch(s, @"^[A-Za-z0-9][A-Za-z0-9_!@#$%&*+.=\-]*$")) return false;
        if (!Regex.IsMatch(s, "[A-Za-z]") || Stop.Contains(s)) return false;
        if (Regex.IsMatch(s, @"^[A-Z][a-z]+$")) return false;                              // a capitalised word is text, not a code
        return Regex.IsMatch(s, "[A-Z0-9!_@#$%&*+=]");                                   // plain lowercase words are not codes
    }
    static string TidyCode(string c)
    {
        c = Regex.Replace(c.Trim(), @"(?<=\S{3})Copy$", "");   // some sites put their Copy button's text inside the code
        c = Regex.Replace(c, @"\s*\(?\b(new|updated|working|active)\b!?\)?\s*$", "", RegexOptions.IgnoreCase).Trim(' ', ':', '-', '–', '—', '*');
        return c;
    }
    static string TidyReward(string r)
    {
        r = Regex.Replace(r, @"\s*Added\s+[A-Z][a-z]{2,8}\s+\d{1,2},?\s*\d{4}.*$", ""); r = Regex.Replace(r, @"(?<=\S)Copy$", "");
        r = Regex.Replace(r, @"^[\s\-–—:=>|]+", ""); r = Regex.Replace(r, @"\s*\(?\bnew!?\)?\s*$", "", RegexOptions.IgnoreCase).Trim();
        if (r.Length > 120) r = r.Substring(0, 117).TrimEnd() + "...";
        return r;
    }

    public static List<CodeHit> Parse(string html)
    {
        List<CodeHit> res = new List<CodeHit>(); HashSet<string> seen = new HashSet<string>();
        html = Regex.Replace(html, @"<(script|style|noscript|svg|template)\b.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase, RxTime);
        html = Regex.Replace(html, @"<!--.*?-->", "", RegexOptions.Singleline, RxTime);
        bool expired = false;
        Regex part = new Regex(@"<h([1-6])\b[^>]*>(.*?)</h\1>|<li\b[^>]*>(.*?)</li>|<tr\b[^>]*>(.*?)</tr>|<p\b[^>]*>(.*?)</p>|<[a-z]+\b[^>]*\bdata-row=""([^""]*)""[^>]*>", RegexOptions.Singleline | RegexOptions.IgnoreCase, RxTime);
        foreach (Match m in part.Matches(html))
        {
            if (m.Groups[2].Success)   // heading: switches between the active and expired parts of the page
            {
                string h = Txt(m.Groups[2].Value).ToLowerInvariant();
                if (Regex.IsMatch(h, @"expired|inactive|no longer|old codes|dead|invalid|outdated")) expired = true;
                else if (Regex.IsMatch(h, @"active|working|valid|new codes|latest|redeem|how to|all .*codes")) expired = false;
                continue;
            }
            string inner = m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Success ? m.Groups[4].Value : m.Groups[5].Success ? m.Groups[5].Value : m.Groups[6].Value;
            bool rowExpired = expired || Regex.IsMatch(inner, @"<(s|del|strike)\b", RegexOptions.IgnoreCase);
            string code = null, reward = "";
            if (m.Groups[6].Success)   // a row stored as data-row="CODE | reward"
            {
                string[] dr = WebUtility.HtmlDecode(inner).Split(new char[] { '|' }, 2); if (dr.Length < 2) continue;
                code = TidyCode(dr[0]); reward = TidyReward(dr[1]);
            }
            else if (m.Groups[4].Success)   // table row: code | reward | ...
            {
                MatchCollection cells = Regex.Matches(inner, @"<t([dh])\b[^>]*>(.*?)</t\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase, RxTime);
                if (cells.Count < 2 || cells[0].Groups[1].Value.ToLowerInvariant() == "h") continue;
                code = TidyCode(Txt(cells[0].Groups[2].Value)); reward = TidyReward(Txt(cells[1].Groups[2].Value));
                foreach (Match c in cells) if (Regex.IsMatch(Txt(c.Groups[2].Value), @"^(expired|inactive)$", RegexOptions.IgnoreCase)) rowExpired = true;
            }
            else
            {
                string tx = Txt(inner);
                if (m.Groups[5].Success && tx.Length < 45 && Regex.IsMatch(tx.ToLowerInvariant(), @"expired|inactive|no longer|old codes")) { expired = true; continue; }   // a bold "Expired codes" line
                Match f = Regex.Match(inner, @"<(strong|b|code|kbd|button)\b[^>]*>(.*?)</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase, RxTime);
                if (!f.Success || Txt(inner.Substring(0, f.Index)).Length > 0) continue;
                code = TidyCode(Txt(f.Groups[2].Value)); reward = Txt(inner.Substring(f.Index + f.Length));
                if (!IsCode(code))   // "CODE - reward" all inside the bold part
                {
                    Match sp = Regex.Match(code, @"^(\S+)\s*[-–—:]\s+(.+)$");
                    if (!sp.Success) continue; code = TidyCode(sp.Groups[1].Value); reward = sp.Groups[2].Value + " " + reward;
                }
                reward = TidyReward(reward); if (reward.Length < 3) continue;
            }
            if (code == null || !IsCode(code)) continue;
            if (Regex.IsMatch(reward, @"^(expired|inactive)\b", RegexOptions.IgnoreCase)) rowExpired = true;
            string key = code.ToUpperInvariant() + "|" + rowExpired; if (!seen.Add(key)) continue;
            res.Add(new CodeHit { Code = code, Reward = reward, Expired = rowExpired });
        }
        return res;
    }

    // downloads and parses the pages in parallel; returns host -> hits for pages that were about this game
    public static Dictionary<string, List<CodeHit>> Pages(List<string> urls, string name)
    {
        Dictionary<string, List<CodeHit>> res = new Dictionary<string, List<CodeHit>>(); object lk = new object(); List<Thread> th = new List<Thread>();
        foreach (string u in urls)
        {
            string url = u; Thread t = new Thread(delegate()
            {
                try
                {
                    string html = Get(url, 10000); if (!Relevant(html, url, name)) return;
                    List<CodeHit> hits = Parse(html); if (hits.Count > 0) lock (lk) { string sk = SiteKey(HostOf(url)) ?? HostOf(url); if (!res.ContainsKey(sk)) res[sk] = hits; }
                }
                catch { }
            }) { IsBackground = true }; th.Add(t); t.Start();
        }
        DateTime end = DateTime.UtcNow.AddSeconds(16);
        foreach (Thread t in th) { int left = (int)(end - DateTime.UtcNow).TotalMilliseconds; if (left > 0) t.Join(left); }
        lock (lk) { return new Dictionary<string, List<CodeHit>>(res); }
    }
}

static class CodeBook
{
    public static readonly object Sync = new object();
    public static Dictionary<long, CodeGame> Games = new Dictionary<long, CodeGame>();
    public static HashSet<string> Used = new HashSet<string>(), Notified = new HashSet<string>(), Busy = new HashSet<string>();
    public static string FilePath = "";
    public const double FreshHours = 6;

    static string K(long uid, long place, string code) { return uid + "|" + place + "|" + code.ToUpperInvariant(); }
    public static bool IsUsed(long uid, long place, string code) { lock (Sync) return Used.Contains(K(uid, place, code)); }
    public static void SetUsed(long uid, long place, string code, bool on) { lock (Sync) { if (on) Used.Add(K(uid, place, code)); else Used.Remove(K(uid, place, code)); } Save(); }
    public static bool IsNotified(long uid, long place, string code) { lock (Sync) return Notified.Contains(K(uid, place, code)); }
    public static void SetNotified(long uid, long place, string code) { lock (Sync) Notified.Add(K(uid, place, code)); }
    public static bool Fresh(long place) { lock (Sync) { CodeGame g; return Games.TryGetValue(place, out g) && (DateTime.UtcNow - g.Checked).TotalHours < FreshHours; } }

    // Working: enough sites agree and none says it is dead. Expired: sites list it as expired, or it vanished. Unknown: too few sites to tell.
    public static string Status(CodeGame g, CodeItem c)
    {
        if (c.Gone || (c.Expired > 0 && c.Expired >= c.Active)) return "Expired";
        int need = Math.Max(2, Math.Min(3, g.Sites));
        return c.Active >= need && c.Expired == 0 ? "Working" : "Unknown";
    }

    // looks the game up and merges what it found; returns null when fine, or a short reason
    public static string Check(long place, string name)
    {
        lock (Sync) { if (!Busy.Add(name)) return "busy"; }
        try
        {
            string clean = CodeNet.CleanName(name); List<string> urls = CodeNet.Candidates(clean);
            Dictionary<string, List<CodeHit>> pages = null; Thread fetch = new Thread(delegate() { pages = CodeNet.Pages(urls, clean); }) { IsBackground = true }; fetch.Start();
            List<string> extra = new List<string>();   // the web search runs alongside the direct pages; it is a bonus, never required
            try { foreach (string u in CodeNet.Search(clean + " codes")) if (!urls.Contains(u)) extra.Add(u); } catch { }
            fetch.Join(); if (pages == null) pages = new Dictionary<string, List<CodeHit>>();
            if (extra.Count > 0) { Dictionary<string, List<CodeHit>> more = CodeNet.Pages(extra, clean); foreach (KeyValuePair<string, List<CodeHit>> kv in more) if (!pages.ContainsKey(kv.Key)) pages[kv.Key] = kv.Value; }
            lock (Sync)
            {
                CodeGame g; bool had = Games.TryGetValue(place, out g);
                if (!had) { g = new CodeGame { Place = place, Name = name }; Games[place] = g; }
                g.Name = name; g.Checked = DateTime.UtcNow;
                if (pages.Count == 0) return null;   // nothing readable: keep what we had
                g.Sites = pages.Count; g.Hosts = new List<string>(pages.Keys);
                Dictionary<string, CodeItem> agg = new Dictionary<string, CodeItem>(); List<string> order = new List<string>();
                foreach (string host in new List<string>(pages.Keys))
                {
                    HashSet<string> act = new HashSet<string>(), exp = new HashSet<string>();
                    foreach (CodeHit h in pages[host])
                    {
                        string key = h.Code.ToUpperInvariant(); CodeItem it;
                        if (!agg.TryGetValue(key, out it)) { it = new CodeItem { Code = h.Code }; agg[key] = it; order.Add(key); }
                        if (!h.Expired) { act.Add(key); if (it.Reward.Length == 0) it.Reward = h.Reward; } else exp.Add(key);
                    }
                    foreach (string k in act) agg[k].Active++;
                    foreach (string k in exp) if (!act.Contains(k)) agg[k].Expired++;
                }
                Dictionary<string, CodeItem> old = new Dictionary<string, CodeItem>(); foreach (CodeItem o in g.Items) old[o.Code.ToUpperInvariant()] = o;
                List<CodeItem> next = new List<CodeItem>();
                foreach (string key in order)
                {
                    CodeItem n = agg[key], o;
                    if (old.TryGetValue(key, out o)) { o.Active = n.Active; o.Expired = n.Expired; o.Gone = false; o.Seen = DateTime.UtcNow; if (n.Reward.Length > 0) o.Reward = n.Reward; next.Add(o); }
                    else { n.First = had ? DateTime.UtcNow : DateTime.MinValue; n.Seen = DateTime.UtcNow; next.Add(n); }
                }
                if (next.Count > 0)
                    foreach (CodeItem o in g.Items)
                        if (!agg.ContainsKey(o.Code.ToUpperInvariant()) && (DateTime.UtcNow - o.Seen).TotalDays < 30) { o.Gone = true; o.Active = 0; next.Add(o); }
                if (next.Count > 0) g.Items = next;
            }
            Save(); return null;
        }
        catch (Exception e) { return e.Message; }
        finally { lock (Sync) Busy.Remove(name); }
    }

    // ---------------------------------------------------------------- saved next to the other app data
    static string E(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
    public static void Save()
    {
        try
        {
            StringBuilder sb = new StringBuilder();
            lock (Sync)
            {
                foreach (CodeGame g in Games.Values)
                {
                    sb.Append("G\t" + g.Place + "\t" + E(g.Name) + "\t" + g.Checked.Ticks + "\t" + g.Sites + "\t" + E(string.Join(",", g.Hosts.ToArray())) + "\n");
                    foreach (CodeItem c in g.Items) sb.Append("C\t" + g.Place + "\t" + E(c.Code) + "\t" + E(c.Reward) + "\t" + c.Active + "\t" + c.Expired + "\t" + c.First.Ticks + "\t" + (c.Gone ? 1 : 0) + "\t" + c.Seen.Ticks + "\n");
                }
                foreach (string u in Used) sb.Append("U\t" + u + "\n");
                foreach (string n in Notified) sb.Append("N\t" + n + "\n");
            }
            string tmp = FilePath + ".tmp"; File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8); if (File.Exists(FilePath)) File.Delete(FilePath); File.Move(tmp, FilePath);
        }
        catch { }
    }
    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            lock (Sync)
            {
                Games.Clear(); Used.Clear(); Notified.Clear();
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] p = line.Split('\t'); long place;
                    try
                    {
                        if (p[0] == "G" && p.Length >= 6 && long.TryParse(p[1], out place))
                        {
                            CodeGame g = new CodeGame { Place = place, Name = p[2], Checked = new DateTime(long.Parse(p[3]), DateTimeKind.Utc), Sites = int.Parse(p[4]) };
                            if (p[5].Length > 0) g.Hosts.AddRange(p[5].Split(',')); Games[place] = g;
                        }
                        else if (p[0] == "C" && p.Length >= 9 && long.TryParse(p[1], out place) && Games.ContainsKey(place))
                            Games[place].Items.Add(new CodeItem { Code = p[2], Reward = p[3], Active = int.Parse(p[4]), Expired = int.Parse(p[5]), First = new DateTime(long.Parse(p[6]), DateTimeKind.Utc), Gone = p[7] == "1", Seen = new DateTime(long.Parse(p[8]), DateTimeKind.Utc) });
                        else if (p[0] == "U" && p.Length >= 2) Used.Add(p[1]);
                        else if (p[0] == "N" && p.Length >= 2) Notified.Add(p[1]);
                    }
                    catch { }
                }
            }
        }
        catch { }
    }
}

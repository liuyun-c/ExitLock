using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ExitLock
{
    /// <summary>One line of ai-exits.log: the exit an AI service saw, masked.</summary>
    sealed class AiExitSeen
    {
        public DateTime Time;          // UTC
        public string Service = "";    // AiService.Id
        public string Exit = "";       // masked: 203.0.113.* or 2001:db8:1::*
        public string Country = "";
    }

    /// <summary>One service's last 30 days.</summary>
    sealed class AiExitSummary
    {
        public AiService Service;
        public int Exits;              // different exits (masked) seen
        public int Changes;            // times it moved to another one
        public string Current = "", Country = "";
        public DateTime Since;         // local: when the current one was first seen in a row
        public bool Whole;             // the log goes back past the window (else it began inside it)
        public bool Any { get { return Current.Length > 0; } }
    }

    /// <summary>
    /// AI 出口一致性: a service that sees its account come from a new place again and again is more likely
    /// to ask for a check or to stop the account. With each slow check the exit each AI service saw
    /// (Claude's and ChatGPT's own edges; for Gemini the overseas exit, once its route went through the
    /// exit group) goes into ai-exits.log in the data folder, only masked (IPv4 to its /24, IPv6 to its
    /// /48): a line when it differs from that service's last one, else one a day. 记录 shows each
    /// service's 30 days, and 管理节点 says before a switch how long the current one has been in use.
    /// </summary>
    static class AiExits
    {
        public static string LogPath { get { return Path.Combine(Paths.DataDir, "ai-exits.log"); } }

        /// <summary>Previews: these lines instead of this machine's log.</summary>
        public static List<AiExitSeen> Preview;

        static readonly object Lock = new object();

        /// <summary>203.0.113.45 → 203.0.113.*; 2001:db8:1:2::5 → 2001:db8:1::*; "" for anything else.</summary>
        public static string Mask(string ip)
        {
            IPAddress a;
            if (string.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip.Trim(), out a)) return "";
            byte[] b = a.GetAddressBytes();
            if (a.AddressFamily == AddressFamily.InterNetwork)
                return b[0] + "." + b[1] + "." + b[2] + ".*";
            if (a.AddressFamily == AddressFamily.InterNetworkV6 && b.Length == 16)
            {
                var g = new string[3];
                for (int i = 0; i < 3; i++) g[i] = ((b[2 * i] << 8) | b[2 * i + 1]).ToString("x", CultureInfo.InvariantCulture);
                return string.Join(":", g) + "::*";
            }
            return "";
        }

        /// <summary>What each service on in 设置 saw in this check (masked), only the ones that went through the exit.</summary>
        public static List<AiExitSeen> Seen(ExitState x, IEnumerable<AiService> services)
        {
            var list = new List<AiExitSeen>();
            if (x == null || x.NotChecked || x.Overseas == null || !x.Overseas.Ok || Probe.IsLeak(x)) return list;
            foreach (AiService s in services)
            {
                string ip, country;
                if (s.Trace != null)
                {
                    ExitInfo e = x.Edge(s);
                    if (e == null || !e.Ok || Probe.EdgeLeak(x, e)) continue;
                    ip = e.Ip; country = e.Country;
                }
                else
                {
                    TraceResult t = x.Gemini;
                    if (t == null || t.Error != null || t.Conn == null || Probe.RouteLeak(t) || t.Conn.Node.StartsWith("REJECT", StringComparison.Ordinal)) continue;
                    ip = x.Overseas.Ip; country = x.Overseas.Country;
                }
                string m = Mask(ip);
                if (m.Length > 0) list.Add(new AiExitSeen { Time = x.Time.ToUniversalTime(), Service = s.Id, Exit = m, Country = country ?? "" });
            }
            return list;
        }

        /// <summary>Adds what this check saw: a line per service when its exit differs from its last line, or that line is a day old.</summary>
        public static void Record(ExitState x)
        {
            if (Preview != null) return;
            List<AiExitSeen> seen = Seen(x, AiService.Watched);
            if (seen.Count == 0) return;
            try
            {
                lock (Lock)
                {
                    List<AiExitSeen> all = Read();
                    var add = new StringBuilder();
                    foreach (AiExitSeen s in seen)
                    {
                        AiExitSeen last = all.LastOrDefault(l => l.Service == s.Service);
                        if (last != null && last.Exit == s.Exit && (s.Time - last.Time).TotalHours < 24) continue;
                        add.Append(Line(s));
                    }
                    if (add.Length == 0) return;
                    // a month and a bit kept: written over once a line is older than that
                    DateTime cut = DateTime.UtcNow.AddDays(-32);
                    if (all.Count > 0 && all[0].Time < cut)
                        AtomicFile.WriteAllText(LogPath, string.Concat(all.Where(l => l.Time >= cut).Select(Line)) + add, new UTF8Encoding(false));
                    else
                        File.AppendAllText(LogPath, add.ToString(), new UTF8Encoding(false));
                }
            }
            catch (Exception e) { App.Log("ai exits log: " + e.Message); }
        }

        static string Line(AiExitSeen s)
        {
            return s.Time.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "\t" + s.Service + "\t" + s.Exit + "\t" + s.Country + "\r\n";
        }

        public static List<AiExitSeen> Read()
        {
            if (Preview != null) return Preview;
            var list = new List<AiExitSeen>();
            try
            {
                if (!File.Exists(LogPath)) return list;
                foreach (string raw in File.ReadAllLines(LogPath, Encoding.UTF8))
                {
                    string[] f = raw.Split('\t');
                    DateTime t;
                    if (f.Length < 3 || !DateTime.TryParse(f[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) continue;
                    // only masked addresses are ever kept: a line with a whole address is not read
                    if (!f[2].EndsWith("*", StringComparison.Ordinal)) continue;
                    list.Add(new AiExitSeen { Time = t, Service = f[1], Exit = f[2], Country = f.Length > 3 ? f[3].Trim() : "" });
                }
            }
            catch (Exception e) { App.Log("ai exits log: " + e.Message); }
            return list;
        }

        /// <summary>One service's last <paramref name="days"/> days of <paramref name="lines"/> (tested).</summary>
        public static AiExitSummary Summarize(List<AiExitSeen> lines, AiService s, DateTime nowUtc, int days = 30)
        {
            var r = new AiExitSummary { Service = s };
            DateTime from = nowUtc.AddDays(-days);
            List<AiExitSeen> mine = lines.Where(l => l.Service == s.Id).OrderBy(l => l.Time).ToList();
            // the exit in use when the window opened counts as its first
            AiExitSeen before = mine.LastOrDefault(l => l.Time < from);
            List<AiExitSeen> win = mine.Where(l => l.Time >= from).ToList();
            if (before != null) win.Insert(0, before);
            r.Whole = before != null;
            if (win.Count == 0) return r;
            r.Exits = win.Select(l => l.Exit).Distinct().Count();
            DateTime since = win[0].Time;
            for (int i = 1; i < win.Count; i++)
                if (win[i].Exit != win[i - 1].Exit) { r.Changes++; since = win[i].Time; }
            r.Current = win[win.Count - 1].Exit;
            r.Country = win[win.Count - 1].Country;
            r.Since = (since < from ? from : since).ToLocalTime();
            return r;
        }

        /// <summary>The 记录 line of a summary, and its mark: steady ✓, one or two moves i, more !.</summary>
        public static string Text(AiExitSummary r, out Mark mark)
        {
            if (!r.Any) { mark = Mark.None; return L.T("暂无记录（需开启断网保护并完成一次检查）", "Nothing yet (needs protection on and one check)"); }
            mark = r.Changes == 0 ? Mark.Ok : r.Changes <= 2 ? Mark.Info : Mark.Warn;
            string now = r.Current + (r.Country.Length > 0 ? " · " + r.Country : "") + L.T("，自 ", ", since ") + r.Since.ToString("M-d", CultureInfo.InvariantCulture);
            string head = r.Changes == 0
                ? (r.Whole ? L.T("30 天内一直使用同一出口：", "The same exit for 30 days: ") : L.T("有记录以来一直使用同一出口：", "The same exit since the record began: ")) + now
                : L.T("30 天内用过 " + r.Exits + " 个出口，换了 " + r.Changes + " 次；当前 ", r.Exits + " exits in 30 days, " + r.Changes + (r.Changes == 1 ? " change" : " changes") + "; now ") + now;
            if (mark == Mark.Warn) head += "\n" + L.T("频繁更换出口容易触发风控，尽量固定使用一个住宅出口", "Changing exits often draws risk checks; keep to one residential exit where you can");
            return head;
        }
    }
}

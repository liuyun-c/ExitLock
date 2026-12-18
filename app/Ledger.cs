using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ExitLock
{
    /// <summary>One line of the protection ledger.</summary>
    sealed class LedgerEntry
    {
        public DateTime Utc;
        /// <summary>on, open, paused, off, unknown.</summary>
        public string State = "";
        /// <summary>up, down, or - (another core, or protection off).</summary>
        public string Core = "";
        /// <summary>start, change, beat, resume, suspend, stop.</summary>
        public string Why = "";
        public string Hash = "";
        /// <summary>The text the hash is over (everything before the last |).</summary>
        public string Body = "";
    }

    /// <summary>What the ledger says about a stretch of time, in minutes.</summary>
    sealed class LedgerTotals
    {
        public double On, CoreDown, Open, Paused, Off, Unknown, None;
        public int OpenCount;
        public double OpenLongest;

        public double Recorded { get { return On + CoreDown + Open + Paused + Off + Unknown; } }
        /// <summary>Of the recorded time when protection was meant to be on (not paused or off): the share the filters were on.</summary>
        public double Share
        {
            get
            {
                double meant = On + CoreDown + Open + Unknown;
                return meant <= 0 ? 1 : (On + CoreDown) / meant;
            }
        }
    }

    /// <summary>
    /// 保护报告: the protection ledger the guard service (guard_service.cs, as SYSTEM) writes in the guard
    /// dir, ledger-YYYY-MM.log, read back: whether its hash chain is whole, and what it says about the last
    /// 30 days, as one HTML page in the data folder, opened in the browser. Nothing leaves the PC; the
    /// ledger has no IPs or node names in it. The chain shows a line changed or taken out by hand, not an
    /// administrator who computes it all again.
    /// </summary>
    static class Ledger
    {
        public const int Days = 30;
        /// <summary>guard_service.cs Logic.BeatSeconds: a line at least this often while the state stays.</summary>
        public const int BeatSeconds = 600;
        /// <summary>A stretch longer than this after a line (beat plus a minute) has no record after its first part.</summary>
        public static readonly TimeSpan Covers = TimeSpan.FromSeconds(BeatSeconds + 60);
        public static readonly string Genesis = new string('0', 32);

        static readonly Regex LineRx = new Regex(@"^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z)\|(on|open|paused|off|unknown)\|(up|down|-)\|([a-z]+)\|([0-9a-f]{32})\s*$");

        public static string ChainHash(string prev, string body)
        {
            using (var sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(new UTF8Encoding(false).GetBytes((prev ?? "") + "\n" + body));
                var sb = new StringBuilder();
                for (int i = 0; i < 16; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>A line as the service writes it (the tests make ledgers with it).</summary>
        public static string Line(string prev, DateTime utc, string state, string core, string why)
        {
            string body = utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "|" + state + "|" + core + "|" + why;
            return body + "|" + ChainHash(prev, body);
        }

        /// <summary>
        /// The lines in order. <paramref name="bad"/>: the first line that is not one, or whose hash does not
        /// follow from the line before (-1: the chain is whole). The first line's own predecessor may be in a
        /// file deleted since, so it is taken as given.
        /// </summary>
        public static List<LedgerEntry> Parse(IEnumerable<string> lines, out int bad)
        {
            bad = -1;
            var list = new List<LedgerEntry>();
            string prev = null;
            foreach (string raw in lines)
            {
                if (raw == null || raw.Trim().Length == 0) continue;
                Match m = LineRx.Match(raw.Trim());
                if (!m.Success)
                {
                    if (bad < 0) bad = list.Count;
                    prev = null; // the next line cannot be checked against this one
                    continue;
                }
                var e = new LedgerEntry
                {
                    Utc = DateTime.ParseExact(m.Groups[1].Value, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                    State = m.Groups[2].Value, Core = m.Groups[3].Value, Why = m.Groups[4].Value, Hash = m.Groups[5].Value,
                };
                e.Body = raw.Trim().Substring(0, raw.Trim().LastIndexOf('|'));
                if (prev != null && bad < 0 && ChainHash(prev, e.Body) != e.Hash) bad = list.Count;
                prev = e.Hash;
                list.Add(e);
            }
            return list;
        }

        /// <summary>The ledger files in <paramref name="dir"/>, oldest first, as one list of lines.</summary>
        public static List<string> ReadAll(string dir)
        {
            var lines = new List<string>();
            if (!Directory.Exists(dir)) return lines;
            string[] files = Directory.GetFiles(dir, "ledger-*.log");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string f in files)
            {
                try
                {
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(fs, Encoding.UTF8))
                    {
                        string l;
                        while ((l = r.ReadLine()) != null) lines.Add(l);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return lines;
        }

        /// <summary>A stretch in one state (local time); None: no record.</summary>
        public sealed class Span
        {
            public DateTime From, To;
            public string Kind = ""; // on, coredown, open, paused, off, unknown, none
        }

        static string KindOf(LedgerEntry e)
        {
            if (e.State == "on") return e.Core == "down" ? "coredown" : "on";
            return e.State;
        }

        /// <summary>
        /// The ledger as stretches from <paramref name="from"/> to <paramref name="to"/> (local): after each line its
        /// state, up to the next line or <see cref="Covers"/> at most; after stop and suspend, and before the first
        /// line, no record.
        /// </summary>
        public static List<Span> Spans(List<LedgerEntry> entries, DateTime from, DateTime to)
        {
            var spans = new List<Span>();
            Action<DateTime, DateTime, string> add = (a, b, k) =>
            {
                if (a < from) a = from;
                if (b > to) b = to;
                if (b <= a) return;
                Span last = spans.Count > 0 ? spans[spans.Count - 1] : null;
                if (last != null && last.Kind == k && last.To == a) last.To = b;
                else spans.Add(new Span { From = a, To = b, Kind = k });
            };
            DateTime cursor = from;
            for (int i = 0; i < entries.Count; i++)
            {
                LedgerEntry e = entries[i];
                DateTime at = e.Utc.ToLocalTime();
                if (at > cursor) add(cursor, at, "none");
                if (at < cursor) at = cursor;
                DateTime next = i + 1 < entries.Count ? entries[i + 1].Utc.ToLocalTime() : to;
                if (next > to) next = to;
                if (e.Why == "stop" || e.Why == "suspend") { add(at, next, "none"); cursor = next; continue; }
                DateTime end = next - at > Covers ? at + Covers : next;
                add(at, end, KindOf(e));
                if (end < next) add(end, next, "none");
                cursor = next;
            }
            if (cursor < to) add(cursor, to, "none");
            return spans;
        }

        public static LedgerTotals Total(IEnumerable<Span> spans)
        {
            var t = new LedgerTotals();
            foreach (Span s in spans)
            {
                double m = (s.To - s.From).TotalMinutes;
                switch (s.Kind)
                {
                    case "on": t.On += m; break;
                    case "coredown": t.CoreDown += m; break;
                    case "open":
                        t.Open += m; t.OpenCount++;
                        if (m > t.OpenLongest) t.OpenLongest = m;
                        break;
                    case "paused": t.Paused += m; break;
                    case "off": t.Off += m; break;
                    case "unknown": t.Unknown += m; break;
                    default: t.None += m; break;
                }
            }
            return t;
        }

        /// <summary>The stretches of one local day.</summary>
        public static List<Span> Day(List<Span> spans, DateTime day)
        {
            DateTime a = day.Date, b = day.Date.AddDays(1);
            var list = new List<Span>();
            foreach (Span s in spans)
            {
                DateTime f = s.From < a ? a : s.From, t = s.To > b ? b : s.To;
                if (t > f) list.Add(new Span { From = f, To = t, Kind = s.Kind });
            }
            return list;
        }

        /// <summary>The report's facts in one line (the tests read it): minutes, rounded.</summary>
        public static string Summary(List<LedgerEntry> entries, int bad, DateTime now)
        {
            DateTime from = now.Date.AddDays(1 - Days);
            LedgerTotals t = Total(Spans(entries, from, now));
            return "lines=" + entries.Count + " chain=" + (bad < 0 ? "ok" : "broken@" + bad) +
                   " on=" + R(t.On) + " coredown=" + R(t.CoreDown) + " open=" + R(t.Open) + " openCount=" + t.OpenCount + " openLongest=" + R(t.OpenLongest) +
                   " paused=" + R(t.Paused) + " off=" + R(t.Off) + " unknown=" + R(t.Unknown) + " none=" + R(t.None) +
                   " share=" + Math.Round(t.Share * 100, 1).ToString(CultureInfo.InvariantCulture);
        }

        static string R(double m) { return Math.Round(m).ToString(CultureInfo.InvariantCulture); }

        static string Dur(double minutes)
        {
            int m = (int)Math.Round(minutes);
            if (m <= 0) return "0";
            int h = m / 60, mm = m % 60;
            if (h == 0) return mm + L.T(" 分", " min");
            return h + L.T(" 小时", " h") + (mm > 0 ? " " + mm + L.T(" 分", " min") : "");
        }

        /// <summary>The report page: the period, the chain, the totals and a row per day, newest first.</summary>
        public static string Html(List<LedgerEntry> entries, int bad, DateTime now)
        {
            DateTime from = now.Date.AddDays(1 - Days);
            List<Span> spans = Spans(entries, from, now);
            LedgerTotals t = Total(spans);
            Func<string, string> H = WebUtility.HtmlEncode;
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>").Append(H(L.T("ExitLock 保护报告", "ExitLock protection report"))).Append("</title>");
            sb.Append("<style>body{font:14px/1.5 'Segoe UI','Microsoft YaHei',sans-serif;max-width:860px;margin:32px auto;padding:0 16px;color:#1b1b1b}" +
                      "h1{font-size:22px;margin:0 0 4px}p.sub{color:#555;margin:0 0 20px}.cards{display:flex;flex-wrap:wrap;gap:12px;margin:0 0 20px}" +
                      ".card{border:1px solid #ddd;border-radius:8px;padding:10px 14px;min-width:150px}.card b{display:block;font-size:20px}" +
                      "table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:6px 8px;border-bottom:1px solid #eee}th{color:#555;font-weight:600}" +
                      ".ok{color:#1a7f37}.bad{color:#c62828}.muted{color:#777}</style></head><body>");
            sb.Append("<h1>").Append(H(L.T("ExitLock 保护报告", "ExitLock protection report"))).Append("</h1>");
            sb.Append("<p class=\"sub\">").Append(H(from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " – " + now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
                L.T("。由守护服务（系统账户）记录，每 10 分钟至少一行，状态变化立即记录；不含 IP 和节点名称。", ". Recorded by the guard service (system account): a line at least every 10 minutes and at once when the state changes; no IPs or node names."))).Append("</p>");
            string chain = entries.Count == 0 ? L.T("还没有记录", "Nothing recorded yet")
                : bad < 0 ? L.T("完整：没有被改动或删除的行", "Whole: no line was changed or taken out")
                : L.T("不完整：第 " + (bad + 1) + " 行起与前面对不上（被改动、删除或文件损坏）", "Broken from line " + (bad + 1) + " on (a line changed, taken out, or the file damaged)");
            sb.Append("<div class=\"cards\">");
            Action<string, string, string> card = (title, value, cls) =>
                sb.Append("<div class=\"card\"><span class=\"muted\">").Append(H(title)).Append("</span><b class=\"").Append(cls).Append("\">").Append(H(value)).Append("</b></div>");
            card(L.T("保护生效", "Protection in place"), Math.Round(t.Share * 100, 1).ToString(CultureInfo.InvariantCulture) + "%", t.Open > 0 ? "bad" : "ok");
            card(L.T("规则未生效", "Filters not on"), t.OpenCount == 0 ? L.T("0 次", "never") : t.OpenCount + L.T(" 次，最长 ", " times, longest ") + Dur(t.OpenLongest), t.Open > 0 ? "bad" : "ok");
            card(L.T("内核掉线（断网，未泄漏）", "Core down (cut off, no leak)"), Dur(t.CoreDown), "");
            card(L.T("暂停 / 关闭保护", "Paused / turned off"), Dur(t.Paused) + " / " + Dur(t.Off), "");
            card(L.T("无记录（关机、睡眠）", "No record (off, asleep)"), Dur(t.None), "muted");
            card(L.T("记录完整性", "Ledger"), chain, bad < 0 ? "ok" : "bad");
            sb.Append("</div>");
            sb.Append("<table><tr><th>").Append(H(L.T("日期", "Day"))).Append("</th><th>").Append(H(L.T("保护中", "Protected"))).Append("</th><th>")
              .Append(H(L.T("内核掉线", "Core down"))).Append("</th><th>").Append(H(L.T("规则未生效", "Filters not on"))).Append("</th><th>")
              .Append(H(L.T("暂停", "Paused"))).Append("</th><th>").Append(H(L.T("关闭", "Off"))).Append("</th><th>").Append(H(L.T("无记录", "No record"))).Append("</th></tr>");
            for (int i = 0; i < Days; i++)
            {
                DateTime day = now.Date.AddDays(-i);
                LedgerTotals d = Total(Day(spans, day));
                sb.Append("<tr><td>").Append(H(HistoryView.DayName(day))).Append("</td><td>").Append(H(Dur(d.On))).Append("</td><td>").Append(H(Dur(d.CoreDown)))
                  .Append("</td><td class=\"").Append(d.Open > 0 ? "bad" : "").Append("\">").Append(H(d.Open > 0 ? d.OpenCount + L.T(" 次，", " times, ") + Dur(d.Open) : "0"))
                  .Append("</td><td>").Append(H(Dur(d.Paused))).Append("</td><td>").Append(H(Dur(d.Off))).Append("</td><td class=\"muted\">").Append(H(Dur(d.None))).Append("</td></tr>");
            }
            sb.Append("</table></body></html>");
            return sb.ToString();
        }

        /// <summary>Writes the report into the data folder and returns its path; null when there is no ledger yet.</summary>
        public static string WriteReport(string dir, DateTime now)
        {
            int bad;
            List<LedgerEntry> entries = Parse(ReadAll(dir), out bad);
            if (entries.Count == 0) return null;
            string path = Path.Combine(Paths.DataDir, "protection-report.html");
            File.WriteAllText(path, Html(entries, bad, now), new UTF8Encoding(false));
            return path;
        }
    }
}

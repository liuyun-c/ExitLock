using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: the protection ledger (Ledger.cs) read back: the chain, edits and
        /// deletions found, the stretches after each line (gaps, stop and suspend), and the totals.
        /// </summary>
        static void LedgerChecks(Action<bool, string> check)
        {
            DateTime t0 = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
            var lines = new List<string>();
            string prev = Ledger.Genesis;
            Action<int, string, string, string> add = (min, state, core, why) =>
            {
                string l = Ledger.Line(prev, t0.AddMinutes(min), state, core, why);
                prev = l.Substring(l.LastIndexOf('|') + 1);
                lines.Add(l);
            };
            add(0, "on", "up", "start");     // 0-10 on
            add(10, "on", "up", "beat");     // 10-12 on
            add(12, "open", "-", "change");  // 12-15 open (3 min)
            add(15, "on", "down", "change"); // 15-20 core down
            add(20, "on", "up", "change");   // 20-30 on
            add(30, "paused", "-", "change");// 30-40 paused
            add(40, "on", "up", "change");   // 40-41 on
            add(41, "on", "up", "suspend");  // 41-100 nothing recorded
            add(100, "on", "up", "resume");  // 100-111 on, 111-200 nothing (gap longer than a beat plus a minute)
            add(200, "off", "-", "change");  // 200-210 off
            add(210, "on", "up", "stop");    // 210-240 nothing

            check(lines[0].StartsWith("2026-12-01T08:00:00Z|on|up|start|", StringComparison.Ordinal) && lines[0].Length == "2026-12-01T08:00:00Z|on|up|start|".Length + 32,
                  "ledger: a line is time|state|core|why|hash");
            check(Ledger.ChainHash("a", "b") == Ledger.ChainHash("a", "b") && Ledger.ChainHash("a", "b") != Ledger.ChainHash("b", "a") && Ledger.ChainHash("", "x").Length == 32,
                  "ledger: the chain hash depends on the line before");

            int bad;
            List<LedgerEntry> e = Ledger.Parse(lines, out bad);
            check(e.Count == 11 && bad == -1 && e[2].State == "open" && e[3].Core == "down" && e[7].Why == "suspend", "ledger: parse a whole chain");

            // edited: the open line said on instead
            var edited = new List<string>(lines);
            edited[2] = edited[2].Replace("|open|-|", "|on|up|");
            Ledger.Parse(edited, out bad);
            check(bad == 2, "ledger: an edited line breaks the chain at that line");
            // a line taken out
            var removed = new List<string>(lines);
            removed.RemoveAt(2);
            Ledger.Parse(removed, out bad);
            check(bad == 2, "ledger: a line taken out breaks the chain at the next line");
            // a line that is not one
            var junk = new List<string>(lines);
            junk.Insert(4, "hello");
            Ledger.Parse(junk, out bad);
            check(bad == 4, "ledger: a line that is not a ledger line breaks the chain");
            // an older file pruned: the first kept line's predecessor is taken as given
            Ledger.Parse(lines.GetRange(3, 8), out bad);
            check(bad == -1, "ledger: the first line kept needs no predecessor");
            // blank lines and CRLF leftovers are fine
            var spaced = new List<string>(lines);
            spaced.Insert(5, "");
            spaced[0] = spaced[0] + "\r";
            Ledger.Parse(spaced, out bad);
            check(bad == -1, "ledger: blank lines and line ends are skipped");

            DateTime from = t0.ToLocalTime(), to = t0.AddMinutes(240).ToLocalTime();
            LedgerTotals t = Ledger.Total(Ledger.Spans(e, from, to));
            Func<double, double, bool> near = (a, b) => Math.Abs(a - b) < 0.01;
            check(near(t.On, 10 + 2 + 10 + 1 + 11) && near(t.CoreDown, 5) && near(t.Open, 3) && t.OpenCount == 1 && near(t.OpenLongest, 3) &&
                  near(t.Paused, 10) && near(t.Off, 10) && near(t.Unknown, 0) && near(t.None, 59 + 89 + 30),
                  "ledger: minutes per state, gaps after suspend, stop and a missed beat count as no record (" +
                  t.On + "/" + t.CoreDown + "/" + t.Open + "/" + t.Paused + "/" + t.Off + "/" + t.None + ")");
            check(near(t.Share, (34.0 + 5) / (34 + 5 + 3)), "ledger: the share counts core down as protected and leaves paused and off out");
            check(near(new LedgerTotals().Share, 1), "ledger: no time meant protected is 100%");

            // a window that starts in the middle of a line's stretch
            LedgerTotals mid = Ledger.Total(Ledger.Spans(e, t0.AddMinutes(13).ToLocalTime(), t0.AddMinutes(16).ToLocalTime()));
            check(near(mid.Open, 2) && near(mid.CoreDown, 1) && near(mid.None, 0), "ledger: a window cuts the stretches at its ends");

            // the same totals through a day: everything in one local day unless it crosses midnight
            DateTime day = from.Date;
            LedgerTotals d = Ledger.Total(Ledger.Day(Ledger.Spans(e, day, day.AddDays(2)), day));
            LedgerTotals d2 = Ledger.Total(Ledger.Day(Ledger.Spans(e, day, day.AddDays(2)), day.AddDays(1)));
            check(near(d.On + d2.On, t.On) && near(d.Open + d2.Open, 3), "ledger: the days add up to the whole");

            string sum = Ledger.Summary(e, -1, to);
            check(sum.StartsWith("lines=11 chain=ok ", StringComparison.Ordinal) && sum.Contains(" open=3 openCount=1 "), "ledger: the summary line (" + sum + ")");
            string html = Ledger.Html(e, -1, to);
            check(html.StartsWith("<!DOCTYPE html>", StringComparison.Ordinal) && html.Contains("<table>") && html.Contains("92.9%") && !html.Contains("<script"),
                  "ledger: the report page");
            check(Ledger.Html(e, 2, to) != html, "ledger: a broken chain shows on the page");
        }

        /// <summary>
        /// ExitLock.exe --ledger-report &lt;dir&gt; &lt;nowLocal&gt; &lt;out.html&gt; &lt;out.txt&gt;: the report on the ledger files in
        /// dir (the guard dir, or a test's); out.txt gets the summary line ("lines=0" with no ledger).
        /// </summary>
        static int LedgerReportTest(string dir, string now, string html, string txt)
        {
            DateTime n = now == "-" ? DateTime.Now : DateTime.Parse(now, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal);
            int bad;
            List<LedgerEntry> e = Ledger.Parse(Ledger.ReadAll(dir), out bad);
            File.WriteAllText(html, Ledger.Html(e, bad, n), new UTF8Encoding(false));
            File.WriteAllText(txt, Ledger.Summary(e, bad, n), new UTF8Encoding(false));
            return e.Count > 0 && bad < 0 ? 0 : 1;
        }
    }
}

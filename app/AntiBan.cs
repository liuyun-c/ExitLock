using System;
using System.Collections.Generic;
using System.Linq;

namespace ExitLock
{
    /// <summary>One thing the 防封体检 weighs: an overview row's mark, what it says, and how much it counts.</summary>
    sealed class AntiBanItem
    {
        public string Key = "", Label = "", Text = "";
        public Mark Mark;
        public int Weight;   // what a ✗ takes off the 100; a ! takes half
    }

    sealed class AntiBanResult
    {
        public int Score = -1;          // -1: nothing checked yet
        public int Checked, Unknown;    // items with a result, items still waiting or not checked
        public Mark Mark = Mark.None;
        public string Grade = "";
        public List<AntiBanItem> Fixes = new List<AntiBanItem>(); // what takes points off, the most first
    }

    /// <summary>
    /// The 防封体检: one score out of 100 from what the overview already checks (leaks first, then
    /// the IP, then what the browser tells the site), and the order to fix things in. It adds no
    /// lookups of its own.
    /// </summary>
    static class AntiBan
    {
        // what a ✗ takes off: a leak shows the real IP, so it outweighs everything else together
        public const int Leak = 40, AiLeak = 30, DnsLeak = 30, RtcLeak = 30, IpType = 20,
                         Reputation = 15, TimeZone = 15, AiExits = 15, Language = 10, Location = 10;

        public static int Penalty(AntiBanItem i)
        {
            if (i == null) return 0;
            return i.Mark == Mark.Fail ? i.Weight : i.Mark == Mark.Warn ? (i.Weight + 1) / 2 : 0;
        }

        /// <summary>The score and the fix list (tested).</summary>
        public static AntiBanResult Compute(IEnumerable<AntiBanItem> items)
        {
            var r = new AntiBanResult();
            int off = 0;
            foreach (AntiBanItem i in items ?? Enumerable.Empty<AntiBanItem>())
            {
                if (i == null) continue;
                if (i.Mark == Mark.None || i.Mark == Mark.Wait) { r.Unknown++; continue; }
                r.Checked++;
                int p = Penalty(i);
                if (p > 0) { off += p; r.Fixes.Add(i); }
            }
            if (r.Checked == 0) return r;
            // the most first; a ✗ before a ! of the same weight; the overview's order otherwise (stable sort)
            r.Fixes = r.Fixes.Select((f, n) => new { f, n }).OrderByDescending(t => Penalty(t.f)).ThenBy(t => t.f.Mark == Mark.Fail ? 0 : 1).ThenBy(t => t.n).Select(t => t.f).ToList();
            r.Score = Math.Max(0, 100 - off);
            bool leak = r.Fixes.Any(f => f.Mark == Mark.Fail && f.Weight >= AiLeak);
            if (leak) r.Score = Math.Min(r.Score, 49); // a leak is never 一般 or better, whatever else is right
            if (r.Score >= 90) { r.Mark = Mark.Ok; r.Grade = L.T("很好", "Very good"); }
            else if (r.Score >= 75) { r.Mark = Mark.Info; r.Grade = L.T("良好", "Good"); }
            else if (r.Score >= 50) { r.Mark = Mark.Warn; r.Grade = L.T("一般", "Fair"); }
            else { r.Mark = Mark.Fail; r.Grade = L.T("较差", "Poor"); }
            return r;
        }

        /// <summary>IPPure's risk score as a mark: under 30 ✓, under its risky line !, else ✗; None when there is none.</summary>
        public static Mark PureMark(int score)
        {
            if (score < 0) return Mark.None;
            return score < 30 ? Mark.Ok : score < IpPure.RiskyScore ? Mark.Warn : Mark.Fail;
        }

        /// <summary>ip.net.coffee's Claude trust score as a mark: 50 and up ✓, 25 and up !, else ✗.</summary>
        public static Mark TrustMark(int score)
        {
            if (score < 0) return Mark.None;
            return score >= 50 ? Mark.Ok : score >= 25 ? Mark.Warn : Mark.Fail;
        }

        /// <summary>The card's first line.</summary>
        public static string Headline(AntiBanResult r)
        {
            if (r == null || r.Score < 0) return L.T("等待检查完成后评分", "Scored once the checks are in");
            string s = r.Score + " / 100 · " + r.Grade;
            if (r.Fixes.Count == 0) s += L.T("，没有需要处理的项目", ", nothing to fix");
            else s += L.T("，建议先处理：", "; fix these first:");
            if (r.Unknown > 0) s += "\n" + L.T(r.Unknown + " 项尚未检查，未计入评分", r.Unknown + (r.Unknown == 1 ? " item" : " items") + " not checked yet, left out of the score");
            return s;
        }

        /// <summary>A fix's line: the row's name and the first line of what it says, with what it costs.</summary>
        public static string FixLine(AntiBanItem f)
        {
            string text = (f.Text ?? "").Split('\n')[0].Trim();
            return f.Label + L.T("：", ": ") + text + L.T("（−" + Penalty(f) + " 分）", " (−" + Penalty(f) + ")");
        }
    }
}

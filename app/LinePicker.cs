using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExitLock
{
    /// <summary>One way out tried a few times: a jump (and a residential behind it), and each try's latency (null: failed).</summary>
    sealed class LineTrial
    {
        public string Jump = "", Exit = "";
        public readonly List<int?> Ms = new List<int?>();
        public int Ok { get { return Ms.Count(m => m.HasValue); } }
        public int Median
        {
            get
            {
                List<int> ok = Ms.Where(m => m.HasValue).Select(m => m.Value).OrderBy(m => m).ToList();
                return ok.Count == 0 ? int.MaxValue : ok[(ok.Count - 1) / 2];
            }
        }
    }

    /// <summary>What <see cref="LinePicker.Run"/> found and did.</summary>
    sealed class LinePick
    {
        public LineTrial Best;
        public readonly List<LineTrial> Trials = new List<LineTrial>();
        public int JumpsTried, ExitsTried;
        public bool Reordered, ExitSelected, OutOfTime;
        public string Error;

        /// <summary>For the wizard's step and the log: no node text, only the profile's names.</summary>
        public string Text
        {
            get
            {
                if (Error != null) return L.T("未比较线路：", "Lines not compared: ") + Error;
                if (Best == null) return L.T("比较了 " + Trials.Count + " 条线路，都没有连通；保持原来的顺序", "Compared " + Trials.Count + " lines, none got through; the order stays");
                string line = (Best.Exit.Length > 0 ? L.T("跳板「", "jump \"") + Best.Jump + L.T("」→ 住宅「", "\" → residential \"") + Best.Exit + L.T("」", "\"") : L.T("跳板「", "jump \"") + Best.Jump + L.T("」", "\""));
                return L.T("比较了 " + Trials.Count + " 条线路，选用 ", "Compared " + Trials.Count + " lines, using ") + line +
                       L.T("（" + Best.Ok + "/" + Best.Ms.Count + " 次连通，延迟约 " + Best.Median + " ms）", " (" + Best.Ok + "/" + Best.Ms.Count + " got through, about " + Best.Median + " ms)") +
                       (OutOfTime ? L.T("；时间有限，未全部比较", "; short of time, not all compared") : "");
            }
        }
    }

    /// <summary>
    /// 一个框就能用, the second half: once the built-in core is up with what was pasted (before protection is
    /// turned on), the jumps (and the residentials behind them) are compared through the core, a few tries
    /// each, and the steadiest way out goes first: the jump to the top of the jump order (跳板自动切换 uses the
    /// first that works, in that order), the residential selected in the exit group (the core keeps the
    /// selection). Nothing is compared with only one way out. Off the UI thread.
    /// </summary>
    static class LinePicker
    {
        public const int Tries = 3;
        /// <summary>At most this many jumps are compared behind the residentials (the fastest of a first quick look).</summary>
        public const int MaxJumps = 4;

        /// <summary>
        /// The steadiest: the most tries that got through, then the lower median latency, then the earlier one
        /// (the order pasted). Null when none got through at all.
        /// </summary>
        public static LineTrial Pick(IList<LineTrial> trials)
        {
            LineTrial best = null;
            foreach (LineTrial t in trials)
            {
                if (t.Ok == 0) continue;
                if (best == null || t.Ok > best.Ok || (t.Ok == best.Ok && t.Median < best.Median)) best = t;
            }
            return best;
        }

        /// <summary>The jumps worth comparing behind the residentials: the ones a first look reached, fastest first, at most <see cref="MaxJumps"/>.</summary>
        public static List<string> Shortlist(IList<string> jumps, IList<int?> firstLook)
        {
            return jumps.Select((j, i) => new { j, ms = i < firstLook.Count ? firstLook[i] : null, i })
                        .Where(x => x.ms.HasValue).OrderBy(x => x.ms.Value).ThenBy(x => x.i)
                        .Take(MaxJumps).Select(x => x.j).ToList();
        }

        public static LinePick Run(string profilePath, TimeSpan budget, Action<string> progress)
        {
            var pick = new LinePick();
            DateTime deadline = DateTime.UtcNow + budget;
            ProfileEditor ed;
            try { ed = ProfileEditor.Load(profilePath); }
            catch (Exception e) { pick.Error = e.Message; return pick; }
            if (ed.Problem != null) { pick.Error = ed.Problem; return pick; }
            List<string> jumps = ed.JumpGroup != null && ed.JumpProblem == null ? ed.JumpOrder : new List<string>();
            List<string> exits = ed.Chain ? ed.Exits.Select(x => x.Name).ToList() : new List<string>();
            if (jumps.Count < 2 && exits.Count < 2) return pick; // one way out: nothing to compare
            pick.ExitsTried = exits.Count;

            // first look: every jump once, at the same time (as 测速 does)
            List<string> shortlist = jumps;
            if (jumps.Count >= 2)
            {
                if (progress != null) progress(L.T("正在测试 " + jumps.Count + " 个跳板…", "Testing " + jumps.Count + " jumps…"));
                List<int?> first = AllAtOnce(jumps, j => Delay(j));
                shortlist = Shortlist(jumps, first);
                if (shortlist.Count == 0) { pick.Error = L.T("没有跳板连通", "no jump got through"); return pick; }
            }

            if (exits.Count == 0)
            {
                // 只用跳板: the shortlisted jumps, a few more tries each
                foreach (string j in shortlist) pick.Trials.Add(new LineTrial { Jump = j });
                for (int k = 0; k < Tries - 1 && DateTime.UtcNow < deadline; k++)
                {
                    List<int?> ms = AllAtOnce(shortlist, j => Delay(j));
                    for (int i = 0; i < shortlist.Count; i++) pick.Trials[i].Ms.Add(ms[i]);
                }
                pick.JumpsTried = shortlist.Count;
            }
            else
            {
                // each shortlisted jump in turn (the jump group's selection is the core's one at a time), every
                // residential behind it at the same time; the selection from before put back afterwards
                List<string> all;
                string before = ed.JumpGroup != null ? CoreApi.GroupNow(ed.JumpGroup, out all) : null;
                try
                {
                    foreach (string j in shortlist)
                    {
                        if (DateTime.UtcNow >= deadline) { pick.OutOfTime = true; break; }
                        if (progress != null) progress(L.T("正在测试经跳板「" + j + "」到住宅的线路…", "Testing the lines through jump \"" + j + "\"…"));
                        if (shortlist.Count > 1 || jumps.Count > 1)
                        {
                            string err = CoreApi.Select(ed.JumpGroup, j);
                            if (err != null) { pick.Error = err; break; }
                        }
                        var row = exits.Select(x => new LineTrial { Jump = j, Exit = x }).ToList();
                        for (int k = 0; k < Tries; k++)
                        {
                            List<int?> ms = AllAtOnce(exits, x => Delay(x));
                            for (int i = 0; i < exits.Count; i++) row[i].Ms.Add(ms[i]);
                        }
                        pick.Trials.AddRange(row);
                        pick.JumpsTried++;
                    }
                }
                finally
                {
                    if (before != null && (shortlist.Count > 1 || jumps.Count > 1)) CoreApi.Select(ed.JumpGroup, before);
                }
                if (pick.Error != null) return pick;
            }

            pick.Best = Pick(pick.Trials);
            if (pick.Best == null) return pick;
            try
            {
                if (jumps.Count >= 2 && jumps[0] != pick.Best.Jump)
                {
                    ed.MoveJump(pick.Best.Jump, 0);
                    AtomicFile.WriteAllBytes(profilePath, ed.ToBytes());
                    string err = CoreHost.ApplyProfile(profilePath, null);
                    if (err != null) { pick.Error = err; return pick; }
                    pick.Reordered = true;
                }
                if (exits.Count >= 2)
                {
                    string err = CoreApi.Select(ed.ExitGroup, pick.Best.Exit);
                    if (err != null) { pick.Error = err; return pick; }
                    pick.ExitSelected = true;
                }
            }
            catch (Exception e) { pick.Error = e.Message; }
            return pick;
        }

        static int? Delay(string proxy)
        {
            string error;
            return CoreApi.Delay(proxy, out error);
        }

        static List<int?> AllAtOnce(IList<string> names, Func<string, int?> f)
        {
            Task<int?>[] tasks = names.Select(n => Task.Run(() => f(n))).ToArray();
            Task.WaitAll(tasks);
            return tasks.Select(t => t.Result).ToList();
        }
    }
}

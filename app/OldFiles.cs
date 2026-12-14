using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ExitLock
{
    /// <summary>
    /// Files ExitLock leaves behind on each change or run, kept to the newest <see cref="Keep"/> of each
    /// kind: the profile's backups (&lt;profile&gt;.bak-yyyyMMdd-HHmmss, per profile; profiles.yaml's in the
    /// data folder) and the run logs (runs\run-&lt;key&gt;-yyyyMMdd-HHmmss.log, per key). Best effort: a file
    /// that cannot be deleted stays, and nothing here ever throws.
    /// </summary>
    static class OldFiles
    {
        public const int Keep = 20;

        static readonly Regex Stamped = new Regex(@"^(.+)-(\d{8}-\d{6})(\.log)?$");

        /// <summary>
        /// Which of <paramref name="names"/> (file names, no folder) to delete: per kind (the name without its
        /// yyyyMMdd-HHmmss stamp), all but the newest <paramref name="keep"/>; never <paramref name="current"/>,
        /// and never a name without a stamp.
        /// </summary>
        public static List<string> Excess(IEnumerable<string> names, int keep, string current = null)
        {
            var drop = new List<string>();
            var stamped = new List<KeyValuePair<string, string>>(); // kind, name
            foreach (string n in names ?? new string[0])
            {
                Match m = Stamped.Match(n ?? "");
                if (m.Success) stamped.Add(new KeyValuePair<string, string>(m.Groups[1].Value + m.Groups[3].Value, n));
            }
            foreach (var kind in stamped.GroupBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                // the stamp sorts by time: the newest first
                foreach (string n in kind.Select(p => p.Value).OrderByDescending(n => Stamped.Match(n).Groups[2].Value, StringComparer.Ordinal)
                             .ThenByDescending(n => n, StringComparer.Ordinal).Skip(Math.Max(0, keep)))
                    if (!string.Equals(n, current, StringComparison.OrdinalIgnoreCase)) drop.Add(n);
            }
            return drop;
        }

        /// <summary>The backups of <paramref name="file"/> next to it (&lt;file&gt;.bak-&lt;stamp&gt;): the newest <see cref="Keep"/> stay.</summary>
        public static void PruneBackups(string file)
        {
            try
            {
                string dir = Path.GetDirectoryName(file);
                if (string.IsNullOrEmpty(dir)) return;
                Prune(dir, Path.GetFileName(file) + ".bak-*", null);
            }
            catch (Exception e) { App.Log("old backups: " + e.Message); }
        }

        /// <summary>The run logs in runs\: the newest <see cref="Keep"/> of each action stay; never <paramref name="current"/> (a full path).</summary>
        public static void PruneRuns(string current)
        {
            try { Prune(Paths.RunsDir, "run-*.log", current == null ? null : Path.GetFileName(current)); }
            catch (Exception e) { App.Log("old run logs: " + e.Message); }
        }

        static void Prune(string dir, string pattern, string current)
        {
            if (!Directory.Exists(dir)) return;
            List<string> names = Directory.GetFiles(dir, pattern).Select(Path.GetFileName).ToList();
            List<string> drop = Excess(names, Keep, current);
            int gone = 0;
            foreach (string n in drop)
            {
                try { File.Delete(Path.Combine(dir, n)); gone++; }
                catch { } // in use, or not ours to delete: left for next time
            }
            if (gone > 0) App.Log("deleted " + gone + " old file(s) " + pattern + " (the newest " + Keep + " kept)");
        }
    }
}

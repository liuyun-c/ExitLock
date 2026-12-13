using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ExitLock
{
    /// <summary>
    /// The file of a program known only by its name (a program protection stopped, for 直连程序).
    /// In this order: the path the watchdog logged; a running copy; the paths Windows keeps of
    /// programs (firewall rules, the programs this user ran, App Paths, the installed programs'
    /// icons); what a walk of the installed programs' folders found (<see cref="Search"/>, slow, so
    /// run apart); Windows' own program of that name. Only reads.
    /// </summary>
    static class AppFinder
    {
        /// <summary>Previews: these names are found at these paths, nothing else is looked up, and nothing is searched.</summary>
        public static Dictionary<string, string> Preview;

        static readonly object Gate = new object(), SearchGate = new object();
        static Dictionary<string, List<string>> _index;   // file name -> the paths Windows keeps, best first
        static List<string> _roots;                       // folders of installed programs, for the walk
        static DateTime _indexAt;
        static readonly Dictionary<string, Hit> _found = new Dictionary<string, Hit>(StringComparer.OrdinalIgnoreCase);
        static int _generation;

        sealed class Hit { public string Path; public DateTime At; }

        /// <summary>Changes each time a walk of the folders finished (what Locate returns may have changed).</summary>
        public static int Generation { get { return _generation; } }

        /// <summary>The program's file, or null. Fast: the walk of the folders is used only once it ran.</summary>
        public static string Locate(string exe, string logged)
        {
            string p = FromDevicePath(logged);
            if (p != null && DirectApps.Exists(p)) return File.Exists(p) ? RealCase(p) : p;
            if (!IsExeName(exe)) return null;
            if (Preview != null)
            {
                string v;
                return Preview.TryGetValue(exe, out v) ? v : null;
            }
            p = Running(exe);
            if (p != null) return p;
            p = Known(exe);
            if (p != null) return p;
            lock (Gate)
            {
                Hit h;
                if (_found.TryGetValue(exe, out h) && h.Path != null && File.Exists(h.Path)) return h.Path;
            }
            foreach (string dir in new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
            {
                string w = Path.Combine(dir, exe);
                if (File.Exists(w)) return w;
            }
            return null;
        }

        /// <summary>A program file's name (not System, not a path).</summary>
        public static bool IsExeName(string exe)
        {
            return !string.IsNullOrEmpty(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && exe.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        /// <summary>Whether the folders were walked for this name lately (so a null from Locate is final).</summary>
        public static bool Searched(string exe)
        {
            if (Preview != null) return true;
            lock (Gate)
            {
                Hit h;
                return _found.TryGetValue(exe, out h) && (DateTime.UtcNow - h.At).TotalMinutes < 10;
            }
        }

        /// <summary><see cref="Search"/> on the thread pool, then <paramref name="done"/> (on that thread).</summary>
        public static void SearchAsync(IEnumerable<string> names, Action done)
        {
            List<string> list = names.Where(n => IsExeName(n) && !Searched(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Search(list); }
                catch (Exception e) { App.Log("program search: " + e.Message); }
                if (done != null) done();
            });
        }

        /// <summary>
        /// Walks the installed programs' folders (5 levels deep, a bounded number of folders) for
        /// these file names; where one is found more than once, the newest file counts.
        /// </summary>
        public static void Search(IEnumerable<string> names)
        {
            if (Preview != null) return;
            lock (SearchGate)
            {
                var want = new HashSet<string>(names.Where(n => IsExeName(n) && !Searched(n)), StringComparer.OrdinalIgnoreCase);
                if (want.Count == 0) return;
                Index();
                List<string> roots;
                lock (Gate) roots = _roots;
                var hits = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                int budget = 40000;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                foreach (string root in roots)
                {
                    if (budget <= 0) break;
                    Walk(root, want, hits, ref budget);
                }
                lock (Gate)
                {
                    foreach (string n in want)
                    {
                        List<string> l;
                        string best = hits.TryGetValue(n, out l) ? l.OrderByDescending(WriteTime).First() : null;
                        _found[n] = new Hit { Path = best, At = DateTime.UtcNow };
                    }
                }
                Interlocked.Increment(ref _generation);
                App.Log("program search: " + want.Count + " name(s), " + hits.Count + " found, " + roots.Count + " folders, " + (40000 - Math.Max(0, budget)) +
                        " dirs, " + watch.ElapsedMilliseconds + " ms");
            }
        }

        static DateTime WriteTime(string f)
        {
            try { return File.GetLastWriteTimeUtc(f); }
            catch { return DateTime.MinValue; }
        }

        static void Walk(string root, HashSet<string> want, Dictionary<string, List<string>> hits, ref int budget)
        {
            var queue = new Queue<KeyValuePair<string, int>>();
            queue.Enqueue(new KeyValuePair<string, int>(root, 0));
            int local = 4000;
            while (queue.Count > 0 && budget > 0 && local > 0)
            {
                KeyValuePair<string, int> d = queue.Dequeue();
                budget--;
                local--;
                try
                {
                    foreach (string f in Directory.EnumerateFiles(d.Key, "*.exe"))
                    {
                        string n = Path.GetFileName(f);
                        if (!want.Contains(n)) continue;
                        List<string> l;
                        if (!hits.TryGetValue(n, out l)) hits[n] = l = new List<string>();
                        l.Add(f);
                    }
                    if (d.Value >= 5) continue;
                    foreach (string sub in Directory.EnumerateDirectories(d.Key))
                    {
                        // junctions and links lead elsewhere (or back)
                        try { if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue; }
                        catch { continue; }
                        queue.Enqueue(new KeyValuePair<string, int>(sub, d.Value + 1));
                    }
                }
                catch { }
            }
        }

        /// <summary>The first existing path Windows keeps for this file name, or null.</summary>
        static string Known(string exe)
        {
            List<string> l;
            return Index().TryGetValue(exe, out l) ? l.FirstOrDefault(File.Exists) : null;
        }

        /// <summary>The paths Windows keeps of programs, by file name (read again after 2 minutes); and the folders to walk.</summary>
        static Dictionary<string, List<string>> Index()
        {
            lock (Gate)
                if (_index != null && (DateTime.UtcNow - _indexAt).TotalMinutes < 2) return _index;
            var idx = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var roots = new List<string>();
            Action<string> add = raw =>
            {
                string p = Clean(raw);
                if (p == null || !p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
                string n = Path.GetFileName(p);
                List<string> l;
                if (!idx.TryGetValue(n, out l)) idx[n] = l = new List<string>();
                if (!l.Contains(p, StringComparer.OrdinalIgnoreCase)) l.Add(p);
                roots.Add(Path.GetDirectoryName(p));
            };
            // 1. Firewall rules: programs that asked to accept connections, or that their installer allowed.
            Values(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules", (name, value) =>
            {
                string s = value as string;
                int i = s == null ? -1 : s.IndexOf("|App=", StringComparison.OrdinalIgnoreCase);
                if (i < 0) return;
                int j = s.IndexOf('|', i + 5);
                add(j < 0 ? s.Substring(i + 5) : s.Substring(i + 5, j - i - 5));
            });
            // 2. The programs this user ran (the compatibility assistant's list, and the shell's names for them).
            Values(Registry.CurrentUser, @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store", (name, value) => add(name));
            Values(Registry.CurrentUser, @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache", (name, value) =>
            {
                int k = name.LastIndexOf(".exe.", StringComparison.OrdinalIgnoreCase);
                if (k > 0) add(name.Substring(0, k + 4));
            });
            // 3. App Paths, and the installed programs: their icons, their folders (to walk).
            foreach (RegistryKey hive in Hives())
            {
                using (hive)
                {
                    Keys(hive, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", k => add(k.GetValue(null) as string));
                    foreach (string un in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                        Keys(hive, un, k =>
                        {
                            add(k.GetValue("DisplayIcon") as string);
                            string dir = Clean(k.GetValue("InstallLocation") as string);
                            if (dir != null) roots.Add(dir);
                            string u = Clean(k.GetValue("UninstallString") as string);
                            if (u != null && u.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) roots.Add(Path.GetDirectoryName(u));
                        });
                }
            }
            List<string> walk = Roots(roots);
            lock (Gate)
            {
                _index = idx;
                _roots = walk;
                _indexAt = DateTime.UtcNow;
            }
            return idx;
        }

        /// <summary>HKLM (64-bit view, so WOW6432Node is the 32-bit one) and HKCU.</summary>
        static IEnumerable<RegistryKey> Hives()
        {
            RegistryKey lm = null;
            try { lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default); }
            catch { }
            if (lm != null) yield return lm;
            RegistryKey cu = null;
            try { cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default); }
            catch { }
            if (cu != null) yield return cu;
        }

        static void Values(RegistryKey hive, string path, Action<string, object> each)
        {
            try
            {
                using (RegistryKey k = hive.OpenSubKey(path))
                    if (k != null)
                        foreach (string n in k.GetValueNames())
                        {
                            try { each(n, k.GetValue(n)); }
                            catch { }
                        }
            }
            catch { }
        }

        static void Keys(RegistryKey hive, string path, Action<RegistryKey> each)
        {
            try
            {
                using (RegistryKey k = hive.OpenSubKey(path))
                    if (k != null)
                        foreach (string n in k.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey s = k.OpenSubKey(n))
                                    if (s != null) each(s);
                            }
                            catch { }
                        }
            }
            catch { }
        }

        /// <summary>A path as the registry has it (quotes, %vars%, an icon's ",0", arguments after the .exe) as a plain full path, or null.</summary>
        static string Clean(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = Environment.ExpandEnvironmentVariables(raw.Trim());
            if (s.StartsWith("\""))
            {
                int q = s.IndexOf('"', 1);
                s = q > 0 ? s.Substring(1, q - 1) : s.Substring(1);
            }
            else
            {
                int e = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (e > 0) s = s.Substring(0, e + 4);                 // "...\x.exe,0", "...\x.exe /uninstall"
                else
                {
                    int c = s.LastIndexOf(',');
                    if (c > 2) s = s.Substring(0, c);
                }
            }
            s = s.Trim().TrimEnd('\\');
            if (s.Length < 4 || s[1] != ':' || s[2] != '\\' || s.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            return s;
        }

        /// <summary>The folders to walk: no Windows, no drive or shared top folders (Program Files and the like), none inside another.</summary>
        static List<string> Roots(List<string> raw)
        {
            var never = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Environment.SpecialFolder f in new[]
            {
                Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonProgramFiles,
                Environment.SpecialFolder.CommonProgramFilesX86, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop,
                Environment.SpecialFolder.MyDocuments,
            })
            {
                string p = Environment.GetFolderPath(f);
                if (!string.IsNullOrEmpty(p)) never.Add(p.TrimEnd('\\'));
            }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local)) never.Add(Path.Combine(local, "Programs"));
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            var list = new List<string>();
            foreach (string r in raw.Where(r => !string.IsNullOrEmpty(r)).Select(r => r.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r => r.Length))
            {
                if (r.Length <= 3 || never.Contains(r) || (r + "\\").StartsWith(windows, StringComparison.OrdinalIgnoreCase)) continue;
                if (list.Any(o => r.StartsWith(o + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                if (!Directory.Exists(r)) continue;
                list.Add(r);
            }
            return list;
        }

        /// <summary>A WFP app id (\device\harddiskvolume3\program files\...) as a drive path; a drive path as it is; else null.</summary>
        public static string FromDevicePath(string device)
        {
            if (string.IsNullOrEmpty(device)) return null;
            if (device.Length > 3 && device[1] == ':' && device[2] == '\\') return device;
            if (!device.StartsWith(@"\device\", StringComparison.OrdinalIgnoreCase)) return null;
            var sb = new StringBuilder(1024);
            foreach (string root in Environment.GetLogicalDrives())
            {
                string drive = root.Substring(0, 2);
                sb.Length = 0;
                if (QueryDosDevice(drive, sb, sb.Capacity) == 0) continue;
                string target = sb.ToString();
                if (target.Length > 0 && device.Length > target.Length + 1 && device[target.Length] == '\\' &&
                    device.StartsWith(target, StringComparison.OrdinalIgnoreCase))
                    return drive + device.Substring(target.Length);
            }
            return null;
        }

        /// <summary>The path as the disk spells it (WFP gives it in lower case).</summary>
        static string RealCase(string path)
        {
            try
            {
                string root = Path.GetPathRoot(path);
                if (string.IsNullOrEmpty(root)) return path;
                string cur = root.ToUpperInvariant();
                foreach (string part in path.Substring(root.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] hit = Directory.GetFileSystemEntries(cur, part);
                    cur = hit.Length == 1 && string.Equals(Path.GetFileName(hit[0]), part, StringComparison.OrdinalIgnoreCase) ? hit[0] : Path.Combine(cur, part);
                }
                return cur;
            }
            catch { return path; }
        }

        /// <summary>The file of a running program by this name, or null (also for one this user cannot see).</summary>
        static string Running(string exe)
        {
            string want = Path.GetFileNameWithoutExtension(exe);
            foreach (int pid in Processes().Where(p => string.Equals(p.Key, want, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value))
            {
                IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    var sb = new StringBuilder(1024);
                    int n = sb.Capacity;
                    if (QueryFullProcessImageName(h, 0, sb, ref n) && string.Equals(Path.GetFileName(sb.ToString()), exe, StringComparison.OrdinalIgnoreCase))
                        return sb.ToString();
                }
                finally { CloseHandle(h); }
            }
            return null;
        }

        static List<KeyValuePair<string, int>> _procs;
        static DateTime _procsAt;

        /// <summary>The running processes' names and ids, read at most every 3 seconds (a page asks for many names at once).</summary>
        static List<KeyValuePair<string, int>> Processes()
        {
            lock (Gate)
                if (_procs != null && (DateTime.UtcNow - _procsAt).TotalSeconds < 3) return _procs;
            var list = new List<KeyValuePair<string, int>>();
            try
            {
                foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
                    using (p)
                    {
                        try { list.Add(new KeyValuePair<string, int>(p.ProcessName, p.Id)); }
                        catch { }
                    }
            }
            catch { }
            lock (Gate)
            {
                _procs = list;
                _procsAt = DateTime.UtcNow;
            }
            return list;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint QueryDosDevice(string deviceName, StringBuilder target, int max);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);
    }
}

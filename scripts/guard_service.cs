// ExitLock's guard service (ExitLockGuard): a Windows service, run as LocalSystem, that looks every
// 2 seconds whether protection still stands and, when it does not, runs the watchdog's own task
// (ExitLock) at once instead of waiting for its next minute.
//
//   * The kill switch's filters are gone or off (another program removed them), outside a pause:
//     the watchdog runs at once. The minute between two task runs was the only time a removed
//     filter could let traffic out.
//   * ExitLock's own core has been gone for 8 seconds (a crash): the watchdog runs and starts it
//     again. The 8 seconds leave a restart that ExitLock makes itself (quick.ps1, core_install.ps1)
//     to finish first, so it is not counted as a crash.
//   * A wake from sleep or a change of network address: one watchdog run a few seconds later.
//
// It decides nothing else: every repair is the watchdog's, through its task, so a pause, protection
// turned off (off.flag), a core that keeps crashing and a task that is disabled all work as before.
// While something stays wrong, runs come further apart (15 s, 30 s, 60 s, then every 2 minutes);
// the task's own minute keeps going beside it. It takes no request from any other program: it reads
// only files in the admin-only guard dir and the WFP state, and starts only that one task.
//
// C# 5 (the compiler Windows PowerShell 5.1 has): corehost.ps1 Build-GuardService compiles this file
// with wfp.cs into guard-service.exe in the guard dir.

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ExitLockService
{
    /// <summary>What one look saw.</summary>
    public sealed class Look
    {
        /// <summary>Protection turned off (off.flag): nothing to do.</summary>
        public bool Off;
        /// <summary>A pause runs (pause-until.txt): the filters are meant to be off.</summary>
        public bool Paused;
        /// <summary>The built-in core is the one guarded (core-host.txt kind=builtin).</summary>
        public bool Builtin;
        public bool CoreUp;
        /// <summary>The WFP state could be read.</summary>
        public bool FiltersKnown;
        public bool FiltersOn;
    }

    /// <summary>The service's decisions, on their own so the tests can call them.</summary>
    public static class Logic
    {
        public const string Name = "ExitLockGuard";
        public const string WatchdogTask = "ExitLock";
        public const int PollSeconds = 2;
        /// <summary>How long the core must be gone before it counts.</summary>
        public const int CoreGraceSeconds = 8;
        /// <summary>The least time between two runs this service starts.</summary>
        public const int MinGapSeconds = 5;
        /// <summary>The least time before a run for a wake or a network change.</summary>
        public const int EventGapSeconds = 20;
        public const int MaxWaitSeconds = 120;

        /// <summary>
        /// Why the watchdog has to run now: "filters" (protection is not on, outside a pause), "core"
        /// (the built-in core gone for CoreGraceSeconds), or "" (all right, or protection off).
        /// </summary>
        public static string Wrong(Look l, double coreGoneSeconds)
        {
            if (l == null || l.Off) return "";
            if (!l.Paused && l.FiltersKnown && !l.FiltersOn) return "filters";
            if (l.Builtin && !l.CoreUp && coreGoneSeconds >= CoreGraceSeconds) return "core";
            return "";
        }

        /// <summary>How long after the last run the next may start while it stays wrong: 0 for the first, then 15, 30, 60, 120 s.</summary>
        public static double WaitBefore(int streak)
        {
            if (streak <= 0) return 0;
            return Math.Min(MaxWaitSeconds, 15 * Math.Pow(2, Math.Min(streak, 10) - 1));
        }

        /// <summary>
        /// A watchdog run is due now. <paramref name="streak"/>: runs since it went wrong. <paramref name="asked"/>:
        /// a wake or a network change asks for one. A clock that went back counts as a long time ago.
        /// </summary>
        public static bool Due(string wrong, bool asked, DateTime now, DateTime lastRun, int streak)
        {
            double since = lastRun > now ? double.MaxValue : (now - lastRun).TotalSeconds;
            if (since < MinGapSeconds) return false;
            if (!string.IsNullOrEmpty(wrong) && since >= WaitBefore(streak)) return true;
            return asked && since >= EventGapSeconds;
        }

        /// <summary>A pause runs: pause-until.txt holds a time (UTC, round-trip) later than now and at most a day ahead, as the watchdog reads it.</summary>
        public static bool PauseActive(string text, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(text)) return false;
            DateTime until;
            if (!DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out until)) return false;
            until = until.ToUniversalTime();
            return until > nowUtc && until <= nowUtc.AddHours(24);
        }

        /// <summary>core-host.txt says the built-in core is guarded.</summary>
        public static bool IsBuiltin(string[] lines)
        {
            if (lines == null) return false;
            foreach (string l in lines) if (Regex.IsMatch(l, @"^\s*kind\s*=\s*builtin\s*$")) return true;
            return false;
        }

        /// <summary>The core's process names in core-host.txt (coreproc=, may repeat); exitlock-mihomo when it names none.</summary>
        public static string[] CoreProcs(string[] lines)
        {
            var list = new System.Collections.Generic.List<string>();
            if (lines != null)
            {
                foreach (string l in lines)
                {
                    Match m = Regex.Match(l, @"^\s*coreproc\s*=\s*([A-Za-z0-9._-]+)\s*$");
                    if (m.Success) list.Add(m.Groups[1].Value);
                }
            }
            if (list.Count == 0) list.Add("exitlock-mihomo");
            return list.ToArray();
        }

        // ------------------------------------------------------------ the protection ledger
        // ledger-YYYY-MM.log (UTC month) in the guard dir: one line when the state changes, and one every
        // BeatSeconds while it stays, so a stretch without lines is a stretch the PC was off, asleep or
        // without this service. Each line ends with a hash over the line before's hash and its own text:
        // a line changed or taken out by hand breaks the chain (an administrator could compute it all
        // again; it shows edits, it does not stop them). ExitLock's Ledger.cs reads it the same way.
        //   2026-12-18T17:20:00Z|on|up|beat|<32 hex>

        public const int BeatSeconds = 600;
        public const int LedgerMonthsKept = 3;
        public static readonly string Genesis = new string('0', 32);

        /// <summary>on (the filters are on), open (they are not, outside a pause), paused, off (protection turned off), unknown (WFP not read).</summary>
        public static string LedgerState(Look l)
        {
            if (l == null) return "unknown";
            if (l.Off) return "off";
            if (l.Paused) return "paused";
            if (!l.FiltersKnown) return "unknown";
            return l.FiltersOn ? "on" : "open";
        }

        /// <summary>up or down for the built-in core, - for another core or protection off.</summary>
        public static string LedgerCore(Look l)
        {
            if (l == null || l.Off || !l.Builtin) return "-";
            return l.CoreUp ? "up" : "down";
        }

        public static string ChainHash(string prev, string body)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] h = sha.ComputeHash(new UTF8Encoding(false).GetBytes((prev ?? "") + "\n" + body));
                var sb = new StringBuilder();
                for (int i = 0; i < 16; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        public static string LedgerLine(string prev, DateTime utc, string state, string core, string why)
        {
            string body = utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "|" + state + "|" + core + "|" + why;
            return body + "|" + ChainHash(prev, body);
        }

        public static string LedgerFile(DateTime utc)
        {
            return "ledger-" + utc.ToUniversalTime().ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".log";
        }

        /// <summary>The hash a line ends with; null when it does not end with one.</summary>
        public static string HashOf(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            int bar = line.LastIndexOf('|');
            string h = bar < 0 ? "" : line.Substring(bar + 1).Trim();
            return Regex.IsMatch(h, "^[0-9a-f]{32}$") ? h : null;
        }

        /// <summary>A line is due: the state or the core changed, BeatSeconds went by, or the clock went back.</summary>
        public static bool LedgerDue(string state, string core, string lastState, string lastCore, DateTime now, DateTime lastWrite)
        {
            if (state != lastState || core != lastCore) return true;
            if (lastWrite > now) return true;
            return (now - lastWrite).TotalSeconds >= BeatSeconds;
        }

        /// <summary>A ledger file to delete: older than the LedgerMonthsKept months up to <paramref name="nowUtc"/>'s.</summary>
        public static bool LedgerExpired(string fileName, DateTime nowUtc)
        {
            Match m = Regex.Match(fileName ?? "", @"^ledger-(\d{4})-(\d{2})\.log$");
            if (!m.Success) return false;
            int months = (nowUtc.Year * 12 + nowUtc.Month) - (int.Parse(m.Groups[1].Value) * 12 + int.Parse(m.Groups[2].Value));
            return months >= LedgerMonthsKept;
        }
    }

    public sealed class GuardService : ServiceBase
    {
        const string Guard = @"C:\Program Files\ExitLock";
        static readonly string LogFile = Path.Combine(Guard, "guard-service.log");
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        Timer _timer;
        readonly object _tick = new object();
        readonly object _askLock = new object();
        DateTime _askedAt = DateTime.MaxValue;
        string _askedWhy = "";
        DateTime _lastRun = DateTime.MinValue;
        int _streak;
        string _lastWrong = "";
        DateTime? _coreGoneSince;
        string _lastSaid = "";
        DateTime _hostTime = DateTime.MinValue;
        string[] _hostLines;
        readonly object _ledgerLock = new object();
        string _lgPrev, _lgState, _lgCore = "", _lgFile;
        DateTime _lgWrite = DateTime.MinValue;
        bool _lgResumed;

        public GuardService()
        {
            ServiceName = Logic.Name;
            CanHandlePowerEvent = true;
            CanShutdown = true;
            AutoLog = false;
        }

        protected override void OnStart(string[] args)
        {
            Log("started: looks every " + Logic.PollSeconds + " s, runs the " + Logic.WatchdogTask + " task when protection or the core is gone");
            NetworkChange.NetworkAddressChanged += OnAddressChanged;
            try { Ledger(See(DateTime.UtcNow), "start", true); }
            catch (Exception e) { Say("ledger: " + e.Message); }
            _timer = new Timer(Tick, null, 3000, Logic.PollSeconds * 1000);
        }

        protected override void OnStop()
        {
            NetworkChange.NetworkAddressChanged -= OnAddressChanged;
            Timer t = _timer;
            _timer = null;
            if (t != null)
            {
                using (var done = new ManualResetEvent(false))
                {
                    t.Dispose(done);
                    done.WaitOne(20000);
                }
            }
            LedgerAgain("stop");
            Log("stopped");
        }

        protected override void OnShutdown() { OnStop(); }

        protected override bool OnPowerEvent(PowerBroadcastStatus status)
        {
            if (status == PowerBroadcastStatus.ResumeAutomatic || status == PowerBroadcastStatus.ResumeSuspend)
            {
                _lgResumed = true;
                Ask("wake from sleep");
            }
            else if (status == PowerBroadcastStatus.Suspend) LedgerAgain("suspend");
            return true;
        }

        void OnAddressChanged(object sender, EventArgs e) { Ask("network address changed"); }

        /// <summary>One run a few seconds from now (a burst of events makes one).</summary>
        void Ask(string why)
        {
            lock (_askLock)
            {
                _askedAt = DateTime.UtcNow.AddSeconds(3);
                _askedWhy = why;
            }
        }

        void Tick(object state)
        {
            if (!Monitor.TryEnter(_tick)) return;
            try { Step(); }
            catch (Exception e) { Say("look failed: " + e.GetType().Name + ": " + e.Message); }
            finally { Monitor.Exit(_tick); }
        }

        void Step()
        {
            DateTime now = DateTime.UtcNow;
            Look l = See(now);
            try { bool resumed = _lgResumed; Ledger(l, resumed ? "resume" : "change", resumed); _lgResumed = false; }
            catch (Exception e) { Say("ledger: " + e.Message); }
            if (!l.Builtin || l.CoreUp) _coreGoneSince = null;
            else if (!_coreGoneSince.HasValue) _coreGoneSince = now;
            double gone = _coreGoneSince.HasValue ? (now - _coreGoneSince.Value).TotalSeconds : 0;
            string wrong = Logic.Wrong(l, gone);

            bool asked = false;
            string askedWhy = "";
            lock (_askLock)
            {
                if (l.Off) _askedAt = DateTime.MaxValue;
                else if (now >= _askedAt) { asked = true; askedWhy = _askedWhy; }
            }

            if (wrong != _lastWrong)
            {
                if (wrong == "filters") Log("the kill switch's filters are not on (outside a pause)");
                else if (wrong == "core") Log("the core has been gone for " + (int)gone + " s");
                else if (_lastWrong != "") Log("all right again (" + _streak + " watchdog run" + (_streak == 1 ? "" : "s") + ")");
                _lastWrong = wrong;
            }
            if (wrong == "") _streak = 0;

            if (!Logic.Due(wrong, asked, now, _lastRun, _streak)) return;
            string why = wrong != "" ? wrong : askedWhy;
            _lastRun = now;
            if (wrong != "") _streak++;
            if (asked) lock (_askLock) { if (_askedAt <= now) _askedAt = DateTime.MaxValue; }
            RunWatchdog(why);
        }

        Look See(DateTime now)
        {
            var l = new Look();
            l.Off = File.Exists(Path.Combine(Guard, "off.flag"));
            if (l.Off) return l;
            l.Paused = Logic.PauseActive(ReadText(Path.Combine(Guard, "pause-until.txt")), now);
            string[] host = HostLines();
            l.Builtin = Logic.IsBuiltin(host);
            if (l.Builtin)
            {
                foreach (string name in Logic.CoreProcs(host))
                {
                    Process[] ps = Process.GetProcessesByName(name);
                    if (ps.Length > 0) l.CoreUp = true;
                    foreach (Process p in ps) p.Dispose();
                }
            }
            try
            {
                ExitLockWfp.State s = ExitLockWfp.Guard.Read();
                l.FiltersKnown = s.Known;
                l.FiltersOn = s.On;
            }
            catch (Exception e) { Say("WFP state not read: " + e.Message); }
            return l;
        }

        /// <summary>core-host.txt, read again only when it changes.</summary>
        string[] HostLines()
        {
            string path = Path.Combine(Guard, "core-host.txt");
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) { _hostLines = null; _hostTime = DateTime.MinValue; return null; }
                if (_hostLines == null || fi.LastWriteTimeUtc != _hostTime)
                {
                    _hostLines = File.ReadAllLines(path);
                    _hostTime = fi.LastWriteTimeUtc;
                }
            }
            catch { }
            return _hostLines;
        }

        static string ReadText(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch { return null; }
        }

        /// <summary>Starts the watchdog's own task (a disabled or missing task stays so).</summary>
        void RunWatchdog(string why)
        {
            string schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            var psi = new ProcessStartInfo(schtasks, "/Run /TN " + Logic.WatchdogTask)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            try
            {
                using (Process p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(15000)) { Say("watchdog run (" + why + "): schtasks gave no answer in 15 s"); return; }
                    if (p.ExitCode == 0) Log("watchdog run (" + why + ")");
                    else Say("watchdog run (" + why + ") not started: schtasks exit " + p.ExitCode + " " + err.Trim());
                }
            }
            catch (Exception e) { Say("watchdog run (" + why + ") not started: " + e.Message); }
        }

        /// <summary>
        /// A ledger line for <paramref name="l"/> when one is due (always when <paramref name="force"/>); a line
        /// only for the time (BeatSeconds) is a "beat". The chain carries on from the newest file's last line.
        /// </summary>
        void Ledger(Look l, string why, bool force)
        {
            DateTime now = DateTime.UtcNow;
            string state = Logic.LedgerState(l), core = Logic.LedgerCore(l);
            lock (_ledgerLock)
            {
                bool changed = state != _lgState || core != _lgCore;
                if (!force && !Logic.LedgerDue(state, core, _lgState, _lgCore, now, _lgWrite)) return;
                if (!force && !changed && why == "change") why = "beat";
                Append(now, state, core, why);
            }
        }

        /// <summary>The last state again, with why (stop, suspend): the time after it has no record until the next line.</summary>
        void LedgerAgain(string why)
        {
            try
            {
                lock (_ledgerLock)
                {
                    if (_lgState == null) return;
                    Append(DateTime.UtcNow, _lgState, _lgCore, why);
                }
            }
            catch (Exception e) { Say("ledger: " + e.Message); }
        }

        void Append(DateTime now, string state, string core, string why)
        {
            string file = Logic.LedgerFile(now);
            if (_lgPrev == null) _lgPrev = LastLedgerHash();
            if (file != _lgFile) { Prune(now); _lgFile = file; }
            string line = Logic.LedgerLine(_lgPrev, now, state, core, why);
            File.AppendAllText(Path.Combine(Guard, file), line + "\r\n", Utf8);
            _lgPrev = Logic.HashOf(line);
            _lgState = state;
            _lgCore = core;
            _lgWrite = now;
        }

        /// <summary>The hash the newest ledger file ends with; Genesis when there is none.</summary>
        static string LastLedgerHash()
        {
            try
            {
                string[] files = Directory.GetFiles(Guard, "ledger-*.log");
                Array.Sort(files, StringComparer.Ordinal);
                for (int i = files.Length - 1; i >= 0; i--)
                {
                    string[] lines = File.ReadAllLines(files[i]);
                    for (int j = lines.Length - 1; j >= 0; j--)
                    {
                        if (lines[j].Trim().Length == 0) continue;
                        string h = Logic.HashOf(lines[j]);
                        return h ?? Logic.Genesis;
                    }
                }
            }
            catch { }
            return Logic.Genesis;
        }

        static void Prune(DateTime now)
        {
            try
            {
                foreach (string f in Directory.GetFiles(Guard, "ledger-*.log"))
                    if (Logic.LedgerExpired(Path.GetFileName(f), now)) File.Delete(f);
            }
            catch { }
        }

        /// <summary>A line, unless it is the same as the last one (a problem that stays is logged once).</summary>
        void Say(string m)
        {
            if (m == _lastSaid) return;
            Log(m);
        }

        void Log(string m)
        {
            _lastSaid = m;
            try
            {
                var fi = new FileInfo(LogFile);
                if (fi.Exists && fi.Length > 256 * 1024)
                {
                    File.Copy(LogFile, LogFile + ".old", true);
                    File.WriteAllText(LogFile, "", Utf8);
                }
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + m + "\r\n", Utf8);
            }
            catch { }
        }

        public static void Main()
        {
            ServiceBase.Run(new GuardService());
        }
    }
}

using System;

namespace ExitLock
{
    /// <summary>
    /// Keeps the running core in rule mode. The kill switch lets the core itself go anywhere (it reaches
    /// the nodes over the real network), so a core switched to direct or global mode (one click in Clash
    /// Verge's tray or main window, an edited config.yaml, any program calling its API) sends traffic out
    /// with the real IP while the filters stay on. The tray reads the mode with its local check (every
    /// 10 s, through the core's API: Clash Verge's named pipe or the built-in core's TCP port, as
    /// Verge.Call finds them) and sets it back to rule.
    /// </summary>
    static class CoreMode
    {
        public const string Rule = "rule";

        /// <summary>What to do about the mode just read.</summary>
        public enum Act { None, Fix, FixAndTell }

        static string _seen = Rule;                  // the mode at the last read
        static DateTime _told = DateTime.MinValue;   // the last balloon
        const int TellEveryMinutes = 10;             // a program that keeps switching it gets one balloon per 10 minutes

        /// <summary>
        /// A mode other than rule is set back each time it is read; only a change from the last read
        /// (<paramref name="seen"/>) is told and logged, so a core that refuses is not reported every 10 s.
        /// An unknown mode (the API did not answer) does nothing.
        /// </summary>
        public static Act Decide(string seen, string now)
        {
            if (string.IsNullOrEmpty(now) || now == Rule) return Act.None;
            return now == seen ? Act.Fix : Act.FixAndTell;
        }

        /// <summary>
        /// Reads the core's mode and sets it back to rule when it is not, while the filters are in place
        /// (the kill switch on and protection not switched off: paused or quit Clash Verge let traffic out
        /// anyway) and the TUN is up (the core runs). Returns the balloon to show (title, text), or null.
        /// Runs on the tray's local check thread, one call at a time.
        /// </summary>
        public static string[] Enforce(LocalState l)
        {
            if (l == null || !l.KillSwitchOn || l.OffFlag || !l.TunUp) return null;
            string now = Verge.ModeNow();
            if (now == null) return null;
            Act act = Decide(_seen, now);
            _seen = now;
            if (act == Act.None) return null;
            string err = Verge.SetMode(Rule);
            if (act == Act.Fix)
            {
                if (err == null) App.Log("core mode: " + now + " set back to rule");
                return null;
            }
            App.Log("core mode: the core was switched to " + now + "; " + (err == null ? "set back to rule" : "could not set it back: " + err));
            if ((DateTime.Now - _told).TotalMinutes < TellEveryMinutes) return null;
            _told = DateTime.Now;
            return Balloon(now, err);
        }

        static string Name(string mode)
        {
            if (mode == "direct") return L.T("直连模式（DIRECT）", "direct mode");
            if (mode == "global") return L.T("全局模式（GLOBAL）", "global mode");
            return mode;
        }

        /// <summary>The balloon's title and text for a core found in <paramref name="mode"/> (<paramref name="err"/>: why it could not be set back).</summary>
        static string[] Balloon(string mode, string err)
        {
            CoreHost h = CoreHost.Current;
            string core = h.IsBuiltin ? L.T("内置内核", "The built-in core") : CoreHost.For(L.T("Clash Verge 的内核", "Clash Verge's core"));
            // (a balloon shows about 255 characters: kept short)
            string what = core + L.T("被切换成了" + Name(mode) + "，流量可能绕过住宅出口用真实 IP 发出，断网保护拦不住。",
                                     " was switched to " + Name(mode) + ", which can send traffic out with the real IP past the kill switch.");
            if (err != null)
                return new[]
                {
                    L.T("内核不在规则模式，且未能改回", "The core is not in rule mode and could not be set back"),
                    what + L.T("\nExitLock 未能将它改回规则模式（", "\nExitLock could not set it back to rule mode (") + err + L.T("）。", ").") +
                        CoreHost.For(L.T("请在 Clash Verge 中切换回「规则」模式。", " Switch Clash Verge back to Rule."))
                };
            return new[]
            {
                L.T("内核已改回规则模式", "The core is back in rule mode"),
                what + L.T("\nExitLock 已将它改回规则模式。", "\nExitLock set it back to rule mode.") +
                    (h.IsBuiltin ? "" : CoreHost.For(L.T("请在 Clash Verge 中保持「规则」模式。", " Keep Clash Verge on Rule.")))
            };
        }
    }
}

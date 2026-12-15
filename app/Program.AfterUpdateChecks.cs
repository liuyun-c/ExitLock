using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: what 一键补齐 offers after an update (AfterUpdate.Decide: the watchdog's
        /// scripts, the browser policies, the profile and the built-in core's TUN mtu; never while protection is
        /// off, paused, not set up or waiting for 改用内置内核), and how a composed config without the
        /// mtu is found (CoreHost.TunMtuMissing).
        /// </summary>
        static void AfterUpdateChecks(Action<bool, string> check)
        {
            // protection on with everything in place: Chrome, Edge and one Firefox profile set
            Func<LocalState> good = () => new LocalState
            {
                Time = DateTime.Now, Deployed = true, TunUp = true, ServiceInstalled = true, ServiceRunning = true,
                Wfp = new ExitLockWfp.State { Known = true, SubLayer = true, Filters = 22, BootFilters = 22, Slots = 22, BlockAll = true },
                ChromeInstalled = true, EdgeInstalled = true, ChromeWebRtc = Browsers.Wanted, EdgeWebRtc = Browsers.Wanted,
                ChromeQuic = Browsers.QuicWanted, EdgeQuic = Browsers.QuicWanted, ChromeDoh = Browsers.DohWanted, EdgeDoh = Browsers.DohWanted,
                FirefoxProfiles = 1, FirefoxRelayOnly = 1, FirefoxTrrOff = 1,
            };
            check(good().KillSwitchOn && good().ProtectionOn, "after update: the sample is protected");
            check(AfterUpdate.Decide(good(), true, true, false) == null && AfterUpdate.Decide(good(), true, true, true) == null, "after update: nothing left, nothing offered");
            check(AfterUpdate.Decide(null, true, true, false) == null, "after update: no local state yet");

            LocalState l = good();
            l.HelpersOutdated = true;
            AfterUpdateNeeds n = AfterUpdate.Decide(l, true, true, false);
            check(n != null && n.Helpers && !n.Browsers && !n.ProfileStep && n.NeedsAdmin && n.Count == 1, "after update: the watchdog alone");
            l.ChromeQuic = null; // QuicAllowed missing (installed before 0.14.0): a speed setting, still fixed with the rest
            n = AfterUpdate.Decide(l, true, true, false);
            check(n != null && n.Helpers && n.Browsers && n.Count == 2, "after update: the watchdog and QuicAllowed");
            l.PendingProfile.Add("subscription rules");
            n = AfterUpdate.Decide(l, true, true, false);
            check(n != null && n.Count == 3 && n.ProfileStep && !n.Mtu && n.Profile.Count == 1 && n.Lines().Count == 3, "after update: all three");
            string all = n.Key;

            // without the release's scripts the elevated steps cannot run; another client's profile is its own
            n = AfterUpdate.Decide(l, false, true, false);
            check(n != null && !n.Helpers && !n.Browsers && !n.NeedsAdmin && n.ProfileStep && n.Count == 1 && n.Key != all, "after update: no scripts, the profile only");
            n = AfterUpdate.Decide(l, true, false, false);
            check(n != null && n.Helpers && n.Browsers && !n.ProfileStep && n.Count == 2, "after update: another client's profile is left alone");
            // the core not running (or its TUN down): the profile waits, the rest is offered
            l.TunUp = false;
            n = AfterUpdate.Decide(l, true, true, false);
            check(n != null && n.Count == 2 && !n.ProfileStep, "after update: no profile step while the core is down");
            l.TunUp = true;

            // the mtu: the built-in core only, no administrator, the network drops (ProfileStep)
            LocalState m = good();
            m.BuiltinMtuMissing = true;
            check(AfterUpdate.Decide(m, true, true, false) == null, "after update: mtu is the built-in core's");
            n = AfterUpdate.Decide(m, true, true, true);
            check(n != null && n.Mtu && n.ProfileStep && !n.NeedsAdmin && n.Count == 1 && n.Lines().Count == 1, "after update: the built-in core's mtu");

            // a Firefox profile without relay_only, Edge's WebRTC policy gone: the browsers
            LocalState b = good();
            b.FirefoxRelayOnly = 0;
            check(AfterUpdate.BrowsersIncomplete(b) && AfterUpdate.Decide(b, true, true, false).Browsers, "after update: Firefox without relay_only");
            b = good();
            b.EdgeWebRtc = null;
            check(AfterUpdate.BrowsersIncomplete(b), "after update: Edge's WebRTC policy gone");
            // Brave counts once installed (an install from before Brave was handled), as Chrome and Edge do
            b = good();
            b.BraveInstalled = true;
            check(AfterUpdate.BrowsersIncomplete(b), "after update: Brave installed without its policies");
            b.BraveWebRtc = Browsers.Wanted; b.BraveQuic = Browsers.QuicWanted;
            check(!AfterUpdate.BrowsersIncomplete(b), "after update: Brave set");
            // a browser that is not installed and has no policy counts for nothing; secure DNS alone is not offered (as the WebRTC row)
            b = good();
            b.ChromeInstalled = false; b.ChromeWebRtc = null; b.ChromeQuic = null; b.ChromeDoh = null; b.EdgeDoh = null;
            check(!AfterUpdate.BrowsersIncomplete(b), "after update: Chrome not installed, secure DNS alone");
            b.Deployed = false;
            b.EdgeQuic = null;
            check(!AfterUpdate.BrowsersIncomplete(b), "after update: browsers before the install");

            // Taipei time with Windows' 自动设置时区 on: turned off in the same administrator run, not without the scripts
            LocalState t = good();
            t.TaipeiAutoZone = true;
            n = AfterUpdate.Decide(t, true, true, false);
            check(n != null && n.TimeZone && !n.Helpers && !n.Browsers && n.NeedsAdmin && n.Count == 1 && n.Lines().Count == 1 && n.Key.Contains("t"), "after update: automatic time zone off");
            check(AfterUpdate.Decide(t, false, true, false) == null, "after update: automatic time zone needs the scripts");
            t.OffFlag = true;
            check(AfterUpdate.Decide(t, true, true, false) == null, "after update: automatic time zone not while protection is off");

            // never while protection is off, paused, not set up, waiting for 改用内置内核, or with the filters missing
            Func<Action<LocalState>, bool> offered = change =>
            {
                LocalState s = good();
                s.HelpersOutdated = true; s.ChromeQuic = null; s.PendingProfile.Add("x"); s.BuiltinMtuMissing = true;
                change(s);
                return AfterUpdate.Decide(s, true, true, true) != null;
            };
            check(offered(s => { }), "after update: offered while protected");
            check(!offered(s => s.OffFlag = true), "after update: not while protection is off");
            check(!offered(s => { s.Wfp.BlockAll = false; s.PauseUntil = DateTime.Now.AddMinutes(10); }), "after update: not while paused");
            check(!offered(s => s.Deployed = false), "after update: not before the wizard set it up");
            check(!offered(s => s.NeedsBuiltin = true), "after update: not while an older version's core waits for the move");
            check(!offered(s => s.Wfp.BlockAll = false), "after update: not with the filters missing");

            // a config composed before 0.14.0 (no mtu in its tun section) is found; this version's, a user's own
            // mtu, and a config ExitLock did not compose are not
            string profile = "proxies: []\ntun:\n  enable: true\n  stack: mixed\nrules:\n  - MATCH,DIRECT\n";
            string composed = CoreHost.ComposeBuiltin(profile, "0123456789abcdef0123456789abcdef", 7897);
            check(!CoreHost.TunMtuMissing(composed), "tun mtu: this version's composition has it");
            string older = Regex.Replace(composed, @"(?m)^  mtu: 1500\r?\n", "");
            check(older != composed && CoreHost.TunMtuMissing(older) && CoreHost.TunMtuMissing(older.Replace("\n", "\r\n")), "tun mtu: an older composition lacks it");
            check(!CoreHost.TunMtuMissing(CoreHost.ComposeBuiltin(profile.Replace("  stack: mixed\n", "  stack: mixed\n  mtu: 1400\n"), "0123456789abcdef0123456789abcdef", 7897)), "tun mtu: the profile's own");
            int tunAt = older.IndexOf("\ntun:", StringComparison.Ordinal);
            check(tunAt > 0 && CoreHost.TunMtuMissing(older.Substring(0, tunAt + 1) + "tun:\n  enable: true\n"), "tun mtu: a tun section at the end");
            check(!CoreHost.TunMtuMissing(profile) && !CoreHost.TunMtuMissing(null) && !CoreHost.TunMtuMissing(""), "tun mtu: not composed by ExitLock");

            // old backups and run logs: the newest of each kind (per profile, per action) kept, never the current
            // one, never a file without a stamp
            var files = new System.Collections.Generic.List<string> { "a.yaml", "a.yaml.bak-x", "b.yaml.bak-20260101-000000" };
            for (int i = 0; i < 25; i++) files.Add("a.yaml.bak-202601" + (i + 1).ToString("00") + "-120000");
            for (int i = 0; i < 3; i++) files.Add("run-on-2026010" + (i + 1) + "-080000.log");
            System.Collections.Generic.List<string> drop = OldFiles.Excess(files, 20, "a.yaml.bak-20260101-120000");
            check(drop.Count == 4 && drop.All(f => f.StartsWith("a.yaml.bak-2026010", StringComparison.Ordinal)) && !drop.Contains("a.yaml.bak-20260101-120000") &&
                  !drop.Contains("a.yaml.bak-20260106-120000"), "old files: " + string.Join(",", drop));
            check(OldFiles.Excess(files, 2, null).Count(f => f.StartsWith("run-on-", StringComparison.Ordinal)) == 1 &&
                  OldFiles.Excess(files, 2, null).Contains("run-on-20260101-080000.log"), "old files: run logs per action");
        }
    }
}

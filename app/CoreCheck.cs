using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ExitLock
{
    /// <summary>Checks used by the wizard: profile validation with mihomo, and TUN readiness.</summary>
    static class CoreCheck
    {
        /// <summary>A process of this name (without .exe) is running.</summary>
        public static bool Running(string process)
        {
            Process[] ps = Process.GetProcessesByName(process);
            foreach (Process x in ps) x.Dispose();
            return ps.Length > 0;
        }

        /// <summary>The core to check a profile with: the built-in core (installed, or next to ExitLock.exe); null when there is none.</summary>
        public static string FindCore()
        {
            return CoreHost.InstalledCore() ?? CoreHost.BundledCore();
        }

        /// <summary>
        /// Runs "mihomo -t" on the profile: parses everything, including node
        /// fields (a bad REALITY key or cipher fails here), without starting anything.
        /// Returns null when the profile is fine, otherwise the core's message.
        /// Throws when the check itself cannot run (caller treats that as "skipped").
        /// </summary>
        public static string Validate(string profilePath)
        {
            string core = FindCore();
            if (core == null) throw new InvalidOperationException(L.T("未找到内置内核", "The built-in core was not found"));
            // Private home dir with the geo databases (the installed core's, when there), so the test never
            // touches the running core's home and need not download them again.
            string home = Path.Combine(Paths.DataDir, "core-test");
            Directory.CreateDirectory(home);
            foreach (string f in new[] { "geosite.dat", "geoip.dat", "Country.mmdb", "ASN.mmdb" })
            {
                string src = Path.Combine(CoreHost.BuiltinHome, f);
                string dst = Path.Combine(home, f);
                if (File.Exists(src) && !File.Exists(dst)) File.Copy(src, dst);
            }
            var psi = new ProcessStartInfo(core, "-d \"" + home + "\" -f \"" + profilePath + "\" -t")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            using (Process p = Process.Start(psi))
            {
                // Both read in the background: a core that hangs without ending must not hold this up past the minute.
                var err = p.StandardError.ReadToEndAsync();
                var outp = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(60000))
                {
                    try { p.Kill(); } catch { }
                    throw new System.TimeoutException(L.T("内核校验超时", "The core check timed out"));
                }
                // (ended: the pipes close with it; a few seconds for the last of the output)
                string output = (outp.Wait(5000) ? outp.Result : "") + (err.Wait(5000) ? err.Result : "");
                if (output.Contains("test is successful")) return null;
                Match m = Regex.Matches(output, "level=(?:error|fatal) msg=\"([^\"]*)\"").Cast<Match>().LastOrDefault();
                string msg = m != null ? m.Groups[1].Value : output.Trim().Split('\n').LastOrDefault() ?? L.T("未知错误", "Unknown error");
                // Shown only in the wizard on this machine; never logged.
                return msg.Length > 300 ? msg.Substring(0, 300) + "…" : msg;
            }
        }

        public sealed class Readiness
        {
            public bool Service, Tun, Port, Rules, Egress;
            /// <summary>The config the core runs has ExitLock's Overseas group: the profile written for it.</summary>
            public bool Loaded;
            public string EgressDetail = "";
            /// <summary>Why the rule sets are still missing: the core's error from the last retry, or "".</summary>
            public string RulesDetail = "";
            public bool All { get { return Service && Tun && Port && Loaded && Rules && Egress; } }
        }

        /// <summary>What deploy.ps1's preflight needs: the core running, its TUN, its port, rule mode and a working egress.</summary>
        public static Readiness Ready()
        {
            var r = new Readiness();
            CoreHost host = CoreHost.Current;
            r.Service = host.CoreRunning();
            try
            {
                NetworkInterface tun = CoreApi.FindTun();
                r.Tun = tun != null && tun.OperationalStatus == OperationalStatus.Up;
            }
            catch { }
            try
            {
                int port = CoreApi.MixedPort;
                r.Port = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);
            }
            catch { }
            try
            {
                r.Rules = RulesDownloaded();
            }
            catch { }
            r.Loaded = ProfileLoaded();
            if (r.Service && r.Tun)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("https://www.google.com/generate_204");
                    req.Proxy = null;
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    req.KeepAlive = false;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        r.Egress = (int)resp.StatusCode == 204 || (int)resp.StatusCode == 200;
                        r.EgressDetail = "HTTP " + (int)resp.StatusCode;
                    }
                }
                catch (WebException e)
                {
                    r.EgressDetail = e.Status == WebExceptionStatus.Timeout ? L.T("超时", "timed out") : e.Status.ToString();
                }
                catch (Exception e) { r.EgressDetail = e.GetType().Name; }
            }
            return r;
        }

        /// <summary>
        /// The built-in core's config has ExitLock's Overseas group. True when the file is missing (the
        /// overseas test and the rule sets still tell).
        /// </summary>
        public static bool ProfileLoaded()
        {
            try
            {
                string f = CoreHost.BuiltinConfigPath;
                if (!File.Exists(f)) return true;
                return File.ReadLines(f, Encoding.UTF8).Any(l => OverseasGroup.IsMatch(l));
            }
            catch { return true; }
        }

        static readonly Regex OverseasGroup = new Regex(@"^\s*-\s*name:\s*[""']?Overseas[""']?\s*$");

        /// <summary>Both Loyalsoldier rule sets are in the built-in core's ruleset folder.</summary>
        public static bool RulesDownloaded()
        {
            try
            {
                string dir = Path.Combine(CoreHost.BuiltinHome, "ruleset");
                return Directory.Exists(dir) &&
                       Directory.GetFiles(dir, "loyalsoldier-*.yaml").Count(f => new FileInfo(f).Length > 100) >= 2;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ other proxy software

        // Proxy clients whose own TUN and system proxy take the traffic away from the built-in core
        // (seen: v2rayN with sing-box's TUN and xray). Before deploy they make the wizard's core
        // checks fail (rule sets not downloaded, no egress); deploy.ps1 stops them only at 开启保护,
        // after those checks. Clash Verge is not among them: core_install.ps1 and deploy.ps1 quit it
        // the way it needs (its service starts a killed core again at once).
        static readonly string[] OtherTokens = { "v2rayn", "v2ray", "xray", "sing-box", "nekoray", "nekobox", "hiddify", "clash", "mihomo", "shadowsocks", "netch" };

        const string InternetSettings = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

        static bool IsOurs(string n)
        {
            // The built-in core is not an "other" client; neither is Clash Verge (above).
            if (CoreHost.Current.CoreProcs.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase))) return true;
            return n.StartsWith("clash-verge", StringComparison.Ordinal) || n.StartsWith("verge-mihomo", StringComparison.Ordinal) || n == "exitlock" ||
                   n == Path.GetFileNameWithoutExtension(CoreHost.BuiltinExe);
        }

        static readonly object OthersLock = new object();
        static List<string> _others;
        static DateTime _othersAt = DateTime.MinValue;
        static readonly TimeSpan OthersMaxAge = TimeSpan.FromSeconds(30);

        /// <summary>
        /// <see cref="OtherProxyClients"/> for the 10-second local check: the last scan while it is under
        /// 30 seconds old (listing every process each time costs more than the answer is worth).
        /// </summary>
        public static List<string> OtherProxyClientsCached()
        {
            lock (OthersLock)
            {
                DateTime now = DateTime.Now;
                if (_others != null && _othersAt <= now && now - _othersAt < OthersMaxAge) return new List<string>(_others);
            }
            return OtherProxyClients();
        }

        /// <summary>Running proxy clients other than the built-in core and Clash Verge (process names), sorted. Always a new scan.</summary>
        public static List<string> OtherProxyClients()
        {
            var hits = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName.ToLowerInvariant();
                    if (!IsOurs(n) && OtherTokens.Any(t => n.Contains(t))) hits.Add(p.ProcessName);
                }
                catch { }
                finally { p.Dispose(); }
            }
            List<string> list = hits.ToList();
            lock (OthersLock)
            {
                _others = new List<string>(list);
                _othersAt = DateTime.Now;
            }
            return list;
        }

        /// <summary>
        /// The system proxy of this user when it points somewhere other than the built-in core's
        /// port (left by another client: browsers then go to a proxy that is not there); else null.
        /// </summary>
        public static string ForeignSystemProxy()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(InternetSettings))
                {
                    if (k == null) return null;
                    object en = k.GetValue("ProxyEnable");
                    string server = k.GetValue("ProxyServer") as string ?? "";
                    string pac = k.GetValue("AutoConfigURL") as string ?? "";
                    string own = ":" + CoreApi.MixedPort;
                    if (en is int && (int)en != 0 && server.Length > 0 && !server.Contains(own)) return server;
                    if (pac.Length > 0 && !pac.Contains(own)) return pac;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 「关掉它们」: ends the other proxy clients and clears a system proxy they left (the same
        /// as deploy.ps1 does later). Returns the ones still running (started as administrator,
        /// so only their own 退出 can end them).
        /// </summary>
        public static List<string> StopOtherProxyClients()
        {
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName.ToLowerInvariant();
                    if (IsOurs(n) || !OtherTokens.Any(t => n.Contains(t))) continue;
                    App.Log("wizard: stopping " + p.ProcessName);
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch (Exception e) { App.Log("wizard: stop " + p.ProcessName + ": " + e.Message); }
                finally { p.Dispose(); }
            }
            if (ForeignSystemProxy() != null)
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(InternetSettings, true))
                    {
                        k.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                        k.SetValue("ProxyServer", "");
                        k.SetValue("AutoConfigURL", "");
                    }
                    // Tell WinINet (browsers) the settings changed.
                    InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                    InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
                    App.Log("wizard: system proxy cleared");
                }
                catch (Exception e) { App.Log("wizard: clear system proxy: " + e.Message); }
            }
            return OtherProxyClients();
        }

        /// <summary>
        /// Ends the given processes (and their children) with taskkill as administrator: one UAC
        /// prompt. False when the prompt was declined or taskkill could not run.
        /// </summary>
        public static bool KillElevated(IEnumerable<string> names)
        {
            var args = new StringBuilder("/F /T");
            foreach (string n in names) args.Append(" /IM \"").Append(n).Append(".exe\"");
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), args.ToString())
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                App.Log("wizard: taskkill (elevated) " + args);
                using (Process p = Process.Start(psi))
                {
                    if (p != null && !p.WaitForExit(15000)) return false;
                }
                System.Threading.Thread.Sleep(500);
                return true;
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                App.Log("wizard: taskkill (elevated): " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// True when this Windows account is not an administrator. Its UAC prompt then takes another
        /// account's password, and the elevated scripts would set up that account (its data
        /// folder, system proxy and backup) instead of this one.
        /// </summary>
        public static bool StandardAccount()
        {
            try
            {
                using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
                {
                    // Under UAC an administrator has a split token: TokenElevationType 2 (full) or 3 (limited).
                    // 1 (default) is a standard account, or an administrator with UAC off, who then has the role.
                    int type, n;
                    if (!GetTokenInformation(me.Token, 18 /* TokenElevationType */, out type, 4, out n) || type != 1) return false;
                    return !new System.Security.Principal.WindowsPrincipal(me).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

        /// <summary>True on an ARM64 PC, where the built-in core's arm64 build is the one to run.</summary>
        public static bool Arm64
        {
            get
            {
                try
                {
                    ushort process, native;
                    using (Process me = Process.GetCurrentProcess())
                        return IsWow64Process2(me.Handle, out process, out native) && native == 0xAA64; // IMAGE_FILE_MACHINE_ARM64
                }
                catch { return false; } // before Windows 10 1709, which no ARM64 PC runs
            }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

        [System.Runtime.InteropServices.DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
    }
}

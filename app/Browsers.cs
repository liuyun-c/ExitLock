using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ExitLock
{
    /// <summary>
    /// The browsers' WebRTC settings deploy.ps1 makes (scripts\browsers.ps1): the Chrome and
    /// Edge policies (WebRTC, DnsOverHttpsMode, QuicAllowed), and relay_only in user.js of every
    /// Firefox profile. Only reads.
    /// </summary>
    static class Browsers
    {
        public const string Wanted = "disable_non_proxied_udp";
        // DnsOverHttpsMode: the browser's own secure DNS off, so names go through Windows to the core.
        public const string DohWanted = "off";
        // QuicAllowed (DWORD) 0: no QUIC. The profile rejects overseas UDP, so with QUIC on Chrome and
        // Edge first wait for it to fail before they use TCP. Policy() reads the DWORD as "0".
        public const string QuicWanted = "0";

        static readonly Regex RelayOnly = new Regex(@"user_pref\(\s*""media\.peerconnection\.ice\.relay_only""\s*,\s*true\s*\)", RegexOptions.Compiled);
        static readonly Regex TrrOff = new Regex(@"user_pref\(\s*""network\.trr\.mode""\s*,\s*5\s*\)", RegexOptions.Compiled);
        static readonly Regex GeoOff = new Regex(@"user_pref\(\s*""geo\.enabled""\s*,\s*false\s*\)", RegexOptions.Compiled);

        public static string Policy(string key, string name)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(key))
                {
                    object v = k == null ? null : k.GetValue(name);
                    return v == null ? null : v.ToString();
                }
            }
            catch { return null; }
        }

        public static string Chrome { get { return Policy(@"SOFTWARE\Policies\Google\Chrome", "WebRtcIPHandling"); } }
        public static string Edge { get { return Policy(@"SOFTWARE\Policies\Microsoft\Edge", "WebRtcLocalhostIpHandling"); } }
        public static string ChromeDoh { get { return Policy(@"SOFTWARE\Policies\Google\Chrome", "DnsOverHttpsMode"); } }
        public static string EdgeDoh { get { return Policy(@"SOFTWARE\Policies\Microsoft\Edge", "DnsOverHttpsMode"); } }
        public static string ChromeQuic { get { return Policy(@"SOFTWARE\Policies\Google\Chrome", "QuicAllowed"); } }
        public static string EdgeQuic { get { return Policy(@"SOFTWARE\Policies\Microsoft\Edge", "QuicAllowed"); } }

        /// <summary>Chrome or Edge is installed (App Paths, machine or user).</summary>
        public static bool Installed(string exe)
        {
            foreach (RegistryKey hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                try
                {
                    using (RegistryKey k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                        if (k != null) return true;
                }
                catch { }
            }
            return false;
        }

        /// <summary>The folders of this user's Firefox profiles (profiles.ini), only those that exist.</summary>
        public static List<string> FirefoxProfiles()
        {
            var found = new List<string>();
            try
            {
                string bas = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Mozilla\Firefox");
                string ini = Path.Combine(bas, "profiles.ini");
                if (!File.Exists(ini)) return found;
                string path = null;
                bool relative = true;
                foreach (string raw in File.ReadAllLines(ini).Concat(new[] { "[" }))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("["))
                    {
                        if (path != null)
                        {
                            string dir = relative ? Path.Combine(bas, path.Replace('/', '\\')) : path.Replace('/', '\\');
                            if (Directory.Exists(dir) && !found.Contains(dir, StringComparer.OrdinalIgnoreCase)) found.Add(dir);
                        }
                        path = null;
                        relative = true;
                    }
                    else if (line.StartsWith("Path=", StringComparison.OrdinalIgnoreCase)) path = line.Substring(5).Trim();
                    else if (Regex.IsMatch(line, @"^IsRelative\s*=\s*0")) relative = false;
                }
            }
            catch (Exception e) { App.Log("firefox profiles: " + e.Message); }
            return found;
        }

        /// <summary>How many of this user's Firefox profiles have relay_only in user.js.</summary>
        public static int FirefoxRelayOnly(List<string> profiles) { return Count(profiles, RelayOnly); }

        /// <summary>How many of this user's Firefox profiles have their own secure DNS off (trr.mode 5) in user.js.</summary>
        public static int FirefoxTrrOff(List<string> profiles) { return Count(profiles, TrrOff); }

        /// <summary>How many of this user's Firefox profiles have location off (geo.enabled false) in user.js.</summary>
        public static int FirefoxGeoOff(List<string> profiles) { return Count(profiles, GeoOff); }

        static int Count(List<string> profiles, Regex pref)
        {
            int n = 0;
            foreach (string dir in profiles)
            {
                try
                {
                    string js = Path.Combine(dir, "user.js");
                    if (File.Exists(js) && pref.IsMatch(File.ReadAllText(js, Encoding.UTF8))) n++;
                }
                catch { }
            }
            return n;
        }
    }

    /// <summary>
    /// The programs the user lets go out directly, around the proxy and with the real IP
    /// (direct-apps.txt in the admin-only guard dir; scripts\direct_apps.ps1 writes it).
    /// </summary>
    static class DirectApps
    {
        /// <summary>Previews: these paths count as existing programs with these names.</summary>
        public static Dictionary<string, string> PreviewNames;

        public static bool Exists(string path) { return (PreviewNames != null && PreviewNames.ContainsKey(path)) || File.Exists(path); }

        public static List<string> Read()
        {
            var list = new List<string>();
            try
            {
                if (File.Exists(Paths.DirectAppsFile))
                    foreach (string line in File.ReadAllLines(Paths.DirectAppsFile, Encoding.UTF8))
                    {
                        string p = line.Trim();
                        if (p.Length > 0 && !list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p);
                    }
            }
            catch (Exception e) { App.Log("direct apps: " + e.Message); }
            return list;
        }

        /// <summary>Why this file cannot go direct; null when it can.</summary>
        public static string Refuse(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return L.T("找不到该文件。", "This file does not exist.");
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return L.T("只能选择程序文件（.exe）。", "Only program files (.exe) can be chosen.");
            return Never(path);
        }

        /// <summary>Why this program may never go direct, whether or not the file is there (Windows' own, the core, ExitLock); null otherwise.</summary>
        public static string Never(string path)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
                return L.T("Windows 自带的程序不能设为直连：svchost.exe、powershell.exe 等程序会代替许多其他程序联网，放行它们等同于关闭断网保护。", "Windows' own programs cannot go direct: programs like svchost.exe and powershell.exe connect on behalf of many others, so letting them through would turn protection off.");
            string name = Path.GetFileName(path).ToLowerInvariant();
            if (name == "msedgewebview2.exe")
                return L.T("msedgewebview2.exe 是 Windows 的网页组件，许多程序通过它联网，放行它等同于放行所有这些程序。", "msedgewebview2.exe is Windows' web view: many programs go online through it, so letting it through would let all of them through.");
            if (name == "exitlock.exe" || name.StartsWith("verge-mihomo") || name.StartsWith("clash-verge"))
                return L.T("无需设置 Clash Verge 和 ExitLock 自身的程序，断网保护本身已放行代理内核。", "Clash Verge and ExitLock's own programs need no setting: protection always lets the proxy core through.");
            return null;
        }

        /// <summary>The program's own name (its file description), else the file name.</summary>
        public static string Name(string path)
        {
            string preview;
            if (PreviewNames != null && PreviewNames.TryGetValue(path, out preview)) return preview;
            try
            {
                string d = System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
            }
            catch { }
            return Path.GetFileNameWithoutExtension(path);
        }

        /// <summary>
        /// The file of a program the filters stopped (记录's 拦截, by the name and the path the
        /// watchdog logged): that path, else a running copy, else Windows' own program of that name;
        /// null when none is found.
        /// </summary>
        public static string Locate(string exe, string logged)
        {
            string p = FromDevicePath(logged);
            if (p != null && Exists(p)) return File.Exists(p) ? RealCase(p) : p;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            p = Running(exe);
            if (p != null) return p;
            foreach (string dir in new[] { Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
            {
                string w = Path.Combine(dir, exe);
                if (File.Exists(w)) return w;
            }
            return null;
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
            System.Diagnostics.Process[] ps;
            try { ps = System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)); }
            catch { return null; }
            string found = null;
            foreach (System.Diagnostics.Process p in ps)
            {
                using (p)
                {
                    if (found != null) continue;
                    IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, p.Id);
                    if (h == IntPtr.Zero) continue;
                    try
                    {
                        var sb = new StringBuilder(1024);
                        int n = sb.Capacity;
                        if (QueryFullProcessImageName(h, 0, sb, ref n) && string.Equals(Path.GetFileName(sb.ToString()), exe, StringComparison.OrdinalIgnoreCase))
                            found = sb.ToString();
                    }
                    finally { CloseHandle(h); }
                }
            }
            return found;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern uint QueryDosDevice(string deviceName, StringBuilder target, int max);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);
    }
}

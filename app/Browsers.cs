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
    /// The browsers' WebRTC settings deploy.ps1 makes (scripts\browsers.ps1): the Chrome, Edge and
    /// Brave policies (WebRTC, DnsOverHttpsMode, QuicAllowed), and relay_only in user.js of every
    /// Firefox profile; and the other Chromium browsers it cannot set (Unhardened). Only reads.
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
        // Brave reads Chromium's policy names under its own key.
        const string BraveKey = @"SOFTWARE\Policies\BraveSoftware\Brave";
        public static string Brave { get { return Policy(BraveKey, "WebRtcIPHandling"); } }
        public static string BraveDoh { get { return Policy(BraveKey, "DnsOverHttpsMode"); } }
        public static string BraveQuic { get { return Policy(BraveKey, "QuicAllowed"); } }

        /// <summary>A browser is installed (App Paths, machine or user), by its program's name.</summary>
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

        /// <summary>
        /// Brave is installed: App Paths, or brave.exe in its usual folders (browsers.ps1's
        /// Test-BraveInstalled looks in the same places).
        /// </summary>
        public static bool BraveInstalled()
        {
            return Installed("brave.exe") || Found(new[] {
                @"%ProgramFiles%\BraveSoftware\Brave-Browser\Application\brave.exe",
                @"%ProgramFiles(x86)%\BraveSoftware\Brave-Browser\Application\brave.exe",
                @"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\Application\brave.exe" });
        }

        // Chromium browsers ExitLock sets no policy for (none of theirs is known to hold): the program's
        // App Paths name, then its usual folders. Their WebRTC may still show the real IP to a page that
        // names a domestic STUN server: the STUN rule refuses the usual STUN ports (ahead of the domestic
        // DIRECT rules), but a server on another port goes direct with domestic UDP, so the WebRTC row warns about them.
        static readonly string[][] Unset =
        {
            new[] { "360se.exe", @"%APPDATA%\360se6\Application\360se.exe", @"%ProgramFiles(x86)%\360\360se6\Application\360se.exe" },
            new[] { "360chrome.exe", @"%LOCALAPPDATA%\360Chrome\Chrome\Application\360chrome.exe" },
            new[] { "360ChromeX.exe", @"%LOCALAPPDATA%\360ChromeX\Chrome\Application\360ChromeX.exe" },
            new[] { "QQBrowser.exe", @"%ProgramFiles(x86)%\Tencent\QQBrowser\QQBrowser.exe", @"%ProgramFiles%\Tencent\QQBrowser\QQBrowser.exe" },
            new[] { "SogouExplorer.exe", @"%ProgramFiles(x86)%\SogouExplorer\SogouExplorer.exe", @"%ProgramFiles%\SogouExplorer\SogouExplorer.exe" },
            new[] { "vivaldi.exe", @"%LOCALAPPDATA%\Vivaldi\Application\vivaldi.exe", @"%ProgramFiles%\Vivaldi\Application\vivaldi.exe" },
            new[] { "opera.exe", @"%LOCALAPPDATA%\Programs\Opera\opera.exe", @"%LOCALAPPDATA%\Programs\Opera GX\opera.exe", @"%ProgramFiles%\Opera\opera.exe" },
        };

        static string UnsetName(string exe)
        {
            switch (exe)
            {
                case "360se.exe": return L.T("360安全浏览器", "360 Secure Browser");
                case "360chrome.exe":
                case "360ChromeX.exe": return L.T("360极速浏览器", "360 Speed Browser");
                case "QQBrowser.exe": return L.T("QQ浏览器", "QQ Browser");
                case "SogouExplorer.exe": return L.T("搜狗浏览器", "Sogou Browser");
                case "vivaldi.exe": return "Vivaldi";
                default: return "Opera";
            }
        }

        /// <summary>The names of the installed browsers ExitLock cannot set (Unset), each once.</summary>
        public static List<string> Unhardened()
        {
            var names = new List<string>();
            foreach (string[] b in Unset)
            {
                if (!Installed(b[0]) && !Found(b.Skip(1))) continue;
                string n = UnsetName(b[0]);
                if (!names.Contains(n)) names.Add(n);
            }
            return names;
        }

        /// <summary>One of these files (environment variables expanded) is there.</summary>
        static bool Found(IEnumerable<string> paths)
        {
            foreach (string p in paths)
            {
                try { if (File.Exists(Environment.ExpandEnvironmentVariables(p))) return true; }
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

        // Browsers, by file name: a browser set to go direct shows the real IP to every site it opens (WebRTC
        // in a page too). scripts\direct_apps.ps1 refuses the same names; keep the two lists in step.
        static readonly string[] BrowserFiles =
        {
            "chrome.exe", "msedge.exe", "firefox.exe", "iexplore.exe", "360se.exe", "360chrome.exe", "360chromex.exe",
            "qqbrowser.exe", "sogouexplorer.exe", "brave.exe", "vivaldi.exe", "opera.exe", "chromium.exe", "waterfox.exe",
            "librewolf.exe", "maxthon.exe", "2345explorer.exe", "liebao.exe", "ucbrowser.exe", "quark.exe", "thorium.exe",
        };

        // Script hosts and runtimes: they run whatever script or code they are handed, so one let through lets
        // any script out. (Those in Windows' folder are refused anyway; these may sit elsewhere.)
        static readonly string[] HostFiles =
        {
            "java.exe", "javaw.exe", "python.exe", "pythonw.exe", "py.exe", "pyw.exe", "node.exe", "powershell.exe", "pwsh.exe",
            "cmd.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "dotnet.exe", "deno.exe", "bun.exe",
        };

        public static bool IsBrowser(string path) { return BrowserFiles.Contains(Path.GetFileName(path ?? "").ToLowerInvariant()); }

        public static bool IsHost(string path) { return HostFiles.Contains(Path.GetFileName(path ?? "").ToLowerInvariant()); }

        /// <summary>The file is in Windows' own folder (%SystemRoot%).</summary>
        public static bool InWindows(string path)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            return path.StartsWith(windows, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Why this program may never go direct, whether or not the file is there (Windows' own, a browser, a script host, the core, ExitLock); null otherwise.</summary>
        public static string Never(string path)
        {
            if (InWindows(path))
                return L.T("Windows 自带的程序不能设为直连：svchost.exe、powershell.exe 等程序会代替许多其他程序联网，放行它们等同于关闭断网保护。", "Windows' own programs cannot go direct: programs like svchost.exe and powershell.exe connect on behalf of many others, so letting them through would turn protection off.");
            string name = Path.GetFileName(path).ToLowerInvariant();
            if (name == "msedgewebview2.exe")
                return L.T("msedgewebview2.exe 是 Windows 的网页组件，许多程序通过它联网，放行它等同于放行所有这些程序。", "msedgewebview2.exe is Windows' web view: many programs go online through it, so letting it through would let all of them through.");
            if (name == "exitlock.exe" || name.StartsWith("exitlock-mihomo"))
                return L.T("无需设置 ExitLock 自身的程序，断网保护本身已放行内置内核。", "ExitLock's own programs need no setting: protection always lets the built-in core through.");
            if (name.StartsWith("verge-mihomo") || name.StartsWith("clash-verge"))
                return L.T("Clash Verge 的程序会与内置内核争抢虚拟网卡，不能设为直连。请退出或卸载 Clash Verge。", "Clash Verge's programs fight the built-in core for the virtual adapter and cannot go direct. Quit or uninstall Clash Verge.");
            if (IsBrowser(path))
                return L.T("浏览器不能设为直连：直连的浏览器会让打开的每个网站（包括网页中的 WebRTC）看到真实 IP。需要直连的网站可以用另一个不登录重要账号的程序打开。",
                           "A browser cannot go direct: every site it opens (WebRTC in a page too) would see your real IP. Open sites that must go direct in another program that is not signed in to anything important.");
            if (IsHost(path))
                return L.T("脚本和运行环境（Java、Python、Node.js、PowerShell、cmd 等）不能设为直连：它们替任意脚本或程序联网，放行一个等于放行所有这些脚本。",
                           "Script hosts and runtimes (Java, Python, Node.js, PowerShell, cmd...) cannot go direct: they go online for any script or program they run, so letting one through lets all of those through.");
            return null;
        }

        /// <summary>
        /// A warning (not a refusal) for a program in a folder the user's own programs can write to (the user
        /// profiles, Temp): anything running as the user could put another program in its place and get out
        /// directly. Null elsewhere. scripts\direct_apps.ps1 logs the same.
        /// </summary>
        public static string Writable(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var roots = new List<string>();
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string users = string.IsNullOrEmpty(profile) ? null : Path.GetDirectoryName(profile.TrimEnd('\\'));
                if (!string.IsNullOrEmpty(users)) roots.Add(users);
                roots.Add(Path.GetTempPath());
            }
            catch { return null; }
            foreach (string r in roots)
            {
                string root = r.TrimEnd('\\') + "\\";
                if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    return L.T("注意：该程序位于用户可写的文件夹中，以当前用户身份运行的任何程序均可替换它，从而借直连绕过断网保护。建议只添加安装在 Program Files 中的程序。",
                               "Note: this program is in a folder your own programs can write to, so anything running as you could replace it and get out directly around protection. Programs installed in Program Files are safer.");
            }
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
    }
}

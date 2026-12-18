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
    /// 语言: every request a browser makes tells the site its preferred languages (Accept-Language,
    /// navigator.languages). Chinese first beside an overseas exit is a mismatch the proxy cannot hide.
    /// Reads Chrome's and Edge's own setting (intl.accept_languages in the default profile's
    /// Preferences, or the ForcedLanguages policy; Edge's own DefinePreferredLanguages), Firefox's (intl.accept_languages in user.js or
    /// prefs.js), and Windows' display language and region (the desktop AI apps follow Windows'
    /// language; no web page sees the region). Only reads: scripts\language_fix.ps1 puts English first,
    /// and only when the user clicks its button.
    /// </summary>
    static class LanguageCheck
    {
        /// <summary>What the check reads: a browser's first language, null when the browser is not installed.</summary>
        public sealed class Sample
        {
            public string Chrome, Edge, Firefox;
            public bool ChromeForced, EdgeForced, FirefoxForced; // English first by language_fix.ps1 already
            public string WindowsLanguage = "", WindowsRegion = "";
        }

        /// <summary>Previews: these settings instead of the PC's.</summary>
        public static Sample Preview;

        public sealed class Result
        {
            public Mark Mark;
            public string Text = "";
            public bool OfferFix;    // a browser has Chinese first and English first is not set yet
            public bool Forced;      // English first is set (by the button): offered back
            public int Chinese;      // browsers with Chinese first (for the 防封体检 score)
        }

        /// <summary>A Chinese language tag (zh, zh-CN, zh-Hans...).</summary>
        public static bool IsChinese(string tag)
        {
            return !string.IsNullOrEmpty(tag) && Regex.IsMatch(tag.Trim(), @"^zh(\b|[-_])", RegexOptions.IgnoreCase);
        }

        /// <summary>Chinese that fits the exit: traditional Chinese (zh-TW, zh-HK, zh-MO, zh-Hant) with a Taiwan, Hong Kong or Macao exit.</summary>
        public static bool FitsExit(string tag, string exitCountry)
        {
            if (!IsChinese(tag)) return true;
            string t = tag.Trim().ToLowerInvariant().Replace('_', '-');
            bool traditional = t.StartsWith("zh-tw") || t.StartsWith("zh-hk") || t.StartsWith("zh-mo") || t.StartsWith("zh-hant");
            return traditional && (exitCountry == "TW" || exitCountry == "HK" || exitCountry == "MO");
        }

        /// <summary>The rule, on given values (tested). <paramref name="exitCountry"/>: the overseas exit's country, "" when unknown.</summary>
        public static Result Evaluate(Sample s, string exitCountry)
        {
            var r = new Result();
            exitCountry = exitCountry ?? "";
            var bad = new List<string>();
            var seen = new List<string>();
            var browsers = new[]
            {
                new { Name = "Chrome", Tag = s.Chrome, Forced = s.ChromeForced },
                new { Name = "Edge", Tag = s.Edge, Forced = s.EdgeForced },
                new { Name = "Firefox", Tag = s.Firefox, Forced = s.FirefoxForced },
            };
            foreach (var b in browsers)
            {
                if (b.Tag == null) continue;
                seen.Add(b.Name + " " + (b.Tag.Length > 0 ? b.Tag : "?"));
                if (!FitsExit(b.Tag, exitCountry)) { bad.Add(b.Name); if (!b.Forced) r.OfferFix = true; }
                if (b.Forced) r.Forced = true;
            }
            r.Chinese = bad.Count;
            string win = "";
            if (IsChinese(s.WindowsLanguage) && !FitsExit(s.WindowsLanguage, exitCountry))
                win = "\n" + L.T("Windows 显示语言为中文：Claude、ChatGPT 等桌面应用会以中文请求", "Windows' display language is Chinese: desktop apps like Claude and ChatGPT ask in Chinese");
            else if (s.WindowsRegion == "CN")
                win = "\n" + L.T("Windows 区域为中国（网页读不到，部分桌面应用可读到）", "Windows' region is China (pages cannot read it; some desktop apps can)");
            if (seen.Count == 0)
            {
                r.Mark = Mark.Info;
                r.Text = L.T("未找到 Chrome、Edge 或 Firefox", "No Chrome, Edge or Firefox found") + win;
                return r;
            }
            if (bad.Count == 0)
            {
                r.Mark = Mark.Ok;
                r.Text = L.T("浏览器首选语言与出口相符：", "The browsers' first language fits the exit: ") + string.Join(L.T("、", ", "), seen) + win;
                return r;
            }
            r.Mark = Mark.Warn;
            r.Text = L.T("首选中文：", "Chinese first: ") + string.Join(L.T("、", ", "), bad) +
                     (exitCountry.Length > 0 ? L.T("，与出口（", " while the exit is in ") + exitCountry + L.T("）不一致", "") : "") + "\n" +
                     L.T("网站可从每个请求读到首选语言，代理无法隐藏", "Sites read the first language from every request, which the proxy does not hide") + win;
            return r;
        }

        /// <summary>This PC's settings (or the preview's).</summary>
        public static Sample Read()
        {
            if (Preview != null) return Preview;
            var s = new Sample();
            s.WindowsLanguage = WindowsLanguage();
            s.WindowsRegion = WindowsRegion();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (Browsers.Installed("chrome.exe"))
            {
                string forced = ForcedFirst(@"SOFTWARE\Policies\Google\Chrome");
                s.ChromeForced = forced != null && !IsChinese(forced);
                s.Chrome = forced ?? ChromiumFirst(Path.Combine(local, @"Google\Chrome\User Data\Default\Preferences")) ?? s.WindowsLanguage;
            }
            if (Browsers.Installed("msedge.exe") || File.Exists(Path.Combine(local, @"Microsoft\Edge\User Data\Default\Preferences")))
            {
                string forced = PreferredFirst(@"SOFTWARE\Policies\Microsoft\Edge"); // (Edge does not read ForcedLanguages)
                s.EdgeForced = forced != null && !IsChinese(forced);
                s.Edge = forced ?? ChromiumFirst(Path.Combine(local, @"Microsoft\Edge\User Data\Default\Preferences")) ?? s.WindowsLanguage;
            }
            List<string> ff = Browsers.FirefoxProfiles();
            if (ff.Count > 0)
            {
                // the first profile that says Chinese, else the first that says anything
                string first = null;
                bool forcedAll = true;
                foreach (string dir in ff)
                {
                    bool forced;
                    string t = FirefoxFirst(dir, out forced);
                    if (!forced) forcedAll = false;
                    if (t == null) continue;
                    if (first == null || (IsChinese(t) && !IsChinese(first))) first = t;
                }
                s.FirefoxForced = forcedAll;
                // no setting: Firefox asks in its own build's language, most often that of Windows
                s.Firefox = first ?? s.WindowsLanguage;
            }
            return s;
        }

        public static Result Now(string exitCountry) { return Evaluate(Read(), exitCountry); }

        /// <summary>The first language of a ForcedLanguages policy (values 1, 2...), or null when the policy is not set.</summary>
        static string ForcedFirst(string policyKey)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(policyKey + @"\ForcedLanguages"))
                {
                    if (k == null) return null;
                    object v = k.GetValue("1");
                    return v == null ? null : v.ToString().Trim();
                }
            }
            catch { return null; }
        }

        /// <summary>The first language of Edge's DefinePreferredLanguages policy ("en-US,en"), or null when it is not set.</summary>
        static string PreferredFirst(string policyKey)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(policyKey))
                {
                    object v = k == null ? null : k.GetValue("DefinePreferredLanguages");
                    string first = v == null ? "" : First(v.ToString());
                    return first.Length > 0 ? first : null;
                }
            }
            catch { return null; }
        }

        static readonly Regex AcceptPref = new Regex(@"""accept_languages""\s*:\s*""([^""]*)""", RegexOptions.Compiled);
        static readonly Dictionary<string, Tuple<DateTime, string>> _cache = new Dictionary<string, Tuple<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The first of intl.accept_languages in a Chromium profile's Preferences (read again only when the file changed); null without one.</summary>
        static string ChromiumFirst(string prefs)
        {
            try
            {
                if (!File.Exists(prefs)) return null;
                DateTime t = File.GetLastWriteTimeUtc(prefs);
                lock (_cache)
                {
                    Tuple<DateTime, string> c;
                    if (_cache.TryGetValue(prefs, out c) && c.Item1 == t) return c.Item2;
                }
                string text;
                using (var fs = new FileStream(prefs, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                    text = sr.ReadToEnd();
                Match m = AcceptPref.Match(text);
                string first = m.Success ? First(m.Groups[1].Value) : null;
                lock (_cache) _cache[prefs] = Tuple.Create(t, first);
                return first;
            }
            catch { return null; }
        }

        static readonly Regex FirefoxPref = new Regex(@"user_pref\(\s*""intl\.accept_languages""\s*,\s*""([^""]*)""\s*\)", RegexOptions.Compiled);

        /// <summary>A Firefox profile's first language: user.js wins over prefs.js; null when neither sets it. <paramref name="forced"/>: ExitLock's English block is in user.js.</summary>
        static string FirefoxFirst(string dir, out bool forced)
        {
            forced = false;
            string found = null;
            foreach (string name in new[] { "prefs.js", "user.js" })
            {
                try
                {
                    string path = Path.Combine(dir, name);
                    if (!File.Exists(path)) continue;
                    string text = File.ReadAllText(path, Encoding.UTF8);
                    MatchCollection all = FirefoxPref.Matches(text);
                    if (all.Count > 0) found = First(all[all.Count - 1].Groups[1].Value);
                    if (name == "user.js" && text.Contains("// ExitLock language begin")) forced = true;
                }
                catch { }
            }
            return found;
        }

        /// <summary>"zh-CN,zh;q=0.9,en" → "zh-CN".</summary>
        public static string First(string list)
        {
            string f = (list ?? "").Split(',')[0].Split(';')[0].Trim();
            return f;
        }

        /// <summary>Windows' first display language (Settings → Time & language → Language), else the user's locale.</summary>
        static string WindowsLanguage()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile"))
                {
                    string[] list = k == null ? null : k.GetValue("Languages") as string[];
                    if (list != null && list.Length > 0 && list[0].Trim().Length > 0) return list[0].Trim();
                }
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International"))
                {
                    object v = k == null ? null : k.GetValue("LocaleName");
                    if (v != null) return v.ToString().Trim();
                }
            }
            catch { }
            return System.Globalization.CultureInfo.CurrentUICulture.Name;
        }

        /// <summary>Windows' region (Settings → Time & language → Region) as a two-letter code, "" when unknown.</summary>
        static string WindowsRegion()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\Geo"))
                {
                    object v = k == null ? null : k.GetValue("Name");
                    string n = v == null ? "" : v.ToString().Trim().ToUpperInvariant();
                    return Regex.IsMatch(n, "^[A-Z]{2}$") ? n : "";
                }
            }
            catch { return ""; }
        }
    }
}

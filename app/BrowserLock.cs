using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ExitLock
{
    /// <summary>
    /// 浏览器锁定: Chrome, Edge, Brave and Firefox may connect only through the built-in core's proxy
    /// port on 127.0.0.1 (machine policies), with no direct fallback, so with the core down they have
    /// no network rather than the real IP, whatever happened to the TUN or the filters. Off by default;
    /// scripts\browser_proxy.ps1 -On / -Off turns it on and off. The record browser-proxy.json in the
    /// guard dir says it is wanted (and the port); stop_core.ps1 lifts the policies when the core stops
    /// and keeps the record, deploy.ps1 and the watchdog put them back. Only reads local settings.
    /// </summary>
    static class BrowserLock
    {
        public static string RecordFile { get { return Path.Combine(Paths.GuardDir, "browser-proxy.json"); } }

        /// <summary>What the check reads.</summary>
        public sealed class Sample
        {
            public bool Wanted;       // the record is there
            public int Port;          // the record's port
            public bool InPlace;      // every browser's policy points at 127.0.0.1:Port
            public bool CoreRunning;  // the built-in core runs
            public bool CoreInstalled;
        }

        /// <summary>Previews: this sample instead of the PC's.</summary>
        public static Sample Preview;

        public enum Offer { None, On, Off, Again }

        public sealed class Result
        {
            public Mark Mark;
            public string Text = "";
            public Offer Offer;
        }

        /// <summary>The rule, on given values (tested).</summary>
        public static Result Evaluate(Sample s)
        {
            var r = new Result();
            if (!s.Wanted)
            {
                if (!s.CoreInstalled)
                {
                    r.Mark = Mark.None;
                    r.Text = L.T("未开启（需要内置内核）", "Off (needs the built-in core)");
                    return r;
                }
                r.Mark = Mark.Info;
                r.Offer = Offer.On;
                r.Text = L.T("未开启：内核停止时，浏览器只靠断网保护挡住真实 IP", "Off: when the core stops, only protection keeps the browsers off the real IP") + "\n" +
                         L.T("开启后浏览器只经本机内核联网，没有直连的退路", "On, the browsers connect only through the core here, with no direct fallback");
                return r;
            }
            string port = "127.0.0.1:" + s.Port;
            if (s.InPlace)
            {
                r.Mark = Mark.Ok;
                r.Offer = Offer.Off;
                r.Text = L.T("已开启：Chrome、Edge、Firefox 只经 " + port + " 联网", "On: Chrome, Edge and Firefox connect only through " + port) + "\n" +
                         L.T("内核停止时浏览器断网，不会用真实 IP 连出去；局域网页面照常", "With the core stopped they have no network, never the real IP; LAN pages work as before");
                return r;
            }
            if (!s.CoreRunning)
            {
                r.Mark = Mark.Info;
                r.Offer = Offer.Off;
                r.Text = L.T("暂时放开：内核没有运行，浏览器恢复了原来的代理设置", "Lifted for now: the core is not running, so the browsers have their own proxy settings back") + "\n" +
                         L.T("开启断网保护时自动重新固定", "Turning protection on locks them again");
                return r;
            }
            r.Mark = Mark.Warn;
            r.Offer = Offer.Again;
            r.Text = L.T("未生效：浏览器的代理策略被改动或缺失", "Not in place: the browsers' proxy policies were changed or are missing") + "\n" +
                     L.T("保护开启时自愈任务每分钟补回一次，也可以立即重新固定", "While protection is on the watchdog puts them back every minute; or lock them again now");
            return r;
        }

        /// <summary>This PC's settings (or the preview's).</summary>
        public static Result Now(bool coreInstalled, bool coreRunning)
        {
            Sample s = Preview;
            if (s == null)
            {
                s = new Sample { CoreInstalled = coreInstalled, CoreRunning = coreRunning };
                int port;
                s.Wanted = ReadRecord(out port);
                s.Port = port;
                s.InPlace = s.Wanted && InPlace(port);
            }
            return Evaluate(s);
        }

        /// <summary>The record's port (7897 when it names none); false when there is no record.</summary>
        static bool ReadRecord(out int port)
        {
            port = 7897;
            try
            {
                if (!File.Exists(RecordFile)) return false;
                Match m = Regex.Match(File.ReadAllText(RecordFile), "\"port\"\\s*:\\s*(\\d+)");
                int p;
                if (m.Success && int.TryParse(m.Groups[1].Value, out p) && p > 0 && p < 65536) port = p;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Chrome's and Edge's (and Brave's, when installed) ProxySettings and Firefox's Proxy point at the port.</summary>
        static bool InPlace(int port)
        {
            string want = "127.0.0.1:" + port;
            if (!Chromium(@"SOFTWARE\Policies\Google\Chrome", want)) return false;
            if (!Chromium(@"SOFTWARE\Policies\Microsoft\Edge", want)) return false;
            if (Browsers.BraveInstalled() && !Chromium(@"SOFTWARE\Policies\BraveSoftware\Brave", want)) return false;
            const string ff = @"SOFTWARE\Policies\Mozilla\Firefox\Proxy";
            return Browsers.Policy(ff, "Mode") == "manual" && Browsers.Policy(ff, "Locked") == "1" && Browsers.Policy(ff, "HTTPProxy") == want;
        }

        static bool Chromium(string key, string want)
        {
            string v = Browsers.Policy(key, "ProxySettings");
            return ChromiumValueOk(v, want);
        }

        /// <summary>The ProxySettings JSON names fixed_servers and exactly this proxy (tested).</summary>
        public static bool ChromiumValueOk(string v, string want)
        {
            if (string.IsNullOrEmpty(v)) return false;
            return Regex.IsMatch(v, "\"ProxyMode\"\\s*:\\s*\"fixed_servers\"") &&
                   Regex.IsMatch(v, "\"ProxyServer\"\\s*:\\s*\"" + Regex.Escape(want) + "\"");
        }
    }
}

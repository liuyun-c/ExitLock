using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;

namespace ExitLock
{
    /// <summary>What ip-api.com saw through a residential before switching to it.</summary>
    sealed class PrecheckSeen
    {
        public bool Reached;
        public bool Skipped; // a kind of residential that cannot be reached this way: no verdict, only a note
        public string Error = "", Ip = "", Country = "", Isp = "";
        public bool Hosting, Proxy, Mobile;
        public long Ms = -1;
    }

    sealed class PrecheckVerdict
    {
        public bool Hold { get { return Problems.Count > 0; } }
        public readonly List<string> Problems = new List<string>(); // each one is a reason to ask before switching
        public readonly List<string> Notes = new List<string>();    // worth knowing, no reason to stop
    }

    /// <summary>
    /// 换出口前预检: before 管理节点 switches to another residential, it is reached once through the core
    /// (the way it will be used) and ip-api.com says what sites would see. A switch that would not
    /// connect, that lands on a data center IP, in another country, or that would be one move too many
    /// for an AI account is held back until the user says to go on. A new jump gets a speed test.
    /// Only masked addresses are logged.
    /// </summary>
    static class ExitPrecheck
    {
        const string Host = "ip-api.com";
        const string PathQuery = "/json/?fields=status,message,countryCode,isp,hosting,proxy,mobile,query";

        /// <summary>A residential of the profile through the core's port. Off the UI thread.</summary>
        public static PrecheckSeen Residential(YamlItem x, int mixedPort)
        {
            string kind = (x.Get("type") ?? "").Trim().Trim('"', '\'').ToLowerInvariant();
            if (kind != "socks5" && kind != "http")
                return new PrecheckSeen { Skipped = true, Error = L.T("此类住宅（" + kind + "）无法预检", "This kind of residential (" + kind + ") cannot be checked first") };
            if (kind == "http" && !string.IsNullOrEmpty(x.Get("tls")) && x.Get("tls").Trim().ToLowerInvariant() == "true")
                return new PrecheckSeen { Skipped = true, Error = L.T("HTTPS 住宅无法预检", "An HTTPS residential cannot be checked first") };
            try
            {
                long ms;
                string body = ResidentialHttp.GetThrough(x.Get("server"), x.Port, x.Get("username"), x.Get("password"), kind == "http", mixedPort, Host, PathQuery, out ms);
                PrecheckSeen s = Parse(body);
                s.Ms = ms;
                App.Log("nodes: precheck " + x.Name + ": " + (s.Reached ? AiExits.Mask(s.Ip) + " " + s.Country + (s.Hosting ? " hosting" : "") + " " + ms + " ms" : s.Error));
                return s;
            }
            catch (Exception e)
            {
                App.Log("nodes: precheck " + x.Name + ": " + e.Message);
                return new PrecheckSeen { Error = e.Message };
            }
        }

        /// <summary>ip-api.com's answer (tested).</summary>
        public static PrecheckSeen Parse(string json)
        {
            var s = new PrecheckSeen();
            try
            {
                var d = new JavaScriptSerializer().DeserializeObject(json ?? "") as Dictionary<string, object>;
                if (d == null) { s.Error = L.T("ip-api 无应答", "ip-api did not answer"); return s; }
                Func<string, string> str = k => { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; };
                Func<string, bool> flag = k => { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; };
                if (str("status") != "success") { s.Error = "ip-api: " + (str("message").Length > 0 ? str("message") : str("status")); return s; }
                s.Reached = true;
                s.Ip = str("query");
                s.Country = str("countryCode");
                s.Isp = str("isp");
                s.Hosting = flag("hosting");
                s.Proxy = flag("proxy");
                s.Mobile = flag("mobile");
            }
            catch (Exception e) { s.Error = "ip-api: " + e.Message; }
            return s;
        }

        /// <summary>
        /// What to tell the user about switching to the residential that <paramref name="s"/> describes, from
        /// the exit in use now (<paramref name="now"/>) and the AI exit record (tested).
        /// </summary>
        public static PrecheckVerdict Decide(PrecheckSeen s, ExitState now, List<AiExitSeen> history, IEnumerable<AiService> watched, DateTime nowUtc)
        {
            var v = new PrecheckVerdict();
            if (s != null && s.Skipped) { v.Notes.Add(s.Error); return v; }
            if (s == null || !s.Reached)
            {
                v.Problems.Add(L.T("无法通过它连接（", "It did not connect (") + (s == null ? "" : s.Error) + L.T("）：账号密码可能有误或已过期，或该住宅已失效", "): the username and password may be wrong or expired, or the residential is down"));
                return v;
            }
            string masked = AiExits.Mask(s.Ip);
            v.Notes.Add(L.T("它的出口：", "Its exit: ") + (s.Country.Length > 0 ? s.Country + " · " : "") + masked + (s.Isp.Length > 0 ? " · " + s.Isp : "") + (s.Ms >= 0 ? " · " + s.Ms + " ms" : ""));
            if (s.Hosting) v.Problems.Add(L.T("ip-api 将它标为机房 IP：AI 服务和对 IP 有要求的网站可能限制或封号", "ip-api lists it as a data center IP: AI services and sites that care about the IP may limit or ban the account"));
            else if (s.Proxy) v.Notes.Add(L.T("ip-api 将它列为代理（住宅代理常见，影响较小）", "ip-api lists it as a proxy (common for residentials, a small matter)"));

            ExitInfo cur = now != null && now.Overseas != null && now.Overseas.Ok && !Probe.IsLeak(now) ? now.Overseas : null;
            if (cur != null)
            {
                if (cur.Country.Length > 0 && s.Country.Length > 0 && !string.Equals(cur.Country, s.Country, StringComparison.OrdinalIgnoreCase))
                    v.Problems.Add(L.T("国家从 " + cur.Country + " 变为 " + s.Country + "：已登录的 AI 账号可能被要求重新验证，甚至被限制", "The country changes from " + cur.Country + " to " + s.Country + ": signed-in AI accounts may be asked to verify again, or limited"));
                if (cur.Ip == s.Ip) v.Notes.Add(L.T("与当前出口是同一个 IP", "The same IP as the exit in use now"));
                else if (AiExits.Mask(cur.Ip) == masked) v.Notes.Add(L.T("与当前出口在同一网段", "In the same network as the exit in use now"));
            }

            // a move the AI services would see: one too many when a service already moved twice in 30 days
            if (history != null && watched != null)
            {
                var moved = new List<string>();
                int most = 0;
                foreach (AiService a in watched)
                {
                    AiExitSummary sum = AiExits.Summarize(history, a, nowUtc);
                    if (!sum.Any || sum.Current == masked || sum.Changes < 2) continue;
                    moved.Add(a.Name);
                    most = Math.Max(most, sum.Changes);
                }
                if (moved.Count > 0)
                    v.Problems.Add(L.T(string.Join("、", moved) + " 30 天内已换过 " + most + " 次出口，再换容易触发风控", string.Join(", ", moved) + " already moved " + most + " times in 30 days; another move easily draws risk checks"));
            }
            return v;
        }

        /// <summary>A jump's speed test before switching to it (tested).</summary>
        public static PrecheckVerdict DecideJump(int? ms, string error)
        {
            var v = new PrecheckVerdict();
            if (ms == null) v.Problems.Add(L.T("测速失败（", "The speed test failed (") + (error ?? "") + L.T("）：该节点可能无法连接", "): the node may be unreachable"));
            else v.Notes.Add(L.T("测速 " + ms.Value + " ms", "Speed test " + ms.Value + " ms"));
            return v;
        }

        /// <summary>The question when a check held a switch back.</summary>
        public static string Question(string target, PrecheckVerdict v)
        {
            string t = L.T("切换到「" + target + "」前检查到：\n• ", "Checking " + target + " before switching found:\n• ") + string.Join("\n• ", v.Problems);
            if (v.Notes.Count > 0) t += "\n\n" + string.Join("\n", v.Notes);
            return t + L.T("\n\n仍要切换吗？切换过程中断网保护始终开启，真实 IP 不会泄漏。", "\n\nSwitch anyway? Protection stays on throughout, so the real IP does not leak.");
        }
    }
}

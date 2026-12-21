using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>
    /// 管理节点 → 添加跳板 with a subscription address: the provider's list downloaded once (a Clash YAML
    /// document, or share links, plain or in Base64), and the nodes picked become jumps. Nothing is
    /// fetched again on its own: importing the address once more adds what is new.
    /// </summary>
    static class Subscription
    {
        const int MaxBytes = 8 * 1024 * 1024;

        public static bool IsUrl(string t)
        {
            t = (t ?? "").Trim();
            return (t.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) &&
                   t.IndexOfAny(new[] { ' ', '\n', '\t' }) < 0;
        }

        // one-click import links that providers' 一键导入 buttons hand to a client: the subscription is in "url="
        static readonly string[] InstallSchemes = { "clash", "clash-verge", "clashmeta", "clash-meta", "mihomo", "flclash", "clash-nyanpasu", "stash", "sing-box", "hiddify" };

        /// <summary>
        /// The subscription address inside a one-click import link (clash://install-config?url=…,
        /// clash-verge://…, sing-box://import-remote-profile?url=…, …), decoded; null when
        /// <paramref name="t"/> is not one, or its url is not an http(s) address.
        /// </summary>
        public static string FromInstallLink(string t)
        {
            t = (t ?? "").Trim();
            int colon = t.IndexOf("://", StringComparison.Ordinal);
            if (colon <= 0) return null;
            string scheme = t.Substring(0, colon).ToLowerInvariant();
            if (Array.IndexOf(InstallSchemes, scheme) < 0) return null;
            int q = t.IndexOf('?');
            if (q < 0) return null;
            string query = t.Substring(q + 1);
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);
            int at = query.StartsWith("url=", StringComparison.OrdinalIgnoreCase) ? 0 : query.IndexOf("&url=", StringComparison.OrdinalIgnoreCase) + 1;
            if (at <= 0 && !query.StartsWith("url=", StringComparison.OrdinalIgnoreCase)) return null;
            string raw = query.Substring(at + 4);
            string url;
            if (raw.StartsWith("http", StringComparison.OrdinalIgnoreCase) && raw.IndexOf("%3A", StringComparison.OrdinalIgnoreCase) < 0)
            {
                // not encoded: its own "&" pieces stay, up to a trailing name= (the profile's name)
                int name = raw.IndexOf("&name=", StringComparison.OrdinalIgnoreCase);
                url = (name >= 0 ? raw.Substring(0, name) : raw).Trim();
            }
            else
            {
                int amp = raw.IndexOf('&');
                if (amp >= 0) raw = raw.Substring(0, amp);
                try { url = Uri.UnescapeDataString(raw).Trim(); }
                catch (Exception) { return null; }
            }
            return IsUrl(url) ? url : null;
        }

        /// <summary>The address to download: the url of a one-click import link, else the text itself (trimmed).</summary>
        public static string Normalize(string t)
        {
            return FromInstallLink(t) ?? (t ?? "").Trim();
        }

        /// <summary>A subscription address, or a one-click import link holding one.</summary>
        public static bool IsAddress(string t)
        {
            return IsUrl(t) || FromInstallLink(t) != null;
        }

        /// <summary>
        /// A failed download in plain words, about the subscription (not GitHub): what the provider's
        /// answer means, and what to do.
        /// </summary>
        public static string Explain(Exception e)
        {
            var we = e as WebException;
            if (we == null) return e.Message;
            var resp = we.Response as HttpWebResponse;
            if (resp != null)
            {
                int code = (int)resp.StatusCode;
                if (code == 401 || code == 403)
                    return L.T("订阅服务器拒绝了请求（" + code + "）：订阅可能已到期、流量已用完，或链接已被重置。请到机场网站重新复制订阅链接",
                               "The subscription server refused (" + code + "): the plan may have expired or run out, or the link was reset. Copy the subscription link again from the provider's site");
                if (code == 404 || code == 410)
                    return L.T("订阅地址不存在（" + code + "）：链接可能没有复制完整，或已被机场重置。请到机场网站重新复制",
                               "The subscription address does not exist (" + code + "): it may not have been copied in full, or the provider reset it. Copy it again from the provider's site");
                if (code == 429)
                    return L.T("订阅服务器说请求太频繁（429），请过几分钟再试", "The subscription server says too many requests (429). Try again in a few minutes");
                if (code >= 500)
                    return L.T("服务商的订阅服务器出错（" + code + "），通常是对方的问题，请稍后再试", "The provider's subscription server failed (" + code + "), usually on their side. Try again later");
                return L.T("订阅服务器返回错误（" + code + "）", "The subscription server answered with an error (" + code + ")");
            }
            switch (we.Status)
            {
                case WebExceptionStatus.Timeout:
                    return L.T("连接订阅服务器超时：订阅网址可能在本地网络被屏蔽，可稍后再试，或在服务商网站换用备用订阅地址",
                               "Connecting to the subscription server timed out: the address may be blocked on this network. Try later, or use the provider's backup subscription address");
                case WebExceptionStatus.NameResolutionFailure:
                    return L.T("找不到订阅网址的服务器（域名无法解析）：地址可能写错，或该域名已被屏蔽",
                               "The subscription address's server was not found (its name did not resolve): the address may be wrong, or the name is blocked");
                case WebExceptionStatus.ConnectFailure:
                    return L.T("无法连接订阅服务器：网址可能被屏蔽，或对方暂时不可用", "Cannot connect to the subscription server: the address may be blocked, or the server is down for now");
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure:
                    return L.T("订阅服务器的证书验证未通过（可能被劫持，或网址写错），为了安全没有下载",
                               "The subscription server's certificate did not verify (the connection may be tampered with, or the address is wrong), so nothing was downloaded");
            }
            return L.T("网络错误：", "Network error: ") + we.Message;
        }

        /// <summary>
        /// The subscription's text (network; throws on failure). Through the TUN, like every other check;
        /// the profile sends the subscription hosts to the jump group alone (ProfileEditor.SetSubscriptionRoutes,
        /// written by 管理节点): no residential traffic, and it still works while only the residential is down.
        /// </summary>
        public static string Fetch(string url)
        {
            SubscriptionUsage usage;
            return Fetch(url, out usage);
        }

        /// <summary>
        /// <see cref="Fetch(string)"/>, and what the provider says of the plan in its subscription-userinfo
        /// header (traffic used and allowed, when it ends); null when it sends none.
        /// </summary>
        public static string Fetch(string url, out SubscriptionUsage usage)
        {
            usage = null;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Proxy = null;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            // "clash" in it (the old name had it): providers then answer with their Clash YAML, and
            // with "clash.meta" / "mihomo" with the mihomo kind (VLESS, Hysteria2, TUIC ...).
            req.UserAgent = "ExitLock/" + App.Version + " (clash.meta; mihomo)";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                usage = SubscriptionUsage.Parse(resp.Headers["subscription-userinfo"]);
                var buf = new byte[64 * 1024];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > MaxBytes) throw new InvalidDataException(L.T("订阅内容过大（超过 8 MB）", "The subscription is too large (over 8 MB)"));
                }
                return new UTF8Encoding(false).GetString(ms.ToArray()).TrimStart('\uFEFF');
            }
        }

        /// <summary>The nodes in a subscription's text; <paramref name="unknown"/>: entries that were not understood.</summary>
        public static List<JumpNode> Parse(string text, out int unknown)
        {
            unknown = 0;
            text = text ?? "";
            if (Regex.IsMatch(text, @"(?m)^proxies\s*:"))
            {
                List<JumpNode> yaml = ProfileEditor.ParseSubscription(text);
                if (yaml != null) return yaml;
            }
            string links = text.Trim();
            if (links.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                string b = Regex.Replace(links, @"\s+", "").Replace('-', '+').Replace('_', '/');
                b = b.PadRight(b.Length + (4 - b.Length % 4) % 4, '=');
                try { links = Encoding.UTF8.GetString(Convert.FromBase64String(b)); }
                catch (FormatException) { return new List<JumpNode>(); }
            }
            var nodes = new List<JumpNode>();
            foreach (string raw in links.Split('\n'))
            {
                string l = raw.Trim();
                if (l.IndexOf("://", StringComparison.Ordinal) < 0) continue;
                try { nodes.Add(LinkParser.ParseJump(l)); }
                catch (Exception) { unknown++; }
            }
            return nodes;
        }
    }

    /// <summary>
    /// What a provider says of the plan in the standard subscription-userinfo header
    /// ("upload=123; download=456; total=789; expire=1735689600", any order, any of them missing):
    /// bytes sent and received, bytes allowed (0: no limit given), and when it ends (Unix seconds; 0: never, or not said).
    /// </summary>
    sealed class SubscriptionUsage
    {
        public long Upload, Download, Total, Expire;

        public long Used { get { return Upload + Download; } }

        const long MaxExpire = 253402300799L; // 9999-12-31 23:59:59 UTC, the last second a DateTime holds

        /// <summary>The header's values; null when it has none of them (no header, or not this kind).</summary>
        public static SubscriptionUsage Parse(string header)
        {
            if (string.IsNullOrWhiteSpace(header)) return null;
            var u = new SubscriptionUsage();
            bool any = false;
            foreach (string part in header.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string key = part.Substring(0, eq).Trim().ToLowerInvariant();
                double v;
                if (!double.TryParse(part.Substring(eq + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) || double.IsNaN(v) || v < 0 || v > 1e17) continue; // (100 PB: the sums below stay in a long)
                long n = (long)v;
                switch (key)
                {
                    case "upload": u.Upload = n; any = true; break;
                    case "download": u.Download = n; any = true; break;
                    case "total": u.Total = n; any = true; break;
                    // seconds; a few providers send milliseconds (a number past the year 5000 in seconds)
                    case "expire": u.Expire = n > 100000000000L ? n / 1000 : n; any = true; break;
                }
            }
            return any ? u : null;
        }

        /// <summary>When the plan ends (UTC); null when it does not, or it was not said.</summary>
        public DateTime? ExpiresUtc
        {
            get { return Expire > 0 && Expire < MaxExpire ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Expire) : (DateTime?)null; }
        }

        /// <summary>It ends within <see cref="SubscriptionSync.RemindDays"/> days of <paramref name="now"/>, or ended less than a week ago.</summary>
        public bool EndsSoon(DateTime now)
        {
            DateTime? end = ExpiresUtc;
            DateTime utc = now.ToUniversalTime();
            return end.HasValue && end.Value <= utc.AddDays(SubscriptionSync.RemindDays) && end.Value > utc.AddDays(-7);
        }

        public bool Ended(DateTime now)
        {
            DateTime? end = ExpiresUtc;
            return end.HasValue && end.Value <= now.ToUniversalTime();
        }

        /// <summary>At least <see cref="SubscriptionSync.RemindShare"/> of the traffic allowed is used.</summary>
        public bool TrafficLow
        {
            get { return Total > 0 && Used >= Total * SubscriptionSync.RemindShare; }
        }

        /// <summary>Bytes in GB (1024³), e.g. "12.3 GB", "0.45 GB", "1.5 TB".</summary>
        public static string Gb(long bytes)
        {
            double gb = bytes / (1024.0 * 1024 * 1024);
            if (gb >= 1024) return (gb / 1024).ToString(gb >= 10240 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + " TB";
            return gb.ToString(gb >= 100 ? "0" : gb >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + " GB";
        }

        /// <summary>"12.3 GB / 100 GB" (or "12.3 GB" with no limit given).</summary>
        public string UsedText
        {
            get { return Gb(Used) + (Total > 0 ? " / " + Gb(Total) : ""); }
        }

        /// <summary>The day it ends, local ("2027-01-31"); null when it does not.</summary>
        public string EndDate
        {
            get { DateTime? end = ExpiresUtc; return end.HasValue ? end.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null; }
        }

        /// <summary>Traffic was said (used, or the limit): <see cref="UsedText"/> means something.</summary>
        public bool HasTraffic { get { return Used > 0 || Total > 0; } }

        /// <summary>"2027-01-31 到期" or "2027-01-31 已到期"; null when it does not end.</summary>
        public string EndText(DateTime now)
        {
            string end = EndDate;
            if (end == null) return null;
            return Ended(now) ? L.T(end + " 已到期", "ended " + end) : L.T(end + " 到期", "ends " + end);
        }

        /// <summary>One line: "已用 12.3 GB / 100 GB · 2027-01-31 到期" (what was said of the two).</summary>
        public string Describe(DateTime now)
        {
            var parts = new List<string>();
            if (HasTraffic) parts.Add(L.T("已用 ", "Used ") + UsedText);
            string end = EndText(now);
            if (end != null) parts.Add(end);
            return string.Join(" · ", parts);
        }
    }

    /// <summary>A subscription the user took jumps from, and which jumps (their name in the profile and in the subscription).</summary>
    sealed class SubscriptionEntry
    {
        public string Url = "";
        public List<KeyValuePair<string, string>> Nodes = new List<KeyValuePair<string, string>>(); // profile name → name in the subscription
        public string Checked = "";  // when it was last downloaded (yyyy-MM-dd HH:mm), "" never
        public SubscriptionUsage Usage;  // the provider's subscription-userinfo at the last download that had it; null none
        public string UsageAt = "";      // when that was (yyyy-MM-dd HH:mm)
        public string ToldEnd = "", ToldTraffic = ""; // the day (yyyy-MM-dd) the user was last reminded of each

        public string Host
        {
            get { try { return new Uri(Url).Host; } catch { return Url; } }
        }
    }

    /// <summary>What <see cref="SubscriptionSync.Sync"/> did to the profile.</summary>
    sealed class SyncResult
    {
        public int Updated, Removed, Unchanged;
        public readonly List<string> Gone = new List<string>(); // no longer in the subscription, but kept (the last jump, or used elsewhere)
        public bool Any { get { return Updated + Removed > 0; } }
    }

    /// <summary>
    /// 订阅更新: the subscriptions jumps came from are remembered (subscriptions.json in the data folder,
    /// with the addresses: they often carry a token, so only there, like the profile with the nodes), and
    /// downloaded again: a jump whose settings changed there (a new password, port or server) gets them,
    /// one the subscription no longer has is removed. Nodes not picked when importing stay out. In 管理节点
    /// the changes are pending like any other and go in with 保存并生效; the tray's check every
    /// <see cref="CheckHours"/> hours applies them on its own the same way (checked by the core first).
    /// </summary>
    static class SubscriptionSync
    {
        public const int CheckHours = 6;
        /// <summary>A reminder (a balloon, once a day each) when the plan ends within this many days ...</summary>
        public const int RemindDays = 3;
        /// <summary>... or this share of its traffic is used.</summary>
        public const double RemindShare = 0.9;
        internal static string FilePath { get { return Path.Combine(Paths.DataDir, "subscriptions.json"); } }
        static string OffPath { get { return Path.Combine(Paths.DataDir, "subscription-check.off"); } }
        static readonly object Lock = new object();

        /// <summary>The tray's check every few hours (Settings).</summary>
        public static bool CheckOn { get { return !File.Exists(OffPath); } }

        public static void SetCheckOn(bool on)
        {
            if (on) File.Delete(OffPath);
            else File.WriteAllText(OffPath, "");
        }

        public static string ToJson(List<SubscriptionEntry> subs)
        {
            var list = subs.Select(s =>
            {
                var d = new Dictionary<string, object>
                {
                    { "url", s.Url },
                    { "checked", s.Checked ?? "" },
                    { "nodes", s.Nodes.Select(n => new Dictionary<string, object> { { "name", n.Key }, { "source", n.Value } }).ToArray() },
                };
                // newer than 0.14.0: an older version reads past these, and drops them when it writes the file
                if (s.Usage != null)
                    d["usage"] = new Dictionary<string, object>
                    {
                        { "upload", s.Usage.Upload }, { "download", s.Usage.Download }, { "total", s.Usage.Total }, { "expire", s.Usage.Expire }, { "at", s.UsageAt ?? "" },
                    };
                if ((s.ToldEnd ?? "").Length > 0) d["told_end"] = s.ToldEnd;
                if ((s.ToldTraffic ?? "").Length > 0) d["told_traffic"] = s.ToldTraffic;
                return d;
            }).ToArray();
            return new JavaScriptSerializer().Serialize(list);
        }

        static long Number(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null || v is string) return 0;
            try { return Math.Min(100000000000000000L, Math.Max(0, Convert.ToInt64(v, CultureInfo.InvariantCulture))); }
            catch (Exception) { return 0; }
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string ?? "" : "";
        }

        public static List<SubscriptionEntry> FromJson(string json)
        {
            bool bad;
            return FromJson(json, out bad);
        }

        /// <summary>As <see cref="FromJson(string)"/>; <paramref name="bad"/>: there was text, but not a JSON list (as if there were none).</summary>
        public static List<SubscriptionEntry> FromJson(string json, out bool bad)
        {
            var result = new List<SubscriptionEntry>();
            object[] list;
            bad = false;
            if (string.IsNullOrWhiteSpace(json)) return result;
            try { list = new JavaScriptSerializer().DeserializeObject(json) as object[]; }
            catch (ArgumentException) { bad = true; return result; } // not JSON: as if there were none
            catch (InvalidOperationException) { bad = true; return result; }
            if (list == null) { bad = true; return result; }
            foreach (var d in list.OfType<Dictionary<string, object>>())
            {
                object url, nodes, chk;
                if (!d.TryGetValue("url", out url) || !Subscription.IsUrl(url as string)) continue;
                var e = new SubscriptionEntry { Url = ((string)url).Trim(), Checked = d.TryGetValue("checked", out chk) ? chk as string ?? "" : "" };
                if (d.TryGetValue("nodes", out nodes) && nodes is object[])
                    foreach (var n in ((object[])nodes).OfType<Dictionary<string, object>>())
                    {
                        object name, source;
                        if (n.TryGetValue("name", out name) && name is string && ((string)name).Length > 0)
                            e.Nodes.Add(new KeyValuePair<string, string>((string)name, n.TryGetValue("source", out source) && source is string ? (string)source : (string)name));
                    }
                object usage;
                var u = d.TryGetValue("usage", out usage) ? usage as Dictionary<string, object> : null;
                if (u != null)
                {
                    e.Usage = new SubscriptionUsage { Upload = Number(u, "upload"), Download = Number(u, "download"), Total = Number(u, "total"), Expire = Number(u, "expire") };
                    e.UsageAt = Str(u, "at");
                }
                e.ToldEnd = Str(d, "told_end");
                e.ToldTraffic = Str(d, "told_traffic");
                result.Add(e);
            }
            return result;
        }

        // The last Read could not read the file that is there (held by another program, say): its empty list is
        // not what the file holds, so Write leaves the file alone until a Read gets through.
        static bool _unreadable;

        /// <summary>
        /// The subscriptions as saved. A file that is not a JSON list (cut short, edited by hand) is moved aside
        /// to subscriptions.json.bad-&lt;time&gt; and logged, so the next Write does not replace it with what is
        /// left: what it held can still be looked at.
        /// </summary>
        public static List<SubscriptionEntry> Read()
        {
            lock (Lock)
            {
                _unreadable = false;
                string text;
                try
                {
                    if (!File.Exists(FilePath)) return new List<SubscriptionEntry>();
                    text = File.ReadAllText(FilePath, Encoding.UTF8);
                }
                catch (Exception e)
                {
                    App.Log("subscriptions: " + e.Message);
                    _unreadable = true;
                    return new List<SubscriptionEntry>();
                }
                bool bad;
                List<SubscriptionEntry> subs = FromJson(text, out bad);
                if (bad)
                {
                    string aside = FilePath + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                    try
                    {
                        File.Move(FilePath, aside);
                        App.Log("subscriptions: subscriptions.json is not a list of subscriptions; kept as " + Path.GetFileName(aside) + ", the subscriptions start over");
                    }
                    catch (Exception e)
                    {
                        App.Log("subscriptions: subscriptions.json is not a list of subscriptions, and could not be moved aside: " + e.Message);
                        _unreadable = true;
                    }
                }
                return subs;
            }
        }

        /// <summary>subscriptions.json as it is now (a profile change puts it back with the profile); null bytes: there is none.</summary>
        public sealed class Saved
        {
            public byte[] Bytes;
        }

        public static Saved Snapshot()
        {
            lock (Lock)
            {
                try { return new Saved { Bytes = File.Exists(FilePath) ? File.ReadAllBytes(FilePath) : null }; }
                catch (Exception e) { App.Log("subscriptions: not kept for going back: " + e.Message); return null; }
            }
        }

        /// <summary>subscriptions.json put back as <see cref="Snapshot"/> found it.</summary>
        public static void Restore(Saved s)
        {
            if (s == null) return;
            lock (Lock)
            {
                if (s.Bytes == null) { File.Delete(FilePath); _unreadable = false; return; }
                // the jumps go back; what was learnt meanwhile of each plan (a newer reading, a reminder given) stays
                byte[] bytes = s.Bytes;
                try
                {
                    bool bad;
                    List<SubscriptionEntry> back = FromJson(new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF'), out bad);
                    List<SubscriptionEntry> now = File.Exists(FilePath) ? FromJson(File.ReadAllText(FilePath, Encoding.UTF8), out bad) : new List<SubscriptionEntry>();
                    bool changed = false;
                    foreach (SubscriptionEntry b in back)
                    {
                        SubscriptionEntry n = now.FirstOrDefault(x => x.Url == b.Url);
                        if (n == null) continue;
                        if (n.Usage != null && string.CompareOrdinal(n.UsageAt ?? "", b.UsageAt ?? "") > 0) { b.Usage = n.Usage; b.UsageAt = n.UsageAt; changed = true; }
                        if (string.CompareOrdinal(n.ToldEnd ?? "", b.ToldEnd ?? "") > 0) { b.ToldEnd = n.ToldEnd; changed = true; }
                        if (string.CompareOrdinal(n.ToldTraffic ?? "", b.ToldTraffic ?? "") > 0) { b.ToldTraffic = n.ToldTraffic; changed = true; }
                    }
                    if (changed && back.Count > 0) bytes = new UTF8Encoding(false).GetBytes(ToJson(back));
                }
                catch (Exception e) { App.Log("subscriptions: put back as it was (" + e.Message + ")"); }
                AtomicFile.WriteAllBytes(FilePath, bytes);
                _unreadable = false;
            }
        }

        public static void Write(List<SubscriptionEntry> subs)
        {
            lock (Lock)
            {
                if (_unreadable && File.Exists(FilePath))
                {
                    App.Log("subscriptions: not written, as the file could not be read last time");
                    return;
                }
                subs = subs.Where(s => s.Nodes.Count > 0).ToList();
                if (subs.Count == 0) { File.Delete(FilePath); return; }
                AtomicFile.WriteAllText(FilePath, ToJson(subs), new UTF8Encoding(false));
            }
        }

        /// <summary>
        /// <paramref name="changes"/> into <paramref name="into"/>, by address: the nodes of one already there are
        /// replaced by its new list (an import adds its nodes to the list first; a refresh gives the list it kept).
        /// </summary>
        public static void Merge(List<SubscriptionEntry> into, IEnumerable<SubscriptionEntry> changes)
        {
            foreach (SubscriptionEntry c in changes)
            {
                SubscriptionEntry had = into.FirstOrDefault(s => string.Equals(s.Url, c.Url, StringComparison.Ordinal));
                if (had == null) into.Add(c);
                else
                {
                    had.Nodes = c.Nodes;
                    if (c.Checked.Length > 0) had.Checked = c.Checked;
                    // the newer of the two, and the later reminder of each kind
                    if (c.Usage != null && (had.Usage == null || string.CompareOrdinal(c.UsageAt ?? "", had.UsageAt ?? "") >= 0)) { had.Usage = c.Usage; had.UsageAt = c.UsageAt; }
                    if (string.CompareOrdinal(c.ToldEnd ?? "", had.ToldEnd ?? "") > 0) had.ToldEnd = c.ToldEnd;
                    if (string.CompareOrdinal(c.ToldTraffic ?? "", had.ToldTraffic ?? "") > 0) had.ToldTraffic = c.ToldTraffic;
                }
            }
        }

        /// <summary>
        /// A download's subscription-userinfo remembered for the subscription at <paramref name="url"/>, if it is
        /// remembered (one imported but not saved yet carries its own, see <see cref="Merge"/>). Nothing when null.
        /// </summary>
        public static void SaveUsage(string url, SubscriptionUsage usage)
        {
            if (usage == null) return;
            lock (Lock)
            {
                try
                {
                    List<SubscriptionEntry> all = Read();
                    SubscriptionEntry had = all.FirstOrDefault(s => s.Url == url);
                    if (had == null) return;
                    had.Usage = usage;
                    had.UsageAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    Write(all);
                }
                catch (Exception e) { App.Log("subscription usage: " + e.Message); }
            }
        }

        /// <summary>
        /// The reminders due for <paramref name="s"/> at <paramref name="now"/>: "end" (the plan ends within
        /// <see cref="RemindDays"/> days, or ended less than a week ago) and "traffic" (<see cref="RemindShare"/>
        /// of it used), each at most once a day: the day is noted on <paramref name="s"/> (not written here).
        /// </summary>
        public static List<string> DueReminders(SubscriptionEntry s, DateTime now)
        {
            var due = new List<string>();
            if (s == null || s.Usage == null || !UsageFresh(s, now)) return due;
            string today = now.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (s.Usage.EndsSoon(now) && s.ToldEnd != today) { due.Add("end"); s.ToldEnd = today; }
            if (s.Usage.TrafficLow && s.ToldTraffic != today) { due.Add("traffic"); s.ToldTraffic = today; }
            return due;
        }

        /// <summary>
        /// Whether what <paramref name="s"/> said of its plan was read within the last three days: an older
        /// reading (refreshing is off, or failing) may be out of date, e.g. more traffic bought since, so no reminder from it.
        /// </summary>
        internal static bool UsageFresh(SubscriptionEntry s, DateTime now)
        {
            DateTime at;
            if (s == null || string.IsNullOrEmpty(s.UsageAt)
                || !DateTime.TryParseExact(s.UsageAt, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out at)) return false;
            double age = (now.ToLocalTime() - at).TotalDays;
            return age > -1 && age < 3;
        }

        /// <summary>
        /// The reminders due now for every remembered subscription, as balloon title and text, the day noted in
        /// subscriptions.json (so a restart does not repeat them). For the tray.
        /// </summary>
        public static List<KeyValuePair<string, string>> Reminders()
        {
            var said = new List<KeyValuePair<string, string>>();
            lock (Lock)
            {
                List<SubscriptionEntry> all = Read();
                DateTime now = DateTime.Now;
                foreach (SubscriptionEntry s in all)
                    foreach (string kind in DueReminders(s, now))
                        said.Add(Reminder(s, kind, now));
                if (said.Count > 0)
                {
                    try { Write(all); }
                    catch (Exception e) { App.Log("subscription reminders: " + e.Message); }
                }
            }
            return said;
        }

        /// <summary>A reminder's balloon: title and text.</summary>
        internal static KeyValuePair<string, string> Reminder(SubscriptionEntry s, string kind, DateTime now)
        {
            SubscriptionUsage u = s.Usage;
            string who = L.T("「", "\"") + s.Host + L.T("」", "\"");
            if (kind == "end")
            {
                string end = u.EndDate;
                if (u.Ended(now))
                    return new KeyValuePair<string, string>(L.T("订阅已到期", "Your subscription has ended"),
                        who + L.T("已于 " + end + " 到期，该订阅的跳板可能已无法使用。请到机场网站续费，或在「管理节点」中添加其他跳板。",
                                  " ended on " + end + "; its jumps may no longer work. Renew it on the provider's site, or add other jumps in Nodes."));
                double days = (u.ExpiresUtc.Value - now.ToUniversalTime()).TotalDays;
                string left = days < 1 ? L.T("不到 1 天", "less than a day") : L.T((int)Math.Floor(days) + " 天", (int)Math.Floor(days) + ((int)Math.Floor(days) == 1 ? " day" : " days"));
                return new KeyValuePair<string, string>(L.T("订阅即将到期", "Your subscription ends soon"),
                    who + L.T("将于 " + end + " 到期（还剩 " + left + "）。到期后该订阅的跳板将无法使用，请及时到机场网站续费。",
                              " ends on " + end + " (" + left + " left). Its jumps stop working then: renew it on the provider's site in time."));
            }
            int pct = (int)Math.Min(100, Math.Floor(u.Used * 100.0 / u.Total));
            return new KeyValuePair<string, string>(L.T("订阅流量即将用完", "Your subscription's traffic is nearly used up"),
                who + L.T("已用 " + u.UsedText + "（" + pct + "%）。用完后该订阅的跳板将无法使用，请到机场网站购买流量，或等待流量重置。",
                          " has used " + u.UsedText + " (" + pct + "%). Its jumps stop working once it runs out: buy more on the provider's site, or wait for the reset."));
        }

        // the overview's line, read again only when the file changed
        static DateTime _summaryStamp = DateTime.MinValue;
        static List<SubscriptionEntry> _summaryList = new List<SubscriptionEntry>();

        /// <summary>
        /// For the overview: the plan of the remembered subscription that most needs a look (one to be reminded
        /// of first), as "12.3 GB / 100 GB" and "2027-01-31 到期" (either null when not said); false when no subscription said.
        /// </summary>
        public static bool Summary(out string used, out string end, out bool warn)
        {
            used = end = null;
            warn = false;
            List<SubscriptionEntry> list;
            lock (Lock)
            {
                try
                {
                    DateTime stamp = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;
                    if (stamp != _summaryStamp) { _summaryList = Read(); _summaryStamp = stamp; }
                }
                catch (Exception) { }
                list = _summaryList;
            }
            DateTime now = DateTime.Now;
            SubscriptionEntry s = list.Where(x => x.Usage != null).OrderByDescending(x => x.Usage.EndsSoon(now) || x.Usage.TrafficLow).FirstOrDefault();
            if (s == null) return false;
            warn = (s.Usage.EndsSoon(now) || s.Usage.TrafficLow) && UsageFresh(s, now);
            used = s.Usage.HasTraffic ? s.Usage.UsedText : null;
            end = s.Usage.EndText(now);
            return used != null || end != null;
        }

        /// <summary>Only the jumps still in the profile (one deleted by hand is forgotten).</summary>
        public static void Prune(List<SubscriptionEntry> subs, ProfileEditor ed)
        {
            foreach (SubscriptionEntry s in subs)
                s.Nodes = s.Nodes.Where(n => ed.Jumps.Any(j => j.Name == n.Key && j.IsProxy && !j.Dead && !j.Auto)).ToList();
        }

        /// <summary>
        /// The hosts of the subscriptions that still have a jump in <paramref name="ed"/>, in order, each
        /// once: <paramref name="pending"/> (imported or refreshed, not saved yet) over <paramref name="stored"/>,
        /// by address, as <see cref="Merge"/> does. Nothing is changed. For <see cref="ProfileEditor.SetSubscriptionRoutes"/>.
        /// </summary>
        public static List<string> Hosts(IEnumerable<SubscriptionEntry> stored, IEnumerable<SubscriptionEntry> pending, ProfileEditor ed)
        {
            var byUrl = new Dictionary<string, SubscriptionEntry>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (SubscriptionEntry s in (stored ?? new SubscriptionEntry[0]).Concat(pending ?? new SubscriptionEntry[0]))
            {
                if (!byUrl.ContainsKey(s.Url)) order.Add(s.Url);
                byUrl[s.Url] = s;
            }
            var hosts = new List<string>();
            foreach (string url in order)
            {
                SubscriptionEntry s = byUrl[url];
                if (!s.Nodes.Any(n => ed.Jumps.Any(j => j.Name == n.Key && j.IsProxy && !j.Dead && !j.Auto))) continue;
                string h = s.Host;
                if (!hosts.Contains(h, StringComparer.OrdinalIgnoreCase)) hosts.Add(h);
            }
            return hosts;
        }

        /// <summary>
        /// True when a download would take away more than half of the jumps a subscription gave (of two or more):
        /// more often a provider's passing mistake (a half-empty answer, a wrong group) than its real list, so the
        /// tray's background check leaves such a change to 管理节点, where the user sees it before it is saved.
        /// </summary>
        public static bool TooManyGone(int owned, int removed)
        {
            return owned >= 2 && removed > 0 && removed * 2 > owned;
        }

        /// <summary>
        /// The jumps <paramref name="sub"/> gave, brought in line with <paramref name="fresh"/> (the subscription
        /// downloaded again): updated, or removed when it no longer has them. A node is found by its name there,
        /// else by the same protocol, server and port (providers often rename nodes, e.g. with the traffic left).
        /// When none of them is found the answer is taken for a provider's mistake and nothing is removed.
        /// Pending edits on <paramref name="ed"/>; <paramref name="sub"/>'s list is what stays. Nothing is fetched here.
        /// </summary>
        public static SyncResult Sync(ProfileEditor ed, SubscriptionEntry sub, List<JumpNode> fresh)
        {
            var r = new SyncResult();
            var owned = new List<KeyValuePair<KeyValuePair<string, string>, JumpEntry>>();
            foreach (KeyValuePair<string, string> n in sub.Nodes)
            {
                JumpEntry j = ed.Jumps.FirstOrDefault(x => x.Name == n.Key && x.IsProxy && !x.Dead && !x.Auto);
                if (j != null) owned.Add(new KeyValuePair<KeyValuePair<string, string>, JumpEntry>(n, j)); // deleted by hand: forgotten
            }
            var taken = new HashSet<JumpNode>();
            var match = new Dictionary<string, JumpNode>();
            foreach (var o in owned) // by name first, for all of them, so a rename does not take another's node
            {
                JumpNode f = fresh.FirstOrDefault(x => x.Name == o.Key.Value && !taken.Contains(x));
                if (f != null) { taken.Add(f); match[o.Key.Key] = f; }
            }
            foreach (var o in owned.Where(x => !match.ContainsKey(x.Key.Key)))
            {
                JumpNode f = fresh.FirstOrDefault(x => !taken.Contains(x) && x.Port == o.Value.Port &&
                    string.Equals(x.Host, o.Value.Server, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Protocol, o.Value.Type, StringComparison.OrdinalIgnoreCase));
                if (f != null) { taken.Add(f); match[o.Key.Key] = f; }
            }
            bool noneFound = match.Count == 0;
            var keep = new List<KeyValuePair<string, string>>();
            foreach (var o in owned)
            {
                string name = o.Key.Key;
                JumpNode now;
                if (!match.TryGetValue(name, out now))
                {
                    if (!noneFound)
                    {
                        try { ed.RemoveJump(name); r.Removed++; continue; }
                        catch (InvalidOperationException) { }
                    }
                    r.Gone.Add(name);
                    keep.Add(o.Key);
                    continue;
                }
                if (ed.UpdateJump(name, now)) r.Updated++; else r.Unchanged++;
                keep.Add(new KeyValuePair<string, string>(name, now.Name)); // its name there now
            }
            sub.Nodes = keep;
            return r;
        }
    }

    /// <summary>The nodes of a subscription, to tick the ones to add.</summary>
    sealed class SubscriptionPicker : Form
    {
        readonly CheckedListBox _list;
        readonly List<JumpNode> _nodes;

        SubscriptionPicker(List<JumpNode> nodes, string source)
        {
            _nodes = nodes;
            Text = L.T("ExitLock · 从订阅导入", "ExitLock · Import from a subscription");
            Theme.Window(this);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            ClientSize = Ui.Size(620, 520);
            MinimumSize = Ui.Size(520, 420);

            var head = new Label
            {
                Dock = DockStyle.Top, Height = Ui.Px(64), Padding = Ui.Pad(20, 14, 20, 0), ForeColor = Theme.Text,
                Text = source + L.T("\n共 ", "\n") + nodes.Count + L.T(" 个节点，请勾选要添加的节点。", " nodes. Tick the ones to add."),
            };
            _list = new CheckedListBox
            {
                Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false,
                BackColor = Theme.Surface, ForeColor = Theme.Text, Font = Theme.Body,
            };
            foreach (JumpNode n in nodes) _list.Items.Add(n.Name + "    " + n.Summary);
            var listHost = new Panel { Dock = DockStyle.Fill, Padding = Ui.Pad(20, 4, 20, 8) };
            listHost.Controls.Add(_list);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Ui.Px(64), BackColor = Theme.Rail };
            var all = new FlatButton(L.T("全选", "Select all"), ButtonKind.Ghost);
            var ok = new FlatButton(L.T("添加所选", "Add selected"), ButtonKind.Primary) { Enabled = false };
            var cancel = new FlatButton(L.T("取消", "Cancel"));
            all.Click += (s, e) =>
            {
                bool every = _list.CheckedItems.Count < _list.Items.Count;
                for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, every);
            };
            _list.ItemCheck += (s, e) => ok.Enabled = _list.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : 0) - (e.CurrentValue == CheckState.Checked ? 1 : 0) > 0;
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            bar.Controls.Add(all);
            bar.Controls.Add(ok);
            bar.Controls.Add(cancel);
            bar.Resize += (s, e) =>
            {
                int y = (bar.Height - ok.Height) / 2, pad = Ui.Px(20);
                all.Location = new Point(pad, y);
                ok.Location = new Point(bar.Width - pad - ok.Width, y);
                cancel.Location = new Point(ok.Left - Ui.Px(10) - cancel.Width, y);
            };
            Controls.Add(listHost);
            Controls.Add(head);
            Controls.Add(bar);
            AcceptButton = null;
            CancelButton = null;
            // Escape cancels, Enter adds what is ticked (as the buttons; Space still ticks a row)
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) { e.Handled = e.SuppressKeyPress = true; DialogResult = DialogResult.Cancel; Close(); }
                else if (e.KeyCode == Keys.Enter && ok.Enabled) { e.Handled = e.SuppressKeyPress = true; DialogResult = DialogResult.OK; Close(); }
            };
        }

        /// <summary>For --preview-dialog subscription: made-up nodes, two of them ticked.</summary>
        internal static Form Preview()
        {
            List<JumpNode> nodes = SampleNodes();
            var f = new SubscriptionPicker(nodes, L.T("订阅：", "Subscription: ") + "sub.example.com");
            f._list.SetItemChecked(0, true);
            f._list.SetItemChecked(2, true);
            return f;
        }

        /// <summary>Made-up nodes of a subscription, for the previews (this picker's, and the setup wizard's).</summary>
        internal static List<JumpNode> SampleNodes()
        {
            var nodes = new List<JumpNode>();
            string[] names = { "香港 01", "香港 02 IPLC", "日本 东京 01", "新加坡 01", "美国 洛杉矶 01", "台湾 01", "韩国 首尔 01", "英国 伦敦 01", "德国 法兰克福 01", "美国 圣何塞 02", "日本 大阪 02", "香港 03 专线" };
            string[] types = { "ss", "trojan", "vmess", "hysteria2", "vless", "ss" };
            for (int i = 0; i < names.Length; i++)
                nodes.Add(new JumpNode { Name = names[i], Protocol = types[i % types.Length], Host = "n" + (i + 1) + ".example.com", Port = 443 + i });
            return nodes;
        }

        /// <summary>
        /// The nodes ticked, or null when cancelled. <paramref name="ticked"/>: the ones ticked when it opens
        /// (the setup wizard's picks); none when null.
        /// </summary>
        public static List<JumpNode> Pick(IWin32Window owner, List<JumpNode> nodes, string source, ICollection<JumpNode> ticked = null)
        {
            using (var f = new SubscriptionPicker(nodes, source))
            {
                if (ticked != null)
                    for (int i = 0; i < nodes.Count; i++)
                        if (ticked.Contains(nodes[i])) f._list.SetItemChecked(i, true);
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                return f._list.CheckedIndices.Cast<int>().Select(i => f._nodes[i]).ToList();
            }
        }
    }
}

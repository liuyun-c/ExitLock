using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace ExitLock
{
    /// <summary>
    /// The built-in core's API (HTTP on 127.0.0.1, its port and secret from core-host.txt and its
    /// config) and its TUN adapter. The kill switch stays on throughout: a reload keeps the TUN up,
    /// and anything outside the TUN is blocked by the firewall anyway.
    /// </summary>
    static class CoreApi
    {
        /// <summary>The TUN adapter's name: core-host.txt's (ExitLock).</summary>
        public static string TunDevice()
        {
            string t = CoreHost.Current.Tun;
            return t.Length > 0 ? t : CoreHost.BuiltinTun;
        }

        /// <summary>The built-in core's TUN: the adapter of that name.</summary>
        public static bool IsTun(NetworkInterface n, string device)
        {
            return string.Equals(n.Name, device, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The TUN adapter, one that is up first; null when there is none.</summary>
        public static NetworkInterface FindTun()
        {
            string device = TunDevice();
            NetworkInterface seen = null;
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (!IsTun(n, device)) continue;
                if (n.OperationalStatus == OperationalStatus.Up) return n;
                if (seen == null) seen = n;
            }
            return seen;
        }

        /// <summary>The proxy port (mixed-port): core-host.txt's, else the config's, else 7897.</summary>
        public static int MixedPort { get { return CoreHost.Current.MixedPort; } }

        /// <summary>
        /// The config the built-in core runs was written since <paramref name="since"/> and has every one
        /// of <paramref name="needles"/>: 管理节点's changes reached it.
        /// </summary>
        public static bool RuntimeHas(DateTime since, IEnumerable<string> needles)
        {
            try
            {
                string path = CoreHost.Current.Config.Length > 0 ? CoreHost.Current.Config : CoreHost.BuiltinConfigPath;
                if (File.GetLastWriteTime(path) < since.AddSeconds(-2)) return false;
                string t = File.ReadAllText(path, Encoding.UTF8);
                return needles.All(n => t.Contains(n));
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ core API

        /// <summary>Where the header ends: the index of the first CR LF CR LF, or -1.</summary>
        static int HeaderEnd(byte[] b, int len)
        {
            for (int i = 0; i + 3 < len; i++)
                if (b[i] == 13 && b[i + 1] == 10 && b[i + 2] == 13 && b[i + 3] == 10) return i;
            return -1;
        }

        /// <summary>One request to the core API. Returns the response body ("" when empty), or null (status in <paramref name="status"/>).</summary>
        static string Call(string method, string path, string json, int timeoutMs, out int status)
        {
            status = 0;
            string endpoint, secret;
            if (!CoreHost.Current.Endpoint(out endpoint, out secret)) return null;
            try
            {
                using (Stream c = Open(endpoint))
                {
                    // HTTP/1.0: no chunked encoding, server closes when done.
                    byte[] content = json == null ? new byte[0] : Encoding.UTF8.GetBytes(json);
                    string req = method + " " + path + " HTTP/1.0\r\nHost: localhost\r\n" +
                                 (secret.Length > 0 ? "Authorization: Bearer " + secret + "\r\n" : "") +
                                 (json != null ? "Content-Type: application/json\r\nContent-Length: " + content.Length + "\r\n" : "") + "\r\n";
                    byte[] b = Encoding.UTF8.GetBytes(req);
                    c.Write(b, 0, b.Length);
                    if (content.Length > 0) c.Write(content, 0, content.Length);
                    c.Flush();
                    var ms = new MemoryStream();
                    if (!c.CopyToAsync(ms).Wait(timeoutMs)) return null;
                    // decoded from the stream's own buffer, the body only (no copies of a large /connections)
                    byte[] buf = ms.GetBuffer();
                    int len = (int)ms.Length;
                    int head = HeaderEnd(buf, len);
                    Match m = Regex.Match(Encoding.ASCII.GetString(buf, 0, Math.Min(len, head < 0 ? 64 : head)), @"^HTTP/\d\.\d (\d{3})");
                    if (m.Success) status = int.Parse(m.Groups[1].Value);
                    CallWorked();
                    return head < 0 ? null : Encoding.UTF8.GetString(buf, head + 4, len - head - 4);
                }
            }
            catch (Exception e)
            {
                CallFailed(method + " " + Regex.Replace(path, @"\?.*$", "") + ": " + e.GetType().Name);
                return null;
            }
        }

        // Calls that failed in a row. Logged when the API stops answering and when it answers again, not
        // for each call (the traffic meter, the checks and the main window call it every few seconds).
        static int _callFails;

        static void CallFailed(string what)
        {
            if (Interlocked.Increment(ref _callFails) == 1) App.Log("core api " + what + " (more failures are not logged until it answers again)");
        }

        static void CallWorked()
        {
            int n = Interlocked.Exchange(ref _callFails, 0);
            if (n > 0) App.Log("core api answers again (after " + n + " failed call" + (n == 1 ? "" : "s") + ")");
        }

        /// <summary>A stream to the core's API: TCP to 127.0.0.1 ("http:&lt;host:port&gt;").</summary>
        static Stream Open(string endpoint)
        {
            if (!endpoint.StartsWith("http:", StringComparison.Ordinal)) throw new NotSupportedException(endpoint);
            string hp = endpoint.Substring(5);
            int i = hp.LastIndexOf(':');
            var tcp = new System.Net.Sockets.TcpClient();
            if (!tcp.ConnectAsync(hp.Substring(0, i), int.Parse(hp.Substring(i + 1), CultureInfo.InvariantCulture)).Wait(3000))
            {
                tcp.Close();
                throw new TimeoutException("connect");
            }
            return new TcpOwner(tcp);
        }

        /// <summary>A TCP connection's stream that closes the connection with it.</summary>
        sealed class TcpOwner : Stream
        {
            readonly System.Net.Sockets.TcpClient _c;
            readonly System.Net.Sockets.NetworkStream _s;
            public TcpOwner(System.Net.Sockets.TcpClient c) { _c = c; _s = c.GetStream(); }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { _s.Flush(); }
            public override int Read(byte[] buffer, int offset, int count) { return _s.Read(buffer, offset, count); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { _s.Write(buffer, offset, count); }
            protected override void Dispose(bool disposing) { if (disposing) { _s.Dispose(); _c.Close(); } base.Dispose(disposing); }
        }

        /// <summary>
        /// Has the running core load <paramref name="path"/> (PUT /configs?force=true; mihomo takes only a
        /// file in its home folder). Returns an error, or null.
        /// </summary>
        public static string ReloadConfig(string path)
        {
            int status;
            string json = new JavaScriptSerializer().Serialize(new Dictionary<string, string> { { "path", path } });
            string body = Call("PUT", "/configs?force=true", json, 20000, out status);
            if (status == 204 || status == 200) return null;
            if (body == null && status == 0) return L.T("无法连接内核", "Cannot reach the core");
            return L.T("内核未能加载配置（HTTP ", "The core did not load the config (HTTP ") + status + (string.IsNullOrEmpty(body) ? "" : L.T("：", ": ") + body.Trim()) + L.T("）", ")");
        }

        /// <summary>The running core's version (GET /version), or null when the API does not answer.</summary>
        public static string CoreVersionNow()
        {
            int status;
            Dictionary<string, object> j = Get("/version", 3000, out status);
            object v;
            return j != null && j.TryGetValue("version", out v) ? Convert.ToString(v) : null;
        }

        /// <summary>GET on the core API. Returns the parsed JSON body, or null (status in <paramref name="status"/>).</summary>
        static Dictionary<string, object> Get(string path, int timeoutMs, out int status)
        {
            string body = Call("GET", path, null, timeoutMs, out status);
            if (string.IsNullOrEmpty(body)) return null;
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(body) as Dictionary<string, object>; }
            catch (Exception e)
            {
                App.Log("core api GET " + Regex.Replace(path, @"\?.*$", "") + ": " + e.GetType().Name);
                return null;
            }
        }

        /// <summary>
        /// The member a select group is using in the running core, or null when the API
        /// is unreachable. <paramref name="all"/> gets the group's members.
        /// </summary>
        public static string GroupNow(string group, out List<string> all)
        {
            all = null;
            int status;
            Dictionary<string, object> j = Get("/proxies/" + Uri.EscapeDataString(group), 5000, out status);
            object a, now;
            if (j == null || !j.TryGetValue("all", out a) || !(a is object[])) return null;
            all = ((object[])a).Select(o => Convert.ToString(o)).ToList();
            return j.TryGetValue("now", out now) ? Convert.ToString(now) : null;
        }

        /// <summary>
        /// Selects a member of a select group in the running core (as 管理节点 does;
        /// the core remembers it across restarts). Returns an error, or null.
        /// </summary>
        public static string Select(string group, string member)
        {
            int status;
            string json = new JavaScriptSerializer().Serialize(new Dictionary<string, string> { { "name", member } });
            string body = Call("PUT", "/proxies/" + Uri.EscapeDataString(group), json, 8000, out status);
            if (status == 204 || status == 200) return null;
            if (body == null && status == 0) return L.T("无法连接内核", "Cannot reach the core");
            return L.T("内核拒绝了请求（HTTP ", "The core refused (HTTP ") + status + (string.IsNullOrEmpty(body) ? "" : L.T("：", ": ") + body.Trim()) + L.T("）", ")");
        }

        /// <summary>The running core's mode (GET /configs): rule, global or direct, in lower case; null when the API does not answer.</summary>
        public static string ModeNow()
        {
            int status;
            Dictionary<string, object> j = Get("/configs", 3000, out status);
            object v;
            return j != null && j.TryGetValue("mode", out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture).Trim().ToLowerInvariant() : null;
        }

        /// <summary>
        /// Sets the running core's mode (PATCH /configs; the core does not write it back to its config file). Returns an error, or null.
        /// </summary>
        public static string SetMode(string mode)
        {
            int status;
            string json = new JavaScriptSerializer().Serialize(new Dictionary<string, string> { { "mode", mode } });
            string body = Call("PATCH", "/configs", json, 5000, out status);
            if (status == 204 || status == 200) return null;
            if (body == null && status == 0) return L.T("无法连接内核", "Cannot reach the core");
            return L.T("内核拒绝了请求（HTTP ", "The core refused (HTTP ") + status + (string.IsNullOrEmpty(body) ? "" : L.T("：", ": ") + body.Trim()) + L.T("）", ")");
        }

        /// <summary>A rule provider as the running core reports it.</summary>
        public sealed class RuleProvider
        {
            public string Name = "", Vehicle = "", UpdatedAt = "";
            public int Rules;
        }

        /// <summary>The core's rule providers (GET /providers/rules), or null when the API is unreachable.</summary>
        public static List<RuleProvider> RuleProviders()
        {
            int status;
            Dictionary<string, object> j = Get("/providers/rules", 5000, out status);
            object p;
            if (j == null || !j.TryGetValue("providers", out p) || !(p is Dictionary<string, object>)) return null;
            var list = new List<RuleProvider>();
            foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)p)
            {
                var d = kv.Value as Dictionary<string, object>;
                if (d == null) continue;
                object v;
                var r = new RuleProvider { Name = kv.Key };
                if (d.TryGetValue("vehicleType", out v)) r.Vehicle = Convert.ToString(v);
                if (d.TryGetValue("updatedAt", out v)) r.UpdatedAt = Convert.ToString(v);
                if (d.TryGetValue("ruleCount", out v)) { try { r.Rules = Convert.ToInt32(v); } catch { } }
                list.Add(r);
            }
            return list;
        }

        /// <summary>
        /// Has the core download its empty HTTP rule providers again (PUT /providers/rules/&lt;name&gt;,
        /// as a dashboard's 更新 does). Mihomo does not retry a first download that
        /// failed (say, while TUN was still coming up): the provider stays empty for its whole
        /// interval, a day here. Returns null when all of them loaded, else what went wrong.
        /// </summary>
        public static string RefetchEmptyRuleProviders()
        {
            List<RuleProvider> all = RuleProviders();
            if (all == null) return L.T("无法连接内核", "Cannot reach the core");
            var errors = new List<string>();
            foreach (RuleProvider r in all.Where(x => x.Rules == 0 && string.Equals(x.Vehicle, "HTTP", StringComparison.OrdinalIgnoreCase)))
            {
                int status;
                string body = Call("PUT", "/providers/rules/" + Uri.EscapeDataString(r.Name), null, 60000, out status);
                App.Log("rule provider " + r.Name + " refetch: HTTP " + status + (string.IsNullOrEmpty(body) ? "" : " " + body.Trim()));
                if (status == 204 || status == 200) continue;
                string why = status == 0 ? L.T("内核无响应", "the core did not answer") : "HTTP " + status;
                try
                {
                    var j = new JavaScriptSerializer().DeserializeObject(body ?? "") as Dictionary<string, object>;
                    object m;
                    // "Get \"https://cdn.jsdelivr.net/...\": net/http: TLS handshake timeout": the URL is in the profile already.
                    if (j != null && j.TryGetValue("message", out m)) why = Regex.Replace(Convert.ToString(m), @"^Get ""[^""]*"":\s*", "");
                }
                catch { }
                errors.Add(r.Name + L.T("：", ": ") + why);
            }
            return errors.Count == 0 ? null : string.Join("; ", errors);
        }

        /// <summary>
        /// Closes the open connections that go through <paramref name="proxy"/>, so they
        /// reconnect through the newly selected one instead of keeping the old IP.
        /// Returns how many were closed, or -1 when the API is unreachable.
        /// </summary>
        public static int CloseConnectionsVia(string proxy) { return CloseConnectionsVia(new[] { proxy }); }

        /// <summary>Closes the open connections whose chain has any of <paramref name="proxies"/>; -1 when the API is unreachable.</summary>
        public static int CloseConnectionsVia(ICollection<string> proxies)
        {
            int status;
            Dictionary<string, object> j = Get("/connections", 8000, out status);
            object conns;
            if (j == null || !j.TryGetValue("connections", out conns)) return -1;
            int n = 0;
            foreach (object o in (conns as object[]) ?? new object[0])
            {
                var c = o as Dictionary<string, object>;
                object chains, id;
                if (c == null || !c.TryGetValue("chains", out chains) || !c.TryGetValue("id", out id)) continue;
                if (!((chains as object[]) ?? new object[0]).Any(x => proxies.Contains(Convert.ToString(x)))) continue;
                Call("DELETE", "/connections/" + Uri.EscapeDataString(Convert.ToString(id)), null, 3000, out status);
                n++;
            }
            return n;
        }

        /// <summary>The core's open connections (GET /connections) as it gives them, or null when the API is unreachable.</summary>
        public static object[] Connections()
        {
            int status;
            Dictionary<string, object> j = Get("/connections", 5000, out status);
            if (j == null) return null;
            object conns;
            return j.TryGetValue("connections", out conns) ? (conns as object[]) ?? new object[0] : new object[0];
        }

        /// <summary>Members of a proxy group as the running core sees them, or null when the API is unreachable.</summary>
        public static List<string> GroupMembers(string group)
        {
            int status;
            Dictionary<string, object> j = Get("/proxies/" + Uri.EscapeDataString(group), 5000, out status);
            object all;
            if (j == null || !j.TryGetValue("all", out all) || !(all is object[])) return null;
            return ((object[])all).Select(o => Convert.ToString(o)).ToList();
        }

        /// <summary>Latency through one node in ms, or null with the reason in <paramref name="error"/>.</summary>
        public static int? Delay(string proxy, out string error)
        {
            error = null;
            int status;
            Dictionary<string, object> j = Get("/proxies/" + Uri.EscapeDataString(proxy) +
                "/delay?timeout=8000&url=" + Uri.EscapeDataString("https://www.gstatic.com/generate_204"), 15000, out status);
            object d;
            if (j != null && j.TryGetValue("delay", out d))
            {
                int ms = Convert.ToInt32(d);
                if (ms > 0) return ms;
            }
            object msg;
            error = j == null ? (status == 0 ? L.T("无法连接内核", "Cannot reach the core") : "HTTP " + status)
                  : j.TryGetValue("message", out msg) ? Convert.ToString(msg) : L.T("超时", "timed out");
            return null;
        }
    }
}

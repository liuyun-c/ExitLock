using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ExitLock
{
    /// <summary>What the look-back site said one way out of this PC came from, or why it did not answer.</summary>
    sealed class LookbackProbe
    {
        public string Key = "";        // tun, proxy, v6, bypass
        public bool Reached;
        public string Ip = "", Country = "", Org = "";
        public string Error = "";      // why not reached (for the log and the line), "" when reached
        public bool Skipped;           // not tried (no IPv6 address for the site, no physical adapter found)
    }

    /// <summary>One line of the look-back's result.</summary>
    sealed class LookbackLine
    {
        public Mark Mark;
        public string Text = "";
    }

    /// <summary>
    /// 外部回看: the user's own Cloudflare Worker (scripts\lookback-worker.js, free account) says what the
    /// outside sees of a request. ExitLock asks it four ways: the normal way (through the TUN), through
    /// the proxy port, straight to its IPv6 address, and bound to the physical adapter (around the TUN,
    /// as a program that ignores it would). Every answer must be the overseas exit, or no answer at all;
    /// the real address answering is a leak. The site's address and token live in lookback.txt in the
    /// data folder; IPs are shown and logged only masked. Its page in a browser checks WebRTC too.
    /// </summary>
    static class Lookback
    {
        public const string Placeholder = "__EXITLOCK_TOKEN__";
        public const int TimeoutMs = 8000;
        public static string FilePath { get { return Path.Combine(Paths.DataDir, "lookback.txt"); } }
        public static string ScriptPath { get { return Path.Combine(Paths.RootDir, "scripts", "lookback-worker.js"); } }

        /// <summary>The site's address ("https://name.account.workers.dev"), or "" before one is given.</summary>
        public static string Site { get { Load(); return _site; } }

        /// <summary>The secret path part, made once (24 hex characters).</summary>
        public static string Token
        {
            get
            {
                Load();
                lock (Lock)
                {
                    if (_token == null) { _token = NewToken(); Save(); }
                    return _token;
                }
            }
        }

        static string _site, _token;
        static bool _loaded;
        static readonly object Lock = new object();

        static void Load()
        {
            lock (Lock)
            {
                if (_loaded) return;
                _loaded = true;
                _site = "";
                try
                {
                    if (File.Exists(FilePath))
                        foreach (string l in File.ReadAllLines(FilePath))
                        {
                            if (l.StartsWith("site=", StringComparison.Ordinal)) _site = CleanSite(l.Substring(5)) ?? "";
                            else if (l.StartsWith("token=", StringComparison.Ordinal) && Regex.IsMatch(l.Substring(6), "^[0-9a-f]{24}$")) _token = l.Substring(6);
                        }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Paths.DataDir);
                File.WriteAllText(FilePath, "site=" + _site + "\r\n" + (_token != null ? "token=" + _token + "\r\n" : ""), new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static string NewToken()
        {
            var b = new byte[12];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return string.Concat(b.Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
        }

        /// <summary>Saves the site's address; false when it is not an https address.</summary>
        public static bool SetSite(string input)
        {
            string s = CleanSite(input);
            if (s == null) return false;
            Load();
            lock (Lock) { _site = s; Save(); }
            return true;
        }

        /// <summary>"name.workers.dev", "https://name.workers.dev/abc/" → "https://name.workers.dev"; null when it is not a host (or not https).</summary>
        public static string CleanSite(string input)
        {
            string s = (input ?? "").Trim();
            if (s.Length == 0) return null;
            if (!s.Contains("://")) s = "https://" + s;
            Uri u;
            if (!Uri.TryCreate(s, UriKind.Absolute, out u) || u.Scheme != Uri.UriSchemeHttps || u.HostNameType != UriHostNameType.Dns || !u.IsDefaultPort) return null;
            if (!u.Host.Contains(".")) return null;
            return "https://" + u.IdnHost.ToLowerInvariant();
        }

        /// <summary>The worker's code with this PC's token in it, for the user to paste into Cloudflare.</summary>
        public static string WorkerCode(string template, string token)
        {
            if (template == null || !template.Contains(Placeholder)) throw new InvalidDataException(L.T("回看站代码不完整", "The look-back site's code is incomplete"));
            return template.Replace(Placeholder, token);
        }

        /// <summary>The page that checks a browser: the exit IP after #, which the browser does not send.</summary>
        public static string PageUrl(string site, string token, string exitIp)
        {
            return site + "/" + token + "/" + (string.IsNullOrEmpty(exitIp) ? "" : "#exit=" + exitIp);
        }

        /// <summary>The site's answer to /ip: its address and where it is; null when it is not one.</summary>
        public static LookbackProbe ParseSeen(string json)
        {
            try
            {
                var d = new JavaScriptSerializer().DeserializeObject(json ?? "") as Dictionary<string, object>;
                if (d == null) return null;
                object ip, c, o;
                d.TryGetValue("ip", out ip);
                IPAddress a;
                if (!(ip is string) || !IPAddress.TryParse((string)ip, out a)) return null;
                d.TryGetValue("country", out c);
                d.TryGetValue("org", out o);
                return new LookbackProbe { Reached = true, Ip = a.ToString(), Country = c as string ?? "", Org = o as string ?? "" };
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        /// <summary>The body of an HTTP/1.1 response (Content-Length, chunked or to the end); null when it is not 200.</summary>
        public static string Body(byte[] raw)
        {
            string s = Encoding.UTF8.GetString(raw ?? new byte[0]);
            int end = s.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0 || !Regex.IsMatch(s, @"^HTTP/1\.[01] 200 ")) return null;
            string head = s.Substring(0, end), body = s.Substring(end + 4);
            if (Regex.IsMatch(head, @"(?im)^transfer-encoding:\s*chunked\s*$"))
            {
                var sb = new StringBuilder();
                int i = 0;
                while (i < body.Length)
                {
                    int nl = body.IndexOf("\r\n", i, StringComparison.Ordinal);
                    if (nl < 0) break;
                    int n;
                    if (!int.TryParse(body.Substring(i, nl - i).Split(';')[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) || n == 0) break;
                    if (nl + 2 + n > body.Length) break;
                    sb.Append(body, nl + 2, n);
                    i = nl + 2 + n + 2;
                }
                return sb.ToString();
            }
            return body;
        }

        // ------------------------------------------------------------ the four ways

        /// <summary>
        /// Asks the site all four ways at once. <paramref name="mixedPort"/>: the core's proxy port, also
        /// used to look up the site's real addresses (DNS over HTTPS through the exit, so the TUN's own
        /// DNS answers do not hide them). <paramref name="tun"/>: the TUN adapter's name (left out when
        /// looking for the physical one).
        /// </summary>
        public static List<LookbackProbe> Run(string site, string token, int mixedPort, string tun)
        {
            string host = new Uri(site).Host, path = "/" + token + "/ip";
            Func<string, Func<LookbackProbe>, Task<LookbackProbe>> go = (key, f) => Task.Run(() =>
            {
                LookbackProbe p;
                try { p = f(); }
                catch (Exception e) when (e is IOException || e is SocketException || e is AuthenticationException || e is TimeoutException || e is InvalidOperationException || e is WebException)
                {
                    p = new LookbackProbe { Error = Short(e) };
                }
                p.Key = key;
                return p;
            });
            Task<LookbackProbe> normal = go("tun", () => Ask(host, path, () => Connect(host, 443, null, null)));
            Task<LookbackProbe> proxy = go("proxy", () => Ask(host, path, () => ConnectVia(mixedPort, host)));
            Task<LookbackProbe> v6 = go("v6", () =>
            {
                IPAddress a = Resolve(host, "AAAA", mixedPort);
                if (a == null) return new LookbackProbe { Skipped = true, Error = L.T("回看站没有 IPv6 地址", "the look-back site has no IPv6 address") };
                return Ask(host, path, () => Connect(null, 443, a, null));
            });
            Task<LookbackProbe> bypass = go("bypass", () =>
            {
                NetworkInterface nic = Physical(tun);
                if (nic == null) return new LookbackProbe { Skipped = true, Error = L.T("找不到物理网卡", "no physical adapter found") };
                IPAddress a = Resolve(host, "A", mixedPort);
                if (a == null) return new LookbackProbe { Error = L.T("查不到回看站的地址", "the look-back site's address was not found") };
                return Ask(host, path, () => Connect(null, 443, a, nic));
            });
            var all = new List<LookbackProbe> { normal.Result, proxy.Result, v6.Result, bypass.Result };
            App.Log("lookback: " + string.Join(" ", all.Select(p => p.Key + "=" + (p.Reached ? AiExits.Mask(p.Ip) + " " + p.Country : p.Skipped ? "skipped" : "no (" + p.Error + ")"))));
            return all;
        }

        static string Short(Exception e)
        {
            var se = e as SocketException ?? e.InnerException as SocketException;
            if (se != null) return se.SocketErrorCode.ToString();
            return e.GetType().Name;
        }

        static LookbackProbe Ask(string host, string path, Func<Stream> open)
        {
            using (Stream raw = open())
            using (var tls = new SslStream(raw, false))
            {
                tls.ReadTimeout = tls.WriteTimeout = TimeoutMs;
                tls.AuthenticateAsClient(host, null, SslProtocols.Tls12, true);
                byte[] req = Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\nHost: " + host + "\r\nUser-Agent: ExitLock\r\nAccept: application/json\r\nConnection: close\r\n\r\n");
                tls.Write(req, 0, req.Length);
                var ms = new MemoryStream();
                tls.CopyTo(ms);
                string body = Body(ms.ToArray());
                LookbackProbe p = body == null ? null : ParseSeen(body);
                if (p == null) throw new InvalidOperationException(L.T("回看站返回的内容无法识别，请检查地址和代码", "the look-back site's answer was not recognized; check its address and code"));
                return p;
            }
        }

        /// <summary>A TCP connection: by name (through whatever the system does), or to an address, optionally out of one adapter only.</summary>
        static Stream Connect(string host, int port, IPAddress addr, NetworkInterface nic)
        {
            AddressFamily fam = addr != null ? addr.AddressFamily : AddressFamily.InterNetwork;
            var s = new Socket(fam, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                if (nic != null)
                {
                    // IP_UNICAST_IF: out of this adapter whatever the routes say, as a program that goes around the TUN would
                    int index = nic.GetIPProperties().GetIPv4Properties().Index;
                    s.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(index));
                }
                IAsyncResult ar = addr != null ? s.BeginConnect(addr, port, null, null) : s.BeginConnect(host, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(TimeoutMs)) throw new TimeoutException();
                s.EndConnect(ar);
                return new NetworkStream(s, true);
            }
            catch { s.Close(); throw; }
        }

        /// <summary>A tunnel to host:443 through the core's proxy port (HTTP CONNECT).</summary>
        static Stream ConnectVia(int port, string host)
        {
            Stream st = Connect(null, port, IPAddress.Loopback, null);
            try
            {
                st.ReadTimeout = st.WriteTimeout = TimeoutMs;
                byte[] req = Encoding.ASCII.GetBytes("CONNECT " + host + ":443 HTTP/1.1\r\nHost: " + host + ":443\r\n\r\n");
                st.Write(req, 0, req.Length);
                var head = new StringBuilder();
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    int b = st.ReadByte();
                    if (b < 0 || head.Length > 4096) throw new IOException("proxy closed");
                    head.Append((char)b);
                }
                if (!Regex.IsMatch(head.ToString(), @"^HTTP/1\.[01] 200")) throw new IOException("proxy refused");
                return st;
            }
            catch { st.Close(); throw; }
        }

        /// <summary>The site's first A or AAAA address from Cloudflare's DNS over HTTPS, through the proxy port; null when none.</summary>
        static IPAddress Resolve(string host, string type, int mixedPort)
        {
            const string doh = "cloudflare-dns.com";
            using (Stream raw = ConnectVia(mixedPort, doh))
            using (var tls = new SslStream(raw, false))
            {
                tls.ReadTimeout = tls.WriteTimeout = TimeoutMs;
                tls.AuthenticateAsClient(doh, null, SslProtocols.Tls12, true);
                byte[] req = Encoding.ASCII.GetBytes("GET /dns-query?name=" + Uri.EscapeDataString(host) + "&type=" + type + " HTTP/1.1\r\nHost: " + doh +
                                                     "\r\nAccept: application/dns-json\r\nConnection: close\r\n\r\n");
                tls.Write(req, 0, req.Length);
                var ms = new MemoryStream();
                tls.CopyTo(ms);
                return FirstAddress(Body(ms.ToArray()), type == "AAAA" ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);
            }
        }

        /// <summary>The first address of that family in a DNS JSON answer ("Answer":[{"data":"…"}]); null when none.</summary>
        public static IPAddress FirstAddress(string json, AddressFamily fam)
        {
            try
            {
                var d = new JavaScriptSerializer().DeserializeObject(json ?? "") as Dictionary<string, object>;
                object ans;
                if (d == null || !d.TryGetValue("Answer", out ans) || !(ans is object[])) return null;
                foreach (object o in (object[])ans)
                {
                    var r = o as Dictionary<string, object>;
                    object data;
                    IPAddress a;
                    if (r != null && r.TryGetValue("data", out data) && data is string && IPAddress.TryParse((string)data, out a) && a.AddressFamily == fam) return a;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return null;
        }

        /// <summary>The adapter with the default route that is not the TUN: up, IPv4, a gateway.</summary>
        static NetworkInterface Physical(string tun)
        {
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                if (!string.IsNullOrEmpty(tun) && CoreApi.IsTun(n, tun)) continue;
                try
                {
                    IPInterfaceProperties p = n.GetIPProperties();
                    if (p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) &&
                        p.UnicastAddresses.Any(u => u.Address.AddressFamily == AddressFamily.InterNetwork)) return n;
                }
                catch (NetworkInformationException) { }
            }
            return null;
        }

        // ------------------------------------------------------------ what it means

        static bool Same(string a, string b)
        {
            string ma = AiExits.Mask(a), mb = AiExits.Mask(b);
            return ma.Length > 0 && ma == mb;
        }

        static string Where(LookbackProbe p)
        {
            string at = p.Country + (p.Org.Length > 0 ? (p.Country.Length > 0 ? ", " : "") + p.Org : "");
            return AiExits.Mask(p.Ip) + (at.Length > 0 ? " (" + at + ")" : "");
        }

        /// <summary>
        /// One line per way out. <paramref name="exitIp"/>: the overseas exit the last check saw ("" when
        /// unknown); <paramref name="realIp"/>: this PC's own address (the domestic check's); <paramref name="guarded"/>:
        /// protection is on, so going around the TUN must fail.
        /// </summary>
        public static List<LookbackLine> Decide(List<LookbackProbe> probes, string exitIp, string realIp, bool guarded)
        {
            var lines = new List<LookbackLine>();
            foreach (LookbackProbe p in probes)
            {
                string name = p.Key == "tun" ? L.T("普通连接", "Normal connection")
                            : p.Key == "proxy" ? L.T("经代理端口", "Through the proxy port")
                            : p.Key == "v6" ? L.T("直连 IPv6", "Straight over IPv6")
                            : L.T("绕过 TUN，走物理网卡", "Around the TUN, out of the physical adapter");
                var l = new LookbackLine();
                bool real = p.Reached && Same(p.Ip, realIp);
                bool exit = p.Reached && Same(p.Ip, exitIp);
                if (p.Skipped) { l.Mark = Mark.Info; l.Text = name + L.T("：未测（", ": not tried (") + p.Error + L.T("）", ")"); }
                else if (real)
                {
                    bool expected = p.Key == "bypass" && !guarded;
                    l.Mark = expected ? Mark.Info : Mark.Fail;
                    l.Text = name + L.T("：外部看到真实地址 ", ": the outside sees the real address ") + Where(p) +
                             (expected ? L.T("（断网保护未开启）", " (protection is off)") : L.T("，发生泄漏", ": a leak"));
                }
                else if (p.Key == "tun" || p.Key == "proxy")
                {
                    if (!p.Reached) { l.Mark = Mark.Warn; l.Text = name + L.T("：回看站无响应（", ": the look-back site did not answer (") + p.Error + L.T("）", ")"); }
                    else if (exit || exitIp.Length == 0) { l.Mark = exitIp.Length == 0 ? Mark.Info : Mark.Ok; l.Text = name + L.T("：外部看到 ", ": the outside sees ") + Where(p) + (exit ? L.T("，即海外出口", ", the overseas exit") : ""); }
                    else { l.Mark = Mark.Warn; l.Text = name + L.T("：外部看到 ", ": the outside sees ") + Where(p) + L.T("，与上次查到的海外出口不一致", ", not the overseas exit seen in the last check"); }
                }
                else if (!p.Reached) { l.Mark = Mark.Ok; l.Text = name + L.T("：无法连接（", ": cannot get out (") + p.Error + L.T("），未绕过出口", "), nothing goes around the exit"); }
                else if (exit) { l.Mark = Mark.Ok; l.Text = name + L.T("：同样经过海外出口 ", ": goes through the overseas exit too, ") + Where(p); }
                else { l.Mark = Mark.Warn; l.Text = name + L.T("：外部看到另一个地址 ", ": the outside sees another address, ") + Where(p); }
                lines.Add(l);
            }
            return lines;
        }
    }
}

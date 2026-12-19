using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ExitLock
{
    /// <summary>
    /// 局域网网关: the built-in core opens a second proxy port (mixed: HTTP and SOCKS5) on this PC's own
    /// local-network address, behind a user name and password, so a phone or tablet on the same Wi-Fi can
    /// set it as its Wi-Fi proxy and go out through the same exit, rules and AI gate as this PC. The usual
    /// port (127.0.0.1) stays as it is. It fails closed: when the core stops, the port is gone and the
    /// phone's proxied apps get nothing (phones do not fall back to going direct); apps on the phone that
    /// ignore its Wi-Fi proxy were never covered.
    ///
    /// The port goes into the core's config as one listener (<see cref="Apply"/>), bound only to a private
    /// address (10/8, 172.16/12, 192.168/16) of the adapter with the default route, never 0.0.0.0, and
    /// TCP only. Windows Firewall needs an inbound rule for it (scripts\lan_gateway.ps1, elevated, local
    /// subnet, private and domain networks). Settings in lan-gateway.txt in the data folder.
    /// </summary>
    static class LanGateway
    {
        public const string ListenerName = "exitlock-lan";
        public const string User = "exitlock";
        public const int DefaultPort = 7899;
        /// <summary>The first line of the listeners key when ExitLock made it (the profile had none).</summary>
        public const string OwnKey = "listeners: # ExitLock LAN gateway";

        public static string FilePath { get { return Path.Combine(Paths.DataDir, "lan-gateway.txt"); } }

        public sealed class Settings
        {
            public bool On;
            public int Port = DefaultPort;
            public string Password = "";
        }

        // ------------------------------------------------------------ settings

        public static Settings Read()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = raw.IndexOf('=');
                    if (i < 1) continue;
                    string k = raw.Substring(0, i).Trim(), v = raw.Substring(i + 1).Trim();
                    int n;
                    if (k == "on") s.On = v == "1";
                    else if (k == "port" && int.TryParse(v, out n) && PortOk(n)) s.Port = n;
                    else if (k == "password" && PasswordOk(v)) s.Password = v;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (s.Password.Length == 0) s.On = false; // never a port without a password
            return s;
        }

        public static void Save(Settings s)
        {
            Directory.CreateDirectory(Paths.DataDir);
            AtomicFile.WriteAllText(FilePath, "on=" + (s.On ? "1" : "0") + "\nport=" + s.Port + "\npassword=" + s.Password + "\n", new UTF8Encoding(false));
        }

        /// <summary>Letters and digits a phone keyboard types without mistakes (no 0/o, 1/l/i).</summary>
        const string PasswordChars = "abcdefghjkmnpqrstuvwxyz23456789";

        public static string NewPassword()
        {
            var b = new byte[16];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            var sb = new StringBuilder();
            foreach (byte x in b) sb.Append(PasswordChars[x % PasswordChars.Length]);
            return sb.ToString();
        }

        public static bool PasswordOk(string p)
        {
            return p != null && p.Length >= 12 && p.Length <= 64 && p.All(c => PasswordChars.IndexOf(c) >= 0);
        }

        /// <summary>A port for the gateway: not a system port, not the core's own proxy or API port.</summary>
        public static bool PortOk(int port)
        {
            return port >= 1024 && port <= 65535 && port != CoreHost.BuiltinControllerPort;
        }

        // ------------------------------------------------------------ the address

        /// <summary>True for 10/8, 172.16/12 and 192.168/16: an address of a home or office network.</summary>
        public static bool PrivateV4(IPAddress a)
        {
            if (a == null || a.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }

        /// <summary>
        /// This PC's private IPv4 address on the adapter with the default route (not the TUN, not a
        /// tunnel), or null: no such adapter, or its address is not a private one (a public address,
        /// a carrier's 100.64/10), where a port for the network would be a port for strangers.
        /// </summary>
        public static string LanAddress()
        {
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (CoreApi.IsTun(n, CoreHost.BuiltinTun)) continue;
                    IPInterfaceProperties p;
                    try { p = n.GetIPProperties(); } catch (NetworkInformationException) { continue; }
                    if (!p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))) continue;
                    UnicastIPAddressInformation u = p.UnicastAddresses.FirstOrDefault(x => PrivateV4(x.Address));
                    if (u != null) return u.Address.ToString();
                }
            }
            catch (NetworkInformationException) { }
            return null;
        }

        // ------------------------------------------------------------ the core's config

        /// <summary>
        /// <paramref name="config"/> with ExitLock's LAN listener taken out and, when <paramref name="lanIp"/>
        /// is given, put back on that address with <paramref name="port"/> and the password. Off (null
        /// address) gives back the text as it was before the gateway was ever turned on. A profile's own
        /// listeners stay; ours goes after its key, with the same indent. A non-empty flow list
        /// (listeners: [...]) is left alone: then the text comes back without our listener.
        /// </summary>
        public static string Apply(string config, string lanIp, int port, string password)
        {
            if (config == null) return null;
            string nl = config.Contains("\r\n") ? "\r\n" : "\n";
            var lines = config.Replace("\r\n", "\n").Split('\n').ToList();
            Remove(lines);
            if (lanIp != null && PortOk(port) && PasswordOk(password) && IPAddress.TryParse(lanIp, out IPAddress a) && PrivateV4(a))
                Insert(lines, lanIp, port, password);
            return string.Join(nl, lines);
        }

        static readonly Regex TopKey = new Regex(@"^[A-Za-z0-9_-]+\s*:");
        static readonly Regex ListenersKey = new Regex(@"^listeners\s*:\s*(#.*)?$");
        static readonly Regex Ours = new Regex(@"^(\s*)- name: " + ListenerName + @"\s*$");

        static void Remove(List<string> lines)
        {
            int own = lines.IndexOf(OwnKey);
            if (own >= 0)
            {
                int end = own + 1;
                while (end < lines.Count && (lines[end].StartsWith("- ", StringComparison.Ordinal) || lines[end].StartsWith("  ", StringComparison.Ordinal))) end++;
                lines.RemoveRange(own, end - own);
                return;
            }
            for (int i = 0; i < lines.Count; i++)
            {
                Match m = Ours.Match(lines[i]);
                if (!m.Success) continue;
                string deeper = m.Groups[1].Value + "  ";
                int end = i + 1;
                while (end < lines.Count && lines[end].StartsWith(deeper, StringComparison.Ordinal)) end++;
                lines.RemoveRange(i, end - i);
                return;
            }
        }

        static void Insert(List<string> lines, string ip, int port, string password)
        {
            int key = lines.FindIndex(l => ListenersKey.IsMatch(l));
            if (key < 0 && lines.Any(l => Regex.IsMatch(l, @"^listeners\s*:"))) return; // a flow list of the profile's own
            string ind = "";
            int at;
            if (key >= 0)
            {
                string next = lines.Skip(key + 1).FirstOrDefault(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("#", StringComparison.Ordinal));
                Match m = next == null ? Match.Empty : Regex.Match(next, @"^(\s*)- ");
                if (m.Success) ind = m.Groups[1].Value;
                at = key + 1;
            }
            else
            {
                // at the end, before the text's last line break
                at = lines.Count > 0 && lines[lines.Count - 1].Length == 0 ? lines.Count - 1 : lines.Count;
                lines.Insert(at++, OwnKey);
            }
            lines.InsertRange(at, new[]
            {
                ind + "- name: " + ListenerName,
                ind + "  type: mixed",
                ind + "  port: " + port,
                ind + "  listen: " + ip,
                ind + "  udp: false",
                ind + "  users:",
                ind + "  - username: " + User,
                ind + "    password: '" + password + "'",
            });
        }

        /// <summary>Where the core's config has the LAN port now ("192.168.1.5:7899"), or null.</summary>
        public static string Listening(string config)
        {
            if (config == null) return null;
            Match m = Regex.Match(config.Replace("\r\n", "\n"), @"(?m)^(\s*)- name: " + ListenerName + @"\s*\n\1  type: mixed\n\1  port: (\d+)\n\1  listen: (\S+)\n");
            return m.Success ? m.Groups[3].Value + ":" + m.Groups[2].Value : null;
        }

        /// <summary>What to type on the phone: the four values of its Wi-Fi proxy, one per line.</summary>
        public static string PhoneText(string ip, Settings s)
        {
            return L.T("服务器：", "Server: ") + ip + "\n" + L.T("端口：", "Port: ") + s.Port + "\n" +
                   L.T("用户名：", "User name: ") + User + "\n" + L.T("密码：", "Password: ") + s.Password;
        }

        /// <summary>The config with the gateway as the settings say, on this PC's address now.</summary>
        public static string ApplyNow(string config)
        {
            Settings s = Read();
            return Apply(config, s.On ? LanAddress() : null, s.Port, s.Password);
        }

        /// <summary>
        /// Writes the gateway into the built-in core's config as the settings say and has the core load it,
        /// when that changes the text. Returns an error, or null (also when nothing needed doing).
        /// </summary>
        public static string Refresh()
        {
            try
            {
                if (!CoreHost.Current.Installed || !File.Exists(CoreHost.BuiltinConfigPath)) return null;
                string before, after;
                lock (CoreHost.ConfigGate)
                {
                    before = File.ReadAllText(CoreHost.BuiltinConfigPath, Encoding.UTF8);
                    after = ApplyNow(before);
                    if (after == before) return null;
                    AtomicFile.WriteAllText(CoreHost.BuiltinConfigPath, after, new UTF8Encoding(false));
                }
                string err = CoreApi.ReloadConfig(CoreHost.BuiltinConfigPath);
                string now = Listening(after);
                App.Log("LAN gateway: " + (now != null ? "port " + now.Substring(now.LastIndexOf(':') + 1) + " on the local network" : "off") + (err == null ? ", reloaded" : "; reload: " + err));
                return err;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return L.T("无法写入内置内核的配置：", "Could not write the built-in core's config: ") + e.Message;
            }
        }

        static Timer _debounce;

        /// <summary>
        /// While the gateway is on, a new local address (another Wi-Fi, a new DHCP lease) moves the port to
        /// it a few seconds later; losing the private address takes the port away.
        /// </summary>
        public static void Watch()
        {
            NetworkChange.NetworkAddressChanged += (s, e) =>
            {
                if (!Read().On) return;
                lock (FilePathLock)
                {
                    if (_debounce == null) _debounce = new Timer(_ => { string err = Refresh(); if (err != null) App.Log("LAN gateway: " + err); }, null, Timeout.Infinite, Timeout.Infinite);
                    _debounce.Change(5000, Timeout.Infinite);
                }
            };
        }

        static readonly object FilePathLock = new object();
    }
}

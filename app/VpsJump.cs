using System;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace ExitLock
{
    /// <summary>Where to install a jump: the user's own VPS and how to log in to it (the password is never kept).</summary>
    sealed class VpsTarget
    {
        public string Host = "";
        public int Port = 22;
        public string User = "root";
        public string Password = "";
        public string KeyPath = "";   // an OpenSSH private key file instead of (or as well as) the password
        public string Sni = VpsJump.DefaultSni;
    }

    /// <summary>What scripts\vps_jump.sh reported, and the link ExitLock builds from it.</summary>
    sealed class VpsJumpResult
    {
        public bool Ok;
        public string Link;          // vless://… REALITY, ready for a jump box
        public int JumpPort;
        public string Error;         // shown to the user (L.T), null when Ok
        public string Fail;          // the script's EXITLOCK-FAIL code, when it got that far
        public string HostKey;       // SHA256:… of the VPS's SSH host key, to compare in the provider's console
        public bool PortReachable;   // a TCP connect from this PC to the jump's port went through
    }

    /// <summary>
    /// 一键自建跳板: the user types their VPS's address and root password (or a key file), and ExitLock logs
    /// in over SSH (SSH.NET), runs scripts\vps_jump.sh there and puts the jump it made into a jump box.
    /// The script installs the same pinned mihomo ExitLock runs as its own core, as a VLESS + REALITY
    /// (Vision) server under systemd; the keys are made on the VPS and stay there, so a second run gives
    /// the same link. The script goes over as the command's own text (base64), so the VPS needs no SFTP.
    /// The password lives only in the form and this call; the log gets the outcome, never the address.
    /// </summary>
    static class VpsJump
    {
        public const string DefaultSni = "www.microsoft.com";
        public const string ScriptName = "vps_jump.sh";
        public const int ConnectSeconds = 20, ScriptSeconds = 300;

        public static string ScriptPath { get { return Path.Combine(Paths.RootDir, "scripts", ScriptName); } }

        /// <summary>The script with LF line ends (a checkout on Windows may have given it CRLF, which sh refuses).</summary>
        public static string ScriptText(string path)
        {
            return File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n").TrimStart('\uFEFF');
        }

        /// <summary>The command run over SSH: the script as base64, piped to sh (with sudo -n for a user other than root).</summary>
        public static string Command(string script, string user, string sni)
        {
            string b64 = Convert.ToBase64String(new UTF8Encoding(false).GetBytes(script));
            string sh = string.Equals(user, "root", StringComparison.Ordinal) ? "sh" : "sudo -n sh";
            return "printf '%s' '" + b64 + "' | base64 -d | " + sh + " -s -- --sni " + SafeSni(sni) + " 2>&1";
        }

        public static string SafeSni(string sni)
        {
            sni = (sni ?? "").Trim();
            return Regex.IsMatch(sni, @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+$") ? sni : DefaultSni;
        }

        /// <summary>The host as typed, trimmed of a scheme, user@ and brackets; null when it is not a host name or IP.</summary>
        public static string CleanHost(string host)
        {
            string h = (host ?? "").Trim();
            int at = h.LastIndexOf('@');
            if (at >= 0) h = h.Substring(at + 1);
            h = Regex.Replace(h, @"^[a-z]+://", "", RegexOptions.IgnoreCase).TrimEnd('/');
            if (h.StartsWith("[") && h.EndsWith("]")) h = h.Substring(1, h.Length - 2);
            System.Net.IPAddress ip;
            if (System.Net.IPAddress.TryParse(h, out ip)) return ip.ToString();
            return Regex.IsMatch(h, @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)+$") ? h.ToLowerInvariant() : null;
        }

        /// <summary>
        /// Reads the script's output: the last EXITLOCK-JUMP line (port, uuid, pbk, sid, sni), or the
        /// EXITLOCK-FAIL code. False with <paramref name="fail"/> set (or empty when neither line came).
        /// </summary>
        public static bool ParseOutput(string output, out int port, out string uuid, out string pbk, out string sid, out string sni, out string fail)
        {
            port = 0; uuid = pbk = sid = sni = null; fail = "";
            string[] lines = (output ?? "").Replace("\r\n", "\n").Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string l = lines[i].Trim();
                if (l.StartsWith("EXITLOCK-FAIL", StringComparison.Ordinal)) { fail = l.Substring(13).Trim(); if (fail.Length == 0) fail = "?"; return false; }
                if (!l.StartsWith("EXITLOCK-JUMP ", StringComparison.Ordinal)) continue;
                Match m = Regex.Match(l, @"^EXITLOCK-JUMP port=(\d{1,5}) uuid=([0-9a-fA-F-]{36}) pbk=([A-Za-z0-9_-]{43}) sid=([0-9a-f]{0,16}) sni=([A-Za-z0-9.-]+)$");
                if (!m.Success) { fail = "bad-output"; return false; }
                int p;
                if (!int.TryParse(m.Groups[1].Value, out p) || p < 1 || p > 65535) { fail = "bad-output"; return false; }
                port = p; uuid = m.Groups[2].Value.ToLowerInvariant(); pbk = m.Groups[3].Value; sid = m.Groups[4].Value; sni = m.Groups[5].Value;
                return true;
            }
            return false;
        }

        /// <summary>The share link for the jump (the name 自建跳板 / My jump).</summary>
        public static string Link(string host, int port, string uuid, string pbk, string sid, string sni)
        {
            string h = host.IndexOf(':') >= 0 ? "[" + host + "]" : host;
            return "vless://" + uuid + "@" + h + ":" + port + "?encryption=none&flow=xtls-rprx-vision&security=reality&sni=" + sni +
                   "&fp=chrome&pbk=" + pbk + "&sid=" + sid + "&type=tcp#" + Uri.EscapeDataString(L.T("自建跳板", "My jump"));
        }

        /// <summary>What a script failure means for the user.</summary>
        public static string Reason(string fail)
        {
            string code = (fail ?? "").Split(' ')[0];
            switch (code)
            {
                case "not-root": return L.T("该账号不是 root，且无法免密使用 sudo：请使用 root 登录", "this account is not root and cannot use sudo without a password: log in as root");
                case "no-systemd": return L.T("该 VPS 的系统没有 systemd（需要 Debian、Ubuntu、CentOS 等常见 Linux）", "this VPS's system has no systemd (it needs a common Linux such as Debian, Ubuntu or CentOS)");
                case "arch": return L.T("该 VPS 的处理器架构不是 x86-64 或 ARM64", "this VPS's processor is neither x86-64 nor ARM64");
                case "download": return L.T("VPS 下载内核失败：可能无法连接 GitHub，请稍后重试", "the VPS could not download the core: it may not reach GitHub; try again later");
                case "sha256": return L.T("VPS 下载的内核校验失败，未安装", "the core the VPS downloaded did not match its checksum, so nothing was installed");
                case "no-free-port": return L.T("VPS 上的 443、8443 等常用端口均已被占用", "443, 8443 and the other usual ports are all taken on the VPS");
                case "port-busy": return L.T("指定的端口已被占用", "the port asked for is taken");
                case "not-listening": case "start": return L.T("跳板已安装但未能启动，可在 VPS 上运行 journalctl -u exitlock-jump 查看原因", "the jump was installed but did not start; journalctl -u exitlock-jump on the VPS says why");
                case "keys": case "config": case "core-run": case "unpack": return L.T("VPS 上生成配置失败（" + code + "）", "making the configuration failed on the VPS (" + code + ")");
                case "user": return L.T("VPS 上未能创建运行跳板的系统账号", "the VPS could not make the system account the jump runs as");
                case "bad-output": return L.T("无法识别 VPS 返回的结果", "what the VPS sent back could not be read");
                default: return L.T("VPS 上的安装未完成（" + code + "）", "the install on the VPS did not finish (" + code + ")");
            }
        }

        /// <summary>SHA256:base64 of a host key, as ssh-keygen -l prints it.</summary>
        public static string Fingerprint(byte[] hostKey)
        {
            using (var sha = SHA256.Create())
                return "SHA256:" + Convert.ToBase64String(sha.ComputeHash(hostKey)).TrimEnd('=');
        }

        /// <summary>Logs in, runs the script, builds the link. Blocks for up to a few minutes: call off the UI thread.</summary>
        public static VpsJumpResult Run(VpsTarget t, string script, Action<string> progress)
        {
            var r = new VpsJumpResult();
            string host = CleanHost(t.Host);
            if (host == null) { r.Error = L.T("VPS 地址格式不正确", "the VPS address is not a host name or IP"); return r; }
            string user = string.IsNullOrWhiteSpace(t.User) ? "root" : t.User.Trim();
            if (string.IsNullOrEmpty(t.Password) && string.IsNullOrEmpty(t.KeyPath)) { r.Error = L.T("请填写密码或选择私钥文件", "enter the password or pick a private key file"); return r; }
            try
            {
                var methods = new System.Collections.Generic.List<AuthenticationMethod>();
                if (!string.IsNullOrEmpty(t.KeyPath))
                {
                    PrivateKeyFile key = string.IsNullOrEmpty(t.Password) ? new PrivateKeyFile(t.KeyPath) : new PrivateKeyFile(t.KeyPath, t.Password);
                    methods.Add(new PrivateKeyAuthenticationMethod(user, key));
                }
                if (!string.IsNullOrEmpty(t.Password))
                {
                    methods.Add(new PasswordAuthenticationMethod(user, t.Password));
                    var ki = new KeyboardInteractiveAuthenticationMethod(user);
                    string pw = t.Password;
                    ki.AuthenticationPrompt += (s, e) => { foreach (AuthenticationPrompt p in e.Prompts) p.Response = pw; };
                    methods.Add(ki);
                }
                var info = new ConnectionInfo(host, t.Port, user, methods.ToArray()) { Timeout = TimeSpan.FromSeconds(ConnectSeconds) };
                using (var c = new SshClient(info))
                {
                    c.HostKeyReceived += (s, e) => { r.HostKey = Fingerprint(e.HostKey); e.CanTrust = true; };
                    if (progress != null) progress(L.T("正在登录 VPS…", "Logging in to the VPS…"));
                    c.Connect();
                    if (progress != null) progress(L.T("已登录，正在安装跳板（需下载内核约 20 MB，通常不到一分钟）…", "Logged in; installing the jump (the core is about 20 MB, usually under a minute)…"));
                    SshCommand cmd = c.CreateCommand(Command(script, user, t.Sni));
                    cmd.CommandTimeout = TimeSpan.FromSeconds(ScriptSeconds);
                    string output = cmd.Execute() + (cmd.Error ?? "");
                    c.Disconnect();
                    int port; string uuid, pbk, sid, sni, fail;
                    if (!ParseOutput(output, out port, out uuid, out pbk, out sid, out sni, out fail))
                    {
                        r.Fail = fail.Length > 0 ? fail : (output.IndexOf("sudo", StringComparison.Ordinal) >= 0 ? "not-root" : "no-result");
                        r.Error = fail.Length > 0 || r.Fail == "not-root" ? Reason(r.Fail) : L.T("VPS 上的安装未完成，且未返回原因", "the install on the VPS did not finish and gave no reason");
                        App.Log("vps jump: failed: " + r.Fail);
                        return r;
                    }
                    r.Link = Link(host, port, uuid, pbk, sid, sni);
                    r.JumpPort = port;
                    r.Ok = true;
                }
            }
            catch (SshAuthenticationException) { r.Error = L.T("登录被拒绝：用户名、密码或私钥不正确", "the login was refused: the user name, password or key is wrong"); }
            catch (SshPassPhraseNullOrEmptyException) { r.Error = L.T("该私钥设有口令：请在密码框中填写私钥口令", "this key has a passphrase: enter it in the password box"); }
            catch (SshOperationTimeoutException) { r.Error = L.T("连接 VPS 超时：请检查地址和 SSH 端口，或稍后重试", "connecting to the VPS timed out: check the address and SSH port, or try again later"); }
            catch (SocketException) { r.Error = L.T("无法连接 VPS 的 SSH 端口：请检查地址和端口", "the VPS's SSH port could not be reached: check the address and port"); }
            catch (SshConnectionException e) { r.Error = L.T("SSH 连接断开：", "the SSH connection dropped: ") + e.Message; }
            catch (SshException e) { r.Error = L.T("SSH 错误：", "SSH error: ") + e.Message; }
            catch (IOException e) { r.Error = L.T("读取私钥文件失败：", "the key file could not be read: ") + e.Message; }
            catch (UnauthorizedAccessException e) { r.Error = L.T("读取私钥文件失败：", "the key file could not be read: ") + e.Message; }
            if (!r.Ok)
            {
                App.Log("vps jump: " + (r.Error ?? "failed"));
                return r;
            }
            r.PortReachable = Reachable(host, r.JumpPort, 6000);
            App.Log("vps jump: installed, port " + r.JumpPort + ", host key " + r.HostKey + (r.PortReachable ? "" : ", the port did not answer from this PC"));
            return r;
        }

        /// <summary>A plain TCP connect to the jump's port: false when the provider's own firewall (security group) still blocks it.</summary>
        public static bool Reachable(string host, int port, int ms)
        {
            try
            {
                using (var tcp = new TcpClient())
                {
                    IAsyncResult ar = tcp.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(ms)) return false;
                    tcp.EndConnect(ar);
                    return true;
                }
            }
            catch (SocketException) { return false; }
            catch (ObjectDisposedException) { return false; }
        }
    }
}

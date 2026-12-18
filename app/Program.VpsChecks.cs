using System;
using System.IO;
using System.Text;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: 一键自建跳板: what goes to the VPS (the script as base64, sudo only for a
        /// user other than root, the SNI kept to a host name), how its answer is read, and the link it gives
        /// (parsed back as a REALITY jump). The script itself runs for real in CI on a Linux runner.
        /// </summary>
        static void VpsChecks(Action<bool, string> check)
        {
            const string uuid = "2ff9e6b6-23be-4582-a930-fa63b997ffd0", pbk = "69cm1JUJ131OFCLFlBNE2cyT-31AxCjGROmSvHAUqg4";
            int port; string u, k, sid, sni, fail;
            bool ok = VpsJump.ParseOutput("EXITLOCK-STEP download\nEXITLOCK-STEP keys\r\nEXITLOCK-JUMP port=8443 uuid=" + uuid + " pbk=" + pbk + " sid=19227895 sni=www.apple.com\n",
                                          out port, out u, out k, out sid, out sni, out fail);
            check(ok && port == 8443 && u == uuid && k == pbk && sid == "19227895" && sni == "www.apple.com" && fail == "", "vps jump: the script's answer read");
            ok = VpsJump.ParseOutput("EXITLOCK-STEP download\nEXITLOCK-FAIL sha256 abc\n", out port, out u, out k, out sid, out sni, out fail);
            check(!ok && fail == "sha256 abc" && VpsJump.Reason(fail).Length > 0 && VpsJump.Reason("not-root") != VpsJump.Reason("whatever"), "vps jump: a failure's code and reason");
            ok = VpsJump.ParseOutput("EXITLOCK-JUMP port=99999 uuid=" + uuid + " pbk=" + pbk + " sid=1 sni=a.b", out port, out u, out k, out sid, out sni, out fail);
            check(!ok && fail == "bad-output", "vps jump: a port out of range is not taken");
            ok = VpsJump.ParseOutput("Permission denied\n", out port, out u, out k, out sid, out sni, out fail);
            check(!ok && fail == "", "vps jump: no answer at all");

            string link = VpsJump.Link("203.0.113.9", 443, uuid, pbk, "19227895", "www.microsoft.com");
            JumpNode n = LinkParser.ParseJump(link);
            check(n.Protocol == "vless" && n.Host == "203.0.113.9" && n.Port == 443 && n.Field("uuid") == uuid && n.Field("flow") == "xtls-rprx-vision" &&
                  n.Field("servername") == "www.microsoft.com" && n.Field("client-fingerprint") == "chrome" && (n.Field("reality-opts") ?? "").Contains(pbk),
                  "vps jump: the link is a REALITY jump the wizard takes (" + n.Summary + ")");
            check(LinkParser.ParseJump(VpsJump.Link("2001:db8::5", 2053, uuid, pbk, "", "www.apple.com")).Host == "2001:db8::5", "vps jump: an IPv6 VPS gets brackets in the link");

            check(VpsJump.CleanHost(" root@203.0.113.9 ") == "203.0.113.9" && VpsJump.CleanHost("ssh://VPS.Example.com/") == "vps.example.com" &&
                  VpsJump.CleanHost("[2001:db8::5]") == "2001:db8::5" && VpsJump.CleanHost("a b") == null && VpsJump.CleanHost("x;rm -rf /") == null && VpsJump.CleanHost("") == null,
                  "vps jump: the address typed, cleaned");
            check(VpsJump.SafeSni("www.apple.com") == "www.apple.com" && VpsJump.SafeSni("a.com; reboot") == VpsJump.DefaultSni && VpsJump.SafeSni("$(id)") == VpsJump.DefaultSni,
                  "vps jump: the SNI is a host name or the default");

            string script = "#!/bin/sh\necho 'hi'\n";
            string cmd = VpsJump.Command(script, "root", "www.apple.com");
            var b64 = System.Text.RegularExpressions.Regex.Match(cmd, "^printf '%s' '([A-Za-z0-9+/=]+)' \\| ");
            check(b64.Success && Encoding.UTF8.GetString(Convert.FromBase64String(b64.Groups[1].Value)) == script &&
                  cmd.Contains("| base64 -d | sh -s -- --sni www.apple.com") && !cmd.Contains("sudo"), "vps jump: the script goes over as base64, run by sh as root");
            check(VpsJump.Command(script, "ubuntu", "x;y").Contains("| sudo -n sh -s -- --sni " + VpsJump.DefaultSni), "vps jump: another user runs it with sudo -n, a bad SNI is replaced");

            string path = VpsJump.ScriptPath;
            if (File.Exists(path))
            {
                string text = VpsJump.ScriptText(path);
                check(text.IndexOf('\r') < 0 && text.StartsWith("#!/bin/sh\n", StringComparison.Ordinal) && text.Contains("EXITLOCK-JUMP port=") && text.Contains("User=exitlock-jump"),
                      "vps jump: the script read with LF line ends");
            }
        }
    }
}

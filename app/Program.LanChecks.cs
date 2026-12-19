using System;
using System.Linq;
using System.Net;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>局域网网关 (LanGateway.cs): the listener in the core's config, the address it may take, the password.</summary>
        static void LanChecks(Action<bool, string> check)
        {
            string config = CoreHost.ComposeBuiltin("proxies:\n- {name: a, type: socks5, server: 203.0.113.9, port: 1080}\nproxy-groups:\n- name: Overseas\n  type: select\n  proxies: [a]\nrules:\n- MATCH,Overseas\n",
                "0123456789abcdef0123456789abcdef", 7897);
            const string pw = "abcdefghjkmnpqrs";
            string on = LanGateway.Apply(config, "192.168.1.5", 7899, pw);
            check(on.Contains("\n" + LanGateway.OwnKey + "\n- name: exitlock-lan\n  type: mixed\n  port: 7899\n  listen: 192.168.1.5\n  udp: false\n  users:\n  - username: exitlock\n    password: '" + pw + "'\n") &&
                  on.EndsWith("'\n", StringComparison.Ordinal) && on.Contains("mixed-port: 7897\nallow-lan: false\n"),
                  "lan gateway: one listener on the LAN address, the usual port stays local");
            check(LanGateway.Apply(on, null, 7899, pw) == config && LanGateway.Apply(config, null, 7899, pw) == config, "lan gateway: off gives the config as before");
            check(LanGateway.Apply(on, "192.168.1.5", 7899, pw) == on, "lan gateway: applied twice, the same");
            string moved = LanGateway.Apply(on, "10.0.0.8", 7899, pw);
            check(moved == LanGateway.Apply(config, "10.0.0.8", 7899, pw) && LanGateway.Listening(moved) == "10.0.0.8:7899" && LanGateway.Listening(on) == "192.168.1.5:7899" &&
                  LanGateway.Listening(config) == null, "lan gateway: a new address replaces the old one");
            check(LanGateway.Apply(config.Replace("\n", "\r\n"), "192.168.1.5", 7899, pw) == on.Replace("\n", "\r\n"), "lan gateway: CRLF kept");
            // never on a public or carrier address, a bad port or a weak password
            check(LanGateway.Apply(config, "203.0.113.5", 7899, pw) == config && LanGateway.Apply(config, "100.64.1.2", 7899, pw) == config &&
                  LanGateway.Apply(config, "0.0.0.0", 7899, pw) == config && LanGateway.Apply(config, "192.168.1.5", 80, pw) == config &&
                  LanGateway.Apply(config, "192.168.1.5", CoreHost.BuiltinControllerPort, pw) == config && LanGateway.Apply(config, "192.168.1.5", 7899, "short") == config &&
                  LanGateway.Apply(config, "192.168.1.5", 7899, "abcdefghjkmnpq'rs") == config, "lan gateway: refused address, port or password");
            check(LanGateway.PrivateV4(IPAddress.Parse("10.1.2.3")) && LanGateway.PrivateV4(IPAddress.Parse("172.16.0.1")) && LanGateway.PrivateV4(IPAddress.Parse("172.31.255.1")) &&
                  LanGateway.PrivateV4(IPAddress.Parse("192.168.0.2")) && !LanGateway.PrivateV4(IPAddress.Parse("172.32.0.1")) && !LanGateway.PrivateV4(IPAddress.Parse("100.64.0.1")) &&
                  !LanGateway.PrivateV4(IPAddress.Parse("169.254.1.1")) && !LanGateway.PrivateV4(IPAddress.Parse("8.8.8.8")) && !LanGateway.PrivateV4(IPAddress.Parse("fd00::1")),
                  "lan gateway: private addresses only");
            // a profile with listeners of its own: ours goes in with their indent, theirs stay
            string own = config.Replace("rules:\n", "listeners:\n  - name: mine\n    type: socks\n    port: 1081\nrules:\n");
            string ownOn = LanGateway.Apply(own, "192.168.1.5", 7899, pw);
            check(ownOn.Contains("listeners:\n  - name: exitlock-lan\n    type: mixed\n    port: 7899\n    listen: 192.168.1.5\n") && ownOn.Contains("    password: '" + pw + "'\n  - name: mine\n") &&
                  !ownOn.Contains(LanGateway.OwnKey) && LanGateway.Apply(ownOn, null, 7899, pw) == own && LanGateway.Listening(ownOn) == "192.168.1.5:7899",
                  "lan gateway: the profile's own listeners stay");
            string flow = config.Replace("rules:\n", "listeners: [{name: mine, type: socks, port: 1081}]\nrules:\n");
            check(LanGateway.Apply(flow, "192.168.1.5", 7899, pw) == flow, "lan gateway: a flow list of the profile's own is left alone");
            string p1 = LanGateway.NewPassword(), p2 = LanGateway.NewPassword();
            check(p1.Length == 16 && p1 != p2 && LanGateway.PasswordOk(p1) && !p1.Any(c => "01ilo".IndexOf(c) >= 0), "lan gateway: password easy to type on a phone");
            check(LanGateway.PortOk(7899) && !LanGateway.PortOk(1023) && !LanGateway.PortOk(70000) && !LanGateway.PortOk(CoreHost.BuiltinControllerPort), "lan gateway: port");
            check(CoreHost.ComposeBuiltin(on, "0123456789abcdef0123456789abcdef", 7897).Contains("- name: exitlock-lan\n"), "lan gateway: a composed config with it composes with it");
        }
    }
}

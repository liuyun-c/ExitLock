using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace ExitLock
{
    /// <summary>What the setup wizard's first jump box holds (see <see cref="WizardLinks.Classify"/>).</summary>
    sealed class JumpInput
    {
        public enum Kind { Empty, Link, Links, Subscription, Invalid }

        public Kind What = Kind.Empty;
        /// <summary>Subscription: its address.</summary>
        public string Url;
        /// <summary>Link, Links: the nodes recognized, in the order pasted.</summary>
        public readonly List<JumpNode> Nodes = new List<JumpNode>();
        /// <summary>Links: pieces that were not understood (left out).</summary>
        public int Unknown;
        /// <summary>Invalid: why.</summary>
        public string Error = "";
    }

    /// <summary>
    /// The setup wizard's pure pieces (no window, no network), so --logic-selftest can check them: what was
    /// pasted into the jump box (one share link, several, or a subscription address), the connection mode
    /// that follows from what was filled in, the nodes of a subscription ticked by default, and the
    /// subscription rules of the first profile.
    /// </summary>
    static class WizardLinks
    {
        /// <summary>At most this many of a subscription's nodes are ticked by default (the picker changes it).</summary>
        public const int DefaultMax = 10;

        // before every "scheme://" that follows white space: where one pasted link ends and the next begins
        // (a raw space in a link's #name stays in that link)
        static readonly Regex NextLink = new Regex(@"(?<=\S)\s+(?=[A-Za-z][A-Za-z0-9+.\-]*://)");

        /// <summary>Several lines pasted at once, as one line of the (single-line) box: the lines that hold text, joined by a space.</summary>
        public static string OneLine(string text)
        {
            return string.Join(" ", (text ?? "").Replace("\r", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        }

        /// <summary>The links in the box, one per piece (one piece for a single link).</summary>
        public static List<string> Split(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0) return new List<string>();
            return NextLink.Split(t).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        }

        /// <summary>
        /// The nodes in text pasted into a jump box that is more than one share link: several links, or a
        /// subscription's content as it is (Base64 or a Clash profile); null for one link, an address or
        /// nothing recognized (tested). <paramref name="unknown"/>: pieces that were not understood.
        /// </summary>
        public static List<JumpNode> PastedNodes(string text, out int unknown)
        {
            unknown = 0;
            string t = (text ?? "").Trim();
            if (t.Length == 0 || Subscription.IsAddress(t)) return null;
            var nodes = new List<JumpNode>();
            if (t.IndexOf("://", StringComparison.Ordinal) < 0 || Regex.IsMatch(t, @"(?m)^\s*proxies\s*:"))
            {
                try { nodes = Subscription.Parse(t, out unknown); }
                catch (Exception) { return null; }
            }
            else
            {
                List<string> pieces = Split(t);
                if (pieces.Count < 2 || pieces.Any(Subscription.IsAddress)) return null;
                foreach (string p in pieces)
                {
                    try { nodes.Add(LinkParser.ParseJump(p)); }
                    catch (Exception) { unknown++; }
                }
            }
            return nodes.Count > 0 ? nodes : null;
        }

        /// <summary>
        /// What the clipboard <paramref name="clip"/> puts into 跳板 1 when 节点信息 opens with the box empty:
        /// share links (one, or several on their lines), a one-click import link, or an address that looks
        /// like a subscription (any web page address does not: a token, "subscribe", "sub", "clash" ...);
        /// null for anything else (no other text is taken from the clipboard).
        /// </summary>
        public static string FromClipboard(string clip)
        {
            string t = (clip ?? "").Trim();
            if (t.Length < 8 || t.Length > 64 * 1024) return null;
            if (Subscription.FromInstallLink(t) != null) return t;
            if (Subscription.IsUrl(t))
                return System.Text.RegularExpressions.Regex.IsMatch(t, @"(?i)(token=|subscri|[/?&._-]sub|clash|mihomo|flag=|/link/|/s/[A-Za-z0-9]{8,})") ? t : null;
            JumpInput r = Classify(OneLine(t));
            return r.What == JumpInput.Kind.Link || r.What == JumpInput.Kind.Links ? OneLine(t) : null;
        }

        /// <summary>
        /// The box's text: empty; one share link (parsed, or Invalid with the reason); several share links
        /// (the ones recognized, the rest counted); or one subscription address (http(s)://, downloaded by
        /// the wizard). A subscription address among other links is Invalid: it goes into the box alone.
        /// </summary>
        public static JumpInput Classify(string text)
        {
            var r = new JumpInput();
            string t = (text ?? "").Trim();
            if (t.Length == 0) return r;
            if (Subscription.IsAddress(t))
            {
                r.What = JumpInput.Kind.Subscription;
                r.Url = Subscription.Normalize(t); // a one-click import link (clash://install-config?url=…): its address
                return r;
            }
            List<string> pieces = Split(t);
            if (pieces.Count <= 1)
            {
                try
                {
                    r.Nodes.Add(LinkParser.ParseJump(t));
                    r.What = JumpInput.Kind.Link;
                }
                catch (Exception e)
                {
                    r.What = JumpInput.Kind.Invalid;
                    r.Error = e.Message;
                }
                return r;
            }
            if (pieces.Any(Subscription.IsAddress))
            {
                r.What = JumpInput.Kind.Invalid;
                r.Error = L.T("订阅地址需要单独粘贴（框中只能有这一个地址）", "paste a subscription address on its own (only that address in the box)");
                return r;
            }
            string first = null;
            foreach (string p in pieces)
            {
                try { r.Nodes.Add(LinkParser.ParseJump(p)); }
                catch (Exception e)
                {
                    r.Unknown++;
                    if (first == null) first = e.Message;
                }
            }
            if (r.Nodes.Count == 0)
            {
                r.What = JumpInput.Kind.Invalid;
                r.Error = first ?? "";
                return r;
            }
            r.What = JumpInput.Kind.Links;
            return r;
        }

        /// <summary>
        /// The connection mode for what was filled in (the -Mode of deploy.ps1): jumps and a residential →
        /// chain, jumps only → jump (只用跳板, no residential yet), a residential only → direct (只用住宅);
        /// nothing → null.
        /// </summary>
        public static string AutoMode(bool jumps, bool residential)
        {
            return jumps && residential ? "chain" : jumps ? "jump" : residential ? "direct" : null;
        }

        /// <summary>
        /// A subscription's entry that is a notice rather than a server (traffic left, expiry date, the
        /// provider's website), going by its name, or by an address no server has (this PC, the LAN, port 0/1).
        /// </summary>
        public static bool LooksLikeInfo(JumpNode n)
        {
            if (n == null) return true;
            string name = n.Name ?? "";
            if (Regex.IsMatch(name, "剩余|流量|到期|过期|有效期|官网|网址|套餐|重置|客服|公告|频道|订阅|续费", RegexOptions.None)) return true;
            if (Regex.IsMatch(name, @"traffic|expire|remaining|\breset\b|website|official|renew", RegexOptions.IgnoreCase)) return true;
            if (n.Port <= 1) return true;
            string host = (n.Host ?? "").Trim().Trim('[', ']');
            if (host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip)) return false;
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return true;
            if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 0 || b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }

        /// <summary>The nodes ticked by default: the subscription's own order, notices left out, at most <paramref name="max"/>.</summary>
        public static List<JumpNode> DefaultPicks(IEnumerable<JumpNode> nodes, int max = DefaultMax)
        {
            return (nodes ?? new JumpNode[0]).Where(n => !LooksLikeInfo(n)).Take(Math.Max(0, max)).ToList();
        }

        /// <summary>
        /// The first profile with 跳板自动切换 on when it has two jumps or more (ProfileEditor.AddAutoJump,
        /// first in the jump group, so the core uses it from the start): a jump that stops answering
        /// gives way to the next without the user. The profile as it was with fewer jumps, or when the
        /// group cannot go in.
        /// </summary>
        public static string WithAutoJump(string yaml)
        {
            try
            {
                var ed = new ProfileEditor("wizard.yaml", new UTF8Encoding(false).GetBytes(yaml ?? ""));
                if (ed.Problem != null || ed.JumpProblem != null || !ed.Chain || ed.AutoJumpGroup != null) return yaml;
                if (ed.Jumps.Count(j => !j.Dead && !j.Auto && j.IsProxy) < 2) return yaml;
                ed.AddAutoJump(true);
                return ed.ToText();
            }
            catch (Exception e)
            {
                App.Log("wizard auto jump: " + e.Message);
                return yaml;
            }
        }

        /// <summary>
        /// The first profile with ExitLock's subscription rules (the subscription hosts through the jump group
        /// alone, as 管理节点 writes them: ProfileEditor.SetSubscriptionRoutes). The profile as it was when it
        /// has no residential (everything goes through the jump then) or the rules cannot go in.
        /// </summary>
        public static string WithSubscriptionRoutes(string yaml, IEnumerable<string> hosts)
        {
            try
            {
                var ed = new ProfileEditor("wizard.yaml", new UTF8Encoding(false).GetBytes(yaml ?? ""));
                if (ed.Problem != null) return yaml;
                return ed.SetSubscriptionRoutes(hosts) ? ed.ToText() : yaml;
            }
            catch (Exception e)
            {
                App.Log("wizard subscription rules: " + e.Message);
                return yaml;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: 一个框就能用: text pasted into the one box sorted into the wizard's boxes
        /// (OneBox), and the steadiest of the ways out compared (LinePicker.Pick, Shortlist).
        /// </summary>
        static void OneBoxChecks(Action<bool, string> check)
        {
            const string tj = "trojan://pass@tj.example.net:443?sni=tj.example.net#TJ";
            const string ss = "ss://YWVzLTI1Ni1nY206cGFzcw@ss.example.net:8388#SS";
            const string sub = "https://sub.example.com/api/v1/client/subscribe?token=abc123";

            // a chat message: words, full-width punctuation, a link stuck to a colon, a residential in two forms
            OneBoxResult r = OneBox.Sort("\u8282\u70B9\u7ED9\u4F60\uFF1A" + tj + "\n\u5907\u7528 \u201C" + ss + "\u201D\uFF0C\u4F4F\u5B85 192.0.2.5:1080:user1:example \u8FD8\u6709 socks5://u2:p2@198.51.100.7:1080 \u8C22\u8C22");
            check(r.Jumps.Count == 2 && r.JumpLinks[0] == tj && r.JumpLinks[1] == ss && r.Residentials.Count == 2 && r.Residentials[0].Host == "192.0.2.5" &&
                  r.Residentials[1].Host == "198.51.100.7" && r.Unknown.Count == 0 && r.Skipped > 0 && r.Subscription == null,
                  "one box: links and residentials picked out of a chat message (" + r.Summary + ")");
            check(r.J1Text == tj + " " + ss && r.J2Text == "" && r.ResText == "192.0.2.5:1080:user1:example" && r.ExtraResidentials.Count == 1 && r.ExtraResidentials[0].Port == 1080,
                  "one box: the boxes' texts (jumps into jump box 1, the first residential into its box, the rest spare)");

            // a subscription and a link: the subscription into 跳板 1, the link into 跳板 2
            r = OneBox.Sort(sub + " " + tj + " " + ss + " https://sub2.example.com/link/xyz");
            check(r.Subscription == sub && r.MoreSubscriptions == 1 && r.J1Text == sub && r.J2Text == tj && r.LinksLeftOut == 1, "one box: a subscription with links beside it");

            // a one-click import link is its subscription; an HTTP proxy with an account is a residential, a web address is not
            r = OneBox.Sort("clash://install-config?url=" + Uri.EscapeDataString(sub) + "&name=x http://u:p@203.0.113.9:8080 https://203.0.113.10:8443");
            check(r.Subscription == sub && r.Residentials.Count == 2 && r.Residentials[0].Type == "http" && !r.Residentials[0].Tls && r.Residentials[1].Tls,
                  "one box: an import link, an HTTP and an HTTPS proxy");

            // a link that does not parse: its place and why, never its text
            r = OneBox.Sort(tj + " vless://not-a-uuid@203.0.113.10:443?security=reality");
            check(r.Jumps.Count == 1 && r.Unknown.Count == 1 && !r.Unknown[0].Contains("not-a-uuid") && (r.Unknown[0].Contains("2") ) && r.Summary.Contains(r.Unknown[0]),
                  "one box: a piece not understood is named by its place (" + string.Join(" | ", r.Unknown) + ")");

            // the same residential twice is one; vless:// and vmess:// are not split at their "ss://"
            r = OneBox.Sort("192.0.2.5:1080:user1:example socks5://user1:example@192.0.2.5:1080");
            check(r.Residentials.Count == 1, "one box: the same residential pasted twice is one");
            check(OneBox.Pieces("vless://a@b:1 vmess://xyz").Count == 2 && OneBox.Pieces("x\uFF1Avless://a@b:1").Last() == "vless://a@b:1", "one box: pieces split at gaps and before a link, not inside vless or vmess");

            // nothing there
            check(OneBox.Sort("").Empty && OneBox.Sort("\u4F60\u597D \u8C22\u8C22").Empty && !OneBox.Sort(tj).Empty, "one box: empty and words only");

            // the steadiest: most tries through, then the lower median, then the earlier one
            Func<string, string, int?[], LineTrial> t = (j, x, ms) => { var l = new LineTrial { Jump = j, Exit = x }; l.Ms.AddRange(ms); return l; };
            var trials = new List<LineTrial>
            {
                t("A", "R1", new int?[] { 100, null, 120 }),
                t("B", "R1", new int?[] { 300, 280, 310 }),
                t("C", "R1", new int?[] { 250, 260, 900 }),
                t("D", "R1", new int?[] { null, null, null }),
            };
            LineTrial best = LinePicker.Pick(trials);
            check(best != null && best.Jump == "C" && best.Median == 260, "lines: all tries through beats a faster line that dropped one; then the lower median");
            check(LinePicker.Pick(new[] { t("A", "", new int?[] { 200, 200 }), t("B", "", new int?[] { 200, 200 }) }).Jump == "A", "lines: a tie keeps the order pasted");
            check(LinePicker.Pick(new[] { trials[3] }) == null && LinePicker.Pick(new LineTrial[0]) == null, "lines: none through, none picked");
            List<string> sl = LinePicker.Shortlist(new[] { "a", "b", "c", "d", "e", "f" }, new int?[] { 300, null, 100, 200, 400, 150 });
            check(string.Join(",", sl) == "c,f,d,a", "lines: the shortlist is the reachable ones, fastest first, at most 4 (" + string.Join(",", sl) + ")");
            var pick = new LinePick { Best = trials[2] };
            pick.Trials.AddRange(trials);
            check(pick.Text.Contains("\"C\"") || pick.Text.Contains("\u300CC\u300D"), "lines: the result names the jump");
        }
    }
}

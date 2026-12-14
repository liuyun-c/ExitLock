using System;
using System.Collections.Generic;
using System.Linq;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>
        /// Part of --logic-selftest: the setup wizard's jump box (one link, several pasted at once, or a
        /// subscription address), the mode that follows from what was filled in, the nodes of a
        /// subscription ticked by default (notices such as the traffic left are not), and the stage
        /// file of the built-in core's one administrator run (setup_builtin.ps1).
        /// </summary>
        static void WizardChecks(Action<bool, string> check)
        {
            const string tj = "trojan://pass@tj.example.net:443?sni=tj.example.net#TJ-Sub";
            const string ss = "ss://YWVzLTI1Ni1nY206c2VjcmV0@198.51.100.8:8388#SS-Sub";
            check(WizardLinks.OneLine(" " + tj + "\r\n\r\n  " + ss + "\n") == tj + " " + ss && WizardLinks.OneLine(null) == "", "wizard: pasted lines become one line");

            JumpInput one = WizardLinks.Classify("  " + tj + " ");
            check(one.What == JumpInput.Kind.Link && one.Nodes.Count == 1 && one.Nodes[0].Name == "TJ-Sub", "wizard: one share link");
            JumpInput two = WizardLinks.Classify(tj + " " + ss + " not-a-node://x");
            check(two.What == JumpInput.Kind.Links && two.Nodes.Count == 2 && two.Unknown == 1 && two.Nodes[1].Name == "SS-Sub",
                "wizard: several links, the one not understood counted " + two.What + "/" + two.Nodes.Count + "/" + two.Unknown);
            JumpInput sub = WizardLinks.Classify(" https://sub.example.com/api?token=x ");
            check(sub.What == JumpInput.Kind.Subscription && sub.Url == "https://sub.example.com/api?token=x" && sub.Nodes.Count == 0, "wizard: a subscription address");
            check(WizardLinks.Classify(tj + " https://sub.example.com/x").What == JumpInput.Kind.Invalid, "wizard: a subscription address among links");
            JumpInput bad = WizardLinks.Classify("not a link");
            check(bad.What == JumpInput.Kind.Invalid && bad.Error.Length > 0 && WizardLinks.Classify("not-a-node://x vless://y").What == JumpInput.Kind.Invalid,
                "wizard: nothing recognized");
            check(WizardLinks.Classify("").What == JumpInput.Kind.Empty && WizardLinks.Classify(" \t ").What == JumpInput.Kind.Empty && WizardLinks.Classify(null).What == JumpInput.Kind.Empty, "wizard: empty box");
            // a raw space in a link's name stays in that link; links split where the next scheme starts
            List<string> parts = WizardLinks.Split("ss://abc@h.example:1#HK 01 trojan://p@h.example:2#B");
            check(parts.Count == 2 && parts[0] == "ss://abc@h.example:1#HK 01" && parts[1] == "trojan://p@h.example:2#B", "wizard: links split at the next scheme " + string.Join(" | ", parts));

            // setup_builtin.ps1's stage file, as the wizard reads it
            long ticks;
            check(WizardForm.ParseSetupStage("installed 638700000000000000\r\n", out ticks) == "installed" && ticks == 638700000000000000L &&
                  WizardForm.ParseSetupStage("installing 5", out ticks) == "installing" && ticks == 5 &&
                  WizardForm.ParseSetupStage("protecting 7", out ticks) == "protecting", "wizard: the setup run's stage");
            check(WizardForm.ParseSetupStage(null, out ticks) == null && WizardForm.ParseSetupStage("", out ticks) == null &&
                  WizardForm.ParseSetupStage("installed", out ticks) == null && WizardForm.ParseSetupStage("installed x", out ticks) == null &&
                  WizardForm.ParseSetupStage("installed -5", out ticks) == null && WizardForm.ParseSetupStage("go 5", out ticks) == null &&
                  WizardForm.ParseSetupStage("installed 5 more", out ticks) == null && ticks == 0, "wizard: a stage file not understood");

            check(WizardLinks.AutoMode(true, true) == "chain" && WizardLinks.AutoMode(true, false) == "jump" &&
                  WizardLinks.AutoMode(false, true) == "direct" && WizardLinks.AutoMode(false, false) == null, "wizard: the mode from what is filled in");

            Func<string, string, int, JumpNode> node = (name, host, port) => new JumpNode { Name = name, Protocol = "ss", Host = host, Port = port };
            var nodes = new List<JumpNode>
            {
                node("\u5269\u4f59\u6d41\u91cf\uff1a128 GB", "a.example.com", 443),       // the traffic left
                node("\u5957\u9910\u5230\u671f\uff1a2027-01-31", "a.example.com", 443),   // the plan's expiry
                node("Expire: 2027-01-31", "b.example.com", 443),
                node("HK 01", "127.0.0.1", 443),
                node("HK 02", "192.168.1.2", 443),
                node("HK 03", "c.example.com", 1),
                node("HK 04", "172.20.0.1", 443),
            };
            for (int i = 1; i <= 12; i++) nodes.Add(node("Node " + i, "n" + i + ".example.com", 443 + i));
            nodes.Add(node("Edge", "172.32.0.1", 443));
            List<JumpNode> picks = WizardLinks.DefaultPicks(nodes);
            check(picks.Count == WizardLinks.DefaultMax && picks[0].Name == "Node 1" && picks.All(p => p.Name.StartsWith("Node ", StringComparison.Ordinal)),
                "wizard: a subscription's default picks " + string.Join(",", picks.Select(p => p.Name)));
            check(!WizardLinks.LooksLikeInfo(nodes[nodes.Count - 1]) && WizardLinks.LooksLikeInfo(nodes[6]) && WizardLinks.LooksLikeInfo(null) &&
                  WizardLinks.DefaultPicks(nodes.Take(7)).Count == 0 && WizardLinks.DefaultPicks(nodes, 3).Count == 3, "wizard: notices and LAN addresses not picked");
        }
    }
}

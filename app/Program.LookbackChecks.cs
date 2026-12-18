using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ExitLock
{
    static partial class Program
    {
        /// <summary>外部回看 (Lookback.cs): the site's address, its code, its answers and what each way out means.</summary>
        static void LookbackChecks(Action<bool, string> check)
        {
            check(Lookback.CleanSite("look.me.workers.dev") == "https://look.me.workers.dev" &&
                  Lookback.CleanSite(" https://Look.Me.workers.dev/abc/ip ") == "https://look.me.workers.dev" &&
                  Lookback.CleanSite("http://look.me.workers.dev") == null && Lookback.CleanSite("https://203.0.113.5") == null &&
                  Lookback.CleanSite("https://x.workers.dev:8443") == null && Lookback.CleanSite("localhost") == null && Lookback.CleanSite("") == null,
                  "lookback site address");
            string t1 = Lookback.NewToken(), t2 = Lookback.NewToken();
            check(t1.Length == 24 && t1 != t2 && t1.All(c => "0123456789abcdef".IndexOf(c) >= 0), "lookback token");
            check(Lookback.PageUrl("https://a.workers.dev", "k", "203.0.113.45") == "https://a.workers.dev/k/#exit=203.0.113.45" &&
                  Lookback.PageUrl("https://a.workers.dev", "k", "") == "https://a.workers.dev/k/", "lookback page address keeps the exit after #");
            string path = Lookback.ScriptPath;
            if (File.Exists(path))
            {
                string code = Lookback.WorkerCode(File.ReadAllText(path), "0123456789abcdef01234567");
                check(code.Contains("const TOKEN = \"0123456789abcdef01234567\";") && !code.Contains(Lookback.Placeholder), "lookback worker code gets the token");
            }
            bool threw = false;
            try { Lookback.WorkerCode("no placeholder", "x"); } catch (InvalidDataException) { threw = true; }
            check(threw, "lookback worker code without the placeholder refused");

            LookbackProbe seen = Lookback.ParseSeen("{\"ip\":\"203.0.113.45\",\"country\":\"US\",\"asn\":7922,\"org\":\"Comcast\"}");
            check(seen != null && seen.Ip == "203.0.113.45" && seen.Country == "US" && seen.Org == "Comcast" && Lookback.ParseSeen("{\"ip\":\"x\"}") == null &&
                  Lookback.ParseSeen("<html>") == null, "lookback answer parsed");
            check(Lookback.Body(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n{}")) == "{}" &&
                  Lookback.Body(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n3\r\n{\"a\r\n2\r\n\"}\r\n0\r\n\r\n")) == "{\"a\"}" &&
                  Lookback.Body(Encoding.UTF8.GetBytes("HTTP/1.1 404 Not Found\r\n\r\nNot found")) == null, "lookback http body");
            check(Lookback.FirstAddress("{\"Answer\":[{\"type\":5,\"data\":\"x.example.\"},{\"type\":28,\"data\":\"2606:4700::6810:1\"}]}", AddressFamily.InterNetworkV6).ToString() == "2606:4700::6810:1" &&
                  Lookback.FirstAddress("{\"Status\":0}", AddressFamily.InterNetwork) == null &&
                  Lookback.FirstAddress("{\"Answer\":[{\"data\":\"104.16.1.2\"}]}", AddressFamily.InterNetworkV6) == null, "lookback DNS answer");

            Func<string, bool, string, bool, LookbackProbe> p = (k, reached, ip, skipped) => new LookbackProbe { Key = k, Reached = reached, Ip = ip, Error = reached ? "" : "TimedOut", Skipped = skipped };
            const string exit = "203.0.113.45", real = "198.51.100.23";
            List<LookbackLine> good = Lookback.Decide(new List<LookbackProbe> { p("tun", true, "203.0.113.46", false), p("proxy", true, exit, false), p("v6", false, "", false), p("bypass", false, "", false) }, exit, real, true);
            check(good.Count == 4 && good.All(l => l.Mark == Mark.Ok), "lookback all through the exit or blocked");
            List<LookbackLine> leak = Lookback.Decide(new List<LookbackProbe> { p("tun", true, exit, false), p("proxy", true, exit, false), p("v6", true, "2001:db8:1:2::9", false), p("bypass", true, real, false) }, exit, real, true);
            check(leak[2].Mark == Mark.Warn && leak[3].Mark == Mark.Fail && !leak[3].Text.Contains(real) && leak[3].Text.Contains("198.51.100.*"), "lookback leak around the TUN, masked");
            List<LookbackLine> off = Lookback.Decide(new List<LookbackProbe> { p("bypass", true, real, false), p("v6", false, "", true) }, exit, real, false);
            check(off[0].Mark == Mark.Info && off[1].Mark == Mark.Info, "lookback around the TUN with protection off, IPv6 not tried");
            List<LookbackLine> odd = Lookback.Decide(new List<LookbackProbe> { p("tun", true, real, false), p("proxy", false, "", false), p("tun", true, "192.0.2.9", false) }, exit, real, true);
            check(odd[0].Mark == Mark.Fail && odd[1].Mark == Mark.Warn && odd[2].Mark == Mark.Warn, "lookback normal way leaking, site not answering, another exit");
            check(Lookback.Decide(new List<LookbackProbe> { p("tun", true, exit, false) }, "", real, true)[0].Mark == Mark.Info, "lookback without a known exit only shows");
        }
    }
}

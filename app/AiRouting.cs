using System;
using System.Collections.Generic;
using System.Linq;

namespace ExitLock
{
    /// <summary>A connection to an AI service that did not go through the overseas exit group (or went direct).</summary>
    sealed class StrayConn
    {
        public AiService Service;
        public string Process = "", Host = "", Chain = "";
        public bool Direct;   // went out with this PC's own address
        public int Count = 1; // the same program to the same host, counted once
    }

    /// <summary>
    /// AI 流量走向: the AI services' own checks (their edges, Gemini's route) use connections ExitLock
    /// makes; programs make their own. With each slow check the core's connection list is read too,
    /// and any connection of any program to an AI service's host that did not pass the overseas exit
    /// group is listed under that service on the overview. Only the services' own domains count (the
    /// rules' DOMAIN-SUFFIX values), so shared CDNs give no false alarms; a connection the rules
    /// reject (AI 闸门) is not one.
    /// </summary>
    static class AiRouting
    {
        /// <summary>The stray connections of a snapshot, for the services given; null when the list could not be read.</summary>
        public static List<StrayConn> Stray(ConnSnapshot s, IEnumerable<AiService> services)
        {
            if (s == null || s.Error != null) return null;
            var watch = new HashSet<AiService>(services);
            var found = new List<StrayConn>();
            foreach (Conn c in s.List)
            {
                AiService a = AiService.ForHost(c.Host);
                if (a == null || !watch.Contains(a) || Conns.Way(c, s.ExitGroup) != ConnWay.AiOff) continue;
                string proc = c.Process.Length > 0 ? c.Process : "?";
                StrayConn same = found.FirstOrDefault(f => f.Service == a && f.Process == proc && f.Host == c.Host);
                if (same != null) { same.Count++; continue; }
                found.Add(new StrayConn { Service = a, Process = proc, Host = c.Host, Chain = Conns.ChainText(c), Direct = c.Node == "DIRECT" });
            }
            return found;
        }

        /// <summary>One service's stray connections as the overview's second line, or null when it has none.</summary>
        public static string Line(List<StrayConn> stray, AiService a)
        {
            if (stray == null) return null;
            List<StrayConn> mine = stray.Where(f => f.Service == a).ToList();
            if (mine.Count == 0) return null;
            int n = mine.Sum(f => f.Count);
            StrayConn first = mine.OrderByDescending(f => f.Direct).ThenByDescending(f => f.Count).First();
            return L.T("另有 " + n + " 条连接未经过出口：", n + (n == 1 ? " other connection" : " other connections") + " not through the exit: ") +
                   first.Process + " → " + first.Host + " (" + (first.Direct ? L.T("直连", "direct") : first.Chain) + ")" +
                   (mine.Count > 1 ? L.T(" 等", " and more") : "");
        }
    }
}

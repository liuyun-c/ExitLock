using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ExitLock
{
    sealed partial class ProfileEditor
    {
        // ------------------------------------------------------------ 严格模式

        /// <summary>The comment above the strict mode rules.</summary>
        public const string StrictMark = "# ExitLock strict";

        /// <summary>
        /// 严格模式's rules, in order (the overseas exit group last). Domestic sites go DIRECT in the
        /// usual profile: a page or program could load something from a server of its own in China
        /// (by a .cn name or a Chinese address) and see the real IP there. With these right after the
        /// overseas rule, nothing past them goes DIRECT: TCP goes through the overseas exit, UDP is
        /// refused. Two things stay as they are, so ExitLock's own checks still tell the real IP from
        /// the exit: its domestic IP check (a site that shows only the visitor's own IP), and its
        /// domestic STUN servers for ExitLock itself only (any program may not use them, or a page's
        /// WebRTC would learn the real IP from them). LAN, the time servers, the subscription and
        /// residential addresses, and the rules above stay as they are.
        /// </summary>
        public List<string> StrictRules()
        {
            string stun = string.Join(",", Stun.DomesticServers.Select(s => "(DOMAIN," + s.Split(':')[0] + ")"));
            return new List<string>
            {
                "DOMAIN," + new Uri(Probe.DomesticUrl).Host + ",DIRECT",
                "AND,((NETWORK,UDP),(PROCESS-NAME,ExitLock.exe),(OR,(" + stun + "))),DIRECT",
                UdpRejectRule,
                "NETWORK,TCP," + ExitGroup,
            };
        }

        static bool IsStrictMark(string line)
        {
            return line.TrimStart().StartsWith(StrictMark, StringComparison.Ordinal);
        }

        /// <summary>The lines of 严格模式 (the comment and its rules); none when it is off.</summary>
        List<int> StrictLines()
        {
            var lines = new List<int>();
            if (Problem != null || _rulesKey < 0) return lines;
            int end = SectionEnd(_rulesKey);
            for (int i = _rulesKey + 1; i < end; i++)
            {
                if (!IsStrictMark(_lines[i])) continue;
                lines.Add(i);
                List<string> want = StrictRules();
                int k = _ruleLines.IndexOf(i + 1);
                for (int w = 0; w < want.Count && k >= 0 && k < _rules.Count && _ruleLines[k] == i + 1 + w; w++, k++)
                {
                    if (!string.Equals(_rules[k].Trim(), want[w], StringComparison.OrdinalIgnoreCase)) break;
                    lines.Add(_ruleLines[k]);
                }
                break;
            }
            return lines;
        }

        /// <summary>严格模式 is on: its comment is in the rules.</summary>
        public bool StrictOn { get { return StrictLines().Count > 0; } }

        /// <summary>
        /// 严格模式 on: <see cref="StrictRules"/> right after the overseas rule (GEOSITE,geolocation-!cn), so
        /// 省流's rules (right before it) still come first; without that rule, right before the first
        /// China list (RULE-SET / GEOSITE / GEOIP to DIRECT), else right before MATCH.
        /// </summary>
        public void AddStrict()
        {
            RequireOk();
            if (StrictOn) throw new InvalidOperationException(L.T("已开启严格模式", "Strict mode is on already"));
            string before = ToText();
            Mutate(() =>
            {
                string prefix = Regex.Match(_lines[_ruleLines[0]], @"^\s*-\s*").Value;
                string pad = Regex.Match(prefix, @"^\s*").Value;
                int at = _ruleLines[_ruleLines.Count - 1];
                int geo = _rules.FindIndex(r => Regex.IsMatch(r, @"^GEOSITE\s*,\s*geolocation-!cn\s*,", RegexOptions.IgnoreCase));
                if (geo >= 0) at = _ruleLines[geo] + 1;
                else
                    for (int i = 0; i < _rules.Count - 1; i++)
                        if (Regex.IsMatch(_rules[i], @"^(RULE-SET|GEOSITE|GEOIP)\s*,[^,]+,\s*DIRECT\b", RegexOptions.IgnoreCase)) { at = _ruleLines[i]; break; }
                var block = new List<string> { pad + StrictMark + ": nothing else goes direct, domestic sites included (only ExitLock's own IP checks)" };
                foreach (string r in StrictRules()) block.Add(prefix + (r.Contains("#") || r.Contains(": ") ? Yaml.Q(r) : r));
                _lines.InsertRange(at, block);
                Analyze();
                if (Problem != null || StrictLines().Count != block.Count)
                    throw new InvalidOperationException(L.T("开启严格模式失败：", "Turning strict mode on failed: ") + (Problem ?? L.T("规则未写入", "the rules did not go in")));
            });
            Changes.Add(StrictOnText);
            _strictAdded = Tuple.Create(before, Changes[Changes.Count - 1]);
        }

        public static readonly string StrictOnText = L.T("开启严格模式：国内网站也经过海外出口，不再直连", "Turn strict mode on: domestic sites go through the overseas exit too, nothing goes direct");

        /// <summary>严格模式 off: its comment and rules leave the profile.</summary>
        public void RemoveStrict()
        {
            RequireOk();
            if (!StrictOn) throw new InvalidOperationException(L.T("当前未开启严格模式", "Strict mode is not on"));
            Mutate(() =>
            {
                foreach (int i in StrictLines().OrderByDescending(x => x)) _lines.RemoveAt(i);
                Analyze();
                if (Problem != null || StrictOn) throw new InvalidOperationException(L.T("关闭严格模式失败：", "Turning strict mode off failed: ") + (Problem ?? L.T("规则仍在配置中", "the rules are still there")));
            });
            // on and off again in this session: no change at all
            if (_strictAdded != null && ToText() == _strictAdded.Item1 && Changes.Count > 0 && Changes[Changes.Count - 1] == _strictAdded.Item2)
            {
                Changes.RemoveAt(Changes.Count - 1);
                _strictAdded = null;
                return;
            }
            Changes.Add(L.T("关闭严格模式：国内网站恢复直连", "Turn strict mode off: domestic sites go direct again"));
        }

        Tuple<string, string> _strictAdded;
    }
}

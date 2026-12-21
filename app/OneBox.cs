using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ExitLock
{
    /// <summary>What <see cref="OneBox.Sort"/> found in the text pasted into the one box.</summary>
    sealed class OneBoxResult
    {
        /// <summary>The first subscription address (a one-click import link's address too); null none.</summary>
        public string Subscription;
        /// <summary>Further subscription addresses, left out (the wizard takes one; 管理节点 takes the rest).</summary>
        public int MoreSubscriptions;
        /// <summary>A subscription's content pasted as it is (Base64 or a Clash profile): the whole text, for 跳板 1.</summary>
        public string Content;
        public int ContentNodes;
        public readonly List<string> JumpLinks = new List<string>();
        public readonly List<JumpNode> Jumps = new List<JumpNode>();
        public readonly List<string> ResidentialTexts = new List<string>();
        public readonly List<Residential> Residentials = new List<Residential>();
        /// <summary>Pieces that look like a node but were not understood: their place (1-based) and why.</summary>
        public readonly List<string> Unknown = new List<string>();
        /// <summary>Words around the links (a chat message's text): skipped without a word.</summary>
        public int Skipped;

        public bool AnyJump { get { return Subscription != null || Content != null || Jumps.Count > 0; } }
        public bool Empty { get { return !AnyJump && Residentials.Count == 0 && Unknown.Count == 0; } }

        /// <summary>跳板 1's text: the subscription (or its content) when there is one, else the share links.</summary>
        public string J1Text
        {
            get
            {
                if (Content != null) return Content;
                if (Subscription != null) return Subscription;
                return string.Join(" ", JumpLinks);
            }
        }

        /// <summary>跳板 2's text: with a subscription in 跳板 1, the first share link pasted beside it.</summary>
        public string J2Text { get { return (Subscription != null || Content != null) && JumpLinks.Count > 0 ? JumpLinks[0] : ""; } }

        /// <summary>Share links that went into neither box (a subscription in 跳板 1, more than one link beside it).</summary>
        public int LinksLeftOut { get { return (Subscription != null || Content != null) ? Math.Max(0, JumpLinks.Count - 1) : 0; } }

        public string ResText { get { return ResidentialTexts.Count > 0 ? ResidentialTexts[0] : ""; } }

        /// <summary>The residentials after the first: added to the profile as more residential exits.</summary>
        public List<Residential> ExtraResidentials { get { return Residentials.Skip(1).ToList(); } }

        /// <summary>One line on what was found, for under the box.</summary>
        public string Summary
        {
            get
            {
                var parts = new List<string>();
                if (Subscription != null) parts.Add(L.T("1 个订阅（下载后选节点）", "1 subscription (nodes picked once downloaded)"));
                if (Content != null) parts.Add(L.T("订阅内容 " + ContentNodes + " 个节点", "subscription content with " + ContentNodes + " nodes"));
                if (Jumps.Count > 0) parts.Add(L.T(Jumps.Count + " 个跳板节点", Jumps.Count + (Jumps.Count == 1 ? " jump node" : " jump nodes")));
                if (Residentials.Count > 0) parts.Add(L.T(Residentials.Count + " 个住宅出口", Residentials.Count + (Residentials.Count == 1 ? " residential exit" : " residential exits")));
                string s = parts.Count == 0 ? L.T("未找到节点", "No node found") : L.T("找到：", "Found: ") + string.Join(L.T("、", ", "), parts);
                if (Residentials.Count > 1) s += L.T("。住宅使用第 1 个，其余作为备用出口一并加入，安装后自动比较并选用最稳定的一条", ". The first residential is used; the others go in as spare exits, and the steadiest is picked once installed");
                else if (Jumps.Count + (Subscription != null ? 2 : 0) > 1) s += L.T("。安装后自动比较各跳板节点，选用最稳定的一个", ". Once installed the jump nodes are compared and the steadiest is picked");
                if (MoreSubscriptions > 0) s += L.T("。另有 " + MoreSubscriptions + " 个订阅地址未使用（可在「管理节点」添加）", ". " + MoreSubscriptions + " more subscription address(es) not used (add them in Nodes)");
                if (LinksLeftOut > 0) s += L.T("。另有 " + LinksLeftOut + " 条链接未使用（订阅之外最多再用一条，其余可在「管理节点」添加）", ". " + LinksLeftOut + " more link(s) not used (beside a subscription one more is used; add the rest in Nodes)");
                if (Unknown.Count > 0) s += L.T("。无法识别：", ". Not recognized: ") + string.Join(L.T("；", "; "), Unknown.Take(3)) + (Unknown.Count > 3 ? L.T(" 等 " + Unknown.Count + " 处", " and " + (Unknown.Count - 3) + " more") : "");
                return s;
            }
        }
    }

    /// <summary>
    /// 一个框就能用: everything pasted into one box (share links, a subscription address or a provider's
    /// one-click import link, a subscription's content, residential proxies in any of their forms, even
    /// with the words of a chat message around them) sorted into the wizard's boxes: jumps into 跳板 1
    /// (and 跳板 2), the first residential into 住宅, more residentials as spare exits. Never logs or shows
    /// a piece's text (it holds passwords): only its place and why it was not understood.
    /// </summary>
    static class OneBox
    {
        // white space (a full-width space too), Chinese punctuation (never part of a link: it would be %-encoded),
        // and the place where a link starts right after Chinese text ("节点：vless://...")
        static readonly Regex Gaps = new Regex(@"[\s\u3000\u201C\u201D\u3001\u3002\uFF0C\uFF1B\uFF1A\u300C-\u300F\u3010\u3011\uFF08\uFF09]+|(?<=[\u2E80-\u9FFF\uFF00-\uFFEF])(?=[A-Za-z][A-Za-z0-9+.\-]*://)");
        // what wraps a piece in a message: quotes, brackets, full-width punctuation
        static readonly char[] Wrap = "\"'`<>()[]{},;\u201C\u201D\u2018\u2019\u300C\u300D\u300E\u300F\uFF08\uFF09\u3010\u3011\uFF0C\uFF1B\u3002\u3001\uFF1A".ToCharArray();
        static readonly Regex Scheme = new Regex(@"^[A-Za-z][A-Za-z0-9+.\-]*://");
        // host:port, host:port:user:pass, user:pass@host:port (no scheme): a residential
        static readonly Regex Bare = new Regex(@"^(?:[^\s:@/]+:[^\s@/]*@)?[A-Za-z0-9.\-\[\]]+:\d{2,5}(?::[^\s:]+:[^\s]+)?$");

        public static List<string> Pieces(string text)
        {
            return Gaps.Split(text ?? "").Select(p => p.Trim(Wrap)).Where(p => p.Length > 0).ToList();
        }

        public static OneBoxResult Sort(string text)
        {
            var r = new OneBoxResult();
            string t = (text ?? "").Trim();
            if (t.Length == 0) return r;

            // a subscription's content as it is: no link in it at all (Base64), or a Clash profile
            if (t.IndexOf("://", StringComparison.Ordinal) < 0 || Regex.IsMatch(t, @"(?m)^\s*proxies\s*:"))
            {
                int unknown;
                List<JumpNode> nodes = null;
                try { if (t.Length >= 16 && !Bare.IsMatch(t)) nodes = global::ExitLock.Subscription.Parse(t, out unknown); }
                catch (Exception) { }
                if (nodes != null && nodes.Count > 0)
                {
                    r.Content = t;
                    r.ContentNodes = nodes.Count;
                    return r;
                }
            }

            List<string> pieces = Pieces(t);
            for (int i = 0; i < pieces.Count; i++)
            {
                string p = pieces[i];
                string where = L.T("第 " + (i + 1) + " 段", "piece " + (i + 1));
                string sub = global::ExitLock.Subscription.FromInstallLink(p);
                if (sub != null) { AddSubscription(r, sub); continue; }
                bool scheme = Scheme.IsMatch(p);
                string kind = scheme ? p.Substring(0, p.IndexOf("://", StringComparison.Ordinal)).ToLowerInvariant() : "";
                if (kind == "http" || kind == "https")
                {
                    // a proxy has an account or a port and no path; a web address is a subscription
                    if (IsProxyUrl(p) && ParsesAsResidential(p))
                    {
                        AddResidential(r, p, where);
                        continue;
                    }
                    if (global::ExitLock.Subscription.IsUrl(p)) { AddSubscription(r, p); continue; }
                }
                if (scheme && Residential.IsResidentialScheme(kind))
                {
                    AddResidential(r, p, where);
                    continue;
                }
                if (scheme)
                {
                    try
                    {
                        r.Jumps.Add(LinkParser.ParseJump(p));
                        r.JumpLinks.Add(p);
                    }
                    catch (Exception e) { r.Unknown.Add(where + L.T("：", ": ") + e.Message); }
                    continue;
                }
                if (Bare.IsMatch(p) && p.IndexOf('.') >= 0)
                {
                    AddResidential(r, p, where);
                    continue;
                }
                r.Skipped++;
            }
            return r;
        }

        static bool IsProxyUrl(string p)
        {
            string s = p.Substring(p.IndexOf("://", StringComparison.Ordinal) + 3);
            int cut = s.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) return false;
            s = s.TrimEnd('/');
            string host = s.Substring(s.LastIndexOf('@') + 1);
            return host.IndexOf('/') < 0 && (s.IndexOf('@') >= 0 || Regex.IsMatch(host, @":\d{2,5}$"));
        }

        static bool ParsesAsResidential(string p)
        {
            try { LinkParser.ParseResidential(p); return true; }
            catch (Exception) { return false; }
        }

        static void AddSubscription(OneBoxResult r, string url)
        {
            if (r.Subscription == null) r.Subscription = url;
            else if (r.Subscription != url) r.MoreSubscriptions++;
        }

        static bool AddResidential(OneBoxResult r, string p, string where)
        {
            try
            {
                Residential res = LinkParser.ParseResidential(p);
                if (!r.Residentials.Any(x => x.Host == res.Host && x.Port == res.Port && x.Username == res.Username))
                {
                    r.Residentials.Add(res);
                    r.ResidentialTexts.Add(p);
                }
                return true;
            }
            catch (Exception e)
            {
                r.Unknown.Add(where + L.T("：", ": ") + e.Message);
                return false;
            }
        }
    }
}

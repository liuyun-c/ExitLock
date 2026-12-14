using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>
    /// 管理节点 → 添加跳板 with a subscription address: the provider's list downloaded once (a Clash YAML
    /// document, or share links, plain or in Base64), and the nodes picked become jumps. Nothing is
    /// fetched again on its own: importing the address once more adds what is new.
    /// </summary>
    static class Subscription
    {
        const int MaxBytes = 8 * 1024 * 1024;

        public static bool IsUrl(string t)
        {
            t = (t ?? "").Trim();
            return (t.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) &&
                   t.IndexOfAny(new[] { ' ', '\n', '\t' }) < 0;
        }

        // one-click import links that providers' 一键导入 buttons hand to a client: the subscription is in "url="
        static readonly string[] InstallSchemes = { "clash", "clash-verge", "clashmeta", "clash-meta", "mihomo", "flclash", "clash-nyanpasu", "stash", "sing-box", "hiddify" };

        /// <summary>
        /// The subscription address inside a one-click import link (clash://install-config?url=…,
        /// clash-verge://…, sing-box://import-remote-profile?url=…, …), decoded; null when
        /// <paramref name="t"/> is not one, or its url is not an http(s) address.
        /// </summary>
        public static string FromInstallLink(string t)
        {
            t = (t ?? "").Trim();
            int colon = t.IndexOf("://", StringComparison.Ordinal);
            if (colon <= 0) return null;
            string scheme = t.Substring(0, colon).ToLowerInvariant();
            if (Array.IndexOf(InstallSchemes, scheme) < 0) return null;
            int q = t.IndexOf('?');
            if (q < 0) return null;
            string query = t.Substring(q + 1);
            int hash = query.IndexOf('#');
            if (hash >= 0) query = query.Substring(0, hash);
            int at = query.StartsWith("url=", StringComparison.OrdinalIgnoreCase) ? 0 : query.IndexOf("&url=", StringComparison.OrdinalIgnoreCase) + 1;
            if (at <= 0 && !query.StartsWith("url=", StringComparison.OrdinalIgnoreCase)) return null;
            string raw = query.Substring(at + 4);
            string url;
            if (raw.StartsWith("http", StringComparison.OrdinalIgnoreCase) && raw.IndexOf("%3A", StringComparison.OrdinalIgnoreCase) < 0)
            {
                // not encoded: its own "&" pieces stay, up to a trailing name= (the profile's name)
                int name = raw.IndexOf("&name=", StringComparison.OrdinalIgnoreCase);
                url = (name >= 0 ? raw.Substring(0, name) : raw).Trim();
            }
            else
            {
                int amp = raw.IndexOf('&');
                if (amp >= 0) raw = raw.Substring(0, amp);
                try { url = Uri.UnescapeDataString(raw).Trim(); }
                catch (Exception) { return null; }
            }
            return IsUrl(url) ? url : null;
        }

        /// <summary>The address to download: the url of a one-click import link, else the text itself (trimmed).</summary>
        public static string Normalize(string t)
        {
            return FromInstallLink(t) ?? (t ?? "").Trim();
        }

        /// <summary>A subscription address, or a one-click import link holding one.</summary>
        public static bool IsAddress(string t)
        {
            return IsUrl(t) || FromInstallLink(t) != null;
        }

        /// <summary>
        /// A failed download in plain words, about the subscription (not GitHub): what the provider's
        /// answer means, and what to do.
        /// </summary>
        public static string Explain(Exception e)
        {
            var we = e as WebException;
            if (we == null) return e.Message;
            var resp = we.Response as HttpWebResponse;
            if (resp != null)
            {
                int code = (int)resp.StatusCode;
                if (code == 401 || code == 403)
                    return L.T("订阅服务器拒绝了请求（" + code + "）：订阅可能已到期、流量已用完，或链接已被重置。请到机场网站重新复制订阅链接",
                               "The subscription server refused (" + code + "): the plan may have expired or run out, or the link was reset. Copy the subscription link again from the provider's site");
                if (code == 404 || code == 410)
                    return L.T("订阅地址不存在（" + code + "）：链接可能没有复制完整，或已被机场重置。请到机场网站重新复制",
                               "The subscription address does not exist (" + code + "): it may not have been copied in full, or the provider reset it. Copy it again from the provider's site");
                if (code == 429)
                    return L.T("订阅服务器说请求太频繁（429），请过几分钟再试", "The subscription server says too many requests (429). Try again in a few minutes");
                if (code >= 500)
                    return L.T("机场的订阅服务器出错（" + code + "），通常是对方的问题，请稍后再试", "The provider's subscription server failed (" + code + "), usually on their side. Try again later");
                return L.T("订阅服务器返回错误（" + code + "）", "The subscription server answered with an error (" + code + ")");
            }
            switch (we.Status)
            {
                case WebExceptionStatus.Timeout:
                    return L.T("连接订阅服务器超时：订阅网址可能在本地网络被屏蔽，可稍后再试，或在机场网站换用备用订阅地址",
                               "Connecting to the subscription server timed out: the address may be blocked on this network. Try later, or use the provider's backup subscription address");
                case WebExceptionStatus.NameResolutionFailure:
                    return L.T("找不到订阅网址的服务器（域名无法解析）：地址可能写错，或该域名已被屏蔽",
                               "The subscription address's server was not found (its name did not resolve): the address may be wrong, or the name is blocked");
                case WebExceptionStatus.ConnectFailure:
                    return L.T("无法连接订阅服务器：网址可能被屏蔽，或对方暂时不可用", "Cannot connect to the subscription server: the address may be blocked, or the server is down for now");
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure:
                    return L.T("订阅服务器的证书验证未通过（可能被劫持，或网址写错），为了安全没有下载",
                               "The subscription server's certificate did not verify (the connection may be tampered with, or the address is wrong), so nothing was downloaded");
            }
            return L.T("网络错误：", "Network error: ") + we.Message;
        }

        /// <summary>
        /// The subscription's text (network; throws on failure). Through the TUN, like every other check;
        /// the profile sends the subscription hosts to the jump group alone (ProfileEditor.SetSubscriptionRoutes,
        /// written by 管理节点): no residential traffic, and it still works while only the residential is down.
        /// </summary>
        public static string Fetch(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Proxy = null;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 20000;
            // "clash" in it (the old name had it): providers then answer with their Clash YAML, and
            // with "clash.meta" / "mihomo" with the mihomo kind (VLESS, Hysteria2, TUIC ...).
            req.UserAgent = "ExitLock/" + App.Version + " (clash.meta; mihomo)";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[64 * 1024];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > MaxBytes) throw new InvalidDataException(L.T("订阅内容过大（超过 8 MB）", "The subscription is too large (over 8 MB)"));
                }
                return new UTF8Encoding(false).GetString(ms.ToArray()).TrimStart('\uFEFF');
            }
        }

        /// <summary>The nodes in a subscription's text; <paramref name="unknown"/>: entries that were not understood.</summary>
        public static List<JumpNode> Parse(string text, out int unknown)
        {
            unknown = 0;
            text = text ?? "";
            if (Regex.IsMatch(text, @"(?m)^proxies\s*:"))
            {
                List<JumpNode> yaml = ProfileEditor.ParseSubscription(text);
                if (yaml != null) return yaml;
            }
            string links = text.Trim();
            if (links.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                string b = Regex.Replace(links, @"\s+", "").Replace('-', '+').Replace('_', '/');
                b = b.PadRight(b.Length + (4 - b.Length % 4) % 4, '=');
                try { links = Encoding.UTF8.GetString(Convert.FromBase64String(b)); }
                catch (FormatException) { return new List<JumpNode>(); }
            }
            var nodes = new List<JumpNode>();
            foreach (string raw in links.Split('\n'))
            {
                string l = raw.Trim();
                if (l.IndexOf("://", StringComparison.Ordinal) < 0) continue;
                try { nodes.Add(LinkParser.ParseJump(l)); }
                catch (Exception) { unknown++; }
            }
            return nodes;
        }
    }

    /// <summary>A subscription the user took jumps from, and which jumps (their name in the profile and in the subscription).</summary>
    sealed class SubscriptionEntry
    {
        public string Url = "";
        public List<KeyValuePair<string, string>> Nodes = new List<KeyValuePair<string, string>>(); // profile name → name in the subscription
        public string Checked = "";  // when it was last downloaded (yyyy-MM-dd HH:mm), "" never

        public string Host
        {
            get { try { return new Uri(Url).Host; } catch { return Url; } }
        }
    }

    /// <summary>What <see cref="SubscriptionSync.Sync"/> did to the profile.</summary>
    sealed class SyncResult
    {
        public int Updated, Removed, Unchanged;
        public readonly List<string> Gone = new List<string>(); // no longer in the subscription, but kept (the last jump, or used elsewhere)
        public bool Any { get { return Updated + Removed > 0; } }
    }

    /// <summary>
    /// 订阅更新: the subscriptions jumps came from are remembered (subscriptions.json in the data folder,
    /// with the addresses: they often carry a token, so only there, like the profile with the nodes), and
    /// downloaded again: a jump whose settings changed there (a new password, port or server) gets them,
    /// one the subscription no longer has is removed. Nodes not picked when importing stay out. In 管理节点
    /// the changes are pending like any other and go in with 保存并生效; the tray's check every
    /// <see cref="CheckHours"/> hours applies them on its own the same way (checked by the core first).
    /// </summary>
    static class SubscriptionSync
    {
        public const int CheckHours = 6;
        internal static string FilePath { get { return Path.Combine(Paths.DataDir, "subscriptions.json"); } }
        static string OffPath { get { return Path.Combine(Paths.DataDir, "subscription-check.off"); } }
        static readonly object Lock = new object();

        /// <summary>The tray's check every few hours (Settings).</summary>
        public static bool CheckOn { get { return !File.Exists(OffPath); } }

        public static void SetCheckOn(bool on)
        {
            if (on) File.Delete(OffPath);
            else File.WriteAllText(OffPath, "");
        }

        public static string ToJson(List<SubscriptionEntry> subs)
        {
            var list = subs.Select(s => new Dictionary<string, object>
            {
                { "url", s.Url },
                { "checked", s.Checked ?? "" },
                { "nodes", s.Nodes.Select(n => new Dictionary<string, object> { { "name", n.Key }, { "source", n.Value } }).ToArray() },
            }).ToArray();
            return new JavaScriptSerializer().Serialize(list);
        }

        public static List<SubscriptionEntry> FromJson(string json)
        {
            bool bad;
            return FromJson(json, out bad);
        }

        /// <summary>As <see cref="FromJson(string)"/>; <paramref name="bad"/>: there was text, but not a JSON list (as if there were none).</summary>
        public static List<SubscriptionEntry> FromJson(string json, out bool bad)
        {
            var result = new List<SubscriptionEntry>();
            object[] list;
            bad = false;
            if (string.IsNullOrWhiteSpace(json)) return result;
            try { list = new JavaScriptSerializer().DeserializeObject(json) as object[]; }
            catch (ArgumentException) { bad = true; return result; } // not JSON: as if there were none
            catch (InvalidOperationException) { bad = true; return result; }
            if (list == null) { bad = true; return result; }
            foreach (var d in list.OfType<Dictionary<string, object>>())
            {
                object url, nodes, chk;
                if (!d.TryGetValue("url", out url) || !Subscription.IsUrl(url as string)) continue;
                var e = new SubscriptionEntry { Url = ((string)url).Trim(), Checked = d.TryGetValue("checked", out chk) ? chk as string ?? "" : "" };
                if (d.TryGetValue("nodes", out nodes) && nodes is object[])
                    foreach (var n in ((object[])nodes).OfType<Dictionary<string, object>>())
                    {
                        object name, source;
                        if (n.TryGetValue("name", out name) && name is string && ((string)name).Length > 0)
                            e.Nodes.Add(new KeyValuePair<string, string>((string)name, n.TryGetValue("source", out source) && source is string ? (string)source : (string)name));
                    }
                result.Add(e);
            }
            return result;
        }

        // The last Read could not read the file that is there (held by another program, say): its empty list is
        // not what the file holds, so Write leaves the file alone until a Read gets through.
        static bool _unreadable;

        /// <summary>
        /// The subscriptions as saved. A file that is not a JSON list (cut short, edited by hand) is moved aside
        /// to subscriptions.json.bad-&lt;time&gt; and logged, so the next Write does not replace it with what is
        /// left: what it held can still be looked at.
        /// </summary>
        public static List<SubscriptionEntry> Read()
        {
            lock (Lock)
            {
                _unreadable = false;
                string text;
                try
                {
                    if (!File.Exists(FilePath)) return new List<SubscriptionEntry>();
                    text = File.ReadAllText(FilePath, Encoding.UTF8);
                }
                catch (Exception e)
                {
                    App.Log("subscriptions: " + e.Message);
                    _unreadable = true;
                    return new List<SubscriptionEntry>();
                }
                bool bad;
                List<SubscriptionEntry> subs = FromJson(text, out bad);
                if (bad)
                {
                    string aside = FilePath + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                    try
                    {
                        File.Move(FilePath, aside);
                        App.Log("subscriptions: subscriptions.json is not a list of subscriptions; kept as " + Path.GetFileName(aside) + ", the subscriptions start over");
                    }
                    catch (Exception e)
                    {
                        App.Log("subscriptions: subscriptions.json is not a list of subscriptions, and could not be moved aside: " + e.Message);
                        _unreadable = true;
                    }
                }
                return subs;
            }
        }

        /// <summary>subscriptions.json as it is now (a profile change puts it back with the profile); null bytes: there is none.</summary>
        public sealed class Saved
        {
            public byte[] Bytes;
        }

        public static Saved Snapshot()
        {
            lock (Lock)
            {
                try { return new Saved { Bytes = File.Exists(FilePath) ? File.ReadAllBytes(FilePath) : null }; }
                catch (Exception e) { App.Log("subscriptions: not kept for going back: " + e.Message); return null; }
            }
        }

        /// <summary>subscriptions.json put back as <see cref="Snapshot"/> found it.</summary>
        public static void Restore(Saved s)
        {
            if (s == null) return;
            lock (Lock)
            {
                if (s.Bytes == null) File.Delete(FilePath);
                else AtomicFile.WriteAllBytes(FilePath, s.Bytes);
                _unreadable = false;
            }
        }

        public static void Write(List<SubscriptionEntry> subs)
        {
            lock (Lock)
            {
                if (_unreadable && File.Exists(FilePath))
                {
                    App.Log("subscriptions: not written, as the file could not be read last time");
                    return;
                }
                subs = subs.Where(s => s.Nodes.Count > 0).ToList();
                if (subs.Count == 0) { File.Delete(FilePath); return; }
                AtomicFile.WriteAllText(FilePath, ToJson(subs), new UTF8Encoding(false));
            }
        }

        /// <summary>
        /// <paramref name="changes"/> into <paramref name="into"/>, by address: the nodes of one already there are
        /// replaced by its new list (an import adds its nodes to the list first; a refresh gives the list it kept).
        /// </summary>
        public static void Merge(List<SubscriptionEntry> into, IEnumerable<SubscriptionEntry> changes)
        {
            foreach (SubscriptionEntry c in changes)
            {
                SubscriptionEntry had = into.FirstOrDefault(s => string.Equals(s.Url, c.Url, StringComparison.Ordinal));
                if (had == null) into.Add(c);
                else { had.Nodes = c.Nodes; if (c.Checked.Length > 0) had.Checked = c.Checked; }
            }
        }

        /// <summary>Only the jumps still in the profile (one deleted by hand is forgotten).</summary>
        public static void Prune(List<SubscriptionEntry> subs, ProfileEditor ed)
        {
            foreach (SubscriptionEntry s in subs)
                s.Nodes = s.Nodes.Where(n => ed.Jumps.Any(j => j.Name == n.Key && j.IsProxy && !j.Dead && !j.Auto)).ToList();
        }

        /// <summary>
        /// The hosts of the subscriptions that still have a jump in <paramref name="ed"/>, in order, each
        /// once: <paramref name="pending"/> (imported or refreshed, not saved yet) over <paramref name="stored"/>,
        /// by address, as <see cref="Merge"/> does. Nothing is changed. For <see cref="ProfileEditor.SetSubscriptionRoutes"/>.
        /// </summary>
        public static List<string> Hosts(IEnumerable<SubscriptionEntry> stored, IEnumerable<SubscriptionEntry> pending, ProfileEditor ed)
        {
            var byUrl = new Dictionary<string, SubscriptionEntry>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (SubscriptionEntry s in (stored ?? new SubscriptionEntry[0]).Concat(pending ?? new SubscriptionEntry[0]))
            {
                if (!byUrl.ContainsKey(s.Url)) order.Add(s.Url);
                byUrl[s.Url] = s;
            }
            var hosts = new List<string>();
            foreach (string url in order)
            {
                SubscriptionEntry s = byUrl[url];
                if (!s.Nodes.Any(n => ed.Jumps.Any(j => j.Name == n.Key && j.IsProxy && !j.Dead && !j.Auto))) continue;
                string h = s.Host;
                if (!hosts.Contains(h, StringComparer.OrdinalIgnoreCase)) hosts.Add(h);
            }
            return hosts;
        }

        /// <summary>
        /// The jumps <paramref name="sub"/> gave, brought in line with <paramref name="fresh"/> (the subscription
        /// downloaded again): updated, or removed when it no longer has them. A node is found by its name there,
        /// else by the same protocol, server and port (providers often rename nodes, e.g. with the traffic left).
        /// When none of them is found the answer is taken for a provider's mistake and nothing is removed.
        /// Pending edits on <paramref name="ed"/>; <paramref name="sub"/>'s list is what stays. Nothing is fetched here.
        /// </summary>
        public static SyncResult Sync(ProfileEditor ed, SubscriptionEntry sub, List<JumpNode> fresh)
        {
            var r = new SyncResult();
            var owned = new List<KeyValuePair<KeyValuePair<string, string>, JumpEntry>>();
            foreach (KeyValuePair<string, string> n in sub.Nodes)
            {
                JumpEntry j = ed.Jumps.FirstOrDefault(x => x.Name == n.Key && x.IsProxy && !x.Dead && !x.Auto);
                if (j != null) owned.Add(new KeyValuePair<KeyValuePair<string, string>, JumpEntry>(n, j)); // deleted by hand: forgotten
            }
            var taken = new HashSet<JumpNode>();
            var match = new Dictionary<string, JumpNode>();
            foreach (var o in owned) // by name first, for all of them, so a rename does not take another's node
            {
                JumpNode f = fresh.FirstOrDefault(x => x.Name == o.Key.Value && !taken.Contains(x));
                if (f != null) { taken.Add(f); match[o.Key.Key] = f; }
            }
            foreach (var o in owned.Where(x => !match.ContainsKey(x.Key.Key)))
            {
                JumpNode f = fresh.FirstOrDefault(x => !taken.Contains(x) && x.Port == o.Value.Port &&
                    string.Equals(x.Host, o.Value.Server, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Protocol, o.Value.Type, StringComparison.OrdinalIgnoreCase));
                if (f != null) { taken.Add(f); match[o.Key.Key] = f; }
            }
            bool noneFound = match.Count == 0;
            var keep = new List<KeyValuePair<string, string>>();
            foreach (var o in owned)
            {
                string name = o.Key.Key;
                JumpNode now;
                if (!match.TryGetValue(name, out now))
                {
                    if (!noneFound)
                    {
                        try { ed.RemoveJump(name); r.Removed++; continue; }
                        catch (InvalidOperationException) { }
                    }
                    r.Gone.Add(name);
                    keep.Add(o.Key);
                    continue;
                }
                if (ed.UpdateJump(name, now)) r.Updated++; else r.Unchanged++;
                keep.Add(new KeyValuePair<string, string>(name, now.Name)); // its name there now
            }
            sub.Nodes = keep;
            return r;
        }
    }

    /// <summary>The nodes of a subscription, to tick the ones to add.</summary>
    sealed class SubscriptionPicker : Form
    {
        readonly CheckedListBox _list;
        readonly List<JumpNode> _nodes;

        SubscriptionPicker(List<JumpNode> nodes, string source)
        {
            _nodes = nodes;
            Text = L.T("ExitLock · 从订阅导入", "ExitLock · Import from a subscription");
            Theme.Window(this);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            ClientSize = Ui.Size(620, 520);
            MinimumSize = Ui.Size(520, 420);

            var head = new Label
            {
                Dock = DockStyle.Top, Height = Ui.Px(64), Padding = Ui.Pad(20, 14, 20, 0), ForeColor = Theme.Text,
                Text = source + L.T("\n共 ", "\n") + nodes.Count + L.T(" 个节点，请勾选要添加的节点。", " nodes. Tick the ones to add."),
            };
            _list = new CheckedListBox
            {
                Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false,
                BackColor = Theme.Surface, ForeColor = Theme.Text, Font = Theme.Body,
            };
            foreach (JumpNode n in nodes) _list.Items.Add(n.Name + "    " + n.Summary);
            var listHost = new Panel { Dock = DockStyle.Fill, Padding = Ui.Pad(20, 4, 20, 8) };
            listHost.Controls.Add(_list);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Ui.Px(64), BackColor = Theme.Rail };
            var all = new FlatButton(L.T("全选", "Select all"), ButtonKind.Ghost);
            var ok = new FlatButton(L.T("添加所选", "Add selected"), ButtonKind.Primary) { Enabled = false };
            var cancel = new FlatButton(L.T("取消", "Cancel"));
            all.Click += (s, e) =>
            {
                bool every = _list.CheckedItems.Count < _list.Items.Count;
                for (int i = 0; i < _list.Items.Count; i++) _list.SetItemChecked(i, every);
            };
            _list.ItemCheck += (s, e) => ok.Enabled = _list.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : 0) - (e.CurrentValue == CheckState.Checked ? 1 : 0) > 0;
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            bar.Controls.Add(all);
            bar.Controls.Add(ok);
            bar.Controls.Add(cancel);
            bar.Resize += (s, e) =>
            {
                int y = (bar.Height - ok.Height) / 2, pad = Ui.Px(20);
                all.Location = new Point(pad, y);
                ok.Location = new Point(bar.Width - pad - ok.Width, y);
                cancel.Location = new Point(ok.Left - Ui.Px(10) - cancel.Width, y);
            };
            Controls.Add(listHost);
            Controls.Add(head);
            Controls.Add(bar);
            AcceptButton = null;
            CancelButton = null;
        }

        /// <summary>For --preview-dialog subscription: made-up nodes, two of them ticked.</summary>
        internal static Form Preview()
        {
            List<JumpNode> nodes = SampleNodes();
            var f = new SubscriptionPicker(nodes, L.T("订阅：", "Subscription: ") + "sub.example.com");
            f._list.SetItemChecked(0, true);
            f._list.SetItemChecked(2, true);
            return f;
        }

        /// <summary>Made-up nodes of a subscription, for the previews (this picker's, and the setup wizard's).</summary>
        internal static List<JumpNode> SampleNodes()
        {
            var nodes = new List<JumpNode>();
            string[] names = { "香港 01", "香港 02 IPLC", "日本 东京 01", "新加坡 01", "美国 洛杉矶 01", "台湾 01", "韩国 首尔 01", "英国 伦敦 01", "德国 法兰克福 01", "美国 圣何塞 02", "日本 大阪 02", "香港 03 专线" };
            string[] types = { "ss", "trojan", "vmess", "hysteria2", "vless", "ss" };
            for (int i = 0; i < names.Length; i++)
                nodes.Add(new JumpNode { Name = names[i], Protocol = types[i % types.Length], Host = "n" + (i + 1) + ".example.com", Port = 443 + i });
            return nodes;
        }

        /// <summary>
        /// The nodes ticked, or null when cancelled. <paramref name="ticked"/>: the ones ticked when it opens
        /// (the setup wizard's picks); none when null.
        /// </summary>
        public static List<JumpNode> Pick(IWin32Window owner, List<JumpNode> nodes, string source, ICollection<JumpNode> ticked = null)
        {
            using (var f = new SubscriptionPicker(nodes, source))
            {
                if (ticked != null)
                    for (int i = 0; i < nodes.Count; i++)
                        if (ticked.Contains(nodes[i])) f._list.SetItemChecked(i, true);
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                return f._list.CheckedIndices.Cast<int>().Select(i => f._nodes[i]).ToList();
            }
        }
    }
}

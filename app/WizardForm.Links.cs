using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace ExitLock
{
    sealed partial class WizardForm
    {
        // ------------------------------------------------------------ 2. the jump box: links and subscriptions
        //
        // 跳板 1 takes one share link (as before), several pasted at once (one per line), or a provider's
        // subscription address: downloaded (over the normal network: protection is not on yet), its nodes
        // ticked by default (notices such as the traffic left are not), the picker to change them. Once
        // installed, the subscription is remembered as 管理节点 remembers it (subscriptions.json), so its
        // refresh keeps these jumps current, and the first profile sends the subscription's host through
        // the jump alone (ProfileEditor.SetSubscriptionRoutes), as 管理节点 does.

        List<JumpNode> _jumps1 = new List<JumpNode>();          // box 1's nodes: a link, several, or the subscription's picked
        readonly Timer _subTimer = new Timer { Interval = 800 }; // an address downloads once the typing stops
        string _subUrl;                                          // box 1 holds this subscription address
        List<JumpNode> _subAll;                                  // its nodes, once downloaded
        List<JumpNode> _subPicked = new List<JumpNode>();
        readonly Dictionary<JumpNode, string> _subSource = new Dictionary<JumpNode, string>(); // a node → its name in the subscription
        int _subUnknown;
        bool _subFetching;                                       // waiting to download, or downloading
        int _subGen;                                             // a download for an older text of the box is dropped
        FlowLayoutPanel _subRow;
        FlatButton _btnSubPick, _btnSubRetry;
        SubscriptionEntry _subEntry;                             // remembered once installed
        SubscriptionUsage _subUsage;                             // what its provider said of the plan (traffic, end date); null none
        string _builtYaml;                                       // the profile being installed (its jumps: what is remembered)

        bool SubInUse { get { return _subUrl != null && _subAll != null && _subPicked.Count > 0; } }

        string SubHost
        {
            get { try { return new Uri(_subUrl).Host; } catch { return _subUrl ?? ""; } }
        }

        static string J1Label(bool optional)
        {
            return optional
                ? L.T("跳板 1：分享链接、多条链接或订阅地址", "Jump 1: a share link, several links or a subscription address")
                : L.T("跳板 1（必填）：分享链接、多条链接或订阅地址", "Jump 1 (required): a share link, several links or a subscription address");
        }

        /// <summary>The jumps for the profile, in their order: box 1's, then 跳板 2.</summary>
        List<JumpNode> JumpList()
        {
            var l = new List<JumpNode>(_jumps1);
            if (_j2 != null) l.Add(_j2);
            return l;
        }

        /// <summary>选择节点 / 重新下载, under box 1 once a subscription was downloaded (or failed to).</summary>
        Control BuildSubRow()
        {
            _btnSubPick = Btn(L.T("选择节点…", "Pick nodes…"), (s, e) => PickSubNodes(), ButtonKind.Secondary, Theme.GlyphCheck);
            _btnSubRetry = Btn(L.T("重新下载", "Download again"), (s, e) => RetrySubscription(), ButtonKind.Ghost, Theme.GlyphRefresh);
            _btnSubPick.Margin = Ui.Pad(0, 0, 8, 0);
            _btnSubRetry.Margin = Padding.Empty;
            _subRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Ui.Pad(0, 0, 0, 10), Visible = false };
            _subRow.Controls.Add(_btnSubPick);
            _subRow.Controls.Add(_btnSubRetry);
            return _subRow;
        }

        /// <summary>
        /// Ctrl+V / Shift+Insert of several lines: the box has one line and would keep only the first, so
        /// all of them go in, joined by spaces (one line pastes as usual).
        /// </summary>
        void PasteLines(object sender, KeyEventArgs e)
        {
            bool paste = (e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert);
            if (!paste) return;
            string clip;
            try { clip = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (System.Runtime.InteropServices.ExternalException) { return; } // the clipboard is busy: paste as usual
            if (clip == null || clip.Trim().IndexOfAny(new[] { '\r', '\n' }) < 0) return;
            e.SuppressKeyPress = true;
            e.Handled = true;
            _tbJ1.SelectedText = WizardLinks.OneLine(clip);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();

        StatusLine _lbClip;      // "filled in from the clipboard", while box 1 still holds that
        string _clipFilled;      // what was put into box 1 from the clipboard
        uint _clipSeq;           // the clipboard looked at last: not read again until it changes

        /// <summary>
        /// 节点信息 opens with 跳板 1 empty: a link or subscription address the user just copied (a share link,
        /// several, a provider's 一键导入 link, an address that looks like a subscription) goes into the box,
        /// so pasting is not needed. Nothing else on the clipboard is taken, and nothing is installed by itself.
        /// </summary>
        void FillFromClipboard()
        {
            if (_preview || _imported != null || !_jumpBox.Visible || _tbJ1.Text.Trim().Length > 0) return;
            uint seq = GetClipboardSequenceNumber();
            if (seq == _clipSeq) return;
            _clipSeq = seq;
            string t;
            try { t = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (System.Runtime.InteropServices.ExternalException) { _clipSeq = 0; return; } // busy: next time
            t = WizardLinks.FromClipboard(t);
            if (t == null) return;
            _clipFilled = t;
            _tbJ1.Text = t;
            App.Log("wizard: jump box filled from the clipboard");
        }

        /// <summary>Box 1 changed: what it holds now (a subscription address is downloaded shortly).</summary>
        void OnJ1Changed()
        {
            if (_lbClip != null)
                _lbClip.Set(_clipFilled != null && _tbJ1.Text == _clipFilled ? Mark.Info : Mark.None,
                    _clipFilled != null && _tbJ1.Text == _clipFilled
                        ? L.T("已自动填入你刚复制的链接。不是要用的，清空这一栏即可。", "Filled in from what you just copied. Not the one to use? Clear the box.")
                        : "");
            _subTimer.Stop();
            _subGen++;
            _subFetching = false;
            _subRow.Visible = false;
            JumpInput input = WizardLinks.Classify(_tbJ1.Text);
            if (input.What == JumpInput.Kind.Subscription && input.Url == _subUrl && _subAll != null)
            {
                // the same address (only white space changed): its download and picks stay
                _jumps1 = new List<JumpNode>(_subPicked);
                RenderSubHint();
                return;
            }
            _subUrl = null;
            _subAll = null;
            _subPicked = new List<JumpNode>();
            _subSource.Clear();
            _subUnknown = 0;
            _jumps1 = new List<JumpNode>(input.Nodes);
            switch (input.What)
            {
                case JumpInput.Kind.Empty:
                    _lbJ1.Set(null, "");
                    break;
                case JumpInput.Kind.Link:
                    JumpNode n = input.Nodes[0];
                    SetCheck(_lbJ1, true, n.Summary + (n.Name.Length > 0 ? " · " + n.Name : ""));
                    break;
                case JumpInput.Kind.Links:
                    SetCheck(_lbJ1, true, L.T("已识别 ", "") + input.Nodes.Count + L.T(" 条链接：", " links recognized: ") + Names(input.Nodes, 4) +
                        (input.Unknown > 0 ? L.T("\n另有 ", "\n") + input.Unknown + L.T(" 条无法识别，已忽略", " more not recognized, left out") : ""));
                    break;
                case JumpInput.Kind.Subscription:
                    _subUrl = input.Url;
                    _subFetching = true; // Next waits for the download
                    _lbJ1.Set(Mark.Wait, L.T("订阅地址：即将下载…", "A subscription address: downloading shortly…"));
                    if (_preview) FetchSubscription();
                    else _subTimer.Start();
                    break;
                default:
                    SetCheck(_lbJ1, false, L.T("无法识别：", "Not recognized: ") + input.Error);
                    break;
            }
        }

        static string Names(List<JumpNode> nodes, int max)
        {
            IEnumerable<string> names = nodes.Take(max).Select(n => n.Name.Length > 0 ? n.Name : n.Summary);
            return string.Join(L.T("、", ", "), names) + (nodes.Count > max ? L.T("…", "…") : "");
        }

        /// <summary>Downloads box 1's subscription address (on a pool thread); <see cref="AfterSubscription"/> then.</summary>
        void FetchSubscription()
        {
            string url = _subUrl;
            if (url == null || _subAll != null) return;
            int gen = _subGen;
            _subFetching = true;
            _subRow.Visible = false;
            _lbJ1.Set(Mark.Wait, L.T("正在下载订阅…", "Downloading the subscription…"));
            UpdateButtons();
            if (_preview)
            {
                // made-up nodes (nothing is downloaded): a notice first, as providers often list one
                var sample = new List<JumpNode> { new JumpNode { Name = "Traffic left: 128 GB | Expire: 2027-01-31", Protocol = "ss", Host = "127.0.0.1", Port = 1 } };
                sample.AddRange(SubscriptionPicker.SampleNodes());
                AfterSubscription(url, gen, sample, 2, null);
                return;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<JumpNode> nodes = null;
                int unknown = 0;
                string err = null;
                SubscriptionUsage usage = null;
                try { nodes = Subscription.Parse(Subscription.Fetch(url, out usage), out unknown); }
                catch (Exception e) { err = Subscription.Explain(e); App.Log("wizard subscription: " + e.Message); }
                if (IsDisposed) return;
                try { BeginInvoke((Action)(() => AfterSubscription(url, gen, nodes, unknown, err, usage))); } catch (InvalidOperationException) { }
            });
        }

        void AfterSubscription(string url, int gen, List<JumpNode> nodes, int unknown, string err, SubscriptionUsage usage = null)
        {
            if (IsDisposed || gen != _subGen || url != _subUrl) return; // the box changed meanwhile
            _subFetching = false;
            _subUsage = usage;
            _installed = false;
            if (err != null || nodes == null)
            {
                SetCheck(_lbJ1, false, L.T("无法下载订阅：", "Could not download the subscription: ") + (err ?? "") +
                    L.T("\n请确认地址复制完整、本机可以打开该网站，然后点击「重新下载」。", "\nMake sure the whole address was copied and this PC can open that site, then click Download again."));
                _btnSubPick.Visible = false;
                _subRow.Visible = true;
                UpdateButtons();
                return;
            }
            if (nodes.Count == 0)
            {
                SetCheck(_lbJ1, false, L.T("订阅中没有可识别的节点", "No node in the subscription was recognized") +
                    (unknown > 0 ? L.T("（", " (") + unknown + L.T(" 条为不支持的协议或无法识别）", " in schemes not supported, or not understood)")
                                 : L.T("（地址可能已失效，或返回的不是订阅内容）", " (the address may have expired, or what came back is not a subscription)")));
                _btnSubPick.Visible = false;
                _subRow.Visible = true;
                UpdateButtons();
                return;
            }
            _subAll = nodes;
            _subUnknown = unknown;
            _subSource.Clear();
            foreach (JumpNode n in nodes) _subSource[n] = n.Name; // the profile may name it otherwise (ProfileBuilder.NameNodes)
            _subPicked = WizardLinks.DefaultPicks(nodes);
            _jumps1 = new List<JumpNode>(_subPicked);
            App.Log("wizard: subscription downloaded (" + nodes.Count + " nodes, " + unknown + " not understood, " + _subPicked.Count + " picked)");
            RenderSubHint();
            AutoPickMode();
            UpdateButtons();
        }

        void RenderSubHint()
        {
            string unk = _subUnknown > 0 ? L.T("，另有 ", ", and ") + _subUnknown + L.T(" 条无法识别", " not understood") : "";
            if (_subPicked.Count == 0)
                _lbJ1.Set(Mark.Warn, L.T("订阅 ", "Subscription ") + SubHost + L.T(" 共 ", ": ") + _subAll.Count + L.T(" 个节点", " nodes") + unk +
                    L.T("，看起来都是流量、到期等提示，未自动选中。请点击「选择节点」勾选要使用的节点。", "; they look like notices (traffic left, expiry), so none was ticked. Click Pick nodes and tick the ones to use."));
            else
                SetCheck(_lbJ1, true, L.T("订阅 ", "Subscription ") + SubHost + L.T("：已选 ", ": ") + _subPicked.Count + L.T(" 个节点（共 ", " of ") + _subAll.Count + L.T(" 个", " nodes picked") + unk + L.T("）", "") +
                    "\n" + Names(_subPicked, 3) +
                    L.T("\n优先使用第一个，其余可在「管理节点」中切换；ExitLock 会记住此订阅，之后在「管理节点」中更新。", "\nThe first is used, the others can be switched to in Nodes; ExitLock remembers the subscription, and Nodes refreshes it later."));
            _btnSubPick.Visible = true;
            _subRow.Visible = true;
        }

        void PickSubNodes()
        {
            if (_subAll == null) return;
            List<JumpNode> picked = SubscriptionPicker.Pick(this, _subAll, L.T("订阅：", "Subscription: ") + SubHost, _subPicked);
            if (picked == null || picked.Count == 0) return;
            _subPicked = picked;
            _jumps1 = new List<JumpNode>(picked);
            _installed = false;
            RenderSubHint();
            AutoPickMode();
            UpdateButtons();
        }

        void RetrySubscription()
        {
            if (_subUrl == null || _subFetching) return;
            _subGen++;
            _subAll = null;
            _subPicked = new List<JumpNode>();
            _subSource.Clear();
            _jumps1 = new List<JumpNode>();
            _installed = false;
            FetchSubscription();
        }

        /// <summary>
        /// 节点信息 can go on: a migration file, or the boxes (none of them unrecognized, none downloading); with
        /// the mode decided from them (the built-in core), a jump or a residential at least, else what the mode needs.
        /// </summary>
        bool NodesReady()
        {
            if (_imported != null) return true;
            if (_subFetching) return false;
            bool j1Ok = _tbJ1.Text.Trim().Length == 0 || _jumps1.Count > 0;
            bool j2Ok = _tbJ2.Text.Trim().Length == 0 || _j2 != null;
            bool resOk = _tbRes.Text.Trim().Length == 0 || _res != null;
            if (AutoModeOn) return j1Ok && j2Ok && resOk && (JumpList().Count > 0 || _res != null);
            return (!UsesResidential || _res != null) && (!UsesJumps || (_jumps1.Count > 0 && j2Ok));
        }

        /// <summary>After ProfileBuilder.Build named the jumps: the subscription's, by their name in the profile and there; null without one.</summary>
        SubscriptionEntry SubscriptionEntryNow()
        {
            if (!SubInUse) return null;
            var e = new SubscriptionEntry { Url = _subUrl, Checked = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
            if (_subUsage != null) { e.Usage = _subUsage; e.UsageAt = e.Checked; }
            foreach (JumpNode n in _subPicked)
            {
                string source;
                if (!_subSource.TryGetValue(n, out source)) source = n.Name;
                e.Nodes.RemoveAll(x => x.Key == n.Name);
                e.Nodes.Add(new KeyValuePair<string, string>(n.Name, source));
            }
            return e;
        }

        /// <summary>
        /// Installed: the subscription the jumps came from is remembered for 管理节点's refresh (as its own import
        /// does), and what is remembered keeps only the jumps the new profile has.
        /// </summary>
        void RememberSubscriptions()
        {
            string yaml = _builtYaml;
            SubscriptionEntry sub = _subEntry;
            _builtYaml = null;
            _subEntry = null;
            if (yaml == null) return;
            try
            {
                List<SubscriptionEntry> all = SubscriptionSync.Read();
                if (sub != null) SubscriptionSync.Merge(all, new[] { sub });
                SubscriptionSync.Prune(all, new ProfileEditor("wizard.yaml", new UTF8Encoding(false).GetBytes(yaml)));
                SubscriptionSync.Write(all);
                if (sub != null) App.Log("wizard: subscription remembered (" + sub.Nodes.Count + " jumps)");
            }
            catch (Exception e) { App.Log("wizard subscriptions: " + e.Message); }
        }
    }
}

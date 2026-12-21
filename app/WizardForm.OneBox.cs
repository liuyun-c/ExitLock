using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ExitLock
{
    sealed partial class WizardForm
    {
        // ------------------------------------------------------------ 一个框就能用
        //
        // 节点信息 opens with one box above the others: everything pasted into it at once (share links, a
        // subscription address or one-click import link, residential proxies, the words of a chat message
        // around them) is sorted into 跳板 1 / 跳板 2 / 住宅 (OneBox.Sort), so the mode, the subscription's
        // download and the checks go on as if they were typed there. More residentials than one go into
        // the profile as spare exits. Once the core is up, before protection is turned on, the ways out are
        // compared through the core (LinePicker) and the steadiest goes first.

        TextBox _tbAll;
        StatusLine _lbAll;
        string _allRaw;                  // the text pasted, lines and all (the box shows it on one line)
        string _allJ1, _allJ2, _allRes;  // what the one box put into the boxes (replaced while they still hold it)
        List<Residential> _spareExits = new List<Residential>();
        bool _linesPicked, _linesPicking;
        DateTime _setupInstalledAt;

        Control BuildOneBox()
        {
            Section all = Card(L.T("一次粘贴全部节点", "Paste every node at once"),
                L.T("可将跳板链接、订阅地址与住宅代理一并粘贴到此处，ExitLock 会自动填入下方对应的输入框；也可粘贴包含这些内容的整段文字。安装后将自动比较各条线路并选用最稳定的一条。",
                    "Paste jump links, subscription addresses and residential proxies here together, and ExitLock fills them into the matching boxes below; a whole message containing them works too. Once installed, the lines are compared and the most stable one is used."));
            _tbAll = Input(all, L.T("粘贴全部节点信息", "Paste all your node details"));
            _lbAll = Hint(all);
            _tbAll.KeyDown += (s, e) =>
            {
                bool paste = (e.Control && e.KeyCode == Keys.V) || (e.Shift && e.KeyCode == Keys.Insert);
                if (!paste) return;
                string clip;
                try { clip = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
                catch (System.Runtime.InteropServices.ExternalException) { return; }
                if (clip == null || clip.Trim().IndexOfAny(new[] { '\r', '\n' }) < 0) return;
                e.SuppressKeyPress = true;
                e.Handled = true;
                _allRaw = clip;
                _tbAll.Text = WizardLinks.OneLine(clip);
            };
            _tbAll.TextChanged += (s, e) => OnOneBox();
            return all;
        }

        /// <summary>The one box changed: its pieces into the boxes (only the ones still empty or holding its last fill).</summary>
        void OnOneBox()
        {
            string text = _tbAll.Text;
            if (_allRaw != null && WizardLinks.OneLine(_allRaw) != text) _allRaw = null; // typed over: the box's own text
            OneBoxResult r = OneBox.Sort(_allRaw ?? text);
            if (text.Trim().Length == 0 || r.Empty)
            {
                if (text.Trim().Length == 0) _lbAll.Set(null, "");
                else SetCheck(_lbAll, false, L.T("未找到跳板链接、订阅地址或住宅代理", "No jump link, subscription address or residential proxy was found"));
                Fill(_tbJ1, ref _allJ1, "");
                Fill(_tbJ2, ref _allJ2, "");
                Fill(_tbRes, ref _allRes, "");
                _spareExits = new List<Residential>();
                return;
            }
            Fill(_tbJ1, ref _allJ1, r.J1Text);
            Fill(_tbJ2, ref _allJ2, r.J2Text);
            Fill(_tbRes, ref _allRes, r.ResText);
            _spareExits = r.ExtraResidentials;
            _linesPicked = false;
            if (r.Unknown.Count > 0) _lbAll.Set(Mark.Warn, r.Summary);
            else SetCheck(_lbAll, true, r.Summary);
            App.Log("wizard: one box: " + (r.Subscription != null ? 1 : 0) + " subscription, " + r.Jumps.Count + " links, " +
                    r.Residentials.Count + " residentials, " + r.Unknown.Count + " not recognized, " + r.Skipped + " words skipped");
        }

        /// <summary>Puts <paramref name="value"/> into a box that is empty or still holds what the one box put there last.</summary>
        static void Fill(TextBox box, ref string last, string value)
        {
            string now = box.Text.Trim();
            if (now.Length > 0 && now != (last ?? "").Trim()) return; // typed by hand: left as it is
            last = value;
            if (box.Text != value) box.Text = value;
        }

        /// <summary>The residentials after the first one pasted: more exits in the profile (the first stays the one in use).</summary>
        string WithSpareExits(string yaml)
        {
            if (_spareExits.Count == 0) return yaml;
            try
            {
                var ed = new ProfileEditor(Path.Combine(Paths.DataDir, "guard-pending.yaml"), new UTF8Encoding(false).GetBytes(yaml));
                int added = 0;
                foreach (Residential r in _spareExits)
                {
                    try { ed.AddExit(r); added++; }
                    catch (InvalidOperationException e) { App.Log("wizard: a spare residential left out: " + e.Message); }
                }
                App.Log("wizard: " + added + " spare residential exit(s) added to the profile");
                return added > 0 ? ed.ToText() : yaml;
            }
            catch (Exception e)
            {
                App.Log("wizard: spare residentials not added: " + e.Message);
                return yaml;
            }
        }

        /// <summary>
        /// The core is ready: the first time, the ways out are compared before protection (true: wait for it; the
        /// next check goes on). Within the setup run's wait, only with time left for it.
        /// </summary>
        bool PickLinesFirst(bool setup)
        {
            if (_linesPicking) return true;
            if (_linesPicked || _imported != null || _preview) return false;
            string profile = CoreHost.BuiltinProfilePath;
            if (!File.Exists(profile)) { _linesPicked = true; return false; }
            int budget = 75;
            if (setup)
            {
                // setup_builtin.ps1 waits 180 s from the install for the word (600 s once told the rule sets are downloading)
                int limit = _setupRulesSent ? 600 : 180;
                int left = limit - (int)(DateTime.UtcNow - _setupInstalledAt).TotalSeconds - 30;
                budget = Math.Min(budget, left);
                if (budget < 20)
                {
                    App.Log("wizard: lines not compared: the setup run's wait is nearly over");
                    _linesPicked = true;
                    return false;
                }
            }
            _linesPicking = true;
            Phase(1, Mark.Wait, PhaseNames[1] + L.T("：内核已就绪，正在比较各条线路…", ": the core is ready, comparing the lines…"));
            ThreadPool.QueueUserWorkItem(_ =>
            {
                LinePick pick;
                try
                {
                    pick = LinePicker.Run(profile, TimeSpan.FromSeconds(budget), m =>
                    {
                        try { BeginInvoke((Action)(() => Phase(1, Mark.Wait, PhaseNames[1] + L.T("：", ": ") + m))); } catch (InvalidOperationException) { }
                    });
                }
                catch (Exception e) { pick = new LinePick { Error = e.Message }; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _linesPicking = false;
                        _linesPicked = true;
                        if (pick.Trials.Count > 0 || pick.Error != null)
                        {
                            App.Log("wizard: " + pick.Text);
                            _linesNote = pick.Text;
                        }
                    }));
                }
                catch (InvalidOperationException) { } // the wizard was closed
            });
            return true;
        }

        string _linesNote; // what the comparison found, shown with the core's step once protection goes on
    }
}

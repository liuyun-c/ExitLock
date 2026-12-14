using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ExitLock
{
    sealed partial class WizardForm
    {
        // ------------------------------------------------------------ the built-in core's fewer steps
        //
        // With the built-in core the wizard shows four steps: 欢迎 → 粘贴链接 → 安装并保护 → 完成.
        // The pages stay the same seven (their numbers too: the resume, the previews and the screenshots
        // use them), only the way through changes:
        //   - 连接方式 is skipped: the mode follows from what is pasted (jump + residential: chained; a
        //     jump only: direct through the jump; a residential only: residential only, with the warning
        //     that SOCKS5 is not encrypted). 「更改连接方式」 on 节点信息 opens it, and a mode picked
        //     there stays until 「改回自动判断」.
        //   - 安装内核 (page 3) runs the install, waits on the same page until the core passes the checks
        //     of 服务和 TUN (page 4, shown only on request: 「查看详细检查」), then turns protection on
        //     (deploy.ps1, as page 5 does) by itself. One UAC prompt: scripts\setup_builtin.ps1 runs
        //     core_install.ps1, waits for the wizard's word (the checks run here, unelevated), then runs
        //     deploy.ps1 (see SetupBuiltin below). Picked up after an earlier run (the core installed),
        //     and after a run that installed the core but did not turn protection on, protection is its
        //     own run (Deploy), one prompt too.
        // Clash Verge and the other clients keep all seven steps.

        static readonly string[] ExpressSteps = { L.T("欢迎", "Welcome"), L.T("粘贴链接", "Paste links"), L.T("安装并保护", "Install and protect"), L.T("完成", "Done") };
        static readonly string[] PhaseNames = { L.T("安装内置内核", "Install the built-in core"), L.T("等待内核就绪", "Wait for the core"), L.T("开启断网保护并验收", "Turn protection on and check it") };

        bool _modeExplicit;      // picked on 连接方式: the mode no longer follows the boxes
        // the one administrator run (setup_builtin.ps1): its two files while it runs, else null
        string _setupStage, _setupGo;
        DateTime _setupSince;    // UTC: a stage written before this is an earlier run's
        bool _setupInstalled, _setupGoSent, _closed;
        bool _setupStopped;      // 停止等待: "cancel" written, the run ends after the install
        bool _setupRulesSent;    // "rules" written: only the rule sets are missing, the run waits longer
        string _setupNote;       // the core check's line, before the install's
        Action _setupClean;      // the pending profile and core config deleted
        System.Windows.Forms.Timer _stageTimer;
        bool _waitReady;         // page 3: waiting for the core's checks, protection next by itself
        DateTime _waitSince;
        string _tunFirstFail;    // RenderTun: the first check that failed, with what to do
        FlatButton _p3Reinstall, _p3Detail, _p3Stop;
        Control _p3Phases;
        StatusLine[] _p3Lines;
        Section _modeBox;
        StatusLine _modeLine, _modeWarn;
        FlatButton _btnModeAuto;

        /// <summary>The built-in core: the fewer steps.</summary>
        bool Express { get { return _core == Core.Builtin; } }

        /// <summary>The mode follows from what is pasted.</summary>
        bool AutoModeOn { get { return Express && !_modeExplicit; } }

        /// <summary>The step of the fewer ones a page belongs to.</summary>
        static int ExpressStep(int page) { return page == 0 ? 0 : page <= 2 ? 1 : page <= 5 ? 2 : 3; }

        static string SideNote(bool express)
        {
            return express
                ? L.T("约需 3-5 分钟，期间将弹出\n一次管理员确认（UAC）", "About 3-5 minutes; Windows\nasks for approval (UAC)\nonce")
                : L.T("约需 5-10 分钟，期间将弹出\n数次管理员确认（UAC）", "About 5-10 minutes; Windows\nasks for approval (UAC)\na few times");
        }

        string StepTitle(int page)
        {
            if (!Express) return _stepNames[page];
            if (page == 2) return ExpressSteps[1];
            if (page == 3) return ExpressSteps[2];
            if (page == 4) return L.T("详细检查", "Detailed checks");
            return _stepNames[page]; // 连接方式 (from 更改), 开启保护 (after the detailed checks)
        }

        void ShowSteps()
        {
            _stepper.Visible = !Express;
            _stepperX.Visible = Express;
            _stepper.Current = _page == 6 && _deployed ? Steps.Length : _page;
            _stepperX.Current = _page == 6 && _deployed ? ExpressSteps.Length : ExpressStep(_page);
        }

        /// <summary>Page 3's button, as the messages name it.</summary>
        string InstallLabel
        {
            get
            {
                return !Express ? (_core == Core.Client ? L.T("识别内核", "Find the core") : L.T("检查并写入", "Check and write"))
                    : _installed ? L.T("开启保护", "Turn protection on") : L.T("安装并开启保护", "Install and protect");
            }
        }

        static string ModeText(Mode m)
        {
            return m == Mode.Chain ? L.T("链式代理（本机 → 跳板 → 住宅 → 网站）", "Chained (PC → jump → residential → site)")
                 : m == Mode.Direct ? L.T("只用住宅（本机 → 住宅 → 网站）", "Residential only (PC → residential → site)")
                 : L.T("只用跳板（本机 → 跳板 → 网站，不用住宅）", "Jump only (PC → jump → site, no residential)");
        }

        // ------------------------------------------------------------ 2. the mode from the boxes

        /// <summary>节点信息's boxes for the mode (both while it follows them), or none with a migration file.</summary>
        void ShowNodeBoxes()
        {
            bool auto = AutoModeOn;
            _jumpBox.Visible = (auto || UsesJumps) && _imported == null;
            _resBox.Visible = (auto || UsesResidential) && _imported == null;
            _lblJ1.Text = J1Label(auto);
            _resBox.Title = auto ? L.T("住宅 SOCKS5（可选）", "Residential SOCKS5 (optional)") : L.T("住宅 SOCKS5（必填）", "Residential SOCKS5 (required)");
        }

        Control BuildModeLine()
        {
            Section box = _modeBox = Card(L.T("连接方式", "Connection"));
            _modeLine = new StatusLine(box.ContentWidth) { AutoHide = false, Margin = Ui.Pad(0, 0, 0, 4) };
            _modeLine.Set(null, "");
            _modeWarn = new StatusLine(box.ContentWidth) { Margin = Ui.Pad(0, 4, 0, 4) };
            _modeWarn.Set(null, "");
            var change = Btn(L.T("更改连接方式…", "Change the mode…"), (s, e) => Go(1), ButtonKind.Ghost, Theme.GlyphSwitch);
            _btnModeAuto = Btn(L.T("改回自动判断", "Decide from the boxes again"), (s, e) =>
            {
                _modeExplicit = false;
                AutoPickMode();
                ShowNodeBoxes();
                RenderModeLine();
                UpdateButtons();
            }, ButtonKind.Ghost, Theme.GlyphUndo);
            change.Margin = Ui.Pad(0, 0, 8, 0);
            _btnModeAuto.Margin = Padding.Empty;
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Ui.Pad(0, 2, 0, 0) };
            row.Controls.Add(change);
            row.Controls.Add(_btnModeAuto);
            box.Add(_modeLine, _modeWarn, row);
            box.Visible = false;
            return box;
        }

        /// <summary>The built-in core, the mode not picked by hand: the mode that follows from the boxes.</summary>
        void AutoPickMode()
        {
            if (_tbJ1 == null || !AutoModeOn || _imported != null) return;
            switch (WizardLinks.AutoMode(JumpList().Count > 0, _res != null))
            {
                case "chain": if (_mode != Mode.Chain) PickMode(Mode.Chain); break;
                case "jump": if (_mode != Mode.Jump) PickMode(Mode.Jump); break;
                case "direct": if (_mode != Mode.Direct) PickMode(Mode.Direct); break;
            }
            if (_page == 2) RenderModeLine();
        }

        void RenderModeLine()
        {
            if (_modeBox == null) return;
            _modeBox.Visible = Express && _imported == null;
            if (!_modeBox.Visible) return;
            bool any = JumpList().Count > 0 || _res != null;
            if (!_modeExplicit && !any)
                _modeLine.Set(Mark.Info, L.T("将根据所填内容自动判断：跳板 + 住宅为链式代理；只有跳板为只用跳板；只有住宅为只用住宅。", "Decided from what you fill in: a jump and a residential make Chained; a jump alone, Jump only; a residential only, Residential only."));
            else
                _modeLine.Set(Mark.Info, (_modeExplicit ? L.T("已手动选择：", "Picked by hand: ") : L.T("根据所填内容：", "From what is filled in: ")) + ModeText(_mode));
            _btnModeAuto.Visible = _modeExplicit;
            string warn = "";
            Mark mark = Mark.Info;
            if (_mode == Mode.Direct && (any || _modeExplicit))
            {
                mark = Mark.Warn;
                warn = L.T("不经过跳板时，SOCKS5 本身不加密：账号密码和访问的域名会以明文经过本地网络，住宅服务商能看到真实 IP，跨境 SOCKS5 也更容易受到干扰、出现断流。", "Without a jump, SOCKS5 itself is not encrypted: the username, password and the domains you visit cross the local network in plain text, the residential provider sees your real IP, and cross-border SOCKS5 is more prone to interference and drops.") +
                       (_modeExplicit ? "" : L.T("建议同时填写跳板，将自动改为链式代理。", " Add a jump too, and it becomes Chained."));
            }
            else if (_mode == Mode.Jump && !_modeExplicit && any)
                warn = L.T("未填写住宅：网站看到的是跳板的 IP（通常为机房 IP）。之后获得住宅时，在「管理节点」中添加即可改为链式代理，无需重新部署。", "No residential: sites see the jump's IP (usually a datacenter IP). Once you have a residential, add it in Nodes to switch to Chained without setting up again.");
            _modeWarn.Set(warn.Length > 0 ? mark : Mark.None, warn);
        }

        // ------------------------------------------------------------ 3. install, ready, protection

        Control BuildPhases(int width)
        {
            var box = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Ui.Pad(0, 8, 0, 0), Visible = false };
            _p3Lines = new StatusLine[PhaseNames.Length];
            for (int i = 0; i < PhaseNames.Length; i++)
            {
                _p3Lines[i] = new StatusLine(width, Theme.Strong) { AutoHide = false, Indent = true, QuietTail = true, TailFont = Theme.Body, Margin = Ui.Pad(0, 3, 0, 3) };
                _p3Lines[i].Set(Mark.None, PhaseNames[i]);
                box.Controls.Add(_p3Lines[i]);
            }
            _p3Detail = Btn(L.T("查看详细检查", "See the checks in detail"), (s, e) => Go(4), ButtonKind.Ghost, Theme.GlyphDiagnostic);
            _p3Detail.Margin = Ui.Pad(0, 0, 8, 0);
            _p3Detail.Visible = false;
            // during the setup run's wait: stop it (the run ends after the install) and go back to the links
            _p3Stop = Btn(L.T("停止等待，修改链接", "Stop waiting, change links"), (s, e) => SetupStop(), ButtonKind.Secondary, Theme.GlyphCancel);
            _p3Stop.Margin = Padding.Empty;
            _p3Stop.Visible = false;
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = Ui.Pad(24, 2, 0, 0) };
            row.Controls.Add(_p3Detail);
            row.Controls.Add(_p3Stop);
            box.Controls.Add(row);
            _p3Phases = box;
            return box;
        }

        void Phase(int i, Mark mark, string text)
        {
            if (_p3Lines == null || i < 0 || i >= _p3Lines.Length) return;
            _p3Lines[i].Set(mark, text);
        }

        /// <summary>Page 3 shown: the steps as they stand (not while one runs).</summary>
        void RenderPhases()
        {
            _p3Phases.Visible = Express;
            if (!Express) { _p3Reinstall.Visible = false; return; }
            if (_busy || _waitReady) return;
            _p3Detail.Visible = false;
            _p3Stop.Visible = false;
            Phase(0, _installed ? Mark.Ok : Mark.None, PhaseNames[0] + (_installed && _resume != null ? L.T("（上次已完成）", " (done last time)") : ""));
            Phase(1, Mark.None, PhaseNames[1]);
            Phase(2, Mark.None, PhaseNames[2]);
        }

        /// <summary>The install starts (or starts again).</summary>
        void PhasesStart()
        {
            _installed = false;
            _waitReady = false;
            _p3Detail.Visible = false;
            _p3Stop.Visible = false;
            Phase(0, Mark.Wait, PhaseNames[0]);
            Phase(1, Mark.None, PhaseNames[1]);
            Phase(2, Mark.None, PhaseNames[2]);
        }

        /// <summary>Page 3's buttons for the built-in core: install (and go on), or, installed, protection; 重新安装 beside it.</summary>
        void Render3Button()
        {
            string t = InstallLabel;
            if (_p3Install.Text != t) _p3Install.Text = t;
            char g = _installed ? Theme.GlyphShield : Theme.GlyphDownload;
            if (_p3Install.Glyph != g) _p3Install.Glyph = g;
            _p3Install.Enabled = !_busy && !_waitReady;
            // an earlier run's install: its nodes are not in the boxes, so it cannot be done again from here
            _p3Reinstall.Visible = _installed && _resume == null && !_busy && !_waitReady;
        }

        /// <summary>Page 3's button.</summary>
        void Start3()
        {
            if (Express && _installed) StartReadyWait();
            else Install();
        }

        /// <summary>Installed: the core's checks every 3 seconds (RefreshTun), then protection by itself (<see cref="ReadyChecked"/>).</summary>
        void StartReadyWait()
        {
            if (_preview)
            {
                Run(ScriptAction.On(ModeArg, false, CoreArg), null);
                return;
            }
            RenderTunTexts(); // the built-in core's check names
            _waitReady = true;
            _waitSince = DateTime.Now;
            _p4FailSince = null;
            _p3Help.Visible = false;
            _p3Detail.Visible = false;
            Phase(0, Mark.Ok, PhaseNames[0] + (_resume != null ? L.T("（上次已完成）", " (done last time)") : ""));
            Phase(1, Mark.Wait, PhaseNames[1] + L.T("：正在检查…", ": checking…"));
            Phase(2, Mark.None, PhaseNames[2]);
            App.Log("wizard: built-in core installed, waiting for its checks before protection");
            UpdateButtons();
            _poll.Start();
            Poll();
        }

        /// <summary>
        /// The checks of 服务和 TUN, while page 3 waits (or page 4, during the one administrator run): all
        /// passed, protection starts: the run's word "go" (<see cref="SetupGo"/>), else its own run (deploy.ps1).
        /// </summary>
        void ReadyChecked(CoreCheck.Readiness r)
        {
            if (r.All)
            {
                bool setup = _setupStage != null;
                if (setup && !_setupGoSent && !SetupGo()) return; // not written: again at the next check
                _waitReady = false;
                if (_page == 3) _poll.Stop();
                _p3Detail.Visible = false;
                _p3Stop.Visible = false;
                _p3Help.Visible = false;
                Phase(1, Mark.Ok, PhaseNames[1] + L.T("：虚拟网卡已连接，外网测试通过，分流规则集已下载", ": the virtual adapter is up, the overseas test passed, the rule sets are in"));
                App.Log("wizard: the built-in core is ready, turning protection on" + (setup ? " (the setup run goes on)" : ""));
                if (setup)
                {
                    ShowDeploying();
                    if (_app != null) _app.BringForward(true); // its acceptance results are on the run's page
                }
                else Deploy();
                return;
            }
            // everything up but the rule sets: they are still downloading, and the run may wait longer for them
            if (_setupStage != null && _setupInstalled && !_setupGoSent && !_setupStopped && !_setupRulesSent &&
                r.Service && r.Tun && r.Port && r.Loaded && r.Egress && !r.Rules)
                SetupRules();
            int secs = (int)(DateTime.Now - _waitSince).TotalSeconds;
            Phase(1, secs >= 90 ? Mark.Warn : Mark.Wait, PhaseNames[1] + L.T("（已等待 ", " (waited ") + secs + L.T(" 秒）", " s)") +
                (string.IsNullOrEmpty(_tunFirstFail) ? "" : "\n" + _tunFirstFail));
            // the first download of the rule sets takes some tens of seconds: the details and the help only after a while
            _p3Detail.Visible = secs >= 20;
            _p3Stop.Visible = secs >= 20 && _setupStage != null && _setupInstalled && !_setupGoSent && !_setupStopped;
            _p3Help.Visible = secs >= 90;
        }

        // ------------------------------------------------------------ 3. one administrator run

        static string SetupStageFile { get { return Path.Combine(Paths.DataDir, "setup-stage.txt"); } }
        static string SetupGoFile { get { return Path.Combine(Paths.DataDir, "setup-go.txt"); } }

        /// <summary>
        /// setup_builtin.ps1's stage file ("installing", "installed" or "protecting", then the UTC ticks it
        /// was written at): the word, or null for anything else.
        /// </summary>
        internal static string ParseSetupStage(string text, out long ticks)
        {
            ticks = 0;
            if (string.IsNullOrEmpty(text)) return null;
            string[] parts = text.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return null;
            string word = parts[0];
            if (word != "installing" && word != "installed" && word != "protecting") return null;
            if (!long.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ticks) || ticks <= 0)
            {
                ticks = 0;
                return null;
            }
            return word;
        }

        static void DeleteQuietly(string path)
        {
            try { if (path != null && File.Exists(path)) File.Delete(path); } catch (Exception e) { App.Log("wizard: " + path + " not deleted: " + e.Message); }
        }

        /// <summary>
        /// The built-in core's install, its checks and protection with one administrator prompt
        /// (setup_builtin.ps1): the run installs the core and says so in its stage file (<see cref="ReadStage"/>),
        /// the wizard checks the core as <see cref="StartReadyWait"/> does and writes "go" once all pass, and
        /// the run turns protection on. Its end: <see cref="SetupDone"/>.
        /// </summary>
        void SetupBuiltin(string cfg, string path, string note, Action clean)
        {
            string stage = SetupStageFile, go = SetupGoFile;
            // an earlier run's words are not this one's (the run also dates its stage and takes no go from before the install)
            DeleteQuietly(stage);
            DeleteQuietly(go);
            _setupSince = DateTime.UtcNow;
            _setupInstalled = _setupGoSent = _setupStopped = _setupRulesSent = false;
            _setupNote = note;
            _setupClean = clean;
            _setupStage = stage;
            _setupGo = go;
            Status3(note + L.T("正在安装内置内核…", "Installing the built-in core…"), null);
            bool started = Run(ScriptAction.SetupBuiltin(cfg, path, ModeArg, stage, go), SetupDone);
            if (!started)
            {
                _setupStage = _setupGo = null;
                _setupClean = null;
                clean();
                FailInstall(L.T("无法开始安装：另一个操作仍在运行，请等待完成后再次点击「", "Cannot start the install: another task is still running. Wait for it, then click ") + InstallLabel + L.T("」。", " again."), false);
                return;
            }
            App.Log("wizard: setup run started (install, checks, protection with one administrator prompt)");
            if (_stageTimer == null)
            {
                _stageTimer = new System.Windows.Forms.Timer { Interval = 1000 };
                _stageTimer.Tick += (s, e) => ReadStage();
            }
            _stageTimer.Start();
        }

        /// <summary>Every second while the core installs: the run's stage file says installed, the checks start.</summary>
        void ReadStage()
        {
            if (_setupStage == null || _setupInstalled) { _stageTimer.Stop(); return; }
            string text = null;
            try { if (File.Exists(_setupStage)) text = File.ReadAllText(_setupStage, Encoding.UTF8); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            long ticks;
            string word = ParseSetupStage(text, out ticks);
            if (word == null || word == "installing" || ticks < _setupSince.Ticks) return;
            SetupInstalled(true);
        }

        /// <summary>The run installed the core: what the install's end did on its own (CoreInstall), then the checks.</summary>
        void SetupInstalled(bool wait)
        {
            _setupInstalled = true;
            if (_stageTimer != null) _stageTimer.Stop();
            if (_setupClean != null) { _setupClean(); _setupClean = null; }
            CoreHost.Refresh();
            _installed = true;
            if (_imported != null && !_carried) Backup.RestoreData(_imported);
            RememberSubscriptions();
            Status3(_setupNote + L.T("内置内核已安装并启动。", "The built-in core is installed and running."), true);
            App.Log("wizard: setup run: the built-in core is installed");
            UpdateButtons();
            if (wait)
            {
                StartReadyWait();
                // the run's page shows only its log while it waits: the checks, and why one fails, are here
                if (_app != null) _app.BringForward(false);
            }
        }

        /// <summary>All checks passed during the run: its word to go on to protection. False when it could not be written.</summary>
        bool SetupGo()
        {
            try { File.WriteAllText(_setupGo, "go", new UTF8Encoding(false)); }
            catch (Exception e)
            {
                App.Log("wizard: setup run: go not written: " + e.Message);
                return false;
            }
            _setupGoSent = true;
            return true;
        }

        /// <summary>
        /// Only the rule sets are missing (the core is up and the overseas test passed): the run is told, so it
        /// waits for their download longer than for the rest (setup_builtin.ps1's -DownloadSeconds).
        /// Not written: again at the next check.
        /// </summary>
        void SetupRules()
        {
            try { File.WriteAllText(_setupGo, "rules", new UTF8Encoding(false)); }
            catch (Exception e)
            {
                App.Log("wizard: setup run: rules not written: " + e.Message);
                return;
            }
            _setupRulesSent = true;
            App.Log("wizard: setup run: only the rule sets are missing, the run waits longer for them");
        }

        /// <summary>
        /// 停止等待，修改链接: the setup run's wait ends ("cancel", as closing the wizard writes it), and the run
        /// with it after the install (exit 20, <see cref="SetupDone"/>), so 上一步 leads back to the links.
        /// </summary>
        void SetupStop()
        {
            if (_setupStage == null || !_setupInstalled || _setupGoSent || _setupStopped) return;
            try { File.WriteAllText(_setupGo, "cancel", new UTF8Encoding(false)); }
            catch (Exception e)
            {
                App.Log("wizard: setup run: cancel not written: " + e.Message);
                return;
            }
            _setupStopped = true;
            _waitReady = false; // no "go" after this
            if (_page == 3) _poll.Stop();
            _p3Stop.Visible = false;
            Phase(1, Mark.Warn, PhaseNames[1] + L.T("：正在停止等待…", ": stopping the wait…"));
            App.Log("wizard: setup run: stopped waiting for the core (cancel written)");
            UpdateButtons();
        }

        /// <summary>
        /// The run's end. Not started (UAC) or the install failed: as the install's own run. Protection ran:
        /// as its own run (<see cref="DeployDone"/>). The core installed but protection not turned on (exit
        /// 20: not ready in time): 「开启保护」, its own run, the second administrator prompt only here.
        /// </summary>
        void SetupDone(int? code)
        {
            if (_stageTimer != null) _stageTimer.Stop();
            bool installed = _setupInstalled, goSent = _setupGoSent, stopped = _setupStopped;
            _setupStopped = false;
            _p3Stop.Visible = false;
            string stage = _setupStage, go = _setupGo;
            _setupStage = _setupGo = null;
            if (_setupClean != null) { _setupClean(); _setupClean = null; }
            DeleteQuietly(stage); // the elevated run deletes nothing in the user's folder: both go here
            DeleteQuietly(go);
            App.Log("wizard: setup run done code=" + (code.HasValue ? code.Value.ToString() : "none") + " installed=" + installed + " go=" + goSent);
            if (_closed || IsDisposed) return;
            CoreHost.Refresh();
            string note = _setupNote ?? "";
            if (code == null)
            {
                FailInstall(note + L.T("未开始：管理员确认（UAC）中未选择「是」。请再次点击「", "Not started: Yes was not chosen when Windows asked for approval (UAC). Click ") + InstallLabel + L.T("」。", " again."), false);
                return;
            }
            bool notProtected = code.Value == ScriptAction.SetupNotProtected;
            if ((goSent && !notProtected) || code.Value == 0)
            {
                if (!installed) SetupInstalled(false);
                DeployDone(code);
                return;
            }
            if (!installed && !notProtected)
            {
                FailInstall(note + L.T("安装失败（退出码 ", "The install failed (exit code ") + code.Value + L.T("）。执行窗口中有具体的错误信息，修正后请再次点击「", "). The run window has the details; fix it and click ") + InstallLabel + L.T("」。", " again."));
                return;
            }
            // installed, protection not on: its own run from here (another administrator prompt)
            if (!installed) SetupInstalled(false);
            _busy = false;
            _waitReady = false;
            if (_page == 3) _poll.Stop();
            _p5Deploy.Enabled = true;
            _p5Status.Set(null, "");
            Phase(0, Mark.Ok, PhaseNames[0]);
            if (stopped && notProtected)
            {
                // 停止等待: back to the links (上一步), or protection with the nodes as they are
                Phase(1, Mark.Warn, PhaseNames[1] + L.T("：已停止等待", ": stopped waiting") + (string.IsNullOrEmpty(_tunFirstFail) ? "" : "\n" + _tunFirstFail));
                Phase(2, Mark.None, PhaseNames[2] + L.T("：尚未开启。点击「上一步」修改链接后，再次点击「安装并开启保护」；不修改时，检查通过后点击「开启保护」。",
                                                         ": not on yet. Click Back to change the links, then click Install and protect again; to keep them, click Turn protection on once the checks pass."));
                _p3Detail.Visible = true;
                UpdateButtons();
                return;
            }
            Phase(1, Mark.Warn, PhaseNames[1] + (notProtected
                ? L.T("：在限定时间内检查仍未全部通过", ": the checks had not all passed in the time allowed")
                : L.T("：未完成（退出码 ", ": did not finish (exit code ") + code.Value + L.T("）", ")")) +
                (string.IsNullOrEmpty(_tunFirstFail) ? "" : "\n" + _tunFirstFail));
            Phase(2, Mark.Warn, PhaseNames[2] + L.T("：尚未开启。内核的检查全部通过后点击「开启保护」，将再次弹出管理员确认（UAC）；如需修改节点，点击「上一步」。",
                                                    ": not on yet. Once the core's checks pass, click Turn protection on; Windows asks for approval (UAC) again. To change the nodes, click Back."));
            _p3Detail.Visible = true;
            _p3Help.Visible = true;
            UpdateButtons();
        }

        /// <summary>The wizard closed during the run, before the word to go on: the run ends after the install (exit 20).</summary>
        void SetupCancel()
        {
            _closed = true;
            if (_stageTimer != null) { _stageTimer.Stop(); _stageTimer.Dispose(); _stageTimer = null; }
            if (_setupStage == null || _setupGoSent) return;
            try
            {
                File.WriteAllText(_setupGo, "cancel", new UTF8Encoding(false));
                App.Log("wizard: closed during the setup run: cancel written, protection is not turned on");
            }
            catch (Exception e) { App.Log("wizard: setup run: cancel not written: " + e.Message); }
        }

        /// <summary>Preview: page 3 installed and waiting for the core (the rule sets still missing), or protection failed.</summary>
        void PreviewPhases(bool failed)
        {
            _installed = true;
            Status3(L.T("内核校验通过。\n内置内核已安装并启动。", "The core check passed.\nThe built-in core is installed and running."), true);
            RenderTunTexts();
            if (failed)
            {
                Phase(0, Mark.Ok, PhaseNames[0]);
                Phase(1, Mark.Ok, PhaseNames[1] + L.T("：虚拟网卡已连接，外网测试通过，分流规则集已下载", ": the virtual adapter is up, the overseas test passed, the rule sets are in"));
                DeployDone(3);
                return;
            }
            _waitReady = true;
            _waitSince = DateTime.Now.AddSeconds(-25);
            Phase(0, Mark.Ok, PhaseNames[0]);
            RenderTun(new CoreCheck.Readiness { Gui = true, Service = true, Tun = true, Port = true, Loaded = true, Egress = true }, new List<string>());
            UpdateButtons();
        }
    }
}

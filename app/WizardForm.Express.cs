using System;
using System.Collections.Generic;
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
        //     (deploy.ps1, as page 5 does) by itself. Two UAC prompts, as before: the install's and
        //     protection's.
        // Clash Verge and the other clients keep all seven steps.

        static readonly string[] ExpressSteps = { L.T("欢迎", "Welcome"), L.T("粘贴链接", "Paste links"), L.T("安装并保护", "Install and protect"), L.T("完成", "Done") };
        static readonly string[] PhaseNames = { L.T("安装内置内核", "Install the built-in core"), L.T("等待内核就绪", "Wait for the core"), L.T("开启断网保护并验收", "Turn protection on and check it") };

        bool _modeExplicit;      // picked on 连接方式: the mode no longer follows the boxes
        bool _waitReady;         // page 3: waiting for the core's checks, protection next by itself
        DateTime _waitSince;
        string _tunFirstFail;    // RenderTun: the first check that failed, with what to do
        FlatButton _p3Reinstall, _p3Detail;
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
                ? L.T("约需 3-5 分钟，期间将弹出\n两次管理员确认（UAC）", "About 3-5 minutes; Windows\nasks for approval (UAC)\ntwice")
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
                 : L.T("直连（本机 → 跳板 → 网站，不用住宅）", "Direct (PC → jump → site, no residential)");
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
                _modeLine.Set(Mark.Info, L.T("将根据所填内容自动判断：跳板 + 住宅为链式代理；只有跳板为直连；只有住宅为只用住宅。", "Decided from what you fill in: a jump and a residential make Chained; a jump only, Direct; a residential only, Residential only."));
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
            _p3Detail.Margin = Ui.Pad(24, 2, 0, 0);
            _p3Detail.Visible = false;
            box.Controls.Add(_p3Detail);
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

        /// <summary>The checks of 服务和 TUN, while page 3 waits: all passed, protection (deploy.ps1) starts.</summary>
        void ReadyChecked(CoreCheck.Readiness r)
        {
            if (r.All)
            {
                _waitReady = false;
                _poll.Stop();
                _p3Detail.Visible = false;
                _p3Help.Visible = false;
                Phase(1, Mark.Ok, PhaseNames[1] + L.T("：虚拟网卡已连接，外网测试通过，分流规则集已下载", ": the virtual adapter is up, the overseas test passed, the rule sets are in"));
                App.Log("wizard: the built-in core is ready, turning protection on");
                Deploy();
                return;
            }
            int secs = (int)(DateTime.Now - _waitSince).TotalSeconds;
            Phase(1, secs >= 90 ? Mark.Warn : Mark.Wait, PhaseNames[1] + L.T("（已等待 ", " (waited ") + secs + L.T(" 秒）", " s)") +
                (string.IsNullOrEmpty(_tunFirstFail) ? "" : "\n" + _tunFirstFail));
            // the first download of the rule sets takes some tens of seconds: the details and the help only after a while
            _p3Detail.Visible = secs >= 20;
            _p3Help.Visible = secs >= 90;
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

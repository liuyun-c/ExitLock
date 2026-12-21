using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace ExitLock
{
    sealed partial class StatusForm
    {
        // ------------------------------------------------------------ 验收

        public void OpenAcceptancePage()
        {
            if (_acceptPage == null)
                _acceptPage = new CardPage(L.T("验收", "Acceptance"), L.T("逐项检查断网保护和防泄漏措施是否到位。结果和完整日志仅保存在本机。", "Checks one by one that protection and the leak guards are in place. The results and full logs stay on this PC.")) { Fill = FillAcceptance };
            else _acceptPage.Rebuild();
            Show(_acceptPage);
        }

        /// <summary>A run of the given key is open and not finished.</summary>
        bool RunBusy(string key)
        {
            var r = _runnerHost != null && !_runnerHost.IsDisposed ? _runnerHost.Form as RunnerForm : null;
            return r != null && r.Action.Key == key && r.Busy;
        }

        static int[] QuietTests { get { return RunnerForm.QuietTests; } }
        static int[] DisruptiveTests { get { return RunnerForm.DisruptiveTests; } }

        void FillAcceptance(FlowLayoutPanel col, int w)
        {
            bool scripts = Paths.ScriptsDir != null;

            LastRun r = LastRun.Read();
            var right = new List<Control>();
            if (r != null)
            {
                string log = r.LogPath;
                right.Add(Btn(L.T("查看日志", "View log"), ButtonKind.Ghost, Theme.GlyphLog, () => Shell.Open(log)));
            }
            bool busy = RunBusy("acceptance");
            FlatButton run = Btn(busy ? L.T("查看进度", "View progress") : L.T("运行", "Run"), ButtonKind.Primary, Theme.GlyphTasks, OpenAcceptance);
            run.Enabled = scripts;
            right.Add(run);
            var quiet = new Section(w, L.T("普通验收 1-9", "Acceptance 1-9"), null, right.ToArray());
            int cw = quiet.ContentWidth;
            quiet.Add(Ui.Text(L.T("不断网，通常不到 1 分钟，无需管理员权限。检查内核设置与分流规则、国内与海外出口、DNS、断网保护规则与自愈任务、海外 UDP（WebRTC、QUIC）及浏览器的 WebRTC 设置。", "The network stays up; usually under a minute, no administrator rights needed. Checks the core's settings and routing rules, the domestic and overseas exits, DNS, the protection filters and watchdog, overseas UDP (WebRTC, QUIC) and the browsers' WebRTC settings."),
                cw, Theme.Muted, Ui.Pad(0, 0, 0, 10)));
            FillRun(quiet, cw, r, QuietTests, L.T("尚未运行。点击右上角的「运行」开始。", "Not run yet. Click Run at the top right to start."));
            col.Controls.Add(quiet);

            // 外部回看: the user's own look-back site sees each way out of this PC from the outside
            var look = new Section(w, L.T("外部回看", "Look-back"), null,
                Btn(L.T("打开", "Open"), ButtonKind.Secondary, Theme.GlyphGlobe, () => LookbackForm.Open(this, _x)));
            look.Add(Ui.Text(L.T("使用自己的 Cloudflare 免费回看站，从外部检查普通连接、代理端口、直连 IPv6 和绕过 TUN 的直接连接各自显示的地址；在浏览器中打开还可检测 WebRTC。",
                                 "With a free Cloudflare look-back site of your own, see from outside which address the normal way, the proxy port, direct IPv6 and a connection around the TUN each show; opened in a browser it checks WebRTC too."),
                cw, Theme.Muted, Ui.Pad(0, 0, 0, 4)) );
            look.Add(Ui.Text(Lookback.Site.Length > 0 ? L.T("回看站：", "Look-back site: ") + new Uri(Lookback.Site).Host : L.T("尚未设置回看站。", "No look-back site yet."), cw, Theme.Muted, Ui.Pad(0, 0, 0, 4)));
            col.Controls.Add(look);

            LastRun d = LastRun.ReadDisruptive();
            right.Clear();
            if (d != null)
            {
                string log = d.LogPath;
                right.Add(Btn(L.T("查看日志", "View log"), ButtonKind.Ghost, Theme.GlyphLog, () => Shell.Open(log)));
            }
            bool dBusy = RunBusy("disruptive");
            FlatButton dRun = Btn(dBusy ? L.T("查看进度", "View progress") : L.T("运行…", "Run…"), ButtonKind.Secondary, Theme.GlyphTasks, () =>
            {
                if (RunBusy("disruptive")) Show(_runnerHost);
                else if (_app != null) _app.RunDisruptive(this);
            });
            dRun.Enabled = scripts; // it stops the built-in core and ends it
            right.Add(dRun);
            var hard = new Section(w, L.T("破坏性验收 1-3", "Disruptive acceptance 1-3"), null, right.ToArray()) { Margin = Padding.Empty };
            hard.Add(Ui.Text(L.T("模拟出口失效、内核停止、内核意外退出等故障，检查程序是否会绕过代理、使用真实 IP 联网，以及内核能否自动恢复。约需 2-5 分钟，期间短暂断网，每项结束后自动恢复，需要管理员确认。", "Causes faults on purpose (a dead exit, a stopped core, the core quitting unexpectedly) and checks that no program goes around the proxy with the real IP, and that the core comes back by itself. About 2-5 minutes; the network drops for short spells and comes back after each; needs administrator approval."),
                cw, Theme.Muted, Ui.Pad(0, 0, 0, 10)));
            FillRun(hard, cw, d, DisruptiveTests, L.T("尚未运行。也可以在部署向导的最后一步运行。", "Not run yet. The setup wizard's last step can run it too."));
            col.Controls.Add(hard);
        }

        /// <summary>The summary of one run (only the given tests), then each of those tests by name.</summary>
        void FillRun(Section s, int w, LastRun r, int[] numbers, string none)
        {
            List<TestResult> tests = r == null ? new List<TestResult>() : r.Tests.Where(t => numbers.Contains(t.Number)).ToList();
            if (r == null) s.Add(Line(w, Mark.None, none));
            else
            {
                int pass = tests.Count(t => t.State == "PASS"), fail = tests.Count(t => t.State == "FAIL");
                string[] skipped = tests.Where(t => t.State == "SKIP").Select(t => RunnerForm.TestLabel(t.Number).ToString()).ToArray();
                string when = When(r.Time);
                if (r.Running) s.Add(Line(w, Mark.Wait, L.T("正在运行…（" + when + " 开始）", "Running… (since " + when + ")")));
                else
                    s.Add(Line(w, fail > 0 ? Mark.Fail : r.Finished ? Mark.Ok : Mark.Warn,
                        when + " · " + L.T((fail > 0 ? "失败 " + fail + " 项，通过 " + pass + " 项" : "通过 " + pass + " 项") +
                                           (skipped.Length > 0 ? "，跳过第 " + string.Join("、", skipped) + " 项" : "") + (r.Finished ? "" : "（未运行完）"),
                                           (fail > 0 ? fail + " failed, " + pass + " passed" : pass + " passed") +
                                           (skipped.Length > 0 ? ", skipped " + string.Join(", ", skipped) : "") + (r.Finished ? "" : " (did not finish)"))));
            }
            s.Add(Divider(w));
            foreach (int n in numbers)
            {
                TestResult t = tests.FirstOrDefault(v => v.Number == n);
                string name = RunnerForm.TestName(n);
                int label = RunnerForm.TestLabel(n);
                string text = label + ". " + (name.Length > 0 ? name : L.T("第 " + label + " 项", "Check " + label));
                Mark m;
                if (t == null) { m = Mark.None; if (r != null && !r.Running) text += L.T("\n本次无结果", "\nNo result this time"); }
                else if (t.State == "PASS") m = Mark.Ok;
                else if (t.State == "FAIL") { m = Mark.Fail; if (t.Detail.Length > 0) text += "\n" + M(t.Detail); }
                else { m = Mark.Warn; text += L.T("\n跳过", "\nSkipped") + (t.Detail.Length > 0 ? L.T("：", ": ") + M(t.Detail) : ""); }
                StatusLine line = Line(w, m, text);
                line.Margin = Ui.Pad(0, 2, 0, 4);
                s.Add(line);
            }
        }

        /// <summary>The side bar's 验收 turns red while a run failed; the page follows new results.</summary>
        void DrawAcceptance()
        {
            LastRun r = LastRun.Read(), d = LastRun.ReadDisruptive();
            bool failed = (r != null && !r.Running && r.Tests.Any(t => t.State == "FAIL" && QuietTests.Contains(t.Number))) ||
                          (d != null && !d.Running && d.Tests.Any(t => t.State == "FAIL"));
            Color tint = failed ? Theme.Bad : Theme.Muted;
            if (_navAccept.Tint != tint) { _navAccept.Tint = tint; _navAccept.Invalidate(); }
            string key = RunKey(r) + "#" + RunKey(d) + "#" + _hideIps + RunBusy("acceptance") + RunBusy("disruptive") + (Paths.ScriptsDir != null);
            if (key == _runShown) return;
            _runShown = key;
            if (_acceptPage != null && _current == _acceptPage) _acceptPage.Rebuild();
        }

        static string RunKey(LastRun r)
        {
            return r == null ? "none" : r.LogPath + "|" + r.Finished + "|" + r.Running + "|" + string.Join(",", r.Tests.Select(t => t.Number + t.State));
        }

        // ------------------------------------------------------------ 记录

        /// <summary>连接: the core's connections per program, and 查询网址.</summary>
        public void OpenConnections()
        {
            if (_connsView == null || _connsView.Page.IsDisposed) _connsView = new ConnectionsView(M);
            Show(_connsView.Page);
        }

        public void PreviewTrace(string input) { if (_connsView != null) _connsView.PreviewTrace(input); }

        public void OpenRecords() { OpenRecords(null); }

        /// <summary>记录, at <paramref name="day"/> when given (previews).</summary>
        public void OpenRecords(DateTime? day)
        {
            if (day.HasValue) _recDay = day.Value.Date;
            if (_recordsPage == null)
                _recordsPage = new CardPage(L.T("记录", "Records"), L.T("最近 30 天断网保护的状态和每天的事件，仅保存在本机。", "Protection over the last 30 days, and what happened each day. Kept on this PC only.")) { Fill = FillRecords };
            else _recordsPage.Rebuild();
            Show(_recordsPage);
        }

        /// <summary>
        /// 保护报告: the guard service's ledger over the last 30 days as one page in the browser (Ledger.cs).
        /// </summary>
        void OpenProtectionReport()
        {
            string path;
            try { path = Ledger.WriteReport(Paths.GuardDir, DateTime.Now); }
            catch (Exception e)
            {
                Dialog.Show(this, L.T("未能生成保护报告：", "Could not make the protection report: ") + e.Message, "ExitLock");
                return;
            }
            if (path == null)
            {
                Dialog.Show(this, L.T("尚无保护记录。保护记录由守护服务写入，安装或升级到此版本后开始记录。", "There is no protection record yet. The guard service writes it, from the install of or update to this version on."), "ExitLock");
                return;
            }
            Shell.Open(path);
        }

        void FillRecords(FlowLayoutPanel col, int w)
        {
            // the 30 days, one at a time: when it was protected, cut off, leaking; how often the exit IP changed
            var hist = new Section(w, L.T("保护记录", "Protection record"), L.T("绿色：保护中；橙色：断网（保护生效，未泄漏 IP）；红色：IP 泄漏；灰色：ExitLock 未运行或电脑处于睡眠状态。点击日期可查看当天的时间轴和事件。", "Green is protected, orange is cut off (protection worked, the IP did not leak), red is an IP leak, gray is ExitLock not running or the PC asleep. Click a day for its timeline and events; hover over the bar for the times."),
                Btn(L.T("保护报告", "Protection report"), ButtonKind.Ghost, Theme.GlyphChart, OpenProtectionReport));
            _recHistory = new HistoryView(hist.ContentWidth);
            _recHistory.Pick(_recDay);
            _recHistory.DayPicked += d => PickRecordDay(d, _recHistory);
            hist.Add(_recHistory);
            col.Controls.Add(hist);

            // that day's events, newest first
            _recEventsCard = new Section(w, EventsTitle(_recDay));
            _recEvents = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            // a busy day scrolls inside the card instead of making the page long
            _recEventsView = new CardScroll(_recEvents) { Width = _recEventsCard.ContentWidth, Height = Ui.Px(40), Margin = Padding.Empty };
            _recEventsCard.Add(_recEventsView);
            _recEventsScroll = false;
            col.Controls.Add(_recEventsCard);
            _recShown = null;
            FillEvents(true);

            // what the protection stopped, per program (the watchdog writes it once a minute)
            FlatButton toDirect = Btn(L.T("设为直连…", "Go direct…"), ButtonKind.Ghost, Theme.GlyphApps, OpenDirectPage);
            toDirect.Margin = Padding.Empty;
            var blocked = new Section(w, L.T("断网保护拦截", "Stopped by protection"),
                L.T("最近 30 天被断网保护拦下的连接，按程序汇总。这些程序曾尝试绕过代理、直接使用真实 IP 联网。", "Connections protection stopped over the last 30 days, per program: these programs tried to go around the proxy with the real IP."),
                toDirect);
            _recBlocked = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            blocked.Add(_recBlocked);
            col.Controls.Add(blocked);
            _recBlockedShown = null;
            FillBlocked(blocked.ContentWidth);

            // how the exit did: the daily median time of the exit checks, and how many failed
            var quality = new Section(w, L.T("出口质量", "Exit quality"),
                L.T("断网保护开启时，每分钟经跳板和住宅访问一次海外网站，记录耗时和是否成功。点击日期可查看当天的事件。", "While protection is on, an overseas site is opened through the jump and the residential once a minute; how long it took and whether it worked are kept. Click a day for its events."));
            _recQuality = new QualityView(quality.ContentWidth);
            _recQuality.Pick(_recDay);
            _recQuality.DayPicked += d => PickRecordDay(d, _recQuality);
            quality.Add(_recQuality);
            col.Controls.Add(quality);

            // AI 出口一致性: how many exits each AI service saw in 30 days (masked addresses only)
            var aiExits = new Section(w, L.T("AI 出口一致性", "AI exit consistency"),
                L.T("各 AI 服务最近 30 天使用的出口数量及变更次数。仅记录打码后的地址（例如 203.0.113.*），只保存在本机。账号频繁从新地点登录更容易触发验证或封禁。", "The exits each AI service saw over the last 30 days: how many, and how often they changed. Only masked addresses are kept (203.0.113.*, for one), on this PC only. An account that keeps signing in from new places is more likely to be challenged or blocked."));
            _recAiExits = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            aiExits.Add(_recAiExits);
            col.Controls.Add(aiExits);
            _recAiExitsWidth = aiExits.ContentWidth;
            _recAiExitsShown = null;
            FillAiExits();

            // how much went through the residentials (their plans are often by traffic)
            var traffic = new Section(w, L.T("住宅流量", "Residential traffic"),
                L.T("ExitLock 运行时，每 2 秒统计一次经过住宅出口的连接流量（上传与下载合计），为估算值，以服务商的数据为准。", "While ExitLock runs, the traffic of the connections through the residential exits (up and down together) is counted every 2 seconds: an estimate; the provider's figure is what counts."));
            _recTraffic = new TrafficView(traffic.ContentWidth);
            _recTraffic.Pick(_recDay);
            _recTraffic.DayPicked += d => PickRecordDay(d, _recTraffic);
            traffic.Add(_recTraffic);
            col.Controls.Add(traffic);

            // the files they come from
            var raw = new Section(w, L.T("原始日志", "Raw logs"), L.T("供排查问题时参考。", "For troubleshooting; mostly for whoever helps you.")) { Margin = Padding.Empty };
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, MaximumSize = new Size(raw.ContentWidth, 0), Margin = Padding.Empty };
            var files = new[]
            {
                Tuple.Create(L.T("ExitLock 日志", "ExitLock log"), App.LogPath, Theme.GlyphLog),
                Tuple.Create(L.T("自愈任务日志", "Watchdog log"), Records.WatchdogLog, Theme.GlyphLog),
                Tuple.Create(L.T("拦截记录", "Blocked log"), Records.BlockedLog, Theme.GlyphLog),
                Tuple.Create(L.T("出口质量记录", "Exit quality log"), Quality.LogPath, Theme.GlyphLog),
                Tuple.Create(L.T("AI 出口记录（已打码）", "AI exit log (masked)"), AiExits.LogPath, Theme.GlyphLog),
                Tuple.Create(L.T("住宅流量记录", "Residential traffic log"), Traffic.FilePath, Theme.GlyphLog),
                Tuple.Create(L.T("验收和操作记录", "Acceptance and task logs"), Paths.RunsDir, Theme.GlyphFolder),
                Tuple.Create(L.T("内置内核安装日志", "Built-in core install log"), Path.Combine(Paths.GuardDir, "core-install.log"), Theme.GlyphLog),
            };
            foreach (var f in files)
            {
                string path = f.Item2;
                FlatButton b = Btn(f.Item1, ButtonKind.Secondary, f.Item3, () => Shell.Open(path));
                b.Margin = Ui.Pad(0, 0, 8, 8);
                b.Enabled = _app != null && (File.Exists(path) || Directory.Exists(path));
                buttons.Controls.Add(b);
            }
            raw.Add(buttons);
            col.Controls.Add(raw);
        }

        FlowLayoutPanel _recBlocked;
        string _recBlockedShown;
        QualityView _recQuality;
        FlowLayoutPanel _recAiExits;
        int _recAiExitsWidth;
        string _recAiExitsShown; // what the card shows now: drawn again only when it changes

        /// <summary>记录 → AI 出口一致性: a line per AI service on in 设置.</summary>
        void FillAiExits()
        {
            if (_recAiExits == null || _recAiExits.IsDisposed) return;
            List<AiExitSeen> lines = AiExits.Read();
            DateTime now = DateTime.UtcNow;
            var rows = new List<Tuple<Mark, string>>();
            foreach (AiService a in AiService.Watched)
            {
                Mark m;
                string t = AiExits.Text(AiExits.Summarize(lines, a, now), out m);
                rows.Add(Tuple.Create(m, a.Name + L.T("：", ": ") + t));
            }
            if (rows.Count == 0) rows.Add(Tuple.Create(Mark.None, L.T("设置中未开启任何 AI 服务", "No AI service is on in Settings")));
            string key = string.Join("\n", rows.Select(r => r.Item1 + r.Item2));
            if (key == _recAiExitsShown) return;
            _recAiExitsShown = key;
            _recAiExits.SuspendLayout();
            foreach (Control c in _recAiExits.Controls.Cast<Control>().ToList()) c.Dispose();
            _recAiExits.Controls.Clear();
            foreach (var r in rows)
            {
                var line = new StatusLine(_recAiExitsWidth) { QuietTail = true, Margin = Ui.Pad(0, 2, 0, 6) };
                line.Set(r.Item1, r.Item2);
                _recAiExits.Controls.Add(line);
            }
            _recAiExits.ResumeLayout();
        }
        TrafficView _recTraffic;
        int _recBlockedWidth;

        /// <summary>A day picked in one of the 记录 charts: the others and the events follow it.</summary>
        void PickRecordDay(DateTime d, Control from)
        {
            _recDay = d;
            if (from != _recHistory && _recHistory != null && !_recHistory.IsDisposed) _recHistory.Pick(d);
            if (from != _recQuality && _recQuality != null && !_recQuality.IsDisposed) _recQuality.Pick(d);
            if (from != _recTraffic && _recTraffic != null && !_recTraffic.IsDisposed) _recTraffic.Pick(d);
            FillEvents(true);
        }

        /// <summary>The 拦截 card: the programs stopped most often, again when the log changed.</summary>
        void FillBlocked(int w)
        {
            if (_recBlocked == null || _recBlocked.IsDisposed) return;
            _recBlockedWidth = w;
            List<BlockedApp> top = Records.BlockedTop(30);
            LocalState l = _l;
            string key = _hideIps + "#" + (l != null && l.Deployed) + (l != null && l.HelpersOutdated) + "#" +
                         string.Join("|", top.Take(8).Select(x => x.App + "/" + x.Count + "/" + x.Last.Ticks + "/" + x.Sample));
            if (key == _recBlockedShown) return;
            _recBlockedShown = key;
            _recBlocked.SuspendLayout();
            foreach (Control c in _recBlocked.Controls.Cast<Control>().ToArray()) c.Dispose();
            _recBlocked.Controls.Clear();
            if (top.Count == 0)
            {
                string none =
                    l != null && !l.Deployed ? L.T("尚未部署。", "Not set up yet.") :
                    l != null && l.HelpersOutdated ? L.T("自愈任务更新后开始记录。请在概览中点击「更新自愈任务」。", "Recording starts once the watchdog is updated: click Update the watchdog on the overview.") :
                    L.T("最近 30 天没有连接被拦截。", "Nothing was stopped in the last 30 days.");
                _recBlocked.Controls.Add(Line(w, Mark.None, none));
            }
            foreach (BlockedApp a in top.Take(8))
            {
                string last = a.Last.Date == DateTime.Today ? a.Last.ToString("HH:mm") : a.Last.ToString(L.T("M月d日 HH:mm", "MMM d HH:mm"), L.English ? System.Globalization.CultureInfo.InvariantCulture : System.Globalization.CultureInfo.CurrentCulture);
                _recBlocked.Controls.Add(Line(w, Mark.Info,
                    Records.AppLabel(a.App) + L.T(" · " + a.Count + " 次", " · " + a.Count + (a.Count == 1 ? " time" : " times")) +
                    "\n" + L.T("最近一次 ", "Last ") + last + L.T("，目标 ", ", to ") + M(a.Sample) + (a.Days > 1 ? L.T("，共 " + a.Days + " 天", ", on " + a.Days + " days") : "")));
            }
            if (top.Count > 8)
                _recBlocked.Controls.Add(Line(w, Mark.None, L.T("另有 " + (top.Count - 8) + " 个程序，完整内容见下面的「拦截记录」。", (top.Count - 8) + " more programs: see Blocked log below.")));
            _recBlocked.ResumeLayout(true);
        }

        static string EventsTitle(DateTime day)
        {
            if (day == DateTime.Today) return L.T("今天的事件", "Today's events");
            if (day == DateTime.Today.AddDays(-1)) return L.T("昨天的事件", "Yesterday's events");
            return L.English ? "Events on " + HistoryView.DayName(day) : HistoryView.DayName(day) + "的事件";
        }

        /// <summary>The picked day's events, again when they changed (or always, <paramref name="force"/>).</summary>
        void FillEvents(bool force)
        {
            if (_recEvents == null || _recEvents.IsDisposed) return;
            List<RecordEvent> events = Records.Day(_recDay);
            string key = _recDay.Ticks + "#" + _hideIps + "#" + string.Join("|", events.Select(e => e.Time.Ticks + "/" + e.Mark + "/" + e.Text + "/" + e.Detail));
            if (!force && key == _recShown) return;
            _recShown = key;
            _recEventsCard.Title = EventsTitle(_recDay);
            // At most about 8 events in view; more scroll, and the rows then leave room for the scroll bar.
            int max = Ui.Px(380);
            int content = BuildEvents(events, EventsWidth());
            if ((content > max) != _recEventsScroll)
            {
                _recEventsScroll = content > max;
                content = BuildEvents(events, EventsWidth());
            }
            _recEventsView.Height = Math.Min(content, max);
            _recEventsView.Offset = 0;
        }

        int EventsWidth() { return _recEventsCard.ContentWidth - (_recEventsScroll ? CardScroll.BarWidth : 0); }

        /// <summary>The events as rows <paramref name="w"/> wide; their height.</summary>
        int BuildEvents(List<RecordEvent> events, int w)
        {
            _recEvents.SuspendLayout();
            foreach (Control c in _recEvents.Controls.Cast<Control>().ToArray()) c.Dispose();
            _recEvents.Controls.Clear();
            if (events.Count == 0)
                _recEvents.Controls.Add(Line(w, Mark.None, _recDay == DateTime.Today ? L.T("今天暂无事件。", "Nothing yet today.") : L.T("当天无记录：ExitLock 未运行，或电脑处于关机、睡眠状态。", "No record that day: ExitLock was not running, or the PC was off or asleep.")));
            const int most = 200;
            foreach (RecordEvent e in events.Take(most)) _recEvents.Controls.Add(EventRow(e, w));
            if (events.Count > most)
                _recEvents.Controls.Add(Line(w, Mark.None, L.T("还有 " + (events.Count - most) + " 条更早的事件没有显示，完整内容见下面的原始日志。", (events.Count - most) + " earlier events are not shown; the raw logs below have them all.")));
            _recEvents.ResumeLayout(true);
            return _recEvents.GetPreferredSize(Size.Empty).Height;
        }

        /// <summary>One event: its time, a mark and what happened (details in gray under it), and 日志 for a script run.</summary>
        Control EventRow(RecordEvent e, int w)
        {
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Ui.Pad(0, 3, 0, 7) };
            int tw = TextRenderer.MeasureText("00:00", Theme.Body).Width + Ui.Px(16);
            row.Controls.Add(new Label { Text = e.Time.ToString("HH:mm"), AutoSize = false, Width = tw, Height = Ui.Px(20), Font = Theme.Body, ForeColor = Theme.Muted, Margin = Padding.Empty, TextAlign = ContentAlignment.TopLeft });
            FlatButton log = null;
            if (e.LogPath != null)
            {
                string path = e.LogPath;
                log = Btn(L.T("日志", "Log"), ButtonKind.Ghost, Theme.GlyphLog, () => Shell.Open(path));
                // as tall as the text line, so the row does not grow
                log.AutoSize = false;
                log.Font = Theme.Small;
                log.Padding = Ui.Pad(8, 0, 8, 0);
                log.Size = new Size(log.GetPreferredSize(Size.Empty).Width, Ui.Px(22));
                log.Margin = Ui.Pad(8, 0, 0, 0);
                log.Enabled = _app != null;
            }
            var line = new StatusLine(w - tw - (log != null ? log.Width + Ui.Px(8) : 0)) { AutoHide = false, QuietTail = true, TailFont = Theme.Small, Indent = true, Margin = Padding.Empty };
            line.Set(e.Mark, M(e.Text) + (e.Detail.Length > 0 ? "\n" + M(e.Detail) : ""));
            row.Controls.Add(line);
            if (log != null) row.Controls.Add(log);
            return row;
        }

        /// <summary>记录 follows new states and runs while it is shown.</summary>
        void DrawRecords()
        {
            if (_recordsPage == null || _current != _recordsPage || _recHistory == null || _recHistory.IsDisposed) return;
            _recHistory.RefreshDays();
            FillEvents(false);
            FillBlocked(_recBlockedWidth);
            if (_recQuality != null && !_recQuality.IsDisposed) _recQuality.RefreshDays();
            FillAiExits();
            if (_recTraffic != null && !_recTraffic.IsDisposed) _recTraffic.RefreshDays();
        }

        // ------------------------------------------------------------ 遇到问题: 断网了怎么办, 导出诊断包

        public void OpenHelp()
        {
            if (_helpPage == null)
                _helpPage = new CardPage(L.T("遇到问题", "Help"), L.T("开启 ExitLock 后完全无法上网时，请按顺序尝试 1-4；其他问题请导出诊断包，发送给协助排查的人员。", "If you cannot get online at all with ExitLock on, try 1-4 in order. For anything else, export diagnostics and send them to whoever helps you.")) { Fill = FillHelp };
            else _helpPage.Rebuild();
            Show(_helpPage);
        }

        /// <summary>遇到问题, scrolled to 导出诊断包; with <paramref name="exportNow"/> it exports one right away.</summary>
        public void OpenDiagnostics(bool exportNow)
        {
            OpenHelp();
            if (exportNow) ExportDiagnostics();
            else _helpPage.ScrollToEnd();
        }

        /// <summary>
        /// Writes the zip in the background (it reads the firewall, the adapters and the logs, which can
        /// take seconds): the button reads 正在导出… meanwhile, and the result shows once it is done.
        /// </summary>
        void ExportDiagnostics()
        {
            if (_diagBusy) return;
            if (_app == null)
            {
                _diagZip = "ExitLock-diagnostics-preview.zip";
                _diagError = null;
                _helpPage.Rebuild();
                _helpPage.ScrollToEnd(); // the result is at the bottom
                return;
            }
            _diagBusy = true;
            _helpPage.Rebuild();
            _helpPage.ScrollToEnd();
            TrayApp app = _app;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                string zip = null, error = null;
                try { zip = app.ExportDiagnosticsZip(); }
                catch (Exception e)
                {
                    App.Log("diagnostics failed: " + e);
                    error = e.Message;
                }
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke(new Action(() =>
                    {
                        _diagBusy = false;
                        _diagZip = zip;
                        _diagError = error;
                        if (_helpPage == null || _helpPage.IsDisposed) return;
                        _helpPage.Rebuild();
                        _helpPage.ScrollToEnd(); // the result is at the bottom
                    }));
                }
                catch (InvalidOperationException) { } // the window went away meanwhile
            });
        }

        void FillDiagnostics(FlowLayoutPanel col, int w)
        {
            var what = new Section(w, L.T("导出诊断包", "Export diagnostics")) { Margin = Padding.Empty };
            int cw = what.ContentWidth;
            what.Add(Ui.Text(L.T("可将诊断包发送给协助排查的人员，或附在 GitHub Issues 中。诊断包包含断网保护规则、防火墙、TUN、内置内核和自愈任务的状态，出口检测结果，以及最近的验收和操作日志。", "When something is wrong, send the diagnostics to whoever helps you, or attach them to a GitHub issue. They hold the state of the protection filters, firewall, TUN, built-in core and watchdog, the exit checks, and the logs of the latest acceptance runs and tasks."),
                cw, Theme.Text, Ui.Pad(0, 0, 0, 6)));
            what.Add(Ui.Text(L.T("诊断包不含节点配置，密码、节点地址和用户名均已替换，公网 IP 仅保留前两段。发送前可解压查看。", "They hold no node settings: passwords, node addresses and usernames are replaced, and public IPs keep only their first two parts. You can unpack them and look before sending."),
                cw, Theme.Muted, Ui.Pad(0, 0, 0, 12)));
            if ((_diagZip != null || _diagError != null) && !_diagBusy)
            {
                var c = new Callout(cw);
                if (_diagZip != null) c.Set(Mark.Ok, L.T("已保存到桌面：", "Saved to the Desktop: ") + Path.GetFileName(_diagZip));
                else c.Set(Mark.Fail, L.T("导出失败：", "Export failed: ") + _diagError);
                what.Add(c);
            }
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = Padding.Empty };
            FlatButton export = Btn(_diagBusy ? L.T("正在导出…", "Exporting…") : _diagZip == null ? L.T("导出到桌面", "Export to Desktop") : L.T("再导出一份", "Export again"),
                ButtonKind.Primary, Theme.GlyphPackage, ExportDiagnostics);
            export.Enabled = !_diagBusy;
            row.Controls.Add(export);
            if (_diagZip != null && !_diagBusy)
            {
                string zip = _diagZip;
                row.Controls.Add(Btn(L.T("在文件夹中显示", "Show in folder"), ButtonKind.Secondary, Theme.GlyphFolder, () => Shell.RevealInExplorer(zip)));
                row.Controls.Add(Btn(L.T("打开 GitHub Issues", "Open GitHub Issues"), ButtonKind.Ghost, Theme.GlyphLink, () => Shell.Open(Paths.RepoUrl + "/issues")));
            }
            foreach (Control b in row.Controls) b.Margin = Ui.Pad(0, 0, 8, 0);
            what.Add(row);
            col.Controls.Add(what);
        }

        void FillHelp(FlowLayoutPanel col, int w)
        {
            col.Controls.Add(Ui.Text(L.T("无法上网时", "Cannot get online"), w, Theme.Muted, Ui.Pad(2, 0, 0, 8), Theme.Strong));
            LocalState l = _l;
            bool canOff = l != null && l.Deployed && !l.OffFlag;
            Step(col, w, "1", L.T("等待约 1 分钟", "Wait about a minute"), L.T("自愈任务会自动重新启动内置内核，代理恢复后网络自动恢复。也可以立即重启内核。", "The watchdog starts the built-in core again; when the proxy is back, so is the network. You can also restart the core now."),
                    Btn(L.T("重启内核", "Restart the core"), ButtonKind.Primary, Theme.GlyphRefresh, () => { if (_app != null) _app.RunAction(ScriptAction.CoreRestart(), this); }));
            Step(col, w, "2", L.T("仍未恢复：关闭断网保护", "Still down: turn protection off"),
                canOff ? L.T("将弹出管理员确认（UAC），请选择「是」。ExitLock 的过滤规则将被删除，此后代理断开时，程序会直接使用真实 IP 联网。", "Windows asks for administrator approval (UAC): choose Yes. ExitLock's filters are removed, and after that programs use your real IP whenever the proxy drops.")
                       : l == null ? L.T("正在检查保护状态…", "Checking protection…") : !l.Deployed ? L.T("尚未部署，无法上网并非 ExitLock 导致。", "Not installed yet, so ExitLock is not why you cannot get online.") : L.T("断网保护已关闭。", "Protection is off."),
                canOff ? Btn(L.T("关闭断网保护…", "Turn protection off…"), ButtonKind.Danger, Theme.GlyphPower, () => { if (_app != null) _app.TurnOff(this); }) : null);
            bool shortcut = File.Exists(Shell.EmergencyShortcutPath);
            Step(col, w, "3", L.T("无法打开本程序时", "ExitLock will not open"), L.T("双击桌面上的「ExitLock 恢复网络」，在弹窗中选择「是」。该快捷方式不依赖托盘程序。", "Double-click \"ExitLock 恢复网络\" on the Desktop and choose Yes in the prompt. It does not need the tray program."),
                Btn(shortcut ? L.T("重新创建桌面快捷方式", "Recreate shortcut") : L.T("在桌面创建快捷方式", "Create shortcut"), ButtonKind.Secondary, Theme.GlyphLink,
                    () => { if (_app != null) _app.CreateShortcut(true); _helpPage.Rebuild(); }));
            string doc = Path.Combine(Paths.ExeDir, "docs", L.T("emergency.md", "emergency.en.md"));
            Step(col, w, "4", L.T("以上方法均无效", "Nothing above worked"), L.T("请按照应急说明中的手动步骤操作，可先通过手机热点查阅。", "Follow the manual steps in the emergency guide; a phone hotspot can get you online to read it."),
                Btn(L.T("打开应急说明", "Open the emergency guide"), ButtonKind.Secondary, Theme.GlyphLog, () => Shell.Open(File.Exists(doc) ? doc : Paths.RepoUrl + "/blob/main/docs/" + L.T("emergency.md", "emergency.en.md"))));
            col.Controls.Add(Ui.Text(L.T("其他问题", "Other problems"), w, Theme.Muted, Ui.Pad(2, 12, 0, 8), Theme.Strong));
            FillDiagnostics(col, w);
        }

        static FlatButton Btn(string text, ButtonKind kind, char glyph, Action click)
        {
            var b = new FlatButton(text, kind, glyph) { Margin = Padding.Empty };
            b.Click += (s, e) => click();
            return b;
        }

        static void Step(FlowLayoutPanel col, int w, string n, string title, string text, Control action)
        {
            var s = new Section(w);
            var row = new Panel { Width = s.ContentWidth, Margin = Padding.Empty };
            // the step number in a round badge
            var num = new Pill(n, Theme.Accent, Theme.AccentSoft2, Theme.Strong) { AutoSize = false, Padding = Padding.Empty, Margin = Padding.Empty };
            num.Size = Ui.Size(28, 28);
            num.Location = Point.Empty;
            int tx = Ui.Px(44);
            int aw = action != null ? action.Width + Ui.Px(16) : 0;
            var t = new Label { Text = title, AutoSize = true, Font = Theme.H2, Location = new Point(tx, Ui.Px(2)), UseMnemonic = false,
                                MaximumSize = new Size(s.ContentWidth - tx - aw, 0) }; // a long (English) title wraps beside the button
            var d = Ui.Text(text, s.ContentWidth - tx - aw, Theme.Muted, Padding.Empty);
            row.Controls.Add(num);
            row.Controls.Add(t);
            row.Controls.Add(d);
            d.Location = new Point(tx, t.Bottom + Ui.Px(4));
            int h = Math.Max(d.Bottom, Ui.Px(28));
            if (action != null)
            {
                row.Controls.Add(action);
                action.Location = new Point(s.ContentWidth - action.Width, Math.Max(0, (h - action.Height) / 2));
                h = Math.Max(h, action.Bottom);
            }
            row.Height = h;
            s.Add(row);
            col.Controls.Add(s);
        }

        // ------------------------------------------------------------ 设置

        public void OpenSettings()
        {
            if (_settingsPage == null) _settingsPage = new CardPage(L.T("设置", "Settings"), null) { Fill = FillSettings };
            else _settingsPage.Rebuild();
            Show(_settingsPage);
        }

        /// <summary>设置 → 代理内核: the built-in core, restarting and updating it in one menu (改用内置内核 when an older version's core is in use).</summary>
        void FillCore(FlowLayoutPanel col, int w)
        {
            var sec = new Section(w, L.T("代理内核", "Proxy core"));
            int cw = sec.ContentWidth;
            string exe = CoreHost.InstalledCore();
            string ver = exe != null ? CoreHost.CoreVersion(exe) : "";
            string mihomo = "mihomo" + (ver.Length > 0 ? " " + ver : "");
            bool scripts = Paths.ScriptsDir != null;
            if (_l != null && _l.NeedsBuiltin)
            {
                FlatButton move = Btn(L.T("改用内置内核", "Move to it"), ButtonKind.Primary, Theme.GlyphCheck, () => { if (_app != null) _app.MoveToBuiltin(this); });
                move.Enabled = scripts && !RunBusy("core-move");
                sec.Add(Setting(cw, L.T("内置内核", "Built-in core"), L.T("未安装：目前仍由旧版本的内核提供代理。改用后沿用原有节点。", "Not installed: an older version's core still carries the traffic. The nodes carry over."), move, true));
            }
            else
            {
                FlatButton manage = MenuButton(L.T("管理", "Manage"), Theme.GlyphSettings,
                    Tuple.Create(L.T("检查内核更新", "Check for a core update"), scripts && !RunBusy("core-update"), (Action)(() => { if (_app != null) _app.CheckCoreUpdate(this); })),
                    Tuple.Create(L.T("重启内核", "Restart the core"), scripts && !RunBusy("core-restart"), (Action)(() => { if (_app != null) _app.RunAction(ScriptAction.CoreRestart(), this); })));
                sec.Add(Setting(cw, L.T("内置内核", "Built-in core"), mihomo + L.T("，由系统任务开机运行。", ", run at startup by a system task."), manage, true));
            }
            col.Controls.Add(sec);
        }

        /// <summary>A button that lists its actions under it (each greyed out while it cannot run).</summary>
        static FlatButton MenuButton(string text, char glyph, params Tuple<string, bool, Action>[] items)
        {
            var b = new FlatButton(text + "  ▾", ButtonKind.Secondary, glyph);
            var menu = new ContextMenuStrip();
            MenuRenderer.Apply(menu);
            foreach (Tuple<string, bool, Action> i in items)
            {
                var it = new ToolStripMenuItem(i.Item1) { Enabled = i.Item2 };
                Action run = i.Item3;
                it.Click += (s, e) => run();
                menu.Items.Add(it);
                MenuRenderer.Item(it);
            }
            b.Click += (s, e) => menu.Show(b, new Point(0, b.Height));
            b.Disposed += (s, e) => menu.Dispose();
            return b;
        }

        void FillSettings(FlowLayoutPanel col, int w)
        {
            if (_settingsTips != null) _settingsTips.Dispose();
            _settingsTips = NewTips();
            var general = new Section(w, L.T("常规", "General"));
            int gw = general.ContentWidth;
            bool auto = _app != null && _app.AutostartOn;
            var autoT = new ToggleSwitch { Checked = auto };
            autoT.Click += (s, e) => { if (_app != null) { _app.ToggleAutostart(); autoT.Checked = _app.AutostartOn; } };
            general.Add(Setting(gw, L.T("开机自动启动", "Start at login"), L.T("登录 Windows 后在托盘运行。", "Runs in the tray after you sign in to Windows."), autoT, false));
            var alertT = new ToggleSwitch { Checked = _app == null || _app.IpAlertOn };
            alertT.Click += (s, e) => { if (_app != null) { _app.ToggleIpAlert(); alertT.Checked = _app.IpAlertOn; } };
            general.Add(Setting(gw, L.T("海外出口 IP 变化提醒", "Overseas exit IP change alerts"),
                L.T("出口 IP 变化时通知；在「管理节点」中切换时不通知。", "Notifies you when the exit IP changes, except when you switch it in Nodes."), alertT, false));
            var updT = new ToggleSwitch { Checked = _app == null || _app.UpdateCheckOn };
            updT.Click += (s, e) => { if (_app != null) { _app.ToggleUpdateCheck(); updT.Checked = _app.UpdateCheckOn; } };
            general.Add(Setting(gw, L.T("自动检查更新", "Check for updates automatically"), L.T("每天检查一次 GitHub 上的新版本，仅连接 GitHub。", "Checks GitHub for a new version once a day; nothing else is contacted."), updT, false));
            var weekT = new ToggleSwitch { Checked = _app == null || _app.WeeklyAcceptanceOn };
            weekT.Click += (s, e) => { if (_app != null) { _app.ToggleWeeklyAcceptance(); weekT.Checked = _app.WeeklyAcceptanceOn; } };
            general.Add(Setting(gw, L.T("每周自动验收", "Weekly acceptance"),
                L.T("超过 7 天未验收时，在后台运行一次普通验收（不断网），未通过时通知。", "Runs the quiet tests in the background once the last run is over 7 days old; tells you only of a failure."), weekT, false));
            var subT = new ToggleSwitch { Checked = _app == null || _app.SubscriptionCheckOn };
            subT.Click += (s, e) => { if (_app != null) { _app.ToggleSubscriptionCheck(); subT.Checked = _app.SubscriptionCheckOn; } };
            general.Add(Setting(gw, L.T("自动更新订阅", "Update subscriptions automatically"),
                L.T("从订阅导入的跳板：每 " + SubscriptionSync.CheckHours + " 小时经代理下载一次订阅，有变化时自动生效（先由内核校验，外网不通会自动恢复原配置）。当前跳板连不上时会换一个能用的跳板再下载，连续失败会通知你。",
                    "Jumps imported from a subscription: it is downloaded through the proxy every " + SubscriptionSync.CheckHours + " hours, and a change goes in on its own (checked by the core first; the old profile comes back if overseas access does not). When the jump in use does not answer, another that does is used; you are told when downloads keep failing."), subT, false));
            general.Add(Setting(gw, "语言 · Language", L.T("重新启动 ExitLock 后生效。", "Takes effect after a restart."), LanguagePicker(), false));
            bool shortcut = File.Exists(Shell.EmergencyShortcutPath);
            general.Add(Setting(gw, L.T("桌面「恢复网络」快捷方式", "Desktop \"Get the network back\" shortcut"),
                (shortcut ? "" : L.T("尚未创建。", "Not created yet. ")) + L.T("托盘程序无法打开时，双击它可关闭断网保护。", "If the tray program will not open, double-click it to turn protection off."),
                Btn(shortcut ? L.T("重新创建", "Create again") : L.T("创建", "Create"), ButtonKind.Secondary, Theme.GlyphLink, () => { if (_app != null) _app.CreateShortcut(true); _settingsPage.Rebuild(); }), true));
            col.Controls.Add(general);

            // AI 闸门: on or off, and the services it holds as one row of switches (what each covers on hover).
            var ai = new Section(w, L.T("AI 服务", "AI services"));
            int aw = ai.ContentWidth;
            var gateT = new ToggleSwitch { Checked = _app == null || _app.GateOn };
            gateT.Click += (s, e) =>
            {
                if (_app == null) return;
                _app.ToggleGate();
                gateT.Checked = _app.GateOn;
            };
            ai.Add(Setting(aw, L.T("出口 IP 变化后暂停", "Pause when the exit IP changes"),
                L.T("出口变为未确认的 IP 时，暂停以下服务的连接；在概览中确认后恢复。关闭的服务不在概览中检查。", "When the exit becomes an IP not confirmed before, the services below wait until you confirm it on the overview. Services turned off are not checked on the overview."),
                gateT, true));
            string[] what =
            {
                L.T("claude.ai、anthropic.com 等 Anthropic 的网址", "claude.ai, anthropic.com and Anthropic's other addresses"),
                L.T("chatgpt.com、openai.com 等 OpenAI 的网址", "chatgpt.com, openai.com and OpenAI's other addresses"),
                L.T("gemini.google.com、aistudio.google.com 等 Gemini 的网址；Google 搜索和账号登录不受影响", "gemini.google.com, aistudio.google.com and Gemini's other addresses; Google search and sign-in carry on"),
            };
            var services = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, MaximumSize = new Size(aw, 0), Margin = Ui.Pad(0, 0, 0, 10) };
            for (int i = 0; i < AiService.All.Length; i++)
            {
                AiService svc = AiService.All[i];
                var t = new ToggleSwitch { Checked = AiGate.ServiceOn(svc) };
                t.Click += (s, e) => { if (_app != null) { _app.ToggleGateService(svc); t.Checked = AiGate.ServiceOn(svc); } };
                var l = new Label { Text = svc.Name, AutoSize = true, Font = Theme.Body, ForeColor = Theme.Text, UseMnemonic = false };
                var p = new Panel { Height = Ui.Px(32), Margin = Ui.Pad(0, 0, 36, 0) };
                p.Controls.Add(l);
                p.Controls.Add(t);
                Size ls = l.PreferredSize;
                l.Location = new Point(0, (p.Height - ls.Height) / 2);
                t.Location = new Point(ls.Width + Ui.Px(10), (p.Height - t.Height) / 2);
                p.Width = t.Right;
                foreach (Control c in new Control[] { p, l, t }) _settingsTips.SetToolTip(c, what[i]);
                services.Controls.Add(p);
            }
            ai.Add(services);
            col.Controls.Add(ai);
            FillLanGateway(col, w);
            FillCore(col, w);

            var deploy = new Section(w, L.T("部署", "Setup"));
            int dw = deploy.ContentWidth;
            LocalState local = _l;
            FlatButton wizard = Btn(L.T("打开部署向导", "Open the setup wizard"), ButtonKind.Secondary, Theme.GlyphRocket, OpenWizard);
            wizard.Enabled = Paths.ScriptsDir != null;
            deploy.Add(Setting(dw, L.T("部署向导", "Setup wizard"), L.T("电脑环境变化或需要重新配置时使用。", "For a changed PC, or to set up again."), wizard, false));
            FlatButton export = Btn(L.T("导出迁移文件…", "Export…"), ButtonKind.Secondary, Theme.GlyphUpload, () => Backup.ExportInteractive(this));
            export.Enabled = _app != null && local != null && local.Deployed;
            deploy.Add(Setting(dw, L.T("换机迁移", "Move to another PC"),
                L.T("将节点、住宅和直连程序导出为加密文件，在新电脑的部署向导中导入。", "Exports the nodes, residentials and direct programs to an encrypted file for the setup wizard on the new PC."),
                export, false));
            // 分享安装包 (FriendPack.cs): this version and the nodes, sealed with a password
            FlatButton friend = Btn(L.T("生成安装包…", "Make a package…"), ButtonKind.Secondary, Theme.GlyphPackage, () => FriendPack.ExportInteractive(this));
            friend.Enabled = _app != null && local != null && local.Deployed && Paths.RootDir != null;
            deploy.Add(Setting(dw, L.T("分享安装包", "Share package"),
                L.T("将当前版本的 ExitLock 与节点配置打包为压缩包，节点信息使用密码加密。对方解压后运行，在部署向导中输入密码即可导入，无需粘贴节点链接。压缩包不包含直连程序、日志和设置。",
                    "Packs this version of ExitLock and the nodes into one zip, the nodes encrypted with a password. The recipient unzips it, runs it and enters the password in the setup wizard; no links to paste. Direct programs, logs and settings are left out."),
                friend, false));
            // 程序文件夹权限: only when other accounts can change the folder (or the check failed).
            FolderAcl.Result folder = _l != null ? _l.Folder : null;
            if (folder != null && (folder.Error != null || folder.Writers.Count > 0))
            {
                bool bad = folder.Writers.Count > 0;
                FlatButton fix = Btn(L.T("收紧权限", "Tighten"), bad ? ButtonKind.Primary : ButtonKind.Secondary, Theme.GlyphLock,
                    () => { if (_app != null) _app.HardenFolder(this); });
                fix.Enabled = bad && folder.Refuse == null && Paths.ScriptsDir != null;
                string text =
                    folder.Error != null ? L.T("检查失败：", "Check failed: ") + folder.Error :
                    L.T("其他账户（", "Other accounts (") + string.Join(L.T("、", ", "), folder.Writers) + L.T("）也可以修改程序文件夹，而其中的脚本会以管理员身份运行。", ") can change the program folder, whose scripts run as administrator.") +
                    (folder.Refuse != null ? L.T("\n无法自动收紧：", "\nCannot tighten it automatically: ") + folder.Refuse + L.T("。请将 ExitLock 移到单独的文件夹（例如 D:\\ExitLock）后重新打开。", ". Move ExitLock to a folder of its own (such as D:\\ExitLock) and open it again.") : "");
                deploy.Add(Setting(dw, L.T("程序文件夹权限", "Program folder permissions"), text, fix, false));
            }
            bool canRestore = _app == null || _app.RestoreAvailable;
            FlatButton restoreBtn = Btn(L.T("恢复到部署前…", "Restore…"), ButtonKind.Danger, Theme.GlyphUndo, () => { if (_app != null) _app.ConfirmRestore(this); });
            restoreBtn.Enabled = canRestore;
            deploy.Add(Setting(dw, L.T("恢复到部署前", "Restore the pre-install state"),
                L.T("删除过滤规则、自愈任务和直连程序列表，恢复部署前的代理设置。", "Removes the filters, watchdog tasks and direct program list, and puts back the proxy setup from before the install.") +
                (canRestore ? "" : L.T("未找到部署前的备份。", " No backup from before the install was found.")), restoreBtn, true));
            col.Controls.Add(deploy);

            var about = new Section(w, L.T("关于", "About")) { Margin = Padding.Empty };
            Release upd = _app != null ? _app.UpdateAvailable : _previewUpdate;
            FlatButton check = upd != null
                ? Btn(L.T("更新到 ", "Update to ") + upd.Tag, ButtonKind.Primary, Theme.GlyphDownload, () => { if (_app != null) _app.StartUpdate(this); })
                : Btn(L.T("检查更新", "Check for updates"), ButtonKind.Secondary, Theme.GlyphRefresh, () => { if (_app != null) _app.CheckForUpdate(true, this); });
            about.Add(Setting(about.ContentWidth, "ExitLock " + App.Version + L.T(" · MIT 许可", " · MIT license"),
                (upd != null ? L.T("GitHub 上有新版本 ", "GitHub has a new version, ") + upd.Tag + L.T("。", ". ") : "") + L.T("更新会保留节点和设置。", "Updating keeps the nodes and settings."),
                check, true));
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, MaximumSize = new Size(about.ContentWidth, 0), Margin = Ui.Pad(0, 4, 0, 0) };
            row.Controls.Add(Btn(L.T("GitHub 主页", "GitHub page"), ButtonKind.Secondary, Theme.GlyphLink, () => Shell.Open(Paths.RepoUrl)));
            Version prevVersion;
            if (_app != null && Updater.PreviousFolder(out prevVersion) != null)
            {
                FlatButton back = Btn(L.T("退回到 v", "Go back to v") + prevVersion, ButtonKind.Ghost, Theme.GlyphUndo, () => { if (_app != null) _app.RollBackUpdate(this); });
                _settingsTips.SetToolTip(back, L.T("换回上次更新前的版本（节点和设置保留）", "Put back the version from before the last update (nodes and settings are kept)"));
                row.Controls.Add(back);
            }
            FlatButton exeDir = Btn(L.T("程序文件夹", "Program folder"), ButtonKind.Ghost, Theme.GlyphFolder, () => Shell.Open(Paths.ExeDir));
            FlatButton dataDir = Btn(L.T("数据文件夹", "Data folder"), ButtonKind.Ghost, Theme.GlyphFolder, () => Shell.Open(Paths.DataDir));
            _settingsTips.SetToolTip(exeDir, Paths.ExeDir);
            _settingsTips.SetToolTip(dataDir, Paths.DataDir);
            row.Controls.Add(exeDir);
            row.Controls.Add(dataDir);
            row.Controls.Add(Btn(L.T("退出 ExitLock", "Quit ExitLock"), ButtonKind.Ghost, Theme.GlyphCancel, () => { if (_app != null) _app.Quit(this); }));
            foreach (Control b in row.Controls) b.Margin = Ui.Pad(0, 0, 8, 0);
            about.Add(row);
            col.Controls.Add(about);
        }

        /// <summary>One button showing the saved choice (跟随系统 / 中文 / English); a click lists the three.</summary>
        Control LanguagePicker()
        {
            string current = L.Choice;
            string[][] choices =
            {
                new[] { L.Auto, L.T("跟随系统", "Follow Windows") },
                new[] { L.Chinese, "中文" },
                new[] { L.EnglishCode, "English" },
            };
            string label = choices.First(c => c[0] == current)[1];
            var b = new FlatButton(label + "  ▾", ButtonKind.Secondary, Theme.GlyphGlobe);
            var menu = new ContextMenuStrip();
            MenuRenderer.Apply(menu);
            foreach (string[] c in choices)
            {
                string code = c[0];
                var it = new ToolStripMenuItem(c[1]) { Checked = code == current };
                it.Click += (s, e) => ChooseLanguage(code);
                menu.Items.Add(it);
                MenuRenderer.Item(it);
            }
            b.Click += (s, e) => menu.Show(b, new Point(0, b.Height));
            b.Disposed += (s, e) => menu.Dispose();
            return b;
        }

        void ChooseLanguage(string code)
        {
            if (code == L.Choice) return;
            try { L.SetChoice(code); }
            catch (Exception e)
            {
                Dialog.Show(this, L.T("设置失败：", "Could not save the setting: ") + e.Message, "ExitLock");
                return;
            }
            _settingsPage.Rebuild();
            if (L.EnglishFor(code) == L.English) return; // the same language on this machine
            // Both languages: the reader may only know the one being switched to.
            if (Dialog.Show(this, "切换语言需要重新启动 ExitLock。现在重新启动吗？\nExitLock needs a restart to switch the language. Restart now?",
                    "ExitLock", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1,
                    "重新启动 · Restart", "稍后 · Later") == DialogResult.Yes && _app != null)
                _app.Restart();
        }

        /// <summary>A setting: name and what it does on the left, its switch or button on the right.</summary>
        static Panel Setting(int w, string title, string text, Control right, bool last)
        {
            var row = new Panel { Width = w, Margin = Padding.Empty };
            int rw = right.Width + Ui.Px(24);
            var t = new Label { Text = title, AutoSize = true, Font = Theme.Strong, Location = new Point(0, Ui.Px(10)), UseMnemonic = false };
            var d = Ui.Text(text, w - rw, Theme.Muted, Padding.Empty);
            row.Controls.Add(t);
            row.Controls.Add(d);
            d.Location = new Point(0, t.Bottom + Ui.Px(3));
            int h = d.Bottom + Ui.Px(12);
            row.Controls.Add(right);
            right.Location = new Point(w - right.Width, (h - right.Height) / 2);
            row.Height = h;
            if (!last)
                row.Paint += (s, e) => { using (var pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1); };
            return row;
        }

        // ------------------------------------------------------------ IPSuper's result

        /// <summary>What the IPSuper page showed: kept (with the IP it was for) so the overview can show it later.</summary>
        void OnProbed(WebPage page, string json)
        {
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                Func<string, string> get = k => { object o; return d.TryGetValue(k, out o) && o != null ? o.ToString().Trim() : ""; };
                var r = new IpSuperResult { Time = DateTime.Now, Score = get("score"), Badge = get("badge"), Threats = get("threats"), Ip = get("ip") };
                if (r.Score.Length == 0 || r.ScoreValue < 0) return;
                // Another IP looked up in the page is not this exit's result.
                ExitInfo exit = _x == null ? null : _x.Overseas;
                if (exit != null && exit.Ok && !string.IsNullOrEmpty(exit.Ip) && r.Ip != exit.Ip) return;
                IpSuperResult.Last = r;
                r.Save();
                App.Log("ipsuper " + r.Score + " " + r.Badge + " threats=" + r.Threats);
                if (_v != null) Draw();
            }
            catch (Exception e) { App.Log("ipsuper probe: " + e.Message); }
        }
    }
}

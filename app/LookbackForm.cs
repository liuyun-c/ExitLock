using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>
    /// 外部回看: copy the worker's code (with this PC's token) to paste into Cloudflare, give its address,
    /// then 开始回看 asks it the four ways (Lookback.Run, off the UI thread) and lists what the outside saw;
    /// 在浏览器里回看 opens its page, which checks that browser and its WebRTC.
    /// </summary>
    sealed class LookbackForm : Form
    {
        readonly InputBox _site;
        readonly StatusLine _hint;
        readonly StatusLine[] _lines = new StatusLine[4];
        readonly FlatButton _run, _page, _copy, _close;
        readonly ExitState _x;
        bool _busy;

        LookbackForm(ExitState x)
        {
            _x = x;
            Theme.Window(this);
            Text = "ExitLock";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            int pad = Ui.Px(24), width = Ui.Px(560), cw = width - pad * 2;
            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg, Padding = new Padding(pad, pad, pad, Ui.Px(12)) };
            body.Controls.Add(new Label { Text = L.T("外部回看", "Look-back"), Font = Theme.H2, AutoSize = true, ForeColor = Theme.Text, UseMnemonic = false, Margin = Ui.Pad(0, 0, 0, 8) });
            body.Controls.Add(Ui.Text(L.T("在自己的 Cloudflare 免费账户上部署一个「回看站」，从外部查看本机每条出路显示的地址：普通连接、代理端口、直连 IPv6、绕过 TUN 直接走网卡。每条出路都应显示海外出口，或无法连接。回看站只接受对应的密钥，不保存任何内容。",
                                          "Deploy a look-back site on a free Cloudflare account of your own and see from outside which address each way out of this PC shows: the normal way, the proxy port, direct IPv6, and around the TUN straight out of the adapter. Each should show the overseas exit, or not connect at all. The site answers only its key and keeps nothing."),
                                    cw, Theme.Text2, Ui.Pad(0, 0, 0, 12)));
            body.Controls.Add(Ui.Text(L.T("首次使用：点击「复制回看站代码」，在 Cloudflare 控制台的 Workers 中新建一个 Worker，粘贴代码并部署，再将其地址（xxx.workers.dev）填入下方。",
                                          "The first time: click Copy the site's code, create a Worker under Workers in the Cloudflare dashboard, paste the code and deploy it, then put its address (xxx.workers.dev) below."),
                                    cw, Theme.Muted, Ui.Pad(0, 0, 0, 8)));
            _copy = new FlatButton(L.T("复制回看站代码", "Copy the site's code"), ButtonKind.Secondary, Theme.GlyphPaste) { Margin = Ui.Pad(0, 0, 0, 8) };
            _copy.Size = _copy.GetPreferredSize(Size.Empty);
            _copy.Click += (s, e) => Copy();
            body.Controls.Add(_copy);
            _site = new InputBox(cw, L.T("回看站地址，例如 https://look.yourname.workers.dev", "The site's address, e.g. https://look.yourname.workers.dev"), Theme.Body) { Margin = Ui.Pad(0, 0, 0, 8) };
            _site.Box.Text = Lookback.Site;
            body.Controls.Add(_site);
            _hint = new StatusLine(cw) { AutoHide = false, MinHeight = Ui.Px(24), Margin = Ui.Pad(0, 0, 0, 4) };
            _hint.Set(null, "");
            body.Controls.Add(_hint);
            for (int i = 0; i < _lines.Length; i++)
            {
                _lines[i] = new StatusLine(cw) { AutoHide = false, MinHeight = Ui.Px(24), Margin = Ui.Pad(0, 2, 0, 2) };
                _lines[i].Set(null, "");
                body.Controls.Add(_lines[i]);
            }

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Ui.Px(64), BackColor = Theme.Rail };
            _run = new FlatButton(L.T("开始回看", "Look back"), ButtonKind.Primary, Theme.GlyphPlay) { MinimumSize = new Size(Ui.Px(84), 0) };
            _page = new FlatButton(L.T("在浏览器中回看", "Check in a browser"), ButtonKind.Secondary, Theme.GlyphGlobe) { MinimumSize = new Size(Ui.Px(84), 0) };
            _close = new FlatButton(L.T("关闭", "Close"), ButtonKind.Ghost) { MinimumSize = new Size(Ui.Px(84), 0) };
            foreach (FlatButton b in new[] { _run, _page, _close }) b.Size = b.GetPreferredSize(Size.Empty);
            _close.Location = new Point(width - pad - _close.Width, (bar.Height - _close.Height) / 2);
            _page.Location = new Point(_close.Left - Ui.Px(8) - _page.Width, _close.Top);
            _run.Location = new Point(_page.Left - Ui.Px(8) - _run.Width, _close.Top);
            _run.Click += (s, e) => Run();
            _page.Click += (s, e) => OpenPage();
            _close.Click += (s, e) => { if (!_busy) Close(); };
            bar.Controls.Add(_run);
            bar.Controls.Add(_page);
            bar.Controls.Add(_close);
            AcceptButton = _run;
            Controls.Add(body);
            Controls.Add(bar);
            int h = body.Padding.Vertical;
            foreach (Control c in body.Controls) h += Math.Max(c.Height, c.MinimumSize.Height) + c.Margin.Vertical;
            ClientSize = new Size(width, h + Ui.Px(40) + bar.Height);
            FormClosing += (s, e) => { if (_busy) e.Cancel = true; };
        }

        void Copy()
        {
            try
            {
                string code = Lookback.WorkerCode(System.IO.File.ReadAllText(Lookback.ScriptPath), Lookback.Token);
                Clipboard.SetText(code);
                _hint.Set(Mark.Ok, L.T("代码已复制（含密钥），请在 Cloudflare 中粘贴并部署。", "The code is copied (with the key); paste and deploy it in Cloudflare."));
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is System.Runtime.InteropServices.ExternalException)
            {
                _hint.Set(Mark.Fail, L.T("复制失败：", "Copying failed: ") + e.Message);
            }
        }

        /// <summary>The address typed (saved when it is a good one), or null with the reason shown.</summary>
        string SiteOrSay()
        {
            if (!Lookback.SetSite(_site.Box.Text))
            {
                _hint.Set(Mark.Warn, L.T("请填写回看站的 https 地址（xxx.workers.dev）。", "Enter the look-back site's https address (xxx.workers.dev)."));
                _site.Box.Focus();
                return null;
            }
            _site.Box.Text = Lookback.Site;
            return Lookback.Site;
        }

        string ExitIp { get { return _x != null && _x.Overseas != null && _x.Overseas.Ok ? _x.Overseas.Ip : ""; } }

        void OpenPage()
        {
            string site = SiteOrSay();
            if (site == null) return;
            Shell.Open(Lookback.PageUrl(site, Lookback.Token, ExitIp));
            _hint.Set(Mark.Info, L.T("已在默认浏览器中打开。如需检查指纹浏览器，请将该地址复制到其中打开。", "Opened in the default browser. To check an antidetect browser, open the same address in it."));
        }

        void Run()
        {
            if (_busy) return;
            string site = SiteOrSay();
            if (site == null) return;
            string exit = ExitIp;
            string real = _x != null && _x.Domestic != null && _x.Domestic.Ok ? _x.Domestic.Ip : "";
            bool guarded = _x != null && _x.Guarded;
            int port = CoreApi.MixedPort;
            string tun = CoreApi.TunDevice();
            SetBusy(true);
            _hint.Set(Mark.Wait, L.T("正在从外部回看…", "Looking back from the outside…"));
            foreach (StatusLine l in _lines) l.Set(null, "");
            string token = Lookback.Token;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<LookbackLine> lines = null;
                string err = null;
                try { lines = Lookback.Decide(Lookback.Run(site, token, port, tun), exit, real, guarded); }
                catch (Exception e) { err = e.Message; App.Log("lookback: " + e.GetType().Name); }
                OnUi(() => Done(lines, err, exit.Length == 0));
            });
        }

        void Done(List<LookbackLine> lines, string err, bool noExit)
        {
            SetBusy(false);
            if (lines == null) { _hint.Set(Mark.Fail, L.T("回看未完成：", "The look-back did not finish: ") + err); return; }
            for (int i = 0; i < _lines.Length; i++) _lines[i].Set(i < lines.Count ? lines[i].Mark : Mark.None, i < lines.Count ? lines[i].Text : "");
            bool bad = lines.Exists(l => l.Mark == Mark.Fail), warn = lines.Exists(l => l.Mark == Mark.Warn);
            _hint.Set(bad ? Mark.Fail : warn ? Mark.Warn : Mark.Ok,
                bad ? L.T("有出路向外部暴露了真实地址。", "A way out showed the outside the real address.")
                    : warn ? L.T("未发现真实地址，但部分出路结果异常，详见下方。", "The real address did not show, but some ways out look wrong; see below.")
                    : noExit ? L.T("未发现真实地址（概览尚未获取海外出口，无法逐一对比）。", "The real address did not show (the overview has not seen the overseas exit yet, so nothing was compared).")
                    : L.T("每条出路均只显示海外出口，或无法连接。", "Every way out shows only the overseas exit, or does not connect at all."));
        }

        void OnUi(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        void SetBusy(bool busy)
        {
            _busy = busy;
            foreach (Control c in new Control[] { _site.Box, _copy, _run, _page, _close }) c.Enabled = !busy;
            UseWaitCursor = busy;
        }

        public static void Open(IWin32Window owner, ExitState x)
        {
            using (var f = new LookbackForm(x))
            {
                Form of = owner as Form ?? (owner as Control != null ? ((Control)owner).FindForm() : null);
                if (of == null || !of.Visible) { f.StartPosition = FormStartPosition.CenterScreen; f.TopMost = true; f.ShowInTaskbar = true; }
                f.ShowDialog(of);
            }
        }
    }
}

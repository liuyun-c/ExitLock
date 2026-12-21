using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace ExitLock
{
    /// <summary>
    /// 一键自建跳板: the VPS's address, SSH port, user and password (or a key file), then 安装 runs
    /// VpsJump.Run off the UI thread with its steps under the boxes. On success the form closes with the
    /// result (its Link goes into a jump box); the password box is cleared either way.
    /// </summary>
    sealed class VpsForm : Form
    {
        readonly InputBox _host, _port, _user, _pass, _sni;
        readonly StatusLine _hint, _keyLine;
        readonly FlatButton _ok, _cancel, _key;
        string _keyPath = "";
        bool _busy;

        public VpsJumpResult Result { get; private set; }

        VpsForm()
        {
            Theme.Window(this);
            Text = "ExitLock";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            int pad = Ui.Px(24), width = Ui.Px(480), cw = width - pad * 2;
            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg, Padding = new Padding(pad, pad, pad, Ui.Px(12)) };
            body.Controls.Add(new Label { Text = L.T("在 VPS 上安装跳板", "Install a jump on a VPS"), Font = Theme.H2, AutoSize = true, ForeColor = Theme.Text, UseMnemonic = false, Margin = Ui.Pad(0, 0, 0, 8) });
            body.Controls.Add(Ui.Text(L.T("填写海外 VPS 的 SSH 登录信息，ExitLock 将登录并安装一个专用跳板（VLESS REALITY，内核版本与 ExitLock 相同），随后填入跳板输入框。密码仅用于本次安装，不会保存。",
                                          "Enter the overseas VPS's SSH login: ExitLock logs in, installs a jump for your use only (VLESS REALITY, the same core version as ExitLock's) and puts it into a jump box. The password is used only for this install and is not kept."),
                                    cw, Theme.Text2, Ui.Pad(0, 0, 0, 12)));
            _host = Box(body, cw, L.T("VPS 地址（IP 或域名）", "VPS address (IP or domain)"));
            int half = (cw - Ui.Px(8)) / 2;
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Ui.Pad(0, 0, 0, 8) };
            _user = new InputBox(half, L.T("用户名（默认 root）", "User (root by default)"), Theme.Body) { Margin = Ui.Pad(0, 0, 8, 0) };
            _port = new InputBox(cw - half - Ui.Px(8), L.T("SSH 端口（默认 22）", "SSH port (22 by default)"), Theme.Body) { Margin = Padding.Empty };
            row.Controls.Add(_user);
            row.Controls.Add(_port);
            body.Controls.Add(row);
            _pass = Box(body, cw, L.T("root 密码（使用私钥时填写私钥口令，无口令则留空）", "root password (with a key: its passphrase, or empty)"));
            _pass.Box.UseSystemPasswordChar = true;
            _key = new FlatButton(L.T("改用私钥文件…", "Use a key file instead…"), ButtonKind.Ghost, Theme.GlyphFolder) { Margin = Ui.Pad(0, 0, 0, 4) };
            _key.Size = _key.GetPreferredSize(Size.Empty);
            _key.Click += (s, e) => PickKey();
            body.Controls.Add(_key);
            _keyLine = new StatusLine(cw) { AutoHide = true, Margin = Ui.Pad(0, 0, 0, 4) };
            _keyLine.Set(null, "");
            body.Controls.Add(_keyLine);
            _sni = Box(body, cw, L.T("伪装网站（默认 " + VpsJump.DefaultSni + "）", "Site it looks like (" + VpsJump.DefaultSni + " by default)"));
            _hint = new StatusLine(cw) { AutoHide = false, MinHeight = Ui.Px(40), Margin = Padding.Empty };
            _hint.Set(Mark.Info, L.T("需要 Debian、Ubuntu、CentOS 等常见 Linux 系统，以 root 登录。安装后如无法连接，请在 VPS 服务商控制台的防火墙（安全组）中放行跳板端口。",
                                     "It needs a common Linux (Debian, Ubuntu, CentOS…) and a root login. If the jump cannot be reached afterwards, open its port in the provider's firewall (security group)."));
            body.Controls.Add(_hint);

            var bar = new Panel { Dock = DockStyle.Bottom, Height = Ui.Px(64), BackColor = Theme.Rail };
            _ok = new FlatButton(L.T("安装", "Install"), ButtonKind.Primary, Theme.GlyphServer) { MinimumSize = new Size(Ui.Px(84), 0) };
            _cancel = new FlatButton(L.T("取消", "Cancel"), ButtonKind.Secondary) { MinimumSize = new Size(Ui.Px(84), 0) };
            _ok.Size = _ok.GetPreferredSize(Size.Empty);
            _cancel.Size = _cancel.GetPreferredSize(Size.Empty);
            _cancel.Location = new Point(width - pad - _cancel.Width, (bar.Height - _cancel.Height) / 2);
            _ok.Location = new Point(_cancel.Left - Ui.Px(8) - _ok.Width, _cancel.Top);
            _ok.Click += (s, e) => Install();
            _cancel.Click += (s, e) => { if (!_busy) { DialogResult = DialogResult.Cancel; Close(); } };
            bar.Controls.Add(_ok);
            bar.Controls.Add(_cancel);
            AcceptButton = _ok;
            Controls.Add(body);
            Controls.Add(bar);
            int h = body.Padding.Vertical;
            foreach (Control c in body.Controls) h += Math.Max(c.Height, c.MinimumSize.Height) + c.Margin.Vertical;
            ClientSize = new Size(width, h + Ui.Px(24) + bar.Height);
            FormClosing += (s, e) => { if (_busy) e.Cancel = true; };
            FormClosed += (s, e) => _pass.Box.Text = "";
        }

        static InputBox Box(FlowLayoutPanel body, int width, string placeholder)
        {
            var b = new InputBox(width, placeholder, Theme.Body) { Margin = Ui.Pad(0, 0, 0, 8) };
            body.Controls.Add(b);
            return b;
        }

        void PickKey()
        {
            using (var d = new OpenFileDialog { Title = L.T("选择 SSH 私钥文件", "Pick the SSH private key file"), Filter = L.T("所有文件", "All files") + "|*.*" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _keyPath = d.FileName;
                _keyLine.Set(Mark.Ok, L.T("私钥：", "Key: ") + System.IO.Path.GetFileName(_keyPath));
            }
        }

        void Install()
        {
            if (_busy) return;
            string host = VpsJump.CleanHost(_host.Box.Text);
            if (host == null) { _hint.Set(Mark.Warn, L.T("请填写 VPS 的 IP 或域名。", "Enter the VPS's IP or domain.")); _host.Box.Focus(); return; }
            int port = 22;
            string ps = _port.Box.Text.Trim();
            if (ps.Length > 0 && (!int.TryParse(ps, out port) || port < 1 || port > 65535)) { _hint.Set(Mark.Warn, L.T("SSH 端口应是 1 到 65535 的数字。", "The SSH port is a number from 1 to 65535.")); _port.Box.Focus(); return; }
            if (_pass.Box.Text.Length == 0 && _keyPath.Length == 0) { _hint.Set(Mark.Warn, L.T("请填写 root 密码，或选择私钥文件。", "Enter the root password, or pick a key file.")); _pass.Box.Focus(); return; }
            var t = new VpsTarget
            {
                Host = host,
                Port = port,
                User = _user.Box.Text.Trim().Length > 0 ? _user.Box.Text.Trim() : "root",
                Password = _pass.Box.Text,
                KeyPath = _keyPath,
                Sni = _sni.Box.Text.Trim().Length > 0 ? VpsJump.SafeSni(_sni.Box.Text) : VpsJump.DefaultSni,
            };
            string script;
            try { script = VpsJump.ScriptText(VpsJump.ScriptPath); }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                _hint.Set(Mark.Fail, L.T("找不到安装脚本 scripts\\vps_jump.sh：", "The install script scripts\\vps_jump.sh is missing: ") + e.Message);
                return;
            }
            SetBusy(true);
            _hint.Set(Mark.Wait, L.T("正在连接 VPS…", "Connecting to the VPS…"));
            ThreadPool.QueueUserWorkItem(_ =>
            {
                VpsJumpResult r;
                try { r = VpsJump.Run(t, script, msg => OnUi(() => _hint.Set(Mark.Wait, msg))); }
                catch (Exception e) { r = new VpsJumpResult { Error = e.Message }; App.Log("vps jump: " + e.GetType().Name); }
                t.Password = "";
                OnUi(() => Done(r));
            });
        }

        void OnUi(Action a)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); }
            catch (InvalidOperationException) { } // the window is gone
        }

        void Done(VpsJumpResult r)
        {
            SetBusy(false);
            if (!r.Ok)
            {
                _hint.Set(Mark.Fail, r.Error ?? L.T("安装未完成。", "The install did not finish."));
                return;
            }
            _pass.Box.Text = "";
            Result = r;
            DialogResult = DialogResult.OK;
            Close();
        }

        void SetBusy(bool busy)
        {
            _busy = busy;
            foreach (Control c in new Control[] { _host.Box, _port.Box, _user.Box, _pass.Box, _sni.Box, _key, _ok, _cancel }) c.Enabled = !busy;
            UseWaitCursor = busy;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            _host.Box.Focus();
        }

        /// <summary>Asks for the VPS and installs the jump: the result, or null when cancelled.</summary>
        public static VpsJumpResult Ask(IWin32Window owner)
        {
            using (var f = new VpsForm())
            {
                Form of = owner as Form ?? (owner as Control != null ? ((Control)owner).FindForm() : null);
                if (of == null || !of.Visible) { f.StartPosition = FormStartPosition.CenterScreen; f.TopMost = true; f.ShowInTaskbar = true; }
                return f.ShowDialog(of) == DialogResult.OK ? f.Result : null;
            }
        }

        /// <summary>The line shown once the jump is in a box: the host key to compare, and the port when it did not answer.</summary>
        public static string Summary(VpsJumpResult r)
        {
            string s = L.T("已在 VPS 上安装跳板（端口 " + r.JumpPort + "）。", "The jump is installed on the VPS (port " + r.JumpPort + ").");
            if (!r.PortReachable)
                s += L.T(" 但本机暂时无法连接此端口：请在 VPS 服务商控制台的防火墙（安全组）中放行 TCP " + r.JumpPort + "。",
                         " This PC cannot reach that port yet: open TCP " + r.JumpPort + " in the provider's firewall (security group).");
            if (!string.IsNullOrEmpty(r.HostKey)) s += L.T(" 服务器指纹 ", " Host key ") + r.HostKey;
            return s;
        }
    }
}

using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ExitLock
{
    sealed partial class StatusForm
    {
        /// <summary>
        /// 设置 → 局域网网关: on or off, and while on what the phone's Wi-Fi proxy takes (server, port,
        /// user name, password) with Copy and a new password. Turning it on or off asks for the
        /// administrator (the firewall rule); a new password goes in without.
        /// </summary>
        void FillLanGateway(FlowLayoutPanel col, int w)
        {
            LanGateway.Settings s = LanGateway.Read();
            bool installed = CoreHost.Current.Installed;
            string now = null;
            try { if (installed && File.Exists(CoreHost.BuiltinConfigPath)) now = LanGateway.Listening(File.ReadAllText(CoreHost.BuiltinConfigPath)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            var lan = new Section(w, L.T("局域网网关", "LAN gateway"));
            int lw = lan.ContentWidth;
            FlatButton toggle = s.On
                ? Btn(L.T("关闭…", "Turn off…"), ButtonKind.Secondary, Theme.GlyphPower, () => { if (_app != null) _app.LanGatewayOff(this, () => _settingsPage.Rebuild()); })
                : Btn(L.T("开启…", "Turn on…"), ButtonKind.Secondary, Theme.GlyphNetwork, () => { if (_app != null) _app.LanGatewayOn(this, () => _settingsPage.Rebuild()); });
            toggle.Enabled = installed && Paths.ScriptsDir != null && !RunBusy("lan-gateway");
            lan.Add(Setting(lw, L.T("让手机等设备使用本机出口", "Let phones use this PC's exit"),
                L.T("同一局域网内的手机或平板将 Wi-Fi 代理设为本机后，与电脑使用同一海外出口、同一套规则和 AI 闸门。连接需填写用户名和密码；本机内核停止时，设备无法联网，不会改走本地宽带。仅对遵循 Wi-Fi 代理设置的应用（浏览器及多数应用）生效；不遵循该设置的应用仍直接使用自身网络。",
                    "A phone or tablet on the same Wi-Fi sets its Wi-Fi proxy to this PC and uses the same overseas exit, rules and AI gate as this PC. A user name and password are required; when the core on this PC stops, the device cannot connect at all rather than going out through the local network. It covers apps that follow the Wi-Fi proxy (browsers and most apps); apps that ignore it still use the device's own network.") +
                (installed ? "" : L.T("需要内置内核。", " Needs the built-in core.")), toggle, !s.On));
            if (s.On)
            {
                string ip = now != null ? now.Substring(0, now.LastIndexOf(':')) : null;
                string text = ip != null
                    ? LanGateway.PhoneText(ip, s).Replace("\n", L.T("　", "   ")) + L.T("\niPhone：设置 → 无线局域网 → 当前 Wi-Fi 的 ⓘ → 配置代理 → 手动。安卓：长按当前 Wi-Fi → 修改网络 → 代理 → 手动。若设备无法连接，请在 Windows 中将此网络的类型设为「专用网络」。",
                                                                                         "\niPhone: Settings → Wi-Fi → the current Wi-Fi's ⓘ → Configure Proxy → Manual. Android: long-press the Wi-Fi → Modify network → Proxy → Manual. If the device cannot connect, set this network's type to Private in Windows.")
                    : L.T("当前没有可用的局域网地址，端口暂时关闭；连接到专用网络后会自动开启。", "This PC has no local-network address now, so the port is closed for the moment; it opens by itself on a private network.");
                var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, MaximumSize = new Size(lw, 0), Margin = Ui.Pad(0, 0, 0, 0) };
                FlatButton copy = Btn(L.T("复制设置", "Copy"), ButtonKind.Secondary, Theme.GlyphPaste, () =>
                {
                    try { Clipboard.SetText(LanGateway.PhoneText(ip, LanGateway.Read())); }
                    catch (System.Runtime.InteropServices.ExternalException) { }
                });
                copy.Enabled = ip != null;
                FlatButton fresh = Btn(L.T("更换密码", "New password"), ButtonKind.Ghost, Theme.GlyphRefresh, () =>
                {
                    if (_app == null) return;
                    string err = _app.LanGatewayNewPassword();
                    if (err != null) Dialog.Show(this, err, "ExitLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _settingsPage.Rebuild();
                });
                _settingsTips.SetToolTip(fresh, L.T("旧密码立即失效，已连接的设备需填写新密码", "The old password stops working at once; connected devices need the new one"));
                row.Controls.Add(copy);
                row.Controls.Add(fresh);
                foreach (Control b in row.Controls) b.Margin = Ui.Pad(0, 0, 8, 0);
                lan.Add(Ui.Text(text, lw, Theme.Text2, Ui.Pad(0, 8, 0, 8)));
                lan.Add(row);
            }
            col.Controls.Add(lan);
        }
    }
}

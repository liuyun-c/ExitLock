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
            lan.Add(Setting(lw, L.T("让手机也走这台电脑的出口", "Let a phone use this PC's exit"),
                L.T("同一个 Wi-Fi 里的手机或平板，把 Wi-Fi 的代理设成这台电脑，就和电脑走同一个海外出口、同样的规则和 AI 闸门。要用户名和密码；电脑上的内核停了，手机也连不上，不会改走家里的网络。只管遵守 Wi-Fi 代理的应用（浏览器和大多数应用）；不遵守的应用仍直接用手机自己的网络。",
                    "A phone or tablet on the same Wi-Fi sets its Wi-Fi proxy to this PC and goes out through the same overseas exit, rules and AI gate. It needs a user name and password; when the core on this PC stops, the phone cannot connect at all rather than going out through the home network. It covers apps that follow the Wi-Fi proxy (browsers and most apps); apps that ignore it still use the phone's own network.") +
                (installed ? "" : L.T("需要内置内核。", " Needs the built-in core.")), toggle, !s.On));
            if (s.On)
            {
                string ip = now != null ? now.Substring(0, now.LastIndexOf(':')) : null;
                string text = ip != null
                    ? LanGateway.PhoneText(ip, s).Replace("\n", L.T("　", "   ")) + L.T("\niPhone：设置 → 无线局域网 → 这个 Wi-Fi 的 ⓘ → 配置代理 → 手动。安卓：长按这个 Wi-Fi → 修改网络 → 代理 → 手动。手机连不上时，把 Windows 里这个网络的类型改成「专用网络」。",
                                                                                         "\niPhone: Settings → Wi-Fi → this Wi-Fi's ⓘ → Configure Proxy → Manual. Android: long-press this Wi-Fi → Modify network → Proxy → Manual. If the phone cannot connect, set this network's type to Private in Windows.")
                    : L.T("这台电脑现在没有局域网地址，端口暂时关着；连上家里或办公室的网络后会自动打开。", "This PC has no local-network address now, so the port is closed for the moment; it opens by itself on a home or office network.");
                var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, MaximumSize = new Size(lw, 0), Margin = Ui.Pad(0, 0, 0, 0) };
                FlatButton copy = Btn(L.T("复制设置", "Copy"), ButtonKind.Secondary, Theme.GlyphPaste, () =>
                {
                    try { Clipboard.SetText(LanGateway.PhoneText(ip, LanGateway.Read())); }
                    catch (System.Runtime.InteropServices.ExternalException) { }
                });
                copy.Enabled = ip != null;
                FlatButton fresh = Btn(L.T("换一个密码", "New password"), ButtonKind.Ghost, Theme.GlyphRefresh, () =>
                {
                    if (_app == null) return;
                    string err = _app.LanGatewayNewPassword();
                    if (err != null) Dialog.Show(this, err, "ExitLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _settingsPage.Rebuild();
                });
                _settingsTips.SetToolTip(fresh, L.T("旧密码马上失效，已连上的手机要填新密码", "The old password stops working at once; phones need the new one"));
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

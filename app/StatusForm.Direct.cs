using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ExitLock
{
    // 直连程序 in the side bar: the direct list (as on the overview), and every program protection
    // stopped over the last 30 days with what can be done about it: 设为直连, 选择文件… when its file
    // was not found, 已直连, or why it may not go direct.
    partial class StatusForm
    {
        CardPage _directPage;
        FlowLayoutPanel _dpList, _dpBlocked;
        FlatButton _dpAdd;
        ToolTip _dpTips;
        string _dpListShown, _dpBlockedShown;
        int _dpListWidth, _dpBlockedWidth;
        bool _dpSearching;

        public void OpenDirectPage()
        {
            if (_directPage == null)
                _directPage = new CardPage(L.T("直连程序", "Direct programs"),
                    L.T("列表中的程序不受断网保护限制，可绕过代理、使用真实 IP 联网，其他程序仍受保护。添加和移除都需要管理员确认。",
                        "Programs on this list are not held by protection: they may go around the proxy with the real IP, and every other program stays protected. Adding and removing ask for administrator approval."))
                { Fill = FillDirectPage };
            else _directPage.Rebuild();
            Show(_directPage);
        }

        void FillDirectPage(FlowLayoutPanel col, int w)
        {
            if (_dpTips != null) _dpTips.Dispose();
            _dpTips = NewTips();

            _dpAdd = Btn(L.T("选择程序…", "Choose a program…"), ButtonKind.Ghost, Theme.GlyphFolder, AddDirectApp);
            _dpAdd.Margin = Padding.Empty;
            _dpTips.SetToolTip(_dpAdd, L.T("选择一个程序（.exe），允许它绕过断网保护直接联网", "Pick a program (.exe) to let it go online directly, around protection"));
            var listCard = new Section(w, L.T("已添加", "On the list"), null, _dpAdd);
            _dpList = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            listCard.Add(_dpList);
            col.Controls.Add(listCard);
            _dpListWidth = listCard.ContentWidth;
            _dpListShown = null;

            var blocked = new Section(w, L.T("最近被拦截的程序", "Stopped lately"),
                L.T("最近 30 天被断网保护拦下的程序，按拦截次数排列。Windows 系统组件会代替许多程序联网，不能设为直连。",
                    "The programs protection stopped over the last 30 days, most first. Windows' own components connect on behalf of many programs, so they cannot go direct.")) { Margin = Padding.Empty };
            _dpBlocked = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            blocked.Add(_dpBlocked);
            col.Controls.Add(blocked);
            _dpBlockedWidth = blocked.ContentWidth;
            _dpBlockedShown = null;
            // Filled now, not through DrawDirectPage: coming from another page, the page is built
            // before it is the current one (OpenDirectPage rebuilds it, then shows it).
            FillDirectPageNow();
        }

        /// <summary>直连程序 follows new states and runs while it is shown.</summary>
        void DrawDirectPage()
        {
            if (_directPage == null || _current != _directPage) return;
            FillDirectPageNow();
        }

        void FillDirectPageNow()
        {
            if (_dpList == null || _dpList.IsDisposed) return;
            _dpAdd.Enabled = _app != null && CanSetDirect(_l);
            FillDirectList(_dpList, _dpListWidth, _l, ref _dpListShown);
            FillStoppedPrograms();
        }

        void FillStoppedPrograms()
        {
            LocalState l = _l;
            List<BlockedApp> all = Records.BlockedTop(30);
            List<string> direct = l != null ? l.DirectApps : new List<string>();
            bool can = _app != null && CanSetDirect(l);
            List<string> paths = all.Select(a => AppFinder.Locate(a.App, a.Path)).ToList();

            // Not found by the quick ways: the installed programs' folders are walked once, apart,
            // and the rows follow when that is done.
            List<string> missing = all.Where((a, i) => paths[i] == null && AppFinder.IsExeName(a.App) && !AppFinder.Searched(a.App)).Select(a => a.App).ToList();
            if (missing.Count > 0 && !_dpSearching)
            {
                _dpSearching = true;
                AppFinder.SearchAsync(missing, () =>
                {
                    try { BeginInvoke(new Action(() => { _dpSearching = false; DrawDirectPage(); })); }
                    catch { } // the window is gone
                });
            }

            string key = _hideIps + "#" + (l != null && l.Deployed) + (l != null && l.HelpersOutdated) + can + _dpSearching + AppFinder.Generation + "#" +
                         string.Join("|", direct) + "#" + string.Join("|", paths) + "#" +
                         string.Join("|", all.Select(x => x.App + "/" + x.Count + "/" + x.Last.Ticks + "/" + x.Sample));
            if (key == _dpBlockedShown) return;
            _dpBlockedShown = key;

            int w = _dpBlockedWidth;
            _dpBlocked.SuspendLayout();
            foreach (Control c in _dpBlocked.Controls.Cast<Control>().ToArray()) c.Dispose();
            _dpBlocked.Controls.Clear();
            if (all.Count == 0)
            {
                string none =
                    l != null && !l.Deployed ? L.T("尚未部署。", "Not set up yet.") :
                    l != null && l.HelpersOutdated ? L.T("自愈任务更新后开始记录。请在概览中点击「更新自愈任务」。", "Recording starts once the watchdog is updated: click Update the watchdog on the overview.") :
                    L.T("最近 30 天没有连接被拦截。", "Nothing was stopped in the last 30 days.");
                _dpBlocked.Controls.Add(Line(w, Mark.None, none));
            }
            for (int i = 0; i < all.Count; i++)
            {
                if (i > 0) _dpBlocked.Controls.Add(new Panel { Width = w, Height = 1, BackColor = Theme.Border, Margin = Ui.Pad(0, 6, 0, 6) });
                _dpBlocked.Controls.Add(StoppedRow(all[i], paths[i], w, direct, can));
            }
            _dpBlocked.ResumeLayout(true);
        }

        /// <summary>One program protection stopped: its icon, its file (or that none was found), how often and where to, and what can be done.</summary>
        Control StoppedRow(BlockedApp a, string path, int w, List<string> direct, bool can)
        {
            DirectOffer offer = OfferFor(a.App, path, direct);
            bool exe = AppFinder.IsExeName(a.App);
            Control side;
            if (offer == DirectOffer.Add)
            {
                string blockedExe = a.App, logged = a.Path;
                bool found = path != null && DirectApps.Exists(path);
                FlatButton b = new FlatButton(found ? L.T("设为直连", "Go direct") : L.T("选择文件…", "Choose the file…"), ButtonKind.Secondary,
                    found ? Theme.GlyphAdd : Theme.GlyphFolder) { Margin = Padding.Empty, Enabled = can };
                b.Click += (s, e) => AddBlockedApp(blockedExe, logged);
                if (!found) _dpTips.SetToolTip(b, L.T("未找到「", "\"") + a.App + L.T("」的程序文件，请选择它所在的位置", "\" was not found: pick where it is"));
                side = b;
            }
            else
            {
                string text, tip;
                Color color = Theme.Muted;
                if (offer == DirectOffer.Already)
                {
                    text = L.T("已直连", "Direct");
                    tip = null;
                    color = Theme.GoodText;
                }
                else if (!exe)
                {
                    text = L.T("Windows 内核，不能直连", "Windows itself; cannot go direct");
                    tip = L.T("这类连接由 Windows 内核或系统服务发出，没有单独的程序文件，无法单独放行。", "These connections come from Windows itself or a system service: there is no program file to let through on its own.");
                }
                else
                {
                    string why = (path != null ? DirectApps.Never(path) : null) ?? "";
                    string file = Path.GetFileName(path ?? a.App).ToLowerInvariant();
                    text = file == "msedgewebview2.exe" ? L.T("共用组件，不能直连", "Shared; cannot go direct") :
                           file == "exitlock.exe" || file.StartsWith("exitlock-mihomo") ? L.T("无需设置", "Not needed") :
                           file.StartsWith("verge-mihomo") || file.StartsWith("clash-verge") ? L.T("与内置内核冲突，不能直连", "Conflicts with the built-in core") :
                           DirectApps.IsBrowser(file) ? L.T("浏览器，不能直连", "A browser; cannot go direct") :
                           DirectApps.IsHost(file) && (path == null || !DirectApps.InWindows(path)) ? L.T("运行脚本，不能直连", "Runs scripts; cannot go direct") :
                           L.T("Windows 组件，不能直连", "Part of Windows; cannot go direct");
                    tip = why;
                }
                var label = new Label { Text = text, AutoSize = false, UseMnemonic = false, Font = Theme.Small, ForeColor = color, BackColor = Color.Transparent, Margin = Padding.Empty };
                label.Size = TextRenderer.MeasureText(text, Theme.Small);
                if (!string.IsNullOrEmpty(tip)) _dpTips.SetToolTip(label, tip);
                side = label;
            }

            var row = new Panel { Width = w, Margin = Ui.Pad(0, 2, 0, 2) };
            int icon = Ui.Px(28);
            var pic = new PictureBox { Size = new Size(icon, icon), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent, Image = AppIcon(path, icon) };
            pic.Disposed += (s, e) => { if (pic.Image != null) pic.Image.Dispose(); };
            int sw = side.Width;
            int tx = icon + Ui.Px(12), tw = w - tx - sw - Ui.Px(12);
            int lh = TextRenderer.MeasureText("中", Theme.Body).Height, sh = TextRenderer.MeasureText("中", Theme.Small).Height;

            string title = path != null ? Path.GetFileName(path) : Records.AppLabel(a.App);
            if (path != null && DirectApps.Exists(path))
            {
                string desc = DirectApps.Name(path);
                if (!string.Equals(desc, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)) title += " · " + desc;
            }
            var name = new Label
            {
                Text = title, AutoSize = false, AutoEllipsis = true, UseMnemonic = false, Font = Theme.Body, ForeColor = Theme.Text, BackColor = Color.Transparent,
                Width = tw, Height = lh, Location = new Point(tx, 0),
            };
            // where it is: its path, or that it was not found (yet)
            string where; Color whereColor = Theme.Muted;
            if (path != null) where = path;
            else if (!exe) where = L.T("无程序文件", "No program file");
            else if (_dpSearching && !AppFinder.Searched(a.App)) where = L.T("正在查找程序文件…", "Looking for the program file…");
            else { where = L.T("未找到程序文件", "The program file was not found"); whereColor = Theme.WarnText; }
            var whereLabel = new Label
            {
                Text = where, AutoSize = false, AutoEllipsis = true, UseMnemonic = false, Font = Theme.Small, ForeColor = whereColor, BackColor = Color.Transparent,
                Width = tw, Height = sh, Location = new Point(tx, name.Bottom + Ui.Px(2)),
            };
            if (path != null) _dpTips.SetToolTip(whereLabel, path);
            string last = a.Last.Date == DateTime.Today ? a.Last.ToString("HH:mm") : a.Last.ToString(L.T("M月d日 HH:mm", "MMM d HH:mm"), L.English ? System.Globalization.CultureInfo.InvariantCulture : System.Globalization.CultureInfo.CurrentCulture);
            var stats = new Label
            {
                Text = L.T("拦截 " + a.Count + " 次，最近一次 " + last + "，目标 ", "Stopped " + a.Count + (a.Count == 1 ? " time" : " times") + ", last " + last + ", to ") + M(a.Sample) +
                       (a.Days > 1 ? L.T("，共 " + a.Days + " 天", ", on " + a.Days + " days") : ""),
                AutoSize = false, AutoEllipsis = true, UseMnemonic = false, Font = Theme.Small, ForeColor = Theme.Muted, BackColor = Color.Transparent,
                Width = tw, Height = sh, Location = new Point(tx, whereLabel.Bottom + Ui.Px(1)),
            };
            row.Height = Math.Max(Math.Max(stats.Bottom, icon), side.Height) + Ui.Px(2);
            pic.Location = new Point(0, (row.Height - icon) / 2);
            side.Location = new Point(w - sw, (row.Height - side.Height) / 2);
            row.Controls.Add(pic);
            row.Controls.Add(name);
            row.Controls.Add(whereLabel);
            row.Controls.Add(stats);
            row.Controls.Add(side);
            return row;
        }
    }
}

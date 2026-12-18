using System;
using System.Windows.Forms;

namespace ExitLock
{
    sealed partial class WizardForm
    {
        // ------------------------------------------------------------ 一键自建跳板
        //
        // Under the jump boxes: 用我的 VPS 装一个跳板… asks for the VPS's SSH login (VpsForm), installs a
        // VLESS REALITY jump there (VpsJump) and puts its link into 跳板 1 when that is empty, else 跳板 2.

        StatusLine _lbVps;

        Control BuildVpsRow(int width)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Ui.Pad(0, 4, 0, 0) };
            FlatButton b = Btn(L.T("用我的 VPS 装一个跳板…", "Make a jump on my VPS…"), (s, e) => MakeVpsJump(), ButtonKind.Ghost, Theme.GlyphServer);
            b.Margin = Ui.Pad(0, 0, 0, 4);
            panel.Controls.Add(b);
            _lbVps = new StatusLine(width) { Margin = Padding.Empty };
            _lbVps.Set(null, "");
            panel.Controls.Add(_lbVps);
            return panel;
        }

        void MakeVpsJump()
        {
            VpsJumpResult r = VpsForm.Ask(this);
            if (r == null || !r.Ok) return;
            TextBox box = _tbJ1.Text.Trim().Length == 0 ? _tbJ1 : _tbJ2;
            box.Text = r.Link;
            _lbVps.Set(r.PortReachable ? Mark.Ok : Mark.Warn, VpsForm.Summary(r));
        }
    }
}

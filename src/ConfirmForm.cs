using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>主题化的确认弹层，替代系统 MessageBox（系统弹窗是白底方角，和整体风格不搭）。</summary>
    public class ConfirmForm : Form
    {
        /// <summary>构造确认窗。showCancel=false 时只有一颗确认按钮（纯提示）。</summary>
        public ConfirmForm(string caption, string message, string okText, bool danger, bool showCancel)
            : this(caption, message, okText, danger, showCancel, "取消")
        {
        }

        /// <summary>同上，但可以自定义次要按钮的文案（比如「知道了」）。</summary>
        public ConfirmForm(string caption, string message, string okText, bool danger, bool showCancel, string cancelText)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            BackColor = Theme.Bg;
            ClientSize = new Size(Theme.Px(420), Theme.Px(176));
            Font = Theme.F(9.5f);
            KeyPreview = true;
            try { Icon = App.AppIcon; } catch { }

            // 顶部警示图标：圆底 + 叹号
            IconBadge badge = new IconBadge(danger);
            badge.SetBounds(Theme.Px(24), Theme.Px(24), Theme.Px(34), Theme.Px(34));
            Controls.Add(badge);

            PassLabel cap = new PassLabel();
            cap.Text = caption;
            cap.ForeColor = Theme.Text;
            cap.BackColor = Color.Transparent;
            cap.Font = Theme.F(11.5f, FontStyle.Bold);
            cap.SetBounds(Theme.Px(70), Theme.Px(26), Theme.Px(320), Theme.Px(26));
            Controls.Add(cap);

            PassLabel msg = new PassLabel();
            msg.Text = message;
            msg.ForeColor = Theme.Dim;
            msg.BackColor = Color.Transparent;
            msg.Font = Theme.F(9.5f);
            // 说明文字高度按实际排版算：以前固定 56px，稍长一点的提示（比如热键被占用、
            // 注册表写入失败的原因）会被裁掉半截，用户根本看不到完整说明。
            int msgW = Theme.Px(326);
            int baseH = Theme.Px(176);
            int msgH = Theme.Px(56);
            Size need = TextRenderer.MeasureText(message == null ? "" : message, msg.Font,
                new Size(msgW, 4000), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            if (need.Height + Theme.Px(6) > msgH) msgH = need.Height + Theme.Px(6);
            int formH = baseH + Math.Max(0, msgH - Theme.Px(56));
            ClientSize = new Size(Theme.Px(420), formH);
            msg.SetBounds(Theme.Px(70), Theme.Px(56), msgW, msgH);
            Controls.Add(msg);

            int by = formH - Theme.Px(54);
            int bh = Theme.Px(36);

            RButton cancel = null;
            if (showCancel)
            {
                cancel = new RButton();
                cancel.Text = cancelText;
                cancel.Kind = BtnKind.Ghost;
                cancel.SetBounds(Theme.Px(420) - Theme.Px(214), by, Theme.Px(92), bh);
                cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
                Controls.Add(cancel);
            }

            RButton ok = new RButton();
            ok.Text = okText;
            ok.Kind = danger ? BtnKind.Danger : BtnKind.Primary;
            ok.SetBounds(Theme.Px(420) - Theme.Px(112), by, Theme.Px(92), bh);
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            Shown += delegate { try { ok.Focus(); } catch { } };

            Theme.ApplyWindowRegion(this);
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    // 键盘切到“取消”后按回车要执行取消，不能因为窗体统一拦 Enter 又变成确定/删除
                    DialogResult = (cancel != null && ActiveControl == cancel) ? DialogResult.Cancel : DialogResult.OK;
                    Close();
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };

        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Theme.ApplyWindowRegion(this); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }

        static bool Run(IWin32Window owner, string caption, string message, string okText, bool danger, bool showCancel)
        {
            using (ConfirmForm f = new ConfirmForm(caption, message, okText, danger, showCancel))
            {
                f.StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
                return App.ShowModalSafe(f, owner) == DialogResult.OK;
            }
        }

        /// <summary>危险操作（删除）：红色实心确认按钮 + 取消。</summary>
        public static bool Delete(IWin32Window owner, string caption, string message)
        {
            return Run(owner, caption, message, "删除", true, true);
        }

        /// <summary>普通确认：蓝色实心确认 + 取消。</summary>
        public static bool Ask(IWin32Window owner, string caption, string message, string okText)
        {
            return Run(owner, caption, message, okText, false, true);
        }

        /// <summary>纯提示：只有一颗「知道了」。</summary>
        public static void Tell(IWin32Window owner, string caption, string message)
        {
            Run(owner, caption, message, "知道了", false, false);
        }
    }

    /// <summary>小圆形图标徽标：危险=红底叹号，普通=蓝底叹号。</summary>
    class IconBadge : Control
    {
        readonly bool danger;

        public IconBadge(bool danger)
        {
            this.danger = danger;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent is Form ? Theme.Bg : (Parent != null ? Parent.BackColor : Theme.Bg);
            if (parentBg.A != 255) parentBg = Theme.Bg;
            using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);

            Color fill = danger ? Color.FromArgb(26, Theme.Danger) : Color.FromArgb(26, Theme.Accent);
            Color fg = danger ? Theme.Danger : Theme.Accent;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, r, r.Width / 2, fill);
            // 叹号按参考图（Phosphor exclamation-mark，256 viewBox）的几何画：
            // 字体里的「!」受基线影响，视觉重心总是偏上；这里用圆角竖条 + 圆点，水平/垂直都按几何居中。
            float s = r.Width / 256f;
            float cx = r.Left + r.Width / 2f + 0.5f;
            float barW = 20f * s, barH = 120f * s, rad = barW / 2f;
            float barX = cx - barW / 2f, barY = r.Top + 40f * s;
            using (SolidBrush b = new SolidBrush(fg))
            {
                g.FillEllipse(b, barX, barY, barW, barW);
                g.FillEllipse(b, barX, barY + barH - barW, barW, barW);
                g.FillRectangle(b, barX, barY + rad, barW, barH - barW);
                float dr = 20f * s;
                g.FillEllipse(b, cx - dr, r.Top + 200f * s - dr, dr * 2f, dr * 2f);
            }
        }
    }
}

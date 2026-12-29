using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 轻量浮层提示：圆角卡片 + 强调色描边 + 居中文案，自己消失。
    /// 只用来给「复制成功」这类一次性动作一个回声，不抢焦点、不阻塞操作。
    ///
    /// 圆角靠「底色跟随父容器 + 抗锯齿画圆角卡片」实现，不设 Region：
    /// 设 Region 的话四角会被 GDI 硬裁出锯齿，描边还会被切掉一截。
    /// </summary>
    class Toast : Control
    {
        string text = "";
        Color accent = Color.Empty;
        Timer timer;

        public Toast()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Visible = false;
            Font = Theme.F(9f);
            BackColor = Theme.Card;
        }

        public void Popup(string msg, Point centerX, int y, int lifeMs)
        {
            Popup(msg, centerX, y, lifeMs, Theme.Accent);
        }

        public void Popup(string msg, Point centerX, int y, int lifeMs, Color color)
        {
            text = msg == null ? "" : msg;
            accent = color;
            // 夹在自己的父容器里（页面可能有内边距，用窗体的宽度会算出界）
            int parentW = 0;
            if (Parent != null) parentW = Parent.ClientSize.Width;
            else
            {
                Form host = FindForm();
                if (host != null) parentW = host.ClientSize.Width;
            }
            Size sz = TextRenderer.MeasureText(text, Font);
            int pad = Theme.Px(6);
            int w = sz.Width + Theme.Px(30);
            // 长文案不能比可用宽度还宽，否则左右怎么夹都会有一侧露到容器外
            if (parentW > 0)
            {
                int availW = Math.Max(Theme.Px(40), parentW - pad * 2);
                if (w > availW) w = availW;
            }
            int h = Theme.Px(30);
            int x = centerX.X - w / 2;
            if (parentW > 0)
            {
                int maxX = parentW - pad - w;
                if (maxX < pad) maxX = pad;
                if (x < pad) x = pad;
                if (x > maxX) x = maxX;
            }
            else if (x < pad) x = pad;
            SetBounds(x, y, w, h);
            // 四角露出来的就是页面底色，和父容器保持一致，不能留一块白方块
            BackColor = Parent != null ? Parent.BackColor : Theme.Bg;
            Visible = true;
            BringToFront();
            Invalidate();

            if (timer == null)
            {
                timer = new Timer();
                timer.Interval = 1500;
                timer.Tick += delegate { timer.Stop(); Visible = false; };
            }
            timer.Stop();
            if (lifeMs > 0) timer.Interval = lifeMs;
            timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 外扩半像素，圆角外侧的抗锯齿过渡落在底色上，不会切掉描边
            Rectangle r = new Rectangle(1, 1, Width - 3, Height - 3);
            Color c = accent == Color.Empty ? Theme.Accent : accent;
            Theme.FillRound(g, r, Theme.Px(8), Theme.Card);
            Theme.StrokeRound(g, r, Theme.Px(8), c);
            Rectangle tr = new Rectangle(Theme.Px(10), 0, Width - Theme.Px(20), Height);
            Theme.Txt(g, text, Font, c, tr, Theme.CenterMid);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
            base.Dispose(disposing);
        }
    }
}

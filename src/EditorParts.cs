using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>关键字标签区：一排排小胶囊，右侧 × 删除。</summary>
    public class ChipList : Control
    {
        public List<string> Values = new List<string>();
        public event EventHandler Changed;

        List<Rectangle> rects = new List<Rectangle>();
        int chipH, gap, padH, padV;
        int hoverDel = -1;
        int scrollY;          // 标签超过可视高度时可滚，避免第二排以后被裁掉又看不到
        int contentH;

        public ChipList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            // 高度 56px 的框里要放得下两排：26+8 的间距放不下第二排的下半截
            chipH = Theme.Px(24); gap = Theme.Px(6); padH = Theme.Px(10); padV = Theme.Px(6);
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Relayout(); }

        void Relayout()
        {
            rects.Clear();
            if (Values.Count == 0) { contentH = 0; scrollY = 0; return; }
            Font f = Theme.F(9.5f);
            int x = padH, y = padV;
            int maxW = Math.Max(Theme.Px(40), Width - padH * 2);
            for (int i = 0; i < Values.Count; i++)
            {
                int w = TextRenderer.MeasureText(Values[i], f).Width + Theme.Px(34);
                if (w > maxW) w = maxW;   // 关键字允许到 20 字符，超长时收窄胶囊，文字由 EndEllipsis 省略，避免把 × 挤出可视区
                if (x + w > Width - padH && x > padH) { x = padH; y += chipH + gap; }
                rects.Add(new Rectangle(x, y, w, chipH));
                x += w + gap;
            }
            contentH = y + chipH + padV;
            ClampScroll();
        }

        void ClampScroll()
        {
            int max = Math.Max(0, contentH - Height);
            if (scrollY > max) scrollY = max;
            if (scrollY < 0) scrollY = 0;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (contentH <= Height) return;
            if (e.Delta == 0) return;
            // 先乘后除：触控板小 Delta 按比例滚动，常规滚轮（120）仍是 30px
            scrollY -= e.Delta * Theme.Px(30) / 120;
            ClampScroll();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent != null ? Parent.BackColor : Theme.Card;
            if (parentBg.A != 255) parentBg = Theme.Bg;
            using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);
            Rectangle box = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(g, box, Theme.Px(8), Theme.Field);
            Theme.StrokeRound(g, box, Theme.Px(8), Theme.Border);
            if (rects.Count != Values.Count) Relayout();
            Font f = Theme.F(9.5f);
            for (int i = 0; i < Values.Count && i < rects.Count; i++)
            {
                Rectangle r = rects[i];
                r.Offset(0, -scrollY);
                if (r.Bottom < 0 || r.Top > Height) continue;
                // 浅蓝胶囊：底色用 AccentSoft、文字用 Accent，跟蓝色主题一致；
                // 白底 + 灰边在深色/浅色主题里都显得突兀（尤其深色下像一块白斑）。
                Theme.FillRound(g, r, r.Height / 2, Theme.AccentSoft);
                // 一圈同色系描边给点厚度：纯平涂在浅色底上显得发虚
                Theme.StrokeRound(g, r, r.Height / 2, i == hoverDel ? Theme.Accent : Theme.AccentHi);
                Rectangle rt = new Rectangle(r.X + Theme.Px(11), r.Y, r.Width - Theme.Px(34), r.Height);
                Theme.Txt(g, Values[i], f, Theme.Accent, rt, Theme.LeftMid);
                Rectangle rx = new Rectangle(r.Right - Theme.Px(24), r.Y, Theme.Px(20), r.Height);
                Theme.Txt(g, "×", Theme.F(10f), i == hoverDel ? Theme.Danger : Theme.AccentHi, rx, Theme.CenterMid);
            }
            if (Values.Count == 0)
                Theme.Txt(g, "还没有关键字，下面输入后按回车添加", Theme.F(9f), Theme.Dim2,
                          new Rectangle(padH, padV, Width - padH * 2, chipH), Theme.LeftMid);
        }

        Rectangle DelRect(int i)
        {
            Rectangle r = rects[i];
            r.Offset(0, -scrollY);
            return new Rectangle(r.Right - Theme.Px(24), r.Y, Theme.Px(24), r.Height);
        }

        int HitDel(Point p)
        {
            for (int i = 0; i < rects.Count && i < Values.Count; i++)
                if (DelRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            // 只有悬在 × 上才是手型，避免“整块可点”的误会
            int over = HitDel(e.Location);
            if (over != hoverDel) { hoverDel = over; Invalidate(); }
            Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverDel != -1) { hoverDel = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            // 只响应左键：右键点 × 不应该静默删掉关键字
            if (e.Button != MouseButtons.Left) return;
            Focus();                        // 拿到焦点才能收到滚轮消息
            int i = HitDel(e.Location);
            if (i < 0) return;              // 点标签本体不删，只有点右侧 × 才删
            Values.RemoveAt(i);
            Relayout();
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        public void Add(string s)
        {
            // 和 Snippet.KeyList 保持一致：逗号/分号/竖线/空格都算分隔符，
            // 否则 `log;trace` 保存后重新打开会被 SetAll 拆成两个。
            string[] parts = Snippet.KeyList(s);
            if (parts.Length == 0) return;
            bool changed = false;
            for (int p = 0; p < parts.Length; p++)
            {
                string one = parts[p];
                if (one.Length == 0) continue;
                if (one.Length > Snippet.MaxKeywordLength) continue;
                bool dup = false;
                for (int i = 0; i < Values.Count; i++)
                    if (string.Equals(Values[i], one, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (dup) continue;
                Values.Add(one);
                changed = true;
            }
            if (!changed) return;
            Relayout();
            // 新加的标签如果落在可视区外，滚到底让它可见（否则用户以为没加进去）
            scrollY = Math.Max(0, contentH - Height);
            ClampScroll();
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        public void SetAll(string csv)
        {
            Values.Clear();
            if (!string.IsNullOrEmpty(csv))
            {
                string[] parts = Snippet.KeyList(csv);
                for (int i = 0; i < parts.Length; i++)
                {
                    string s = parts[i];
                    if (s.Length == 0 || s.Length > Snippet.MaxKeywordLength) continue;
                    bool dup = false;
                    for (int k = 0; k < Values.Count; k++)
                        if (string.Equals(Values[k], s, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (!dup) Values.Add(s);
                }
            }
            Relayout();
            Invalidate();
        }

        public string ToCsv()
        {
            return string.Join(", ", Values.ToArray());
        }
    }

    /// <summary>插入占位符面板：搜索 + 分类 + 标签点选。</summary>
    public class PlaceholderPicker : Panel
    {
        public event Action<string> Picked;
        public event EventHandler Closed;

        InputBox search;
        FlowLayoutPanel flow;
        List<RButton> tabs = new List<RButton>();
        string[] catNames = new string[] { "全部", "日期和时间", "剪贴板", "随机", "输入", "其他" };
        int activeCat = 0;

        static readonly string[][] catItems = new string[][]
        {
            new string[] { },
            new string[] { "{date}", "{time}", "{datetime}", "{date:yyyy年M月d日}", "{date:yyyyMMdd}", "{time:HH:mm:ss}" },
            new string[] { "{clipboard}" },
            new string[] { "{random:1-100}", "{random:甲乙丙丁}" },
            new string[] { "{input:提示文字}", "{input:你的名字}", "{cursor}" },
            new string[] { "{uuid}", "{{" }
        };

        public PlaceholderPicker()
        {
            DoubleBuffered = true;
            BackColor = Theme.Card;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

            Label t = new Label();
            t.Text = "插入占位符";
            t.Font = Theme.F(11f, FontStyle.Bold);
            t.ForeColor = Theme.Text;
            t.BackColor = Color.Transparent;
            t.SetBounds(Theme.Px(18), Theme.Px(14), Theme.Px(300), Theme.Px(26));
            Controls.Add(t);

            RButton x = new RButton();
            x.Text = "✕";
            x.Kind = BtnKind.Subtle;
            x.Borderless = true;
            x.SetBounds(Theme.Px(600), Theme.Px(12), Theme.Px(30), Theme.Px(28));
            x.Click += delegate { HidePicker(); };
            Controls.Add(x);

            search = new InputBox(false);
            search.Placeholder = "搜索占位符…";
            search.Box.HintWhenFocused = true;
            search.SetBounds(Theme.Px(18), Theme.Px(48), Theme.Px(612), Theme.Px(38));
            search.Box.TextChanged += delegate { FillTags(); };
            // 单行 HintBox 会吞掉 Esc，只发 SpecialKey；在占位符搜索框里按 Esc 收起选择器
            search.Box.SpecialKey += delegate(Keys k) { if (k == Keys.Escape) HidePicker(); };
            Controls.Add(search);

            for (int i = 0; i < catNames.Length; i++)
            {
                RButton b = new RButton();
                b.Text = catNames[i];
                b.Kind = BtnKind.Subtle;
                b.Borderless = true;
                b.Tag = i;
                b.Click += delegate (object o, EventArgs e)
                {
                    activeCat = (int)((RButton)o).Tag;
                    UpdateTabs();
                    FillTags();
                };
                Controls.Add(b);
                tabs.Add(b);
            }

            flow = new FlowLayoutPanel();
            flow.AutoScroll = true;
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = true;
            flow.BackColor = Theme.Card;
            flow.SetBounds(Theme.Px(14), Theme.Px(136), Theme.Px(620), Theme.Px(240));
            Controls.Add(flow);
        }

        void UpdateTabs()
        {
            int x = Theme.Px(14);
            for (int i = 0; i < tabs.Count; i++)
            {
                Font f = Theme.F(9f);
                int w = TextRenderer.MeasureText(tabs[i].Text, f).Width + Theme.Px(20);
                tabs[i].SetBounds(x, Theme.Px(96), w, Theme.Px(28));
                // RButton 自绘文字不读 ForeColor，必须用 IconColorOverride 才能高亮当前分类
                tabs[i].IconColorOverride = i == activeCat ? Theme.Accent : Color.Empty;
                tabs[i].Invalidate();
                x += w + Theme.Px(4);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateTabs();
            if (flow != null) flow.SetBounds(Theme.Px(14), Theme.Px(136), Width - Theme.Px(28), Height - Theme.Px(150));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, r, Theme.Px(10), Theme.Card);
            Theme.StrokeRound(e.Graphics, r, Theme.Px(10), Theme.Border);
            using (Pen p = new Pen(Theme.BorderSoft))
                e.Graphics.DrawLine(p, Theme.Px(14), Theme.Px(86), Width - Theme.Px(14), Theme.Px(86));
        }

        public void ShowPicker(string initial)
        {
            search.Box.Text = "";
            activeCat = 0;
            UpdateTabs();
            FillTags();
            BringToFront();
            Visible = true;
            search.FocusBox();
        }

        public void ClosePicker()
        {
            if (Visible) HidePicker();
        }

        void HidePicker()
        {
            Visible = false;
            if (Closed != null) Closed(this, EventArgs.Empty);
        }

        void FillTags()
        {
            if (flow == null) return;
            flow.SuspendLayout();
            while (flow.Controls.Count > 0)
            {
                Control c = flow.Controls[0];
                flow.Controls.RemoveAt(0);
                c.Dispose();
            }
            string q = search == null ? "" : search.Box.Text.Trim().ToLowerInvariant();
            for (int c = 1; c < catItems.Length; c++)
            {
                if (activeCat != 0 && activeCat != c) continue;
                for (int i = 0; i < catItems[c].Length; i++)
                {
                    string ph = catItems[c][i];
                    if (q.Length > 0 && ph.ToLowerInvariant().IndexOf(q) < 0) continue;
                    RButton tag = new RButton();
                    tag.Text = ph;
                    tag.Kind = BtnKind.Pill;
                    tag.Font = Theme.F(9f);
                    tag.Radius = Theme.Px(15);
                    tag.Margin = new Padding(Theme.Px(3));
                    tag.Tag = ph;
                    tag.Click += delegate (object o, EventArgs e)
                    {
                        string v = Convert.ToString(((RButton)o).Tag);
                        if (Picked != null) Picked(v);
                        HidePicker();
                    };
                    int w = TextRenderer.MeasureText(ph, Theme.F(9f)).Width + Theme.Px(22);
                    tag.Size = new Size(w, Theme.Px(30));
                    flow.Controls.Add(tag);
                }
            }
            flow.ResumeLayout();
        }
    }
}

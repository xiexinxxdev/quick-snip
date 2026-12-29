using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.ComponentModel;
using System.Reflection;

namespace QuickSnip
{
    public enum BtnKind { Primary, Ghost, Subtle, Danger, Pill, DangerOutline }

    /// <summary>不挡鼠标的 Label：命中测试直接返回 HTTRANSPARENT，让点击落到父窗体上（用于标题栏拖动）。</summary>
    public class PassLabel : Label
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) { m.Result = (IntPtr)(-1); return; }
            base.WndProc(ref m);
        }
    }

    public class BuffPanel : Panel
    {
        public BuffPanel()
        {
            DoubleBuffered = true;
            // 卡片是整块重画的（圆角+描边），窗口放大时如果只重画新露出的部分，
            // 旧的圆角描边会留在卡片内部。ResizeRedraw 让尺寸一变就整块重画。
            SetStyle(ControlStyles.ResizeRedraw, true);
        }
    }

    public class RButton : Control
    {
        public BtnKind Kind = BtnKind.Ghost;
        public bool Borderless = false;   // 标题栏那种纯图标按钮：平时无边框无底色，只在悬停时给一层浅底
        public int Radius = 8;
        public string Icon;               // 图标名（见 IconsData），有值时画图标而不是文字
        public float IconScale = 0.58f;
        public int IconGap = -1;
        public Color FillColor = Color.Empty;
        /// <summary>强制图标/文字颜色（A=0 不覆盖）；固定按钮用它表达选中态。</summary>
        public Color IconColorOverride = Color.Empty;
        public bool LeftAlign;
        public int IconRotate = 0;
        public bool IconLeftOfText = false;  // 图标在文字左边（图标+文字组合按钮）
        public bool OnCard = false;          // 位于白色卡片上（背景取卡片色，而不是窗体底色）
        bool hover, down;

        public RButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            Font = Theme.F(10f);
            ForeColor = Theme.Text;
            BackColor = Color.Transparent;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; OnClick(EventArgs.Empty); }
            base.OnKeyDown(e);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            SyncBackColor();
        }

        void SyncBackColor()
        {
            Color want;
            try
            {
                InputBox ib = Parent as InputBox;
                // 挂在输入框里的图标一律跟输入框当前底色走（OnCard 在这里会让它变白，出现一块方框）
                if (ib != null) want = ib.CurrentBack;
                else if (OnCard) want = Theme.Card;
                else if (Parent is Form) want = Parent.BackColor;
                else if (Parent != null && Parent.BackColor.A == 255) want = Parent.BackColor;
                else want = Theme.Bg;
            }
            catch { want = Theme.Bg; }
            if (BackColor != want)
            {
                try { BackColor = want; } catch { }
            }
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }


        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }


        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            SyncBackColor();
            Color parentBg = BackColor.A == 255 ? BackColor : Theme.Bg;
            if (parentBg.A != 255) parentBg = Theme.Bg;
            using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);

            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height));
            Color fill, text = Theme.Text;
            if (Borderless)
            {
                if (Kind == BtnKind.Danger) fill = hover ? Color.FromArgb(46, Theme.Danger) : Color.Transparent;
                else fill = hover ? Theme.Hover : Color.Transparent;
                text = Kind == BtnKind.Subtle ? Theme.Dim : (Kind == BtnKind.Danger ? Theme.Danger : Theme.Text);
                if (fill.A > 0) Theme.FillRound(g, r, Radius, fill);
                if (Enabled == false) text = Theme.Dim2;
                if (IconColorOverride.A > 0) text = IconColorOverride;
                DrawContent(g, r, text);
                return;
            }
            if (Kind == BtnKind.Primary)
            {
                fill = down ? Theme.Accent : (hover ? Theme.AccentHi : Theme.Accent);
                text = Color.White;
            }
            else if (Kind == BtnKind.Danger)
            {
                // 实心红按钮：确认删除这类不可撤销的动作
                fill = down ? Color.FromArgb(220, Theme.Danger)
                     : (hover ? Color.FromArgb(235, Theme.Danger) : Theme.Danger);
                text = Color.White;
            }
            else if (Kind == BtnKind.Subtle)
            {
                fill = hover ? Theme.Hover : Color.Transparent;
                text = Theme.Dim;
            }
            else if (Kind == BtnKind.DangerOutline)
            {
                fill = hover ? Color.FromArgb(28, Theme.Danger) : Color.Transparent;
                text = Theme.Danger;
            }
            else if (Kind == BtnKind.Pill)
            {
                fill = (hover || down) ? Theme.AccentSoftHi : Theme.AccentSoft;
                text = Theme.Accent;
                if (down) text = Theme.AccentHi;
            }
            else
            {
                fill = hover ? Theme.Hover : Theme.Field;
                text = Theme.Text;
            }
            if (FillColor.A > 0) fill = hover ? Theme.Hover : FillColor;
            if (fill.A > 0) Theme.FillRound(g, r, Radius, fill);
            if (Kind == BtnKind.Ghost) Theme.StrokeRound(g, r, Radius, !Enabled ? Theme.BorderSoft : (hover ? Theme.Accent : Theme.Border));
            if (Kind == BtnKind.DangerOutline) Theme.StrokeRound(g, r, Radius, Enabled ? Theme.Danger : Theme.BorderSoft);
            if (Kind == BtnKind.Pill && hover) Theme.StrokeRound(g, r, Radius, Theme.Accent);
            if (Enabled == false) text = Theme.Dim2;
            if (IconColorOverride.A > 0) text = IconColorOverride;
            DrawContent(g, r, text);
        }

        /// <summary>画图标或文字（图标优先；IconLeftOfText 时图标+文字并排）。</summary>
        void DrawContent(Graphics g, Rectangle r, Color color)
        {
            if (Icon == null || !Icons.Has(Icon))
            {
                if (Text.Length > 0) Theme.Txt(g, Text, Font, color, r, Theme.CenterMid);
                return;
            }
            if (!IconLeftOfText || Text.Length == 0)
            {
                Icons.Draw(g, Icon, new RectangleF(r.X, r.Y, r.Width, r.Height), color, IconScale, IconRotate);
                return;
            }
            // 图标 + 文字作为一个整体居中，二者间距固定，避免文字被推到很远处
            int ic = (int)(r.Height * 0.58f);
            int gap = IconGap >= 0 ? Theme.Px(IconGap) : Theme.Px(5);
            Size ts = TextRenderer.MeasureText(Text, Font);
            int total = ic + gap + ts.Width;
            float startX = LeftAlign ? r.X + Theme.Px(14) : r.X + (r.Width - total) / 2f;
            if (startX < r.X + Theme.Px(4)) startX = r.X + Theme.Px(4);
            Icons.Draw(g, Icon, new RectangleF(startX, r.Y + (r.Height - ic) / 2f, ic, ic), color, 1f, IconRotate);
            Rectangle tr = new Rectangle((int)(startX + ic + gap), r.Y, ts.Width + Theme.Px(2), r.Height);
            Theme.Txt(g, Text, Font, color, tr, Theme.LeftMid);
        }
    }

    public class RToggle : Control
    {
        bool on;
        public bool Checked
        {
            get { return on; }
            set { if (on != value) { on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } }
        }
        public event EventHandler CheckedChanged;

        public RToggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Theme.Px(38), Theme.Px(21));
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; Checked = !Checked; }
            base.OnKeyDown(e);
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            base.OnClick(e);
        }


        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent is Form ? Theme.Bg : (Parent != null ? Parent.BackColor : Theme.Card);
            if (parentBg.A != 255) parentBg = Theme.Bg;
            using (SolidBrush b = new SolidBrush(parentBg)) g.FillRectangle(b, ClientRectangle);
            // 高度过小时胶囊内径会变成 <=0，FillEllipse 拿负宽高会在绘制里抛异常（等于闪退）
            int d = Height - 2 - Theme.Px(4);
            if (Width < Theme.Px(12) || d <= 0) return;
            Rectangle r = new Rectangle(0, 1, Width - 1, Height - 2);
            Theme.FillRound(g, r, r.Height / 2, on ? Theme.Accent : Theme.Border);
            int x = on ? r.Right - d - Theme.Px(2) : r.X + Theme.Px(2);
            using (SolidBrush b = new SolidBrush(Color.White))
                g.FillEllipse(b, x, r.Y + Theme.Px(2), d, d);
        }
    }

    public class HintBox : TextBox
    {
        public string Hint = "";
        public Color HintColor = Theme.Dim2;
        public bool HintWhenFocused = false;
        // 主题重绘时不要覆盖底色（贴在白卡片上的输入框用）
        public bool KeepBackColor = false;

        /// <summary>Enter / Esc 在单行 TextBox 里不会走 KeyDown，这里在 WndProc 抓。</summary>
        public event Action<Keys> SpecialKey;

        /// <summary>滚轮滚不动时交给这个容器去滚（整页滚动条）。</summary>
        public ScrollableControl WheelTarget;

        /// <summary>
        /// 滚轮滚不动时的回调（比 WheelTarget 更通用：页面不用 AutoScroll，自己管竖向滚动条）。
        /// </summary>
        public Action<int> WheelScroll;

        /// <summary>多行编辑时 Enter 是换行，不该被 SpecialKey 当成“提交”。</summary>
        public bool MultilineEnter;

        bool CanScrollInside()
        {
            if (!Multiline || ScrollBars == ScrollBars.None || TextLength == 0) return false;
            // 同上：不要用 GetPositionFromCharIndex，文本刚变化时它的坐标不可信。
            if (TextLength > 20000) return true;
            try
            {
                int wrapW = Math.Max(Theme.Px(40), ClientSize.Width - Theme.Px(4));
                Size sz = TextRenderer.MeasureText(Text, Font, new Size(wrapW, Theme.MeasureCap),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
                return sz.Height > ClientSize.Height - Theme.Px(4);
            }
            catch { return false; }
        }

        /// <summary>双击时用我们自己的词表选词（系统那套会把引号、冒号一起选进来）。</summary>
        bool TryWordSelect()
        {
            if (!Multiline) return false;
            string s = Text;
            if (string.IsNullOrEmpty(s)) return false;
            int idx = GetCharIndexFromPosition(PointToClient(Cursor.Position));
            int a, b;
            if (!WordSel.Expand(s, idx, out a, out b)) return false;
            Select(a, b - a);
            return true;
        }

        protected override void WndProc(ref Message m)
        {
            // 0x020A = WM_MOUSEWHEEL：框里没得滚，就把滚轮让给外层页面
            if (m.Msg == 0x020A && !CanScrollInside())
            {
                int delta = (short)((long)m.WParam >> 16);
                if (WheelScroll != null) { WheelScroll(delta); return; }
                if (WheelTarget != null)
                {
                    ScrollableControl sc = WheelTarget;
                    Point sp = sc.AutoScrollPosition;
                    int ny = -sp.Y - delta;
                    int maxY = Math.Max(0, sc.AutoScrollMinSize.Height - sc.ClientSize.Height);
                    if (ny < 0) ny = 0;
                    if (ny > maxY) ny = maxY;
                    sc.AutoScrollPosition = new Point(-sp.X, ny);
                    return;
                }
            }
            // 0x0203 = WM_LBUTTONDBLCLK：自己算词边界，交给系统的话会带上引号和冒号
            if (m.Msg == 0x0203 && Multiline)
            {
                if (TryWordSelect()) return;
            }
            if (m.Msg == 0x0100)
            {
                int vk = (int)m.WParam;
                // 多行编辑框里的回车要留给 Edit 控件自己插换行，只有 Esc 才拦截
                if (vk == 27 || (vk == 13 && !MultilineEnter))
                {
                    if (SpecialKey != null) SpecialKey(vk == 13 ? Keys.Enter : Keys.Escape);
                    return;
                }
            }
            base.WndProc(ref m);
            if (m.Msg == 0x000F)
            {
                if (TextLength == 0 && (HintWhenFocused || !Focused) && !string.IsNullOrEmpty(Hint))
                {
                    try
                    {
                        using (Graphics g = Graphics.FromHwnd(Handle))
                        {
                            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                            Rectangle r = new Rectangle(0, 0, Width, Math.Min(Height, Font.Height + Theme.Px(2)));
                            Theme.Txt(g, Hint, Font, HintColor, r, Theme.LeftMid);
                        }
                    }
                    catch { }
                }
            }
        }
    }

    public class InputBox : Panel
    {
        public HintBox Box;
        string placeholder = "";
        public string Placeholder
        {
            get { return placeholder; }
            set
            {
                placeholder = value == null ? "" : value;
                HintBox hb = Box as HintBox;
                if (hb != null) { hb.Hint = placeholder; hb.Invalidate(); }
            }
        }
        public bool Flat;
        // 外框保持原来的 8px 圆角描边；只取消内层原生 TextBox 的圆角 Region 裁剪，让内框保持矩形
        bool squareInner;
        public bool SquareInner
        {
            get { return squareInner; }
            set
            {
                squareInner = value;
                if (value && Box != null && Box.Region != null)
                {
                    Region r = Box.Region;
                    Box.Region = null;
                    r.Dispose();
                }
            }
        }
        bool focused;

        // 右侧内嵌的「清空」小叉：由面板自己画，不用子控件，焦点态切换时不会留下色差方块
        bool showClear;
        // 打开内嵌小叉时自动把右边距撑开：内层 TextBox 是 Dock=Fill，
        // 右内边距不够的话它会一直盖到框右缘，把小叉遮住、还会露出一条色差。
        public bool ShowClear
        {
            get { return showClear; }
            set
            {
                if (showClear == value) return;
                showClear = value;
                UpdateRightPadding();
                Invalidate();
            }
        }
        string counterText = "";
        public string CounterText
        {
            get { return counterText; }
            set
            {
                string v = value ?? "";
                if (counterText == v) return;
                counterText = v;
                UpdateRightPadding();
                Invalidate();
            }
        }
        void UpdateRightPadding()
        {
            int right = Theme.Px(12);
            if (showClear) right += Theme.Px(32);
            if (!string.IsNullOrEmpty(counterText))
            {
                int cw = TextRenderer.MeasureText(counterText, Theme.F(8.2f)).Width;
                right += Math.Max(Theme.Px(34), cw + Theme.Px(8));
            }
            Padding = new Padding(Padding.Left, Padding.Top, right, Padding.Bottom);
        }
        public event EventHandler ClearClick;
        bool clearHover;
        bool HasCounter { get { return !string.IsNullOrEmpty(counterText); } }
        int CounterWidth { get { return HasCounter ? TextRenderer.MeasureText(counterText, Theme.F(8.2f)).Width : 0; } }
        int CounterLeft { get { return Width - CounterWidth - Theme.Px(12); } }
        // 有字数计数时，清空小叉放在计数的左侧（顺序：文本 | 小叉 | 0/10），计数固定靠右
        Rectangle ClearButtonRect
        {
            get
            {
                int bs = Theme.Px(28);
                if (HasCounter)
                {
                    int x = CounterLeft - bs - Theme.Px(4);
                    return new Rectangle(Math.Max(Theme.Px(2), x), (Height - bs) / 2, bs, bs);
                }
                return new Rectangle(Width - Theme.Px(38), (Height - bs) / 2, bs, bs);
            }
        }

        // 当前真正画出来的底色。输入框底色固定，聚焦只靠描边变强调色表示：
        // 以前聚焦时整框会换成 FieldFocus，框内的小图标/计数标签各自按旧底色画，
        // 就会露出一块块方框，所以这里不再随焦点变化。
        public Color CurrentBack
        {
            get { return Flat ? Theme.Card : Theme.Field; }
        }

        // 多行框：内容没溢出就不显示竖向滚动条
        public bool AutoScrollBar;
        bool syncingScroll;

        bool NeedsScrollBar()
        {
            HintBox hb = Box;
            if (hb == null || !hb.Multiline || hb.TextLength == 0) return false;
            // 不要用 GetPositionFromCharIndex 数行：纯空白多行、或文本刚由代码塞进去时，
            // 原生 EDIT 还没排版，末尾字符坐标会返回 (2,0)，于是永远判定“不需要滚动条”。
            // 这里按换行宽度量一次高度，和 JsonPage.SyncInputScroll 的做法一致。
            if (hb.TextLength > 20000) return true;
            try
            {
                int wrapW = Math.Max(Theme.Px(40), hb.ClientSize.Width - Theme.Px(4));
                Size sz = TextRenderer.MeasureText(hb.Text, hb.Font, new Size(wrapW, Theme.MeasureCap),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
                return sz.Height > hb.ClientSize.Height - Theme.Px(4);
            }
            catch { return false; }
        }

        public void SyncScrollBar()
        {
            if (!AutoScrollBar || syncingScroll) return;
            HintBox hb = Box;
            if (hb == null || !hb.Multiline || !hb.IsHandleCreated) return;
            ScrollBars want = NeedsScrollBar() ? ScrollBars.Vertical : ScrollBars.None;
            if (hb.ScrollBars == want) return;
            syncingScroll = true;
            try
            {
                // 改 ScrollBars 会重建句柄，文本框会丢焦点和选区，这里补回来
                bool hadFocus = hb.Focused;
                string t = hb.Text;
                int ss = hb.SelectionStart, sl = hb.SelectionLength;
                hb.ScrollBars = want;
                if (hb.Text != t) hb.Text = t;
                if (ss > hb.TextLength) ss = hb.TextLength;
                if (sl > hb.TextLength - ss) sl = hb.TextLength - ss;
                hb.SelectionStart = ss;
                hb.SelectionLength = sl;
                if (hadFocus && !hb.Focused) hb.Focus();
                // 换 ScrollBars 会重建原生句柄，深色滚动条要重新套一次；内层原生文本框保持矩形（输入框统一直角边框）
                Theme.DarkScroll(hb);
            }
            catch { }
            syncingScroll = false;
        }

        public InputBox(bool multiline)
        {
            BackColor = Theme.Field;
            Padding = new Padding(Theme.Px(18), Theme.Px(9), Theme.Px(12), Theme.Px(9));
            Box = new HintBox();
            Box.HandleCreated += delegate { Win.SetEditMargins(Box.Handle, Theme.Px(2), Theme.Px(6)); Theme.DarkScroll(Box); };
            Click += delegate { Box.Focus(); };
            HintBox hb0 = Box as HintBox;
            if (hb0 != null) hb0.HintWhenFocused = false;
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = Theme.Field;
            Box.ForeColor = Theme.Text;
            Box.Font = Theme.F(10.5f);
            Box.Multiline = multiline;
            if (multiline)
            {
                // WinForms 的 TextBox.MaxLength 默认 32767，粘贴更长的内容会被悄悄截断。
                // 多行框一律不设上限（0 = 不限制），具体容量交给各页面自己的校验。
                Box.MaxLength = 0;
                Box.ScrollBars = ScrollBars.None;
                Box.AcceptsReturn = true;
                Box.WordWrap = true;
                Box.AcceptsTab = true;
            }
            else
            {
                // 单行原生 TextBox 的 AutoSize 会把高度压回字体自然高度，
                // Dock=Fill 时贴在上内边距，底部空一截，文字看起来偏上。
                // 这里不用 Dock，改在 OnLayout 里按可用宽度和控件高度把文本框垂直居中。
                Box.AutoSize = true;
                Box.Dock = DockStyle.None;
            }
            if (multiline) Box.Dock = DockStyle.Fill;
            Box.GotFocus += delegate { focused = true; Box.BackColor = CurrentBack; Invalidate(); Box.Invalidate(); RepaintChildren(); };
            // 文字一变就重画整框：内嵌小叉是在 OnPaint 里画的，不主动失效的话会一直不出现
            Box.TextChanged += delegate { if (showClear) Invalidate(); };
            Box.LostFocus += delegate { focused = false; Box.BackColor = CurrentBack; BackColor = CurrentBack; Invalidate(); Box.Invalidate(); RepaintChildren(); };
            Box.FontChanged += delegate { LayoutSingleLineBox(); };
            Controls.Add(Box);
            Box.TextChanged += delegate
            {
                if (!AutoScrollBar || !Box.IsHandleCreated) return;
                try { BeginInvoke((MethodInvoker)delegate { SyncScrollBar(); }); }
                catch { }
            };
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }


        void LayoutSingleLineBox()
        {
            if (Box == null || Box.Multiline) return;
            int w = Math.Max(0, Width - Padding.Left - Padding.Right);
            int bh = Box.PreferredHeight;
            int y = Math.Max(0, (Height - bh) / 2);
            Rectangle r = new Rectangle(Padding.Left, y, w, bh);
            if (Box.Bounds != r) Box.Bounds = r;
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            LayoutSingleLineBox();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (AutoScrollBar) SyncScrollBar();
            LayoutSingleLineBox();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 先铺父容器底色：本控件 UserPaint，四角不铺就露出自身 BackColor（浅色主题下是一块白）
            Color outer = Parent != null && Parent.BackColor.A == 255 ? Parent.BackColor : Theme.Card;
            using (SolidBrush ob = new SolidBrush(outer)) g.FillRectangle(ob, ClientRectangle);
            Rectangle r = new Rectangle(0, 0, Width, Height);
            Color bg = CurrentBack;
            Theme.FillRound(g, r, Theme.Px(8), bg);
            Theme.StrokeRound(g, r, Theme.Px(8), focused ? Theme.Accent : (Flat ? Theme.BorderSoft : Theme.Border));
            // 内层原生 TextBox 的底色必须跟面板一致，否则右侧留给小叉的那段会露出一块异色方块
            if (Box != null && Box.BackColor != bg) Box.BackColor = bg;
            if (HasCounter)
            {
                int cw = CounterWidth;
                int cx = Width - cw - Theme.Px(12);
                int cy = (Height - Theme.F(8.2f).Height) / 2;
                TextRenderer.DrawText(g, counterText, Theme.F(8.2f), new Point(cx, cy), Theme.Dim, TextFormatFlags.NoPadding);
            }
            if (ShowClear && Box != null && Box.TextLength > 0)
            {
                if (clearHover) Theme.FillRound(g, ClearButtonRect, Theme.Px(8), Theme.Hover);
                Icons.Draw(g, "Clear", ClearButtonRect, Theme.Text, 0.42f);
            }
            base.OnPaint(e);
        }

        // 框里可能挂着图标按钮，它们的底色要跟着聚焦状态一起变
        void RepaintChildren()
        {
            foreach (Control c in Controls)
            {
                if (c == Box) continue;
                Label lb = c as Label;
                if (lb != null) lb.BackColor = CurrentBack;   // 框内的文字小标签也要跟着底色变，否则露出一块方框
                c.Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool over = ShowClear && Box != null && Box.TextLength > 0 && ClearButtonRect.Contains(e.Location);
            if (over != clearHover) { clearHover = over; Invalidate(); }
            Cursor = over ? Cursors.Hand : Cursors.IBeam;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (clearHover) { clearHover = false; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && ShowClear && Box != null && Box.TextLength > 0 && ClearButtonRect.Contains(e.Location))
            {
                Box.Text = "";
                Box.Focus();
                if (ClearClick != null) ClearClick(this, EventArgs.Empty);
                Invalidate();
                return;
            }
            base.OnMouseDown(e);
        }

        public void FocusBox() { Box.Focus(); }
    }

    /// <summary>和输入框同款外观的下拉选择控件（圆角 Field 底 + 主题边框 + 右侧箭头）。</summary>
    public class PickBox : Control
    {
        public readonly List<string> Items = new List<string>();
        public string Placeholder = "";
        public event EventHandler SelectedIndexChanged;
        int sel = -1;
        bool hover;
        bool anchorWasOpen;

        public int SelectedIndex
        {
            get { return sel; }
            set
            {
                int v = value;
                if (v < -1) v = -1;
                if (v >= Items.Count) v = Items.Count - 1;
                if (sel == v) return;
                sel = v;
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }
        public string SelectedItem
        {
            get { return sel >= 0 && sel < Items.Count ? Items[sel] : ""; }
        }

        public PickBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.F(10.5f);
            Cursor = Cursors.Hand;
            TabStop = true;
        }


        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent is Form ? Theme.Bg : (Parent != null ? Parent.BackColor : Theme.Bg);
            if (parentBg.A != 255) parentBg = Theme.Bg;
            using (SolidBrush bb = new SolidBrush(parentBg)) g.FillRectangle(bb, ClientRectangle);
            Rectangle r = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(g, r, Theme.Px(8), Theme.Field);
            Theme.StrokeRound(g, r, Theme.Px(8), (hover || Focused) ? Theme.Accent : Theme.Border);
            bool has = SelectedItem.Length > 0;
            string txt = has ? SelectedItem : Placeholder;
            Theme.Txt(g, txt, Font, has ? Theme.Text : Theme.Dim2,
                new Rectangle(Theme.Px(11), 0, Width - Theme.Px(38), Height), Theme.LeftMid);
            int cx = Width - Theme.Px(17);
            int cy = Height / 2;
            using (Pen p = new Pen(Theme.Dim, 1.4f))
                g.DrawLines(p, new Point[] {
                    new Point(cx - Theme.Px(4), cy - Theme.Px(2)),
                    new Point(cx, cy + Theme.Px(2)),
                    new Point(cx + Theme.Px(4), cy - Theme.Px(2)) });
        }

    protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Items.Count == 0) { base.OnKeyDown(e); return; }
            if (e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode == Keys.Down) || e.KeyCode == Keys.Space) { e.Handled = true; ShowMenu(); return; }
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                int next = sel < 0 ? (e.KeyCode == Keys.Down ? 0 : Items.Count - 1) : sel + (e.KeyCode == Keys.Down ? 1 : -1);
                if (next < 0) next = 0; if (next >= Items.Count) next = Items.Count - 1;
                SelectedIndex = next; e.Handled = true; return;
            }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                // 记下按下时弹层是否还开着：真实点击会在激活 owner 时先触发弹层失活并在 1ms 定时器里关掉它，
                // 等 MouseUp 再判断 drop 就已是 null，于是又会立刻重开，表现为点选择框关不掉下拉。
                anchorWasOpen = drop != null && !drop.IsDisposed && drop.Visible;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            // 不能用 Control.MouseButtons 判断：Click 是在 WM_LBUTTONUP 里派发的，
            // 那一刻按键已经松开，MouseButtons 返回 None，会把左键也一起挡掉（页面主题下拉点不开）。
            if (e.Button != MouseButtons.Left) return;
            if (anchorWasOpen) { anchorWasOpen = false; return; }
            ShowMenu();
        }

        Form drop;

        // 非模态：点别处自动收起，不点也不会卡住
        void ShowMenu()
        {
            if (Items.Count == 0) return;
            if (drop != null && !drop.IsDisposed && drop.Visible) { drop.Close(); drop = null; return; }
            drop = null;
            PickDrop d = new PickDrop(Items, sel, Width);
            Point p = PointToScreen(new Point(0, Height + Theme.Px(2)));
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            if (p.Y + d.Height > wa.Bottom && p.Y - Height - d.Height > wa.Top)
                p = new Point(p.X, p.Y - d.Height - Height - Theme.Px(4));
            int maxX = wa.Right - d.Width;
            if (maxX < wa.Left) maxX = wa.Left;
            int maxY = wa.Bottom - d.Height;
            if (maxY < wa.Top) maxY = wa.Top;
            if (p.X > maxX) p.X = maxX;
            if (p.X < wa.Left) p.X = wa.Left;
            if (p.Y > maxY) p.Y = maxY;
            if (p.Y < wa.Top) p.Y = wa.Top;
            d.Location = p;
            drop = d;
            d.Done += delegate
            {
                bool picked = d.Picked >= 0;
                drop = null;
                if (picked) { SelectedIndex = d.Picked; Focus(); }
            };
            Form owner = FindForm();
            App.ShowPopupSafe(d, owner);
        }

        /// <summary>下拉里的列表：行高 32，选中实心、hover 浅底；滚动/键盘/命中都走 FlatList。</summary>
        class PickDropList : FlatList
        {
            public readonly List<string> Data = new List<string>();
            protected override int RowCount { get { return Data.Count; } }
            protected override void PaintRow(Graphics g, int index, Rectangle r, bool selected, bool hover)
            {
                if (selected || hover)
                {
                    Rectangle rr = new Rectangle(r.X + Theme.Px(2), r.Y + Theme.Px(2), r.Width - Theme.Px(4), r.Height - Theme.Px(4));
                    Theme.FillRound(g, rr, Theme.Px(6), selected ? Theme.Sel : Theme.Hover);
                }
                Theme.Txt(g, Data[index], Theme.F(9.5f), selected ? Theme.OnSel : Theme.Text,
                    new Rectangle(r.X + Theme.Px(10), r.Y, r.Width - Theme.Px(16), r.Height), Theme.LeftMid);
            }
        }

        class PickDrop : Form
        {
            public int Picked = -1;
            /// <summary>关闭后是否把前台还给主窗。点弹层外面（切到别的程序）时为 false。</summary>
            public bool FocusBack = true;
            public event EventHandler Done;
            // 正在自己 Close：这期间失活不算“用户点了别处”
            bool closing;
            int shownAt;
            int rowH = Theme.Px(32);
            int pad = Theme.Px(5);
            PickDropList list;

            public PickDrop(List<string> items, int selected, int width)
            {
                int visibleRows = Math.Min(items.Count, 14);
                if (visibleRows < 1) visibleRows = 1;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                BackColor = Theme.Card;
                KeyPreview = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

                int w = Math.Max(Theme.Px(120), width);
                ClientSize = new Size(w, visibleRows * rowH + pad * 2);
                list = new PickDropList();
                list.RowHeight = rowH;
                list.SetBounds(pad, pad, w - pad * 2, visibleRows * rowH);
                list.Data.AddRange(items);
                int sel = selected;
                if (sel < 0) sel = 0;
                if (sel >= items.Count) sel = items.Count - 1;
                list.SelectedIndex = sel;          // 自动 EnsureVisible，选中项一定在可视区
                list.ItemActivated += delegate { PickIndex(list.SelectedIndex); };
                list.ItemClick += delegate { PickIndex(list.SelectedIndex); };
                // 列表盖住了整个弹层内部，右键点在列表项上不会冒泡到 Form.OnMouseClick；
                // 这里补上：右键只收起下拉，不载入选中的那一项。
                list.MouseClick += delegate (object o, MouseEventArgs me)
                {
                    if (me.Button == MouseButtons.Right) Close();
                };
                Controls.Add(list);

                Cursor = Cursors.Hand;
                shownAt = Environment.TickCount;
                Deactivate += delegate
                {
                    // 自己 Close() 的过程中也会掉激活，这时不能当成“用户点了别处”，
                    // 否则 FocusBack 被清掉，主窗就没人管了。
                    if (closing) return;
                    // 只有“用鼠标点在自己这边”才把前台还回去：
                    //  - Alt+Tab 切走时鼠标键没按下，不能抢回来（否则弹层开着时 Alt+Tab 失效）
                    //  - 点到本进程的其它窗口（如剪贴板浮窗）也不该抢
                    FocusBack = Control.MouseButtons != MouseButtons.None && CursorOnMeOrOwner();
                    // 关键：先让这次点击把激活处理完再关自己。立刻 Close 会在
                    // 激活过程中销毁窗口，系统只好把前台交给别的窗口，于是出现
                    // “下层窗口闪一下、再被拉回来”的难看现象。
                    // 这里用一次性定时器而不是 BeginInvoke：既不早于激活处理，
                    // 也不会像以前那样把“刚弹出 200ms 内的失活”直接忽略 ——
                    // 那样快速点一下别处，弹层会一直留在屏幕上。
                    int wait = unchecked(Environment.TickCount - shownAt);
                    Timer t = new Timer();
                    t.Interval = wait >= 200 ? 1 : 220 - wait;
                    t.Tick += delegate
                    {
                        t.Stop();
                        t.Dispose();
                        if (IsDisposed || closing) return;
                        try { Close(); }
                        catch (ObjectDisposedException) { }
                    };
                    t.Start();
                };
            }

            void PickIndex(int i)
            {
                if (i >= 0 && list != null && i < list.Data.Count) Picked = i;
                Close();
            }

            /// <summary>鼠标是不是落在这个弹层或它的 owner 上（用来判断“点的是自己这边”）。</summary>
            bool CursorOnMeOrOwner()
            {
                IntPtr u = Win.WindowUnderCursor();
                if (u == IntPtr.Zero) return false;
                IntPtr root = Win.GetAncestor(u, 2 /*GA_ROOT*/);
                if (root == Handle) return true;
                Form o = Owner;
                return o != null && root == o.Handle;
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                // 点内边距（列表外）也收起；右键点掉不算选中
                if (e.Button != MouseButtons.Left) { Close(); return; }
                Close();
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                closing = true;
                base.OnFormClosing(e);
            }

            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                base.OnFormClosed(e);
                EventHandler h = Done;
                if (h != null) h(this, EventArgs.Empty);
                // 弹层是独立顶层窗口，关掉时前台可能落到鼠标下面的别的程序上；
                // 不能立刻抢：那一刻系统还没把激活状态改完，立即 Activate 会被
                // 随后的系统激活覆盖，主窗反而沉到最底层（看起来像被最小化）。
                // 等 120ms 让系统先把激活处理完，再把主窗抢回前台。
                Form o = Owner;
                if (FocusBack && o != null && !o.IsDisposed && Win.GetForegroundWindow() != o.Handle)
                {
                    Timer t = new Timer();
                    t.Interval = 120;
                    t.Tick += delegate
                    {
                        t.Stop();
                        t.Dispose();
                        // 120ms 里情况可能已经变了：正在插入片段时绝不能把主窗拉到目标窗口前面，
                        // 用户切走了也不要再抢，owner 关了就算了。
                        if (o.IsDisposed || !o.Visible) return;
                        if (App.Inserting) return;
                        if (Win.GetForegroundWindow() == o.Handle) return;
                        try { Win.RestoreAppWindow(o); }
                        catch { }
                    };
                    t.Start();
                }
            }

            protected override void OnResize(EventArgs e) { base.OnResize(e); Theme.ApplyRegion(this, Theme.Px(8)); }

            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.ApplyRegion(this, Theme.Px(8)); }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                if (list != null) list.Focus();
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Theme.StrokeRound(g, new Rectangle(1, 1, Width - 1, Height - 1), Theme.Px(8), Theme.Border);
            }
        }    }

    public class ThemedMenu : ContextMenuStrip
    {
        public ThemedMenu()
        {
            Renderer = new MenuPaint();
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.F(9.5f);
            ShowImageMargin = false;
            ShowCheckMargin = false;
            Padding = new Padding(Theme.Px(6), Theme.Px(6), Theme.Px(6), Theme.Px(6));
            DropShadowEnabled = false;
        }

        /// <summary>主题可能在运行中切换：每次弹出前重挂配色。只渲一次的话，
        /// 深色模式会留下「白底 + 浅灰字」——菜单对象是开机时按浅色主题建的。</summary>
        public void ApplyTheme()
        {
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.F(9.5f);
            Renderer = new MenuPaint();
            foreach (ToolStripItem it in Items) it.ForeColor = Theme.Text;
        }

        internal static void PaintMenuFrame(Graphics g, int width, int height)
        {
            if (g == null || width <= 1 || height <= 1) return;
            SmoothingMode old = g.SmoothingMode;
            try
            {
                g.SmoothingMode = SmoothingMode.None;
                // 菜单保持完整方角：不裁 Region，避免圆角缺块与抗锯齿线粗细不均。
                using (Pen p = new Pen(Theme.Border, 1f))
                    g.DrawRectangle(p, 0, 0, width - 1, height - 1);
            }
            finally { g.SmoothingMode = old; }
        }

        internal static void PaintSeparators(ToolStrip strip, Graphics g)
        {
            if (strip == null || g == null) return;
            SmoothingMode old = g.SmoothingMode;
            try
            {
                g.SmoothingMode = SmoothingMode.None;
                using (Pen p = new Pen(Theme.Border, 1f))
                {
                    foreach (ToolStripItem it in strip.Items)
                    {
                        if (!(it is ToolStripSeparator) || !it.Visible) continue;
                        Rectangle b = it.Bounds;
                        if (b.Width <= Theme.Px(24) || b.Height <= 0) continue;
                        int inset = Theme.Px(10);
                        int y = b.Top + b.Height / 2;
                        g.DrawLine(p, b.X + inset, y, b.Right - inset, y);
                    }
                }
            }
            finally { g.SmoothingMode = old; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintSeparators(this, e.Graphics);
            PaintMenuFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }

        // ── 点菜单外面自动收起 ─────────────────────────────────────
        // ContextMenuStrip 从托盘弹出时没有 owner，系统不一定把「点到别的窗口」
        // 变成失活，所以菜单会赖着不走。这里用低级鼠标钩子兜底：
        // 菜单打开期间，任何按在菜单矩形外的鼠标键都关掉菜单（消息继续传递，
        // 不吞掉用户本来要点的那一下）。
        delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData; public uint flags; public uint time; public IntPtr dwExtraInfo; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr GetModuleHandle(string name);
        const int WH_MOUSE_LL = 14;
        IntPtr mouseHook = IntPtr.Zero;
        LowLevelMouseProc mouseProc;   // 存字段，防止委托被 GC 掉
        bool menuOpen;

        void EnsureMouseHook()
        {
            if (mouseHook != IntPtr.Zero) return;
            mouseProc = HookProc;
            mouseHook = SetWindowsHookEx(WH_MOUSE_LL, mouseProc, GetModuleHandle(null), 0);
            if (mouseHook == IntPtr.Zero) mouseProc = null;
        }

        protected override void OnOpening(CancelEventArgs e)
        {
            base.OnOpening(e);
            if (e.Cancel) return;
            menuOpen = true;
            // 在菜单真正显示之前就装好钩子：首次弹出时 OnOpened 可能晚一拍，
            // 用户在那一拍内点到外面，旧逻辑会漏掉第一次自动收起。
            EnsureMouseHook();
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            menuOpen = true;
            EnsureMouseHook();
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            menuOpen = false;
            if (mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(mouseHook);
                mouseHook = IntPtr.Zero;
                mouseProc = null;
            }
            base.OnClosed(e);
        }

        bool InsideMenus(ToolStripItemCollection items, Point screen)
        {
            foreach (ToolStripItem it in items)
            {
                ToolStripDropDownItem di = it as ToolStripDropDownItem;
                if (di == null || !di.HasDropDownItems) continue;
                ToolStripDropDown dd = di.DropDown;
                if (dd != null && dd.Visible)
                {
                    if (dd.Bounds.Contains(screen) || InsideMenus(dd.Items, screen)) return true;
                }
            }
            return false;
        }

        IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && menuOpen)
                {
                    int msg = wParam.ToInt32();
                    // 左/右/中键按下（含滚轮键）都算“点了外面”
                    if (msg == 0x0201 || msg == 0x0204 || msg == 0x0207)
                    {
                        MSLLHOOKSTRUCT info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                        Point p = new Point(info.pt.X, info.pt.Y);
                        // 二级菜单是另一个 ToolStripDropDown，不在根菜单 Bounds 里；
                        // 不把它算进来，点子菜单项会被当成“点了外面”直接把菜单关掉。
                        bool inside = Bounds.Contains(p) || InsideMenus(Items, p);
                        if (!inside)
                        {
                            BeginInvoke((MethodInvoker)delegate { try { if (!IsDisposed) Close(); } catch { } });
                        }
                    }
                }
            }
            catch { }
            return CallNextHookEx(mouseHook, nCode, wParam, lParam);
        }

        public ToolStripMenuItem AddItem(string text, EventHandler onClick)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.ForeColor = Theme.Text;
            // 只有带 ▸ 的项需要贴右边：普通项保留 14px 留白，否则文字会贴到边框。
            it.Padding = new Padding(Theme.Px(12), Theme.Px(7), Theme.Px(14), Theme.Px(7));
            it.Margin = new Padding(0, Theme.Px(1), 0, Theme.Px(1));
            if (onClick != null) it.Click += onClick;
            Items.Add(it);
            return it;
        }

        /// <summary>加一个带二级菜单的项：子菜单单独挂主题渲染器，否则会退回系统白底。</summary>
        public ToolStripMenuItem AddSub(string text)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.ForeColor = Theme.Text;
            // 先配好下拉再入 Items：否则菜单按“还没有 ▸ 的项”量宽，子菜单会偏。
            it.Padding = new Padding(Theme.Px(12), Theme.Px(7), Theme.Px(14), Theme.Px(7));
            it.Margin = new Padding(0, Theme.Px(1), 0, Theme.Px(1));
            // 先配好下拉再入 Items：否则菜单按“还没有 ▸ 的项”量宽，子菜单会偏。
            MenuDropDown dd = new MenuDropDown();
            dd.AnchorItem = it;
            it.DropDown = dd;
            dd.Renderer = new MenuPaint();
            dd.BackColor = Theme.Card;
            dd.ForeColor = Theme.Text;
            dd.Font = Theme.F(9.5f);
            dd.ShowImageMargin = false;
            dd.ShowCheckMargin = false;
            dd.DropShadowEnabled = false;
            // 先关图边/勾边，再设四边一致的 Padding。
            dd.Padding = new Padding(Theme.Px(6), Theme.Px(6), Theme.Px(6), Theme.Px(6));
            Items.Add(it);
            return it;
        }

        /// <summary>往二级菜单里加一项；返回该项，可继续作为三级菜单的父项。</summary>
        public ToolStripMenuItem AddSubItem(ToolStripMenuItem parent, string text, EventHandler onClick)
        {
            if (parent == null) return null;
            ToolStripMenuItem it = new ToolStripMenuItem(text);
            it.ForeColor = Theme.Text;
            it.Padding = new Padding(Theme.Px(12), Theme.Px(7), Theme.Px(12), Theme.Px(7));
            it.Margin = new Padding(0, Theme.Px(1), 0, Theme.Px(1));
            it.TextAlign = ContentAlignment.MiddleCenter;
            if (onClick != null) it.Click += onClick;
            // 先挂主题渲染器，保证它继续带三级菜单时也是同一套样式
            MenuDropDown d3 = new MenuDropDown();
            d3.AnchorItem = it;
            it.DropDown = d3;
            d3.Renderer = new MenuPaint();
            d3.BackColor = Theme.Card;
            d3.ForeColor = Theme.Text;
            d3.Font = Theme.F(9.5f);
            d3.ShowImageMargin = false;
            d3.ShowCheckMargin = false;
            d3.DropShadowEnabled = false;
            d3.Padding = new Padding(Theme.Px(6), Theme.Px(6), Theme.Px(6), Theme.Px(6));
            parent.DropDownItems.Add(it);
            // 子菜单宽度：按最长项重算最小宽度，让选中高亮在左右两侧留出相同的边距。
            ToolStripDropDown dd = parent.DropDown;
            int maxW = 0;
            foreach (ToolStripItem x in dd.Items)
            {
                Size ps = x.GetPreferredSize(Size.Empty);
                if (ps.Width > maxW) maxW = ps.Width;
            }
            if (maxW > 0)
            {
                // 子菜单宽度 = 最长项宽度 + 1px 右边线；这样选中高亮左右留白相等、箭头也能靠右。
                int need = maxW + 1;
                if (dd.MinimumSize.Width < need) dd.MinimumSize = new Size(need, 0);
            }
            // ▸ 是加进子项之后才出现的：重排一次让菜单宽度把箭头算进去。
            if (parent.Owner != null) parent.Owner.PerformLayout();
            return it;
        }
        public void AddSep()
        {
            ToolStripSeparator sp = new ToolStripSeparator();
            sp.Margin = new Padding(Theme.Px(8), Theme.Px(5), Theme.Px(8), Theme.Px(5));
            Items.Add(sp);
        }

        /// <summary>只换配色、不接管绘制：专业渲染器自己会把每一项的高亮画对，
        /// 之前自绘 MenuSkin 高亮块的位置和擦除都不受控，才会出现「只有第一项有选中样式」。</summary>
        /// <summary>菜单渲染：选中/悬停自己画，避免系统默认高亮（深色主题下会是刺眼的青色）。</summary>
        /// <summary>二级/三级菜单：高度超出时限制高度，右侧画一条细竖向滚动条；滚轮/拖动滑块/点轨道都能滚。</summary>
        class MenuDropDown : ToolStripDropDownMenu
        {
            readonly FieldInfo scrollField;
            readonly MethodInfo scrollMethod;
            bool dragging;
            int dragStartY, dragStartScroll;
            bool adjusting;
            bool positioning;
            public ToolStripMenuItem AnchorItem;

            [DllImport("user32.dll", SetLastError = true)]
            static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

            public MenuDropDown()
            {
                AutoSize = true;
                ShowImageMargin = false;
                ShowCheckMargin = false;
                DropShadowEnabled = false;
                BackColor = Theme.Card;
                ForeColor = Theme.Text;
                Font = Theme.F(9.5f);
                Renderer = new MenuPaint();
                Padding = new Padding(Theme.Px(6), Theme.Px(6), Theme.Px(6), Theme.Px(6));
                scrollField = typeof(ToolStripDropDownMenu).GetField("scrollAmount", BindingFlags.Instance | BindingFlags.NonPublic);
                scrollMethod = typeof(ToolStripDropDownMenu).GetMethod("ScrollInternal", BindingFlags.Instance | BindingFlags.NonPublic, null, new Type[] { typeof(int) }, null);
            }

            protected override void OnOpening(CancelEventArgs e)
            {
                base.OnOpening(e);
                int wa = Screen.FromPoint(Cursor.Position).WorkingArea.Height;
                // 二级/三级菜单最多显示 10 项；超过 10 项后固定高度并启用右侧自绘滚动条。
                int content = Padding.Top + Padding.Bottom;
                int shown = 0;
                foreach (ToolStripItem it in Items)
                {
                    if (it == null || !it.Available) continue;
                    if (shown >= 10) break;
                    int ih = it.Height > 0 ? it.Height : it.GetPreferredSize(Size.Empty).Height;
                    if (ih <= 0) ih = Theme.Px(26);
                    content += ih + it.Margin.Top + it.Margin.Bottom;
                    shown++;
                }
                int maxH = Math.Min(content, Math.Max(Theme.Px(120), wa - Theme.Px(36)));
                MaximumSize = new Size(0, maxH);
            }

            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                HideNativeButtons();
                if (!adjusting && scrollField != null && scrollMethod != null)
                {
                    adjusting = true;
                    try
                    {
                        int cur = (int)scrollField.GetValue(this);
                        int max = MaxScroll;
                        if (cur > max) SetScroll(max);
                        else if (cur < 0) SetScroll(0);
                    }
                    finally { adjusting = false; }
                }
                Invalidate();
            }

            void HideNativeButtons()
            {
                Type t = typeof(ToolStripDropDownMenu);
                PropertyInfo p1 = t.GetProperty("UpScrollButton", BindingFlags.Instance | BindingFlags.NonPublic);
                PropertyInfo p2 = t.GetProperty("DownScrollButton", BindingFlags.Instance | BindingFlags.NonPublic);
                ToolStripItem up = p1 == null ? null : p1.GetValue(this, null) as ToolStripItem;
                ToolStripItem dn = p2 == null ? null : p2.GetValue(this, null) as ToolStripItem;
                if (up != null) up.Visible = false;
                if (dn != null) dn.Visible = false;
            }

            int CurrentScroll
            {
                get
                {
                    if (scrollField == null) return 0;
                    try { return (int)scrollField.GetValue(this); } catch { return 0; }
                }
            }

            int ViewHeight { get { return Math.Max(1, ClientSize.Height); } }

            int ContentHeight()
            {
                int h = Padding.Top + Padding.Bottom;
                foreach (ToolStripItem it in Items)
                    if (it.Visible) h += it.Height + it.Margin.Top + it.Margin.Bottom;
                return h;
            }

            int MaxScroll { get { return Math.Max(0, ContentHeight() - ViewHeight); } }

            Rectangle TrackRect()
            {
                int w = Theme.Px(5);
                int x = Width - Theme.Px(9);
                int y = Padding.Top;
                int h = Math.Max(1, ClientSize.Height - Padding.Vertical);
                return new Rectangle(x, y, w, h);
            }

            Rectangle ThumbRect()
            {
                if (MaxScroll <= 0) return Rectangle.Empty;
                Rectangle tr = TrackRect();
                int total = Math.Max(1, ContentHeight());
                int th = Math.Max(Theme.Px(24), (int)(tr.Height * (double)ViewHeight / total));
                if (th > tr.Height) th = tr.Height;
                int cur = CurrentScroll;
                int ty = tr.Y + (int)((tr.Height - th) * (cur / (double)MaxScroll));
                return new Rectangle(tr.X, ty, tr.Width, th);
            }

            void SetScroll(int v)
            {
                int max = MaxScroll;
                if (v < 0) v = 0;
                if (v > max) v = max;
                int cur = CurrentScroll;
                if (cur == v) return;
                if (scrollMethod == null) return;
                try { scrollMethod.Invoke(this, new object[] { v - cur }); } catch { }
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (MaxScroll > 0)
                {
                    if (e.Delta != 0) SetScroll(CurrentScroll - e.Delta * Theme.Px(44) / 120);
                    return;
                }
                base.OnMouseWheel(e);
            }

            protected override void WndProc(ref Message m)
            {
                if (MaxScroll > 0)
                {
                    int lp = m.LParam.ToInt32();
                    int x = (short)(lp & 0xFFFF);
                    int y = (short)((lp >> 16) & 0xFFFF);
                    if (m.Msg == 0x0201)
                    {
                        Rectangle tr = TrackRect();
                        if (tr.Contains(x, y))
                        {
                            Rectangle th = ThumbRect();
                            if (th.Contains(x, y))
                            {
                                dragging = true;
                                dragStartY = y;
                                dragStartScroll = CurrentScroll;
                                Capture = true;
                            }
                            else
                            {
                                int span = Math.Max(1, tr.Height - th.Height);
                                int targetY = Math.Max(tr.Y, Math.Min(tr.Bottom - th.Height, y - th.Height / 2));
                                SetScroll((int)((targetY - tr.Y) * (double)MaxScroll / span));
                            }
                            return;
                        }
                    }
                    else if (m.Msg == 0x0200 && dragging)
                    {
                        Rectangle tr = TrackRect();
                        int th = ThumbRect().Height;
                        int span = Math.Max(1, tr.Height - th);
                        SetScroll(dragStartScroll + (int)((y - dragStartY) * (double)MaxScroll / span));
                        return;
                    }
                    else if (m.Msg == 0x0202 && dragging)
                    {
                        dragging = false;
                        Capture = false;
                        return;
                    }
                }
                base.WndProc(ref m);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && MaxScroll > 0)
                {
                    Rectangle tr = TrackRect();
                    if (tr.Contains(e.Location))
                    {
                        Rectangle th = ThumbRect();
                        if (th.Contains(e.Location))
                        {
                            dragging = true;
                            dragStartY = e.Y;
                            dragStartScroll = CurrentScroll;
                            Capture = true;
                            return;
                        }
                        int span = Math.Max(1, tr.Height - th.Height);
                        int targetY = Math.Max(tr.Y, Math.Min(tr.Bottom - th.Height, e.Y - th.Height / 2));
                        SetScroll((int)((targetY - tr.Y) * (double)MaxScroll / span));
                        return;
                    }
                }
                base.OnMouseDown(e);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (dragging)
                {
                    Rectangle tr = TrackRect();
                    int th = ThumbRect().Height;
                    int span = Math.Max(1, tr.Height - th);
                    int target = dragStartScroll + (int)((e.Y - dragStartY) * (double)MaxScroll / span);
                    SetScroll(target);
                    return;
                }
                base.OnMouseMove(e);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (dragging)
                {
                    dragging = false;
                    Capture = false;
                    return;
                }
                base.OnMouseUp(e);
            }

            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                dragging = false;
                base.OnMouseCaptureChanged(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (MaxScroll > 0)
                {
                    try
                    {
                        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        Rectangle tr = TrackRect();
                        Theme.FillRound(e.Graphics, tr, tr.Width / 2, Theme.Border);
                        Rectangle th = ThumbRect();
                        Theme.FillRound(e.Graphics, th, th.Width / 2, dragging ? Theme.Accent : Theme.Dim);
                    }
                    catch { }
                }
                ThemedMenu.PaintSeparators(this, e.Graphics);
                ThemedMenu.PaintMenuFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
            }

            protected override void OnOpened(EventArgs e)
            {
                base.OnOpened(e);
                PositionSubMenu();
                try { if (IsHandleCreated) BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) PositionSubMenu(); }); } catch { }
            }

            void PositionSubMenu()
            {
                if (positioning) return;
                positioning = true;
                try
                {
                    ToolStripDropDownItem ownerItem = AnchorItem ?? OwnerItem as ToolStripDropDownItem;
                    if (ownerItem == null || ownerItem.Owner == null || ownerItem.Owner.IsDisposed) return;
                    ToolStrip parent = ownerItem.Owner;
                    if (!parent.Visible) return;
                    Rectangle pb = parent.RectangleToScreen(parent.ClientRectangle);
                    Screen scr = Screen.FromRectangle(pb);
                    Rectangle wa = scr.WorkingArea;
                    int edge = Theme.Px(1);
                    // 子菜单与父菜单共用一条边线（重叠 1px 边框、不压内容），不留白缝；放不下时翻到左侧。
                    int x = pb.Right - edge;
                    int y = pb.Top + ownerItem.Bounds.Top;
                    if (x + Width > wa.Right) x = pb.Left - Width + edge;
                    if (x < wa.Left) x = wa.Left;
                    if (y + Height > wa.Bottom) y = wa.Bottom - Height;
                    if (y < wa.Top) y = wa.Top;
                    Point want = new Point(x, y);
                    if (IsHandleCreated)
                    {
                        // WinForms 的 ToolStripDropDown 会把 Location 强行拉回默认锚点；
                        // 直接 SetWindowPos，子菜单才能真正落到父菜单右侧/左侧而不压住上一级。
                        SetWindowPos(Handle, IntPtr.Zero, want.X, want.Y, 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x0200);
                    }
                }
                catch { }
                finally { positioning = false; }
            }

            protected override void OnLocationChanged(EventArgs e)
            {
                base.OnLocationChanged(e);
                if (!positioning && Visible) PositionSubMenu();
            }
        }

        class MenuPaint : ToolStripProfessionalRenderer
        {
            public MenuPaint() : base(new MenuColors()) { RoundedEdges = false; }

            static bool HasSub(ToolStripItem it)
            {
                ToolStripDropDownItem d = it as ToolStripDropDownItem;
                return d != null && d.HasDropDownItems;
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                if (e.Item != null && HasSub(e.Item))
                {
                    int sz = Theme.Px(10);
                    float ax;
                    if (e.Item.Owner is MenuDropDown)
                    {
                        // 子菜单项已铺到菜单右边：箭头固定在项内右侧，和一级菜单一样靠右。
                        ax = e.Item.Width - sz - Theme.Px(8);
                    }
                    else
                    {
                        Rectangle ar = e.ArrowRectangle;
                        ax = ar.X + Math.Max(0, (ar.Width - sz) / 2f);
                    }
                    float ay = (e.Item.Height - sz) / 2f;
                    Color ac = !e.Item.Enabled ? Theme.Dim2 : ((e.Item.Selected || e.Item.Pressed) ? Theme.Accent : Theme.Dim);
                    Icons.Draw(e.Graphics, "caret-right", new RectangleF(ax, ay, sz, sz), ac, 0.85f, 0);
                    return;
                }
                base.OnRenderArrow(e);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (e.Item == null) { base.OnRenderItemText(e); return; }
                // 渲染器给到的 Graphics 已按菜单项局部坐标裁剪，这里必须用项内坐标排版。
                Rectangle r = new Rectangle(0, 0, e.Item.Width, e.Item.Height);
                TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.Left;
                int left = e.Item.Padding.Left;
                r.X += left;
                r.Width -= left + (HasSub(e.Item) ? Theme.Px(22) : 0);
                Color tc = !e.Item.Enabled ? Theme.Dim2 : ((e.Item.Selected || e.Item.Pressed) ? Theme.OnSel : e.TextColor);
                TextRenderer.DrawText(e.Graphics, e.Text, e.Item.Font, r, tc, flags);
            }

            static Rectangle HighlightRect(ToolStripItem it)
            {
                int inset = Theme.Px(3);
                int w = it.Width - inset * 2;
                if (it.Owner != null) w = Math.Min(w, Math.Max(Theme.Px(8), it.Owner.ClientSize.Width - inset * 2));
                // 高亮始终左对齐菜单项：左侧竖条固定在文字之前，不再因为居中偏移盖住文字。
                return new Rectangle(inset, Theme.Px(1), w, it.Height - Theme.Px(2));
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                ToolStripItem it = e.Item;
                if (!it.Selected && !it.Pressed) return;
                Rectangle r = HighlightRect(it);
                SmoothingMode old = e.Graphics.SmoothingMode;
                try
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    int rad = Math.Min(Theme.Px(6), r.Height / 2);
                    Theme.FillRound(e.Graphics, r, rad, it.Pressed ? Theme.Hover : Theme.Sel);
                    // 左侧短竖条：悬停时给当前项一个明确的视觉落点。
                    if (r.Height >= Theme.Px(18))
                    {
                        int bh = Math.Min(Theme.Px(18), r.Height - Theme.Px(8));
                        if (bh > 0)
                            Theme.FillRound(e.Graphics, new Rectangle(r.X + Theme.Px(5), r.Y + (r.Height - bh) / 2, Theme.Px(3), bh), Theme.Px(1), Theme.Accent);
                    }
                }
                finally { e.Graphics.SmoothingMode = old; }
            }
        }

        class MenuColors : ProfessionalColorTable
        {
            public override Color MenuItemSelected { get { return Theme.Sel; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Sel; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Sel; } }
            public override Color MenuItemPressedGradientBegin { get { return Theme.Hover; } }
            public override Color MenuItemPressedGradientMiddle { get { return Theme.Hover; } }
            public override Color MenuItemPressedGradientEnd { get { return Theme.Hover; } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
            public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
            public override Color SeparatorDark { get { return Mix(Theme.Card, Theme.Text, 0.22f); } }
            public override Color SeparatorLight { get { return Mix(Theme.Card, Theme.Text, 0.10f); } }
            static Color Mix(Color a, Color b, float t)
            {
                return Color.FromArgb(
                    (int)(a.R + (b.R - a.R) * t),
                    (int)(a.G + (b.G - a.G) * t),
                    (int)(a.B + (b.B - a.B) * t));
            }
        }

    }

    public class PromptDialog : Form
    {
        HintBox box;
        // 这个弹窗逻辑上是单行输入：多行框被吞掉的 Enter 仍可能经 WM_CHAR 留下换行，取值时去掉
        public string Value { get { return (box.Text ?? "").Replace("\r", "").Replace("\n", ""); } }

        public PromptDialog(string message, string initial)
            : this(message, initial, 0, null)
        {
        }

        /// <summary>maxLength &gt; 0 时限制输入长度；hint 非空时在输入框下方加一行灰字提示。</summary>
        public PromptDialog(string message, string initial, int maxLength, string hint)
        {
            bool hasHint = !string.IsNullOrEmpty(hint);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            ShowInTaskbar = false;
            TopMost = true;
            ClientSize = new Size(Theme.Px(400), Theme.Px(hasHint || maxLength > 0 ? 190 : 160));
            DoubleBuffered = true;

            Label lbl = new Label();
            lbl.Text = message;
            lbl.ForeColor = Theme.Text;
            lbl.Font = Theme.F(10f);
            lbl.SetBounds(Theme.Px(22), Theme.Px(22), Theme.Px(356), Theme.Px(24));
            lbl.BackColor = Color.Transparent;
            Controls.Add(lbl);

            InputBox ib = new InputBox(true);
            ib.SetBounds(Theme.Px(20), Theme.Px(54), Theme.Px(360), Theme.Px(hasHint ? 44 : 52));
            ib.Box.AcceptsReturn = false;
            ib.Box.Multiline = true;
            ib.Box.WordWrap = false;
            ib.Box.ScrollBars = ScrollBars.None;
            if (maxLength > 0) { ib.Box.MaxLength = maxLength; ib.ShowClear = true; }
            Controls.Add(ib);
            box = ib.Box;
            box.Text = initial ?? "";
            // HintBox 会吞掉 Enter/Esc 的 WM_KEYDOWN（只发 SpecialKey），窗体 KeyPreview=true 时
            // Box.KeyDown 和 Form.KeyDown 都收不到，必须挂 SpecialKey
            box.SpecialKey += delegate (Keys k)
            {
                if (k == Keys.Enter) { DialogResult = DialogResult.OK; Close(); }
                else if (k == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };

            if (hasHint)
            {
                Label tip = new Label();
                tip.Text = hint;
                tip.ForeColor = Theme.Dim2;
                tip.Font = Theme.F(8.6f);
                tip.BackColor = Color.Transparent;
                tip.SetBounds(Theme.Px(22), Theme.Px(102), Theme.Px(maxLength > 0 ? 256 : 356), Theme.Px(20));
                Controls.Add(tip);
            }

            if (maxLength > 0)
            {
                    Label cnt = new Label();
                    cnt.ForeColor = Theme.Dim2;
                    cnt.Font = Theme.F(8.6f);
                    cnt.BackColor = Color.Transparent;
                    cnt.TextAlign = ContentAlignment.MiddleRight;
                    cnt.SetBounds(Theme.Px(300), Theme.Px(102), Theme.Px(78), Theme.Px(20));
                    cnt.Text = "0/" + maxLength;
                    Controls.Add(cnt);
                    box.TextChanged += delegate { cnt.Text = box.TextLength + "/" + maxLength; };
                    cnt.Text = box.TextLength + "/" + maxLength;
            }

            int by = Theme.Px(hasHint || maxLength > 0 ? 142 : 116);

            RButton ok = new RButton();
            ok.Text = "确定";
            ok.Kind = BtnKind.Primary;
            ok.SetBounds(Theme.Px(216), by, Theme.Px(78), Theme.Px(34));
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);

            RButton cancel = new RButton();
            cancel.Text = "取消";
            cancel.SetBounds(Theme.Px(302), by, Theme.Px(78), Theme.Px(34));
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = null;
            KeyPreview = true;
            KeyDown += delegate (object o, KeyEventArgs k)
            {
                if (k.KeyCode == Keys.Enter && !k.Shift)
                {
                    k.Handled = true;
                    k.SuppressKeyPress = true;
                    // 键盘切到“取消”后按回车要执行取消，而不是被窗体统一当成“确定”
                    DialogResult = ActiveControl == cancel ? DialogResult.Cancel : DialogResult.OK;
                    Close();
                }
                else if (k.KeyCode == Keys.Escape)
                {
                    k.Handled = true;
                    k.SuppressKeyPress = true;
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };
            Shown += delegate { box.Focus(); box.SelectAll(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 不调 base：OnPaintBackground 会把客户区刷成方形 BackColor，圆角外会留四个直角块
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rr = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(g, rr, Theme.WindowRadius, Theme.Card);
            Theme.DrawWindowFrame(g, ClientSize.Width, ClientSize.Height);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            try { Theme.ApplyWindowRegion(this); } catch { }
        }
    }
}




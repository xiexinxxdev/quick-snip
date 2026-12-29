using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace QuickSnip
{
    public class PopupForm : Form
    {
        public Store Store;
        public event EventHandler<Snippet> Chosen;

        InputBox input;
        SnippetFlatList list;
        Label footer;
        RButton btnClose;
        RButton btnPin;
        bool pinned;
        List<Snippet> results = new List<Snippet>();
        const int Rows = 7;      // 最多显示几行（上限）
        const int RowH = 54;     // 单行高度（未缩放）
        int rowsShown = Rows;    // 当前实际显示行数

        public PopupForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            Padding = new Padding(1);
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;   // 否则第一次 Show 时会被系统改成默认位置（左上）

            input = new InputBox(false);
            input.Placeholder = "输入关键字搜索片段…";
            HintBox hb = input.Box as HintBox;
            if (hb != null) hb.HintWhenFocused = true;
            // 不要在这里设 ImeMode.Disable：关键字、说明、正文都可能是中文，禁掉输入法后
            // 弹窗里只能敲英文/拼音搜索。和主界面其它搜索框保持一致，交给系统默认的输入法行为。
            input.SquareInner = true;
            // 上下各留 11px：框高 44，内层剩 22 ≈ 一行字高，文字才在框里垂直居中
            input.Padding = new Padding(Theme.Px(14), Theme.Px(11), Theme.Px(44), Theme.Px(11));
            input.BackColor = Theme.Field;
            input.Box.BackColor = Theme.Field;
            input.SetBounds(Theme.Px(14), Theme.Px(40), Theme.Px(592), Theme.Px(44));
            Controls.Add(input);

        list = new SnippetFlatList();
            list.SetBounds(Theme.Px(12), Theme.Px(86), Theme.Px(636), Theme.Px(RowH * Rows));
            list.BackColor = Theme.Card;
            list.ItemActivated += delegate { Choose(); };
            // 列表会随结果数量/窗口宽度改尺寸，每次 Resize 都重新套圆角裁剪。
            list.Resize += delegate { Theme.RoundControl(list, Theme.Px(10)); };
            Theme.RoundControl(list, Theme.Px(10));
            Controls.Add(list);

            footer = new Label();
            footer.BackColor = Color.Transparent;
            footer.ForeColor = Theme.Dim2;
            footer.Font = Theme.F(8.8f);
            footer.TextAlign = ContentAlignment.MiddleLeft;
            footer.SetBounds(Theme.Px(20), Theme.Px(88 + RowH * Rows), Theme.Px(620), Theme.Px(28));
            footer.Text = "↑↓ 选择    Enter 插入    Esc 关闭";
            Controls.Add(footer);

            // 清空小叉交给输入框自己画（见 InputBox.ShowClear）：子控件按钮在焦点态下会
            // 和输入框底色差一档，露出一块方块。
            input.ShowClear = true;
            input.ClearClick += delegate { Refresh2(); };

            input.Box.TextChanged += delegate
            {
                input.Invalidate();

                Refresh2();
            };
            input.Box.KeyDown += BoxKeyDown;
            // HintBox 会把 Enter / Esc 的 WM_KEYDOWN 吞掉（只发 SpecialKey），
            // 所以「回车插入 / Esc 关闭」必须挂这里，光挂 KeyDown 永远收不到。
            input.Box.SpecialKey += delegate (Keys k)
            {
                if (k == Keys.Enter) Choose();
                else if (k == Keys.Escape) Hide();
            };

            Paint += delegate (object o, PaintEventArgs pe)
            {
                Theme.DrawWindowFrame(pe.Graphics, ClientSize.Width, ClientSize.Height);
            };
            // 固定窗口：点了以后失焦 / 选完都不自动收，再点一次取消（只本次运行有效）。
            btnPin = new RButton();
            btnPin.Text = "";
            btnPin.Icon = "push-pin-simple";
            btnPin.IconScale = 0.46f;
            btnPin.Kind = BtnKind.Ghost;
            btnPin.Borderless = true;
            btnPin.TabStop = false;
            btnPin.Click += delegate { SetPinned(!pinned); };
            Controls.Add(btnPin);
            btnPin.BringToFront();

            btnClose = new RButton();
            btnClose.Text = "";
            btnClose.Icon = "Clear";
            btnClose.IconScale = 0.46f;
            btnClose.Kind = BtnKind.Ghost;
            btnClose.Borderless = true;
            btnClose.TabStop = false;
            btnClose.Click += delegate { Hide(); };
            Controls.Add(btnClose);
            btnClose.BringToFront();

            Deactivate += delegate { if (!pinned) Hide(); };
            KeyDown += delegate (object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { Hide(); e.Handled = true; }
            };

            // 标题：和「超级剪切板」弹层一致，左上角一行小标题
            PassLabel title = new PassLabel();
            title.BackColor = Color.Transparent;
            title.ForeColor = Theme.Text;
            title.Font = Theme.F(11f, FontStyle.Bold);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.SetBounds(Theme.Px(18), Theme.Px(8), Theme.Px(300), Theme.Px(24));
            title.Text = "文本快贴";
            Controls.Add(title);
            title.BringToFront();

            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // 不用 CS_DROPSHADOW，保持四边一致的细边框
                return cp;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            try { Theme.ApplyWindowRegion(this); }
            catch { }
            SyncWidths();
        }

        // 搜索框 / 列表 / 底栏按真实宽度铺满。以前宽度写死成 592 / 636，窗口是 660，
        // 于是搜索框右边总空出一块（用户截图指出的那条空白）。
        void SyncWidths()
        {
            if (input == null || list == null || footer == null) return;
            int cw = ClientSize.Width;
            if (cw <= Theme.Px(120)) return;
            input.SetBounds(Theme.Px(14), Theme.Px(40), cw - Theme.Px(28), input.Height);
            list.SetBounds(Theme.Px(12), Theme.Px(86), cw - Theme.Px(24), list.Height);
            footer.SetBounds(Theme.Px(20), footer.Top, cw - Theme.Px(40), footer.Height);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084 /* WM_NCHITTEST */)
            {
                Point p = new Point((short)(m.LParam.ToInt32() & 0xFFFF), (short)((m.LParam.ToInt32() >> 16) & 0xFFFF));
                Point c = PointToClient(p);
                if (c.Y >= 0 && c.Y <= Theme.Px(56) && c.X < Width - Theme.Px(120))
                {
                    m.Result = (IntPtr)2; // HTCAPTION
                    return;
                }
            }
            base.WndProc(ref m);
        }

        public void ShowPopup()
        {
            input.Box.Text = "";
            Refresh2();                       // 先算出行数，再定尺寸/位置，首次弹出才不会乱跑
            Rectangle wa = Win.MonitorWorkArea();
            // 弹层宽度按当前鼠标所在屏幕的逻辑宽度自适应：1920 仍是 660，2K/4K 屏最多放到 860，
            // 避免“大屏上一条细长条”的观感；多屏时不能拿主屏宽度去算副屏弹层。
            int logicalW = (int)(wa.Width / Math.Max(1f, Theme.S));
            int want = (int)(logicalW * 0.34f);
            int w = Theme.Px(Math.Max(660, Math.Min(860, want)));
            int maxW = Math.Max(Theme.Px(320), wa.Width - Theme.Px(16));
            if (w > maxW) w = maxW;
            int h = Theme.Px(124 + RowH * rowsShown);
            Size = new Size(w, h);            // 先定尺寸……
            FitRows();                        // 尺寸定下来后按真实宽度重排一次
            int left = wa.X + (wa.Width - w) / 2;
            int top = wa.Y + Math.Max(Theme.Px(40), (wa.Height - h) / 3);   // ……再按最终高度垂直居中偏上
            Location = new Point(left, top);
            btnPin.SetBounds(w - Theme.Px(72), Theme.Px(8), Theme.Px(30), Theme.Px(30));
            btnClose.SetBounds(w - Theme.Px(40), Theme.Px(8), Theme.Px(30), Theme.Px(30));
            try { Theme.Restyle(this); } catch { }
            Log.D("ShowPopup before Show");
            Show();
            Location = new Point(left, top);   // Show 之后系统可能再挪一次，强制回到算好的位置
            Log.D("ShowPopup after Show, visible=" + Visible);
            Activate();
            Win.ForceForeground(Handle);
            input.FocusBox();
            Log.D("ShowPopup end");
            if (results.Count > 0) list.SelectedIndex = 0;
        }

        void Refresh2()
        {
            if (Store == null) return;   // 正常流程 App 构造时就注入；留个兜底，别在刷新时空引用
            string q = input.Box.Text.Trim();
            results = Store.Search(q);
            // 列表要放「全部」结果，超出可视行数时 ListBox 才会自己长出竖向滚动条；
            // 之前只塞 Rows 条，于是永远没有滚动条、后面几条也够不着。
            const int MaxItems = 300;
            list.SetData(results, MaxItems);
            FitRows();
            if (list.Count > 0) list.SelectedIndex = 0;
            if (results.Count == 0) footer.Text = "没有匹配的片段，试试别的关键字";
            else if (results.Count > rowsShown) footer.Text = "共 " + results.Count + " 个片段     ↑↓ 选择    Enter 插入    Esc 关闭";
            else footer.Text = "共 " + results.Count + " 个片段    ↑↓ 选择    Enter 插入    Esc 关闭";
        }

        // 按「结果条数」和「屏幕可用高度」算弹层该显示几行，并同步列表/底栏/窗口尺寸。
        void FitRows()
        {
            int maxRows = Rows;
            try
            {
                Rectangle wa = Win.MonitorWorkArea();
                int fit = (wa.Height - Theme.Px(150)) / Math.Max(1, Theme.Px(RowH));
                if (fit < maxRows) maxRows = Math.Max(1, fit);
            }
            catch { }

            int want = results.Count < 1 ? 1 : results.Count;
            if (want > maxRows) want = maxRows;
            if (want < 1) want = 1;

            bool changed = want != rowsShown;
            rowsShown = want;

            int cw = ClientSize.Width;
            if (cw <= Theme.Px(120)) cw = Theme.Px(660);
            input.SetBounds(Theme.Px(14), Theme.Px(40), cw - Theme.Px(28), Theme.Px(44));
            list.SetBounds(Theme.Px(12), Theme.Px(86), cw - Theme.Px(24), Theme.Px(RowH * rowsShown));
            footer.SetBounds(Theme.Px(20), Theme.Px(88 + RowH * rowsShown), cw - Theme.Px(40), Theme.Px(28));

            if (changed && IsHandleCreated && Visible)
            {
                int h = Theme.Px(124 + RowH * rowsShown);
                if (h != Height) Height = h;
            }
        }

        void BoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down) { MoveSel(1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Up) { MoveSel(-1); e.SuppressKeyPress = true; }

            else if (e.KeyCode == Keys.PageDown) { MoveSel(5); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageUp) { MoveSel(-5); e.SuppressKeyPress = true; }
        }

        void MoveSel(int delta)
        {
            if (list.Count == 0) return;
            int i = list.SelectedIndex + delta;
            if (i < 0) i = 0;
            if (i >= list.Count) i = list.Count - 1;
            list.SelectedIndex = i;
        }

        void SetPinned(bool on)
        {
            pinned = on;
            btnPin.IconColorOverride = on ? Theme.Accent : Color.Empty;   // 图标本身变色，肉眼能看出固定状态
            btnPin.Invalidate();
        }

        void Choose()
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= results.Count) return;
            Snippet s = results[list.SelectedIndex];
            Log.D("Choose -> " + s.Title);
            // 固定窗口时选完仍保持打开，便于连续插入；取消固定后恢复“选完即收”
            if (!pinned) Hide();
            if (Chosen != null) Chosen(this, s);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Hide(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}

    
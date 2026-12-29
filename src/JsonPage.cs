using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>「JSON 格式化」页：左输入、右可折叠树。工具条在顶部，用图标按钮。</summary>
    public class JsonPage : Panel
    {

        HintBox input;
        JsonTree tree;
        BuffPanel inCard, outCard;
        RButton btnFormat, btnMinify, btnCopy, btnClearIn, btnClearOut, btnFold, btnNums, btnHistory;
        InputBox searchBox;
        RButton btnPrevHit, btnNextHit, btnSearchClear;
        Label searchCount;
        Label status, hintLeft, hintRight;
        EscapeCheck chkEscape;
        ToolTip tips;
        Timer debounce;
        EditKeyFilter filter;
        Font mono, ico;
        int lastLen;
        string lastHistorySource = null;   // 上一次成功格式化对应的左侧原文
        string lastHistoryText = null;     // 与它对应的可入历史文本（过度转义时是归一化后的文本）
        HintBox editBox;
        JNode editNode;
        int editGen;   // 打开编辑框时右树的“代次”，用来发现树在编辑期间被换掉

        public JsonPage()
        {
            BackColor = Theme.Bg;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            mono = null;
            try
            {
                Font f = new Font("Consolas", 10.5f);
                if (f.Name.IndexOf("Consolas", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    // 回退字体：先释放探测用的那个，否则每建一次页面泄漏一个 GDI 字体
                    f.Dispose();
                    f = new Font("Courier New", 10.5f);
                }
                mono = f;
            }
            catch { }
            if (mono == null) mono = Theme.F(10f);
            ico = Theme.IconFont(11f);

            JsonHistory.Load();

            tips = new ToolTip();
            tips.InitialDelay = 350;
            tips.ReshowDelay = 100;

            btnFold = MakeIconButton("folded", "全部折叠 / 全部展开");
            btnFold.Click += delegate { ToggleAll(); };

            btnHistory = MakeIconButton("history", "历史记录");
            btnHistory.Click += delegate { ShowHistory(); };

            btnNums = MakeIconButton("list-numbers", "显示行号");
            btnNums.Click += delegate { ToggleNumbers(); };

            btnFormat = MakeIconButton("Reset", "格式化");
            btnFormat.Click += delegate { FormatNow(); };

            btnMinify = MakeIconButton("Compress", "压缩");
            btnMinify.Click += delegate { ToggleMinify(); };

            btnCopy = MakeIconButton("copy", "复制结果");
            btnCopy.Kind = BtnKind.Primary;
            btnCopy.Click += delegate { CopyOut(); };

            status = new Label();
            status.AutoSize = false;
            status.AutoEllipsis = true;
            status.BackColor = Color.Transparent;
            status.ForeColor = Theme.Dim2;
            status.Font = Theme.F(9f);
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Text = "把 JSON 粘贴到左边，会自动排版。";
            Controls.Add(status);

            inCard = new BuffPanel();
            // 四角露直角底图是因为面板自身背景用了和圆角填充相同的 Field；
            // 改成页面底色后，圆角外侧就是正确的页面背景。
            inCard.BackColor = Theme.Bg;
            inCard.Paint += delegate (object o, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle fill = new Rectangle(0, 0, inCard.Width, inCard.Height);
                Rectangle stroke = new Rectangle(0, 0, inCard.Width, inCard.Height);
                Theme.FillRound(e.Graphics, fill, Theme.Px(10), Theme.Field);
                Theme.StrokeRound(e.Graphics, stroke, Theme.Px(10), Theme.BorderSoft);
            };
            Controls.Add(inCard);

            outCard = new BuffPanel();
            outCard.BackColor = Theme.Bg;
            outCard.Paint += delegate (object o, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle fill = new Rectangle(0, 0, outCard.Width, outCard.Height);
                Rectangle stroke = new Rectangle(0, 0, outCard.Width, outCard.Height);
                Theme.FillRound(e.Graphics, fill, Theme.Px(10), Theme.Field);
                Theme.StrokeRound(e.Graphics, stroke, Theme.Px(10), Theme.BorderSoft);
            };
            Controls.Add(outCard);

            hintLeft = MakeHint("原始 JSON");
            hintRight = MakeHint("格式化 JSON");

            // 右侧：字符串值默认显示 \n 等转义；取消勾选后按真实换行展开
            chkEscape = new EscapeCheck();
            chkEscape.Checked = true;
            chkEscape.Changed += delegate
            {
                HideEditorIfOpen();
                tree.KeepEscape = chkEscape.Checked;
            };
            Controls.Add(chkEscape);
            tips.SetToolTip(chkEscape, "保留转义：右侧显示 \\n 等转义字符；关闭后按真实换行显示");

            // 提示气泡统一走系统桌面右下角的 NotifyBubble（自绘分层窗口），不在页面内占位

            // 搜索框：按字段名或值过滤定位，Enter / Shift+Enter 上下跳
            // 样式跟「超级剪切板」那条搜索框一致：不设 Flat，用 InputBox 默认的圆角输入框
            searchBox = new InputBox(false);
            searchBox.Placeholder = "搜索字段或值";
            searchBox.Box.HintWhenFocused = true;
            // 内边距沿用 InputBox 默认（18,9,12,9），只把右侧加宽给「计数 / 上下 / ✕」让位；
            searchBox.Padding = new Padding(Theme.Px(18), Theme.Px(9), Theme.Px(120), Theme.Px(9));
            // 字号跟着 InputBox 默认走（10.5f），和「超级剪切板」那条完全一致；不要再单独设字体
            // 先在 ctor 里给个正常宽度：句柄按默认小尺寸创建过会让 EDIT 记住横向滚动位置，
            // 之后 LayoutPage 放大也会残留「左边空白、文字挤在右边」的假象。
            searchBox.SetBounds(0, 0, Theme.Px(240), Theme.Px(38));
            searchBox.Box.TextChanged += delegate { ApplySearch(); };
            // 单行 TextBox 的 Enter / Esc 会被 HintBox.WndProc 直接吞掉（它只发 SpecialKey），
            // 所以必须挂 SpecialKey，光挂 KeyDown 是收不到的。
            searchBox.Box.SpecialKey += delegate (Keys k)
            {
                if (k == Keys.Enter)
                {
                    bool back = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
                    tree.HitNext(back ? -1 : 1);
                    ShowSearchInfo();
                }
                else if (k == Keys.Escape)
                {
                    searchBox.Box.Text = "";
                }
            };
            // 搜索框右侧：计数 + 上一个 / 下一个 + 清空，全部压在框内
            searchCount = new Label();
            searchCount.AutoSize = false;
            searchCount.BackColor = Theme.Field;   // 压在输入框里：跟着框的底色走，透明或写死 Card 都会露出方框
            searchCount.ForeColor = Theme.Dim2;
            searchCount.Font = Theme.F(8.8f);
            searchCount.TextAlign = ContentAlignment.MiddleRight;
            searchCount.Text = "";
            searchBox.Controls.Add(searchCount);
            searchCount.BackColor = searchBox.CurrentBack;

            btnPrevHit = MkIcon("caret-up", "上一项", delegate { tree.HitNext(-1); ShowSearchInfo(); });
            btnNextHit = MkIcon("caret-down", "下一项", delegate { tree.HitNext(1); ShowSearchInfo(); });
            btnSearchClear = MkIcon("Clear", "清空搜索", delegate { searchBox.Box.Text = ""; searchBox.Box.Focus(); });
            searchBox.Controls.Add(btnPrevHit);
            searchBox.Controls.Add(btnNextHit);
            searchBox.Controls.Add(btnSearchClear);
            btnPrevHit.Visible = false; btnNextHit.Visible = false; btnSearchClear.Visible = false; searchCount.Visible = false;

            Controls.Add(searchBox);


            input = new HintBox();
            input.Multiline = true;
            // 让 Enter 走正常键处理：Ctrl+Enter 才能进入 KeyDown 并被抑制换行，普通 Enter 仍换行
            input.AcceptsReturn = true;
            input.MultilineEnter = true;
            input.BorderStyle = BorderStyle.None;
            input.BackColor = Theme.Card;
            input.ScrollBars = ScrollBars.None;   // 内容不够长时不显示，和右侧行为保持一致
            input.AcceptsTab = true;
            input.WordWrap = true;
            // 默认 MaxLength 只有 32767，和 JSON 页 2MB 的容量提示对不上；这里显式放开到同一上限
            input.MaxLength = JsonText.MaxLength + 1;   // 多 1 个字符，好让“超过 2MB”的校验真的能触发
            input.BackColor = Theme.Card;
            input.KeepBackColor = true;
            input.ForeColor = Theme.Text;
            input.Font = mono;
            input.Hint = "在这里粘贴 JSON…";
            input.HintWhenFocused = true;
            input.TextChanged += delegate
            {
                // 滚动条要立刻跟上：等 260ms 的格式化防抖会有一段“内容已经很长、
                // 但既没有滚动条也没排好版”的空窗，粘贴大段 JSON 时特别明显。
                QueueInputScrollSync();   // 不能在 EN_CHANGE 里同步改 ScrollBars，会重建句柄
                // 控件到 MaxLength 就不再接受字符，粘贴更长的内容会被静默截断；
                // 这里给出明确提示，免得用户以为整段都进来了。
                if (!syncingInput && input.TextLength >= input.MaxLength)
                    SetStatus("✗ 内容已达到 2 MB 上限，超过 2 MB 的部分无法处理（更长的粘贴内容可能已被截断），建议分段处理。", true);
                if (!syncingInput) Restart();
            };
            Controls.Add(input);

            tree = new JsonTree();
            editBox = new HintBox();
            editBox.MaxLength = 0;
            editBox.Visible = false;
            editBox.Font = mono;
            editBox.BorderStyle = BorderStyle.None;
            editBox.BackColor = Theme.Card;
            editBox.ForeColor = Theme.Text;
            editBox.KeyDown += EditBoxKeyDown;
            editBox.SpecialKey += delegate(Keys k) { CommitEdit(k == Keys.Enter); };
            editBox.LostFocus += delegate { CommitEdit(true); };   // 点到别处 = 保存
            editBox.PreviewKeyDown += delegate(object s2, PreviewKeyDownEventArgs e2)
            {
                // 回车不能在这里统一提交：多行值里回车是换行，提交走 Ctrl+Enter / 点别处
                if (e2.KeyCode == Keys.Escape) { CommitEdit(false); }
            };
            Controls.Add(editBox);
            // 编辑框的边框：TextBox 自己不能设边色，所以在它下面垫一个只画 1px 主色描边的面板
            editFrame = new Panel();
            editFrame.Visible = false;
            editFrame.BackColor = Theme.Card;
            editFrame.Paint += delegate(object s3, PaintEventArgs pe3)
            {
                using (Pen pen = new Pen(Theme.Accent, 2f)) { System.Drawing.Drawing2D.SmoothingMode sm = pe3.Graphics.SmoothingMode; pe3.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using (System.Drawing.Drawing2D.GraphicsPath gp = Theme.Round(new Rectangle(1, 1, editFrame.Width - 3, editFrame.Height - 3), Theme.Px(3))) pe3.Graphics.DrawPath(pen, gp); pe3.Graphics.SmoothingMode = sm; }
            };
            Controls.Add(editFrame);
            tree.FoldChanged += delegate { UpdateFoldIcon(); };
            tree.ValueActivated += OnValueActivated;
            tree.KeyActivated += OnKeyActivated;
        tree.Scrolled += delegate
        {
            if (editBox != null && editBox.Visible)
            {
                CommitEdit(true);
                // 校验失败时 CommitEdit 会留着编辑框让用户改；但滚动后原行已经移走，
                // 编辑框再悬在原坐标就脱离字段了，这里直接收起。
                HideEditorIfOpen();
            }
        };
            filter = new EditKeyFilter(this);
            Application.AddMessageFilter(filter);
            tree.BackColor = Theme.Card;
            tree.Font = mono;
            Controls.Add(tree);

            btnClearIn = MakeIconButton("Clear", "清空左边");
            btnClearIn.Visible = false;
            btnClearIn.Font = Theme.F(8.6f);
            btnClearIn.Click += delegate
            {
                SetInputText("");
                tree.Clear();
                UpdateFoldIcon();
                SetStatus("已清空左边。", false);
                try { input.Focus(); } catch { }
            };
            btnClearOut = MakeIconButton("trash", "清空");
            btnClearOut.Click += delegate
            {
                lastLen = 0;
                SetInputText("");
                tree.Clear();
                UpdateFoldIcon();
                SetStatus("已清空左右两边。", false);
                try { input.Focus(); } catch { }
            };

            input.BringToFront();
            tree.BringToFront();

            debounce = new Timer();
            debounce.Interval = 260;
            debounce.Tick += delegate { debounce.Stop(); FormatNow(); };

            input.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FormatNow(); }
                else if (e.Control && !e.Alt && e.Shift && e.KeyCode == Keys.M) { e.SuppressKeyPress = true; MinifyNow(); }
            };

            tree.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (!e.Control || e.Alt || e.Shift || e.KeyCode != Keys.C) return;
                string t = tree.TokenText();
                if (t.Length == 0) return;
                string err;
                if (App.CopyGeneratedText(t, out err)) SetStatus("✓ 已复制选中内容", false);
                else SetStatus("✗ 复制失败：" + err, true);
                e.SuppressKeyPress = true;
            };

            Resize += delegate { LayoutPage(); };
            UpdateFoldIcon();
        }

        RButton MakeIconButton(string glyph, string tip)
        {
            RButton b = new RButton();
            b.Text = glyph;
            b.Kind = BtnKind.Ghost;
            b.Icon = glyph;
            b.IconScale = 0.5f;
            b.Font = ico;
            b.TabStop = false;
            Controls.Add(b);
            tips.SetToolTip(b, tip);
            return b;
        }

        Label MakeHint(string text)
        {
            Label l = new Label();
            l.AutoSize = false;
            l.BackColor = Color.Transparent;
            l.ForeColor = Theme.Dim2;
            l.Font = Theme.F(8.6f);
            l.Text = text;
            Controls.Add(l);
            return l;
        }

        /// <summary>左侧输入框：内容超过可视高度才显示滚动条。</summary>
        /// <summary>造一个框内小图标按钮（无底色，hover 才浮起来）。</summary>
        RButton MkIcon(string icon, string tip, EventHandler onClick)
        {
            RButton b = new RButton();
            b.Text = "";
            b.Icon = icon;
            b.IconScale = 0.5f;
            b.Kind = BtnKind.Subtle;
            // 压在输入框里：底色由 InputBox.CurrentBack 决定（聚焦/失焦都一致），不能写死 OnCard
            b.Borderless = true;
            b.Radius = Theme.Px(6);
            b.Cursor = Cursors.Hand;
            b.Click += onClick;
            if (tips != null) tips.SetToolTip(b, tip);
            return b;
        }

        /// <summary>搜索框里只有空白字符时等同于未搜索，不能露出导航/清空按钮。</summary>
        public static bool HasSearchText(string text)
        {
            return !string.IsNullOrEmpty(text) && text.Trim().Length > 0;
        }

        void ApplySearch()
        {
            if (tree == null || searchBox == null) return;
            tree.SearchText = searchBox.Box.Text.Trim();
            ShowSearchInfo();
        }

        /// <summary>命中信息追加到状态栏，不再单独占一块 UI。</summary>
        void ShowSearchInfo()
        {
            if (searchCount == null || tree == null) return;
            bool hasSearch = searchBox != null && HasSearchText(searchBox.Box.Text);
            if (btnPrevHit != null) btnPrevHit.Visible = hasSearch;
            if (btnNextHit != null) btnNextHit.Visible = hasSearch;
            if (btnSearchClear != null) btnSearchClear.Visible = hasSearch;
            searchCount.Visible = hasSearch;
            if (searchBox != null && searchBox.Width > 0)
            {
                int padR = Theme.Px(18);
                if (hasSearch) padR = Math.Max(Theme.Px(18), searchBox.Width - searchCount.Left + Theme.Px(10));
                searchBox.Padding = new Padding(Theme.Px(18), Theme.Px(9), padR, Theme.Px(9));
            }
            if (string.IsNullOrEmpty(tree.SearchText)) { searchCount.Text = ""; return; }
            if (tree.HitCount == 0) { searchCount.Text = "0"; return; }
            searchCount.Text = tree.HitIndex + "/" + tree.HitCount;
        }


        void SyncInputScroll()
        {
            if (input == null || !input.IsHandleCreated) return;
            bool need;
            try
            {
                // 不能用 GetLineFromCharIndex：刚用代码塞进一大段文本时，原生 EDIT 还没
                // 重排，它会把 60 行算成 7 行，于是滚动条永远不出现（用户遇到的就是这个）。
                // 直接按换行宽度量一次高度，超过输入框才给滚动条；超大文本直接判定需要。
                string t = input.Text ?? "";
                if (t.Length > 20000) need = true;
                else
                {
                    int wrapW = Math.Max(Theme.Px(40), input.ClientSize.Width - Theme.Px(4));
                    Size sz = TextRenderer.MeasureText(t, input.Font, new Size(wrapW, Theme.MeasureCap),
                        TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
                    need = sz.Height > input.ClientSize.Height - Theme.Px(4);
                }
            }
            catch { need = true; }
            ScrollBars want = need ? (input.WordWrap ? ScrollBars.Vertical : ScrollBars.Both) : ScrollBars.None;
            if (input.ScrollBars == want) return;
            // 改 ScrollBars 会让原生 EDIT 重建句柄，插入点/选区/焦点全丢。
            // 这里先存后补，否则一次粘贴后光标就回到开头，下一次 Ctrl+V 会插到最上面。
            bool hadFocus = input.Focused;
            int ss = input.SelectionStart, sl = input.SelectionLength;
            input.ScrollBars = want;
            try
            {
                if (ss > input.TextLength) ss = input.TextLength;
                input.SelectionStart = ss;
                input.SelectionLength = sl;
            }
            catch { }
            if (hadFocus && !input.Focused)
            {
                try { input.Focus(); } catch { }
            }
        }

        void LayoutPage()
        {
            int w = Width, h = Height;
            if (w <= 0 || h <= 0) return;
            int pad = Theme.Px(8);
            int bottom = Theme.Px(26);

            // 顶部整条搜索栏（横跨整页），下面才是「原始 / 格式化」标题行 + 两栏卡片
            int sH = Theme.Px(38);
            int sTop = Theme.Px(2);
            int rowY = sTop + sH + Theme.Px(8);
            int cardsTop = rowY + Theme.Px(26);   // 图标 30 高、上沿在 rowY-4，卡片从 rowY+26 起，正好不压边

            int cardsH = h - cardsTop - bottom;
            int gap = Theme.Px(14);
            int half = (w - gap - pad * 2) / 2;

            inCard.SetBounds(pad, cardsTop, half, cardsH);
            outCard.SetBounds(pad + half + gap, cardsTop, w - (pad + half + gap) - pad, cardsH);

            hintLeft.SetBounds(inCard.Left + Theme.Px(4), rowY, Theme.Px(200), Theme.Px(20));
            hintRight.SetBounds(outCard.Left + Theme.Px(4), rowY, Theme.Px(160), Theme.Px(20));

            // 工具条：右上角一排图标（含右侧清空）
            int bs = Theme.Px(30), gapB = Theme.Px(8), by = rowY - Theme.Px(4);
            // 从右往左：复制 · 重新格式化 · 折叠 · 压缩 · 行号 · 删除（= 左→右读：删除 行号 压缩 折叠 重新格式化 复制）
            int x = w - pad - bs;
            btnCopy.SetBounds(x, by, bs, bs); x -= bs + gapB;
            btnFormat.SetBounds(x, by, bs, bs); x -= bs + gapB;
            btnFold.SetBounds(x, by, bs, bs); x -= bs + gapB;
            btnMinify.SetBounds(x, by, bs, bs); x -= bs + gapB;
            btnNums.SetBounds(x, by, bs, bs); x -= bs + gapB;
            btnClearOut.SetBounds(x, by, bs, bs);

            // “保留转义”放在工具栏最左边（清空按钮之前），和图标按钮同一行。
            // 窗口拖窄时放不下就先收起文字、只留开关；再窄就整个隐藏，
            // 否则它会被 clamp 到图标按钮上，把“清空”按钮压住（截图里的那个问题）。
            int swW = Theme.Px(34);
            int rightLimit = btnClearOut.Left - Theme.Px(6);
            int leftLimit = hintRight.Right + Theme.Px(10);
            int textW = TextRenderer.MeasureText("保留转义", chkEscape.Font).Width;
            int cwFull = swW + Theme.Px(8) + textW + Theme.Px(4);
            bool showText = rightLimit - cwFull >= leftLimit;
            // 收成小开关后可以让它压在空的提示文字上（提示会先隐藏），
            // 但不能压到按钮上。
            if (!showText) leftLimit = outCard.Left + Theme.Px(4);
            int cw = showText ? cwFull : swW + Theme.Px(2);
            int cx = rightLimit - cw;
            if (cx < leftLimit)
            {
                chkEscape.Visible = false;
            }
            else
            {
                chkEscape.Visible = true;
                chkEscape.Compact = !showText;
                chkEscape.SetBounds(cx, by + (bs - Theme.Px(20)) / 2, cw, Theme.Px(20));
                chkEscape.BringToFront();
            }
            // 小开关压住提示文字时把提示藏起来，免得文字从开关底下透出来
            hintRight.Visible = !chkEscape.Visible || chkEscape.Left >= hintRight.Right;

            btnHistory.SetBounds(inCard.Right - Theme.Px(34), by, bs, bs);

            // 搜索条横跨整页顶部（和超级剪切板那条一致）
            int boxW = w - Theme.Px(16);
            searchBox.SetBounds(Theme.Px(8), sTop, boxW, sH);
            int iconS = Theme.Px(22), iconGap = Theme.Px(2), padR = Theme.Px(6);
            int ix = sH - padR - iconS;
            // 用 boxW 而不是 searchBox.Width：首次布局时控件的 Width 还没刷新，
            // 用它算出来的坐标会跑到框外面，露出页面底色一圈。
            btnSearchClear.SetBounds(boxW - padR - iconS - Theme.Px(2), (sH - iconS) / 2, iconS, iconS);
            ix = btnSearchClear.Left - iconGap - iconS;
            btnNextHit.SetBounds(ix, (sH - iconS) / 2, iconS, iconS);
            ix -= iconGap + iconS;
            btnPrevHit.SetBounds(ix, (sH - iconS) / 2, iconS, iconS);
            ix -= Theme.Px(4) + Theme.Px(46);
            searchCount.SetBounds(ix, (sH - Theme.Px(18)) / 2, Theme.Px(46), Theme.Px(18));
            // 有搜索文字时才显示上下查询、计数、清空；没有文字时只保留普通输入框。
            bool hasSearch = HasSearchText(searchBox.Box.Text);
            btnPrevHit.Visible = hasSearch; btnNextHit.Visible = hasSearch;
            btnSearchClear.Visible = hasSearch; searchCount.Visible = hasSearch;
            // 内层 TextBox 的右内边距要留够图标那几个位置，否则它一直铺到框右缘，
            // 图标之间的空隙会露出 TextBox 的白底（看着像三块小方框）。
            searchBox.Padding = new Padding(Theme.Px(18), Theme.Px(9),
                                            hasSearch ? boxW - searchCount.Left + Theme.Px(10) : Theme.Px(18), Theme.Px(9));
            btnSearchClear.BringToFront(); btnNextHit.BringToFront(); btnPrevHit.BringToFront(); searchCount.BringToFront();
            // 内边距在 ctor 里统一设定（18,9,120,9），这里不要再改，否则会盖掉


            input.SetBounds(inCard.Left + Theme.Px(10), inCard.Top + Theme.Px(8),
                            inCard.Width - Theme.Px(20), inCard.Height - Theme.Px(16));
            // 先摆好输入框再判断要不要滚动条：以前顺序反了，量的是上一轮的旧高度。
            // 同样排队执行：布局可能发生在 WM_SIZE/粘贴回调里，别在那儿重建 EDIT 句柄。
            QueueInputScrollSync();
            Theme.RoundControl(input, Theme.Px(8));
            tree.SetBounds(outCard.Left + Theme.Px(6), outCard.Top + Theme.Px(10),
                           outCard.Width - Theme.Px(12), outCard.Height - Theme.Px(20));
            Theme.RoundControl(tree, Theme.Px(8));

            status.SetBounds(pad + Theme.Px(2), h - Theme.Px(24), Math.Max(Theme.Px(100), w - Theme.Px(8)), Theme.Px(20));

            btnCopy.BringToFront(); btnMinify.BringToFront(); btnFormat.BringToFront(); btnFold.BringToFront();
            btnClearIn.BringToFront(); btnClearOut.BringToFront(); btnNums.BringToFront(); btnHistory.BringToFront();
            hintLeft.BringToFront(); hintRight.BringToFront();
        }

        void ToggleNumbers()
        {
            tree.ShowLineNumbers = !tree.ShowLineNumbers;
            btnNums.Kind = tree.ShowLineNumbers ? BtnKind.Pill : BtnKind.Ghost;
            tips.SetToolTip(btnNums, tree.ShowLineNumbers ? "隐藏行号" : "显示行号");
            btnNums.Invalidate();
        }

        void ToggleAll()
        {
            if (!tree.HasRoot || tree.IsCompact) return;
            if (tree.HasExpanded) tree.CollapseAll();
            else tree.ExpandAll();
            UpdateFoldIcon();
        }

        void UpdateFoldIcon()
        {
            bool has = tree.HasRoot;
            bool compact = tree.IsCompact;
            btnFold.Enabled = has && !compact;
            bool open = has && tree.HasExpanded;
            btnFold.IconRotate = open ? 0 : 180;
            btnFold.Kind = open ? BtnKind.Ghost : BtnKind.Pill;   // 折叠状态用变色提示
            btnFold.Invalidate();
            tips.SetToolTip(btnFold, compact ? "压缩视图下不可折叠" : (open ? "折叠" : "展开"));
            btnFold.Invalidate();
            // 压缩视图被格式化/清空退出后，压缩按钮的高亮和提示也要一起复位，
            // 否则按钮还显示“已压缩”，点一下却会再次压缩而不是恢复。
            btnMinify.Kind = compact ? BtnKind.Pill : BtnKind.Ghost;
            tips.SetToolTip(btnMinify, compact ? "已压缩" : "压缩");
            btnMinify.Invalidate();
            // 每次文档变化（格式化/清空/内联编辑/粘贴）后同步“命中 n/m”，
            // 否则搜着搜着改内容，状态栏还停在上一次的命中数上。
            ShowSearchInfo();
        }

        void Restart()
        {
            if (debounce != null) { debounce.Stop(); debounce.Start(); }
        }

        /// <summary>程序自己回写左栏时不要触发防抖重排，否则右侧视图会跳回顶部、选中行也会丢。</summary>
        void SetInputText(string text)
        {
            // 左侧原文被整段替换（清空/载入历史/编辑提交）时，残留的右侧内联编辑框必须一起收起，
            // 否则校验失败后点清空等按钮，旧编辑框还会悬在已经换掉的文档上面。
            HideEditorIfOpen();
            // 超大文档关掉自动换行：带 WordWrap 的原生 EDIT 塞 30 万字符要 3 秒，
            // 之后切一次滚动条还要 6 秒；JSON 格式化后每行都很短，关掉换行没有副作用。
            bool bigDoc = text != null && text.Length > 50000;
            if (input.WordWrap == bigDoc) input.WordWrap = !bigDoc;
            if (bigDoc && input.ScrollBars != ScrollBars.Both) input.ScrollBars = ScrollBars.Both;
            syncingInput = true;
            try
            {
                input.Text = text;
                lastLen = text.Length;
            }
            finally { syncingInput = false; }
            // 这里绕过了 TextChanged，得补一次：右键“粘贴”、历史记录、内联编辑都会把更长的内容塞进来。
            // 同样推迟到消息末尾，别在写 Text 的调用栈里重建句柄。
            QueueInputScrollSync();
        }

        bool inputScrollQueued;

        /// <summary>把滚动条同步推迟到当前消息处理完之后（避免在 EN_CHANGE 里重建 EDIT 句柄）。</summary>
        void QueueInputScrollSync()
        {
            if (inputScrollQueued) return;
            inputScrollQueued = true;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    inputScrollQueued = false;
                    if (!IsDisposed) SyncInputScroll();
                });
            }
            catch { inputScrollQueued = false; }
        }

        public bool FormatNow()
        {
            // 外面再包一层：格式化是唯一会同时碰“解析 + 建树 + 重排 + 绘制”的入口，
            // 万一哪里抛了没人接，至少日志里能留下一行，而不是进程直接没了。
            try
            {
                return FormatNowCore();
            }
            catch (Exception ex)
            {
                Log.W("json format EX: " + ex.GetType().Name + ": " + ex.Message);
                try { tree.Clear(); UpdateFoldIcon(); } catch { }
                SetStatus("✗ 格式化时出错：" + ex.Message, true);
                return false;
            }
        }

        bool FormatNowCore()
        {
            // 右侧树即将按左侧原文重建，任何内联编辑框（包括校验失败仍留着的）都不能继续挂着
            HideEditorIfOpen();
            string src = input.Text;
            // 进入格式化必然会 SetRoot/Clear 退出压缩视图，按钮状态同步由 UpdateFoldIcon 负责。
            Log.W("json format start len=" + src.Length);
            if (src.Trim().Length == 0)
            {
                tree.Clear();
                lastHistorySource = null;
                lastHistoryText = null;
                UpdateFoldIcon();
                SetStatus("把 JSON 粘贴到左边，会自动排版。", false);
                return false;
            }
            // 控件上限是 2MB+1：多出的 1 个字符只用来判断“是否超限”，不要真的去解析
            if (src.Length > JsonText.MaxLength)
            {
                tree.Clear();
                lastHistorySource = null;
                lastHistoryText = null;
                UpdateFoldIcon();
                SetStatus("✗ 内容超过 2 MB，已停止格式化，建议分段处理。", true);
                Log.W("json format skip, too large len=" + src.Length);
                return false;
            }

            string err;
            string note = null;
            string historyText = src;
            JNode root = JsonParse.Parse(src, out err);

            // 原文不合法时，先试试是不是被过度转义过（"" 或 \"），能还原就只用于右侧解析。
            // 绝不要回写 input.Text：防抖会在每次粘贴后自动跑，回写等于把用户刚粘的原文改掉。
            if (root == null)
            {
                string fixedText, n2;
                if (JsonText.TryNormalize(src, out fixedText, out n2))
                {
                    root = JsonParse.Parse(fixedText, out err);
                    if (root != null)
                    {
                        note = n2 + "（仅用于显示，左侧原文未改动）";
                        historyText = fixedText;   // 历史只存能解析的文本，不能存左侧那段非法原文
                    }
                }
            }

            if (root == null)
            {
                tree.Clear();
                lastHistorySource = null;
                lastHistoryText = null;
                UpdateFoldIcon();
                SetStatus("✗ " + err, true);
                Log.W("json format fail len=" + src.Length + " err=" + err);
                return false;
            }
            // 同名键只保留最后一个值：主流解析器都是这个语义，留着重复键会让不同工具读出不同结果
            int dup = JsonParse.DedupeKeys(root);
            if (dup > 0) note = (note == null ? "" : note + "；") + "已去掉 " + dup + " 个重复键（保留最后一个值）";
            tree.SetRoot(root);
            UpdateFoldIcon();

            // 不要动光标：以前这里把插入点重置到开头，连续 Ctrl+V 时下一次粘贴就插到文档最上面了
            lastLen = src.Length;
            lastHistorySource = src;
            lastHistoryText = historyText;
            SyncInputScroll();
            QueueHistory();
            if (src.Length > 0 && src != lastCounted && Achievements.I != null)
            {
                lastCounted = src;
                Achievements.I.Bump("json", src);
            }
            string extra = note == null ? "" : " · " + note;
            SetStatus("✓ 合法 JSON · " + tree.TotalLines + " 行 · " + (src.Length / 1024.0).ToString("0.0") + " KB" + extra, false);
            if (src.Length >= 20000) Log.W("json format ok lines=" + tree.TotalLines + " len=" + src.Length);
            return true;
        }

        string lastCounted;

        Timer histTimer;

        protected override void Dispose(bool disposing)
        {
            // 页面关掉后过滤器还会拦住全局按键并强引用这个页面，必须摘掉
            if (disposing && filter != null)
            {
                try { Application.RemoveMessageFilter(filter); } catch { }
                filter = null;
            }
            if (disposing)
            {
                // 这里是自己 new 的字体；mono 可能是 Theme 的共享缓存字体，绝不能 Dispose
                if (mono != null && !object.ReferenceEquals(mono, Theme.F(10f))) { try { mono.Dispose(); } catch { } }
                mono = null;
                if (tips != null) { try { tips.Dispose(); } catch { } tips = null; }
                if (debounce != null) { try { debounce.Stop(); debounce.Dispose(); } catch { } debounce = null; }
                if (histTimer != null) { try { histTimer.Stop(); histTimer.Dispose(); } catch { } histTimer = null; }
            }
            base.Dispose(disposing);
        }

        /// <summary>退出前调用：把防抖中的排版和待记入的历史立刻落盘（否则 ExitThread 会直接掐掉定时器）。</summary>
        public void FlushPending()
        {
            try { if (debounce != null && debounce.Enabled) { debounce.Stop(); FormatNow(); } } catch { }
            try { if (histTimer != null && histTimer.Enabled) { histTimer.Stop(); CommitHistory(); } } catch { }
        }

        void CommitHistory()
        {
            string s = input.Text;
            if (s.Trim().Length == 0 || !tree.HasRoot) return;
            string saveText = null;
            if (lastHistoryText != null && string.Equals(lastHistorySource, s, StringComparison.Ordinal))
            {
                saveText = lastHistoryText;
            }
            else
            {
                // 兜底：防抖还没跑完或树与输入短暂不同步时，仍然只收能被解析的文本
                string err;
                if (JsonParse.Parse(s, out err) != null) saveText = s;
                else
                {
                    string fixedText, n2;
                    if (JsonText.TryNormalize(s, out fixedText, out n2)
                        && JsonParse.Parse(fixedText, out err) != null) saveText = fixedText;
                }
            }
            if (saveText == null) return;
            if (JsonHistory.Items.Count > 0 && string.Equals(JsonHistory.Items[0].Text, saveText, StringComparison.Ordinal)) return;
            if (JsonHistory.Add(saveText)) SetStatus("✓ 已记入历史", false);
            else if (!string.IsNullOrEmpty(JsonHistory.LastError)) SetStatus(JsonHistory.LastError, true);
            else if (saveText.Length > JsonHistory.MaxItemChars) SetStatus("内容超过 400 KB，未记入 JSON 历史", true);
        }

        void QueueHistory()
        {
            if (histTimer == null)
            {
                histTimer = new Timer();
                histTimer.Interval = 3000;
                histTimer.Tick += delegate { histTimer.Stop(); CommitHistory(); };
            }
            histTimer.Stop();
            histTimer.Start();
        }

        /// <summary>右侧内联编辑完成后，左侧已同步为新的合法 JSON，补记一次历史（防抖已停也要生效）。</summary>
        void QueueInlineEditHistory()
        {
            lastHistorySource = input.Text;
            lastHistoryText = input.Text;
            QueueHistory();
        }

        void ShowHistory()
        {
            HideEditorIfOpen();
            using (HistoryDrop d = new HistoryDrop(input.Text, this))
            {
                App.ShowModalSafe(d, this);
                if (d.Picked != null)
                {
                    SetInputText(d.Picked);
                    lastLen = -1;
                    bool ok = FormatNow();
                    // 历史里可能是旧版本存下的非法内容：格式化失败时保留 FormatNow 给出的错误提示，别盖成“已载入”
                    if (ok) SetStatus("✓ 已从历史载入", false);
                }
            }
        }

        // 压缩：把右侧排版结果压成一行，放到左边并复制到剪贴板（方便整段塞进代码字符串里）
        bool editIsKey; bool editEscapeView;
        Panel editFrame;
        bool syncingInput;

        /// <summary>把编辑框摆到指定矩形，并让 1px 描边跟着走。</summary>
        void PlaceEdit(Rectangle r)
        {
            if (r.Width < Theme.Px(60)) r.Width = Theme.Px(60);
            if (r.Height < rowH0) r.Height = rowH0;

            // 超长值（几千字符一行）算出来的宽度会有几万像素，编辑框会横穿整个窗口、
            // 文字挤在左上角、边框跑到卡片外面。这里统一夹在树的可视区域内。
            if (r.X < 0) r.X = 0;
            if (r.Y < 0) r.Y = 0;
            int maxW = Width - r.X - Theme.Px(10);
            if (maxW < Theme.Px(80)) maxW = Theme.Px(80);
            if (r.Width > maxW) r.Width = maxW;
            int maxH = Height - r.Y - Theme.Px(24);
            if (maxH < rowH0) maxH = rowH0;
            if (r.Height > maxH) r.Height = maxH;
            editFrame.SetBounds(r.X, r.Y, r.Width, r.Height);
            editBox.SetBounds(r.X + 3, r.Y + 3, Math.Max(Theme.Px(30), r.Width - 6), Math.Max(rowH0 - 6, r.Height - 6));
            editFrame.Visible = true;
            editFrame.BringToFront();
            editBox.Visible = true;
            editBox.BringToFront();
        }

        int rowH0 = 22;   // 与 JsonTree 的 rowH 对齐，编辑框高度基准
        IButtonControl savedAccept;
        Button okButton;

        void SuspendAccept()
        {
            Form f = FindForm();
            if (f == null) return;
            savedAccept = f.AcceptButton;
            if (okButton == null)
            {
                okButton = new Button();
                okButton.Size = new Size(1, 1);
                okButton.TabStop = false;
                okButton.Text = "";
                okButton.Click += delegate { CommitEdit(true); };
                Controls.Add(okButton);
            }
            f.AcceptButton = okButton;   // Enter 交给它，避免被窗体原来的默认按钮吃掉
        }

        void RestoreAccept()
        {
            Form f = FindForm();
            if (f == null) return;
            // 原 AcceptButton 可能是 null，也要写回 null；否则隐藏的 okButton 会一直留在窗体上当默认按钮
            f.AcceptButton = savedAccept;
            savedAccept = null;
        }

        void OnKeyActivated(JNode n, Rectangle screenRect)
        {
            if (n == null || n.Key == null) return;
            // 编辑期间不能再让左栏的防抖重排，否则树被换掉、这个编辑框就悬在旧节点上
            if (debounce != null) debounce.Stop();
            editGen = tree.Generation;
            editIsKey = true;
            editNode = n;
            editBox.Multiline = false;
            editBox.MultilineEnter = false;
            string key = Json.Unquote(n.Key);
            Point kp = PointToClient(screenRect.Location);
            PlaceEdit(new Rectangle(kp.X + Theme.Px(2), kp.Y + Theme.Px(1), Math.Max(Theme.Px(90), screenRect.Width - Theme.Px(4)), screenRect.Height - Theme.Px(2)));
            editBox.BackColor = Theme.Card;
            editBox.ForeColor = Theme.Text;
            editBox.Text = key;
            editBox.Visible = true;
            editBox.BringToFront();
            editBox.Focus();
            editBox.SelectAll();
            SuspendAccept();
        }

        void OnValueActivated(JNode n, Rectangle screenRect)
        {
            if (n == null || n.Raw == null) return;
            // 同上：编辑框开着的时候不要让防抖把右树换掉
            if (debounce != null) debounce.Stop();
            editGen = tree.Generation;
            editIsKey = false;
            editNode = n;
            editBox.Multiline = true;
            editBox.WordWrap = true;

            // “保留转义”勾着时，编辑框也按转义原文显示（能看到 \n，不换行）；
            // 取消勾选才按真实换行展开。两边保持一致，避免“树上转义、框里换行”的错位。
            bool escapeView = n.Kind == JNode.Str && chkEscape != null && chkEscape.Checked;
            editEscapeView = escapeView;

            string text = n.Kind == JNode.Str ? Json.Unquote(n.Raw) : n.Raw;
            string shown;
            if (escapeView)
                shown = n.Raw.Length >= 2 ? n.Raw.Substring(1, n.Raw.Length - 2) : n.Raw;
            else
            {
                // 原生 EDIT 只把 CRLF 当换行。直接把孤立 \n 塞进 Text 时看不见换行，
                // 字符却会一直累积，保存后就成了“第一行\n\n\n…第二行”。
                shown = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            // 转义视图下没有真实换行：回车直接提交；真实换行视图才让回车插换行
            editBox.MultilineEnter = n.Kind == JNode.Str && !escapeView;
            Rectangle vr = tree.NodeValueRect(n);
            if (vr.Width <= 0) vr = screenRect;
            Point p = PointToClient(vr.Location);

            int lineCount = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lineCount++;

            int availW = Math.Max(Theme.Px(120), Width - p.X - Theme.Px(10));
            int availH = Math.Max(rowH0, Height - p.Y - Theme.Px(24));
            int ew = Math.Max(Theme.Px(80), Math.Min(vr.Width, availW));

            bool longText = text.Length > 200;
            if (longText)
            {
                // 长值不再原地展开：直接把编辑框铺满右边这张卡片（留 8px 内边距），
                // 既不会横穿窗口，也方便审阅几千字符的串。
                Rectangle tc = RectangleToClient(tree.RectangleToScreen(tree.ClientRectangle));
                editBox.ScrollBars = ScrollBars.Vertical;
                PlaceEdit(new Rectangle(
                    tc.X + Theme.Px(8),
                    tc.Y + Theme.Px(8),
                    Math.Max(Theme.Px(160), tc.Width - Theme.Px(16)),
                    Math.Max(rowH0, tc.Height - Theme.Px(16))));
            }
            else
            {
                // 高度按「实际排版后的行数」算，而不是树里那一行的高度：
                // 值里带 \n 时树只占一行，编辑框若沿用行高就只看得到第一行，像是被截断了。
                int innerW = Math.Max(Theme.Px(40), ew - Theme.Px(8));
                Size need = TextRenderer.MeasureText(shown, editBox.Font, new Size(innerW, 4000),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
                int capH = Math.Min(availH, rowH0 * 10);
                int eh = Math.Max(rowH0, Math.Min(need.Height + Theme.Px(8), capH));
                editBox.ScrollBars = need.Height + Theme.Px(8) > capH ? ScrollBars.Vertical : ScrollBars.None;
                PlaceEdit(new Rectangle(p.X, p.Y, ew, eh));
            }
            editBox.Text = shown;
            editBox.BackColor = Theme.Card;
            editBox.ForeColor = Theme.Text;
            editBox.Visible = true;
            editBox.BringToFront();
            editBox.Focus();
            // 光标放在开头：多行值不要 SelectAll，否则视图会滚到结尾，看起来只剩最后一行
            if (editBox.Multiline && shown.IndexOf('\n') >= 0)
            {
                editBox.SelectionStart = 0;
                editBox.SelectionLength = 0;
                editBox.ScrollToCaret();
                SetStatus("正在编辑多行值：" + lineCount + " 行 / " + text.Length + " 字符 · 回车换行，Ctrl+Enter 保存，Esc 取消", false);
            }
            else if (escapeView)
            {
                editBox.SelectionStart = 0;
                editBox.SelectionLength = 0;
            }
            else editBox.SelectAll();
            SuspendAccept();
        }

        // 单行 TextBox 的 Enter 不会走 KeyDown（会被窗体吞掉），这里统一拦一次
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (editBox != null && editBox.Visible && keyData == Keys.Enter && IsMultilineValue)
            {
                // 多行值里回车=换行。这里自己插，不交给 base：
                // base 会把 Enter 交给窗体的 AcceptButton，结果一按回车就保存。
                if (editBox.Focused)
                {
                    editBox.SelectedText = "\r\n";   // 必须是 CRLF，孤立 \n 在原生 EDIT 里不显示换行
                    editBox.ScrollToCaret();
                    return true;
                }
            }
            if (editBox != null && editBox.Visible && (keyData == Keys.Enter || keyData == Keys.Escape))
            {
                CommitEdit(keyData == Keys.Enter);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>JSON 数字语法（RFC 8259）：-?(0|[1-9]\\d*)(\\.\\d+)?([eE][+-]?\\d+)?</summary>
        static bool IsJsonNumber(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            int i = 0;
            if (s[i] == '-') i++;
            if (i >= s.Length) return false;
            if (s[i] == '0') i++;
            else if (s[i] >= '1' && s[i] <= '9') { while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++; }
            else return false;
            if (i < s.Length && s[i] == '.')
            {
                i++;
                int d = i;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                if (i == d) return false;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                int d = i;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                if (i == d) return false;
            }
            return i == s.Length;
        }

        /// <summary>正在改的是多行字符串值（回车应插入换行）。</summary>
        bool IsMultilineValue
        {
            get
            {
                if (editIsKey || editNode == null) return false;
                if (editNode.Kind != JNode.Str) return false;
                if (editEscapeView) return false;
                return (Control.ModifierKeys & Keys.Control) == 0;
            }
        }

        bool HandleEditKey(IntPtr hwnd, int vk)
        {
            if (editBox == null || !editBox.Visible) return false;
            if (hwnd != editBox.Handle) return false;
            if (vk == 13 && IsMultilineValue) return false;
            if (vk == 13) { CommitEdit(true); return true; }
            if (vk == 27) { CommitEdit(false); return true; }
            return false;
        }

        class EditKeyFilter : IMessageFilter
        {
            readonly JsonPage owner;
            public EditKeyFilter(JsonPage o) { owner = o; }
            public bool PreFilterMessage(ref Message m)
            {
                // 点到编辑框外面就当作「保存并关闭」，不用非得按回车
                if (m.Msg == 0x0201) { owner.HandleOutsideClick(m.HWnd); return false; }
                if (m.Msg == 0x0100) return owner.HandleEditKey(m.HWnd, (int)m.WParam);
                if (m.Msg == 0x0102 && ((int)m.WParam == 13 || (int)m.WParam == 27))
                    return owner.HandleEditKey(m.HWnd, (int)m.WParam);
                return false;
            }
        }

        /// <summary>点在编辑框外面的任何地方（同一页、别的选项卡、工具栏都算）就保存并关闭。</summary>
        public void HandleOutsideClick(IntPtr hwnd)
        {
            if (editBox == null || !editBox.Visible) return;
            if (hwnd == editBox.Handle) return;
            if (editFrame != null && hwnd == editFrame.Handle) return;
            if (okButton != null && hwnd == okButton.Handle) return;
            CommitEdit(true);
        }

        void EditBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(true); return; }
            if (e.KeyCode == Keys.Enter && IsMultilineValue) return;
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(true); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CommitEdit(false); }
        }

        void CommitEdit(bool save)
        {
            if (!editBox.Visible || editNode == null) return;
            JNode n = editNode;
            bool isKey = editIsKey;
            bool escapeView = editEscapeView;
            string raw = editBox.Text;

            if (!save)
            {
                HideEditor();
                return;
            }

            // 编辑期间左栏的防抖可能已经把右树整棵换掉（SetRoot/Clear），
            // 这时 n 已经是脱离文档的旧节点，写回去也不会出现在结果里。
            if (!tree.HasRoot || editGen != tree.Generation)
            {
                HideEditor();
                SetStatus("右侧内容已经变了，这次编辑没有保存，请重新双击要改的字段。", true);
                return;
            }

            if (isKey)
            {
                // 键名是原始文本，不能 Trim：JSON 允许键名带首尾空格（甚至全是空格），
                // 打开编辑后直接回车/点别处保存不能把原来的键悄悄改掉。
                string name = raw;
                if (name.Length == 0) { SetStatus("键名不能为空。", true); return; }
                if (!tree.RenameKey(n, name))
                {
                    SetStatus("✗ " + (tree.LastRenameError == null ? "这个字段不能改名" : tree.LastRenameError), true);
                    return;
                }
                HideEditor();
                lastLen = -1;
                SetInputText(tree.FullText());
                QueueInlineEditHistory();
                SetStatus("✎ 已修改并同步到原始 JSON", false);
                return;
            }

            if (n.Kind == JNode.Str)
            {
                if (escapeView)
                {
                    // 编辑框里是“已转义”的原文：能直接看到 \n。
                    // 用户敲的真实回车在这里转成 \n 转义，拼回引号后再校验一次。
                    string inner = raw.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\\n");
                    raw = "\"" + inner + "\"";
                    string perr;
                    if (JsonParse.Parse(raw, out perr) == null)
                    {
                        SetStatus("✕ 转义写法有误：" + perr, true);
                        return;   // 编辑框先留着，改完再提交
                    }
                }
                else
                {
                    // 编辑框里是 CRLF 显示的实际文本，写回前归一成 \n，再只转义这一次
                    raw = raw.Replace("\r\n", "\n").Replace('\r', '\n');
                    raw = Json.Quote(raw);
                }
            }
            else if (n.Kind == JNode.Num)
            {
                raw = raw.Trim();
                // TryParse 会放过 ".5" / "1." / "+1" / "1e" 这些，写回去左栏就成了非法 JSON，
                // 状态栏却显示“已同步”，下次格式化才报错。这里按 JSON 的数字语法先卡一道。
                if (!IsJsonNumber(raw))
                {
                    SetStatus("✕ 不是合法的 JSON 数字（例：12、-3.5、1e5）", true);
                    return;
                }
                double dv;
                if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out dv)
                    || double.IsNaN(dv) || double.IsInfinity(dv))
                {
                    // NaN / Infinity 能通过 TryParse，但写回 JSON 就变成非法文本，下次格式化整份文档都会报错
                    SetStatus("✕ 这里只能填有限数字（不能是 NaN 或 Infinity）", true);
                    return;
                }
            }
            else if (n.Kind == JNode.Bool)
            {
                string b = raw.Trim().ToLowerInvariant();
                if (b == "true") raw = "true";
                else if (b == "false") raw = "false";
                else { SetStatus("✕ 这里只能填 true 或 false", true); return; }
            }
            else if (n.Kind == JNode.Null) { raw = "null"; }

            HideEditor();
            tree.SetNodeText(n, raw);
            lastLen = -1;
            SetInputText(tree.FullText());   // 右侧改完，左侧同步
            QueueInlineEditHistory();
            SetStatus(tree.KeepEscape ? "✎ 已修改并同步到原始 JSON（右侧按开关显示 \\n 转义）" : "✎ 已修改并同步到原始 JSON（右侧按真实换行显示）", false);
        }

        void HideEditorIfOpen()
        {
            if (editBox != null && editBox.Visible) HideEditor();
        }

        void HideEditor()
        {
            editBox.Visible = false;
            if (editFrame != null) editFrame.Visible = false;
            editNode = null;
            editIsKey = false;
            editEscapeView = false;
            RestoreAccept();
        }

        void ToggleMinify()
        {
            if (tree.IsCompact)
            {
                // 压缩视图下左侧可能已被改成非法/空内容：FormatNow 会清空右树并写入真实错误，
                // 失败时不能再用“已恢复格式化视图”把它覆盖掉；按钮状态由 UpdateFoldIcon 同步。
                tree.ClearCompact();
                if (FormatNow()) SetStatus("已恢复格式化视图", false);
                return;
            }
            MinifyNow();
        }

        /// <summary>如果左侧输入还在 260ms 防抖等待中，先立刻按当前输入刷新右侧树；返回 false 表示格式化失败。</summary>
        bool FlushDebounce()
        {
            if (debounce == null || !debounce.Enabled) return true;
            debounce.Stop();
            return FormatNow();
        }

        void MinifyNow()
        {
            HideEditorIfOpen();
            // 防抖没跑完时右侧还是上一份 JSON：直接拿旧树压缩会把旧内容压出来
            if (!FlushDebounce()) return;
            string src = tree.HasRoot ? tree.FullText() : input.Text;
            if (src.Trim().Length == 0)
            {
                SetStatus("✗ 右侧还没有内容，先把 JSON 粘到左边。", true);
                ShowToast("右侧还没有内容可压缩");
                return;
            }
            if (!tree.HasRoot)
            {
                // 还没解析成树（例如输入是非法 JSON）时，先按格式化同款规则校验，
                // 不能把 TryMinify（只查括号/引号是否配对）当成 JSON 合法性校验。
                string perr;
                if (JsonParse.Parse(src, out perr) == null)
                {
                    string fixedText, n2;
                    if (JsonText.TryNormalize(src, out fixedText, out n2)
                        && JsonParse.Parse(fixedText, out perr) != null) src = fixedText;
                    else
                    {
                        SetStatus("✗ " + perr, true);
                        ShowToast("压缩失败：不是合法 JSON");
                        return;
                    }
                }
            }
            string res, err;
            if (!JsonText.TryMinify(src, out res, out err))
            {
                SetStatus("✗ " + err, true);
                ShowToast("压缩失败：" + err);
                return;
            }

            tree.SetCompact(res);   // 右侧只改显示，不写剪贴板
            UpdateFoldIcon();      // 压缩视图禁用折叠，并按压缩文本重算命中/计数/上下跳转
            SetStatus("✓ 已把右侧压成一行", false);
            ShowToast("已压缩成一行，再点一次可恢复");
        }

        void ShowToast(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            if (App.Instance != null)
            {
                App.Instance.Balloon(msg);
                return;
            }
            // 没有托盘宿主时（例如单页测试）也直接走桌面右下角自绘气泡
            try { NotifyBubble.Show(msg); } catch { }
        }

        void CopyOut()
        {
            HideEditorIfOpen();
            // 防抖没跑完时右侧还是上一份 JSON：先刷新，避免复制到旧内容
            FlushDebounce();
            // 压缩视图下屏幕上是一行，复制也必须是一行，否则“看到的”和“复制的”不是一回事
            string text = tree.IsCompact ? tree.CompactText : (tree.HasRoot ? tree.FullText() : input.Text);
            if (text.Length == 0) { SetStatus("没有可复制的内容。", true); return; }
            string err;
            if (App.CopyGeneratedText(text, out err))
                SetStatus("✓ 已复制 " + text.Length + " 个字符到剪贴板", false);
            else SetStatus("✗ 复制失败：" + err, true);
        }

        void SetStatus(string text, bool bad)
        {
            status.Text = text;
            status.ForeColor = bad ? Theme.Danger : Theme.Dim2;
            if (tips != null) tips.SetToolTip(status, text);
        }

        /// <summary>切到本页时把焦点放到输入框，方便直接 Ctrl+V。</summary>
        public void FocusInput()
        {
            try { input.Focus(); } catch { }
        }

        /// <summary>Ctrl+K：聚焦本页顶部搜索框并全选已有内容，直接输入即可搜索键名和值。</summary>
        public void FocusSearch()
        {
            if (searchBox == null) return;
            try
            {
                searchBox.Box.Focus();
                searchBox.Box.SelectAll();
            }
            catch { }
        }
    }

    /// <summary>自绘的开关：打开时蓝色轨道 + 白圆点，和“复制”等图标按钮一个观感。</summary>
    class EscapeCheck : Control
    {
        public bool Checked = true;
        /// <summary>窄窗口下只画开关、不画文字，避免压住右边的图标按钮。</summary>
        public bool Compact;
        public event EventHandler Changed;

        public EscapeCheck()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.F(8.8f);
            BackColor = Theme.Bg;
            Cursor = Cursors.Hand;
        }

        static GraphicsPath Rounded(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            int sw = Theme.Px(34), sh = Theme.Px(18);
            int top = (Height - sh) / 2;
            Rectangle track = new Rectangle(0, top, sw, sh);
            int rad = sh / 2;
            using (GraphicsPath path = Rounded(track, rad))
            {
                if (Checked)
                {
                    using (SolidBrush b = new SolidBrush(Theme.Accent)) g.FillPath(b, path);
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(60, Theme.Dim2)))
                        g.FillPath(b, path);
                    using (Pen p = new Pen(Theme.Dim2, Theme.Px(1))) g.DrawPath(p, path);
                }
            }
            int kn = sh - Theme.Px(4);
            int kx = Checked ? track.Right - kn - Theme.Px(2) : track.Left + Theme.Px(2);
            using (SolidBrush kb = new SolidBrush(Color.White))
                g.FillEllipse(kb, kx, top + Theme.Px(2), kn, kn);
            if (!Checked)
            {
                using (Pen p = new Pen(Theme.Dim2, Theme.Px(1)))
                    g.DrawEllipse(p, kx, top + Theme.Px(2), kn, kn);
            }
            int tx = sw + Theme.Px(8);
            if (!Compact && Width > tx)
            {
                TextRenderer.DrawText(g, "保留转义", Font, new Rectangle(tx, 0, Width - tx, Height),
                    Checked ? Theme.Accent : Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            Checked = !Checked;
            Invalidate();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }
}

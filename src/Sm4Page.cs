using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>SM4 加解密页：上半块加密、下半块解密，参数各自独立，输入即算。</summary>
    public class Sm4Page : Panel
    {
        class Blk
        {
            public bool Encrypt;
            public bool Ok;                     // 上次计算结果是否成功（决定要不要记进密钥历史）
            public Label Title, LIn, LOut, LKey, LIv, LFmtKey, LFmtData, LFmtMode, LFmtPad, LNote;
            public InputBox In, Out, Key, Iv;
            public PickBox KeyFmt, DataFmt, Mode, Pad;
            public RButton Copy, InClear, KeyClear, IvClear, KeyHist, IvHist;
        }

        Blk enc, dec;
        bool encHistPending, decHistPending;   // 本次防抖期间只有真正算过的那块才刷新密钥/IV 历史
        Timer saveTimer;
        ToolTip tips;
        bool loading;
        Sm4HistoryDrop pop;
        Blk popOwner;
        bool popIv;
        Toast toast;
        Timer copyTimer;
        Blk copyBlock;
        Font monoKey;   // 两块共用一个等宽字体，别每次构造都 new 四个不释放
        Panel content;  // 所有控件都放在这块画布上，画布只上下移动，不做横向滚动
        VScrollBar vs;   // 唯一的滚动条：只有竖的
        WheelFilter wheelFilter;  // 滚轮过滤器持有 this，Dispose 时要摘掉
        int contentH;   // 画布内容高度

        public Sm4Page()
        {
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            // 这个页面永远不需要横向滚动：干脆不用 AutoScroll，自己放一块画布 + 一根竖滚动条。
            // 之前用 AutoScroll + AutoScrollMinSize，WinForms 反复挂横向条，收一次冒一次，没法根治。
            AutoScroll = false;

            tips = new ToolTip();
            tips.InitialDelay = 350;

            monoKey = new Font("Consolas", 10f);

            Sm4History.Load();

            // 画布：只承载控件，本身不滚；滚动由右边那根竖条驱动（整块上下平移）。
            content = new Panel();
            content.BackColor = Theme.Bg;
            Controls.Add(content);

            vs = new VScrollBar();
            vs.Visible = false;
            vs.SmallChange = Theme.Px(40);
            vs.ValueChanged += delegate
            {
                if (content == null || content.IsDisposed) return;
                // 代码可以直接把 Value 设到 Maximum，这里必须再夹一次；
                // 否则画布会被顶到内容底部之外，看起来是一片空白。
                int max = MaxScroll;
                if (vs.Value > max) { vs.Value = max; return; }
                if (vs.Value < 0) { vs.Value = 0; return; }
                content.Top = -vs.Value;
            };
            Controls.Add(vs);
            vs.BringToFront();

            enc = BuildBlock(true, "加密");
            dec = BuildBlock(false, "解密");

            saveTimer = new Timer();
            saveTimer.Interval = 1500;
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveNow(); };

            toast = new Toast();
            Controls.Add(toast);

            copyTimer = new Timer();
            copyTimer.Interval = 1200;
            copyTimer.Tick += delegate
            {
                copyTimer.Stop();
                if (copyBlock != null) copyBlock.Copy.Text = "复制";
                copyBlock = null;
            };

            // 看门狗已经不需要了：AutoScroll 关掉之后，这个页面根本不会出现横向滚动条。
            Resize += delegate { LayoutPage(); };
            HandleCreated += delegate
            {
                LayoutPage();
                LoadPage();
                // 自己放的那根竖滚动条也吃主题，不然深色页面右边会挂一条白条
                if (vs != null) Theme.DarkScroll(vs);
            };
            wheelFilter = new WheelFilter(this);
            Application.AddMessageFilter(wheelFilter);

            // 点页面空白处能把焦点从输入框里拿走（滚轮、快捷键才不会被框吃掉）
            SetStyle(ControlStyles.Selectable, true);
            TabStop = false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            // 点空白处：把焦点从输入框里收回来（先落到窗体，再尝试落到页面本身）
            Form f = FindForm();
            if (f != null) f.ActiveControl = null;
            Focus();
        }

        // ── 构建 ──────────────────────────────────────────────────
        Blk BuildBlock(bool encrypt, string title)
        {
            Blk u = new Blk();
            u.Encrypt = encrypt;

            u.Title = MkLabel(title, 11f, Theme.Text, true);
            content.Controls.Add(u.Title);

            u.LIn = MkLabel(encrypt ? "加密内容" : "解密内容", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LIn);

            u.LOut = MkLabel(encrypt ? "加密结果" : "解密结果", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LOut);

            u.LKey = MkLabel("密钥", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LKey);

            // 标签只写 "IV"，「CBC 必填」这种提示交给框内的 Placeholder，
            // 两边都写会挤成「IV（」换行，看着像标签坏了。
            u.LIv = MkLabel("IV", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LIv);

            u.In = new InputBox(true);
            u.In.Flat = true;
            u.In.SquareInner = true;
            u.In.Padding = new Padding(Theme.Px(10), Theme.Px(8), Theme.Px(8), Theme.Px(8));
            u.In.Placeholder = encrypt ? "把要加密的文本粘贴到这里…" : "把密文粘贴到这里（Base64 或 Hex）";
            u.In.Box.Font = Theme.F(10f);
            u.In.Box.WordWrap = true;
            u.In.AutoScrollBar = true;
            u.In.Box.TextChanged += delegate { Touch(u); };
            UniformBox(u.In, true);
            content.Controls.Add(u.In);

            u.Key = new InputBox(false);
            u.Key.SquareInner = true;
            u.Key.Padding = new Padding(Theme.Px(12), Theme.Px(9), Theme.Px(40), Theme.Px(9));
            u.Key.Placeholder = "16 字节密钥";
            u.Key.Box.Font = monoKey;
            u.Key.Box.TextChanged += delegate { Touch(u); };
            UniformBox(u.Key, false);
            content.Controls.Add(u.Key);

            u.Iv = new InputBox(false);
            u.Iv.SquareInner = true;
            u.Iv.Padding = new Padding(Theme.Px(12), Theme.Px(9), Theme.Px(40), Theme.Px(9));
            u.Iv.Placeholder = "IV（CBC 必填）";
            u.Iv.Box.Font = monoKey;
            u.Iv.Box.TextChanged += delegate { Touch(u); };
            UniformBox(u.Iv, false);
            content.Controls.Add(u.Iv);

            u.Out = new InputBox(true);
            u.Out.Flat = true;
            u.Out.SquareInner = true;
            u.Out.Padding = new Padding(Theme.Px(10), Theme.Px(8), Theme.Px(8), Theme.Px(8));
            u.Out.Placeholder = encrypt ? "密文会显示在这里" : "明文会显示在这里";
            u.Out.Box.Font = Theme.F(10f);
            u.Out.Box.WordWrap = true;
            u.Out.AutoScrollBar = true;
            u.Out.Box.ReadOnly = true;
            UniformBox(u.Out, true);
            content.Controls.Add(u.Out);

            // 框里没得滚时，滚轮交给整页
            u.In.Box.WheelScroll = ScrollBy;
            u.Out.Box.WheelScroll = ScrollBy;
            u.Key.Box.WheelScroll = ScrollBy;
            u.Iv.Box.WheelScroll = ScrollBy;

            // 输入内容框外右上角的垃圾桶：只清空当前块输入，结果会随 TextChanged 自动清空
            u.InClear = MkIcon("trash", encrypt ? "清空加密内容" : "清空解密内容", delegate { u.In.Box.Text = ""; u.In.FocusBox(); });
            content.Controls.Add(u.InClear);

            // 密钥 / IV 框内的两个小图标：清空（靠左）、历史（最右）
            u.KeyClear = MkIcon("Clear", "清空密钥", delegate { u.Key.Box.Text = ""; u.Key.FocusBox(); });
            u.Key.Controls.Add(u.KeyClear);
            u.KeyHist = MkIcon("history", "最近用过的密钥", delegate { ShowHistory(u, false); });
            content.Controls.Add(u.KeyHist);

            u.IvClear = MkIcon("Clear", "清空 IV", delegate { u.Iv.Box.Text = ""; u.Iv.FocusBox(); });
            u.Iv.Controls.Add(u.IvClear);
            u.IvHist = MkIcon("history", "最近用过的 IV", delegate { ShowHistory(u, true); });
            content.Controls.Add(u.IvHist);

            // 右列四个下拉
            u.LFmtKey = MkLabel("密钥 / IV 数据格式", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LFmtKey);
            u.KeyFmt = new PickBox();
            u.KeyFmt.Items.Add("UTF-8");
            u.KeyFmt.Items.Add("Hex");
            u.KeyFmt.Items.Add("Base64");
            u.KeyFmt.SelectedIndex = 0;
            u.KeyFmt.SelectedIndexChanged += delegate { Touch(u); };
            content.Controls.Add(u.KeyFmt);

            u.LFmtData = MkLabel(encrypt ? "加密结果数据格式" : "解密内容数据格式", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LFmtData);
            u.DataFmt = new PickBox();
            u.DataFmt.Items.Add("Base64");
            u.DataFmt.Items.Add("Hex");
            u.DataFmt.SelectedIndex = 0;
            u.DataFmt.SelectedIndexChanged += delegate { Touch(u); };
            content.Controls.Add(u.DataFmt);

            u.LFmtMode = MkLabel(encrypt ? "加密模式" : "解密模式", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LFmtMode);
            u.Mode = new PickBox();
            u.Mode.Items.Add("ECB");
            u.Mode.Items.Add("CBC");
            u.Mode.SelectedIndex = 0;
            u.Mode.SelectedIndexChanged += delegate { Touch(u); };
            content.Controls.Add(u.Mode);

            u.LFmtPad = MkLabel("填充模式", 8.8f, Theme.Dim2, false);
            content.Controls.Add(u.LFmtPad);
            u.Pad = new PickBox();
            u.Pad.Items.Add("Pkcs7");
            u.Pad.Items.Add("Pkcs5");
            u.Pad.Items.Add("None");
            u.Pad.SelectedIndex = 0;
            u.Pad.SelectedIndexChanged += delegate { Touch(u); };
            content.Controls.Add(u.Pad);

            u.LNote = MkLabel("", 8.2f, Theme.Dim2, false);
            u.LNote.Visible = false;
            content.Controls.Add(u.LNote);

            u.Copy = new RButton();
            u.Copy.Text = "复制";
            u.Copy.Icon = "copy";
            u.Copy.IconLeftOfText = true;
            u.Copy.IconScale = 0.46f;
            u.Copy.Kind = BtnKind.Subtle;
            u.Copy.Borderless = true;
            u.Copy.Font = Theme.F(9.2f);
            u.Copy.Click += delegate
            {
                string txt = u.Out.Box.Text;
                if (txt.Length == 0)
                {
                    ShowCopied(u, "还没有可复制的内容", false);
                    return;
                }
                if (!u.Ok)
                {
                    // 只认显式失败状态：合法明文 / 密文本身就可能以“⚠”开头，不能拿结果首字符判错
                    ShowCopied(u, "当前是错误提示，没有可复制的结果", false);
                    return;
                }
                string err;
                if (!App.CopyGeneratedText(txt, out err))
                {
                    ShowCopied(u, "复制失败，剪贴板被别的程序占着", false);
                    return;
                }
                // 崩溃反馈里的操作链：解密 → 复制 → 粘到 JSON 页。留一行，便于把日志和崩溃对上
                Log.W("sm4 copy len=" + txt.Length + " mode=" + (encrypt ? "enc" : "dec"));
                ShowCopied(u, "✓ 已复制 " + txt.Length + " 个字符", true);
                if (Achievements.I != null) Achievements.I.Bump("sm4", txt);
                if (copyBlock != null && copyBlock != u) copyBlock.Copy.Text = "复制";
                copyBlock = u;
                u.Copy.Text = "已复制";
                copyTimer.Stop();
                copyTimer.Start();
            };
            content.Controls.Add(u.Copy);
            tips.SetToolTip(u.Copy, encrypt ? "复制密文" : "复制明文");

            return u;
        }

        // 让内层文本框和外面容器的底色始终一致（不然圆角/只读状态下会露出一块白底）
        void UniformBox(InputBox b, bool onCard)
        {
            // KeepBackColor 打开时 Theme.Restyle 会把底色刷成 Card；关掉则刷成 Field。
            b.Box.KeepBackColor = onCard;
            PaintUniform(b, onCard);
            // 注意：这里不能在构建时把颜色存成局部变量——切主题后聚焦会刷回旧色（深色下变白）
            b.Box.GotFocus += delegate { PaintUniform(b, onCard); };
            b.Box.LostFocus += delegate { PaintUniform(b, onCard); };
        }

        static void PaintUniform(InputBox b, bool onCard)
        {
            if (b == null || b.Box == null) return;
            b.Box.BackColor = onCard ? Theme.Card : Theme.Field;
        }

        RButton MkIcon(string icon, string tip, EventHandler onClick)
        {
            RButton b = new RButton();
            b.Icon = icon;
            b.IconScale = 0.5f;
            b.Kind = BtnKind.Subtle;
            b.Borderless = true;
            b.Radius = 6;
            b.TabStop = false;
            b.Click += onClick;
            tips.SetToolTip(b, tip);
            return b;
        }

        Label MkLabel(string text, float size, Color c, bool bold)
        {
            Label l = new PassLabel();
            l.Text = text;
            l.Font = bold ? Theme.F(size, FontStyle.Bold) : Theme.F(size);
            l.ForeColor = c;
            l.BackColor = Color.Transparent;
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        // ── 排版（整页可滚动，块高固定）───────────────────────────
        int BlockHeight()
        {
            return Theme.Px(22)                          // 标题
                 + Theme.Px(14) + Theme.Px(3)            // 「加密内容」标签
                 + Theme.Px(140)                         // 内容框
                 + Theme.Px(12)
                 + Theme.Px(38)                           // 密钥 / IV 行
                 + Theme.Px(14)
                 + Theme.Px(14) + Theme.Px(3)             // 「加密结果」标签
                 + Theme.Px(136)                          // 结果框（用户反馈：96 太矮，看长密文要滚半天）
                 + Theme.Px(10)
                 + Theme.Px(28)                           // 复制按钮
                 + Theme.Px(40);                          // 底部留白：容纳复制按钮下方 30px 的「已复制」气泡，解密块末尾不再被页面底边裁掉
        }

        void LayoutPage()
        {
            // 竖向滚动条出现/消失会改变 ClientSize.Width。按旧宽度排完版再冒出一条滚动条，
            // 子控件右边缘就会越过客户区，WinForms 于是再挤一条横向滚动条出来（而且不自己收）。
            // 这里最多重排三轮，直到宽度稳定为止。
            for (int guard = 0; guard < 3; guard++)
            {
                int before = ClientSize.Width;
                LayoutOnce();
                if (ClientSize.Width == before) return;
            }
            LayoutOnce();
        }

        void LayoutOnce()
        {
            int pad = Theme.Px(16), gap = Theme.Px(14);
            int bh = BlockHeight();
            contentH = pad * 2 + bh * 2 + gap;
            int pageW = ClientSize.Width;
            int pageH = ClientSize.Height;
            // 还没被放进容器时宽度接近 0，跳过，免得把版面按负数算。
            if (pageW < Theme.Px(320)) return;

            // 只做竖向滚动：先把竖条要占的宽度扣掉，再按剩下的宽度排版，
            // 这样无论窗口多大、内容多长，都不可能出现横向滚动条。
            bool needV = contentH > pageH;
            int vw = needV ? SystemInformation.VerticalScrollBarWidth : 0;
            int w = Math.Max(Theme.Px(260), pageW - vw);

            vs.Visible = needV;
            if (needV) vs.SetBounds(pageW - vw, 0, vw, pageH);

            content.SetBounds(0, -vs.Value, w, Math.Max(contentH, pageH));

            // 固定上下排列：加密在上、解密在下。
            int cw = w - pad * 2;
            LayoutBlock(enc, pad, pad, cw, bh);
            LayoutBlock(dec, pad, pad + bh + gap, cw, bh);

            vs.Minimum = 0;
            vs.Maximum = Math.Max(0, contentH - 1);
            vs.LargeChange = Math.Max(1, pageH);
            if (vs.SmallChange <= 0) vs.SmallChange = Theme.Px(40);
            int max = Math.Max(0, contentH - pageH);
            if (vs.Value > max) vs.Value = max;
            if (vs.Value < 0) vs.Value = 0;
            content.Top = -vs.Value;
        }

        /// <summary>当前还能往下滚多少像素。</summary>
        int MaxScroll { get { return Math.Max(0, contentH - ClientSize.Height); } }

        /// <summary>滚轮 / 滚动条都走这里：只改竖向偏移。</summary>
        void ScrollBy(int delta)
        {
            if (vs == null || content == null) return;
            int max = MaxScroll;
            int v = vs.Value - delta;
            if (v < 0) v = 0;
            if (v > max) v = max;
            if (vs.Value != v) vs.Value = v;
            content.Top = -v;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollBy(e.Delta);
        }

        /// <summary>
        /// 页面里大部分区域不是 TextBox（标题、标签、空白），滚轮消息不会冒泡到页面。
        /// 这里用消息过滤器兜住：鼠标在 SM4 页范围内就把滚轮转成竖向滚动。
        /// </summary>
        class WheelFilter : IMessageFilter
        {
            readonly Sm4Page p;
            public WheelFilter(Sm4Page p) { this.p = p; }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != 0x020A) return false;   // WM_MOUSEWHEEL
                if (p == null || p.IsDisposed || !p.IsHandleCreated) return false;
                IntPtr h = Win.WindowUnderCursor();
                Control c = h == IntPtr.Zero ? null : Control.FromHandle(h);
                bool mine = false;
                while (c != null) { if (c == p) { mine = true; break; } c = c.Parent; }
                if (!mine) return false;
                // 文本框自己能滚就让它自己滚；滚不动时 HintBox 的 WheelScroll 会回调页面。
                // 下拉框 / 滚动条有自己的滚轮语义（改选项、拖滑块），别抢。
                if (c is TextBoxBase || c is ComboBox || c is ScrollBar) return false;
                int delta = (short)((long)m.WParam >> 16);
                p.ScrollBy(delta);
                return true;
            }
        }

        void LayoutBlock(Blk u, int x, int y, int w, int bh)
        {
            int titleH = Theme.Px(22);
            int labelH = Theme.Px(14);
            int gapL = Theme.Px(3);
            int inH = Theme.Px(140);
            int rowH = Theme.Px(38);
            int outH = Theme.Px(136);
            int btnH = Theme.Px(28);
            int iconW = Theme.Px(22);

            // 左栏加宽（内容 / 结果框都很长），右列下拉相应变窄
            int leftW = w * 66 / 100;
            int rightX = x + leftW + Theme.Px(18);
            int rightW = x + w - rightX;

            u.Title.SetBounds(x, y, w, titleH);

            int y1 = y + titleH;
            u.LIn.SetBounds(x, y1, Theme.Px(200), labelH);
            int inTop = y1 + labelH + gapL;
            u.In.SetBounds(x, inTop, leftW, inH);
            // 垃圾桶放在输入框上方标签行的最右侧（框外），与输入框右缘对齐
            int clearSize = Theme.Px(22);
            u.InClear.SetBounds(x + leftW - clearSize, inTop - clearSize - Theme.Px(2), clearSize, clearSize);
            u.InClear.BringToFront();

            // 密钥 / IV 一行：清空图标压在框内右侧，历史图标在框外
            int kvY = inTop + inH + Theme.Px(12);
            int keyLabW = Theme.Px(36), ivLabW = Theme.Px(24);
            int gapA = Theme.Px(4), gapB = Theme.Px(12);
            int fixedW = keyLabW + gapA + iconW + gapB + ivLabW + gapA + iconW;
            int boxW = leftW - fixedW;
            if (boxW < Theme.Px(120)) boxW = Theme.Px(120);
            int keyW = boxW * 55 / 100;
            int ivW = boxW - keyW;

            u.LKey.SetBounds(x, kvY, keyLabW, rowH);
            u.Key.SetBounds(x + keyLabW, kvY, keyW, rowH);
            PlaceInBox(u.KeyClear, u.Key, Theme.Px(28));
            int hist1 = x + keyLabW + keyW + gapA;
            u.KeyHist.SetBounds(hist1, kvY + (rowH - iconW) / 2, iconW, iconW);

            int ivX = hist1 + iconW + gapB;
            u.LIv.SetBounds(ivX, kvY, ivLabW, rowH);
            u.Iv.SetBounds(ivX + ivLabW, kvY, ivW, rowH);
            PlaceInBox(u.IvClear, u.Iv, Theme.Px(28));
            int hist2 = ivX + ivLabW + ivW + gapA;
            u.IvHist.SetBounds(hist2, kvY + (rowH - iconW) / 2, iconW, iconW);

            // 结果：横跨整块，复制按钮在这块的正中
            int outLy = kvY + rowH + Theme.Px(14);
            u.LOut.SetBounds(x, outLy, Theme.Px(200), labelH);
            int outTop = outLy + labelH + gapL;
            u.Out.SetBounds(x, outTop, w, outH);
            int btnW = Theme.Px(92);
            u.Copy.SetBounds(x + (w - btnW) / 2, outTop + outH + Theme.Px(10), btnW, btnH);

            // 右列：标签在上、下拉在下，四条竖排
            int rboxH = Theme.Px(34);
            int rstep = labelH + gapL + rboxH + Theme.Px(10);
            int ry = y + titleH;
            PlaceCol(u.LFmtKey, u.KeyFmt, rightX, ry, rightW, labelH, rboxH, gapL); ry += rstep;
            PlaceCol(u.LFmtData, u.DataFmt, rightX, ry, rightW, labelH, rboxH, gapL); ry += rstep;
            PlaceCol(u.LFmtMode, u.Mode, rightX, ry, rightW, labelH, rboxH, gapL); ry += rstep;
            PlaceCol(u.LFmtPad, u.Pad, rightX, ry, rightW, labelH, rboxH, gapL); ry += rstep;

            // 提示文字放在四个下拉下面（以前和「结果」标签对齐，缩短内容框后会压到
            // 第四个下拉上；并排时右列只有 160px 宽，长句也放不下，所以文案改短）
            u.LNote.SetBounds(rightX, ry, rightW, labelH * 2);
        }
        void PlaceInBox(Control b, Control box, int fromRight)
        {
            int size = Theme.Px(22);
            b.SetBounds(box.Width - fromRight, (box.Height - size) / 2, size, size);
            b.BringToFront();
        }

        static void PlaceCol(Label lab, Control box, int x, int y, int w, int labelH, int boxH, int gap)
        {
            lab.SetBounds(x, y, w, labelH);
            box.SetBounds(x, y + labelH + gap, w, boxH);
        }

        // ── 计算 ──────────────────────────────────────────────────
        void Touch(Blk u)
        {
            if (loading) return;
            // 纯 C# 的 SM4 对 MB 级内容要几百毫秒，每敲一个键都全量重算会把界面卡住。
            // 这里只看输入长度：以前还要求“结果不是 ⚠”，于是第一次超限给出警告后，
            // 再敲一个字条件就短路了，照旧全量计算，保护形同虚设。
            if (u.In.Box.Text.Length > 100000)
            {
                u.Ok = false;   // 否则复制按钮仍以为上一次的结果还在，会把警告文案复制走
                SetHistPending(u, false);
                // 超限只是停止自动计算，模式/填充/清空按钮这些状态仍要跟着参数变化，
                // 否则在 ECB 下贴入超长内容后再切 CBC，IV 框还会保持只读，根本没法填 IV。
                SyncModeUi(u);
                SetOut(u, "⚠ 内容超过 10 万字符，已停止自动计算（避免界面卡死），建议分段处理。");
                saveTimer.Stop();
                saveTimer.Start();
                return;
            }
            Compute(u);
            SetHistPending(u, u.Ok);
            saveTimer.Stop();
            saveTimer.Start();
        }

        void SetHistPending(Blk u, bool pending)
        {
            if (object.ReferenceEquals(u, enc)) encHistPending = pending;
            else if (object.ReferenceEquals(u, dec)) decHistPending = pending;
        }

        void SyncModeUi(Blk u)
        {
            bool cbc = u.Mode.SelectedIndex == 1;
            int padMode = u.Pad.SelectedIndex;
            // 先定底色再切只读：反过来的话原生 Edit 会用系统白底
            u.Iv.Box.BackColor = Theme.Field;
            u.Iv.Box.ForeColor = cbc ? Theme.Text : Theme.Dim2;
            u.Iv.Box.ReadOnly = !cbc;
            u.IvClear.Visible = cbc && u.Iv.Box.TextLength > 0;
            u.KeyClear.Visible = u.Key.Box.TextLength > 0;

            if (padMode == 2)
            {
                u.LNote.Text = "不填充：长度必须是 16 的倍数";
                u.LNote.Visible = true;
            }
            else u.LNote.Visible = false;
        }

        void SetOut(Blk u, string s)
        {
            // 成败由 Compute/Touch 显式写入 u.Ok；合法明文可能以“⚠”开头，不能按文本首字符判断
            if (u.Out.Box.Text != s) u.Out.Box.Text = s;
        }

        void Compute(Blk u)
        {
            SyncModeUi(u);
            bool cbc = u.Mode.SelectedIndex == 1;
            int padMode = u.Pad.SelectedIndex;
            int pad = padMode == 2 ? Sm4.PadNone : (padMode == 1 ? Sm4.PadPkcs5 : Sm4.PadPkcs7);
            int dataFmt = u.DataFmt.SelectedIndex;
            int keyFmt = u.KeyFmt.SelectedIndex;

            string src = u.In.Box.Text;
            if (src.Length == 0) { u.Ok = false; SetOut(u, ""); return; }
            try
            {
                byte[] key = Sm4Fmt.Key(u.Key.Box.Text, keyFmt, "密钥");
                byte[] iv = null;
                if (cbc) iv = Sm4Fmt.Key(u.Iv.Box.Text, keyFmt, "IV（CBC 必填）");
                if (u.Encrypt)
                {
                    byte[] ct = Sm4.Encrypt(Encoding.UTF8.GetBytes(src), key, iv, cbc, pad);
                    SetOut(u, dataFmt == 1 ? Sm4Fmt.Hex(ct) : Convert.ToBase64String(ct));
                }
                else
                {
                    byte[] ct = dataFmt == 1 ? Sm4Fmt.FromHex(src) : Sm4Fmt.FromBase64(src);
                    SetOut(u, Sm4Fmt.ToText(Sm4.Decrypt(ct, key, iv, cbc, pad)));
                }
                u.Ok = true;
            }
            catch (Exception ex)
            {
                u.Ok = false;
                SetOut(u, "⚠ " + ex.Message);
            }
        }

        // 复制后的浮层提示：贴在复制按钮下沿居中，1.5 秒自己消失
        void ShowCopied(Blk u, string msg, bool ok)
        {
            if (toast == null) return;
            // u.Copy 的坐标相对 content，而 Toast 是 Sm4Page 的直接子控件：页面滚动后
            // content.Top 为负，必须加回来，否则提示会整体下移一行滚动距离。
            Point center = new Point(content.Left + u.Copy.Left + u.Copy.Width / 2, 0);
            toast.Popup(msg, center, content.Top + u.Copy.Bottom + Theme.Px(6), 1500, ok ? Theme.Accent : Theme.Danger);
        }

        // 非模态弹出：点别处自动收起，没有历史也不会把主窗卡住
        void ShowHistory(Blk u, bool iv)
        {
            if (pop != null && !pop.IsDisposed && pop.Visible)
            {
                bool same = popOwner == u && popIv == iv;
                Sm4HistoryDrop old = pop;
                pop = null;
                popOwner = null;
                if (!same) old.FocusBack = false;   // 切到另一块的历史：别让旧弹层的延迟焦点还原把新弹层顶掉
                try { old.Close(); } catch { }
                if (same) return;   // 再点同一块的历史 = 收起；点另一块的历史则直接打开那一块
            }
            pop = null;
            popOwner = null;
            string cur = iv ? u.Iv.Box.Text : u.Key.Box.Text;
            Sm4HistoryDrop d = new Sm4HistoryDrop(iv, cur);
            RButton anchor = iv ? u.IvHist : u.KeyHist;
            d.AnchorScreenRect = anchor.RectangleToScreen(anchor.ClientRectangle);
            Rectangle box = iv ? u.Iv.Bounds : u.Key.Bounds;
            // box 是 content 内坐标，先补上 content 当前偏移，再换算成屏幕坐标；
            // 否则页面滚动后下拉会跟着向下偏 vs.Value 像素，贴底翻转判断也会出错。
            Point below = PointToScreen(new Point(content.Left + box.Left, content.Top + box.Bottom + Theme.Px(2)));
            Point p = below;
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            if (p.Y + d.Height > wa.Bottom)
                p.Y = PointToScreen(new Point(content.Left + box.Left, content.Top + box.Top)).Y - d.Height - Theme.Px(2);
            if (p.X + d.Width > wa.Right) p.X = wa.Right - d.Width;
            if (p.X < wa.Left) p.X = wa.Left;
            if (p.Y < wa.Top) p.Y = wa.Top;
            d.Location = p;
            pop = d;
            popOwner = u;
            popIv = iv;
            d.Done += delegate
            {
                if (d.Picked != null)
                {
                    if (iv) u.Iv.Box.Text = d.Picked; else u.Key.Box.Text = d.Picked;
                    (iv ? u.Iv : u.Key).Box.SelectionStart = (iv ? u.Iv : u.Key).Box.TextLength;
                    (iv ? u.Iv : u.Key).Box.SelectionLength = 0;
                    Touch(u);
                }
                if (pop == d) { pop = null; popOwner = null; }
            };
            Form owner = FindForm();
            App.ShowPopupSafe(d, owner);
        }

        // ── 记住上次用的参数 ──────────────────────────────────────
        void LoadPage()
        {
            if (App.Instance == null || App.Instance.Store == null) return;
            Store st = App.Instance.Store;
            loading = true;
            ApplyTo(enc, st);
            ApplyTo2(dec, st);
            loading = false;
            Compute(enc);
            Compute(dec);
        }

        void ApplyTo(Blk u, Store st)
        {
            u.Key.Box.Text = st.Sm4Key;
            u.Iv.Box.Text = st.Sm4Iv;
            u.KeyFmt.SelectedIndex = Clamp(st.Sm4KeyFmt, 0, 2);
            u.DataFmt.SelectedIndex = Clamp(st.Sm4DataFmt, 0, 1);
            u.Mode.SelectedIndex = Clamp(st.Sm4Mode, 0, 1);
            u.Pad.SelectedIndex = Clamp(st.Sm4Pad, 0, 2);
        }

        // 解密块用另一组字段，两块互不影响
        void ApplyTo2(Blk u, Store st)
        {
            u.Key.Box.Text = st.Sm4Key2;
            u.Iv.Box.Text = st.Sm4Iv2;
            u.KeyFmt.SelectedIndex = Clamp(st.Sm4KeyFmt2, 0, 2);
            u.DataFmt.SelectedIndex = Clamp(st.Sm4DataFmt2, 0, 1);
            u.Mode.SelectedIndex = Clamp(st.Sm4Mode2, 0, 1);
            u.Pad.SelectedIndex = Clamp(st.Sm4Pad2, 0, 2);
        }

        static int Clamp(int v, int lo, int hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }

        /// <summary>退出前调用：把 1.5 秒防抖里的参数立刻写盘。</summary>
        public void FlushPending()
        {
            try { if (saveTimer != null && saveTimer.Enabled) { saveTimer.Stop(); SaveNow(); } } catch { }
        }

        void SaveNow()
        {
            if (App.Instance == null || App.Instance.Store == null) return;
            Store st = App.Instance.Store;
            // 两块各存各的：只存“最后编辑”的那块会让另一块丢参数
            st.Sm4Key = enc.Key.Box.Text;
            st.Sm4Iv = enc.Iv.Box.Text;
            st.Sm4Mode = enc.Mode.SelectedIndex;
            st.Sm4Pad = enc.Pad.SelectedIndex;
            st.Sm4KeyFmt = enc.KeyFmt.SelectedIndex;
            st.Sm4DataFmt = enc.DataFmt.SelectedIndex;
            st.Sm4Key2 = dec.Key.Box.Text;
            st.Sm4Iv2 = dec.Iv.Box.Text;
            st.Sm4Mode2 = dec.Mode.SelectedIndex;
            st.Sm4Pad2 = dec.Pad.SelectedIndex;
            st.Sm4KeyFmt2 = dec.KeyFmt.SelectedIndex;
            st.Sm4DataFmt2 = dec.DataFmt.SelectedIndex;
            st.Save();

            // 算成功了才把密钥 / IV 记进历史，免得半截输入污染列表。
            // 只记录本次防抖期间真正被编辑并计算成功的那一块：两块各自判断，
            // 否则改加密块时会把没动过的解密密钥/IV 也刷新时间并顶到历史最前面。
            bool recordEnc = encHistPending, recordDec = decHistPending;
            encHistPending = false;
            decHistPending = false;
            if (recordEnc && enc.Ok)
            {
                Sm4History.Add(false, enc.Key.Box.Text);
                // ECB 不使用 IV 框内容，不能把框里残留/占位的文本记成“用过的 IV”
                if (enc.Mode.SelectedIndex == 1) Sm4History.Add(true, enc.Iv.Box.Text);
            }
            if (recordDec && dec.Ok)
            {
                Sm4History.Add(false, dec.Key.Box.Text);
                if (dec.Mode.SelectedIndex == 1) Sm4History.Add(true, dec.Iv.Box.Text);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            // 页面只创建一次，但字体 / 计时器 / ToolTip 仍是进程级 GDI 资源，退出时要还回去
            if (monoKey != null) { monoKey.Dispose(); monoKey = null; }
            if (tips != null) { tips.Dispose(); tips = null; }
            if (saveTimer != null) { saveTimer.Dispose(); saveTimer = null; }
            if (copyTimer != null) { copyTimer.Dispose(); copyTimer = null; }
            if (vs != null) { vs.Dispose(); vs = null; }
            // 消息过滤器持有 this，页面销毁时必须摘掉，否则滚轮消息还会打进来
            if (wheelFilter != null) { Application.RemoveMessageFilter(wheelFilter); wheelFilter = null; }
        }
    }
}

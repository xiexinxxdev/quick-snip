using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>「关于软件 / 帮助」信息窗：左侧选项卡切换「文本快贴 / 超级剪切板 / 网址快贴 / JSON 格式化 / SM4 加解密」，第六项「关于」为成就、帮助为备份与恢复。</summary>
    public class InfoForm : Form
    {
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        RichTextBox body;
        RButton tab1, tab2, tab3, tab4, tabAch, tabSites;
        string[] texts;
        Font fBody, fTitle, fHead, fSub;

        public InfoForm(string caption, string heading, string[] sections)
            : this(caption, heading, sections, false)
        {
        }

        public InfoForm(string caption, string heading, string[] sections, bool showGroup)
            : this(caption, heading, sections, showGroup, "成就", "trophy")
        {
        }

        public InfoForm(string caption, string heading, string[] sections, bool showGroup, string sixthTitle, string sixthIcon)
        {
            texts = sections ?? new string[] { "", "", "", "", "", "" };

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            BackColor = Theme.Bg;
            ClientSize = new Size(Theme.Px(700), Theme.Px(520));
            Font = Theme.F(9.5f);
            KeyPreview = true;
            try { Icon = App.AppIcon; } catch { }

            PassLabel cap = new PassLabel();
            cap.Text = caption;
            cap.ForeColor = Theme.Text;
            cap.BackColor = Color.Transparent;
            cap.Font = Theme.F(12f, FontStyle.Bold);
            cap.SetBounds(Theme.Px(26), Theme.Px(20), Theme.Px(420), Theme.Px(30));
            Controls.Add(cap);

            RButton close = new RButton();
            close.Icon = "Clear";
            close.IconScale = 0.45f;
            close.Kind = BtnKind.Subtle;
            close.Borderless = true;
            close.SetBounds(Theme.Px(700) - Theme.Px(48), Theme.Px(18), Theme.Px(28), Theme.Px(28));
            close.Click += delegate { Close(); };
            Controls.Add(close);

            PassLabel sub = new PassLabel();
            sub.Text = heading;
            sub.ForeColor = Theme.Dim;
            sub.BackColor = Color.Transparent;
            sub.Font = Theme.F(9f);
            sub.SetBounds(Theme.Px(28), Theme.Px(54), Theme.Px(600), Theme.Px(22));
            Controls.Add(sub);

            tab1 = new RButton();
            tab1.Text = "文本快贴";
            tab1.Icon = "file-txt";
            tab1.IconLeftOfText = true; tab1.IconScale = 0.5f; tab1.Font = Theme.F(9.2f); tab1.LeftAlign = true;
            tab1.Kind = BtnKind.Pill;
            tab1.SetBounds(Theme.Px(24), Theme.Px(100), Theme.Px(126), Theme.Px(40));
            tab1.Click += delegate { SetSection(0); };
            Controls.Add(tab1);

            tab2 = new RButton();
            tab2.Text = "超级剪切板";
            tab2.Icon = "notepad";
            tab2.IconLeftOfText = true; tab2.IconScale = 0.5f; tab2.Font = Theme.F(9.2f); tab2.LeftAlign = true;
            tab2.Kind = BtnKind.Subtle;
            tab2.SetBounds(Theme.Px(24), Theme.Px(144), Theme.Px(126), Theme.Px(40));
            tab2.Click += delegate { SetSection(1); };
            Controls.Add(tab2);

            tabSites = new RButton();
            tabSites.Text = "网址快贴";
            tabSites.Icon = "globe";
            tabSites.IconLeftOfText = true; tabSites.IconScale = 0.5f; tabSites.Font = Theme.F(9.2f); tabSites.LeftAlign = true;
            tabSites.Kind = BtnKind.Subtle;
            tabSites.SetBounds(Theme.Px(24), Theme.Px(188), Theme.Px(126), Theme.Px(40));
            tabSites.Click += delegate { SetSection(2); };
            Controls.Add(tabSites);

            tab3 = new RButton();
            tab3.Text = "JSON 格式化";
            tab3.Icon = "json";
            tab3.IconLeftOfText = true; tab3.IconScale = 0.5f; tab3.Font = Theme.F(9.2f); tab3.LeftAlign = true;
            tab3.Kind = BtnKind.Subtle;
            tab3.SetBounds(Theme.Px(24), Theme.Px(232), Theme.Px(126), Theme.Px(40));
            tab3.Click += delegate { SetSection(3); };
            Controls.Add(tab3);

            tab4 = new RButton();
            tab4.Text = "SM4 加解密";
            tab4.Icon = "lock-o";
            tab4.IconLeftOfText = true; tab4.IconScale = 0.5f; tab4.Font = Theme.F(9.2f); tab4.LeftAlign = true;
            tab4.Kind = BtnKind.Subtle;
            tab4.SetBounds(Theme.Px(24), Theme.Px(276), Theme.Px(126), Theme.Px(40));
            tab4.Click += delegate { SetSection(4); };
            Controls.Add(tab4);

            // 第六个选项卡：「关于」是成就，帮助窗是备份与恢复。
            if (texts.Length > 5)
            {
                tabAch = new RButton();
                tabAch.Text = string.IsNullOrEmpty(sixthTitle) ? "成就" : sixthTitle;
                tabAch.Icon = string.IsNullOrEmpty(sixthIcon) ? "trophy" : sixthIcon;
                tabAch.IconLeftOfText = true; tabAch.IconScale = 0.5f; tabAch.Font = Theme.F(9.2f); tabAch.LeftAlign = true;
                tabAch.Kind = BtnKind.Subtle;
                tabAch.SetBounds(Theme.Px(24), Theme.Px(320), Theme.Px(126), Theme.Px(40));
                tabAch.Click += delegate { SetSection(5); };
                Controls.Add(tabAch);
            }

            BuffPanel card = new BuffPanel();
            card.SetBounds(Theme.Px(150), Theme.Px(82), Theme.Px(528), Theme.Px(382));
            card.BackColor = Theme.Card;
            Controls.Add(card);

            body = new RichTextBox();
            body.BorderStyle = BorderStyle.None;
            body.ReadOnly = true;
            body.BackColor = Theme.Card;
            body.ForeColor = Theme.Text;
            fBody = Theme.F(9.9f);
            fTitle = Theme.F(11.4f, FontStyle.Bold);
            fHead = Theme.F(10.8f, FontStyle.Bold);
            fSub = Theme.F(10.2f, FontStyle.Bold);
            body.Font = fBody;
            body.ScrollBars = RichTextBoxScrollBars.Vertical;
            Theme.DarkScroll(body);
            body.SetBounds(Theme.Px(164), Theme.Px(94), Theme.Px(512), Theme.Px(356));
            Controls.Add(body);
            body.BringToFront();

            Label foot = new Label();
            foot.Text = "开发者：Xie Xin";
            foot.ForeColor = Theme.Dim2;
            foot.BackColor = Color.Transparent;
            foot.Font = Theme.F(8.8f);
            foot.SetBounds(Theme.Px(28), Theme.Px(476), Theme.Px(420), Theme.Px(20));
            foot.Cursor = Cursors.Default;


            // —— 彩蛋：连续点「开发者：Xie Xin」10 下 ——
            int eggClicks = 0;
            DateTime eggLast = DateTime.MinValue;
            foot.MouseMove += delegate
            {
                Point hp = foot.PointToClient(Cursor.Position);
                int hw = TextRenderer.MeasureText("开发者：Xie Xin", foot.Font).Width + Theme.Px(6);
                foot.Cursor = (hp.X >= 0 && hp.X <= hw) ? Cursors.Hand : Cursors.Default;
            };
            foot.MouseLeave += delegate { foot.Cursor = Cursors.Default; };
            foot.Click += delegate
            {
                Point mp = foot.PointToClient(Cursor.Position);
                int devW = TextRenderer.MeasureText("开发者：Xie Xin", foot.Font).Width + Theme.Px(6);
                if (mp.X < 0 || mp.X > devW) return;
                if ((DateTime.Now - eggLast).TotalSeconds > 3) eggClicks = 0;
                eggLast = DateTime.Now;
                eggClicks++;
                if (eggClicks >= 10)
                {
                    eggClicks = 0;
                    foot.ForeColor = Theme.Dim2;
                    ConfirmForm.Tell(this, "你找到我了", "开发者：Xie Xin" + Environment.NewLine + "QQ 交流群：967870940" + Environment.NewLine + Environment.NewLine + "这里没有奖励，只有一个每天用自己写的工具的人。" + Environment.NewLine + "谢谢你把「快贴」用到现在。");
                    return;
                }
                if (eggClicks >= 5)
                {
                    float k = (eggClicks - 4) / 5f;
                    foot.ForeColor = Blend(Theme.Dim2, Theme.Accent, k);
                }
            };
            Controls.Add(foot);

            RButton ok = new RButton();
            ok.Text = "知道了";
            ok.Kind = BtnKind.Primary;
            ok.SetBounds(Theme.Px(660) - Theme.Px(140), Theme.Px(480) - Theme.Px(62), Theme.Px(112), Theme.Px(36));
            ok.Click += delegate { Close(); };
            Controls.Add(ok);

            SetSection(0);

            Theme.ApplyWindowRegion(this);
            StartPosition = FormStartPosition.CenterScreen;
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };

        }

        /// <summary>把纯文本按“标题 / 小标题 / 条目 / 正文”重排一遍样式，长文才不至于糊成一片。</summary>
        void FormatBody()
        {
            if (body == null || body.TextLength == 0) return;
            bool ro = body.ReadOnly;
            body.ReadOnly = false;
            try
            {
                string text = body.Text.Replace("\r\n", "\n");
                string[] lines = text.Split('\n');
                int pos = 0;
                string[] heads = { "一、", "二、", "三、", "四、", "五、", "六、", "七、", "八、" };
                string[] subs = { "它能做的", "字符上限", "特殊成就", "怎么算一次" };
                for (int i = 0; i < lines.Length; i++)
                {
                    string ln = lines[i];
                    int len = ln.Length;
                    if (len > 0)
                    {
                        body.Select(pos, len);
                        bool isHead = false;
                        for (int k = 0; k < heads.Length; k++) if (ln.StartsWith(heads[k])) { isHead = true; break; }
                        bool isSub = false;
                        for (int k = 0; k < subs.Length; k++) if (ln.StartsWith(subs[k])) { isSub = true; break; }
                        // 标题统一：页标题、一、二、小节、它能做的/字符上限 —— 全部主题蓝、粗体，不加括号也不缩进。
                        if (i == 0 || isHead || isSub)
                        {
                            body.SelectionFont = i == 0 ? fTitle : (isHead ? fHead : fSub);
                            body.SelectionColor = Theme.Accent;
                        }
                        else
                        {
                            body.SelectionFont = fBody;
                            body.SelectionColor = Theme.Text;
                        }
                        body.SelectionIndent = 0;
                        body.SelectionHangingIndent = 0;
                        body.SelectionRightIndent = 0;
                    }
                    pos += len + 1;
                }
            }
            finally
            {
                body.ReadOnly = ro;
                body.Select(0, 0);
            }
        }
        void SetSection(int i)
        {
            if (i < 0 || i >= texts.Length) return;
            // 关掉重绘再换文本：逐行 Select 会让插入点来回滚，用户看到的就是“从底部闪回顶部”。
            SendMessage(body.Handle, 0x0B, IntPtr.Zero, IntPtr.Zero);   // WM_SETREDRAW = false
            try
            {
                body.Text = texts[i];
                body.Select(0, 0);
                FormatBody();
                body.Select(0, 0);
                body.ScrollToCaret();
            }
            finally
            {
                SendMessage(body.Handle, 0x0B, (IntPtr)1, IntPtr.Zero);  // WM_SETREDRAW = true
                body.Invalidate();
            }
            tab1.Kind = i == 0 ? BtnKind.Pill : BtnKind.Subtle;
            tab2.Kind = i == 1 ? BtnKind.Pill : BtnKind.Subtle;
            tabSites.Kind = i == 2 ? BtnKind.Pill : BtnKind.Subtle;
            tab3.Kind = i == 3 ? BtnKind.Pill : BtnKind.Subtle;
            tab4.Kind = i == 4 ? BtnKind.Pill : BtnKind.Subtle;
            if (tabAch != null) tabAch.Kind = i == 5 ? BtnKind.Pill : BtnKind.Subtle;
            tab1.Invalidate();
            tab2.Invalidate();
            tab3.Invalidate();
            tabSites.Invalidate();
            tab4.Invalidate();
            if (tabAch != null) tabAch.Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084)
            {
                base.WndProc(ref m);
                if ((int)m.Result == 1)
                {
                    long lp = m.LParam.ToInt64();
                    int sx = (short)(lp & 0xFFFF), sy = (short)((lp >> 16) & 0xFFFF);
                    Point p = PointToClient(new Point(sx, sy));
                    if (p.Y >= 0 && p.Y < Theme.Px(56) && p.X < Width - Theme.Px(90))
                        m.Result = (IntPtr)2;
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); try { Theme.ApplyWindowRegion(this); } catch { } }

        static Color Blend(Color a, Color b, float k)
        {
            if (k < 0) k = 0; if (k > 1) k = 1;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * k),
                (int)(a.G + (b.G - a.G) * k),
                (int)(a.B + (b.B - a.B) * k));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }

        // ── 关于：文本快贴 ──────────────────────────────────────────
        public static readonly string AboutLib =
            "快贴（QuickSnip）—— 随叫随到的文本快贴。\r\n\r\n" +
            "把常用的回复、SQL、签名、命令存成片段，绑上关键字。以后在任何输入框里按一下 " +
            "系统默认快捷键 Ctrl+Alt+Space，输几个字母回车，内容就直接落在光标处。\r\n\r\n" +
            "它能做的：\r\n" +
            "· 全局热键唤起搜索框，模糊匹配标题 / 关键字 / 内容\r\n" +
            "· 动态占位符：日期时间、剪贴板、随机数、现填输入框、光标定位\r\n" +
            "· 分组管理（标题下方显示组内片段数）、启用开关、每个片段可绑独立快捷键\r\n" +
            "· 表格四列：说明 / 状态 / 关键字 / 内容预览；行尾按钮直接插入到刚才那个窗口\r\n" +
            "· 两种粘贴方式：Ctrl+V 与逐字键入（兼容终端 / IDE）\r\n" +
            "· 数据存本地 JSON，可在设置里导出/导入完整备份，也可以直接用文本编辑器改\r\n" +
            "· 浅色 / 深色 / 跟随系统三套主题\r\n\r\n" +
            "单文件 exe，双击即用，无需安装，不联网，不收集任何数据。\r\n\r\n" +
            "字符上限\r\n" +
            "· 单条片段最多 3000 字符（约 1000 个汉字），超出保存时会提示\r\n" +
            "· 片段说明最多 20 字符\r\n" +
            "· 关键字最多 20 个，每个最多 20 字符\r\n" +
            "";

        // ── 关于：JSON 格式化 ─────────────────────────────────────
        public static readonly string AboutJson =
            "JSON 格式化 —— 内置的小工具，省得再去开网页。\r\n\r\n" +
            "左边贴原始 JSON，右边实时出现排版结果，全程本地计算，内容不会离开这台电脑。\r\n\r\n" +
            "它能做的：\r\n" +
            "· 边贴边排版（停手约 0.3 秒自动跑），也支持 Ctrl+Enter 立刻格式化\r\n" +
            "· 按字符流重新缩进，所以 1.0 / 1e5 / 键的顺序 / \\u 转义都原样保留；同名重复键会去掉，只保留最后一个值\r\n" +
            "· 语法校验：括号、引号、逗号出错时底下会提示第几行第几列\r\n" +
            "· 节点折叠：点行首的三角，或用右上角按钮全部展开 / 全部折叠\r\n" +
            "· 一键压缩成一行（Ctrl+Shift+M），状态栏会显示行数和体积\r\n" +
            "· 复制结果，直接粘到别处\r\n" +
            "· 左侧 ✕ 清空输入并同步清空结果；右侧垃圾桶一键清空左右两边\r\n\r\n" +
            "字符上限\r\n" +
            "· 单次最多 2 MB（2,097,152 字符）\r\n" +
            "· 粘贴更长内容时会被截断并提示，建议分段处理。";

        // ── 帮助：文本快贴 ─────────────────────────────────────────
        public static readonly string HelpLib =
            "托盘图标没出来？请「以管理员身份运行」\r\n\r\n" +
            "一、三分钟上手\r\n" +
            "1) 托盘图标右键 →「打开管理界面」。\r\n" +
            "2) 点右下角「＋」新建片段，填说明、关键字、内容，保存。\r\n" +
            "3) 回到任意输入框（记事本、微信、IDEA、浏览器都行），按系统默认快捷键 Ctrl+Alt+Space，" +
            "输入关键字，回车即插入。\r\n\r\n" +
            "二、管理界面\r\n" +
            "· 左栏是分组，下方小字是该组片段数量；右键可重命名 / 删除，标题右侧 ＋ / － 增删。\r\n" +
            "· 分组和右侧片段列表都能拖动排序：按住任意一行上下拖，松开立即保存并重排。\r\n" +
                "· 把片段挪到别的分组：直接拖到左侧分组上松手，或右键片段 →「移动到分组」。\r\n" +
            "· 单条片段最多 3000 字符；说明 20 字符；关键字最多 20 个、每个最多 20 字符。\r\n" +
            "· 右栏表格四列：说明 / 状态开关 / 关键字 / 内容预览。\r\n" +
            "· 双击任意一行进入编辑；行尾按钮可直接插入到刚才那个窗口。\r\n" +
            "· 顶部搜索框支持模糊搜索，输入后点右侧 ✕ 清空；按 Ctrl+F 聚焦当前页搜索框（文本快贴 / 超级剪切板 / 网址快贴 / JSON 格式化），按 Ctrl+K 打开全局搜索，可同时搜文本片段、网址快贴和剪贴板收藏文本。\r\n" +
            "· 底栏图标：文本快贴页从左到右是新建 / 删除 / 设置；网址快贴页另带书签导入 / 导出。\r\n\r\n" +
            "三、占位符（让片段活起来）\r\n" +
            "· {date} {time} {datetime}：今天的日期 / 时间，可写成 {date:yyyy年M月d日}\r\n" +
            "· {clipboard}：当前剪贴板内容\r\n" +
            "· {input:提示文字}：插入前弹框现填\r\n" +
            "· {random:1-100}、{random:甲乙丙}：随机数或随机字\r\n" +
            "· {uuid}：随机 GUID；{cursor}：插入后光标停在这里\r\n" +
            "· 编辑窗里的「＋ 插入占位符」可以直接点选。\r\n\r\n" +
            "四、粘贴方式\r\n" +
            "· Ctrl+V（常规窗口）：快，适合绝大多数程序。\r\n" +
            "· 键盘插入（终端）：逐字键入，终端类程序屏蔽 Ctrl+V 时用这个。\r\n\r\n" +
            "五、设置与备份\r\n" +
            "· 托盘右键 →「设置」可改热键、主题、开机启动；「快捷键」页每一行会显示热键当前状态：已注册 / 被占用 / 未启用 / 已自动降级及原因。\r\n" +
            "· 主数据文件是 exe 旁边 data 目录里的 QuickSnip.data.json；要换机或留底，到「设置 → 数据」导出/导入完整备份，详细范围见左侧「备份与恢复」。\r\n\r\n" +
            "六、常见问题\r\n" +
            "· 按热键没反应：到「设置 → 快捷键」看状态。被占用时右侧会出现推荐替代键，点一下填入再「保存」即可。\r\n" +
            "· 插入没落到光标处：把「粘贴方式」改成「键盘插入」再试。\r\n" +
            "· 托盘图标看不见：Win10 会把它收进 ^ 溢出区，设置里可勾选「始终显示所有托盘图标」。";

        // ── 帮助：JSON 格式化 ────────────────────────────────────
        public static readonly string HelpJson =
            "一、怎么用\r\n" +
            "1) 顶部切到「JSON 格式化」选项卡。\r\n" +
            "2) 把 JSON 粘到左边框里 —— 右边会自动排版，不用点任何按钮。\r\n" +
            "3) 点右上角复制按钮，结果就在剪贴板里了。\r\n\r\n" +
            "二、工具栏与右上角按钮\r\n" +
            "· ✕：清空左边输入（右边结果跟着清空，换一份更清爽）\r\n" +
            "· 搜索框：按字段名或值过滤定位，Enter / Shift+Enter 在命中项间上下跳，右侧显示命中计数、上一项 / 下一项和清空\r\n" +
            "· 保留转义 / 行号：控制右侧字符串按 \\n 等转义原样显示还是按真实换行展开，以及是否显示行号\r\n" +
            "· 折叠 / 展开：一键收起所有节点，再点一次全部打开；单个节点点行首三角即可\r\n" +
            "· 循环箭头：立刻重新格式化（内容没变时用来重新校验）\r\n" +
            "· 向下箭头：压缩成一行（也支持 Ctrl+Shift+M）\r\n" +
            "· 复制：复制排版后的完整文本\r\n\r\n" +
            "三、折叠与编辑\r\n" +
            "· 行首有三角的行才是容器（对象 / 数组），点三角收起，显示成 { … }\r\n" +
            "· 键盘：↑↓ 选行，空格或 ← → 折叠 / 展开，Ctrl+C 复制选中的那一段\r\n" +
            "· 双击键或值可以内联编辑：回车保存、Esc 取消；多行值回车换行，Ctrl+Enter 保存\r\n\r\n" +
            "四、历史记录\r\n" +
            "· 每次格式化成功会自动记入历史（左侧原文），最多保留 50 条，超出的丢掉最旧的。\r\n" +
            "· 点「原始 JSON」右侧的时钟图标打开历史，双击载入、右键删除、可一键清空。\r\n\r\n" +
            "五、状态栏\r\n" +
            "· 显示「合法 JSON · 行数 · 体积」，出错时显示第几行第几列。\r\n\r\n" +
            "六、快捷键\r\n" +
            "· 系统默认快捷键 Ctrl+Enter：立刻格式化\r\n" +
            "· Ctrl+F：聚焦顶部搜索框并全选\r\n" +
            "· Ctrl+Shift+M：压缩成一行\r\n\r\n" +
            "七、注意\r\n" +
            "· 只接受严格的 JSON（键必须双引号、不能有注释和尾逗号）。\r\n" +
            "· 单次上限 2 MB。\r\n" +
            "\r\n" +
            "单文件 exe，双击即用，无需安装，不联网，不收集任何数据，数据储存在本地。";

        // ── 关于：网址快贴 ─────────────────────────────────────────
        public static readonly string AboutSites =
            "网址快贴 —— 把常用网址按两级分类收好，搜索后回车直接用浏览器打开。\r\n\r\n" +
            "它能做的：\r\n" +
            "· 一级分类 + 二级分类：顶部切换一级分类，左侧选择二级分类；卡片也可以直接放在一级分类的「全部」里\r\n" +
            "· 按标题、网址、简介模糊搜索，不区分大小写，空搜索显示当前分类的全部网址\r\n" +
            "· 打开方式支持默认设置、系统浏览器、Chrome / Edge / 360 极速 / 360 安全及无痕模式\r\n" +
            "· 浏览器按设置自动检测，没装的不会显示，打开失败会回退到系统默认浏览器\r\n" +
            "· 拖动排序：顶部一级分类标签可左右拖，左侧二级分类可上下拖，卡片按住鼠标左键上下拖\r\n" +
            "· 拖动分类：把卡片拖到左侧分类上松手即可移动；按住 Ctrl + 鼠标左键可多选，多选后能一起拖动或批量删除\r\n" +
            "· 可手动编辑标题、简介，联网抓取标题和 favicon 默认关闭，只访问目标网站\r\n" +
            "· 导入 / 导出 HTML 书签（导入为合并）；完整备份与换机请到「设置 → 数据」统一导出 / 导入（包含网址和图标）\r\n\r\n" +
            "数据分别存在 QuickSnip.sites.json 和 QuickSnip.sites.favicons 目录，不上传任何数据。\r\n\r\n" +
            "单文件 exe，双击即用，无需安装，不联网，不收集任何数据。\r\n\r\n" +
            "字符上限\r\n" +
            "· 网址最多 2048 字符\r\n" +
            "· 标题最多 20 字符\r\n" +
            "· 简介最多 60 字符";

        public static readonly string HelpSites =
            "一、怎么用\r\n" +
            "1) 顶部切到「网址快贴」选项卡，或按热键直接打开该页面。\r\n" +
            "2) 顶部选择一级分类，左侧选择二级分类；点右下角「＋」填网址、标题、简介和打开方式。\r\n" +
            "3) 在顶部搜索框输入关键字筛选，点一下卡片直接用选定浏览器打开。\r\n" +
            "4) 右键卡片可打开、编辑、复制链接、移动到分类或移除。\r\n\r\n" +
            "二、分类与拖动排序\r\n" +
            "· 拖动顶部一级分类标签可调整顺序；拖动左侧二级分类可调整顺序。\r\n" +
            "· 按住卡片上下拖动可调整网址顺序；拖到左侧分类上松手可移动分类。\r\n" +
            "· 按住 Ctrl + 鼠标左键可多选卡片；多选后拖动可一起移动，点击右下角删除按钮、按 Delete 或右键菜单「移除所选」可批量删除。\r\n" +
            "· 左侧「分类管理」可新增、重命名、删除、排序和折叠分类；右键分类标签也可打开它。\r\n" +
            "· 删除一级分类会连同子分类一起删除，里面的网址移到「收藏箱」；收藏箱固定为默认分类，不能删除或重命名。\r\n\r\n" +
            "三、搜索与卡片\r\n" +
            "· 顶部搜索框按标题、网址、简介模糊搜索，空搜索显示当前分类的全部网址；按 Ctrl+F 可随时聚焦搜索框并全选。\r\n" +
            "· 卡片可直接打开网址；底栏「＋」新增网址，右键可编辑、复制链接、移动到分类或移除。\r\n\r\n" +
            "四、浏览器与导入导出\r\n" +
            "· 打开方式支持默认设置、系统浏览器、Chrome / Edge / 360 极速 / 360 安全及无痕模式；浏览器会自动检测，没装的不会显示，打开失败会回退到系统默认浏览器。\r\n" +
            "· 导入 / 导出支持 Chrome、Edge 等浏览器导出的 HTML 书签；文件夹层级超过两级时按前两级归属。\r\n" +
            "· 完整备份（包含网址和图标）在「设置 → 数据」统一导出 / 导入，恢复后图标一起还原。\r\n\r\n" +
            "五、图标与数据\r\n" +
            "· 可手动编辑标题、简介；联网抓取标题和 favicon 默认关闭，开启后只访问目标网站，超时或失败保留占位图标。\r\n" +
            "· 数据文件为 data 目录下的 QuickSnip.sites.json，图标在 data 目录下的 QuickSnip.sites.favicons 目录。";

        // ── 关于：加解密（SM4）──────────────────────────────────────
        public static readonly string AboutSm4 =
            "SM4 加解密 —— 国内项目常用的 SM4（国密分组密码），随手就能算。\r\n\r\n" +
            "页面分成上下两块：上面只做加密，下面只做解密。左边填内容、密钥、IV，" +
            "右边选格式和模式，结果实时算出来，点一下就能复制。\r\n\r\n" +
            "它能做的：\r\n" +
            "· 模式：ECB（不需要 IV）和 CBC（用 IV 串联）\r\n" +
            "· 填充：Pkcs7、Pkcs5 与 None（不填充时数据长度必须是 16 的倍数）\r\n" +
            "· 密钥 / IV 的表示：UTF-8 文本、Hex、Base64，三种都认；框内右侧的小叉一点就清空\r\n" +
            "· 密钥 / IV 各记最近 10 条，点框外侧的历史图标可以随时取回来，不用反复粘贴\r\n" +
            "· 结果表示：Base64 或 Hex，两种都是常见写法\r\n" +
            "· 密钥 / IV、模式、填充、格式会自动记住，下次打开接着用；明文和密文不落盘\r\n" +
            "· 支持全局快捷键（默认 Ctrl+Alt+M，被占用时自动换一个，可在设置里改），随时从任何窗口唤起\r\n\r\n" +
            "算法是纯 C# 手写的国标实现，启动时会跑一遍国标测试向量自检，不依赖任何第三方库。\r\n\r\n" +
            "单文件 exe，双击即用，无需安装，不联网，不收集任何数据。\r\n\r\n" +
            "字符上限\r\n" +
            "· 单次明文 / 密文最多 10 万字符（约 3.3 万汉字），超出会停止自动计算\r\n" +
            "· 密钥 / IV 固定 16 字节；UTF-8 不足 16 字节自动补 0x00，超过会报错（不会截断）；Hex 或 Base64 写法必须正好 16 字节\r\n" +
            "";

        public static readonly string HelpSm4 =
            "一、怎么用\r\n" +
            "1) 顶部切到「SM4 加解密」选项卡（或按 Ctrl+Alt+M 直接打开）。\r\n" +
            "2) 上面那块是加密：左边「加密内容」填明文，填好「密钥」，选好格式和模式。\r\n" +
            "3) 右边「加密结果」会实时出现密文，点「复制」拿走。\r\n" +
            "4) 下面那块是解密：把密文粘进「解密内容」，密钥一样，右边就是明文。\r\n\r\n" +
            "二、密钥和 IV\r\n" +
            "· SM4 的密钥固定 16 字节。填 UTF-8 文本时按字节算，不足 16 字节会右补 0x00，" +
            "超过 16 字节会直接报错，不会自动截断。\r\n" +
            "· 填 Hex 或 Base64 时必须正好 16 字节，否则直接报错。\r\n" +
            "· 形如 0123456789abcdeffedcba9876543210 的 32 位十六进制，把「密钥格式」切到 Hex 再粘。\r\n" +
            "· IV 也是 16 字节，只有 CBC 模式用得上；ECB 模式下 IV 框是灰的，填了也不参与计算。\r\n" +
            "· 框内右侧的小叉：一下清空。框外的历史图标：列出最近用过的 10 条，" +
            "单击载入；要删某条按行尾垃圾桶，全部清掉点「清空」。历史只在算成功之后才记，" +
            "所以列表里都是能用的值，存在 exe 旁边的 QuickSnip.sm4history.json。\r\n\r\n" +
            "三、填充模式怎么选\r\n" +
            "· Pkcs7：默认，最通用。\r\n" +
            "· Pkcs5：早期标准里的写法，补位方式与 Pkcs7 相同。\r\n" +
            "· None：不补位。要求明文 / 密文长度正好是 16 的倍数，否则直接报错；" +
            "解密出来如果有尾巴上的填充字节，会当普通字节显示。\r\n\r\n" +
            "四、结果格式怎么选\r\n" +
            "· Base64：最常见，一串字母数字加 + / =。\r\n" +
            "· Hex：纯十六进制，国标文档里的测试向量就是这个写法。\r\n" +
            "· 解密结果如果是可读的 UTF-8 文本就直接显示，否则退回显示 Hex，避免乱码。\r\n\r\n" +
            "五、报错怎么看\r\n" +
            "· 「密钥长度」类报错：检查格式选对没有、字节数是不是 16。\r\n" +
            "· 「长度必须是 16 的倍数」：说明选了 None，或者密文被截断了。\r\n" +
            "· 「填充错误」：密钥或模式对不上，解出来是乱码，这在 ECB 下很常见，确认下是不是换过密钥。\r\n\r\n" +
            "六、隐私\r\n" +
            "· 全部本地计算，不联网。明文 / 密文只存在窗口里，关闭即丢，不会写进数据文件。\r\n" +
            "· 密钥和 IV 会记在 QuickSnip.data.json 里方便下次直接用，历史另存一份，介意的话用完清掉。";

        // ── 帮助：备份与恢复 ────────────────────────────────────────
        public static readonly string HelpBackup =
            "备份与恢复\r\n\r\n" +
            "一、入口\r\n" +
            "托盘右键 →「设置」→ 左侧「数据」页：\r\n" +
            "· 点「导出完整备份」，选个位置保存即可；\r\n" +
            "· 点「导入完整备份」，选之前导出的文件恢复。\r\n" +
            "导出的文件是单个 .json，内容压成一行以节省空间，可以自己改名留档。\r\n" +
            "同一页还可设置自动完整备份（每次退出或每周一次，默认保留最近 5 份），并清理旧备份残留、打开日志或导出诊断信息。\r\n" +
            "运行数据统一放在 exe 同目录的 data 文件夹里（exe 所在目录不可写时为 %AppData%\\QuickSnip\\data）；完整备份只导出下面四类业务数据，不包含 data 目录里的全局设置、密钥、历史记录等文件。换机如果直接拷文件，请整体复制 data 目录，不要只拷单个 QuickSnip.data.json。\r\n\r\n" +
            "二、备份哪些内容\r\n" +
            "· 文本快贴：全部片段、分组（包括空分组）和分组顺序。\r\n" +
            "· 剪贴板：只备份「收藏的文本」。\r\n" +
            "· 网址快贴：全部一级 / 二级分类和网址条目，包含对应的图标（图标以 base64 写在备份里，会让备份文件大几百 KB 到一两 MB）。\r\n" +
            "· 成就：首次启动日期、累计使用天数和各页面操作次数。\r\n\r\n" +
            "三、不备份哪些内容\r\n" +
            "· 全局设置：主题、热键、选项卡顺序和启停、开机启动、粘贴方式等，换机后按新电脑习惯重新设置即可。\r\n" +
            "· 剪贴板里收藏的图片、收藏的文件，以及未收藏的历史记录。\r\n" +
            "· JSON 格式化和 SM4 加解密的历史记录（只留在本机，不需要迁移）。\r\n" +
            "· 网址快贴的联网抓取开关（onlineFetch）也不随备份迁移，保持新电脑本机设置。\r\n\r\n" +
            "四、合并导入还是替换恢复\r\n" +
            "· 合并导入（推荐）：保留本机现有数据，把备份里多出来的内容并进来。文本快贴追加本机没有的分组和片段；剪贴板收藏文本按内容去重合并；网址分类按名称合并、网址按链接去重，新增网址连同备份里的图标一起写入，本机已有网址的图标不覆盖；成就次数取较大值、首次启动日期取更早的。\r\n" +
            "· 替换恢复：只替换上面四类数据，网址图标也一起替换；替换前会自动把当前数据备份成数据目录下的 QuickSnip.before-restore-时间.json；写入失败会自动回滚，不影响原有数据和原有图标。\r\n\r\n" +
            "五、换机步骤\r\n" +
            "1) 旧电脑：设置 → 数据 →「导出完整备份」，把生成的 .json 文件拷到新电脑。\r\n" +
            "2) 新电脑：启动快贴，设置 → 数据 →「导入完整备份」，选择文件后按需选合并或替换。\r\n" +
            "3) 打开网址快贴，网址和图标会一起恢复；只有旧版本导出、没带图标的备份才需要手动重新获取图标。\r\n\r\n" +
            "六、注意\r\n" +
            "· 旧版本导出的备份没有图标，仍然可以正常导入，这些网址先显示首字占位图标，需要的话到网址编辑框里重新获取。\r\n" +
            "· 备份不包含密码、密钥历史或全局设置；替换恢复前自动生成的备份也是同一种格式，可以用「导入完整备份」再恢复回来。\r\n" +
            "· 剪贴板收藏文本有数量和长度上限，备份里超出上限的条目导入时会被跳过并提示。";

        public static readonly string AboutClip =
            "超级剪切板 —— 复制过的文字、图片、文件都会留在这里。\r\n" +
            "\r\n" +
            "为什么需要它：\r\n" +
            "· 刚才复制的一段 SQL，被别的东西覆盖了\r\n" +
            "· 想找十分钟前复制的那条链接\r\n" +
            "· 复制过的截图想再贴一次\r\n" +
            "\r\n" +
            "它能做的：\r\n" +
            "· 自动记录每次复制（文本 / 图片 / 文件），最多 200 条文本、100 张图片\r\n" +
            "· 系统默认快捷键 Alt+V 唤出面板，输几个字就过滤出来，回车直接粘回原来的窗口\r\n" +
            "· 主界面「超级剪切板」选项卡里可以慢慢翻、搜索、复制、删除\r\n" +
            "· 收藏喜欢的条目，它不会被自动清理挤掉\r\n" +
            "· 双击 = 复制 + 粘贴，单击 = 只选中\r\n" +
            "\r\n" +
            "数据都在这台电脑上：文本存在 data 目录下的 QuickSnip.clipboard.json，图片存在 data 目录下的 clips 目录，不上传任何服务器。\r\n" +
            "\r\n" +
            "单文件 exe，双击即用，无需安装，不联网，不收集任何数据，数据储存在本地。\r\n\r\n" +
            "字符上限\r\n" +
            "· 单条文本最多 10 万字符（约 3.3 万汉字），超出不会记入历史\r\n" +
            "· 文本最多 200 条、图片最多 100 张\r\n" +
            "· 图片总量最多 50 MB，超出自动丢弃最旧的（收藏的不会被清）";

        public static readonly string HelpClip =
            "一、怎么打开\r\n" +
            "按 Alt + V（可在设置里改），弹出剪贴板面板。\r\n" +
            "也可以打开主界面，切到「超级剪切板」选项卡。\r\n" +
            "\r\n" +
            "二、面板里怎么用\r\n" +
            "· 直接打字过滤，↑↓ 选择；按 Ctrl+F 可随时聚焦搜索框并全选\r\n" +
            "· 回车 = 粘贴到刚才的窗口；双击 = 复制并粘贴\r\n" +
            "· 单击只选中；Ctrl+D 收藏；Ctrl+Del 删除；Esc 关闭\r\n" +
            "· 右键有：粘贴 / 复制到剪贴板 / 收藏 / 删除 / 清空历史\r\n" +
            "\r\n" +
            "三、筛选与搜索\r\n" +
            "顶部五个标签：全部 / 文本 / 图片 / 文件 / 收藏。\r\n" +
            "搜索框输入关键字即时过滤，右侧垃圾桶清空搜索。\r\n" +
            "\r\n" +
            "四、数量、清理与隐私\r\n" +
            "文本最多 200 条、图片最多 100 张、图片总量超过 50 MB 会自动丢最旧的；\r\n" +
            "收藏的条目永远不会被自动清掉。\r\n" +
            "· 临时不想记录：托盘右键「剪贴板记录」可暂停 5 分钟 / 15 分钟 / 直到重启。\r\n" +
            "· 排除规则：设置 → 通用，每行填一个进程名（如 keepass.exe）或窗口标题关键字，" +
            "来自这些窗口的复制不会记入；常见密码管理器默认已排除。";
        // ── 关于：成就 ────────────────────────────────────────────
        public static readonly string AboutAch =
            "成就分三种：顶部主成就、每个选项卡的单页成就、以及陪伴天数的特殊成就。\r\n\r\n" +
            "【主成就】顶部那颗大徽章，只看五个页面加起来的操作次数\r\n" +
            "Lv.1 见习　0–9 次\r\n" +
            "Lv.2 探索　10 次\r\n" +
            "Lv.3 资深　60 次\r\n" +
            "Lv.4 精英　200 次\r\n" +
            "Lv.5 荣耀　600 次\r\n" +
            "Lv.6 传奇　1600 次\r\n" +
            "Lv.7 至尊　4000 次\r\n" +
            "Lv.8 神话　6000 次\r\n\r\n" +
            "【单页成就】每个选项卡里的徽章，只看这一页自己的次数\r\n" +
            "Lv.1 见习　0–9 次\r\n" +
            "Lv.2 探索　10 次\r\n" +
            "Lv.3 资深　50 次\r\n" +
            "Lv.4 精英　100 次\r\n" +
            "Lv.5 荣耀　200 次\r\n" +
            "Lv.6 传奇　500 次\r\n" +
            "Lv.7 至尊　1000 次\r\n" +
            "Lv.8 神话　2000 次\r\n\r\n" +
            "特殊成就\r\n" +
                "按使用天数算，不要求连续\r\n" +
            "小试牛刀　完成第 1 次操作\r\n" +
            "初露锋芒　使用满 7 天\r\n" +
            "渐入佳境　使用满 30 天\r\n" +
            "崭露头角　使用满 60 天\r\n" +
            "游刃有余　使用满 180 天\r\n" +
            "大成至境　使用满 365 天\r\n\r\n" +
            "怎么算一次\r\n" +
            "· 文本快贴插入成功、JSON 格式化成功、剪贴板复制或插入一条、SM4 加解密完成、网址快贴新增或打开成功，各算 1 次。\r\n" +
            "· 同一页面 3 秒内重复操作只算 1 次；相同内容 10 分钟内只算 1 次。\r\n" +
            "· 每个页面每天最多计 200 次。\r\n" +
            "· 解锁新档位时，屏幕右下角会弹出气泡提示；完整进度在「设置 → 成就」页。";

        public static void ShowAbout(IWin32Window owner)
        {
            bool repin = App.UnpinForModal(owner);
            try
            {
                using (InfoForm f = new InfoForm("关于软件", "轻量、离线、随叫随到的文本快贴",
                                                 new string[] { AboutLib, AboutClip, AboutSites, AboutJson, AboutSm4, AboutAch }, true))
                    f.ShowDialog(owner);
            }
            finally { App.RepinAfterModal(owner, repin); }
        }

        public static void ShowHelp(IWin32Window owner)
        {
            bool repin = App.UnpinForModal(owner);
            try
            {
                using (InfoForm f = new InfoForm("帮助", "从零开始用起来",
                                                 new string[] { HelpLib, HelpClip, HelpSites, HelpJson, HelpSm4, HelpBackup },
                                                 false, "备份与恢复", "arrows-down-up"))
                    f.ShowDialog(owner);
            }
            finally { App.RepinAfterModal(owner, repin); }
        }
    }
}


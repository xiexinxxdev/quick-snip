using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 主管理窗：顶部搜索 + 左分组 + 右片段表格，编辑走弹层。
    /// </summary>
    public class ManagerForm : Form
    {
        public Store Store;
        public bool Exiting = false;
        public event EventHandler DataChanged;

        GroupFlatList groupList;
        InputBox searchBox;
        SnippetTable table;
        int tableCount = -1;
        Rectangle countRect = Rectangle.Empty;
        RButton btnAdd, btnDelGroup, btnNew, btnDelSnippet, btnExport, btnImport, btnSettings, btnMin, btnMax, btnClose, btnPin;
        RButton tabLib, tabJson, tabClip, tabSm4, tabSites;
        JsonPage jsonPage;
        ClipPage clipPage;
        Sm4Page sm4Page;
        SitesPage sitesPage;
        int activeTab = 0;
        Label pathLabel, groupHint;
        ToolTip tips;
        Panel leftP, rightP;
        Timer resizeRepaint;
        Timer searchDelay;
        const int SearchDebounceThreshold = 800;
        const int SearchDebounceMs = 140;

        string filterGroup = null;   // null = 全部, "" = 未分组, 其它 = 组名

        struct NativePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct MinMaxInfo
        {
            public NativePoint Reserved;
            public NativePoint MaxSize;
            public NativePoint MaxPosition;
            public NativePoint MinTrackSize;
            public NativePoint MaxTrackSize;
        }

        const int DW = 1120, DH = 720;

        public ManagerForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(Theme.Px(DW), Theme.Px(DH));
            Text = "快贴  v" + App.Version;
            BuildUi();
            LayoutPanels();
            Load += delegate { ReloadAll(); LayoutPanels(); };
            KeyDown += ManagerKeyDown;
            Shown += delegate { ApplyTabVisibility(); if (!showTabRequested) SetTab(FirstEnabledTab()); showTabRequested = false; };
            // 拖动结束再来一次整窗重画：单靠 OnResize 里的局部标脏，边角偶尔仍会留下
            // 上一帧的像素（用户截图里那种浅色残框）。120ms 后统一刷一遍，代价只有一次重绘。
            resizeRepaint = new Timer();
            resizeRepaint.Interval = 120;
            resizeRepaint.Tick += delegate
            {
                resizeRepaint.Stop();
                if (!IsDisposed) Invalidate(true);
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && resizeRepaint != null) { resizeRepaint.Stop(); resizeRepaint.Dispose(); resizeRepaint = null; }
            if (disposing && searchDelay != null) { searchDelay.Stop(); searchDelay.Dispose(); searchDelay = null; }
            base.Dispose(disposing);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // 不用 CS_DROPSHADOW：系统阴影只压在右/下侧，和无边框细线不协调
                // WS_MINIMIZEBOX（0x00020000）：无边框窗口不补这个样式，点任务栏图标时系统发来的
                // SC_MINIMIZE 会被忽略，表现就是「点任务栏没反应」；补上后走正常最小化 → OnResize 收进托盘。
                // WS_MAXIMIZEBOX（0x00010000）：让 Win+↑ / Win+↓、任务栏右键菜单和标题栏双击都能标准最大化/还原。
                cp.Style |= 0x00010000 | 0x00020000;
                return cp;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            bool max = WindowState == FormWindowState.Maximized;
            if (max) lastMaximized = true;
            else if (WindowState == FormWindowState.Normal) lastMaximized = false;
            try { Theme.ApplyWindowRegion(this, max); }
            catch { }
            LayoutPanels();
            UpdateMaxButton();
            // 拖动放大时系统只重画新露出来的那一圈，原来画在旧客户区里的 1px 边框
            // 会留在新区域里，看起来就是“残留的旧位置框”，要等下次整窗重画才消失。
            // 这里主动把窗体自己的客户区标脏，边框/底色立刻重画（子控件区域会被裁掉，开销很小）。
            Invalidate();
            if (resizeRepaint != null) { resizeRepaint.Stop(); resizeRepaint.Start(); }
            if (WindowState == FormWindowState.Minimized)
            {
                minimizedFromMax = lastMaximized;
                WindowState = FormWindowState.Normal;
                Hide();
                if (App.Instance != null) App.Instance.NotifyMinimized();
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            try { Theme.Restyle(this); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            // 最大化铺满工作区时四边贴边，不画圆角边框，避免四个角残留圆弧。
            if (WindowState != FormWindowState.Maximized)
                Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }



        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0024)
            {
                base.WndProc(ref m);
                MinMaxInfo mm = (MinMaxInfo)Marshal.PtrToStructure(m.LParam, typeof(MinMaxInfo));
                mm.MinTrackSize.X = Theme.Px(880);
                mm.MinTrackSize.Y = Theme.Px(560);
                // 无边框窗自己指定最大化区域：只铺当前显示器的工作区（不盖任务栏，多显示器也正确）
                IntPtr mon = Win.MonitorFromWindow(Handle, 2 /*MONITOR_DEFAULTTONEAREST*/);
                Win.MONITORINFO mi = new Win.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(Win.MONITORINFO));
                if (mon != IntPtr.Zero && Win.GetMonitorInfo(mon, ref mi))
                {
                    mm.MaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
                    mm.MaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
                    mm.MaxSize.X = mi.rcWork.Right - mi.rcWork.Left;
                    mm.MaxSize.Y = mi.rcWork.Bottom - mi.rcWork.Top;
                }
                Marshal.StructureToPtr(mm, m.LParam, false);
                return;
            }
            if (m.Msg == 0x00A3)   // WM_NCLBUTTONDBLCLK：双击标题栏最大化 / 还原
            {
                ToggleMaximize();
                return;
            }
            if (m.Msg == Win.WM_NCHITTEST)
            {
                base.WndProc(ref m);
                int lp = m.LParam.ToInt32();
                Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                int b = Theme.Px(6);
                bool caption = p.Y < Theme.Px(52) && p.X < Width - Theme.Px(166);
                if (WindowState == FormWindowState.Maximized)
                {
                    // 最大化时不能再拖边改大小；标题栏空白区仍可拖动还原窗口
                    if (caption) m.Result = (IntPtr)2;
                    return;
                }
                bool l = p.X <= b, r = p.X >= Width - b, t = p.Y <= b, bo = p.Y >= Height - b;
                if (l && t) m.Result = (IntPtr)13;
                else if (r && t) m.Result = (IntPtr)14;
                else if (l && bo) m.Result = (IntPtr)16;
                else if (r && bo) m.Result = (IntPtr)17;
                else if (l) m.Result = (IntPtr)10;
                else if (r) m.Result = (IntPtr)11;
                else if (t) m.Result = (IntPtr)12;
                else if (bo) m.Result = (IntPtr)15;
                else if (caption) m.Result = (IntPtr)2;   // HTCAPTION：系统原生拖动，避免自定义拖动递归
                return;
            }
            base.WndProc(ref m);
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

        Panel MkPanel()
        {
            Panel p = new BuffPanel();
            p.BackColor = Theme.Bg;
            p.Paint += delegate (object o, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                // 填充和 1px 圆角环都按完整控件宽度绘制，右/下边缘不再留 1px 未覆盖的底色。
                Rectangle bounds = new Rectangle(0, 0, p.Width, p.Height);
                Theme.FillRound(e.Graphics, bounds, Theme.Px(10), Theme.Card);
                Theme.StrokeRound(e.Graphics, bounds, Theme.Px(10), Theme.BorderSoft);
            };
            return p;
        }

        void BuildUi()
        {
            // 第一行：标题（右上角是置顶 / 最小化 / 最大化 / 关闭）
            Label title = MkLabel("快贴", 13f, Theme.Text, true);
            title.SetBounds(Theme.Px(24), Theme.Px(12), Theme.Px(260), Theme.Px(30));
            title.MouseDoubleClick += delegate { ToggleMaximize(); };
            Controls.Add(title);

            // 第二行：选项卡
            tabLib = new RButton(); tabLib.Text = "文本快贴"; tabLib.Icon = "file-txt"; tabLib.IconLeftOfText = true; tabLib.IconScale = 0.54f; tabLib.Kind = BtnKind.Pill; tabLib.Font = Theme.F(9.5f);
            tabLib.SetBounds(Theme.Px(324), Theme.Px(50), Theme.Px(150), Theme.Px(30));
            tabLib.Click += delegate { SetTab(0); };
            Controls.Add(tabLib);

            tabJson = new RButton(); tabJson.Text = "JSON 格式化"; tabJson.Icon = "json"; tabJson.IconLeftOfText = true; tabJson.IconScale = 0.54f; tabJson.Kind = BtnKind.Subtle; tabJson.Font = Theme.F(9.5f);
            tabJson.SetBounds(Theme.Px(24), Theme.Px(50), Theme.Px(150), Theme.Px(30));
            tabJson.Click += delegate { SetTab(1); };
            Controls.Add(tabJson);

            tabClip = new RButton(); tabClip.Text = "超级剪切板"; tabClip.Icon = "notepad"; tabClip.IconLeftOfText = true; tabClip.IconScale = 0.54f; tabClip.Kind = BtnKind.Subtle; tabClip.Font = Theme.F(9.5f);
            tabClip.SetBounds(Theme.Px(182), Theme.Px(50), Theme.Px(134), Theme.Px(30));
            tabClip.Click += delegate { SetTab(2); };
            Controls.Add(tabClip);

            tabSm4 = new RButton(); tabSm4.Text = "SM4 加解密"; tabSm4.Icon = "lock-o"; tabSm4.IconLeftOfText = true; tabSm4.IconScale = 0.54f; tabSm4.Kind = BtnKind.Subtle; tabSm4.Font = Theme.F(9.5f);
            tabSm4.SetBounds(Theme.Px(324), Theme.Px(50), Theme.Px(150), Theme.Px(30));
            tabSm4.Click += delegate { SetTab(3); };
            Controls.Add(tabSm4);

            tabSites = new RButton(); tabSites.Text = "网址快贴"; tabSites.Icon = "globe"; tabSites.IconLeftOfText = true; tabSites.IconScale = 0.54f; tabSites.Kind = BtnKind.Subtle; tabSites.Font = Theme.F(9.5f);
            tabSites.SetBounds(Theme.Px(324), Theme.Px(50), Theme.Px(134), Theme.Px(30));
            tabSites.Click += delegate { SetTab(4); };
            Controls.Add(tabSites);

            // 非首屏页面由 SetTab 首次打开时再创建；这里只建页面外壳

            searchBox = new InputBox(false);
            searchBox.Placeholder = "搜索标题、关键字或内容，空格分隔多个词…";
            searchBox.SetBounds(Theme.Px(24), Theme.Px(88), Theme.Px(600), Theme.Px(38));
            searchBox.Box.HintWhenFocused = true;
            searchBox.BackColor = Theme.Bg;
            searchBox.ShowClear = true;
            searchBox.Box.TextChanged += delegate { ScheduleSearch(); };
            // 单行 HintBox 的 Esc 被 WndProc 吞掉，只发 SpecialKey，走 KeyDown 永远收不到
            searchBox.Box.SpecialKey += delegate(Keys k)
            {
                if (k == Keys.Escape && searchBox.Box.TextLength > 0) searchBox.Box.Text = "";
            };
            Controls.Add(searchBox);

            btnMin = new RButton(); btnMin.Text = "—"; btnMin.Kind = BtnKind.Subtle; btnMin.Borderless = true;
            btnMin.SetBounds(Theme.Px(DW) - Theme.Px(122), Theme.Px(14), Theme.Px(34), Theme.Px(30));
            btnMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            Controls.Add(btnMin);

            btnMax = new RButton(); btnMax.Icon = "window-max"; btnMax.IconScale = 0.48f; btnMax.Kind = BtnKind.Subtle; btnMax.Borderless = true;
            btnMax.SetBounds(Theme.Px(DW) - Theme.Px(84), Theme.Px(14), Theme.Px(34), Theme.Px(30));
            btnMax.Click += delegate { ToggleMaximize(); };
            Controls.Add(btnMax);

            // 固定窗口 = 置顶（始终在最前）；再点一次取消。只对当前这次运行有效，不写进设置。
            btnPin = new RButton(); btnPin.Icon = "push-pin-simple"; btnPin.IconScale = 0.52f;
            btnPin.Kind = BtnKind.Subtle; btnPin.Borderless = true;
            btnPin.SetBounds(Theme.Px(DW) - Theme.Px(160), Theme.Px(14), Theme.Px(34), Theme.Px(30));
            btnPin.Click += delegate { SetPinned(!pinned); };
            Controls.Add(btnPin);

            btnClose = new RButton(); btnClose.Text = "✕"; btnClose.Kind = BtnKind.Subtle; btnClose.Borderless = true;
            btnClose.SetBounds(Theme.Px(DW) - Theme.Px(46), Theme.Px(14), Theme.Px(34), Theme.Px(30));
            btnClose.Click += delegate { Hide(); };
            Controls.Add(btnClose);

            // ---- 左：分组
            leftP = MkPanel();
            Controls.Add(leftP);

            Label gl = MkLabel("分组列表", 9.5f, Theme.Dim, false);
            gl.SetBounds(Theme.Px(16), Theme.Px(12), Theme.Px(140), Theme.Px(24));
            leftP.Controls.Add(gl);

            btnAdd = new RButton(); btnAdd.Icon = "plus"; btnAdd.IconScale = 0.5f; btnAdd.Kind = BtnKind.Subtle; btnAdd.Borderless = true; btnAdd.OnCard = true; btnAdd.Radius = Theme.Px(8);
            btnAdd.SetBounds(Theme.Px(250) - Theme.Px(54), Theme.Px(12), Theme.Px(32), Theme.Px(28));
            btnAdd.Click += delegate { AddGroup(); };
            leftP.Controls.Add(btnAdd);

            btnDelGroup = new RButton(); btnDelGroup.Icon = "minus"; btnDelGroup.IconScale = 0.5f; btnDelGroup.Kind = BtnKind.Subtle; btnDelGroup.Borderless = true; btnDelGroup.OnCard = true; btnDelGroup.Radius = Theme.Px(8);
            btnDelGroup.SetBounds(Theme.Px(250) - Theme.Px(90), Theme.Px(12), Theme.Px(32), Theme.Px(28));
            btnDelGroup.Click += delegate { DeleteSelectedGroup(); };
            leftP.Controls.Add(btnDelGroup);

            groupList = new GroupFlatList();
            groupList.SetBounds(Theme.Px(8), Theme.Px(44), Theme.Px(234), Theme.Px(400));
            groupList.SelectedIndexChanged += delegate { OnGroupChanged(); };
            groupList.Dropped += GroupDropped;
            groupList.DropHoverChanged += GroupDropHoverChanged;
            groupList.MouseUp += GroupListMouseUp;
            groupList.Reorderable = true;
            groupList.Reordered += delegate (int from, int to)
            {
                // 前两项是「全部片段」「未分组」，不参与排序
                int a = from - 2, b = to - 2;
                if (a < 0 || b < 0) return;
                if (a >= Store.GroupList.Count || b > Store.GroupList.Count) return;
                string moved = Store.GroupList[a];
                Store.GroupList.RemoveAt(a);
                // to == Items.Count 表示拖到分组列表末尾；移除后长度少 1，夹到末尾
                if (b > Store.GroupList.Count) b = Store.GroupList.Count;
                Store.GroupList.Insert(b, moved);
                Store.Save();
                ReloadAll();
            };
            leftP.Controls.Add(groupList);

            groupHint = MkLabel("* 列表内鼠标右键查看更多操作；按住鼠标左键可进行排序、拖动到分组。", 10.2f, Theme.Dim2, false);
            Controls.Add(groupHint);

            // ---- 右：表格
            rightP = MkPanel();
            Controls.Add(rightP);

            table = new SnippetTable();
            table.SetBounds(Theme.Px(10), Theme.Px(10), Theme.Px(600), Theme.Px(400));
            table.SelectionChanged += delegate { UpdateButtons(); };
            table.Toggled += delegate { Store.Save(); App.ApplySnippetHotkeys(); };
            table.EditRequested += delegate { EditSelected(); };
            table.InsertRequested += delegate { InsertSelected(); };
            table.Reordered += delegate (int from, int to)
            {
                if (from < 0 || from >= table.Rows.Count || to < 0 || to > table.Rows.Count) return;
                // 多选拖动：把勾选的行作为一个整体按 Store 顺序搬到落点
                List<Snippet> moving = table.CheckedRows();
                if (moving.Count == 0 || moving.IndexOf(table.Rows[from]) < 0)
                    moving = new List<Snippet> { table.Rows[from] };
                Snippet target = to < table.Rows.Count ? table.Rows[to] : null;
                if (target != null && moving.IndexOf(target) >= 0) return;
                List<Snippet> ordered = new List<Snippet>();
                for (int i = 0; i < Store.Snippets.Count; i++)
                    if (moving.IndexOf(Store.Snippets[i]) >= 0) ordered.Add(Store.Snippets[i]);
                if (ordered.Count == 0) return;
                bool downward = to > from;
                int insert;
                if (target == null) insert = Store.Snippets.Count - ordered.Count;
                else
                {
                    int ib0 = Store.Snippets.IndexOf(target);
                    if (ib0 < 0) return;
                    int before = 0;
                    for (int i = 0; i < ordered.Count; i++)
                        if (Store.Snippets.IndexOf(ordered[i]) < ib0) before++;
                    int ib = ib0 - before;
                    // 方向只看表格拖动方向：向下放到目标行之后，向上放到目标行之前
                    insert = downward ? ib + 1 : ib;
                }
                for (int i = 0; i < ordered.Count; i++) Store.Snippets.Remove(ordered[i]);
                if (insert < 0) insert = 0;
                if (insert > Store.Snippets.Count) insert = Store.Snippets.Count;
                for (int i = 0; i < ordered.Count; i++) Store.Snippets.Insert(insert + i, ordered[i]);
                Store.Save();
                ReloadAll();
            };
            table.MouseUp += TableMouseUp;
            rightP.Controls.Add(table);

            // ---- 底栏
            pathLabel = MkLabel("", 8.4f, Theme.Dim2, false);
            pathLabel.SetBounds(Theme.Px(24), Theme.Px(DH) - Theme.Px(38), Theme.Px(480), Theme.Px(22));
            Controls.Add(pathLabel);

            btnNew = new RButton(); btnNew.Text = ""; btnNew.Icon = "plus"; btnNew.IconScale = 0.6f; btnNew.Kind = BtnKind.Primary;
            btnNew.SetBounds(Theme.Px(DW) - Theme.Px(390), Theme.Px(DH) - Theme.Px(44), Theme.Px(112), Theme.Px(34));
            btnNew.Click += delegate { if (activeTab == 4) { if (sitesPage != null) sitesPage.AddSiteAction(); } else NewSnippet(); };
            Controls.Add(btnNew);

            btnDelSnippet = new RButton(); btnDelSnippet.Text = ""; btnDelSnippet.Icon = "trash"; btnDelSnippet.IconScale = 0.55f; btnDelSnippet.Kind = BtnKind.DangerOutline; btnDelSnippet.Font = Theme.F(9.5f);
            btnDelSnippet.SetBounds(Theme.Px(DW) - Theme.Px(492), Theme.Px(DH) - Theme.Px(44), Theme.Px(92), Theme.Px(34));
            btnDelSnippet.Click += delegate { if (activeTab == 4) { if (sitesPage != null) sitesPage.DeleteSelectedAction(); } else DeleteSelected(); };
            Controls.Add(btnDelSnippet);

            btnExport = new RButton(); btnExport.Text = ""; btnExport.Icon = "export"; btnExport.IconScale = 0.55f;
            btnExport.SetBounds(Theme.Px(DW) - Theme.Px(270), Theme.Px(DH) - Theme.Px(44), Theme.Px(72), Theme.Px(34));
            btnExport.Click += delegate { if (activeTab == 4 && sitesPage != null) sitesPage.ShowExportMenu(btnExport); };
            Controls.Add(btnExport);

            btnImport = new RButton(); btnImport.Text = ""; btnImport.Icon = "Import"; btnImport.IconScale = 0.55f;
            btnImport.SetBounds(Theme.Px(DW) - Theme.Px(192), Theme.Px(DH) - Theme.Px(44), Theme.Px(72), Theme.Px(34));
            btnImport.Click += delegate { if (activeTab == 4 && sitesPage != null) sitesPage.ShowImportMenu(btnImport); };
            Controls.Add(btnImport);

            btnSettings = new RButton(); btnSettings.Text = ""; btnSettings.Icon = "Settings"; btnSettings.IconScale = 0.55f;
            btnSettings.SetBounds(Theme.Px(DW) - Theme.Px(114), Theme.Px(DH) - Theme.Px(44), Theme.Px(72), Theme.Px(34));
            btnSettings.Click += delegate { App.ShowSettings(this); };
            Controls.Add(btnSettings);

            tips = new ToolTip();
            tips.InitialDelay = 400;
            tips.SetToolTip(btnNew, "新建片段");
            tips.SetToolTip(btnDelSnippet, "删除选中的片段");
            tips.SetToolTip(btnExport, "导出网址书签（HTML）");
            tips.SetToolTip(btnImport, "导入网址书签（HTML）");
            tips.SetToolTip(btnSettings, "设置");
            tips.SetToolTip(tabLib, "文本快贴");
            tips.SetToolTip(tabSm4, "SM4 加解密");
            tips.SetToolTip(tabJson, "JSON 格式化");
            tips.SetToolTip(tabSites, "网址快贴");
            tips.SetToolTip(btnPin, "固定窗口置顶");
            tips.SetToolTip(btnMin, "最小化");
            tips.SetToolTip(btnMax, "最大化");
            tips.SetToolTip(btnClose, "关闭");

            btnPin.BringToFront();
            btnMin.BringToFront();
            btnMax.BringToFront();
            btnClose.BringToFront();
        }

        /// <summary>非首屏页面首次打开时才创建，避免启动时一次性构造所有页。</summary>
        void EnsurePage(int i)
        {
            if (i == 1 && jsonPage == null)
            {
                Stopwatch sw = Stopwatch.StartNew();
                jsonPage = new JsonPage();
                jsonPage.Visible = false;
                Controls.Add(jsonPage);
                Log.W("page created json +" + sw.ElapsedMilliseconds + "ms");
            }
            else if (i == 2 && clipPage == null)
            {
                Stopwatch sw = Stopwatch.StartNew();
                clipPage = new ClipPage();
                clipPage.Visible = false;
                clipPage.PasteRequested += delegate(ClipItem it) { return App.Instance != null && App.Instance.PasteClipFromPage(it); };
                Controls.Add(clipPage);
                Log.W("page created clip +" + sw.ElapsedMilliseconds + "ms");
            }
            else if (i == 3 && sm4Page == null)
            {
                Stopwatch sw = Stopwatch.StartNew();
                sm4Page = new Sm4Page();
                sm4Page.Visible = false;
                Controls.Add(sm4Page);
                Log.W("page created sm4 +" + sw.ElapsedMilliseconds + "ms");
            }
            else if (i == 4 && sitesPage == null)
            {
                Stopwatch sw = Stopwatch.StartNew();
                sitesPage = new SitesPage();
                sitesPage.Visible = false;
                Controls.Add(sitesPage);
                Log.W("page created sites +" + sw.ElapsedMilliseconds + "ms");
            }
            if (i >= 1 && i <= 4) LayoutJsonPage();
        }

        void LayoutPanels()
        {
            if (leftP == null || rightP == null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            int top = Theme.Px(146), foot = Theme.Px(80);
            int contentH = h - top - foot;
            int leftW = Theme.Px(210);
            int gap = Theme.Px(14);

            leftP.SetBounds(Theme.Px(24), top, leftW, contentH);
            int rx = Theme.Px(24) + leftW + gap;
            rightP.SetBounds(rx, top, w - rx - Theme.Px(24), contentH);

            groupList.SetBounds(Theme.Px(8), Theme.Px(44), leftW - Theme.Px(16), contentH - Theme.Px(52));
            btnAdd.SetBounds(leftW - Theme.Px(44), Theme.Px(12), Theme.Px(28), Theme.Px(26));
            btnDelGroup.SetBounds(leftW - Theme.Px(76), Theme.Px(12), Theme.Px(28), Theme.Px(26));

            table.SetBounds(Theme.Px(10), Theme.Px(10), rightP.Width - Theme.Px(20), contentH - Theme.Px(20));
            if (groupHint != null)
            {
                groupHint.SetBounds(leftP.Left, leftP.Bottom + Theme.Px(2), Math.Max(leftW, TextRenderer.MeasureText(groupHint.Text, groupHint.Font).Width + Theme.Px(8)), Theme.Px(18));
                groupHint.Visible = activeTab == 0;
                groupHint.BringToFront();
            }

            searchBox.SetBounds(Theme.Px(24), Theme.Px(98), Math.Max(Theme.Px(200), w - Theme.Px(48)), Theme.Px(38));
            btnPin.Left = w - Theme.Px(160); btnPin.Top = Theme.Px(14);
            btnMin.Left = w - Theme.Px(122); btnMin.Top = Theme.Px(14);
            btnMax.Left = w - Theme.Px(84); btnMax.Top = Theme.Px(14);
            btnClose.Left = w - Theme.Px(46); btnClose.Top = Theme.Px(14);

            // 底栏右侧按钮：按当前页实际显示的按钮从右往左紧挨着排，隐藏的导出/导入不再留空位
            LayoutBottomButtons();

            LayoutJsonPage();
            tabLib.BringToFront(); tabJson.BringToFront(); tabClip.BringToFront(); tabSm4.BringToFront(); tabSites.BringToFront();
            UpdateButtons();
        }

        /// <summary>底栏按钮布局：按当前页可见按钮从右往左紧排，文本快贴页隐藏导入导出后新增/删除自动右移。</summary>
        void LayoutBottomButtons()
        {
            if (btnSettings == null || btnNew == null || btnDelSnippet == null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            int bh = Theme.Px(34), by2 = h - Theme.Px(44), gap2 = Theme.Px(8);
            int fx = w - Theme.Px(24);
            int bw = Theme.Px(46), dw = Theme.Px(46), nw = Theme.Px(46);
            btnSettings.SetBounds(fx - bw, by2, bw, bh);
            fx -= bw + gap2;
            if (activeTab == 4)
            {
                if (btnImport != null) { btnImport.SetBounds(fx - bw, by2, bw, bh); fx -= bw + gap2; }
                if (btnExport != null) { btnExport.SetBounds(fx - bw, by2, bw, bh); fx -= bw + gap2; }
            }
            btnDelSnippet.SetBounds(fx - dw, by2, dw, bh);
            fx -= dw + gap2;
            btnNew.SetBounds(fx - nw, by2, nw, bh);
            int leftEdge = fx - nw;
            countRect = new Rectangle(fx - nw - Theme.Px(96), by2, Theme.Px(88), bh);
            if (pathLabel != null) pathLabel.SetBounds(Theme.Px(24), h - Theme.Px(38), Math.Max(Theme.Px(120), leftEdge - Theme.Px(44)), Theme.Px(22));
            btnNew.BringToFront(); btnDelSnippet.BringToFront();
            if (btnExport != null) btnExport.BringToFront();
            if (btnImport != null) btnImport.BringToFront();
            btnSettings.BringToFront();
        }

        /// <summary>0 = 文本快贴，1 = JSON 格式化。两边共用同一个窗口和底栏。</summary>
        /// <summary>退出前把各页防抖中的改动落盘（ExitThread 会直接掐掉定时器）。</summary>
        public void FlushBeforeExit()
        {
            try { if (jsonPage != null) jsonPage.FlushPending(); } catch { }
            try { if (sm4Page != null) sm4Page.FlushPending(); } catch { }
            try { ClipStore.Flush(); } catch { }   // 剪贴板历史是延迟写的，退出前必须补上
            try { if (Achievements.I != null) Achievements.I.Save(true); } catch { }
        }

        bool showTabRequested;
        public void ShowTab(int i)
        {
            showTabRequested = true;
            if (!TabEnabledByIndex(i)) i = FirstEnabledTab();
            SetTab(i);
        }

        int TabIndexByKey(string k)
        {
            if (k == "json") return 1;
            if (k == "clip") return 2;
            if (k == "lib") return 0;
            if (k == "sm4") return 3;
            if (k == "sites") return 4;
            return -1;
        }

        RButton TabButtonByIndex(int i)
        {
            if (i == 0) return tabLib;
            if (i == 1) return tabJson;
            if (i == 2) return tabClip;
            if (i == 3) return tabSm4;
            if (i == 4) return tabSites;
            return null;
        }

        public bool TabEnabledByIndex(int i)
        {
            if (Store == null) return true;
            if (i == 0) return Store.TabLib;
            if (i == 1) return Store.TabJson;
            if (i == 2) return Store.TabClip;
            if (i == 3) return Store.TabSm4;
            if (i == 4) return Store.TabSites;
            return false;
        }

        public int FirstEnabledTab()
        {
            string[] order = (Store == null ? "" : Store.TabOrder).Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string k in order)
            {
                int i = TabIndexByKey(k.Trim());
                if (i >= 0 && TabEnabledByIndex(i)) return i;
            }
            // TabOrder 缺项或写坏时不能硬返回 0：0 号（文本快贴页）可能正是被禁用的那一页
            for (int i = 0; i < 5; i++)
                if (TabEnabledByIndex(i)) return i;
            return 0;
        }

        public void ApplyTabVisibility()
        {
            if (Store == null) return;
            tabJson.Visible = Store.TabJson;
            tabClip.Visible = Store.TabClip;
            tabSites.Visible = Store.TabSites;
            bool anyTab = Store.TabJson || Store.TabClip || Store.TabLib || Store.TabSm4 || Store.TabSites;
            tabLib.Visible = Store.TabLib || !anyTab;   // 数据被外部改坏、一个都不剩时，至少留一个页签可点
            tabSm4.Visible = Store.TabSm4;

            int x = Theme.Px(24);
            string[] order = (Store.TabOrder ?? "").Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string key in order)
            {
                int ti = TabIndexByKey(key.Trim());
                if (ti < 0) continue;
                RButton b = TabButtonByIndex(ti);
                if (!TabEnabledByIndex(ti)) continue;
                int w = (ti == 1 || ti == 0 || ti == 3) ? Theme.Px(150) : Theme.Px(134);
                b.SetBounds(x, Theme.Px(50), w, Theme.Px(30));
                x += w + Theme.Px(8);
            }

            if (!TabEnabledByIndex(activeTab)) SetTab(FirstEnabledTab());
        }

        bool pinned;
        bool lastMaximized;       // 收进托盘前是不是最大化，重新打开时恢复
        bool minimizedFromMax;

        /// <summary>取出并清掉「最小化前是最大化」标记，供重新打开主窗时恢复最大化。</summary>
        public bool TakeMinimizedFromMax()
        {
            bool v = minimizedFromMax;
            minimizedFromMax = false;
            return v;
        }

        void ToggleMaximize()
        {
            if (!IsHandleCreated || IsDisposed) return;
            WindowState = WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
        }

        void UpdateMaxButton()
        {
            if (btnMax == null) return;
            bool max = WindowState == FormWindowState.Maximized;
            string want = max ? "window-restore" : "window-max";
            if (btnMax.Icon != want) { btnMax.Icon = want; btnMax.Invalidate(); }
            if (tips != null) tips.SetToolTip(btnMax, max ? "还原" : "最大化");
        }

        /// <summary>固定窗口 = 置顶；图标颜色跟着变，再点一次取消。仅本次运行有效。</summary>
        /// <summary>置顶状态下弹模态窗：先临时取消置顶，弹完再恢复。
        /// 否则置顶的主窗会把非置顶的模态子窗压在下面，界面看起来像卡死。</summary>
        internal DialogResult ShowOwned(Form d)
        {
            bool repin = TopMost;
            if (repin) TopMost = false;
            try { return d.ShowDialog(this); }
            finally { if (repin && !IsDisposed) TopMost = true; }
        }
        void SetPinned(bool on)
        {
            pinned = on;
            TopMost = on;
            btnPin.IconColorOverride = on ? Theme.Accent : Color.Empty;   // 图标本身变色，肉眼能看出固定状态
            btnPin.Invalidate();
            if (tips != null) tips.SetToolTip(btnPin, on ? "取消固定" : "固定窗口置顶");
        }

        void SetTab(int i)
        {
            // 切页时把输入框焦点收回来，免得留在看不见的页面上（光标还在闪）
            try { if (ActiveControl != null) ActiveControl = null; } catch { }
            activeTab = i;
            EnsurePage(i);
            bool lib = i == 0;
            tabLib.Kind = lib ? BtnKind.Pill : BtnKind.Subtle;
            tabJson.Kind = i == 1 ? BtnKind.Pill : BtnKind.Subtle;
            tabClip.Kind = i == 2 ? BtnKind.Pill : BtnKind.Subtle;
            tabSm4.Kind = i == 3 ? BtnKind.Pill : BtnKind.Subtle;
            tabSites.Kind = i == 4 ? BtnKind.Pill : BtnKind.Subtle;
            tabLib.Invalidate();
            tabJson.Invalidate();
            tabClip.Invalidate();
            tabSm4.Invalidate();
            tabSites.Invalidate();

            if (leftP != null) leftP.Visible = lib;
            if (rightP != null) rightP.Visible = lib;
            if (groupHint != null) { groupHint.Visible = lib; if (lib) groupHint.BringToFront(); }
            if (searchBox != null) searchBox.Visible = lib;
            bool showSites = i == 4;
            if (btnNew != null) btnNew.Visible = lib || showSites;
            if (btnDelSnippet != null) btnDelSnippet.Visible = lib || showSites;
            if (btnExport != null) btnExport.Visible = showSites;
            if (btnImport != null) btnImport.Visible = showSites;
            if (tips != null)
            {
                tips.SetToolTip(btnNew, showSites ? "添加网址" : "新建片段");
                tips.SetToolTip(btnDelSnippet, showSites ? "删除选中的网址" : "删除选中的片段");
                tips.SetToolTip(btnExport, "导出网址书签（HTML）");
                tips.SetToolTip(btnImport, "导入网址书签（HTML）");
            }
            LayoutBottomButtons();
            if (jsonPage != null)
            {
                jsonPage.Visible = i == 1;
                if (i == 1) { jsonPage.BringToFront(); jsonPage.FocusInput(); }
            }
            if (clipPage != null)
            {
                clipPage.Visible = i == 2;
                if (i == 2) { clipPage.BringToFront(); clipPage.Activate(); }
                else clipPage.Deactivate();
            }
            if (sm4Page != null)
            {
                sm4Page.Visible = i == 3;
                if (i == 3) sm4Page.BringToFront();
            }
            if (sitesPage != null)
            {
                sitesPage.Visible = i == 4;
                if (i == 4) { sitesPage.Reload(); sitesPage.BringToFront(); sitesPage.Activate(); }
            }
        }

        /// <summary>JSON 页占用整块内容区，窗口尺寸变化时重新排版。</summary>
        void LayoutJsonPage()
        {
            int top = Theme.Px(96), foot = Theme.Px(54);
            if (jsonPage != null)
                jsonPage.SetBounds(Theme.Px(16), top,
                    ClientSize.Width - Theme.Px(32), ClientSize.Height - top - foot);
            if (clipPage != null)
                clipPage.SetBounds(Theme.Px(16), top,
                    ClientSize.Width - Theme.Px(32), ClientSize.Height - top - foot);
            if (sm4Page != null)
                sm4Page.SetBounds(Theme.Px(16), top,
                    ClientSize.Width - Theme.Px(32), ClientSize.Height - top - foot);
            if (sitesPage != null)
                sitesPage.SetBounds(Theme.Px(16), top,
                    ClientSize.Width - Theme.Px(32), ClientSize.Height - top - foot);
        }
        void UpdateButtons()
        {
            if (btnNew == null) return;
            bool has = table != null && table.SelectedRow != null;
            if (btnDelSnippet != null)
            {
                btnDelSnippet.Kind = BtnKind.DangerOutline;
                btnDelSnippet.Borderless = false;
            }
            if (btnDelGroup != null) btnDelGroup.Enabled = !(filterGroup == null || filterGroup.Length == 0);
        }

        public void ReloadAll()
        {
            string keepGroup = filterGroup;
            FillGroups();
            filterGroup = keepGroup;
            SelectGroupItem();
            FillTable();
            UpdatePathLabel();
        }

        /// <summary>设置页导入完整备份后刷新主界面数据。</summary>
        public void ReloadAfterDataImport()
        {
            ReloadAll();
            if (sitesPage != null) sitesPage.Reload();
            if (clipPage != null && clipPage.Visible) clipPage.Activate();
        }

        void FillGroups()
        {
            groupList.BeginUpdate();
            groupList.Items.Clear();
            groupList.Counts.Clear();
            groupList.Items.Add("全部片段");
            groupList.Counts.Add(Store.Snippets.Count);
            groupList.Items.Add("未分组");
            groupList.Counts.Add(Store.CountInGroup(""));
            List<string> gs = Store.Groups();
            for (int i = 0; i < gs.Count; i++)
            {
                groupList.Items.Add(gs[i]);
                groupList.Counts.Add(Store.CountInGroup(gs[i]));
            }
            groupList.EndUpdate();
        }

        void SelectGroupItem()
        {
            int idx = 0;
            if (filterGroup == "") idx = 1;
            else if (!string.IsNullOrEmpty(filterGroup))
            {
                for (int i = 2; i < groupList.Items.Count; i++)
                    if (Convert.ToString(groupList.Items[i]) == filterGroup) { idx = i; break; }
            }
            if (idx < groupList.Items.Count) groupList.SelectedIndex = idx;
        }

        void OnGroupChanged()
        {
            if (groupList.SelectedIndex < 0) return;
            if (groupList.SelectedIndex == 0) filterGroup = null;
            else if (groupList.SelectedIndex == 1) filterGroup = "";
            else filterGroup = Convert.ToString(groupList.Items[groupList.SelectedIndex]);
            FillTable();
            UpdateButtons();
        }

        void GroupListMouseUp(object sender, MouseEventArgs e)
        {
            int idx = groupList.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Right && idx >= 0)
            {
                ThemedMenu cm = new ThemedMenu();
                if (idx >= 2)
                {
                    string name = Convert.ToString(groupList.Items[idx]);
                    cm.AddItem("重命名分组", delegate { RenameGroup(name); });
                    cm.AddItem("删除分组", delegate { DeleteGroup(name); });
                    cm.AddSep();
                }
                cm.AddItem("新建分组", delegate { AddGroup(); });
                cm.Closed += delegate { try { if (!IsDisposed && IsHandleCreated) BeginInvoke((MethodInvoker)delegate { if (!cm.IsDisposed) cm.Dispose(); }); } catch { } };
                cm.Show(groupList, e.Location);
            }
        }

        void GroupDropHoverChanged(int idx)
        {
            string name = "";
            if (idx == 1) name = "未分组";
            else if (idx >= 2 && idx < groupList.Items.Count)
                name = Convert.ToString(groupList.Items[idx]) ?? "";
            DragStack.SetTarget(name);
        }

        void GroupDropped(int idx, string[] ids)
        {
            if (ids == null || ids.Length == 0 || idx <= 0) return;
            string g = idx == 1 ? "" : Convert.ToString(groupList.Items[idx]);
            List<Snippet> rows = new List<Snippet>();
            for (int k = 0; k < ids.Length; k++)
            {
                for (int i = 0; i < Store.Snippets.Count; i++)
                {
                    if (Store.Snippets[i].Id == ids[k]) { rows.Add(Store.Snippets[i]); break; }
                }
            }
            MoveRowsToGroup(rows, g);
        }

        void MoveRowsToGroup(List<Snippet> rows, string g)
        {
            if (rows == null || rows.Count == 0) return;
            int n = 0;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Group != g) { rows[i].Group = g; n++; }
            string label = g == "" ? "未分组" : g;
            if (n == 0)
            {
                if (App.Instance != null) App.Instance.Balloon("这些片段已经在「" + label + "」里了");
                return;
            }
            Store.Save();
            FillGroups();
            FillTable();
            TableChanged();
            if (App.Instance != null) App.Instance.Balloon("已移动 " + n + " 个片段到「" + label + "」");
        }
        void TableMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            // 只对真正点在行上的右键弹菜单：点在表头/空白处时不弹，
            // 否则菜单里的"删除"作用在上一次选中的行上，很容易误删。
            List<Snippet> checkedBefore = table.CheckedRows();
            if (!table.SelectAt(e.Y)) return;
            Snippet clicked = table.SelectedRow;
            if (clicked == null) return;
            // 和网址快贴一致：右键落在已勾选的行内保留批量菜单；
            // 右键未勾选的行则清掉旧勾选，所有菜单项统一作用于右键的这一行。
            bool clickedChecked = checkedBefore.Contains(clicked);
            if (!clickedChecked) table.ClearChecked();
            List<Snippet> checkedNow = clickedChecked ? table.CheckedRows() : new List<Snippet>();
            bool batch = clickedChecked && checkedNow.Count > 1 && checkedNow.Contains(clicked);
            List<Snippet> targets = new List<Snippet>();
            if (batch) targets.AddRange(checkedNow);
            else targets.Add(clicked);
            ThemedMenu cm = BuildRowMenu(targets, batch);
            cm.Closed += delegate { try { if (!IsDisposed && IsHandleCreated) BeginInvoke((MethodInvoker)delegate { if (!cm.IsDisposed) cm.Dispose(); }); } catch { } };
            cm.Show(table, e.Location);
        }

        /// <summary>片段行右键菜单（无参重载保留给测试：按当前选中与勾选状态推导）。</summary>
        ThemedMenu BuildRowMenu()
        {
            Snippet s = table.SelectedRow;
            List<Snippet> checkedRows = table.CheckedRows();
            bool batch = s != null && checkedRows.Count > 1 && checkedRows.Contains(s);
            List<Snippet> targets = new List<Snippet>();
            if (batch) targets.AddRange(checkedRows);
            else if (s != null) targets.Add(s);
            return BuildRowMenu(targets, batch);
        }

        /// <summary>片段行右键菜单：抽取出来便于测试与以后“收藏网址”页复用。</summary>
        ThemedMenu BuildRowMenu(List<Snippet> targets, bool batch)
        {
            if (targets == null) targets = new List<Snippet>();
            ThemedMenu cm = new ThemedMenu();
            cm.AddItem("编辑", delegate { EditSelected(); });
            cm.AddItem("复制一份", delegate { DupSelected(); });
            cm.AddItem("插入到光标处", delegate { InsertSelected(); });
            cm.AddSep();
            // 分组多时平铺会很长，收进二级菜单
            ToolStripMenuItem moveTo = cm.AddSub(batch ? "移动所选 (" + targets.Count + ") 到分组" : "移动到分组");
            List<Snippet> moveTargets = new List<Snippet>(targets);
            cm.AddSubItem(moveTo, "未分组", delegate { MoveRowsToGroup(moveTargets, ""); });
            List<string> gs = Store.Groups();
            for (int i = 0; i < gs.Count; i++)
            {
                string gname = gs[i];
                cm.AddSubItem(moveTo, gname, delegate { MoveRowsToGroup(moveTargets, gname); });
            }
            cm.AddSep();
            List<Snippet> deleteTargets = new List<Snippet>(targets);
            bool deleteBatch = batch;
            cm.AddItem(batch ? "删除所选 (" + targets.Count + ")" : "删除", delegate { DeleteRows(deleteTargets, deleteBatch); });
            return cm;
        }

        void DeleteRows(List<Snippet> rows, bool batch)
        {
            if (rows == null || rows.Count == 0) return;
            string msg = batch
                ? "确定删除勾选的 " + rows.Count + " 个片段？删除后无法恢复。"
                : "确定删除「" + rows[0].Title + "」？删除后无法恢复。";
            if (!ConfirmForm.Delete(this, "删除片段", msg)) return;
            for (int i = 0; i < rows.Count; i++) Store.Snippets.Remove(rows[i]);
            Store.Save();
            App.ApplySnippetHotkeys();
            if (batch) table.ClearChecked();
            ReloadAll();
            TableChanged();
        }

        void AddGroup()
        {
            using (PromptDialog d = new PromptDialog("新建分组名称", "", 5, "分组的名称，最多不超过 5 个字符。"))
            {
                if (ShowOwned(d) != DialogResult.OK) return;
                string name = d.Value.Trim();
                if (name.Length == 0)
                {
                    ConfirmForm.Tell(this, "分组名不能为空", "给分组起个名字再保存。");
                    return;
                }
                // 「全部片段」「未分组」是左栏的固定项，不能被当成真分组名占用
                if (name == "全部片段" || name == "未分组")
                {
                    ConfirmForm.Tell(this, "这个名称不能用", "「全部片段」和「未分组」是左栏的固定项，换个名字吧。");
                    return;
                }
                if (Store.GroupList.Contains(name))
                {
                    ConfirmForm.Tell(this, "分组名重复了", "已经有叫「" + name + "」的分组了，直接帮你切过去。");
                    filterGroup = name;
                    ReloadAll();
                    return;
                }
                // 分组是一等对象：只加名字，不建空片段
                Store.GroupList.Add(name);
                Store.Save();
                filterGroup = name;
                ReloadAll();
            }
        }

        void RenameGroup(string oldName)
        {
            using (PromptDialog d = new PromptDialog("重命名分组", oldName, 5, "分组的名称，最多不超过 5 个字符。"))
            {
                if (ShowOwned(d) != DialogResult.OK) return;
                string name = d.Value.Trim();
                if (name.Length == 0)
                {
                    ConfirmForm.Tell(this, "分组名不能为空", "给分组起个名字再保存。");
                    return;
                }
                if (name == "全部片段" || name == "未分组")
                {
                    ConfirmForm.Tell(this, "这个名称不能用", "「全部片段」和「未分组」是左栏的固定项，换个名字吧。");
                    return;
                }
                if (name != oldName && Store.GroupList.Contains(name))
                {
                    // 以前这里直接 return，对话框关掉像是改名成功了；
                    // 现在提示重复并保留原分组名，用户能明白没改成功。
                    ConfirmForm.Tell(this, "分组名重复了", "已经有叫「" + name + "」的分组了，换一个名字吧。");
                    return;
                }
                int gi = Store.GroupList.IndexOf(oldName);
                if (gi >= 0) Store.GroupList[gi] = name;
                else Store.GroupList.Add(name);
                for (int i = 0; i < Store.Snippets.Count; i++)
                    if (Store.Snippets[i].Group == oldName) Store.Snippets[i].Group = name;
                if (filterGroup == oldName) filterGroup = name;
                Store.Save();
                ReloadAll();
            }
        }

        void DeleteGroup(string name)
        {
            int n = Store.CountInGroup(name);
            if (n > 0)
            {
                // 有片段时不级联删除：给一个「移到未分组」的出口，其余情况直接拦下
                using (ConfirmForm d = new ConfirmForm("无法删除分组",
                    "分组「" + name + "」下还有 " + n + " 个片段。请先删除这些片段，或把它们移到「未分组」，然后再删除分组。",
                    "移到未分组", false, true, "知道了"))
                {
                    if (ShowOwned(d) != DialogResult.OK) return;
                }
                for (int i = 0; i < Store.Snippets.Count; i++)
                    if (Store.Snippets[i].Group == name) Store.Snippets[i].Group = "";
                Store.Save();
                ReloadAll();
                return;
            }
            if (!ConfirmForm.Delete(this, "删除分组", "「" + name + "」将被删除。")) return;
            Store.GroupList.Remove(name);
            if (filterGroup == name) filterGroup = null;
            Store.Save();
            ReloadAll();
        }

        List<Snippet> VisibleSnippets()
        {
            // 注意：不能用 Store.Search——它会把「停用」的片段过滤掉，
            // 而管理界面必须能看到停用片段才能把它们重新打开。
            string q = searchBox.Box.Text.Trim();
            string[] terms = Store.SplitSearchTerms(q);
            List<Snippet> shown = new List<Snippet>();
            for (int i = 0; i < Store.Snippets.Count; i++)
            {
                Snippet s = Store.Snippets[i];
                string g = s.Group == null ? "" : s.Group;
                if (filterGroup == null) { }
                else if (filterGroup == "" && g.Length != 0) continue;
                else if (filterGroup != "" && g != filterGroup) continue;
                if (terms.Length > 0)
                {
                    // 空格分隔多个关键词时全部命中才显示；别拼大串再 ToLower，正文长时每敲一个字会卡
                    if (!Store.ContainsAllTerms(terms, s.Title, s.Keywords, s.Content)) continue;
                }
                shown.Add(s);
            }
            return shown;
        }

        void UpdatePathLabel()
        {
            if (pathLabel == null) return;
            string head = "";
            pathLabel.Text = head + "数据文件：" + Store.DataPath + "   ·   " + App.BuildTag + "   ·   Ctrl+K 全局搜索";
        }

        void ScheduleSearch()
        {
            // 大数据量时等输入停顿再筛选，避免每敲一个字都把整张表重算一遍。
            if (Store == null || Store.Snippets.Count < SearchDebounceThreshold || searchBox.Box.TextLength == 0)
            {
                if (searchDelay != null) searchDelay.Stop();
                FillTable();
                return;
            }
            if (searchDelay == null)
            {
                searchDelay = new Timer();
                searchDelay.Interval = SearchDebounceMs;
                searchDelay.Tick += delegate { searchDelay.Stop(); if (!IsDisposed) FillTable(); };
            }
            searchDelay.Stop();
            searchDelay.Start();
        }

        void FillTable()
        {
            Snippet sel = table.SelectedRow;
            List<Snippet> rows = VisibleSnippets();
            table.SetRows(rows, sel == null ? null : sel.Id);
            table.EmptyText = rows.Count == 0 && searchBox.Box.Text.Trim().Length > 0
                ? "没有找到匹配的片段，试试减少关键词或按 Esc 清空搜索"
                : "这里还没有片段，点右下角「新建片段」开始";
            table.TotalCount = rows.Count;
            tableCount = rows.Count;
            UpdatePathLabel();
            Invalidate(countRect);
        }

        void NewSnippet()
        {
            Snippet s = new Snippet();
            s.Id = Guid.NewGuid().ToString("N");
            s.Group = filterGroup == null ? "" : filterGroup;
            s.Enabled = true;
            s.PasteMode = 0;   // 新建片段默认 Ctrl+V，需要其它方式在片段编辑里单独选
            using (SnippetDialog d = new SnippetDialog(s, true, Store.Groups()))
            {
                if (ShowOwned(d) != DialogResult.OK) return;
                Store.Snippets.Add(s);
                Store.Save();
                App.ApplySnippetHotkeys();
            }
            ReloadAll();
            table.SelectRow(s);
            TableChanged();
        }

        void EditSelected()
        {
            Snippet s = table.SelectedRow;
            if (s == null) { NewSnippet(); return; }
            using (SnippetDialog d = new SnippetDialog(s, false, Store.Groups()))
            {
                if (ShowOwned(d) != DialogResult.OK) return;
                Store.Save();
                App.ApplySnippetHotkeys();
            }
            ReloadAll();
            table.SelectRow(s);
            TableChanged();
        }

        public static string MakeCopyTitle(string title)
        {
            string baseTitle = (title == null ? "" : title).Trim();
            const string dupSuffix = " 副本";
            int titleMax = SnippetDialog.MaxTitleLen;
            if (baseTitle.Length + dupSuffix.Length > titleMax)
                baseTitle = TextUtil.Cut(baseTitle, Math.Max(0, titleMax - dupSuffix.Length));
            return baseTitle + dupSuffix;
        }

        void DupSelected()
        {
            Snippet s = table.SelectedRow;
            if (s == null) return;
            Snippet c = new Snippet();
            c.Id = Guid.NewGuid().ToString("N");
            // 副本不沿用原片段的标题后缀超限、关键字也要清空：关键字在库里必须唯一，
            // 照抄会让两条片段互相冲突（搜索同时命中两条，编辑副本保存时还会被“关键字重复了”拦下）。
            c.Title = MakeCopyTitle(s.Title);
            c.Keywords = "";
            c.Content = s.Content;
            c.Group = s.Group;
            c.Enabled = s.Enabled;
            c.PasteMode = s.PasteMode;
            c.EnterAfter = s.EnterAfter;
            c.ClipAction = s.ClipAction;
            c.Created = DateTime.Now;
            Store.Snippets.Add(c);
            Store.Save();
            App.ApplySnippetHotkeys();
            ReloadAll();
            table.SelectRow(c);
            TableChanged();
        }

        void DeleteSelectedGroup()
        {
            if (filterGroup == null || filterGroup.Length == 0)
            {
                ConfirmForm.Tell(this, "无法删除",
                    "请先在左侧选中一个分组。「全部片段」和「未分组」是固定项，不能删除。");
                return;
            }
            DeleteGroup(filterGroup);
        }

        void DeleteSelected()
        {
            List<Snippet> batch = table == null ? null : table.CheckedRows();
            if (batch != null && batch.Count > 0)
            {
                DeleteRows(batch, true);
                return;
            }

            Snippet s = table.SelectedRow;
            if (s == null)
            {
                // 以前这里直接 return：点删除按钮什么都不发生，用户以为按钮坏了。
                // 用和「删除片段」同一套确认弹层提示，不走右下角气泡。
                ConfirmForm.Tell(this, "还没选择片段", "请至少选择一条片段再删除。");
                table.Focus();
                return;
            }
            DeleteRows(new List<Snippet> { s }, false);
        }

        void InsertSelected()
        {
            Snippet s = table.SelectedRow;
            if (s == null) return;
            if (App.Instance == null) return;
            Hide();
            App.Instance.InsertSnippet(s);
        }

        void TableChanged()
        {
            if (DataChanged != null) DataChanged(this, EventArgs.Empty);
        }

        void Export()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "QuickSnip 数据 (*.json)|*.json";
                d.FileName = "QuickSnip-" + DateTime.Now.ToString("yyyyMMdd") + ".json";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Store.ExportTo(d.FileName);
                    ConfirmForm.Tell(this, "QuickSnip", "已导出 " + Store.Snippets.Count + " 条片段到：\n" + d.FileName);
                }
                catch (Exception ex) { ConfirmForm.Tell(this, "QuickSnip", "导出失败：" + ex.Message); }
            }
        }

        void Import()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                // 整份备份会被一次性读进内存再解析；几 MB 以上既慢又容易把界面卡死
                long size = 0;
                try { size = new System.IO.FileInfo(d.FileName).Length; } catch { }
                if (size > 4L * 1024 * 1024)
                {
                    ConfirmForm.Tell(this, "QuickSnip", "这个备份文件有 " + (size / 1024 / 1024) + " MB，超过 4 MB 上限，请先拆分或精简后再导入。");
                    return;
                }
                try
                {
                    int added = Store.ImportMerge(d.FileName);
                    ReloadAll();
                    TableChanged();
                    // 导入的片段可能带着专属热键，必须重新注册一次；
                    // 以前只有"编辑/新建/启用"这些路径会调，导入后要等重启才生效。
                    App.ApplySnippetHotkeys();
                    ConfirmForm.Tell(this, "QuickSnip", "已导入 " + added + " 条片段。");
                }
                catch (Exception ex) { ConfirmForm.Tell(this, "QuickSnip", "导入失败：" + ex.Message); }
            }
        }

        void OpenGlobalSearch()
        {
            GlobalSearchHit picked = null;
            using (GlobalSearchForm d = new GlobalSearchForm(Store))
            {
                if (d.ShowDialog(this) == DialogResult.OK) picked = d.Picked;
            }
            if (picked == null) return;
            if (picked.Kind == 0)
            {
                FocusSnippetById(picked.Id);
            }
            else if (picked.Kind == 1)
            {
                SiteItem site = null;
                SitesStore sites = SitesStore.I;
                if (sites != null && sites.Sites != null)
                    for (int i = 0; i < sites.Sites.Count; i++)
                        if (sites.Sites[i] != null && sites.Sites[i].Id == picked.Id) { site = sites.Sites[i]; break; }
                if (site != null)
                {
                    if (!SitesStore.OpenSite(site))
                        ConfirmForm.Tell(this, "打开失败", "打开失败，请检查网址或浏览器设置。");
                    else if (!string.IsNullOrEmpty(SitesStore.LastOpenWarning) && App.Instance != null)
                        App.Instance.Balloon(SitesStore.LastOpenWarning);
                }
            }
            else if (picked.Kind == 2)
            {
                DateTime prevWatch = DateTime.MinValue;
                bool watchSuppressed = false;
                try
                {
                    if (App.Instance != null) { prevWatch = App.Instance.SuppressClipboardWatch(); watchSuppressed = true; }
                    ClipboardText.Set(picked.Content ?? "");
                    watchSuppressed = false;
                    // 选中收藏文本同样要取消之前的“插入后自动还原剪贴板”，否则还原定时器到点可能覆盖刚复制的文本
                    if (App.Instance != null) App.Instance.CancelPendingClipboardRestore();
                    // 和从剪贴板页/悬浮窗复制一样：刷新使用时间并置顶，也计入剪贴板使用成就
                    ClipStore.TouchPinnedText(picked.Id, picked.Content ?? "");
                    if (Achievements.I != null) Achievements.I.Bump("clip", picked.Content ?? "");
                    if (App.Instance != null) App.Instance.Balloon("已复制到剪贴板，按 Ctrl+V 粘贴。");
                }
                catch (Exception ex)
                {
                    if (watchSuppressed && App.Instance != null) App.Instance.RestoreClipboardWatchSuppression(prevWatch);
                    Log.W("global search copy failed: " + ex.Message);
                    ConfirmForm.Tell(this, "复制失败", "复制失败：" + ex.Message);
                }
            }
        }

        /// <summary>全局搜索选中片段后：清空筛选、切回文本快贴页并定位到该片段。</summary>
        public void FocusSnippetById(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            // 页签停用时 SetTab(0) 会绕过可见性检查显示一个没有页签按钮的“幽灵页”，这里直接拦下并提示
            if (!TabEnabledByIndex(0))
            {
                if (App.Instance != null) App.Instance.Balloon("文本快贴页签已停用，请先在「设置 → 选项卡」启用后再定位片段。");
                return;
            }
            if (searchDelay != null) searchDelay.Stop();
            if (searchBox != null && searchBox.Box.TextLength > 0) searchBox.Box.Text = "";
            filterGroup = null;
            if (groupList != null && groupList.Items.Count > 0)
            {
                // 直接设 0 不会触发 OnGroupChanged（原来就是 0），所以手动把筛选写回“全部片段”
                groupList.SelectedIndex = 0;
            }
            SetTab(0);
            FillTable();
            Snippet found = null;
            for (int i = 0; i < table.Rows.Count; i++)
                if (table.Rows[i] != null && table.Rows[i].Id == id) { found = table.Rows[i]; break; }
            if (found != null)
            {
                table.SelectRow(found);
                table.Focus();
            }
            Activate();
        }

        void ManagerKeyDown(object sender, KeyEventArgs e)
        {
            // 全局搜索不挑页签：在任意页按 Ctrl+K 都直接打开。
            // 必须只认 Ctrl+K 本身；Ctrl+Alt+K / Ctrl+Shift+K 等是用户可以设置的全局热键，不能被这里截走。
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.K)
            {
                OpenGlobalSearch();
                e.SuppressKeyPress = true; e.Handled = true;
                return;
            }
            // Ctrl+F：聚焦当前页自己的搜索框并全选；没有搜索框的页面（SM4）不响应，带 Alt/Shift 的组合键也不截。
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.F)
            {
                bool focused = false;
                if (activeTab == 0 && searchBox != null && searchBox.Visible)
                {
                    searchBox.Box.Focus(); searchBox.Box.SelectAll(); focused = true;
                }
                else if (activeTab == 1 && jsonPage != null)
                {
                    jsonPage.FocusSearch(); focused = true;
                }
                else if (activeTab == 2 && clipPage != null)
                {
                    clipPage.FocusSearch(); focused = true;
                }
                else if (activeTab == 4 && sitesPage != null)
                {
                    sitesPage.FocusSearch(); focused = true;
                }
                if (focused)
                {
                    e.SuppressKeyPress = true; e.Handled = true;
                    return;
                }
            }
            // 片段列表快捷键只属于文本快贴页（activeTab=0）。其它页签即使焦点落在
            // 窗体本身（例如 SM4 页没有子控件接管焦点），也不能操作隐藏的片段表格。
            if (activeTab != 0)
            {
                if (e.KeyCode == Keys.Escape && Win.GetFocus() == Handle) { Hide(); e.SuppressKeyPress = true; }
                return;
            }
            // 只有焦点在片段表格或分组列表上时，才把这些快捷键当成“对列表的操作”。
            // 窗体是 KeyPreview=true：以前只排除了文本框，于是焦点在 JSON 树（自绘控件、
            // 自己会 Focus）时按 Delete，会弹出“删除片段”并删掉表格里看不见的选中项。
            if (!ShortcutAllowed()) return;
            // 和上面的 Ctrl+K / Ctrl+F 一样只认纯 Ctrl 组合，Ctrl+Shift+N、Ctrl+Alt+E 等可能被用户设成全局热键，不能被这里截走。
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.N) { NewSnippet(); e.SuppressKeyPress = true; }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.E) { EditSelected(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Delete)
            {
                // 焦点在左侧分组列表时，Delete 只能删当前分组，不能删右侧表格里碰巧还选中的片段；
                // “全部片段”/“未分组”是固定项，和删除分组按钮一样保持禁用、不弹提示。
                if (FocusInControl(groupList))
                {
                    if (groupList.SelectedIndex >= 2) DeleteSelectedGroup();
                }
                else DeleteSelected();
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape) { Hide(); }
        }

        /// <summary>当前键盘焦点是否落在指定控件（或其子控件）上。仅看本窗体内，避免焦点在别的窗口时误判。</summary>
        bool FocusInControl(Control target)
        {
            if (target == null) return false;
            IntPtr h = Win.GetFocus();
            if (h == IntPtr.Zero || h == Handle) return false;
            Control c = Control.FromHandle(h);
            while (c != null)
            {
                if (c == target) return true;
                if (c == this) return false;
                c = c.Parent;
            }
            return false;
        }

        /// <summary>焦点是否在允许响应列表快捷键的控件上（片段表格/分组列表/窗体本身）。</summary>
        bool ShortcutAllowed()
        {
            // 不能只看 ActiveControl：页面/卡片都是普通 Panel，Form.ActiveControl 停在最外层容器。
            // 用 GetFocus 问系统，再顺着父链看焦点落在哪个控件里。
            IntPtr h = Win.GetFocus();
            if (h == IntPtr.Zero) return false;
            if (h == Handle) return true;  // 只允许窗体本身或表格/分组列表
            Control c = Control.FromHandle(h);
            if (c == null) return false;   // 原生子窗口（滚动条等）：不抢按键
            while (c != null)
            {
                if (c == table || c == groupList) return true;
                if (c == this) return false;   // 焦点在搜索框、编辑框等子控件里，不是列表快捷键
                c = c.Parent;
            }
            return false;
        }

        /// <summary>
        /// 显示/隐藏都记一笔：用户反馈“软件没了”时，日志能区分是藏到了托盘，
        /// 还是进程已经没了（后者日志最后一行不会是 window hidden）。
        /// </summary>
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!IsHandleCreated) return;
            Log.W(Visible ? "window shown" : "window hidden");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!Exiting)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

    }
}

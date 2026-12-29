using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>网址快贴：两级分类 + 卡片网格 + 浏览器打开 + HTML/JSON 导入导出。</summary>
    public class SitesPage : Panel
    {
        InputBox search;
        Panel primaryViewport;
        FlowLayoutPanel primaryBar;
        SlimHScroll catScroll;
        int primaryContentW;
        RButton manageCat;
        Panel leftPanel;
        SitesGroupList groupList;
        SiteGrid siteGrid;
        SiteEmptyHint empty;
        Label subHint;
        Toast toast;
        Timer searchDelay;
        const int SearchDebounceThreshold = 800;
        const int SearchDebounceMs = 140;
        string curCat = "fav";
        string curSub = "";
        List<SiteItem> shown = new List<SiteItem>();
        bool syncing;
        int primaryDragFrom = -1;
        int primaryDropIndex = -1;
        bool primaryDragging;
        bool primarySuppressClick;
        Point primaryDragStart;

        public SitesPage()
        {
            BackColor = Theme.Bg;
            DoubleBuffered = true;

            search = new InputBox(false);
            search.Placeholder = "搜索网址、标题或简介，空格分隔多个词…";
            search.ShowClear = true;
            search.Box.TextChanged += delegate { ScheduleSearch(); };
            // 单行 HintBox 会吞掉 Esc（只发 SpecialKey），按 Esc 清空当前搜索
            search.Box.SpecialKey += delegate(Keys k)
            {
                if (k == Keys.Escape && search.Box.TextLength > 0) search.Box.Text = "";
            };
            Controls.Add(search);

            primaryBar = new FlowLayoutPanel();
            primaryBar.BackColor = Theme.Bg;
            primaryBar.FlowDirection = FlowDirection.LeftToRight;
            primaryBar.WrapContents = false;
            primaryBar.AutoScroll = false;
            primaryBar.Padding = new Padding(0, Theme.Px(2), 0, 0);
            primaryViewport = new Panel();
            primaryViewport.BackColor = Theme.Bg;
            primaryViewport.Controls.Add(primaryBar);
            Controls.Add(primaryViewport);

            catScroll = new SlimHScroll();
            catScroll.Visible = false;
            catScroll.ValueChanged += delegate { primaryBar.Left = -catScroll.Value; };
            Controls.Add(catScroll);
            primaryViewport.MouseWheel += delegate(object o, MouseEventArgs e) { catScroll.ScrollBy(e.Delta); };
            primaryBar.MouseWheel += delegate(object o, MouseEventArgs e) { catScroll.ScrollBy(e.Delta); };

            // 分类管理固定在标题条最右侧，不随标题横向滚动
            manageCat = new RButton();
            manageCat.Text = "分类管理";
            manageCat.Icon = "Settings";
            manageCat.IconLeftOfText = true;
            manageCat.IconScale = 0.5f;
            manageCat.Kind = BtnKind.Primary;
            manageCat.Font = Theme.F(9.5f);
            manageCat.Height = Theme.Px(30);
            manageCat.Click += delegate { ManageCategories(); };
            Controls.Add(manageCat);
            manageCat.BringToFront();

            // 左侧分组：与文本快贴一致，卡片内标题 + 右上角管理按钮 + 自绘列表
            leftPanel = new BuffPanel();
            leftPanel.BackColor = Theme.Bg;
            leftPanel.Paint += delegate(object o, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle bounds = new Rectangle(0, 0, leftPanel.Width, leftPanel.Height);
                Theme.FillRound(e.Graphics, bounds, Theme.Px(10), Theme.Card);
                Theme.StrokeRound(e.Graphics, bounds, Theme.Px(10), Theme.BorderSoft);
            };
            Controls.Add(leftPanel);

            groupList = new SitesGroupList();
            groupList.SelectedIndexChanged += delegate { OnGroupChanged(); };
            groupList.Reordered += delegate(int from, int to) { ReorderSecondary(from, to); };
            leftPanel.Controls.Add(groupList);

            siteGrid = new SiteGrid();
            siteGrid.ItemActivated += delegate(SiteItem s) { OpenItem(s); };
            siteGrid.ItemContext += delegate(SiteItem s, Point pt) { ShowSiteMenu(s, pt); };
            siteGrid.ReorderRequested += delegate(List<SiteItem> list, SiteItem target, bool after) { ReorderSites(list, target, after); };
            siteGrid.DeleteRequested += delegate(List<SiteItem> list) { DeleteSites(list); };
            siteGrid.DropToGroup = delegate(List<SiteItem> list, Point screen)
            {
                int idx = groupList.HitIndex(groupList.PointToClient(screen));
                if (idx < 0 || idx >= groupList.Rows.Count) return false;
                SitesGroupList.RowInfo r = groupList.Rows[idx];
                MoveSitesTo(list, r.CatId, r.SubId ?? "");
                return true;
            };
            siteGrid.DragHover = delegate(Point screen)
            {
                int idx = groupList.HitIndex(groupList.PointToClient(screen));
                groupList.SetExternalDrop(idx);
                if (idx >= 0 && idx < groupList.Rows.Count)
                    DragStack.SetTarget(groupList.Rows[idx].Name ?? "");
                else
                    DragStack.SetTarget("");
            };
            siteGrid.DragHoverEnd = delegate { groupList.SetExternalDrop(-1); DragStack.SetTarget(""); };
            Controls.Add(siteGrid);

            empty = new SiteEmptyHint();
            empty.Visible = false;
            Controls.Add(empty);

            subHint = new Label();
            subHint.AutoSize = false;
            subHint.AutoEllipsis = false;
            subHint.Text = "* 列表内鼠标右键查看更多操作；按住鼠标左键可拖动排序/移动到分类；按住 Ctrl + 鼠标左键可多选，选中后可拖动到分类，右键可批量移动或删除。";
            subHint.Font = Theme.F(10.2f);
            subHint.ForeColor = Theme.Dim2;
            subHint.BackColor = Color.Transparent;
            subHint.Visible = false;
            Controls.Add(subHint);

            toast = new Toast();
            Controls.Add(toast);

            Resize += delegate { LayoutPage(); };
            HandleCreated += delegate { LoadSites(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && searchDelay != null) { searchDelay.Stop(); searchDelay.Dispose(); searchDelay = null; }
            base.Dispose(disposing);
        }

        void LoadSites()
        {
            string err = SitesStore.I.LoadError;
            if (!string.IsNullOrEmpty(err)) showToast("网址数据读取失败，已按空数据打开");
            RefreshCategories();
            RefreshSites();
        }
        public void Activate()
        {
            try { siteGrid.Focus(); } catch { }
        }

        /// <summary>Ctrl+K：聚焦本页顶部搜索框并全选已有内容，直接输入即可筛选网址。</summary>
        public void FocusSearch()
        {
            if (search == null) return;
            search.Box.Focus();
            search.Box.SelectAll();
        }
        public void Reload()
        {
            string err = SitesStore.I.LoadError;
            if (!string.IsNullOrEmpty(err)) showToast("网址数据读取失败，已按空数据打开（原文件已备份为 .broken）");
            RefreshCategories();
            RefreshSites();
        }

        // 供主窗口底栏调用，布局与文本快贴一致
        public void AddSiteAction() { AddSite(); }
        public void DeleteSelectedAction() { DeleteSelected(); }
        public void ShowImportMenu(Control anchor) { ImportMenu(anchor); }
        public void ShowExportMenu(Control anchor) { ExportMenu(anchor); }

        void LayoutPage()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            int y = Theme.Px(2), pad = Theme.Px(8);
            search.SetBounds(Theme.Px(8), y, w - Theme.Px(16), Theme.Px(38));
            // 一级标题可能很多：自定义细滚动条放在标题下方，不占用分类管理按钮空间
            int manageW = Theme.Px(104), manageGap = Theme.Px(8);
            int barTop = y + Theme.Px(42);
            int barW = Math.Max(Theme.Px(80), w - pad * 2 - manageW - manageGap);
            int stripH = Theme.Px(34), scrollH = Theme.Px(14);
            bool needScroll = primaryContentW > barW;
            int barH = needScroll ? stripH + scrollH + Theme.Px(2) : stripH;
            primaryViewport.SetBounds(pad, barTop, barW, stripH);
            primaryBar.SetBounds(0, 0, Math.Max(barW, primaryContentW), stripH);
            catScroll.Visible = needScroll;
            if (needScroll)
            {
                catScroll.SetBounds(pad, barTop + stripH + Theme.Px(2), barW, scrollH);
                catScroll.Maximum = Math.Max(0, primaryContentW - barW);
                catScroll.ViewSize = barW;
                if (catScroll.Value > catScroll.Maximum) catScroll.Value = catScroll.Maximum;
                if (catScroll.Value < 0) catScroll.Value = 0;
                catScroll.Invalidate();
            }
            else
            {
                // 分类变少或窗口变宽后滚动条隐藏，旧的横向偏移必须清零，否则分类栏仍然左移被裁
                catScroll.Maximum = 0;
                catScroll.Value = 0;
            }
            primaryBar.Left = -catScroll.Value;
            int mtm = TextRenderer.MeasureText(manageCat.Text, manageCat.Font).Width;
            manageCat.Width = Math.Max(Theme.Px(96), mtm + Theme.Px(54));
            manageCat.SetBounds(w - pad - manageCat.Width, barTop + Theme.Px(2), manageCat.Width, manageCat.Height);
            manageCat.BringToFront();
            int top = barTop + barH + Theme.Px(4);
            // 没有二级分类时自动收起左侧栏，把空间让给卡片
            bool showLeft = leftPanel.Visible;
            int leftW = showLeft ? Theme.Px(116) : 0;
            int hintH = Theme.Px(22);
            int listH = Math.Max(Theme.Px(60), h - top - Theme.Px(26));
            if (showLeft)
            {
                leftPanel.SetBounds(pad, top, leftW, listH);
                groupList.SetBounds(Theme.Px(8), Theme.Px(8), leftW - Theme.Px(16), listH - Theme.Px(16));
            }
            // 底部说明始终显示，不随二级分组是否出现而隐藏
            subHint.SetBounds(pad, top + listH + Theme.Px(2), Math.Max(Theme.Px(10), w - pad * 2), hintH);
            subHint.Visible = true;
            int gx = pad + (showLeft ? leftW + Theme.Px(10) : 0);
            int gw = Math.Max(Theme.Px(120), w - pad * 2 - (showLeft ? leftW + Theme.Px(10) : 0));
            siteGrid.SetBounds(gx, top, gw, listH);
            empty.SetBounds(siteGrid.Left, siteGrid.Top, siteGrid.Width, siteGrid.Height);
            Theme.RoundControl(siteGrid, Theme.Px(10));
            Theme.RoundControl(empty, Theme.Px(10));
            empty.BringToFront();
        }

        void RefreshCategories()
        {
            primaryDropIndex = -1;
            SitesStore.I.EnsureDefaults();
            if (SitesStore.I.FindCategory(curCat) == null) { curCat = "fav"; curSub = ""; }
            else if (!string.IsNullOrEmpty(curSub))
            {
                SiteCategory c0 = SitesStore.I.FindCategory(curCat);
                if (SitesStore.FindChild(c0, curSub) == null) curSub = "";
            }

            // 一级分类：横向标题条，放在左侧分类管理上方
            while (primaryBar.Controls.Count > 0)
            {
                Control oldBtn = primaryBar.Controls[0];
                primaryBar.Controls.RemoveAt(0);
                oldBtn.Dispose();
            }
            primaryBar.SuspendLayout();
            for (int i = 0; i < SitesStore.I.Categories.Count; i++)
            {
                SiteCategory pc = SitesStore.I.Categories[i];
                RButton b = new RButton();
                b.Text = pc.Name;
                b.Font = Theme.F(9.5f);
                b.Kind = pc.Id == curCat ? BtnKind.Pill : BtnKind.Subtle;
                b.Height = Theme.Px(30);
                bool isFav = pc.Id == "fav" || pc.IsFavorite;
                if (isFav)
                {
                    b.Icon = "package";
                    b.IconLeftOfText = true;
                }
                int tw = TextRenderer.MeasureText(pc.Name, b.Font).Width;
                b.Width = Math.Max(Theme.Px(isFav ? 74 : 50), tw + Theme.Px(isFav ? 46 : 24));
                b.Margin = new Padding(0, 0, Theme.Px(6), 0);
                b.Tag = pc.Id;
                int tabIdx = i;
                b.Click += delegate(object sender, EventArgs ea)
                {
                    if (primarySuppressClick) { primarySuppressClick = false; return; }
                    Control cc = sender as Control;
                    if (cc != null) SelectPrimary((string)cc.Tag);
                };
                b.MouseDown += delegate(object sender, MouseEventArgs me)
                {
                    if (me.Button == MouseButtons.Right)
                    {
                        ThemedMenu cm = new ThemedMenu();
                        DeferDispose(cm);
                        cm.AddItem("分类管理", delegate { ManageCategories(); });
                        cm.Show(((Control)sender).PointToScreen(me.Location));
                        return;
                    }
                    if (me.Button != MouseButtons.Left) return;
                    primaryDragFrom = tabIdx; primaryDropIndex = -1; primaryDragging = false; primaryDragStart = me.Location;
                    ((Control)sender).Capture = true;
                };
                b.MouseMove += delegate(object sender, MouseEventArgs me)
                {
                    if (primaryDragFrom >= 0 && me.Button == MouseButtons.Left && !primaryDragging)
                    {
                        if (Math.Abs(me.X - primaryDragStart.X) + Math.Abs(me.Y - primaryDragStart.Y) > Theme.Px(6))
                        {
                            primaryDragging = true;
                            try { DragStack.ShowSized(((Control)sender).Text, "", b.Width, b.Height); } catch { }
                        }
                    }
                    if (primaryDragging)
                    {
                        Control ctl = sender as Control;
                        if (ctl != null)
                        {
                            int to = PrimaryDropIndex(primaryDragFrom, ctl.PointToScreen(me.Location));
                            if (to != primaryDropIndex) { primaryDropIndex = to; UpdatePrimaryDropHighlight(); }
                        }
                    }
                };
                b.MouseUp += delegate(object sender, MouseEventArgs me)
                {
                    if (me.Button != MouseButtons.Left || primaryDragFrom < 0) return;
                    Control ctl = sender as Control;
                    int from = primaryDragFrom;
                    bool wasDrag = primaryDragging;
                    Point screen = ctl != null ? ctl.PointToScreen(me.Location) : Point.Empty;
                    primaryDragFrom = -1; primaryDragging = false; primaryDropIndex = -1;
                    if (ctl != null) ctl.Capture = false;
                    UpdatePrimaryDropHighlight();
                    if (wasDrag) { try { DragStack.HideTip(); } catch { } ReorderPrimaryFromScreen(from, screen); }
                };
                // 拖动中被 Alt+Tab/弹窗抢走鼠标捕获时，按钮收不到 MouseUp：主动清掉拖动状态并收回幽灵提示
                b.MouseCaptureChanged += delegate(object sender, EventArgs ea)
                {
                    Control ctl = sender as Control;
                    if (ctl != null && ctl.Capture) return;
                    if (primaryDragFrom < 0 && !primaryDragging && primaryDropIndex < 0) return;
                    primaryDragFrom = -1; primaryDragging = false; primaryDropIndex = -1;
                    try { DragStack.HideTip(); } catch { }
                    if (!IsDisposed && primaryBar != null && !primaryBar.IsDisposed) UpdatePrimaryDropHighlight();
                };
                primaryBar.Controls.Add(b);
            }
            primaryBar.ResumeLayout();
            primaryContentW = 0;
            foreach (Control c in primaryBar.Controls) primaryContentW += c.Width + c.Margin.Left + c.Margin.Right;

            RefreshSecondaryCategories();
        }

        int PrimaryDropIndex(int from, Point screen)
        {
            if (from < 0 || from >= SitesStore.I.Categories.Count) return -1;
            int ins = primaryBar.Controls.Count;
            Point pt = primaryBar.PointToClient(screen);
            for (int i = 0; i < primaryBar.Controls.Count; i++)
            {
                Control c = primaryBar.Controls[i];
                if (pt.X < c.Left + c.Width / 2) { ins = i; break; }
            }
            if (ins > from) ins--;
            if (ins < 0) ins = 0;
            if (ins >= SitesStore.I.Categories.Count) ins = SitesStore.I.Categories.Count - 1;
            return ins;
        }
        void UpdatePrimaryDropHighlight()
        {
            for (int i = 0; i < primaryBar.Controls.Count; i++)
            {
                RButton b = primaryBar.Controls[i] as RButton;
                if (b == null) continue;
                string id = b.Tag as string;
                BtnKind k = ((id ?? "") == curCat || (primaryDragging && i == primaryDropIndex && primaryDropIndex != primaryDragFrom)) ? BtnKind.Pill : BtnKind.Subtle;
                if (b.Kind != k) b.Kind = k;
                b.Invalidate();
            }
        }
        void ReorderPrimaryFromScreen(int from, Point screen)
        {
            if (from < 0 || from >= SitesStore.I.Categories.Count) return;
            int ins = PrimaryDropIndex(from, screen);
            if (ins == from) return;
            SiteCategory item = SitesStore.I.Categories[from];
            SitesStore.I.Categories.RemoveAt(from);
            SitesStore.I.Categories.Insert(ins, item);
            if (!SitesStore.I.Save())
            {
                SitesStore.I.Categories.Remove(item);
                SitesStore.I.Categories.Insert(Math.Min(from, SitesStore.I.Categories.Count), item);
                TellSitesSaveFailed("分类排序");
                return;
            }
            primarySuppressClick = true;
            try { BeginInvoke((MethodInvoker)delegate { RefreshCategories(); RefreshSites(); primarySuppressClick = false; }); } catch { primarySuppressClick = false; }
        }
        void ReorderSecondary(int from, int to)
        {
            SiteCategory root = SitesStore.I.FindCategory(curCat);
            if (root == null || from < 0 || from >= root.Children.Count) return;
            if (to < 0 || to > root.Children.Count || to == from) return;
            List<SiteCategory> before = new List<SiteCategory>(root.Children);
            SiteCategory item = root.Children[from];
            root.Children.RemoveAt(from);
            // 向下拖到目标行表示放在目标后面（与拖动时的下划线一致）：目标原下标是 to，
            // 移除前面的项后目标前移一位，所以插入下标仍取 to。拖到列表末尾（to==Count）时
            // 夹到移除后的 Count，即追加到最后。
            int insert = Math.Min(to, root.Children.Count);
            root.Children.Insert(insert, item);
            if (!SitesStore.I.Save())
            {
                root.Children.Clear();
                root.Children.AddRange(before);
                TellSitesSaveFailed("二级分类排序");
                return;
            }
            RefreshSecondaryCategories();
            RefreshSites();
        }
        void TellSitesSaveFailed(string action)
        {
            ConfirmForm.Tell(FindForm(), "保存失败", action + "没有保存成功：数据目录不可写或被其他程序占用。请检查后重试。");
        }

        void RefreshSecondaryCategories()
        {
            BackColor = Theme.Bg; leftPanel.BackColor = Theme.Bg; groupList.BackColor = Theme.Card; siteGrid.BackColor = Theme.Card;
            // 二级分类：左侧窄分组框，只显示当前一级分类的子分类
            groupList.BeginUpdate();
            groupList.Rows.Clear();
            SiteCategory root = SitesStore.I.FindCategory(curCat);
            if (root != null)
            {
                for (int j = 0; j < root.Children.Count; j++)
                {
                    SiteCategory ch = root.Children[j];
                    groupList.Rows.Add(new SitesGroupList.RowInfo(root.Id, ch.Id, ch.Name, SitesStore.I.CountSites(root.Id, ch.Id), false));
                }
            }
            groupList.EndUpdate();
            // 当前一级分类没有二级分类时收起左侧栏，减少空白
            bool wantLeft = groupList.Rows.Count > 0;
            if (leftPanel.Visible != wantLeft) leftPanel.Visible = wantLeft;
            int sel = -1;
            for (int i = 0; i < groupList.Rows.Count; i++)
            {
                SitesGroupList.RowInfo r = groupList.Rows[i];
                if (r.CatId == curCat && (r.SubId ?? "") == (curSub ?? "")) { sel = i; break; }
            }
            syncing = true;
            groupList.SelectedIndex = sel;
            syncing = false;
            LayoutPage();
        }

        void SelectPrimary(string id)
        {
            curCat = id;
            curSub = "";
            // 只切换样式并刷新二级列表/卡片，不整体重建一级标题按钮，避免闪烁
            foreach (Control c in primaryBar.Controls)
            {
                RButton b = c as RButton;
                if (b != null) { b.Kind = (string)b.Tag == curCat ? BtnKind.Pill : BtnKind.Subtle; b.Invalidate(); }
            }
            RefreshSecondaryCategories();
            RefreshSites();
        }

        void OnGroupChanged()
        {
            if (syncing) return;
            int i = groupList.SelectedIndex;
            if (i < 0 || i >= groupList.Rows.Count) return;
            SitesGroupList.RowInfo r = groupList.Rows[i];
            curCat = r.CatId;
            curSub = r.SubId ?? "";
            RefreshSites();
        }

        void ScheduleSearch()
        {
            // 大数据量时等输入停顿再筛选，避免每敲一个字都重算整张卡片列表。
            if (SitesStore.I == null || SitesStore.I.Sites.Count < SearchDebounceThreshold || search.Box.TextLength == 0)
            {
                if (searchDelay != null) searchDelay.Stop();
                RefreshSites();
                return;
            }
            if (searchDelay == null)
            {
                searchDelay = new Timer();
                searchDelay.Interval = SearchDebounceMs;
                searchDelay.Tick += delegate { searchDelay.Stop(); if (!IsDisposed) RefreshSites(); };
            }
            searchDelay.Stop();
            searchDelay.Start();
        }

        void RefreshSites()
        {
            string q = search.Box.Text.Trim();
            shown.Clear();
            List<SiteItem> all = SitesStore.I.Search(q);
            bool globalSearch = q.Length > 0;
            for (int i = 0; i < all.Count; i++)
            {
                SiteItem s = all[i];
                if (!globalSearch)
                {
                    if (s.CategoryId != curCat) continue;
                    string sd = s.SubCategoryId ?? "";
                    if (sd != (curSub ?? "")) continue;
                }
                shown.Add(s);
            }
            siteGrid.SetItems(shown, q);
            if (shown.Count == 0)
            {
                empty.ShowPlus = q.Length == 0;
                empty.Text = q.Length > 0 ? "抱歉，没有找到相关网址" : "还没有网址，点右下角开始";
                empty.Visible = true;
                empty.BringToFront();
            }
            else empty.Visible = false;
        }
        void showToast(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            if (App.Instance != null)
            {
                App.Instance.Balloon(msg);
                return;
            }
            if (toast == null || !IsHandleCreated) return;
            int tw = TextRenderer.MeasureText(msg == null ? "" : msg, Theme.F(9f)).Width + Theme.Px(30);
            int padR = Theme.Px(18), bottom = Theme.Px(62);
            int cx = Math.Max(Theme.Px(20), ClientSize.Width - padR - tw / 2);
            toast.Popup(msg, new Point(cx, ClientSize.Height - bottom), ClientSize.Height - bottom, 2200);
        }

        void OpenItem(SiteItem s)
        {
            if (s == null) return;
            if (!SitesStore.OpenSite(s))
            {
                showToast("打开失败，请检查网址或浏览器设置");
                return;
            }
            if (!string.IsNullOrEmpty(SitesStore.LastOpenWarning)) showToast(SitesStore.LastOpenWarning);
            siteGrid.Invalidate();
        }

        void AddSite()
        {
            SitesEditDialog d = new SitesEditDialog(null, curCat, curSub);
            if (App.ShowModalSafe(d, FindForm()) != DialogResult.OK) return;
            SiteItem it = d.Result;
            for (int i = 0; i < SitesStore.I.Sites.Count; i++)
                if (string.Equals(SitesStore.I.Sites[i].Url, it.Url, StringComparison.OrdinalIgnoreCase))
                {
                    // 对话框保存时已经把新图标写盘了，这里不收录就得顺手删掉，否则留下一个没人引用的孤儿文件
                    SitesStore.DeleteFaviconFile(it.FaviconFile);
                    it.FaviconFile = "";
                    showToast("这个网址已经存在");
                    return;
                }
            int maxOrder = 0;
            for (int i = 0; i < SitesStore.I.Sites.Count; i++) if (SitesStore.I.Sites[i].SortOrder >= maxOrder) maxOrder = SitesStore.I.Sites[i].SortOrder + 1;
            it.SortOrder = maxOrder;
            SitesStore.I.Sites.Add(it);
            if (!SitesStore.I.Save())
            {
                SitesStore.I.Sites.Remove(it);
                SitesStore.DeleteFavicon(it);
                TellSitesSaveFailed("添加网址");
                return;
            }
            if (Achievements.I != null) Achievements.I.Bump("sites", it.Id + "|" + it.Url);
            curCat = it.CategoryId; curSub = it.SubCategoryId;
            RefreshCategories(); RefreshSites();
        }
        void EditSelected()
        {
            SiteItem s = siteGrid.SelectedItem;
            if (s == null) { showToast("先选中一个网址"); return; }
            SitesEditDialog d = new SitesEditDialog(s, s.CategoryId, s.SubCategoryId);
            if (App.ShowModalSafe(d, FindForm()) != DialogResult.OK) return;
            SiteItem it = d.Result;
            for (int i = 0; i < SitesStore.I.Sites.Count; i++)
                if (SitesStore.I.Sites[i] != s && string.Equals(SitesStore.I.Sites[i].Url, it.Url, StringComparison.OrdinalIgnoreCase))
                {
                    SitesStore.DeleteFaviconFile(it.FaviconFile);
                    it.FaviconFile = "";
                    showToast("这个网址已经存在");
                    return;
                }
            string oldFav = s.FaviconFile;
            string oldTitle = s.Title, oldUrl = s.Url, oldDesc = s.Description;
            string oldCat = s.CategoryId, oldSub = s.SubCategoryId;
            int oldOpen = s.OpenMode;
            s.Title = it.Title; s.Url = it.Url; s.Description = it.Description;
            s.CategoryId = it.CategoryId; s.SubCategoryId = it.SubCategoryId; s.OpenMode = it.OpenMode;
            if (!string.IsNullOrEmpty(it.FaviconFile)) s.FaviconFile = it.FaviconFile;
            if (!SitesStore.I.Save())
            {
                s.Title = oldTitle; s.Url = oldUrl; s.Description = oldDesc;
                s.CategoryId = oldCat; s.SubCategoryId = oldSub; s.OpenMode = oldOpen;
                s.FaviconFile = oldFav;
                if (!string.IsNullOrEmpty(it.FaviconFile) && !string.Equals(oldFav, it.FaviconFile, StringComparison.OrdinalIgnoreCase))
                    SitesStore.DeleteFaviconFile(it.FaviconFile);
                TellSitesSaveFailed("编辑网址");
                return;
            }
            // 新图标已挂上，旧图标文件（文件名不同时）要清掉，避免 favicon 目录越攒越多
            if (!string.IsNullOrEmpty(it.FaviconFile) && !string.Equals(oldFav, s.FaviconFile, StringComparison.OrdinalIgnoreCase)) SitesStore.DeleteFaviconFile(oldFav);
            RefreshCategories(); RefreshSites();
        }
        void DeleteSelected() { DeleteSites(siteGrid.SelectedItems()); }
        void DeleteSite(SiteItem s)
        {
            if (s == null) { DeleteSites(null); return; }
            List<SiteItem> list = new List<SiteItem>();
            list.Add(s);
            DeleteSites(list);
        }
        void DeleteSites(List<SiteItem> items)
        {
            if (items == null || items.Count == 0) { ConfirmForm.Tell(FindForm(), "还没有选择卡片", "请至少选择一个卡片再删除。"); return; }
            List<SiteItem> targets = new List<SiteItem>();
            for (int i = 0; i < items.Count; i++)
            {
                SiteItem s = items[i];
                if (s != null && SitesStore.I.Sites.Contains(s) && !targets.Contains(s)) targets.Add(s);
            }
            if (targets.Count == 0) { ConfirmForm.Tell(FindForm(), "还没有选择卡片", "请至少选择一个卡片再删除。"); return; }
            string msg;
            if (targets.Count == 1)
            {
                string title = string.IsNullOrEmpty(targets[0].Title) ? targets[0].Url : targets[0].Title;
                msg = "确定删除这个网址？\n" + title;
            }
            else
            {
                string first = string.IsNullOrEmpty(targets[0].Title) ? targets[0].Url : targets[0].Title;
                msg = "确定删除选中的 " + targets.Count + " 个网址？\n" + first + " 等";
            }
            if (!ConfirmForm.Delete(FindForm(), "删除网址", msg)) return;
            List<SiteItem> before = new List<SiteItem>(SitesStore.I.Sites);
            for (int i = 0; i < targets.Count; i++) SitesStore.I.Sites.Remove(targets[i]);
            if (!SitesStore.I.Save())
            {
                SitesStore.I.Sites.Clear();
                SitesStore.I.Sites.AddRange(before);
                TellSitesSaveFailed("删除网址");
                return;
            }
            for (int i = 0; i < targets.Count; i++) SitesStore.DeleteFavicon(targets[i]);
            RefreshCategories(); RefreshSites();
        }
        void ReorderSites(List<SiteItem> moving, SiteItem target, bool afterTarget)
        {
            if (moving == null || moving.Count == 0 || target == null) return;
            List<SiteItem> movers = new List<SiteItem>();
            for (int i = 0; i < moving.Count; i++)
            {
                SiteItem m = moving[i];
                if (m == null || m == target) continue;
                if (!SitesStore.I.Sites.Contains(m) || movers.Contains(m)) continue;
                movers.Add(m);
            }
            if (movers.Count == 0 || SitesStore.I.Sites.IndexOf(target) < 0) return;
            List<SiteItem> before = new List<SiteItem>(SitesStore.I.Sites);
            int[] oldOrders = new int[before.Count];
            for (int i = 0; i < before.Count; i++) oldOrders[i] = before[i].SortOrder;
            for (int i = 0; i < movers.Count; i++) SitesStore.I.Sites.Remove(movers[i]);
            int ti = SitesStore.I.Sites.IndexOf(target);
            if (ti < 0) ti = 0;
            if (afterTarget) ti++;
            if (ti < 0) ti = 0;
            if (ti > SitesStore.I.Sites.Count) ti = SitesStore.I.Sites.Count;
            SitesStore.I.Sites.InsertRange(ti, movers);
            for (int i = 0; i < SitesStore.I.Sites.Count; i++) SitesStore.I.Sites[i].SortOrder = i;
            if (!SitesStore.I.Save())
            {
                SitesStore.I.Sites.Clear();
                SitesStore.I.Sites.AddRange(before);
                for (int i = 0; i < before.Count; i++) before[i].SortOrder = oldOrders[i];
                TellSitesSaveFailed("网址排序");
                return;
            }
            RefreshSites();
        }
        void DeferDispose(ThemedMenu cm)
        {
            cm.Closed += delegate
            {
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke((MethodInvoker)delegate { if (cm != null && !cm.IsDisposed) cm.Dispose(); });
                }
                catch { }
            };
        }
        void ShowSiteMenu(SiteItem s, Point screen)
        {
            ThemedMenu cm = new ThemedMenu();
            DeferDispose(cm);
            if (s == null)
            {
                cm.AddItem("添加网址", delegate { AddSite(); });
                cm.Show(screen);
                return;
            }
            cm.AddItem("添加网址", delegate { AddSite(); });
            cm.AddItem("编辑", delegate { EditSelected(); });
            cm.AddSep();
            cm.AddItem("复制链接", delegate
            {
                string err;
                if (App.CopyGeneratedText(s.Url, out err)) showToast("已复制链接");
                else showToast("复制失败：剪贴板被其他程序占用");
            });
            List<SiteItem> selection = siteGrid.SelectedItems();
            bool batchSelection = s != null && selection.Count > 1 && selection.Contains(s);
            List<SiteItem> moveTargets = batchSelection ? new List<SiteItem>(selection) : new List<SiteItem>() { s };
            ToolStripMenuItem move = cm.AddSub(batchSelection ? "移动所选 (" + selection.Count + ") 到分类" : "移动到分类");
            for (int ci = 0; ci < SitesStore.I.Categories.Count; ci++)
            {
                SiteCategory c = SitesStore.I.Categories[ci];
                SiteCategory rootC = c;
                // 一级分类本身可直接移入；有二级分类时悬停展开三级菜单
                ToolStripMenuItem catItem = cm.AddSubItem(move, c.Name, delegate { MoveSitesTo(moveTargets, rootC.Id, ""); });
                for (int si = 0; si < c.Children.Count; si++)
                {
                    SiteCategory ch = c.Children[si];
                    SiteCategory subC = ch;
                    cm.AddSubItem(catItem, ch.Name, delegate { MoveSitesTo(moveTargets, rootC.Id, subC.Id); });
                }
            }
            cm.AddSep();
            cm.AddItem(batchSelection ? "移除所选 (" + selection.Count + ")" : "移除",
                delegate { if (batchSelection) DeleteSites(selection); else DeleteSite(s); });
            cm.Show(screen);
        }
        void MoveSitesTo(List<SiteItem> list, string catId, string subId)
        {
            if (list == null || list.Count == 0) return;
            string sd = subId ?? "";
            string targetName = SitesStore.CategoryName(catId) + (string.IsNullOrEmpty(sd) ? "" : " / " + SitesStore.SubName(catId, sd));
            List<SiteItem> distinct = new List<SiteItem>();
            for (int i = 0; i < list.Count; i++)
            {
                SiteItem s = list[i];
                if (s == null || distinct.Contains(s)) continue;
                distinct.Add(s);
            }
            string[] oldCats = new string[distinct.Count];
            string[] oldSubs = new string[distinct.Count];
            for (int i = 0; i < distinct.Count; i++)
            {
                oldCats[i] = distinct[i].CategoryId;
                oldSubs[i] = distinct[i].SubCategoryId ?? "";
            }
            int moved = 0;
            for (int i = 0; i < distinct.Count; i++)
            {
                if (distinct[i].CategoryId != catId || (distinct[i].SubCategoryId ?? "") != sd)
                {
                    distinct[i].CategoryId = catId;
                    distinct[i].SubCategoryId = sd;
                    moved++;
                }
            }
            if (moved == 0)
            {
                showToast("这些卡片已经在「" + targetName + "」里了");
                return;
            }
            if (!SitesStore.I.Save())
            {
                for (int i = 0; i < distinct.Count; i++) { distinct[i].CategoryId = oldCats[i]; distinct[i].SubCategoryId = oldSubs[i]; }
                TellSitesSaveFailed("移动分类");
                return;
            }
            showToast(moved > 1 ? "已移动 " + moved + " 个网址到「" + targetName + "」" : "已移动到「" + targetName + "」");
            RefreshCategories(); RefreshSites();
        }

        void ShowAbove(ThemedMenu cm, Control anchor)
        {
            DeferDispose(cm);
            Size sz = cm.GetPreferredSize(Size.Empty);
            cm.Show(anchor, new Point(0, -sz.Height - Theme.Px(4)));
            
        }
        void ImportMenu(Control anchor)
        {
            ThemedMenu cm = new ThemedMenu();
            cm.AddItem("导入 HTML 书签（合并）", delegate { ImportHtml(); });
            ShowAbove(cm, anchor);
        }
        void ExportMenu(Control anchor)
        {
            ThemedMenu cm = new ThemedMenu();
            cm.AddItem("导出 HTML 书签", delegate { ExportHtml(); });
            ShowAbove(cm, anchor);
        }
        void ImportHtml()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "书签 HTML (*.html;*.htm)|*.html;*.htm|所有文件 (*.*)|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    int n = SitesStore.ImportHtml(d.FileName);
                    RefreshCategories(); RefreshSites();
                    showToast("已导入 " + n + " 个网址");
                }
                catch (Exception ex) { ConfirmForm.Tell(FindForm(), "网址快贴", "导入失败：" + ex.Message); }
            }
        }
        void ExportHtml()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "书签 HTML (*.html)|*.html";
                d.FileName = "QuickSnip.bookmarks.html";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { SitesStore.ExportHtml(d.FileName); showToast("已导出 HTML 书签"); }
                catch (Exception ex) { ConfirmForm.Tell(FindForm(), "网址快贴", "导出失败：" + ex.Message); }
            }
        }
        void ExportJson()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "JSON 备份 (*.json)|*.json";
                d.FileName = "QuickSnip.sites.backup.json";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { File.WriteAllText(d.FileName, SitesStore.I.ToJsonForBackup(), new System.Text.UTF8Encoding(false)); showToast("已导出 JSON 备份"); }
                catch (Exception ex) { ConfirmForm.Tell(FindForm(), "网址快贴", "导出失败：" + ex.Message); }
            }
        }
        void ImportJson()
        {
            string importPath;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "JSON 备份 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                importPath = d.FileName;
            }
            try
            {
                SitesStore src = SitesStore.LoadStoreFromFile(importPath);
                List<SiteCategory> oldCats;
                List<List<SiteCategory>> oldKids;
                List<SiteItem> oldSites;
                bool oldOnline;
                SnapshotSitesForRollback(out oldCats, out oldKids, out oldSites, out oldOnline);
                Dictionary<string, string> catMap = new Dictionary<string, string>();
                Dictionary<string, string> subMap = new Dictionary<string, string>();
                for (int i = 0; i < src.Categories.Count; i++)
                {
                    SiteCategory sc = src.Categories[i];
                    SiteCategory dst = null;
                    if (sc.Id == "fav" || sc.IsFavorite) dst = SitesStore.I.FindCategory("fav");
                    if (dst == null) dst = SitesStore.I.FindCategory(sc.Id);
                    if (dst == null)
                    {
                        for (int k = 0; k < SitesStore.I.Categories.Count; k++)
                            if (string.Equals(SitesStore.I.Categories[k].Name, sc.Name, StringComparison.OrdinalIgnoreCase)) { dst = SitesStore.I.Categories[k]; break; }
                    }
                    if (dst == null)
                    {
                        dst = new SiteCategory { Id = sc.Id, Name = sc.Name };
                        SitesStore.I.Categories.Add(dst);
                    }
                    catMap[sc.Id] = dst.Id;
                    for (int j = 0; j < sc.Children.Count; j++)
                    {
                        SiteCategory sch = sc.Children[j];
                        SiteCategory dch = SitesStore.FindChild(dst, sch.Id);
                        if (dch == null)
                        {
                            for (int k = 0; k < dst.Children.Count; k++)
                                if (string.Equals(dst.Children[k].Name, sch.Name, StringComparison.OrdinalIgnoreCase)) { dch = dst.Children[k]; break; }
                        }
                        if (dch == null)
                        {
                            dch = new SiteCategory { Id = sch.Id, Name = sch.Name };
                            dst.Children.Add(dch);
                        }
                        subMap[sc.Id + "|" + sch.Id] = dch.Id;
                    }
                }
                int n = 0;
                int nextOrder = 0;
                for (int k = 0; k < SitesStore.I.Sites.Count; k++)
                    if (SitesStore.I.Sites[k].SortOrder >= nextOrder) nextOrder = SitesStore.I.Sites[k].SortOrder + 1;
                for (int i = 0; i < src.Sites.Count; i++)
                {
                    SiteItem si = src.Sites[i];
                    bool dup = false;
                    for (int k = 0; k < SitesStore.I.Sites.Count; k++)
                        if (string.Equals(SitesStore.I.Sites[k].Url, si.Url, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (dup) continue;
                    SiteItem copy = SitesStore.CloneSite(si);
                    string cid;
                    if (!catMap.TryGetValue(si.CategoryId, out cid) || SitesStore.I.FindCategory(cid) == null) cid = "fav";
                    string sid = "";
                    if (!string.IsNullOrEmpty(si.SubCategoryId))
                    {
                        string sk = si.CategoryId + "|" + si.SubCategoryId;
                        if (!subMap.TryGetValue(sk, out sid)) sid = "";
                        SiteCategory root = SitesStore.I.FindCategory(cid);
                        if (string.IsNullOrEmpty(sid) || SitesStore.FindChild(root, sid) == null) sid = "";
                    }
                    copy.CategoryId = cid; copy.SubCategoryId = sid;
                    copy.SortOrder = nextOrder;
                    if (!string.IsNullOrEmpty(copy.FaviconData)) SitesStore.MaterializeFavicon(copy);
                    SitesStore.I.Sites.Add(copy); n++; nextOrder++;
                }
                SitesStore.I.EnsureDefaults(false);
                bool saved = SitesStore.I.SaveExplicit();
                if (saved)
                {
                    SitesStore.CleanupUnusedFavicons();
                    RefreshCategories(); RefreshSites();
                    showToast("已合并导入 " + n + " 个网址");
                }
                else
                {
                    RestoreSitesForRollback(oldCats, oldKids, oldSites, oldOnline);
                    RefreshCategories(); RefreshSites();
                    ConfirmForm.Tell(FindForm(), "网址快贴", "备份未能写入磁盘，已撤销本次合并导入，原数据保持不变。请检查数据目录是否可写或被占用。");
                }
            }
            catch (Exception ex) { ConfirmForm.Tell(FindForm(), "网址快贴", "导入失败：" + ex.Message); }
        }
        void RestoreJson()
        {
            string restorePath;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "JSON 备份 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                restorePath = d.FileName;
            }
            if (!ConfirmForm.Ask(FindForm(), "恢复 JSON 备份", "恢复会替换当前全部网址数据（当前数据会先自动备份）。继续？", "恢复")) return;
            try
            {
                SitesStore src = SitesStore.LoadStoreFromFile(restorePath);
                List<SiteCategory> oldCats;
                List<List<SiteCategory>> oldKids;
                List<SiteItem> oldSites;
                bool oldOnline;
                SnapshotSitesForRollback(out oldCats, out oldKids, out oldSites, out oldOnline);
                string oldCat = curCat, oldSub = curSub;
                string bak = SitesStore.BackupCurrentData();
                Dictionary<string, byte[]> favSnapshot = SnapshotOverwrittenFavicons(src);
                SitesStore.I.Categories = src.Categories;
                SitesStore.I.Sites = src.Sites;
                SitesStore.I.OnlineFetch = src.OnlineFetch;
                for (int i = 0; i < SitesStore.I.Sites.Count; i++) if (!string.IsNullOrEmpty(SitesStore.I.Sites[i].FaviconData)) SitesStore.MaterializeFavicon(SitesStore.I.Sites[i]);
                SitesStore.I.EnsureDefaults(false);
                bool saved = SitesStore.I.SaveExplicit();
                if (saved)
                {
                    SitesStore.CleanupUnusedFavicons();
                    curCat = "fav"; curSub = "";
                    RefreshCategories(); RefreshSites();
                    showToast(string.IsNullOrEmpty(bak) ? "已恢复 JSON 备份" : "已恢复 JSON 备份，原数据已备份");
                }
                else
                {
                    // MaterializeFavicon 按站点 Id 写同名文件，可能已覆盖旧图标；回滚内存前先把原字节还原
                    RestoreFaviconSnapshot(favSnapshot);
                    RestoreSitesForRollback(oldCats, oldKids, oldSites, oldOnline);
                    curCat = oldCat; curSub = oldSub;
                    RefreshCategories(); RefreshSites();
                    ConfirmForm.Tell(FindForm(), "网址快贴", "备份未能写入磁盘，已撤销本次恢复，原数据保持不变。请检查数据目录是否可写或被占用。");
                }
            }
            catch (Exception ex) { ConfirmForm.Tell(FindForm(), "网址快贴", "恢复失败：" + ex.Message); }
        }

        void SnapshotSitesForRollback(out List<SiteCategory> cats, out List<List<SiteCategory>> kids, out List<SiteItem> sites, out bool online)
        {
            cats = new List<SiteCategory>(SitesStore.I.Categories);
            kids = new List<List<SiteCategory>>();
            for (int i = 0; i < cats.Count; i++) kids.Add(new List<SiteCategory>(cats[i].Children));
            sites = new List<SiteItem>(SitesStore.I.Sites);
            online = SitesStore.I.OnlineFetch;
        }

        /// <summary>恢复备份前记录将被 MaterializeFavicon 按同名覆盖的现有图标字节，保存失败时原样写回。</summary>
        Dictionary<string, byte[]> SnapshotOverwrittenFavicons(SitesStore src)
        {
            Dictionary<string, byte[]> backup = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            if (src == null || src.Sites == null) return backup;
            string dir = SitesStore.FaviconDir();
            for (int i = 0; i < src.Sites.Count; i++)
            {
                SiteItem it = src.Sites[i];
                if (it == null || string.IsNullOrEmpty(it.FaviconData)) continue;
                string baseName = Path.GetFileName(it.Id ?? "");
                if (baseName.Length == 0 || baseName == "." || baseName == "..") continue;
                string name = baseName + ".png";
                if (backup.ContainsKey(name)) continue;
                string p = Path.Combine(dir, name);
                try { if (File.Exists(p)) backup[name] = File.ReadAllBytes(p); } catch { }
            }
            return backup;
        }

        void RestoreFaviconSnapshot(Dictionary<string, byte[]> backup)
        {
            if (backup == null || backup.Count == 0) return;
            string dir = SitesStore.FaviconDir();
            foreach (KeyValuePair<string, byte[]> kv in backup)
            {
                try
                {
                    string p = Path.Combine(dir, Path.GetFileName(kv.Key));
                    string tmp = p + ".restore.tmp";
                    File.WriteAllBytes(tmp, kv.Value);
                    try { if (File.Exists(p)) File.Delete(p); } catch { }
                    File.Move(tmp, p);
                }
                catch { }
            }
        }

        void RestoreSitesForRollback(List<SiteCategory> cats, List<List<SiteCategory>> kids, List<SiteItem> sites, bool online)
        {
            SitesStore.I.Categories = cats;
            for (int i = 0; i < cats.Count; i++) cats[i].Children = kids[i];
            SitesStore.I.Sites = sites;
            SitesStore.I.OnlineFetch = online;
            try { SitesStore.CleanupUnusedFavicons(); } catch { }
        }

        void ManageCategories()
        {
            bool committed;
            using (SitesCategoryDialog d = new SitesCategoryDialog())
                committed = App.ShowModalSafe(d, FindForm()) == DialogResult.OK;
            // 关闭/取消只还原草稿：不保存，也不刷新主页面，避免页面闪一下。
            if (!committed) return;
            EnsureCurrent();
            RefreshCategories(); RefreshSites();
        }
        void EnsureCurrent()
        {
            if (SitesStore.I.FindCategory(curCat) == null) { curCat = "fav"; curSub = ""; }
            else if (!string.IsNullOrEmpty(curSub))
            {
                SiteCategory c = SitesStore.I.FindCategory(curCat);
                if (SitesStore.FindChild(c, curSub) == null) curSub = "";
            }
        }

        /// <summary>一级分类横向细滚动条：自绘，悬停高亮，支持拖动/点击轨道/滚轮。</summary>
        class SlimHScroll : Control
        {
            int val;
            int maximum;
            int viewSize;
            bool hover, dragging;
            int grab;
            public event EventHandler ValueChanged;
            public SlimHScroll()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.Bg;
                Height = Theme.Px(14);
                Cursor = Cursors.Default;
            }
            public int Value
            {
                get { return val; }
                set
                {
                    int v = Math.Max(0, Math.Min(maximum, value));
                    if (v == val) return;
                    val = v;
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                    Invalidate();
                }
            }
            public int Maximum { get { return maximum; } set { maximum = Math.Max(0, value); Invalidate(); } }
            public int ViewSize { get { return viewSize; } set { viewSize = Math.Max(1, value); Invalidate(); } }
            int ThumbW()
            {
                int total = Math.Max(1, ViewSize + Maximum);
                return Math.Min(Width, Math.Max(Theme.Px(24), (int)Math.Round((double)Width * ViewSize / total)));
            }
            Rectangle ThumbRect()
            {
                int tw = ThumbW(), usable = Math.Max(0, Width - tw);
                int x = Maximum <= 0 ? 0 : (int)Math.Round((double)usable * Value / Maximum);
                return new Rectangle(x, Theme.Px(4), tw, Math.Max(Theme.Px(5), Height - Theme.Px(8)));
            }
            public void ScrollBy(int delta)
            {
                Value = Value - delta * Theme.Px(48) / 120;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int trackH = Math.Max(Theme.Px(4), Theme.Px(6));
                int ty = (Height - trackH) / 2;
                Theme.FillRound(g, new Rectangle(0, ty, Width, trackH), trackH / 2, Theme.BorderSoft);
                Color thumb = (hover || dragging) ? Theme.Accent : Theme.Dim;
                Theme.FillRound(g, ThumbRect(), Theme.Px(3), thumb);
            }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { if (!dragging) hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Rectangle tr = ThumbRect();
                if (tr.Contains(e.Location)) { dragging = true; grab = e.X - tr.X; Capture = true; Invalidate(); return; }
                int tw = ThumbW(), usable = Math.Max(0, Width - tw);
                int x = Math.Max(0, Math.Min(usable, e.X - tw / 2));
                Value = Maximum <= 0 || usable <= 0 ? 0 : (int)Math.Round((double)Maximum * x / usable);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (!dragging) return;
                int tw = ThumbW(), usable = Math.Max(0, Width - tw);
                int x = Math.Max(0, Math.Min(usable, e.X - grab));
                Value = Maximum <= 0 || usable <= 0 ? 0 : (int)Math.Round((double)Maximum * x / usable);
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                dragging = false; Capture = false;
                hover = ClientRectangle.Contains(PointToClient(Cursor.Position));
                Invalidate();
            }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if (!Capture && dragging)
                {
                    // 拖动中窗口失活或被抢走捕获：停止拖动，避免鼠标没按键时移动仍滚动横向分类条
                    dragging = false;
                    hover = ClientRectangle.Contains(PointToClient(Cursor.Position));
                    Invalidate();
                }
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                ScrollBy(e.Delta);
            }
        }

        // 自定义卡片网格
        class SitesGroupList : FlatList
        {
            public class RowInfo
            {
                public string CatId, SubId, Name;
                public int Count;
                public bool IsChild;
                public RowInfo(string cat, string sub, string name, int count, bool child) { CatId = cat; SubId = sub; Name = name; Count = count; IsChild = child; }
            }
            public List<RowInfo> Rows = new List<RowInfo>();
            public int HitIndex(Point client)
            {
                if (client.X < 0 || client.Y < 0 || client.X >= ClientSize.Width || client.Y >= ClientSize.Height) return -1;
                return IndexFromPoint(client);
            }
            public void SetExternalDrop(int idx) { if (externalDrop != idx) { externalDrop = idx; Invalidate(); } }
            public event Action<int, int> Reordered;
            int dragFrom = -1, dragTo = -1;
            int externalDrop = -1;
            bool dragging;
            bool ghostShown;
            Point dragStart;
            public SitesGroupList() { RowHeight = Theme.Px(52); }
            public void BeginUpdate() { }
            public void EndUpdate() { Reload(); }
            protected override int RowCount { get { return Rows.Count; } }
            protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); }
            protected override void PaintRow(Graphics g, int index, Rectangle bounds, bool selected, bool hover)
            {
                using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, bounds);
                RowInfo info = Rows[index];
                Rectangle r = new Rectangle(bounds.X + Theme.Px(2), bounds.Y + Theme.Px(2), bounds.Width - Theme.Px(8), bounds.Height - Theme.Px(4));
                if ((dragging && index == dragTo && dragTo != dragFrom) || index == externalDrop)
                {
                    Theme.FillRound(g, r, Theme.Px(7), Theme.Sel);
                    Theme.StrokeRound(g, r, Theme.Px(7), Theme.Accent);
                }
                else if (selected) Theme.FillRound(g, r, Theme.Px(7), Theme.Sel);
                else if (hover) Theme.FillRound(g, r, Theme.Px(7), Theme.Hover);
                int x = r.X + Theme.Px(10);
                int ty = r.Y + Theme.Px(6);
                Theme.Txt(g, info.Name, Theme.F(9.5f), selected ? Theme.Text : Theme.Dim,
                    new Rectangle(x, ty, r.Right - x - Theme.Px(8), Theme.Px(20)), Theme.LeftMid);
                Theme.Txt(g, "共有 " + info.Count + " 个网址", Theme.F(8.2f), Theme.Dim2,
                    new Rectangle(x, r.Y + Theme.Px(25), r.Right - x - Theme.Px(8), Theme.Px(16)), Theme.LeftMid);
                if (dragging && index == dragTo && dragTo != dragFrom)
                {
                    int ly = index > dragFrom ? r.Bottom : r.Y;
                    using (Pen p = new Pen(Theme.Accent, Theme.Px(2))) g.DrawLine(p, r.X + Theme.Px(4), ly, r.Right - Theme.Px(4), ly);
                }
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || e.X >= ClientSize.Width - Theme.Px(8)) return;
                dragFrom = IndexFromPoint(e.Location); dragTo = dragFrom; dragStart = e.Location; dragging = false;
                if (dragFrom >= 0) Capture = true;
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (dragFrom >= 0 && e.Button == MouseButtons.Left && !dragging)
                    if (Math.Abs(e.X - dragStart.X) + Math.Abs(e.Y - dragStart.Y) > Theme.Px(6))
                    {
                        dragging = true;
                        if (dragFrom < Rows.Count)
                        {
                            RowInfo ri = Rows[dragFrom];
                            DragStack.ShowSized(ri.Name ?? "", "", Math.Max(Theme.Px(120), ClientSize.Width - Theme.Px(12)), Theme.Px(30));
                            ghostShown = true;
                        }
                    }
                if (dragging)
                {
                    int to = IndexFromPoint(e.Location);
                    if (to < 0 && e.X >= 0 && e.X < RowContentWidth && Rows.Count > 0 && e.Location.Y >= Rows.Count * RowHeight - ScrollY) to = Rows.Count;
                    if (to != dragTo) { dragTo = to; Invalidate(); }
                }
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && dragFrom >= 0)
                {
                    int to = IndexFromPoint(e.Location);
                    if (to < 0 && e.X >= 0 && e.X < RowContentWidth && Rows.Count > 0 && e.Location.Y >= Rows.Count * RowHeight - ScrollY) to = Rows.Count;
                    if (dragging && to != dragFrom && Reordered != null) Reordered(dragFrom, to);
                }
                dragFrom = -1; dragTo = -1; dragging = false; Capture = false;
                if (ghostShown) { DragStack.HideTip(); ghostShown = false; }
                Invalidate();
                base.OnMouseUp(e);
            }
            protected override void OnMouseLeave(EventArgs e)
            {
                if (dragFrom >= 0 && (Control.MouseButtons & MouseButtons.Left) == 0)
                { dragFrom = -1; dragTo = -1; dragging = false; Capture = false; Invalidate(); }
                base.OnMouseLeave(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                if (!Capture && dragFrom >= 0) { dragFrom = -1; dragTo = -1; dragging = false; if (ghostShown) { DragStack.HideTip(); ghostShown = false; } Invalidate(); }
                base.OnMouseCaptureChanged(e);
            }
        }

        class SiteGrid : ScrollableControl
        {
            public List<SiteItem> Items = new List<SiteItem>();
            public int SelectedIndex = -1;
            public event Action<SiteItem> ItemActivated;
            public event Action<SiteItem, Point> ItemContext;
            public event Action<List<SiteItem>, SiteItem, bool> ReorderRequested;
            public event Action<List<SiteItem>> DeleteRequested;
            public Func<List<SiteItem>, Point, bool> DropToGroup;
            public List<int> MultiSelected = new List<int>();
            public Action<Point> DragHover;
            public Action DragHoverEnd;
            Dictionary<string, Image> icons = new Dictionary<string, Image>();
            string highlightQuery = "";
            int hover = -1, dragFrom = -1;
            bool dragging;
            bool ctrlClick;
            bool collapseMulti;
            bool ghostShown;
            Point dragStart;
            DateTime lastActivate = DateTime.MinValue; int lastActivateIdx = -1;
            const int CardH = 64;
            const int RowH = 76;
            VScrollBar vs;
            int scrollY;
            bool scrollSyncing;

            public SiteGrid()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                // 卡片区只要竖向滚动：不用 ScrollableControl.AutoScroll（它反复挂横向条），
                // 自己挂一根竖向 VScrollBar，内容坐标自己上下平移。
                AutoScroll = false;
                BackColor = Theme.Bg;
                TabStop = true;
                vs = new VScrollBar();
                vs.Visible = false;
                vs.Minimum = 0;
                vs.SmallChange = Theme.Px(40);
                vs.TabStop = false;
                vs.ValueChanged += delegate
                {
                    if (scrollSyncing) return;
                    int v = vs.Value;
                    if (v < 0) v = 0;
                    int max = MaxScroll;
                    if (v > max)
                    {
                        v = max;
                        scrollSyncing = true;
                        try { vs.Value = v; } catch { }
                        scrollSyncing = false;
                    }
                    if (v != scrollY) { scrollY = v; Invalidate(); }
                };
                Controls.Add(vs);
                vs.BringToFront();
            }
            public SiteItem SelectedItem
            {
                get { return SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null; }
            }
            public void SetItems(List<SiteItem> items) { SetItems(items, ""); }
            public void SetItems(List<SiteItem> items, string query)
            {
                // 切换分类/搜索后列表整体换了一批对象，旧下标不能沿用，否则会选中另一张卡片
                SiteItem keep = SelectedItem;
                highlightQuery = query ?? "";
                Items.Clear(); MultiSelected.Clear();
                if (items != null) Items.AddRange(items);
                SelectedIndex = -1;
                if (keep != null)
                {
                    for (int i = 0; i < Items.Count; i++)
                        if (object.ReferenceEquals(Items[i], keep)) { SelectedIndex = i; break; }
                }
                if (SelectedIndex < 0 && Items.Count > 0) SelectedIndex = 0;
                // 原选中项已不在新列表（换分类/改搜索/被删除）时回到顶部，让默认选中的第一张可见
                if (keep == null || SelectedIndex < 0 || !object.ReferenceEquals(Items[SelectedIndex], keep)) scrollY = 0;
                ClearIcons();
                UpdateScroll();
                // 选中项仍在列表里但下标可能前移/后移；滚动位置沿用旧值时要把选中卡片重新带回视口
                if (keep != null && SelectedIndex >= 0 && SelectedIndex < Items.Count
                    && object.ReferenceEquals(Items[SelectedIndex], keep))
                    EnsureVisibleSelected();
                Invalidate();
            }
            void ClearIcons()
            {
                foreach (KeyValuePair<string, Image> kv in icons) { try { kv.Value.Dispose(); } catch { } }
                icons.Clear();
            }
            void UpdateScroll()
            {
                if (vs == null) return;
                int pageH = Math.Max(1, ClientSize.Height);
                int content = 0;
                // 竖条出现/消失会改变可用宽度和列数。最多重算三轮，直到显隐稳定。
                for (int guard = 0; guard < 3; guard++)
                {
                    int cols = Cols;
                    int rows = cols > 0 ? (Items.Count + cols - 1) / cols : 0;
                    content = rows * Theme.Px(RowH) + Theme.Px(16);
                    bool want = content > pageH;
                    if (want == vs.Visible) break;
                    vs.Visible = want;
                }
                int colsNow = Cols;
                int rowsNow = colsNow > 0 ? (Items.Count + colsNow - 1) / colsNow : 0;
                content = rowsNow * Theme.Px(RowH) + Theme.Px(16);
                int max = Math.Max(0, content - pageH);
                if (scrollY > max) scrollY = max;
                if (scrollY < 0) scrollY = 0;
                int vw = SystemInformation.VerticalScrollBarWidth;
                if (vs.Visible) vs.SetBounds(ClientSize.Width - vw, 0, vw, pageH);
                vs.Minimum = 0;
                vs.LargeChange = pageH;
                vs.Maximum = Math.Max(0, content - 1);
                vs.SmallChange = Math.Max(1, Theme.Px(40));
                if (vs.Value != scrollY)
                {
                    scrollSyncing = true;
                    try { vs.Value = scrollY; } catch { }
                    scrollSyncing = false;
                }
                Invalidate();
            }
            int MaxScroll
            {
                get
                {
                    int cols = Cols;
                    int rows = cols > 0 ? (Items.Count + cols - 1) / cols : 0;
                    int content = rows * Theme.Px(RowH) + Theme.Px(16);
                    return Math.Max(0, content - Math.Max(1, ClientSize.Height));
                }
            }
            void SetScrollY(int v)
            {
                int max = MaxScroll;
                if (v < 0) v = 0;
                if (v > max) v = max;
                if (v == scrollY) return;
                scrollY = v;
                if (vs != null)
                {
                    scrollSyncing = true;
                    try { if (vs.Value != v) vs.Value = v; } catch { }
                    scrollSyncing = false;
                }
                Invalidate();
            }
            int ViewW
            {
                get
                {
                    int bar = (vs != null && vs.Visible) ? SystemInformation.VerticalScrollBarWidth : 0;
                    return Math.Max(0, ClientSize.Width - bar);
                }
            }
            int Cols
            {
                get
                {
                    // 按可用宽度和最小卡片宽度计算列数；窗口变窄自动减少列数
                    int w = Math.Max(0, ViewW - Theme.Px(20));
                    int gap = Theme.Px(12), minW = Theme.Px(240);
                    int n = (w + gap) / (minW + gap);
                    if (n < 1) n = 1;
                    if (n > 5) n = 5;
                    return n;
                }
            }
            int CardW
            {
                get
                {
                    int cols = Cols;
                    int gap = Theme.Px(12), pad = Theme.Px(10);
                    return Math.Max(Theme.Px(160), (ViewW - pad * 2 - (cols - 1) * gap) / cols);
                }
            }
            Rectangle CardRect(int i)
            {
                int cols = Cols, gap = Theme.Px(12), pad = Theme.Px(10);
                int col = i % cols, row = i / cols;
                return new Rectangle(pad + col * (CardW + gap), pad + row * Theme.Px(RowH) - scrollY, CardW, Theme.Px(CardH));
            }
            int IndexAt(Point p)
            {
                // 拖拽松手时坐标可能在卡片区外（底栏/窗口外）：不能按屏幕外卡片命中
                if (!ClientRectangle.Contains(p)) return -1;
                int cols = Cols, gap = Theme.Px(12), pad = Theme.Px(10);
                int cy = p.Y + scrollY;
                if (p.X < pad || cy < pad) return -1;
                int col = (p.X - pad) / (CardW + gap);
                int row = (cy - pad) / Theme.Px(RowH);
                if (col < 0 || col >= cols || row < 0) return -1;
                int i = row * cols + col;
                if (i < 0 || i >= Items.Count) return -1;
                return CardRect(i).Contains(p) ? i : -1;
            }
            Image GetIcon(SiteItem s)
            {
                string path = SitesStore.SiteFaviconPath(s);
                if (path.Length == 0) return null;
                Image img;
                if (icons.TryGetValue(path, out img)) return img;
                try
                {
                    using (FileStream fs = File.OpenRead(path))
                    using (Image tmp = Image.FromStream(fs))
                        img = new Bitmap(tmp);
                    icons[path] = img;
                    return img;
                }
                catch { return null; }
            }
            static Color Tint(string host)
            {
                int h = 0;
                for (int i = 0; i < (host ?? "").Length; i++) h = h * 31 + host[i];
                Color[] cs = new Color[] { Theme.Accent, Color.FromArgb(63, 140, 255), Color.FromArgb(76, 175, 80), Color.FromArgb(171, 71, 188), Color.FromArgb(255, 152, 0), Color.FromArgb(233, 30, 99), Color.FromArgb(0, 172, 193) };
                int x = h % cs.Length; if (x < 0) x = -x;
                return cs[x];
            }
            protected override void OnPaintBackground(PaintEventArgs e)
            {
                e.Graphics.Clear(Theme.Card);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Theme.Card);
                Rectangle box = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
                Theme.FillRound(g, box, Theme.Px(10), Theme.Card);
                Theme.StrokeRound(g, box, Theme.Px(10), Theme.BorderSoft);
                int iconSize = Theme.Px(36);
                for (int i = 0; i < Items.Count; i++)
                {
                    Rectangle r = CardRect(i);
                    if (!ClientRectangle.IntersectsWith(r)) continue;
                    SiteItem s = Items[i];
                    bool sel = i == SelectedIndex || MultiSelected.Contains(i);
                    Color bg = sel ? Theme.Sel : (i == hover ? Theme.Hover : Theme.Field);
                    Theme.FillRound(g, r, Theme.Px(8), bg);
                    bool dropTarget = dragging && hover == i && hover != dragFrom;
                    Theme.StrokeRound(g, r, Theme.Px(8), sel || dropTarget ? Theme.Accent : Theme.BorderSoft);
                    if (dropTarget) Theme.FillRound(g, new Rectangle(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4), Theme.Px(7), Theme.Sel);

                    string title = string.IsNullOrEmpty(s.Title) ? SitesStore.TitleOf(s.Url, "") : s.Title;
                    bool hasDesc = !string.IsNullOrEmpty(s.Description);
                    string sub = hasDesc ? s.Description : "";
                    Rectangle ir = new Rectangle(r.X + Theme.Px(12), r.Y + (r.Height - iconSize) / 2, iconSize, iconSize);
                    Image img = GetIcon(s);
                    if (img != null)
                    {
                        GraphicsState state = g.Save();
                        using (GraphicsPath clip = Theme.Round(ir, Theme.Px(8))) g.SetClip(clip);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(img, ir);
                        g.Restore(state);
                    }
                    else
                    {
                        Theme.FillRound(g, ir, Theme.Px(8), Tint(SitesStore.HostOf(s.Url)));
                        string ch = title.Length > 0 ? TextUtil.FirstChar(title) : "链";
                        using (SolidBrush wb = new SolidBrush(Color.White))
                        using (StringFormat sf = new StringFormat())
                        {
                            sf.Alignment = StringAlignment.Center;
                            sf.LineAlignment = StringAlignment.Center;
                            g.DrawString(ch, Theme.F(13f, FontStyle.Bold), wb, new RectangleF(ir.X, ir.Y, ir.Width, ir.Height), sf);
                        }
                    }

                    int tx = ir.Right + Theme.Px(10);
                    int tw = r.Right - Theme.Px(12) - tx;
                    if (tw < 20) continue;
                    int titleY = hasDesc ? r.Y + Theme.Px(9) : r.Y + (r.Height - Theme.Px(22)) / 2;
                    SiteHighlight.Draw(g, title, Theme.F(10f, FontStyle.Bold), new Rectangle(tx, titleY, tw, Theme.Px(22)), Theme.Text, highlightQuery, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    if (hasDesc) SiteHighlight.Draw(g, sub, Theme.F(8.6f), new Rectangle(tx, r.Y + Theme.Px(34), tw, Theme.Px(20)), Theme.Dim, highlightQuery, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                Theme.RoundControl(this, Theme.Px(10));
                UpdateScroll();
                Invalidate();
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                Focus();
                int idx = IndexAt(e.Location);
                if (e.Button == MouseButtons.Left)
                {
                    bool ctrl = (Control.ModifierKeys & Keys.Control) != 0;
                    ctrlClick = ctrl;
                    collapseMulti = false;
                    if (ctrl && idx >= 0)
                    {
                        // 普通单击只记在 SelectedIndex 里（不在 MultiSelected）：第一次 Ctrl+单击时
                        // 要先把原来单选的那张并进多选，否则用户先点 A 再 Ctrl 点 B 会变成只选 B。
                        if (MultiSelected.Count == 0 && SelectedIndex >= 0 && SelectedIndex < Items.Count)
                        {
                            if (SelectedIndex == idx)
                            {
                                // Ctrl+单击当前唯一选中的卡片：按系统习惯取消选中
                                SelectedIndex = -1;
                            }
                            else
                            {
                                MultiSelected.Add(SelectedIndex);
                                MultiSelected.Add(idx);
                                SelectedIndex = idx;
                            }
                        }
                        else if (MultiSelected.Contains(idx))
                        {
                            MultiSelected.Remove(idx);
                            if (MultiSelected.Count == 0) SelectedIndex = -1;
                            else
                            {
                                MultiSelected.Sort();
                                SelectedIndex = MultiSelected[0];
                            }
                        }
                        else
                        {
                            MultiSelected.Add(idx);
                            SelectedIndex = idx;
                        }
                    }
                    else if (idx >= 0 && MultiSelected.Contains(idx) && MultiSelected.Count > 1 && !ctrl)
                    {
                        // 按住已多选的卡片：先保留多选，拖起时整组一起移动；
                        // 若只是单击这类卡片，松手时再收敛成单选。
                        SelectedIndex = idx;
                        collapseMulti = true;
                    }
                    else
                    {
                        MultiSelected.Clear();
                        if (idx != SelectedIndex) SelectedIndex = idx;
                    }
                    dragFrom = (idx >= 0 && (SelectedIndex == idx || MultiSelected.Contains(idx))) ? idx : -1;
                    dragStart = e.Location; dragging = false; if (dragFrom >= 0) Capture = true;
                    Invalidate();
                }
                else if (e.Button == MouseButtons.Right)
                {
                    // 右键落在多选内保留批量菜单；落在别的卡片/空白处则清掉旧多选，避免后续删除操作错删旧集合
                    if (idx >= 0)
                    {
                        SelectedIndex = idx;
                        if (!MultiSelected.Contains(idx)) MultiSelected.Clear();
                    }
                    else
                    {
                        // 右键空白处与左键空白处一致：清掉旧单选/多选，避免随后按 Delete 误删旧卡片
                        MultiSelected.Clear();
                        SelectedIndex = -1;
                    }
                    Invalidate();
                    if (ItemContext != null) ItemContext(idx >= 0 ? Items[idx] : null, PointToScreen(e.Location));
                }
                base.OnMouseDown(e);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                int idx = IndexAt(e.Location);
                if (idx != hover) { hover = idx; Invalidate(); }
                if (e.Button == MouseButtons.Left && dragFrom >= 0 && !dragging)
                {
                    if (Math.Abs(e.X - dragStart.X) + Math.Abs(e.Y - dragStart.Y) > Theme.Px(8))
                    {
                        dragging = true;
                        List<SiteItem> moveList = SelectedItemsForDrag();
                        if (moveList.Count > 1)
                        {
                            // 多选整体拖动：复用文本快贴多选幽灵的叠卡样式和「共 N …」徽章
                            DragStack.ShowForSites(moveList, CardW, Theme.Px(CardH));
                            ghostShown = true;
                        }
                        else if (moveList.Count == 1)
                        {
                            SiteItem si = moveList[0];
                            string title = string.IsNullOrEmpty(si.Title) ? SitesStore.TitleOf(si.Url, "") : si.Title;
                            string sub = string.IsNullOrEmpty(si.Description) ? "" : si.Description;
                            DragStack.ShowSized(title, sub, CardW, Theme.Px(CardH));
                            ghostShown = true;
                        }
                    }
                }
                if (dragging)
                {
                    if (DragHover != null) DragHover(PointToScreen(e.Location));
                }
                base.OnMouseMove(e);
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && dragFrom >= 0)
                {
                    int to = IndexAt(e.Location);
                    bool handled = false;
                    if (dragging && dragFrom < Items.Count && Items[dragFrom] != null && DropToGroup != null)
                    {
                        List<SiteItem> moveList = SelectedItemsForDrag();
                        if (moveList.Count > 0) handled = DropToGroup(moveList, PointToScreen(e.Location));
                    }
                    if (!handled)
                    {
                        if (dragging && to >= 0 && to != dragFrom && ReorderRequested != null)
                        {
                            List<SiteItem> movingList = SelectedItemsForDrag();
                            SiteItem target = to < Items.Count ? Items[to] : null;
                            if (movingList.Count > 0 && target != null && !movingList.Contains(target))
                                ReorderRequested(movingList, target, dragFrom < to);
                        }
                        else if (!dragging && !ctrlClick && (Control.ModifierKeys & Keys.Control) == 0 && to == dragFrom && to >= 0 && ItemActivated != null)
                        {
                            if (!(to == lastActivateIdx && (DateTime.Now - lastActivate).TotalMilliseconds < 700))
                            {
                                lastActivateIdx = to; lastActivate = DateTime.Now;
                                ItemActivated(Items[to]);
                            }
                        }
                    }
                }
                if (!dragging && !ctrlClick && collapseMulti) MultiSelected.Clear();
                dragging = false; dragFrom = -1; ctrlClick = false; collapseMulti = false; Capture = false;
                if (DragHoverEnd != null) DragHoverEnd();
                if (ghostShown) { try { DragStack.HideTip(); } catch { } ghostShown = false; }
                base.OnMouseUp(e);
            }
            // 删除操作使用的选中项：有多选时返回全部多选项，否则返回当前单选项
            public List<SiteItem> SelectedItems()
            {
                List<SiteItem> list = new List<SiteItem>();
                if (MultiSelected.Count > 0)
                {
                    List<int> idxs = new List<int>(MultiSelected);
                    idxs.Sort();
                    for (int k = 0; k < idxs.Count; k++)
                    {
                        int i = idxs[k];
                        if (i >= 0 && i < Items.Count && Items[i] != null && !list.Contains(Items[i])) list.Add(Items[i]);
                    }
                }
                else if (SelectedIndex >= 0 && SelectedIndex < Items.Count && Items[SelectedIndex] != null)
                    list.Add(Items[SelectedIndex]);
                return list;
            }
            // 当前拖动的卡片集合：若握住的是多选中的一张，则返回全部选中项（按列表顺序、去重）
            List<SiteItem> SelectedItemsForDrag()
            {
                List<SiteItem> list = new List<SiteItem>();
                if (dragFrom >= 0 && MultiSelected.Contains(dragFrom) && MultiSelected.Count > 1)
                {
                    List<int> idxs = new List<int>(MultiSelected);
                    idxs.Sort();
                    for (int k = 0; k < idxs.Count; k++)
                    {
                        int i = idxs[k];
                        if (i >= 0 && i < Items.Count && Items[i] != null && !list.Contains(Items[i])) list.Add(Items[i]);
                    }
                }
                if (list.Count == 0 && dragFrom >= 0 && dragFrom < Items.Count && Items[dragFrom] != null) list.Add(Items[dragFrom]);
                return list;
            }
            protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); if (DragHoverEnd != null) DragHoverEnd(); base.OnMouseLeave(e); }
            protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture && dragging) { dragging = false; dragFrom = -1; } if (!Capture) collapseMulti = false; if (!Capture && DragHoverEnd != null) DragHoverEnd(); if (!Capture && ghostShown) { DragStack.HideTip(); ghostShown = false; } base.OnMouseCaptureChanged(e); }
            protected override bool IsInputKey(Keys keyData)
            {
                Keys k = keyData & Keys.KeyCode;
                if (k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || k == Keys.Home || k == Keys.End || k == Keys.PageUp || k == Keys.PageDown) return true;
                return base.IsInputKey(keyData);
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (Items.Count == 0) { base.OnKeyDown(e); return; }
                Keys k = e.KeyCode;
                // Delete 只删当前真实选区；不能在空选区时先把第一张卡片选上再删掉
                if (k == Keys.Delete)
                {
                    List<SiteItem> sel = SelectedItems();
                    if (DeleteRequested != null && sel.Count > 0) DeleteRequested(sel);
                    e.Handled = true;
                    return;
                }
                if (k == Keys.Enter)
                {
                    if (SelectedIndex < 0) SelectedIndex = 0;
                    if (ItemActivated != null) ItemActivated(SelectedItem);
                    e.Handled = true;
                    return;
                }
                if (k != Keys.Left && k != Keys.Right && k != Keys.Up && k != Keys.Down &&
                    k != Keys.Home && k != Keys.End && k != Keys.PageUp && k != Keys.PageDown)
                {
                    base.OnKeyDown(e);
                    return;
                }
                if (SelectedIndex < 0) SelectedIndex = 0;
                int cols = Cols;
                if (k == Keys.Left) SelectedIndex = Math.Max(0, SelectedIndex - 1);
                else if (k == Keys.Right) SelectedIndex = Math.Min(Items.Count - 1, SelectedIndex + 1);
                else if (k == Keys.Up) SelectedIndex = Math.Max(0, SelectedIndex - cols);
                else if (k == Keys.Down) SelectedIndex = Math.Min(Items.Count - 1, SelectedIndex + cols);
                else if (k == Keys.PageUp) SelectedIndex = Math.Max(0, SelectedIndex - cols * VisibleRows());
                else if (k == Keys.PageDown) SelectedIndex = Math.Min(Items.Count - 1, SelectedIndex + cols * VisibleRows());
                else if (k == Keys.Home) SelectedIndex = 0;
                else if (k == Keys.End) SelectedIndex = Items.Count - 1;
                // 键盘移动选中项后旧的多选集合已不代表当前选区，必须清掉，否则 Delete 会删到旧的多选项
                MultiSelected.Clear();
                EnsureVisibleSelected();
                Invalidate();
                e.Handled = true;
            }
            int VisibleRows()
            {
                int rh = Math.Max(1, Theme.Px(RowH));
                return Math.Max(1, Math.Max(1, ClientSize.Height) / rh);
            }
            void EnsureVisibleSelected()
            {
                if (SelectedIndex < 0 || SelectedIndex >= Items.Count) return;
                int row = SelectedIndex / Cols;
                int top = Theme.Px(10) + row * Theme.Px(RowH);
                int bottom = top + Theme.Px(CardH);
                int viewTop = scrollY;
                int viewBottom = viewTop + ClientSize.Height;
                if (top < viewTop) SetScrollY(Math.Max(0, top - Theme.Px(10)));
                else if (bottom > viewBottom) SetScrollY(bottom - ClientSize.Height + Theme.Px(10));
                Invalidate();
            }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                // 先乘后除，触控板小 Delta 也能滚动；只做竖向滚动，不产生横向滚动条。
                SetScrollY(scrollY - e.Delta * Theme.Px(30) * 2 / 120);
                base.OnMouseWheel(e);
            }
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                if (vs != null) Theme.DarkScroll(vs);
                UpdateScroll();
            }
        }
    }

    /// <summary>添加/编辑网址对话框。</summary>
    class RoundPanel : Panel
    {
        public Color Fill = Theme.Card;
        public int Radius = 10;
        public RoundPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            SmoothingMode oldSm = g.SmoothingMode;
            PixelOffsetMode oldPx = g.PixelOffsetMode;
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                // 不套 Region：Region 会把圆角处的 1px 描边硬裁掉，留下锯齿和不闭合的浅色毛边。
                // 改用父容器底色铺底 + 完整圆角填充 + 1px 圆角环描边，四边与圆角都完整落在控件内。
                Color outer = Parent != null && Parent.BackColor.A == 255 ? Parent.BackColor : Theme.Bg;
                using (SolidBrush b = new SolidBrush(outer)) g.FillRectangle(b, ClientRectangle);
                Rectangle r = new Rectangle(0, 0, Width, Height);
                Theme.FillRound(g, r, Theme.Px(Radius), Fill);
                Theme.StrokeRound(g, r, Theme.Px(Radius), Theme.BorderSoft);
            }
            finally
            {
                g.SmoothingMode = oldSm;
                g.PixelOffsetMode = oldPx;
            }
        }
    }

    class PickItem
    {
        public string Id, Text;
        public PickItem(string id, string text) { Id = id; Text = text; }
    }

    class CategoryPickList : Control
    {
        public List<PickItem> Items = new List<PickItem>();
        public string SelectedId = "";
        public event Action<string> ItemClicked;
        int hover = -1, scrollY, rowH;
        public CategoryPickList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Card;
            Font = Theme.F(9.3f);
            TabStop = true;
            rowH = Theme.Px(28);
        }
        int MaxScroll { get { return Math.Max(0, Items.Count * rowH - ClientSize.Height); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = e.Y + scrollY;
            int hi = h < 0 ? -1 : h / Math.Max(1, rowH);
            if (hi < 0 || hi >= Items.Count) hi = -1;
            if (hi != hover) { hover = hi; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Delta == 0) return;
            // 先乘后除：触控板小 Delta 按比例滚动，常规滚轮（120）仍是 3 行
            scrollY = Math.Max(0, Math.Min(MaxScroll, scrollY - e.Delta * rowH * 3 / 120));
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (MaxScroll > 0 && e.X >= Width - Theme.Px(12))
            {
                int trackH = Math.Max(1, Height - 8);
                scrollY = (int)((long)MaxScroll * Math.Max(0, Math.Min(trackH, e.Y - 4)) / trackH);
                Invalidate();
                return;
            }
            int h = e.Y + scrollY;
            int hi = h >= 0 ? h / Math.Max(1, rowH) : -1;
            if (e.Button == MouseButtons.Left && hi >= 0 && hi < Items.Count)
            {
                SelectedId = Items[hi].Id ?? "";
                Invalidate();
                if (ItemClicked != null) ItemClicked(SelectedId);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Card);
            scrollY = Math.Max(0, Math.Min(MaxScroll, scrollY));
            int first = Math.Max(0, scrollY / Math.Max(1, rowH));
            int last = Math.Min(Items.Count - 1, (scrollY + ClientSize.Height) / Math.Max(1, rowH));
            int edge = Theme.Px(2), sideGap = Theme.Px(12), inset = Theme.Px(1);
            int cbSize = Theme.Px(16);
            for (int i = first; i <= last; i++)
            {
                int y = i * rowH - scrollY;
                Rectangle r = new Rectangle(edge, y + inset, Width - sideGap, rowH - inset * 2);
                if (i == hover) Theme.FillRound(g, r, Theme.Px(6), Theme.Hover);
                bool chk = (Items[i].Id ?? "") == (SelectedId ?? "");
                Rectangle cb = new Rectangle(Theme.Px(10), y + (rowH - cbSize) / 2, cbSize, cbSize);
                if (chk)
                {
                    Theme.FillRound(g, cb, Theme.Px(4), Theme.Accent);
                    using (Pen p = new Pen(Color.White, Theme.Px(2)))
                        g.DrawLines(p, new Point[] {
                            new Point(cb.X + Theme.Px(4), cb.Y + Theme.Px(8)),
                            new Point(cb.X + Theme.Px(7), cb.Y + Theme.Px(11)),
                            new Point(cb.X + Theme.Px(12), cb.Y + Theme.Px(5)) });
                }
                else Theme.StrokeRound(g, cb, Theme.Px(4), Theme.Border);
                string txt = Items[i].Text ?? "";
                Rectangle textRect = new Rectangle(Theme.Px(34), y, Math.Max(Theme.Px(10), Width - Theme.Px(46)), rowH);
                Theme.Txt(g, txt, Font, Theme.Text, textRect, Theme.LeftMid);
            }
            if (MaxScroll > 0)
            {
                int trackX = Width - Theme.Px(7);
                int trackH = Height - Theme.Px(8);
                Theme.FillRound(g, new Rectangle(trackX, Theme.Px(4), Theme.Px(4), trackH), Theme.Px(2), Theme.BorderSoft);
                int thumbH = Math.Max(Theme.Px(20), (int)((long)Height * Height / Math.Max(1, Items.Count * rowH)));
                int thumbY = Theme.Px(4) + (int)((long)Math.Max(0, trackH - thumbH) * scrollY / MaxScroll);
                Theme.FillRound(g, new Rectangle(trackX, thumbY, Theme.Px(4), thumbH), Theme.Px(2), Theme.Dim);
            }
        }
    }

    class CategoryPickerBox : Control
    {
        public string DisplayText = "";
        public event EventHandler Clicked;
        bool hover;
        public CategoryPickerBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.F(9.4f);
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
            Theme.Txt(g, DisplayText, Font, Theme.Text, new Rectangle(Theme.Px(11), 0, Width - Theme.Px(36), Height), Theme.LeftMid);
            int cx = Width - Theme.Px(17), cy = Height / 2;
            using (Pen p = new Pen(Theme.Dim, 1.4f))
                g.DrawLines(p, new Point[] { new Point(cx - Theme.Px(4), cy - Theme.Px(2)), new Point(cx, cy + Theme.Px(2)), new Point(cx + Theme.Px(4), cy - Theme.Px(2)) });
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Focus(); base.OnMouseDown(e); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && Clicked != null) Clicked(this, EventArgs.Empty);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down || e.KeyCode == Keys.F4)
            { e.Handled = true; if (Clicked != null) Clicked(this, EventArgs.Empty); return; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    class CategoryDropForm : Form
    {
        public event Action<string, string> Picked;
        public Rectangle AnchorScreenRect;   // 宿主分类选择框的屏幕矩形：点它时交给 Clicked 做收起切换
        CategoryPickList left, right;
        string selectedCat, selectedSub;
        public CategoryDropForm(string catId, string subId)
        {
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Card;
            ClientSize = new Size(Theme.Px(470), Theme.Px(236));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            KeyPreview = true;
            selectedCat = catId; selectedSub = subId;
            left = new CategoryPickList(); left.SetBounds(Theme.Px(10), Theme.Px(10), Theme.Px(222), Theme.Px(216)); Controls.Add(left);
            right = new CategoryPickList(); right.SetBounds(Theme.Px(240), Theme.Px(10), Theme.Px(220), Theme.Px(216)); Controls.Add(right);
            SitesStore.I.EnsureDefaults();
            for (int i = 0; i < SitesStore.I.Categories.Count; i++)
                left.Items.Add(new PickItem(SitesStore.I.Categories[i].Id, SitesStore.I.Categories[i].Name));
            left.SelectedId = selectedCat;
            FillRight(selectedCat, selectedSub);
            left.ItemClicked += delegate(string id) { selectedCat = id; selectedSub = ""; left.SelectedId = id; FillRight(id, ""); };
            right.ItemClicked += delegate(string id) { Pick(id); };
            Deactivate += delegate
            {
                try
                {
                    // 鼠标点在分类选择框上时先别因失活关掉：等 MouseUp 的 Clicked 进 OpenCategoryDrop，
                    // 由它判断“本来开着就收起”，否则这里先关掉后 Clicked 会把下拉当成关闭状态又重开。
                    if (Win.IsLeftMouseDown() && AnchorScreenRect.Contains(Cursor.Position)) return;
                    BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) Close(); });
                }
                catch { }
            };
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
        }
        void FillRight(string catId, string wantSub)
        {
            right.Items.Clear();
            SiteCategory c = SitesStore.I.FindCategory(catId);
            right.Items.Add(new PickItem("", "（无二级分类）"));
            bool found = false;
            if (c != null)
            {
                for (int i = 0; i < c.Children.Count; i++)
                {
                    right.Items.Add(new PickItem(c.Children[i].Id, c.Children[i].Name));
                    if (c.Children[i].Id == wantSub) found = true;
                }
            }
            right.SelectedId = found ? wantSub : "";
            right.Invalidate();
            left.Invalidate();
        }
        void Pick(string subId)
        {
            selectedSub = subId ?? "";
            if (Picked != null) Picked(selectedCat, selectedSub);
            Close();
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 边框向内缩 1px，避免被窗体 Region 裁掉一半而显得像一条发白的毛边
            Color frame = Theme.IsLight ? Color.FromArgb(190, 195, 207) : Color.FromArgb(72, 72, 88);
            Theme.StrokeRound(g, new Rectangle(1, 1, Width - 1, Height - 1), Theme.WindowRadius, frame);
            using (Pen p = new Pen(Theme.BorderSoft, Theme.Px(1)))
                g.DrawLine(p, Theme.Px(234), Theme.Px(12), Theme.Px(234), Height - Theme.Px(12));
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Theme.ApplyWindowRegion(this); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.ApplyWindowRegion(this); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); }
    }

    class SitesEditDialog : Form
    {
        public SiteItem Result;
        TextBox tbUrl, tbTitle, tbDesc;
        PickBox cbMode;
        CategoryPickerBox catPicker;
        CategoryDropForm catDrop;
        Label lblTitleCount, lblDescCount, lblFetch;
        List<OpenModeOption> modeOptions;
        RButton btnFetch, btnClose, btnClearUrl;
        PictureBox iconPreview;
        bool previewIsFallback;
        RoundPanel cardBox, titleBox, descBox, inputBox;
        byte[] pendingIconBytes;
        string pendingSiteId;
        string lastAutoTitle = "";
        string selectedCatId = "fav", selectedSubId = "";

        public SitesEditDialog(SiteItem src, string catId, string subId)
        {
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.Px(560), Theme.Px(528));
            Text = src == null ? "添加网址" : "编辑网址";
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.F(9.2f);
            ShowInTaskbar = false;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
            MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left && e.Y < Theme.Px(44)) BeginFormDrag(e); };
            MouseMove += delegate(object s, MouseEventArgs e) { DragFormMove(e); };
            MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) EndFormDrag(); };
            // 新图标永远写到全新的临时文件名下：编辑时若沿用 src.Id，保存前就把原站点的旧图标覆盖了，
            // 万一随后因“网址已存在”等校验被拒，旧图标已经回不来。真正落库时由调用方替换旧文件并删旧图标。
            pendingSiteId = Guid.NewGuid().ToString("N");

            Label title = new Label();
            title.Text = Text;
            title.Font = Theme.F(11f, FontStyle.Bold);
            title.ForeColor = Theme.Text;
            title.BackColor = Color.Transparent;
            title.SetBounds(Theme.Px(24), Theme.Px(14), Theme.Px(320), Theme.Px(24));
            title.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) BeginFormDrag(e); };
            title.MouseMove += delegate(object s, MouseEventArgs e) { DragFormMove(e); };
            title.MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) EndFormDrag(); };
            Controls.Add(title);

            btnClose = new RButton();
            btnClose.Text = ""; btnClose.Icon = "Clear"; btnClose.IconScale = 0.44f; btnClose.Kind = BtnKind.Ghost; btnClose.Borderless = true; btnClose.Font = Theme.F(12f); btnClose.OnCard = false;
            btnClose.SetBounds(ClientSize.Width - Theme.Px(40), Theme.Px(8), Theme.Px(28), Theme.Px(28));
            btnClose.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnClose);

            inputBox = new RoundPanel(); inputBox.Fill = Theme.Field; inputBox.BackColor = Theme.Field; inputBox.Radius = 10;
            inputBox.SetBounds(Theme.Px(24), Theme.Px(52), Theme.Px(512), Theme.Px(42)); Controls.Add(inputBox);
            tbUrl = MakeInput("请输入一个网址试试", 12, 8, 450, 26, false);
            tbUrl.MaxLength = 2048;
            tbUrl.BackColor = Theme.Field;
            tbUrl.Text = src == null ? "" : src.Url;
            inputBox.Controls.Add(tbUrl);
            btnClearUrl = new RButton();
            btnClearUrl.Text = ""; btnClearUrl.Icon = "Clear"; btnClearUrl.IconScale = 0.42f; btnClearUrl.Kind = BtnKind.Ghost; btnClearUrl.Borderless = true; btnClearUrl.Font = Theme.F(11f); btnClearUrl.OnCard = false;
            btnClearUrl.SetBounds(inputBox.Width - Theme.Px(34), Theme.Px(7), Theme.Px(28), Theme.Px(28));
            btnClearUrl.BackColor = Theme.Field;
            btnClearUrl.Click += delegate { tbUrl.Text = ""; tbUrl.Focus(); };
            inputBox.Controls.Add(btnClearUrl);

            cardBox = new RoundPanel(); cardBox.Fill = Theme.Card; cardBox.Radius = 10;
            cardBox.SetBounds(Theme.Px(24), Theme.Px(108), Theme.Px(512), Theme.Px(204)); Controls.Add(cardBox);
            iconPreview = new PictureBox();
            iconPreview.SetBounds(Theme.Px(18), Theme.Px(46), Theme.Px(56), Theme.Px(56));
            iconPreview.SizeMode = PictureBoxSizeMode.Zoom;
            iconPreview.BackColor = Theme.Card;
            cardBox.Controls.Add(iconPreview);

            titleBox = new RoundPanel(); titleBox.Fill = Theme.Field; titleBox.BackColor = Theme.Field; titleBox.Radius = 10;
            titleBox.SetBounds(Theme.Px(92), Theme.Px(16), Theme.Px(300), Theme.Px(34)); cardBox.Controls.Add(titleBox);
            tbTitle = MakeInput("请输入网站标题", 10, 4, 280, 26, false);
            tbTitle.MaxLength = SitesStore.TitleMax;
            tbTitle.BackColor = Theme.Field;
            tbTitle.Text = src == null ? "" : src.Title;
            titleBox.Controls.Add(tbTitle);
            lblTitleCount = new Label();
            lblTitleCount.AutoSize = false; lblTitleCount.TextAlign = ContentAlignment.MiddleRight;
            lblTitleCount.ForeColor = Theme.Dim2; lblTitleCount.BackColor = Color.Transparent;
            lblTitleCount.SetBounds(Theme.Px(396), Theme.Px(22), Theme.Px(96), Theme.Px(22)); cardBox.Controls.Add(lblTitleCount);

            descBox = new RoundPanel(); descBox.Fill = Theme.Field; descBox.BackColor = Theme.Field; descBox.Radius = 10;
            descBox.SetBounds(Theme.Px(92), Theme.Px(58), Theme.Px(300), Theme.Px(96)); cardBox.Controls.Add(descBox);
            tbDesc = MakeInput("请输入网站简介", 10, 8, 280, 80, true);
            tbDesc.MaxLength = SitesStore.DescMax;
            tbDesc.BackColor = Theme.Field;
            tbDesc.Text = src == null ? "" : src.Description;
            descBox.Controls.Add(tbDesc);
            // 三个输入框都是 HintBox：Esc 会被 WndProc 吞掉只发 SpecialKey，窗体 KeyDown 收不到
            Action<HintBox> attachEsc = delegate(HintBox b)
            {
                b.SpecialKey += delegate(Keys k)
                {
                    if (k != Keys.Escape) return;
                    DialogResult = DialogResult.Cancel;
                    Close();
                };
            };
            attachEsc((HintBox)tbUrl);
            attachEsc((HintBox)tbTitle);
            attachEsc((HintBox)tbDesc);
            lblDescCount = new Label();
            lblDescCount.AutoSize = false; lblDescCount.TextAlign = ContentAlignment.BottomRight;
            lblDescCount.ForeColor = Theme.Dim2; lblDescCount.BackColor = Color.Transparent;
            lblDescCount.SetBounds(Theme.Px(396), Theme.Px(118), Theme.Px(96), Theme.Px(20)); cardBox.Controls.Add(lblDescCount);

            lblFetch = new Label();
            lblFetch.AutoSize = false; lblFetch.ForeColor = Theme.Dim2; lblFetch.BackColor = Color.Transparent;
            lblFetch.SetBounds(Theme.Px(92), Theme.Px(166), Theme.Px(286), Theme.Px(22)); cardBox.Controls.Add(lblFetch);

            btnFetch = new RButton();
            btnFetch.Text = "获取标题/图标";
            btnFetch.Kind = BtnKind.Primary;
            btnFetch.Font = Theme.F(9f);
            btnFetch.SetBounds(Theme.Px(388), Theme.Px(158), Theme.Px(108), Theme.Px(32));
            btnFetch.Click += delegate { FetchTitleAndIcon(); };
            cardBox.Controls.Add(btnFetch);

            AddLabel("*", 24, 324, Theme.Danger, 12);
            AddLabel("所在分类", 36, 324, Theme.Text, 140);
            catPicker = new CategoryPickerBox();
            catPicker.SetBounds(Theme.Px(24), Theme.Px(348), Theme.Px(512), Theme.Px(38));
            catPicker.Clicked += delegate { OpenCategoryDrop(); };
            Controls.Add(catPicker);

            AddLabel("打开方式", 24, 404, Theme.Text, 160);
            cbMode = new PickBox();
            cbMode.Font = Theme.F(9.4f);
            cbMode.SetBounds(Theme.Px(24), Theme.Px(428), Theme.Px(248), Theme.Px(34));
            Controls.Add(cbMode);

            SitesStore.I.EnsureDefaults();
            modeOptions = SitesStore.AvailableOpenModes();
            int wantedMode = src == null ? 0 : src.OpenMode;
            bool hasWanted = false;
            for (int i = 0; i < modeOptions.Count; i++) if (modeOptions[i].Mode == wantedMode) hasWanted = true;
            if (!hasWanted) modeOptions.Add(new OpenModeOption(wantedMode, SitesStore.OpenModeName(wantedMode) + "（当前未检测到，打开时回退默认）"));
            for (int i = 0; i < modeOptions.Count; i++) cbMode.Items.Add(modeOptions[i].Name);
            int modeIdx = 0;
            for (int i = 0; i < modeOptions.Count; i++) if (modeOptions[i].Mode == wantedMode) { modeIdx = i; break; }
            if (modeOptions.Count > 0) cbMode.SelectedIndex = modeIdx;


            RButton ok = new RButton(); ok.Text = "保存"; ok.Kind = BtnKind.Primary;
            ok.SetBounds(Theme.Px(300), Theme.Px(480), Theme.Px(100), Theme.Px(36)); ok.Click += delegate { SaveDlg(); }; Controls.Add(ok);
            RButton cancel = new RButton(); cancel.Text = "取消"; cancel.Kind = BtnKind.Ghost;
            cancel.SetBounds(Theme.Px(412), Theme.Px(480), Theme.Px(100), Theme.Px(36)); cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); }; Controls.Add(cancel);

            tbTitle.TextChanged += delegate { UpdateCounts(); UpdateFallback(); };
            tbDesc.TextChanged += delegate { UpdateCounts(); };
            tbUrl.TextChanged += delegate
            {
                if (btnClearUrl != null) btnClearUrl.Visible = tbUrl.TextLength > 0;
                pendingIconBytes = null;
                ClearPreview();
                // 编辑已有网址时，改 URL 只是丢弃尚未保存的新抓取图标，旧图标保存时仍会保留，预览也要保持一致
                if (src != null)
                {
                    string oldFav = SitesStore.SiteFaviconPath(src);
                    if (oldFav.Length > 0)
                    {
                        try { using (Image im = Image.FromFile(oldFav)) { iconPreview.Image = new Bitmap(im); previewIsFallback = false; } }
                        catch { }
                    }
                }
                string u = SitesStore.NormalizeUrl(tbUrl.Text);
                string h = u.Length > 0 ? SitesStore.HostOf(u) : "";
                if (tbTitle.TextLength == 0 || (!string.IsNullOrEmpty(lastAutoTitle) && tbTitle.Text == lastAutoTitle))
                {
                    string auto = SitesStore.AutoTitleFromHost(h);
                    tbTitle.Text = auto;
                    lastAutoTitle = auto;
                }
                lblFetch.Text = "";
                UpdateFallback();
            };
            if (src != null)
            {
                string fav = SitesStore.SiteFaviconPath(src);
                if (fav.Length > 0) { try { using (Image im = Image.FromFile(fav)) { iconPreview.Image = new Bitmap(im); previewIsFallback = false; } } catch { } }
            }
            string wantedCat = src == null ? catId : src.CategoryId;
            string wantedSub = src == null ? subId : src.SubCategoryId;
            selectedCatId = SitesStore.I.FindCategory(wantedCat) != null ? wantedCat : (SitesStore.I.Categories.Count > 0 ? SitesStore.I.Categories[0].Id : "fav");
            BuildSubList(wantedSub);
            UpdateCounts();
            UpdateFallback();
            if (btnClearUrl != null) btnClearUrl.Visible = tbUrl.TextLength > 0;
            if (src == null) tbUrl.Focus();
        }

        bool formDragging; Point formDragOffset;
        void BeginFormDrag(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            formDragging = true; formDragOffset = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top); Capture = true;
        }
        void DragFormMove(MouseEventArgs e)
        {
            if (!formDragging) return;
            Point p = Cursor.Position; Location = new Point(p.X - formDragOffset.X, p.Y - formDragOffset.Y);
        }
        void EndFormDrag() { formDragging = false; Capture = false; }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) formDragging = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Theme.ApplyWindowRegion(this); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.ApplyWindowRegion(this); }

        void BuildSubList(string preferredSub)
        {
            SiteCategory c = SitesStore.I.FindCategory(selectedCatId);
            if (c == null && SitesStore.I.Categories.Count > 0) { c = SitesStore.I.Categories[0]; selectedCatId = c.Id; }
            bool found = false;
            string subName = "";
            if (c != null)
            {
                for (int i = 0; i < c.Children.Count; i++)
                {
                    if (c.Children[i].Id == preferredSub) { found = true; subName = c.Children[i].Name; break; }
                }
            }
            selectedSubId = found ? preferredSub : "";
            string path = c != null ? c.Name : "";
            if (subName.Length > 0) path += " / " + subName;
            if (catPicker != null) { catPicker.DisplayText = path; catPicker.Invalidate(); }
        }

        void OpenCategoryDrop()
        {
            if (catDrop != null && !catDrop.IsDisposed && catDrop.Visible) { catDrop.Close(); catDrop = null; return; }
            catDrop = new CategoryDropForm(selectedCatId, selectedSubId);
            catDrop.AnchorScreenRect = catPicker.RectangleToScreen(catPicker.ClientRectangle);
            Point p = catPicker.PointToScreen(new Point(0, catPicker.Height + Theme.Px(2)));
            Rectangle wa = Screen.FromControl(catPicker).WorkingArea;
            if (p.Y + catDrop.Height > wa.Bottom && p.Y - catPicker.Height - catDrop.Height > wa.Top)
                p = new Point(p.X, p.Y - catDrop.Height - catPicker.Height - Theme.Px(4));
            int maxX = wa.Right - catDrop.Width;
            if (maxX < wa.Left) maxX = wa.Left;
            int maxY = wa.Bottom - catDrop.Height;
            if (maxY < wa.Top) maxY = wa.Top;
            if (p.X > maxX) p.X = maxX;
            if (p.X < wa.Left) p.X = wa.Left;
            if (p.Y > maxY) p.Y = maxY;
            if (p.Y < wa.Top) p.Y = wa.Top;
            catDrop.Location = p;
            Form owner = FindForm();
            CategoryDropForm d = catDrop;
            d.Picked += delegate(string cid, string sid) { selectedCatId = cid; selectedSubId = sid; BuildSubList(sid); catPicker.Focus(); };
            if (owner != null) d.Show(owner); else d.Show();
        }

        HintBox MakeInput(string hint, int x, int y, int w, int h, bool multiline)
        {
            HintBox t = new HintBox();
            t.AutoSize = false;
            t.Hint = hint;
            t.HintWhenFocused = true;
            t.KeepBackColor = true;
            t.BorderStyle = BorderStyle.None;
            t.BackColor = Theme.Card;
            t.ForeColor = Theme.Text;
            t.Font = Theme.F(9.4f);
            t.Multiline = multiline;
            if (multiline)
            {
                t.ScrollBars = ScrollBars.None;
                t.SetBounds(Theme.Px(x), Theme.Px(y), Theme.Px(w), Theme.Px(h));
            }
            else
            {
                // 单行原生 TextBox 的文字靠控件顶部排，控件比字体高时会偏上；
                // 这里把控件本身压缩到字体自然高度并在原来的槽位里垂直居中。
                int pref = t.PreferredHeight;
                int top = Theme.Px(y) + (Theme.Px(h) - pref) / 2;
                if (top < 0) top = 0;
                t.SetBounds(Theme.Px(x), top, Theme.Px(w), pref);
            }
            return t;
        }

        void UpdateCounts()
        {
            if (lblTitleCount != null) lblTitleCount.Text = tbTitle.TextLength + "/" + SitesStore.TitleMax;
            if (lblDescCount != null) lblDescCount.Text = tbDesc.TextLength + "/" + SitesStore.DescMax;
        }
        void ClearPreview()
        {
            previewIsFallback = false;
            if (iconPreview != null && iconPreview.Image != null)
            {
                Image old = iconPreview.Image;
                iconPreview.Image = null;
                old.Dispose();
            }
        }
        void UpdateFallback()
        {
            if (iconPreview == null) return;
            // 抓取/旧网站的真实图标不动；占位文字图标在说明变化时要跟着重画首字
            if (iconPreview.Image != null && !previewIsFallback) return;
            if (iconPreview.Image != null)
            {
                Image old = iconPreview.Image;
                iconPreview.Image = null;
                old.Dispose();
            }
            try
            {
                int px = Theme.Px(56), inset = Theme.Px(2), inner = px - inset * 2;
                Bitmap b = new Bitmap(px, px);
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Theme.Card);
                    Theme.FillRound(g, new Rectangle(inset, inset, inner, inner), Theme.Px(14), Theme.AccentSoft);
                    string rawTitle = tbTitle != null ? tbTitle.Text.Trim() : "";
                    string ch = TextUtil.FirstChar(rawTitle);
                    if (ch.Length == 0) ch = "网";
                    using (Font f = new Font(Theme.F(14f), FontStyle.Bold))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        using (SolidBrush br = new SolidBrush(Theme.Accent))
                            g.DrawString(ch, f, br, new RectangleF(inset, inset, inner, inner), sf);
                    }
                }
                iconPreview.Image = b;
                previewIsFallback = true;
            }
            catch { }
        }
        void FetchTitleAndIcon()
        {
            string url = SitesStore.NormalizeUrl(tbUrl.Text);
            if (url.Length == 0) { lblFetch.ForeColor = Theme.Danger; lblFetch.Text = "请先输入有效网址"; tbUrl.Focus(); return; }
            btnFetch.Enabled = false;
            btnFetch.Text = "获取中…";
            lblFetch.ForeColor = Theme.Dim2;
            lblFetch.Text = "正在获取标题和图标…";
            string fetchUrl = url;
            SitesStore.FetchPreviewAsync(url, delegate(string title, string desc, byte[] bytes)
            {
                try
                {
                    // 回调在后台线程：只通过 BeginInvoke 回 UI 线程，绝不在没有窗口句柄时直接改控件。
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (SitesStore.NormalizeUrl(tbUrl.Text) == fetchUrl) ApplyFetched(title, desc, bytes);
                        else { btnFetch.Enabled = true; btnFetch.Text = "获取标题/图标"; }
                    });
                }
                catch { }
            });
        }
        void ApplyFetched(string title, string desc, byte[] bytes)
        {
            if (IsDisposed) return;
            btnFetch.Enabled = true;
            btnFetch.Text = "重新获取";
            bool gotTitle = false, gotDesc = false, gotIcon = false;
            if (!string.IsNullOrEmpty(title)) { tbTitle.Text = SitesStore.FitTitle(title.Trim()); gotTitle = true; }
            if (!string.IsNullOrEmpty(desc)) { tbDesc.Text = SitesStore.FitDesc(desc.Trim()); gotDesc = true; }
            if (bytes != null && bytes.Length > 0)
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(bytes))
                    using (Image im = Image.FromStream(ms))
                    {
                        ClearPreview();
                        pendingIconBytes = bytes;
                        iconPreview.Image = new Bitmap(im);
                        previewIsFallback = false;
                    }
                    gotIcon = true;
                }
                catch { }
            }
            if (iconPreview.Image == null) UpdateFallback();
            UpdateCounts();
            bool got = gotTitle || gotDesc || gotIcon;
            lblFetch.ForeColor = got ? Theme.Accent : Theme.Danger;
            if (!got)
            {
                lblFetch.Text = "没有获取到标题、简介或图标";
            }
            else
            {
                List<string> parts = new List<string>();
                if (gotTitle) parts.Add("标题");
                if (gotDesc) parts.Add("简介");
                if (gotIcon) parts.Add("图标");
                string msg = "已获取" + string.Join("、", parts.ToArray());
                if (!gotIcon) msg += "（未获取到图标）";
                lblFetch.Text = msg + "，点击保存生效";
            }
        }
        Label AddLabel(string text, int x, int y, Color col, int w)
        {
            Label l = new Label(); l.Text = text; l.ForeColor = col; l.BackColor = Color.Transparent; l.SetBounds(Theme.Px(x), Theme.Px(y), Theme.Px(w), Theme.Px(20)); Controls.Add(l); return l;
        }
        void SaveDlg()
        {
            string url = SitesStore.NormalizeUrl(tbUrl.Text);
            if (url.Length == 0) { lblFetch.ForeColor = Theme.Danger; lblFetch.Text = "请输入有效的网址（http:// 或 https://）"; tbUrl.Focus(); return; }
            SiteItem it = Result == null ? new SiteItem() : Result;
            it.Id = string.IsNullOrEmpty(pendingSiteId) ? it.Id : pendingSiteId;
            it.Url = url;
            it.Title = SitesStore.FitTitle(tbTitle.Text.Trim());
            if (it.Title.Length == 0) it.Title = SitesStore.HostOf(url);
            it.Description = SitesStore.FitDesc(tbDesc.Text.Trim());
            SiteCategory c = SitesStore.I.FindCategory(selectedCatId);
            if (c == null) c = SitesStore.I.Categories.Count > 0 ? SitesStore.I.Categories[0] : null;
            it.CategoryId = c != null ? c.Id : "fav";
            it.SubCategoryId = "";
            if (c != null && !string.IsNullOrEmpty(selectedSubId) && SitesStore.FindChild(c, selectedSubId) != null) it.SubCategoryId = selectedSubId;
            int mi = Math.Max(0, cbMode.SelectedIndex);
            it.OpenMode = mi < modeOptions.Count ? modeOptions[mi].Mode : 0;
            if (pendingIconBytes != null)
            {
                string fav = SitesStore.SaveFaviconBytes(it, pendingIconBytes);
                if (fav.Length > 0) it.FaviconFile = fav;
            }
            Result = it;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    class SitesCategoryDialog : Form
    {
        HintBox tbNew;
        RButton btnClearNew;
        Label lblCatCount;
        CatTreeView tree;
        RoundPanel inputBox;
        Label titleLabel, helpLabel, hint;
        RButton closeBtn;
        List<CatRow> rows = new List<CatRow>();
        Dictionary<string, bool> collapsed = new Dictionary<string, bool>();
        bool closing;
        List<SiteCategory> draftCategories;
        Dictionary<string, string[]> draftSitePlaces = new Dictionary<string, string[]>();

        class CatRow
        {
            public SiteCategory Cat;
            public SiteCategory Parent;
            public bool Collapsed;
        }

        class CatTreeView : Control
        {
            public List<CatRow> Rows = new List<CatRow>();
            public int SelectedIndex = -1;
            public event Action<int> AddChildClicked, EditClicked, DeleteClicked, ToggleClicked;
            public event Action<int, int> ReorderRequested;
            int hover = -1, scrollY, rowH;
            int hoverAction = 0; // 1 = add child, 2 = edit, 3 = delete, 4 = toggle
            int dragFrom = -1, dragTo = -1;
            bool dragging;
            bool ghostShown;
            bool barDrag;
            int barGrab;
            Point dragStart;
            ToolTip tip;
            string tipText = "";

            public CatTreeView()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                BackColor = Theme.Card;
                TabStop = true;
                rowH = Theme.Px(42);
                tip = new ToolTip();
                tip.InitialDelay = 300;
                tip.ReshowDelay = 100;
                tip.AutoPopDelay = 5000;
            }
            void SetTip(string text)
            {
                if (text == null) text = "";
                if (text == tipText) return;
                tipText = text;
                if (tip != null) tip.SetToolTip(this, text);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing && tip != null) { try { tip.Dispose(); } catch { } tip = null; }
                base.Dispose(disposing);
            }
            public void SetRows(List<CatRow> src, string selectId)
            {
                Rows.Clear();
                if (src != null) Rows.AddRange(src);
                int sel = -1;
                for (int i = 0; i < Rows.Count; i++) if (Rows[i].Cat != null && Rows[i].Cat.Id == selectId) { sel = i; break; }
                bool found = sel >= 0;
                if (!found && Rows.Count > 0) sel = 0;
                SelectedIndex = sel;
                if (found)
                {
                    // 刷新行（重命名/增删/折叠）后保留滚动位置，并把仍在列表里的选中分类带回视口
                    scrollY = Math.Max(0, Math.Min(MaxScroll, scrollY));
                    EnsureVisible(sel);
                }
                else scrollY = 0;
                Invalidate();
            }
            int MaxScroll
            {
                get
                {
                    // RowRect 顶部有 6px 偏移、行高扣掉 2px，滚动上限必须按同一基准算，否则最后一行底部会被裁掉
                    int content = Theme.Px(6) + Rows.Count * rowH - Theme.Px(2);
                    return Math.Max(0, content - ClientSize.Height);
                }
            }
            int ScrollThumbHeight()
            {
                return Math.Max(Theme.Px(22), (int)((long)Height * Height / Math.Max(1, Rows.Count * rowH)));
            }
            Rectangle ScrollThumbRect()
            {
                int trackH = Math.Max(1, Height - Theme.Px(8));
                int thumbH = ScrollThumbHeight();
                int span = Math.Max(1, trackH - thumbH);
                int thumbY = Theme.Px(4) + (MaxScroll > 0 ? (int)((long)span * Math.Max(0, Math.Min(MaxScroll, scrollY)) / MaxScroll) : 0);
                return new Rectangle(Width - Theme.Px(7), thumbY, Theme.Px(4), thumbH);
            }
            void ScrollToThumbTop(int top)
            {
                int trackTop = Theme.Px(4);
                int trackH = Math.Max(1, Height - Theme.Px(8));
                int span = Math.Max(1, trackH - ScrollThumbHeight());
                if (top < trackTop) top = trackTop;
                if (top > trackTop + span) top = trackTop + span;
                scrollY = MaxScroll > 0 ? (int)((long)MaxScroll * (top - trackTop) / span) : 0;
            }
            int At(Point p)
            {
                if (p.X < 0 || p.X >= Width) return -1;
                // 拖拽排序会捕获鼠标，拖到树控件下方时不能命中滚动区外的隐藏行
                if (p.Y < 0 || p.Y >= Height) return -1;
                // 右侧滚动条区域只用于滚动，不能穿透成拖拽/选中分类行
                if (MaxScroll > 0 && p.X >= Width - Theme.Px(12)) return -1;
                // RowRect 顶部有 Theme.Px(6) 偏移，命中行号必须用同一基准，否则点击行底部会落到下一行
                int y = p.Y + scrollY - Theme.Px(6);
                if (y < 0) return -1;
                int i = y / Math.Max(1, rowH);
                if (i < 0 || i >= Rows.Count) return -1;
                Rectangle r = RowRect(i);
                return p.Y >= r.Top && p.Y < r.Bottom ? i : -1;
            }
            Rectangle RowRect(int i)
            {
                return new Rectangle(Theme.Px(8), Theme.Px(6) + i * rowH - scrollY, Width - Theme.Px(16), rowH - Theme.Px(2));
            }
            void ActionRects(int i, out Rectangle add, out Rectangle edit, out Rectangle del, out Rectangle tog)
            {
                Rectangle r = RowRect(i);
                int bw = Theme.Px(24), gap = Theme.Px(4), rightPad = Theme.Px(10);
                int bx = r.Right - rightPad - (bw * 3 + gap * 2);
                int by = r.Y + (r.Height - bw) / 2;
                add = new Rectangle(bx, by, bw, bw);
                edit = new Rectangle(bx + bw + gap, by, bw, bw);
                del = new Rectangle(bx + (bw + gap) * 2, by, bw, bw);
                tog = new Rectangle(r.X + Theme.Px(26), r.Y + (r.Height - Theme.Px(24)) / 2, Theme.Px(24), Theme.Px(24));
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Theme.Card);
                scrollY = Math.Max(0, Math.Min(MaxScroll, scrollY));
                int first = Math.Max(0, (scrollY - Theme.Px(6)) / Math.Max(1, rowH));
                int last = Math.Min(Rows.Count - 1, (scrollY + ClientSize.Height) / Math.Max(1, rowH));
                for (int i = first; i <= last; i++)
                {
                    CatRow row = Rows[i];
                    Rectangle r = RowRect(i);
                    bool sel = i == SelectedIndex, hv = i == hover;
                    if (sel) Theme.FillRound(g, r, Theme.Px(8), Theme.Sel);
                    else if (hv) Theme.FillRound(g, r, Theme.Px(8), Theme.Hover);
                    if (dragging && dragTo == i && dragTo != dragFrom) Theme.FillRound(g, r, Theme.Px(8), Theme.Sel);
                    int indent = row.Parent == null ? 0 : Theme.Px(20);
                    // drag handle: list.svg
                    int hx = r.X + Theme.Px(12) + indent;
                    Icons.Draw(g, "list", new RectangleF(hx, r.Y + (r.Height - Theme.Px(16)) / 2f, Theme.Px(14), Theme.Px(16)), Theme.Dim2, 0.9f, 0);
                    // expand triangle / toggle hit: caret-right / caret-down
                    Rectangle tog;
                    if (row.Parent == null && row.Cat != null && row.Cat.Children.Count > 0)
                    {
                        tog = new Rectangle(r.X + Theme.Px(26), r.Y + (r.Height - Theme.Px(24)) / 2, Theme.Px(24), Theme.Px(24));
                        Icons.Draw(g, row.Collapsed ? "caret-right" : "caret-down", new RectangleF(tog.X + Theme.Px(4), tog.Y + Theme.Px(4), tog.Width - Theme.Px(8), tog.Height - Theme.Px(8)), Theme.Dim, 0.85f, 0);
                    }
                    Rectangle addR, edR, deR, tgR;
                    ActionRects(i, out addR, out edR, out deR, out tgR);
                    int nx = r.X + Theme.Px(54) + indent;
                    string name = row.Cat != null ? row.Cat.Name : "";
                    int count = row.Cat != null ? (row.Parent == null ? SitesStore.I.CountCategory(row.Cat) : SitesStore.I.CountSites(row.Parent.Id, row.Cat.Id)) : 0;
                    Font nf = Theme.F(9.8f, row.Parent == null ? FontStyle.Bold : FontStyle.Regular);
                    string cs = count.ToString();
                    int sw = TextRenderer.MeasureText(g, cs, Theme.F(8.8f)).Width;
                    int countX = addR.X - Theme.Px(8) - sw;
                    int maxW = Math.Max(20, countX - Theme.Px(6) - nx);
                    Theme.Txt(g, name, nf, Theme.Text, new Rectangle(nx, r.Y, maxW, r.Height), Theme.LeftMid);
                    Theme.Txt(g, cs, Theme.F(8.8f), Theme.Dim2, new Rectangle(countX, r.Y, sw + Theme.Px(4), r.Height), Theme.LeftMid);

                    if (hv)
                    {
                        if (row.Parent == null && row.Cat != null && !row.Cat.IsFavorite)
                            DrawIconButton(g, addR, "plus", Theme.Accent, Color.White);
                        if (row.Cat != null && !row.Cat.IsFavorite)
                        {
                            DrawIconButton(g, edR, "pencil-simple", Theme.Field, Theme.Dim);
                            DrawIconButton(g, deR, "trash", Theme.Field, Theme.Danger);
                        }
                    }
                }
                if (dragging && dragTo == Rows.Count && Rows.Count > 0)
                {
                    Rectangle lr = RowRect(Rows.Count - 1);
                    using (Pen lp = new Pen(Theme.Accent, Theme.Px(2)))
                        g.DrawLine(lp, lr.X + Theme.Px(4), lr.Bottom, lr.Right - Theme.Px(4), lr.Bottom);
                }
                if (MaxScroll > 0)
                {
                    int trackX = Width - Theme.Px(7);
                    int trackH = Height - Theme.Px(8);
                    Theme.FillRound(g, new Rectangle(trackX, Theme.Px(4), Theme.Px(4), trackH), Theme.Px(2), Theme.BorderSoft);
                    Rectangle thumb = ScrollThumbRect();
                    Theme.FillRound(g, new Rectangle(trackX, thumb.Y, Theme.Px(4), thumb.Height), Theme.Px(2), Theme.Dim);
                }
            }
            void DrawIconButton(Graphics g, Rectangle r, string icon, Color bg, Color fg)
            {
                Theme.FillRound(g, r, Theme.Px(12), bg);
                Icons.Draw(g, icon, new RectangleF(r.X + Theme.Px(4), r.Y + Theme.Px(4), r.Width - Theme.Px(8), r.Height - Theme.Px(8)), fg, 0.9f, 0);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (barDrag)
                {
                    ScrollToThumbTop(e.Y - barGrab);
                    Invalidate();
                    return;
                }
                int hi = At(e.Location);
                if (hi != hover) { hover = hi; Invalidate(); }
                if (dragFrom >= 0 && e.Button == MouseButtons.Left && !dragging && Math.Abs(e.X - dragStart.X) + Math.Abs(e.Y - dragStart.Y) > Theme.Px(6))
                {
                    dragging = true;
                    if (dragFrom >= 0 && dragFrom < Rows.Count && Rows[dragFrom].Cat != null)
                    {
                        string gn = Rows[dragFrom].Cat.Name ?? "";
                        int tw = TextRenderer.MeasureText(gn, Theme.F(9.8f, FontStyle.Bold)).Width;
                        DragStack.ShowSized(gn, "", Math.Max(Theme.Px(110), tw + Theme.Px(56)), Theme.Px(30));
                        ghostShown = true;
                    }
                }
                if (dragging)
                {
                    int to = At(e.Location);
                    if (to < 0 && e.X >= 0 && e.X < Width && Rows.Count > 0 && e.Y >= RowRect(Rows.Count - 1).Bottom) to = Rows.Count;
                    if (to != dragTo) { dragTo = to; Invalidate(); }
                    SetTip("");
                }
                else if (hi >= 0)
                {
                    Rectangle add, ed, de, tg; ActionRects(hi, out add, out ed, out de, out tg);
                    int na = add.Contains(e.Location) && Rows[hi].Parent == null && Rows[hi].Cat != null && !Rows[hi].Cat.IsFavorite ? 1 : (ed.Contains(e.Location) && Rows[hi].Cat != null && !Rows[hi].Cat.IsFavorite ? 2 : (de.Contains(e.Location) && Rows[hi].Cat != null && !Rows[hi].Cat.IsFavorite ? 3 : 0));
                    if (na != hoverAction) { hoverAction = na; Invalidate(); }
                    SetTip(na == 1 ? "添加二级分类" : (na == 2 ? "重命名分类" : (na == 3 ? "删除分类" : "")));
                }
                else SetTip("");
            }
            protected override void OnMouseLeave(EventArgs e) { hover = -1; hoverAction = 0; if (ghostShown && !dragging) { DragStack.HideTip(); ghostShown = false; } SetTip(""); Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                if (e.Delta == 0) return;
                // 先乘后除：触控板小 Delta 按比例滚动，常规滚轮（120）仍是 3 行
                scrollY = Math.Max(0, Math.Min(MaxScroll, scrollY - e.Delta * rowH * 3 / 120));
                Invalidate();
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                Focus();
                if (e.Button == MouseButtons.Left && MaxScroll > 0 && e.X >= Width - Theme.Px(12) && e.X < Width && e.Y >= 0 && e.Y < Height)
                {
                    Rectangle th = ScrollThumbRect();
                    barDrag = true;
                    if (e.Y >= th.Top && e.Y < th.Bottom) barGrab = e.Y - th.Top;
                    else { barGrab = th.Height / 2; ScrollToThumbTop(e.Y - barGrab); }
                    hover = -1; hoverAction = 0; SetTip("");
                    Capture = true;
                    Invalidate();
                    base.OnMouseDown(e);
                    return;
                }
                int i = At(e.Location);
                if (e.Button == MouseButtons.Left && i >= 0 && i < Rows.Count)
                {
                    SelectedIndex = i;
                    CatRow row = Rows[i];
                    Rectangle add, ed, de, tg; ActionRects(i, out add, out ed, out de, out tg);
                    if (row.Parent == null && row.Cat != null && row.Cat.Children.Count > 0 && tg.Contains(e.Location))
                    { if (ToggleClicked != null) ToggleClicked(i); return; }
                    if (add.Contains(e.Location) && row.Parent == null && row.Cat != null && !row.Cat.IsFavorite) { if (AddChildClicked != null) AddChildClicked(i); return; }
                    if (ed.Contains(e.Location) && row.Cat != null && !row.Cat.IsFavorite) { if (EditClicked != null) EditClicked(i); return; }
                    if (de.Contains(e.Location) && row.Cat != null && !row.Cat.IsFavorite) { if (DeleteClicked != null) DeleteClicked(i); return; }
                    dragFrom = i; dragStart = e.Location; dragging = false; dragTo = i; Capture = true;
                    Invalidate();
                }
                base.OnMouseDown(e);
            }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (barDrag)
                {
                    barDrag = false; Capture = false;
                    Invalidate();
                    base.OnMouseUp(e);
                    return;
                }
                if (e.Button == MouseButtons.Left && dragFrom >= 0)
                {
                    int to = At(e.Location);
                    if (to < 0 && e.X >= 0 && e.X < Width && Rows.Count > 0 && e.Y >= RowRect(Rows.Count - 1).Bottom) to = Rows.Count;
                    if (dragging && to != dragFrom && ReorderRequested != null) ReorderRequested(dragFrom, to);
                }
                dragFrom = -1; dragging = false; dragTo = -1; Capture = false;
                if (ghostShown) { DragStack.HideTip(); ghostShown = false; }
                Invalidate();
                base.OnMouseUp(e);
            }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if (Capture) return;
                bool changed = barDrag;
                barDrag = false;
                if (dragFrom >= 0 || dragging || dragTo >= 0 || ghostShown)
                {
                    dragFrom = -1; dragging = false; dragTo = -1;
                    if (ghostShown) { DragStack.HideTip(); ghostShown = false; }
                    changed = true;
                }
                if (changed) Invalidate();
            }
            protected override void OnMouseDoubleClick(MouseEventArgs e)
            {
                int i = At(e.Location);
                if (i >= 0 && i < Rows.Count && Rows[i].Parent == null && ToggleClicked != null) ToggleClicked(i);
                base.OnMouseDoubleClick(e);
            }
            protected override bool IsInputKey(Keys keyData)
            {
                if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Space || keyData == Keys.Delete) return true;
                return base.IsInputKey(keyData);
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (Rows.Count == 0) return;
                if (e.KeyCode == Keys.Down) { SelectedIndex = Math.Min(Rows.Count - 1, SelectedIndex + 1); EnsureVisible(SelectedIndex); Invalidate(); e.Handled = true; }
                else if (e.KeyCode == Keys.Up) { SelectedIndex = Math.Max(0, SelectedIndex - 1); EnsureVisible(SelectedIndex); Invalidate(); e.Handled = true; }
                else if (e.KeyCode == Keys.Space && SelectedIndex >= 0 && Rows[SelectedIndex].Parent == null && ToggleClicked != null) ToggleClicked(SelectedIndex);
                else if (e.KeyCode == Keys.Delete && SelectedIndex >= 0 && DeleteClicked != null) DeleteClicked(SelectedIndex);
                base.OnKeyDown(e);
            }
            void EnsureVisible(int i)
            {
                if (i < 0) return;
                int top = Theme.Px(6) + i * rowH;
                int bottom = top + rowH - Theme.Px(2);
                if (top < scrollY) scrollY = top;
                else if (bottom > scrollY + ClientSize.Height) scrollY = bottom - ClientSize.Height;
                scrollY = Math.Max(0, Math.Min(MaxScroll, scrollY));
            }
        }

        public SitesCategoryDialog()
        {
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.Px(520), Theme.Px(600));
            BackColor = Theme.Card; ForeColor = Theme.Text; Font = Theme.F(9.2f);
            ShowInTaskbar = false;
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { e.Handled = true; e.SuppressKeyPress = true; CloseDialog(false); }
            };
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left && e.Y < Theme.Px(52)) BeginFormDrag(e); };
            MouseMove += delegate(object s, MouseEventArgs e) { DragFormMove(e); };
            MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) EndFormDrag(); };
            titleLabel = new Label(); titleLabel.Text = "分类管理"; titleLabel.Font = Theme.F(11.2f, FontStyle.Bold); titleLabel.ForeColor = Theme.Text; titleLabel.BackColor = Color.Transparent;
            titleLabel.SetBounds(Theme.Px(24), Theme.Px(14), Theme.Px(300), Theme.Px(26));
            titleLabel.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) BeginFormDrag(e); };
            titleLabel.MouseMove += delegate(object s, MouseEventArgs e) { DragFormMove(e); };
            titleLabel.MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) EndFormDrag(); };
            Controls.Add(titleLabel);
            helpLabel = new Label(); // 右上角问号图标按需求移除，保留字段避免其他逻辑引用
            closeBtn = new RButton(); closeBtn.Text = ""; closeBtn.Icon = "Clear"; closeBtn.IconScale = 0.44f; closeBtn.Kind = BtnKind.Ghost; closeBtn.Borderless = true; closeBtn.Font = Theme.F(12f); closeBtn.OnCard = true;
            closeBtn.SetBounds(ClientSize.Width - Theme.Px(40), Theme.Px(8), Theme.Px(28), Theme.Px(28));
            closeBtn.Click += delegate { CloseDialog(false); };
            Controls.Add(closeBtn);

            inputBox = new RoundPanel(); inputBox.Fill = Theme.Field; inputBox.BackColor = Theme.Field; inputBox.Radius = 10;
            inputBox.SetBounds(Theme.Px(24), Theme.Px(62), Theme.Px(472), Theme.Px(40)); Controls.Add(inputBox);
            tbNew = new HintBox();
            tbNew.Hint = "输入一级分类名，回车提交";
            tbNew.HintWhenFocused = true;
            tbNew.KeepBackColor = true;
            tbNew.AutoSize = false;
            tbNew.BackColor = Theme.Field; tbNew.ForeColor = Theme.Text; tbNew.BorderStyle = BorderStyle.None;
            tbNew.Font = Theme.F(9.4f);
            tbNew.MaxLength = SitesStore.GroupNameMax;
            int prefNew = tbNew.PreferredHeight;
            tbNew.SetBounds(Theme.Px(14), (inputBox.Height - prefNew) / 2, Theme.Px(370), prefNew);
            tbNew.SpecialKey += delegate(Keys k)
            {
                if (k == Keys.Enter) AddFromInput();
                else if (k == Keys.Escape) CloseDialog(false);
            };
            inputBox.Controls.Add(tbNew);
            btnClearNew = new RButton();
            btnClearNew.Text = ""; btnClearNew.Icon = "Clear"; btnClearNew.IconScale = 0.42f; btnClearNew.Kind = BtnKind.Ghost; btnClearNew.Borderless = true; btnClearNew.Font = Theme.F(11f); btnClearNew.OnCard = false;
            btnClearNew.SetBounds(Theme.Px(392), Theme.Px(6), Theme.Px(28), Theme.Px(28));
            btnClearNew.Click += delegate { tbNew.Text = ""; tbNew.Focus(); };
            inputBox.Controls.Add(btnClearNew);
            lblCatCount = new Label(); lblCatCount.AutoSize = false; lblCatCount.TextAlign = ContentAlignment.MiddleRight; lblCatCount.ForeColor = Theme.Dim2; lblCatCount.BackColor = Color.Transparent; lblCatCount.Font = Theme.F(8.4f);
            lblCatCount.SetBounds(Theme.Px(424), Theme.Px(8), Theme.Px(38), Theme.Px(24)); inputBox.Controls.Add(lblCatCount);
            tbNew.TextChanged += delegate { if (btnClearNew != null) btnClearNew.Visible = tbNew.TextLength > 0; lblCatCount.Text = Math.Min(tbNew.TextLength, SitesStore.GroupNameMax) + "/" + SitesStore.GroupNameMax; };
            if (btnClearNew != null) btnClearNew.Visible = false;

            tree = new CatTreeView();
            tree.SetBounds(Theme.Px(16), Theme.Px(112), Theme.Px(488), Theme.Px(390));
            tree.AddChildClicked += delegate(int idx) { if (idx >= 0 && idx < rows.Count) { CatRow r = rows[idx]; PromptName("添加子分类", "", delegate(string n) { AddChild(r.Cat, n); }, true); } };
            tree.EditClicked += delegate(int idx) { if (idx >= 0 && idx < rows.Count) RenameRow(rows[idx]); };
            tree.DeleteClicked += delegate(int idx) { if (idx >= 0 && idx < rows.Count) DeleteRow(rows[idx]); };
            tree.ToggleClicked += delegate(int idx) { if (idx >= 0 && idx < rows.Count) ToggleRow(rows[idx]); };
            tree.ReorderRequested += delegate(int from, int to) { MoveRow(from, to); };
            Controls.Add(tree);

            hint = new Label();
            hint.ForeColor = Theme.Dim2; hint.BackColor = Color.Transparent; hint.Font = Theme.F(8.2f);
            hint.Text = "回车添加一级分类；点击行上按钮可添加二级、重命名或删除；可拖动排序，双击/空格折叠。";
            hint.SetBounds(Theme.Px(24), Theme.Px(514), Theme.Px(460), Theme.Px(38));
            Controls.Add(hint);
            lblCatCount.Text = "0/" + SitesStore.GroupNameMax;

            RButton done = new RButton(); done.Text = "完成"; done.Kind = BtnKind.Primary;
            done.SetBounds(Theme.Px(416), Theme.Px(558), Theme.Px(80), Theme.Px(32));
            done.Click += delegate { CloseDialog(true); };
            Controls.Add(done);
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (closing) return;
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    CloseDialog(false);
                    return;
                }
                closing = true;
                RestoreDraft();
            };
            SnapshotDraft();
            LoadRows();
        }

        static List<SiteCategory> CloneCategoryList(List<SiteCategory> src)
        {
            List<SiteCategory> result = new List<SiteCategory>();
            if (src == null) return result;
            for (int i = 0; i < src.Count; i++)
            {
                SiteCategory c = src[i];
                if (c == null) continue;
                SiteCategory copy = new SiteCategory();
                copy.Id = c.Id;
                copy.Name = c.Name;
                copy.IsFavorite = c.IsFavorite;
                copy.Children = CloneCategoryList(c.Children);
                result.Add(copy);
            }
            return result;
        }

        /// <summary>打开对话框前留一份草稿快照：本次编辑直接改全局对象，
        /// 关闭/取消时靠它原样还原，保证“完成”才保存、关闭不落盘也不刷新主页面。</summary>
        void SnapshotDraft()
        {
            draftCategories = CloneCategoryList(SitesStore.I.Categories);
            draftSitePlaces.Clear();
            List<SiteItem> sites = SitesStore.I.Sites;
            if (sites == null) return;
            for (int i = 0; i < sites.Count; i++)
            {
                SiteItem s = sites[i];
                if (s == null || string.IsNullOrEmpty(s.Id)) continue;
                draftSitePlaces[s.Id] = new string[] { s.CategoryId ?? "", s.SubCategoryId ?? "" };
            }
        }

        void RestoreDraft()
        {
            if (draftCategories == null) return;
            if (SitesStore.I.Categories == null) SitesStore.I.Categories = new List<SiteCategory>();
            SitesStore.I.Categories.Clear();
            SitesStore.I.Categories.AddRange(CloneCategoryList(draftCategories));
            List<SiteItem> sites = SitesStore.I.Sites;
            if (sites == null) return;
            for (int i = 0; i < sites.Count; i++)
            {
                SiteItem s = sites[i];
                if (s == null || string.IsNullOrEmpty(s.Id)) continue;
                string[] place;
                if (!draftSitePlaces.TryGetValue(s.Id, out place)) continue;
                s.CategoryId = place[0];
                s.SubCategoryId = place[1];
            }
        }

        void CloseDialog(bool commit)
        {
            if (closing) return;
            closing = true;
            if (commit)
            {
                if (!SitesStore.I.Save())
                {
                    closing = false;
                    ShowHint("保存失败：数据目录不可写或被其他程序占用，请检查后重试。", true);
                    return;
                }
                DialogResult = DialogResult.OK;
            }
            else
            {
                RestoreDraft();
                LoadRows();
                // 对话框开着时其它入口（如后台抓图标、打开计数）可能已经把“改到一半”的分类落过盘，
                // 取消时把还原后的内存状态再写回去，避免磁盘残留草稿。
                // 但写回失败不能拦住取消：数据目录不可写时窗口必须仍然能关掉。
                if (!SitesStore.I.Save())
                    Log.W("sites category cancel: restore draft save failed");
                DialogResult = DialogResult.Cancel;
            }
            Close();
        }

        bool formDragging; Point formDragOffset;
        void BeginFormDrag(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            formDragging = true; formDragOffset = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top); Capture = true;
        }
        void DragFormMove(MouseEventArgs e)
        {
            if (!formDragging) return;
            Point p = Cursor.Position; Location = new Point(p.X - formDragOffset.X, p.Y - formDragOffset.Y);
        }
        void EndFormDrag() { formDragging = false; Capture = false; }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) formDragging = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Theme.ApplyWindowRegion(this); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.ApplyWindowRegion(this); }

        void ShowHint(string msg, bool error)
        {
            hint.ForeColor = error ? Theme.Danger : Theme.Dim2;
            hint.Text = msg;
        }
        void LoadRows()
        {
            string selId = tree.SelectedIndex >= 0 && tree.SelectedIndex < rows.Count && rows[tree.SelectedIndex].Cat != null ? rows[tree.SelectedIndex].Cat.Id : "";
            rows.Clear();
            SitesStore.I.EnsureDefaults();
            for (int i = 0; i < SitesStore.I.Categories.Count; i++)
            {
                SiteCategory c = SitesStore.I.Categories[i];
                bool col = collapsed.ContainsKey(c.Id) && collapsed[c.Id];
                rows.Add(new CatRow { Cat = c, Parent = null, Collapsed = col });
                if (col) continue;
                for (int j = 0; j < c.Children.Count; j++)
                    rows.Add(new CatRow { Cat = c.Children[j], Parent = c });
            }
            tree.SetRows(rows, selId);
        }
        CatRow SelectedRow { get { return tree.SelectedIndex >= 0 && tree.SelectedIndex < rows.Count ? rows[tree.SelectedIndex] : null; } }
        void AddFromInput()
        {
            string name = SitesStore.FitGroupName(tbNew.Text.Trim());
            if (name.Length == 0) { ShowHint("请输入分类名。", true); return; }
            // 只有真的添加成功才清空输入框；重名被拒时保留用户刚打的字，方便改名重试
            if (AddRoot(name)) tbNew.Text = "";
        }
        bool AddRoot(string name)
        {
            name = SitesStore.FitGroupName(name); if (name.Length == 0) return false;
            for (int i = 0; i < SitesStore.I.Categories.Count; i++)
                if (string.Equals(SitesStore.I.Categories[i].Name, name, StringComparison.OrdinalIgnoreCase)) { ShowHint("已有同名分类。", true); return false; }
            SitesStore.I.Categories.Add(new SiteCategory { Name = name });
            LoadRows(); ShowHint("已添加分类。", false);
            return true;
        }
        void AddChild(SiteCategory parent, string name)
        {
            name = SitesStore.FitGroupName(name); if (parent == null || name.Length == 0) return;
            for (int i = 0; i < parent.Children.Count; i++)
                if (string.Equals(parent.Children[i].Name, name, StringComparison.OrdinalIgnoreCase)) { ShowHint("该分类下已有同名二级分类。", true); return; }
            collapsed.Remove(parent.Id);
            parent.Children.Add(new SiteCategory { Name = name });
            LoadRows(); ShowHint("已添加二级分类。", false);
        }
        void RenameRow(CatRow r)
        {
            if (r == null || r.Cat == null) return;
            if (r.Cat.IsFavorite) { ShowHint("「收藏箱」作为保底分类，不能重命名。", true); return; }
            PromptName("重命名分类", r.Cat.Name, delegate(string name)
            {
                name = SitesStore.FitGroupName(name); if (name.Length == 0) return;
                if (r.Parent == null)
                {
                    for (int i = 0; i < SitesStore.I.Categories.Count; i++)
                        if (SitesStore.I.Categories[i] != r.Cat && string.Equals(SitesStore.I.Categories[i].Name, name, StringComparison.OrdinalIgnoreCase)) { ShowHint("已有同名一级分类。", true); return; }
                }
                else
                {
                    for (int i = 0; i < r.Parent.Children.Count; i++)
                        if (r.Parent.Children[i] != r.Cat && string.Equals(r.Parent.Children[i].Name, name, StringComparison.OrdinalIgnoreCase)) { ShowHint("该分类下已有同名二级分类。", true); return; }
                }
                r.Cat.Name = name; LoadRows();
            }, r.Parent != null);
        }
        void DeleteRow(CatRow r)
        {
            if (r == null || r.Cat == null) return;
            if (r.Cat.IsFavorite) { ShowHint("收藏箱不能删除。", true); return; }
            string msg = r.Parent == null
                ? "删除该分类将会：\n1、如有子分类会连同一起删除；\n2、分类中的卡片将移入「收藏箱」。\n\n确定删除「" + r.Cat.Name + "」？"
                : "删除「" + r.Cat.Name + "」后，该二级分类中的卡片将移入「收藏箱」。\n\n确定删除？";
            if (!ConfirmForm.Delete(this, "删除分类", msg)) return;
            if (r.Parent == null)
            {
                for (int i = 0; i < SitesStore.I.Sites.Count; i++)
                    if (SitesStore.I.Sites[i].CategoryId == r.Cat.Id) { SitesStore.I.Sites[i].CategoryId = "fav"; SitesStore.I.Sites[i].SubCategoryId = ""; }
                SitesStore.I.Categories.Remove(r.Cat); collapsed.Remove(r.Cat.Id);
            }
            else
            {
                for (int i = 0; i < SitesStore.I.Sites.Count; i++)
                    if (SitesStore.I.Sites[i].CategoryId == r.Parent.Id && SitesStore.I.Sites[i].SubCategoryId == r.Cat.Id)
                    { SitesStore.I.Sites[i].CategoryId = "fav"; SitesStore.I.Sites[i].SubCategoryId = ""; }
                r.Parent.Children.Remove(r.Cat);
            }
            LoadRows();
        }
        void ToggleRow(CatRow r)
        {
            if (r == null || r.Parent != null) return;
            bool old; collapsed.TryGetValue(r.Cat.Id, out old); collapsed[r.Cat.Id] = !old; LoadRows();
        }
        void MoveRow(int from, int to)
        {
            if (from < 0 || to < 0 || from >= rows.Count || to > rows.Count || from == to) return;
            CatRow a = rows[from];
            if (a == null || a.Cat == null) return;
            if (a.Parent == null)
            {
                SiteCategory target;
                if (to >= rows.Count)
                {
                    if (SitesStore.I.Categories.Count == 0) return;
                    target = SitesStore.I.Categories[SitesStore.I.Categories.Count - 1];
                }
                else
                {
                    CatRow b = rows[to];
                    target = b.Parent == null ? b.Cat : b.Parent;
                }
                int i = SitesStore.I.Categories.IndexOf(a.Cat), j = SitesStore.I.Categories.IndexOf(target);
                if (i < 0 || j < 0 || i == j) return;
                SitesStore.I.Categories.RemoveAt(i);
                // 向下拖到目标行表示放到目标后面，向上拖表示放到目标前面；两者移除后都用原 j 作为插入下标。
                SitesStore.I.Categories.Insert(Math.Min(j, SitesStore.I.Categories.Count), a.Cat);
            }
            else
            {
                SiteCategory parent = a.Parent;
                int i = parent.Children.IndexOf(a.Cat);
                if (i < 0) return;
                int j;
                if (to >= rows.Count) j = parent.Children.Count;
                else
                {
                    CatRow b = rows[to];
                    if (b.Parent == parent) j = parent.Children.IndexOf(b.Cat);
                    else if (to > from) j = parent.Children.Count;   // 向下拖出本组：移到同级末尾
                    else return;
                }
                if (j < 0 || j > parent.Children.Count || j == i) return;
                parent.Children.RemoveAt(i);
                parent.Children.Insert(Math.Min(j, parent.Children.Count), a.Cat);
            }
            LoadRows();
        }
        void PromptName(string title, string init, Action<string> apply, bool child)
        {
            using (SitesNamePrompt f = new SitesNamePrompt(title, init, child))
            {
                if (f.ShowDialog(this) == DialogResult.OK) apply(f.Value);
            }
        }
    }

    class SitesNamePrompt : Form
    {
        public string Value = "";
        HintBox tb;
        RoundPanel box;
        void AcceptName()
        {
            Value = SitesStore.FitGroupName(tb.Text.Trim());
            if (Value.Length > 0) { DialogResult = DialogResult.OK; Close(); }
        }
        public SitesNamePrompt(string title, string init, bool child)
        {
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.Px(360), Theme.Px(168));
            BackColor = Theme.Card; ForeColor = Theme.Text; Font = Theme.F(9.2f);
            ShowInTaskbar = false; KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Win.SendMessage(Handle, 0xA1, 2, 0); };
            Label l = new Label(); l.Text = title; l.Font = Theme.F(10.2f, FontStyle.Bold); l.ForeColor = Theme.Text; l.BackColor = Color.Transparent;
            l.SetBounds(Theme.Px(20), Theme.Px(16), Theme.Px(300), Theme.Px(24)); Controls.Add(l);
            box = new RoundPanel(); box.Fill = Theme.Field; box.BackColor = Theme.Field; box.Radius = 10; box.SetBounds(Theme.Px(20), Theme.Px(54), Theme.Px(320), Theme.Px(40)); Controls.Add(box);
            tb = new HintBox(); tb.Hint = child ? "输入二级分类名，回车提交" : "输入一级分类名，回车提交"; tb.HintWhenFocused = true; tb.KeepBackColor = true;
            tb.AutoSize = false;
            tb.BackColor = Theme.Field; tb.ForeColor = Theme.Text; tb.BorderStyle = BorderStyle.None; tb.Font = Theme.F(9.6f);
            tb.MaxLength = SitesStore.GroupNameMax;
            int prefTb = tb.PreferredHeight;
            tb.SetBounds(Theme.Px(12), (box.Height - prefTb) / 2, Theme.Px(266), prefTb);
            Label pc = new Label(); pc.AutoSize = false; pc.TextAlign = ContentAlignment.MiddleRight; pc.ForeColor = Theme.Dim2; pc.BackColor = Color.Transparent; pc.Font = Theme.F(8.4f); pc.SetBounds(Theme.Px(282), Theme.Px(8), Theme.Px(28), Theme.Px(24)); box.Controls.Add(pc);
            tb.TextChanged += delegate { pc.Text = Math.Min(tb.TextLength, SitesStore.GroupNameMax) + "/" + SitesStore.GroupNameMax; };
            tb.Text = init; pc.Text = Math.Min(tb.TextLength, SitesStore.GroupNameMax) + "/" + SitesStore.GroupNameMax;
            // 单行 HintBox 会吞掉 Enter/Esc（只发 SpecialKey），挂 KeyDown / 依赖 Form.KeyDown 都收不到
            tb.SpecialKey += delegate(Keys k)
            {
                if (k == Keys.Enter) AcceptName();
                else if (k == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
            box.Controls.Add(tb);
            RButton ok = new RButton(); ok.Text = "确定"; ok.Kind = BtnKind.Primary; ok.SetBounds(Theme.Px(160), Theme.Px(116), Theme.Px(80), Theme.Px(32));
            ok.Click += delegate { AcceptName(); };
            Controls.Add(ok);
            RButton can = new RButton(); can.Text = "取消"; can.Kind = BtnKind.Ghost; can.SetBounds(Theme.Px(248), Theme.Px(116), Theme.Px(80), Theme.Px(32));
            can.Click += delegate { DialogResult = DialogResult.Cancel; Close(); }; Controls.Add(can);
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.DrawWindowFrame(e.Graphics, ClientSize.Width, ClientSize.Height);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Theme.ApplyWindowRegion(this); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.ApplyWindowRegion(this); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); tb.Focus(); tb.SelectAll(); }

    }
    /// <summary>网址快贴空状态：跟随主题实时绘制，避免切换浅/深色时 Label 残留白底。</summary>
    class SiteEmptyHint : Control
    {
        public bool ShowPlus;
        public SiteEmptyHint()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false; Font = Theme.F(10f); BackColor = Theme.Card; ForeColor = Theme.Dim;
        }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Card);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, ClientRectangle);
            string s = Text ?? "";
            if (ShowPlus)
            {
                string left = s.EndsWith("开始") ? s.Substring(0, s.Length - 2) : s;
                string right = s.EndsWith("开始") ? "开始" : "";
                Font f = Theme.F(10f);
                TextFormatFlags mf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
                Size ls = TextRenderer.MeasureText(g, left, f, new Size(int.MaxValue, int.MaxValue), mf);
                Size rs = TextRenderer.MeasureText(g, right, f, new Size(int.MaxValue, int.MaxValue), mf);
                int icon = Theme.Px(14), gap = Theme.Px(5);
                int total = ls.Width + gap + icon + gap + rs.Width;
                int x = (ClientSize.Width - total) / 2;
                int lineH = Math.Max(ls.Height, icon);
                int y = (ClientSize.Height - lineH) / 2;
                TextFormatFlags fl = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.Left;
                TextRenderer.DrawText(g, left, f, new Rectangle(x, y, ls.Width, lineH), Theme.Dim, fl);
                Icons.Draw(g, "plus", new RectangleF(x + ls.Width + gap, y + (lineH - icon) / 2f, icon, icon), Theme.Accent, 0.9f, 0);
                TextRenderer.DrawText(g, right, f, new Rectangle(x + ls.Width + gap + icon + gap, y, rs.Width, lineH), Theme.Dim, fl);
            }
            else Theme.Txt(g, s, Theme.F(10f), Theme.Dim, ClientRectangle, Theme.CenterMid);
        }
    }

}

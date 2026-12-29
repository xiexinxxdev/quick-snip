using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>主窗「剪贴板」选项卡里的面板：搜索 + 分类 + 列表 + 复制/删除。</summary>
    public class ClipPage : Panel
    {
        readonly HashSet<ClipItem> expanded = new HashSet<ClipItem>();
        int[] rowTop = new int[0];
        int[] rowHgt = new int[0];

        InputBox search;
        RButton tabAll, tabText, tabImg, tabFile, tabPin;
        RButton btnCopy, btnDel;
        Label lblEmpty;
        ToolTip tips;
        Timer refreshTimer;

        List<ClipItem> rows = new List<ClipItem>();
        bool rowsDirty = true;   // 行高测量很贵（要量文字），只在数据/展开状态变化时重建
        Dictionary<string, Image> thumbs = new Dictionary<string, Image>();
        int sel = 0, scroll = 0, hoverRow = -1;
        bool draggingScroll;
        bool suppressDoubleClick;   // 双击展开/收起按钮的第二下不再按“双击条目插入”处理
        int kindFilter = -1;
        bool onlyPinned;
        // 筛选行右侧的“右键更多操作”提示位置，随窗口宽度算
        int tipX, tipY, tipW, tipH;
        int lastVersion = -1;   // 上次刷新时 ClipStore.Version 的值

        public event Func<ClipItem, bool> PasteRequested;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // 缩略图是本页自己缩放出来的 Bitmap，不释放就要等 GC 终结器，反复开关面板时会堆积
                if (thumbs != null)
                {
                    foreach (Image img in thumbs.Values) { if (img != null) { try { img.Dispose(); } catch { } } }
                    thumbs.Clear();
                }
                if (tips != null) { try { tips.Dispose(); } catch { } tips = null; }
                if (refreshTimer != null) { try { refreshTimer.Stop(); refreshTimer.Dispose(); } catch { } refreshTimer = null; }
            }
            base.Dispose(disposing);
        }

        public ClipPage()
        {
            BackColor = Theme.Bg;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            tips = new ToolTip();
            tips.InitialDelay = 350;

            search = new InputBox(false);
            search.Placeholder = "搜索剪贴板历史…";
            search.Box.HintWhenFocused = true;
            search.Box.TextChanged += delegate { ReloadList(true); };
            search.ShowClear = true;
            search.ClearClick += delegate { ReloadList(true); };
            search.Box.KeyDown += SearchKeyDown;
            // Enter / Esc 会被 HintBox 吞掉（只发 SpecialKey），这里补上
            search.Box.SpecialKey += delegate (Keys k)
            {
                if (k == Keys.Enter) PasteSel();
                else if (k == Keys.Escape && search.Box.TextLength > 0) search.Box.Text = "";
            };
            Controls.Add(search);

            tabAll = MakeTab("全部", "all", delegate { SetKind(-1); });
            tabText = MakeTab("文本", "text-t", delegate { SetKind(0); });
            tabImg = MakeTab("图片", "images", delegate { SetKind(1); });
            tabFile = MakeTab("文件", "file", delegate { SetKind(2); });
            // 收藏与“剪贴板窗口”里的写法一致：再点一次取消收藏筛选，否则只能靠点“全部/文本”绕回来
            tabPin = MakeTab("收藏", "favorite", delegate
            {
                onlyPinned = !onlyPinned;
                if (onlyPinned) kindFilter = -1;
                ReloadList(true);
            });

            btnCopy = new RButton();
            btnCopy.Text = ""; btnCopy.Icon = "copy"; btnCopy.IconScale = 0.5f;
            btnCopy.Kind = BtnKind.Ghost; btnCopy.Borderless = true; btnCopy.TabStop = false;
            btnCopy.Click += delegate { CopySel(); };
            Controls.Add(btnCopy);
            tips.SetToolTip(btnCopy, "复制到剪贴板");

            btnDel = new RButton();
            btnDel.Text = ""; btnDel.Icon = "trash"; btnDel.IconScale = 0.5f;
            btnDel.Kind = BtnKind.Ghost; btnDel.Borderless = true; btnDel.TabStop = false;
            btnDel.Click += delegate { ClearAll(); };
            Controls.Add(btnDel);
            tips.SetToolTip(btnDel, "清空历史");

            lblEmpty = new Label();
            lblEmpty.TextAlign = ContentAlignment.MiddleLeft;
            lblEmpty.ForeColor = Theme.Dim2;
            lblEmpty.BackColor = Theme.Bg;
            lblEmpty.Font = Theme.F(9.2f);
            Controls.Add(lblEmpty);

            MouseWheel += ClipPage_MouseWheel;

            refreshTimer = new Timer();
            refreshTimer.Interval = 1200;
            refreshTimer.Tick += delegate { reloadIfChanged(); };
        }

        RButton MakeTab(string text, string icon, EventHandler onClick)
        {
            RButton b = new RButton();
            b.Text = text; b.Icon = icon; b.IconLeftOfText = true; b.IconScale = 0.45f;
            b.Kind = BtnKind.Ghost; b.Font = Theme.F(9.2f); b.Radius = Theme.Px(9); b.IconGap = 4;
            b.Click += onClick;
            Controls.Add(b);
            tips.SetToolTip(b, text);
            return b;
        }

        public void Activate()
        {
            ReloadList(true);
            refreshTimer.Start();
            FocusList();
        }

        public void Deactivate() { refreshTimer.Stop(); }

        public void FocusList() { Focus(); }

        /// <summary>Ctrl+K：聚焦本页顶部搜索框并全选已有内容，直接输入即可筛选剪贴板历史。</summary>
        public void FocusSearch()
        {
            if (search == null) return;
            search.Box.Focus();
            search.Box.SelectAll();
        }

        void reloadIfChanged()
        {
            // 只对比第一条会漏掉“删了非顶部条目 / 改了收藏”这类变化，页面就一直显示旧内容。
            // ClipStore.Version 在每次增删改后 +1，比拿首条时间戳对比可靠。
            // 不要额外比较 rows.Count 与 Items.Count：筛选/搜索暂时无结果时两者本来就不相等，
            // 那样会让 1.2 秒定时器每次都重建列表。
            if (lastVersion == ClipStore.Version) return;
            lastVersion = ClipStore.Version;
            ReloadList(false);
        }

        void SetKind(int k)
        {
            kindFilter = k;
            onlyPinned = false;
            ReloadList(true);
        }

        void ReloadList() { ReloadList(false); }

        void ReloadList(bool resetView)
        {
            // 刷新前先记住「用户选中的是哪一条」：1.2s 定时器会在别的程序复制时重建 rows，
            // 若只按下标夹紧，新条目插到第 0 位后高亮会落到另一条上，Del / 回车就会删错、粘错。
            // 用户主动搜索/切筛选（resetView=true）则回到第一条、回到顶部，和独立剪贴板窗口一致。
            ClipItem keep = resetView ? null : Sel();
            ClipStore.Load();
            PruneThumbs();
            PruneExpanded();
            string q = search.Box.Text;
            rows.Clear();
            rows.AddRange(ClipStore.Filter(q, kindFilter, onlyPinned));
            rowsDirty = true;
            lastVersion = ClipStore.Version;
            int at = -1;
            if (keep != null)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (SameClip(rows[i], keep)) { at = i; break; }
                }
                // 复制当前选中的非顶部条目会把它置顶并刷新 Time，此时按内容重新定位，
                // 否则下面的下标保留会落到同位置的另一条上（Enter / Delete 作用错对象）。
                if (at < 0)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (SameItemContent(rows[i], keep)) { at = i; break; }
                    }
                }
            }
            // 旧选中项已经不存在（被删除 / 过期清理）时回到第一条，不沿用旧下标误选别的记录
            sel = at >= 0 ? at : 0;
            if (sel >= rows.Count) sel = rows.Count - 1;
            if (sel < 0) sel = 0;
            if (resetView || rows.Count == 0 || at < 0) scroll = 0;
            ClampScroll();
            if (at >= 0) EnsureRowVisible(at);

            tabAll.Kind = kindFilter == -1 && !onlyPinned ? BtnKind.Pill : BtnKind.Ghost;
            tabText.Kind = kindFilter == 0 && !onlyPinned ? BtnKind.Pill : BtnKind.Ghost;
            tabImg.Kind = kindFilter == 1 && !onlyPinned ? BtnKind.Pill : BtnKind.Ghost;
            tabFile.Kind = kindFilter == 2 && !onlyPinned ? BtnKind.Pill : BtnKind.Ghost;
            tabPin.Kind = onlyPinned ? BtnKind.Pill : BtnKind.Ghost;
            tabAll.Invalidate(); tabText.Invalidate(); tabImg.Invalidate(); tabFile.Invalidate(); tabPin.Invalidate();

            lblEmpty.Visible = rows.Count == 0;
            lblEmpty.Text = q.Trim().Length > 0 ? "没有匹配的记录"
                          : (onlyPinned ? "还没有收藏（最多 " + ClipStore.MaxPinned + " 条）" : "还没有记录，复制点什么试试");
            Invalidate();
        }

        /// <summary>记录被删除/重复复制置顶替换实例后，清掉已不在库里的展开状态，避免旧对象和正文一直留在内存里。</summary>
        void PruneExpanded()
        {
            if (expanded.Count == 0) return;
            expanded.RemoveWhere(delegate(ClipItem it)
            {
                if (it == null) return true;
                for (int i = 0; i < ClipStore.Items.Count; i++)
                    if (object.ReferenceEquals(ClipStore.Items[i], it)) return false;
                return true;
            });
        }

        /// <summary>记录被删除/清空后，释放已不在剪贴板库里的缩略图，避免主界面常驻时缓存一直累积。</summary>
        void PruneThumbs()
        {
            if (thumbs.Count == 0) return;
            List<string> dead = null;
            foreach (string key in thumbs.Keys)
            {
                bool used = false;
                for (int i = 0; i < ClipStore.Items.Count; i++)
                {
                    ClipItem it = ClipStore.Items[i];
                    if (it != null && it.Image == key) { used = true; break; }
                }
                if (!used)
                {
                    if (dead == null) dead = new List<string>();
                    dead.Add(key);
                }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++)
            {
                Image img;
                if (thumbs.TryGetValue(dead[i], out img) && img != null)
                {
                    try { img.Dispose(); } catch { }
                }
                thumbs.Remove(dead[i]);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            rowsDirty = true;
            base.OnResize(e);
            LayoutAll();
            ClampScroll();
        }

        void LayoutAll()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            int top = Theme.Px(8);
            search.SetBounds(Theme.Px(8), Theme.Px(2), Math.Max(Theme.Px(160), w - Theme.Px(16)), Theme.Px(38));

            int by = Theme.Px(54), bh = Theme.Px(30), x = Theme.Px(8), gap = Theme.Px(8);
            btnDel.SetBounds(w - Theme.Px(8) - Theme.Px(30), by, Theme.Px(30), bh);
            btnCopy.SetBounds(w - Theme.Px(8) - Theme.Px(68), by, Theme.Px(30), bh);
            RButton[] tabs = new RButton[] { tabAll, tabText, tabImg, tabFile, tabPin };
            for (int i = 0; i < tabs.Length; i++)
            {
                int tw = Theme.Px(74);
                tabs[i].SetBounds(x, by, tw, bh);
                x += tw + gap;
            }

            // 提示跟在“收藏”后面，右边留给复制/删除两个图标
            tipX = x + Theme.Px(12);
            tipY = by;
            tipH = bh;
            tipW = btnCopy.Left - Theme.Px(8) - tipX;

            lblEmpty.SetBounds(ListRect().X + Theme.Px(14), ListTop() + Theme.Px(8), ListRect().Width - Theme.Px(28), Theme.Px(36));
        }

        int ListTop() { return Theme.Px(94); }
        int ListBottom() { return ClientSize.Height - Theme.Px(26); }
        int ListHeight() { return Math.Max(Theme.Px(40), ListBottom() - ListTop()); }

        // 展开状态按条目对象引用记，不能按 Time.Ticks：两条同时间戳记录会一起展开/收起

        bool HasMore(ClipItem it) { return ClipRowDraw.HasMore(it, RowWidth()); }

        void BuildRows()
        {
            rowsDirty = false;
            rowTop = new int[rows.Count];
            rowHgt = new int[rows.Count];
            int y = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                rowTop[i] = y;
                rowHgt[i] = RowHeight(rows[i]);
                y += rowHgt[i];
            }
        }

        int TotalHeight()
        {
            int s = 0;
            for (int i = 0; i < rowHgt.Length; i++) s += rowHgt[i];
            return s;
        }

        int IndexAt(int y)
        {
            int yy = y + scroll;
            for (int i = 0; i < rowTop.Length; i++)
                if (yy >= rowTop[i] && yy < rowTop[i] + rowHgt[i]) return i;
            return -1;
        }

        Rectangle ListRect() { return new Rectangle(Theme.Px(8), ListTop(), ClientSize.Width - Theme.Px(16), ListHeight()); }

        Rectangle RowRect(int i)
        {
            Rectangle list = ListRect();
            int y = list.Y + rowTop[i] - scroll;
            return new Rectangle(list.X + Theme.Px(6), y + Theme.Px(3), list.Width - Theme.Px(12), rowHgt[i] - Theme.Px(6));
        }

        int MaxScroll() { return Math.Max(0, TotalHeight() - ListHeight()); }

        Rectangle ScrollTrack()
        {
            Rectangle list = ListRect();
            return new Rectangle(list.Right - Theme.Px(10), list.Y + Theme.Px(8),
                                 Theme.Px(5), Math.Max(1, list.Height - Theme.Px(16)));
        }

        void ScrollToY(int y)
        {
            int total = TotalHeight(), view = ListHeight();
            int span = Math.Max(1, total - view);
            Rectangle tr = ScrollTrack();
            int th = Math.Max(Theme.Px(24), tr.Height * view / Math.Max(1, total));
            double ratio = (double)(y - tr.Top - th / 2.0) / Math.Max(1, tr.Height - th);
            int v = (int)Math.Round(ratio * span);
            if (v < 0) v = 0;
            if (v > span) v = span;
            if (v != scroll) { scroll = v; Invalidate(); }
        }

        void ScrollPage(int dir)
        {
            int step = Math.Max(Theme.Px(40), ListHeight() - Theme.Px(40));
            scroll += dir * step;
            ClampScroll();
            Invalidate();
        }

        void ScrollToEdge(bool bottom)
        {
            scroll = bottom ? MaxScroll() : 0;
            ClampScroll();
            Invalidate();
        }

        void EnsureRowVisible(int idx)
        {
            if (idx < 0 || idx >= rowTop.Length) return;
            int top = rowTop[idx], bottom = top + rowHgt[idx], viewH = ListHeight();
            if (top < scroll) scroll = top;
            else if (bottom > scroll + viewH) scroll = bottom - viewH;
            ClampScroll();
        }

        void ClampScroll()
        {
            if (rowsDirty) BuildRows();
            int max = MaxScroll();
            if (scroll > max) scroll = max;
            if (scroll < 0) scroll = 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (tipW > Theme.Px(96))
                TextRenderer.DrawText(g, "* 列表内鼠标右键查看更多操作", Theme.F(10.2f),
                    new Rectangle(tipX, tipY, tipW, tipH), Theme.Dim2,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            if (rowsDirty) BuildRows();
            Rectangle list = ListRect();
            Theme.FillRound(g, list, Theme.Px(10), Theme.Card);
            Theme.StrokeRound(g, list, Theme.Px(10), Theme.Border);

            ClipRowDraw.WithClip(g, list, Theme.Card, delegate(Graphics bg)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    int y = ListTop() + rowTop[i] - scroll;
                    if (y > list.Bottom) break;
                    if (y + rowHgt[i] < list.Top) continue;
                    Rectangle rr = RowRect(i);
                    rr.Offset(-list.X, -list.Y);
                    DrawRow(bg, rows[i], rr, i == sel, i == hoverRow, i);
                }
            }, Theme.Px(10));

            if (MaxScroll() > 0)
            {
                Rectangle tr = ScrollTrack();
                Theme.FillRound(g, tr, tr.Width / 2, Theme.Hover);
                int th = Math.Max(Theme.Px(24), tr.Height * ListHeight() / Math.Max(1, TotalHeight()));
                int ty = tr.Y + (tr.Height - th) * scroll / Math.Max(1, MaxScroll());
                Theme.FillRound(g, new Rectangle(tr.X, ty, tr.Width, th), tr.Width / 2, Theme.Dim);
            }
        }

        int RowWidth()
        {
            return Math.Max(Theme.Px(200), ListRect().Width - Theme.Px(12));
        }

        int RowHeight(ClipItem it) { return ClipRowDraw.Measure(it, RowWidth(), expanded.Contains(it)); }

        Rectangle ExpandRect(Rectangle r) { return ClipRowDraw.ToggleRect(r); }

        void DrawRow(Graphics g, ClipItem it, Rectangle r, bool onSel, bool hot, int idx)
        {
            ClipRowDraw.Draw(g, it, r, onSel, hot, expanded.Contains(it), Thumb, RowWidth(), idx + 1);
        }

        Image Thumb(ClipItem it)
        {
            if (string.IsNullOrEmpty(it.Image)) return null;
            Image img;
            if (thumbs.TryGetValue(it.Image, out img)) return img;
            try
            {
                string p = Path.Combine(ClipStore.ImageDir(), it.Image);
                if (File.Exists(p))
                {
                    using (Image raw = Image.FromFile(p))
                    {
                        int s = Theme.Px(56);
                        Bitmap b = new Bitmap(s, s);
                        using (Graphics g = Graphics.FromImage(b))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            float k = Math.Min((float)s / raw.Width, (float)s / raw.Height);
                            int w = Math.Max(1, (int)(raw.Width * k)), h = Math.Max(1, (int)(raw.Height * k));
                            g.DrawImage(raw, (s - w) / 2, (s - h) / 2, w, h);
                        }
                        thumbs[it.Image] = b;
                        return b;
                    }
                }
            }
            catch { }
            return null;
        }

        ClipItem Sel() { return (sel >= 0 && sel < rows.Count) ? rows[sel] : null; }

        static bool SameClip(ClipItem a, ClipItem b)
        {
            return a != null && b != null && a.Hash == b.Hash && a.Time == b.Time;
        }

        /// <summary>忽略 Time 的同一内容判定：条目被复制置顶后 Time 会刷新，但内容和 Kind/Hash 不变。</summary>
        static bool SameItemContent(ClipItem a, ClipItem b)
        {
            if (a == null || b == null || a.Kind != b.Kind) return false;
            if (!string.IsNullOrEmpty(a.Hash) && !string.IsNullOrEmpty(b.Hash)) return a.Hash == b.Hash;
            if (a.Kind == ClipItem.KindImage) return string.Equals(a.Image ?? "", b.Image ?? "", StringComparison.Ordinal);
            return string.Equals(a.Text ?? "", b.Text ?? "", StringComparison.Ordinal);
        }

        ClipItem ResolveItem(ClipItem hint)
        {
            if (hint == null) return null;
            for (int i = 0; i < ClipStore.Items.Count; i++)
                if (SameClip(ClipStore.Items[i], hint)) return ClipStore.Items[i];
            // 重复复制同一内容会创建新实例并刷新 Time（旧实例随即被移出库）；
            // 主页面 rows 还是 1.2s 刷新前的旧行时，按内容把旧实例对应到库里的当前实例。
            for (int i = 0; i < ClipStore.Items.Count; i++)
                if (SameItemContent(ClipStore.Items[i], hint)) return ClipStore.Items[i];
            return null;
        }

        int IndexInStore(ClipItem hint)
        {
            ClipItem real = ResolveItem(hint);
            if (real == null) return -1;
            for (int i = 0; i < ClipStore.Items.Count; i++)
                if (object.ReferenceEquals(ClipStore.Items[i], real)) return i;
            return -1;
        }

        void MoveSel(int d)
        {
            if (rows.Count == 0) return;
            sel = Math.Max(0, Math.Min(rows.Count - 1, sel + d));
            BuildRows();
            if (sel < rowTop.Length)
            {
                int top = rowTop[sel], bottom = top + rowHgt[sel];
                if (top < scroll) scroll = top;
                if (bottom > scroll + ListHeight()) scroll = bottom - ListHeight();
            }
            ClampScroll();
            Invalidate();
        }

        void SearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down) { MoveSel(1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Up) { MoveSel(-1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageDown) { ScrollPage(1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageUp) { ScrollPage(-1); e.SuppressKeyPress = true; }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Delete) { DeleteSel(); e.SuppressKeyPress = true; }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.D) { PinSel(); e.SuppressKeyPress = true; }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.Up || k == Keys.Down || k == Keys.PageUp || k == Keys.PageDown ||
                k == Keys.Home || k == Keys.End || k == Keys.Enter || k == Keys.Delete) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Down) { MoveSel(1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Up) { MoveSel(-1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageDown) { ScrollPage(1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageUp) { ScrollPage(-1); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Home) { ScrollToEdge(false); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.End) { ScrollToEdge(true); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter) { PasteSel(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Delete) { DeleteSel(); e.SuppressKeyPress = true; }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.D) { PinSel(); e.SuppressKeyPress = true; }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.C) { CopySel(); e.SuppressKeyPress = true; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (draggingScroll) { ScrollToY(e.Y); return; }
            Rectangle list = ListRect();
            int idx = -1;
            bool onScroll = MaxScroll() > 0 && e.X >= list.Right - Theme.Px(16);
            if (list.Contains(e.Location) && !onScroll)
            {
                idx = IndexAt(e.Y - ListTop());
                if (idx < 0 || idx >= rows.Count) idx = -1;
            }
            if (idx != hoverRow) { hoverRow = idx; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverRow != -1) { hoverRow = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left && suppressDoubleClick)
            {
                if (e.Clicks >= 2) return;
                suppressDoubleClick = false;
            }
            Rectangle list = ListRect();
            if (!list.Contains(e.Location)) return;
            if (rowsDirty) BuildRows();
            // 右侧滚动条（命中区加宽到 16px）：按住拖动或点轨道任意位置直接跳转
            if (e.Button == MouseButtons.Left && MaxScroll() > 0 && e.X >= list.Right - Theme.Px(16))
            {
                draggingScroll = true;
                Capture = true;
                ScrollToY(e.Y);
                return;
            }
            // 可滚动时右侧 16px 是滚动条命中区：右键/中键落在上面不能弹行菜单或选中行
            if (MaxScroll() > 0 && e.X >= list.Right - Theme.Px(16)) return;
            int idx = IndexAt(e.Y - ListTop());
            if (idx < 0 || idx >= rows.Count) return;
            if (e.Button == MouseButtons.Left && HasMore(rows[idx]) && ExpandRect(RowRect(idx)).Contains(e.Location))
            {
                if (!expanded.Remove(rows[idx])) expanded.Add(rows[idx]);
                sel = idx;
                suppressDoubleClick = true;
                rowsDirty = true;
                BuildRows();
                ClampScroll();
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                sel = idx; Invalidate(); ShowRowMenu(rows[idx], e.Location); return;
            }
            sel = idx; Invalidate();
            if (e.Clicks >= 2) PasteSel();
        }

        void ClipPage_MouseWheel(object sender, MouseEventArgs e)
        {
            // 先乘后除：触控板一格的 Delta 可能小于 120，整数除法会把滚动量算成 0
            scroll -= e.Delta * Theme.Px(30) * 2 / 120;
            ClampScroll(); Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (draggingScroll)
            {
                draggingScroll = false;
                Capture = false;
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) draggingScroll = false;
        }

        void ShowRowMenu(ClipItem it, Point p)
        {
            ThemedMenu m = new ThemedMenu();
            m.AddItem("粘贴到刚才的窗口", delegate { PasteItem(it); });
            m.AddItem("复制到剪贴板", delegate { CopyItem(it); });
            m.AddItem(it.Pinned ? "取消收藏" : "收藏", delegate { PinItem(it); });
            m.AddSep();
            m.AddItem("删除这一条", delegate { DeleteItem(it); });
            m.AddItem("清空历史", delegate { ClearAll(); });
            m.Closed += delegate { try { if (!IsDisposed && IsHandleCreated) BeginInvoke((MethodInvoker)delegate { if (!m.IsDisposed) m.Dispose(); }); } catch { } };
            m.Show(this, p);
        }

        void PasteSel() { PasteItem(Sel()); }

        void PasteItem(ClipItem it)
        {
            if (it == null) return;
            ClipItem fresh = ResolveItem(it);
            if (fresh == null) { ReloadList(false); return; }
            if (PasteRequested == null) return;
            // 先粘贴，写剪贴板失败（返回 false）时不要刷新时间/置顶记录
            if (!PasteRequested(fresh)) return;
            if (ClipStore.Touch(fresh)) ReloadList(false);
            // 粘贴到刚才窗口同样算一次剪贴板使用
            if (Achievements.I != null) Achievements.I.Bump("clip", fresh.Text);
        }

        public void CopySel() { CopyItem(Sel()); }

        void CopyItem(ClipItem it)
        {
            if (it == null) return;
            ClipItem fresh = ResolveItem(it);
            if (fresh == null) { ReloadList(false); return; }
            DateTime prevWatch = DateTime.MinValue;
            bool watchSuppressed = false;
            try
            {
                if (fresh.Kind == ClipItem.KindFiles)
                {
                    System.Collections.Specialized.StringCollection sc = new System.Collections.Specialized.StringCollection();
                    foreach (string p in (fresh.Text ?? "").Split('\n')) if (p.Trim().Length > 0) sc.Add(p.Trim());
                    if (sc.Count == 0)
                    {
                        ConfirmForm.Tell(this.FindForm(), "快贴", "这条文件记录里没有有效路径，无法复制。");
                        return;
                    }
                    if (App.Instance != null) { prevWatch = App.Instance.SuppressClipboardWatch(); watchSuppressed = true; }
                    Clipboard.SetFileDropList(sc);
                    watchSuppressed = false;
                }
                else if (fresh.Kind == ClipItem.KindImage)
                {
                    string p = Path.Combine(ClipStore.ImageDir(), fresh.Image ?? "");
                    if (!File.Exists(p))
                    {
                        ConfirmForm.Tell(this.FindForm(), "快贴", "这条图片的原始文件已经不在了（可能被清理过），无法复制。");
                        return;
                    }
                    if (App.Instance != null) { prevWatch = App.Instance.SuppressClipboardWatch(); watchSuppressed = true; }
                    using (Image img = Image.FromFile(p)) Clipboard.SetImage(img);
                    watchSuppressed = false;
                }
                else
                {
                    if (App.Instance != null) { prevWatch = App.Instance.SuppressClipboardWatch(); watchSuppressed = true; }
                    ClipboardText.Set(fresh.Text ?? "");
                    watchSuppressed = false;
                }
                // 写入成功后再取消待还原，避免剪贴板被占用导致复制失败时误清上一条的自动还原
                if (App.Instance != null) App.Instance.CancelPendingClipboardRestore();
                if (ClipStore.Touch(fresh)) ReloadList(false);
                if (Achievements.I != null) Achievements.I.Bump("clip", fresh.Text);
            }
            catch (Exception ex)
            {
                if (watchSuppressed && App.Instance != null) App.Instance.RestoreClipboardWatchSuppression(prevWatch);
                ConfirmForm.Tell(this.FindForm(), "快贴", "复制失败：" + ex.Message);
            }
        }

        void PinSel() { PinItem(Sel()); }

        void PinItem(ClipItem it)
        {
            if (it == null) return;
            ClipItem fresh = ResolveItem(it);
            int idx = IndexInStore(fresh);
            if (idx < 0) { ReloadList(false); return; }
            string why = ClipStore.PinRefusal(idx);
            if (why != null) ConfirmForm.Tell(this.FindForm(), "快贴", why);
            else if (!ClipStore.TogglePin(idx) && !string.IsNullOrEmpty(ClipStore.LastError))
                ConfirmForm.Tell(this.FindForm(), "快贴", ClipStore.LastError);
            ReloadList(false);
        }

        void DeleteSel() { DeleteItem(Sel()); }

        void DeleteItem(ClipItem it)
        {
            if (it == null) return;
            ClipItem fresh = ResolveItem(it);
            int idx = IndexInStore(fresh);
            if (idx < 0) { ReloadList(false); return; }
            if (!ClipStore.Delete(idx) && !string.IsNullOrEmpty(ClipStore.LastError))
                ConfirmForm.Tell(this.FindForm(), "快贴", ClipStore.LastError);
            ReloadList(false);
        }

        void ClearAll()
        {
            if (ClipStore.UnpinnedCount() == 0)
            {
                if (ClipStore.Items.Count > 0) ConfirmForm.Tell(this.FindForm(), "快贴", "当前没有可清空的未收藏记录，收藏的会保留。");
                return;
            }
            if (!ConfirmForm.Ask(this, "清空剪贴板历史", "只清空未收藏的记录，收藏的会保留。确定继续？", "清空")) return;
            if (!ClipStore.Clear(true) && !string.IsNullOrEmpty(ClipStore.LastError))
                ConfirmForm.Tell(this.FindForm(), "快贴", ClipStore.LastError);
            ReloadList(false);
        }
    }
}

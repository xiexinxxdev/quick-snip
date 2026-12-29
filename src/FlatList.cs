using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 列表基类：自己画、自己滚、自己管 hover/选中。
    ///
    /// 为什么不用原生 ListBox：它在 OwnerDraw 模式下没有真正的双缓冲，鼠标划过一行时
    /// 系统会先擦背景再发 DrawItem，看起来像“整页在刷新”；屏蔽 WM_ERASEBKGND 又会
    /// 让空白区不再重绘，切页时留下上一页的像素（残影）。自绘控件只重画变化的那一行，
    /// 背景和文字在同一个双缓冲里完成，两个问题一起没有。
    ///
    /// 子类只回答两件事：有多少行（RowCount）、这一行长什么样（PaintRow）。
    /// 滚动、hover、选中、键盘、滚轮、滚动条都由基类处理。
    /// </summary>
    public abstract class FlatList : Control
    {
        public int RowHeight = Theme.Px(54);

        public event EventHandler SelectedIndexChanged;
        /// <summary>左键点在某一行上（下拉选完即关的场景用）。</summary>
        public event EventHandler ItemClick;
        public event EventHandler ItemActivated;

        int sel = -1;
        int hover = -1;
        int scrollY;
        bool barDrag;
        int barGrab;
        int pressedRow = -1;

        protected FlatList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            TabStop = false;
        }

        protected abstract int RowCount { get; }
        protected abstract void PaintRow(Graphics g, int index, Rectangle bounds, bool selected, bool hover);

        public int Count { get { return RowCount; } }

        /// <summary>当前视口顶端对应的行号（自测/外部滚动定位用）。</summary>
        public int TopRow { get { return RowHeight > 0 ? scrollY / RowHeight : 0; } }

        /// <summary>当前鼠标停留行（-1 表示没有）。子类画拖动插入线时要用。</summary>
        protected int HoverIndex { get { return hover; } }

        protected int ScrollY { get { return scrollY; } }
        protected int RowContentWidth { get { return Math.Max(1, ClientSize.Width - (NeedBar ? BarW : 0)); } }

        public int SelectedIndex
        {
            get { return sel; }
            set
            {
                int v = value;
                int n = RowCount;
                if (v < -1) v = -1;
                if (v >= n) v = n - 1;
                if (v == sel)
                {
                    // Home/End/PageUp/PageDown 落在边界时值不变，但滚轮可能已经把选中行滚出视口；
                    // 这里仍要把选中行带回可见区，否则按 Home/End 看起来没有反应。
                    if (sel >= 0)
                    {
                        int oldScroll = scrollY;
                        EnsureVisible(sel);
                        if (scrollY != oldScroll) Invalidate();
                    }
                    return;
                }
                int old = sel;
                sel = v;
                int scrollBefore = scrollY;
                if (sel >= 0) EnsureVisible(sel);
                // 键盘/程序选中把选中行滚进视口时，整屏行号都会整体平移；只重绘新旧两行会留下旧位置的残影，
                // 必须整块重画（没有滚动时才只需要重绘新旧两行）。
                if (scrollY != scrollBefore) Invalidate();
                else
                {
                    InvalidateRow(old);
                    InvalidateRow(sel);
                }
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>数据源换过之后调用：夹住选中/滚动，再整块重画一次。</summary>
        public void Reload()
        {
            int n = RowCount;
            if (sel >= n) sel = n - 1;
            if (sel < -1) sel = -1;
            ClampScroll();
            hover = -1;
            Invalidate();
        }

        public int IndexFromPoint(Point p)
        {
            // 拖动时控件会捕获鼠标，松手坐标可能落在列表右侧的其它区域或滚动条上；
            // 只按 Y 计算会把这种“拖出列表”误判成命中某一行，导致误排序。
            if (p.X < 0 || p.X >= RowContentWidth) return -1;
            // 拖拽时鼠标被捕获，坐标可能落到控件下方（片段表格、底栏或窗口外）；
            // 这里必须同时校验 Y 的可视区域，否则会命中滚动区外的隐藏行
            if (p.Y < 0 || p.Y >= ClientSize.Height) return -1;
            int i = (p.Y + scrollY) / Math.Max(1, RowHeight);
            if (i < 0 || i >= RowCount) return -1;
            return i;
        }

        public Rectangle RowRect(int i)
        {
            int bar = NeedBar ? BarW : 0;
            return new Rectangle(0, i * RowHeight - scrollY, Math.Max(1, ClientSize.Width - bar), RowHeight);
        }

        public void ResetScroll()
        {
            scrollY = 0;
            hover = -1;
            Invalidate();
        }

        public void EnsureVisible(int i)
        {
            if (i < 0 || i >= RowCount) return;
            int top = i * RowHeight;
            int bottom = top + RowHeight;
            int view = ClientSize.Height;
            if (top < scrollY) scrollY = top;
            else if (bottom > scrollY + view) scrollY = bottom - view;
            ClampScroll();
        }

        int MaxScroll { get { return Math.Max(0, RowCount * RowHeight - ClientSize.Height); } }

        void ClampScroll()
        {
            int m = MaxScroll;
            if (scrollY > m) scrollY = m;
            if (scrollY < 0) scrollY = 0;
        }

        bool NeedBar { get { return RowCount * RowHeight > ClientSize.Height; } }
        int BarW { get { return Theme.Px(8); } }

        void InvalidateRow(int i)
        {
            if (i < 0 || i >= RowCount) return;
            Rectangle r = RowRect(i);
            if (r.Height <= 0) return;
            Invalidate(new Rectangle(0, r.Y - 1, ClientSize.Width, r.Height + 2));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, ClientRectangle);

            int n = RowCount;
            int first = Math.Max(0, scrollY / Math.Max(1, RowHeight));
            int last = Math.Min(n - 1, (scrollY + ClientSize.Height) / Math.Max(1, RowHeight));
            for (int i = first; i <= last; i++)
            {
                Rectangle r = RowRect(i);
                if (!r.IntersectsWith(ClientRectangle)) continue;
                PaintRow(g, i, r, i == sel, i == hover);
            }
            DrawBar(g);
        }

        void DrawBar(Graphics g)
        {
            if (!NeedBar) return;
            int x = ClientSize.Width - BarW;
            int h = ClientSize.Height;
            Rectangle track = new Rectangle(x, 0, BarW, h);
            using (SolidBrush tb = new SolidBrush(Theme.Card)) g.FillRectangle(tb, track);
            int total = RowCount * RowHeight;
            int thumbH = Math.Max(Theme.Px(24), (int)((long)h * h / Math.Max(1, total)));
            int maxScroll = Math.Max(1, total - h);
            int thumbY = (h - thumbH) * scrollY / maxScroll;
            Rectangle thumb = new Rectangle(x + Theme.Px(1), thumbY, BarW - Theme.Px(2), thumbH);
            Theme.FillRound(g, thumb, BarW / 2, Theme.Hover);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (barDrag)
            {
                int h = ClientSize.Height;
                int total = RowCount * RowHeight;
                int thumbH = Math.Max(Theme.Px(24), (int)((long)h * h / Math.Max(1, total)));
                int maxScroll = Math.Max(1, total - h);
                int span = Math.Max(1, h - thumbH);
                int y = Math.Max(0, Math.Min(span, e.Y - barGrab));
                scrollY = maxScroll * y / span;
                Invalidate();
                return;
            }
            int i = IndexFromPoint(e.Location);
            if (i != hover)
            {
                int old = hover;
                hover = i;
                InvalidateRow(old);
                InvalidateRow(i);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (barDrag && (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                barDrag = false;
                Capture = false;
            }
            if (hover != -1) { int old = hover; hover = -1; InvalidateRow(old); }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            // 拖动滚动条时窗口失活/被别的控件抢走捕获，要清掉拖动状态，
            // 否则鼠标没按键时移动也会继续滚动列表。
            if (!Capture && barDrag) barDrag = false;
            base.OnMouseCaptureChanged(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                pressedRow = -1;
                return;
            }
            pressedRow = -1;
            if (NeedBar && e.X >= ClientSize.Width - BarW)
            {
                barDrag = true;
                int h = ClientSize.Height;
                int total = RowCount * RowHeight;
                int thumbH = Math.Max(Theme.Px(24), (int)((long)h * h / Math.Max(1, total)));
                int maxScroll = Math.Max(1, total - h);
                int span = Math.Max(1, h - thumbH);
                int thumbY = (h - thumbH) * scrollY / maxScroll;
                // 点在滑块上就保持抓取偏移，点空白处直接跳过去
                if (e.Y >= thumbY && e.Y <= thumbY + thumbH)
                {
                    barGrab = e.Y - thumbY;
                }
                else
                {
                    barGrab = thumbH / 2;
                    int y = Math.Max(0, Math.Min(span, e.Y - barGrab));
                    int ny = maxScroll * y / span;
                    if (ny != scrollY) { scrollY = ny; Invalidate(); }
                }
                Capture = true;
                Focus();
                return;
            }
            int i = IndexFromPoint(e.Location);
            pressedRow = i;
            if (i >= 0) SelectedIndex = i;
            Focus();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int pressed = pressedRow;
            pressedRow = -1;
            bool wasBar = barDrag;
            barDrag = false;
            if (wasBar) Capture = false;
            if (e.Button != MouseButtons.Left || wasBar) return;
            // 只响应真正从列表行上按下、并且在某一行上松开的点击：
            // 下拉列表松开时选鼠标所在的这一行，而不是按下时那行；
            // 在滚动条/空白处按下再滑到行上松开不算点击。
            if (pressed < 0) return;
            int i = IndexFromPoint(e.Location);
            if (i < 0) return;
            if (ItemClick != null)
            {
                if (i != sel) SelectedIndex = i;
                ItemClick(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!NeedBar) return;
            if (e.Delta == 0) return;
            // 先乘后除：触控板/高精度滚轮一格 Delta 可能远小于 120，不能只按方向整档跳
            scrollY -= e.Delta * RowHeight * 3 / 120;
            ClampScroll();
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int i = IndexFromPoint(e.Location);
            if (i >= 0 && i == sel && ItemActivated != null) ItemActivated(this, EventArgs.Empty);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Down || keyData == Keys.Up ||
                keyData == Keys.PageDown || keyData == Keys.PageUp ||
                keyData == Keys.Home || keyData == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int n = RowCount;
            if (n == 0) return;
            if (e.KeyCode == Keys.Down) { SelectedIndex = Math.Min(n - 1, sel + 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { SelectedIndex = Math.Max(0, sel - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { SelectedIndex = Math.Min(n - 1, sel + 5); e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { SelectedIndex = Math.Max(0, sel - 5); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { SelectedIndex = 0; e.Handled = true; }
            else if (e.KeyCode == Keys.End) { SelectedIndex = n - 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && ItemActivated != null) { ItemActivated(this, EventArgs.Empty); e.Handled = true; }
        }
    }

    /// <summary>弹层里的片段列表：标题 + 关键词 + 内容预览。</summary>
    public class SnippetFlatList : FlatList
    {
        List<Snippet> data = new List<Snippet>();

        public SnippetFlatList()
        {
            RowHeight = Theme.Px(54);
        }

        public List<Snippet> Data { get { return data; } }

        protected override int RowCount { get { return data.Count; } }

        /// <summary>换一批结果：最多显示 max 条。</summary>
        public void SetData(List<Snippet> src, int max)
        {
            int n = src == null ? 0 : Math.Min(src.Count, max);
            data.Clear();
            for (int i = 0; i < n; i++) data.Add(src[i]);
            Reload();
            ResetScroll();   // 新结果从顶部开始看，否则滚轮滚下去后重开弹窗会停在中间
        }

        protected override void PaintRow(Graphics g, int index, Rectangle bounds, bool selected, bool hover)
        {
            Snippet s = data[index];
            Rectangle r = new Rectangle(bounds.X + Theme.Px(4), bounds.Y + Theme.Px(2),
                                        bounds.Width - Theme.Px(8), bounds.Height - Theme.Px(4));
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, bounds);
            if (selected)
            {
                Theme.FillRound(g, r, Theme.Px(8), Theme.Sel);
                using (SolidBrush b = new SolidBrush(Theme.Accent))
                    g.FillRectangle(b, r.X, r.Y + Theme.Px(10), Theme.Px(3), r.Height - Theme.Px(20));
            }
            else if (hover)
            {
                Theme.FillRound(g, r, Theme.Px(8), Theme.Hover);
            }
            if (s == null) return;
            string title = s.Title.Length == 0 ? "(无标题)" : s.Title;
            string keys = string.Join(" · ", s.KeyList());
            // 说明和关键字都放宽后，右侧关键字最多占 40% 宽度，标题让出这块并按需省略，避免长标题盖到关键字上
            Font fk = Theme.F(8.8f);
            int maxKeyW = Math.Max(Theme.Px(40), r.Width * 40 / 100);
            int keyW = 0;
            if (keys.Length > 0)
            {
                Size sz = TextRenderer.MeasureText(g, keys, fk);
                keyW = Math.Min(sz.Width, maxKeyW);
            }
            int titleW = r.Width - Theme.Px(24) - (keyW > 0 ? keyW + Theme.Px(8) : 0);
            if (titleW < Theme.Px(40)) titleW = Math.Max(Theme.Px(20), r.Width - Theme.Px(24));
            Rectangle rt = new Rectangle(r.X + Theme.Px(14), r.Y + Theme.Px(7), titleW, Theme.Px(20));
            Theme.Txt(g, title, Theme.F(10.5f, FontStyle.Bold), selected ? Theme.OnSel : Theme.Text, rt, Theme.LeftMid);
            if (keyW > 0)
            {
                Rectangle rk = new Rectangle(r.Right - keyW - Theme.Px(12), r.Y + Theme.Px(8), keyW, Theme.Px(18));
                Theme.Txt(g, keys, fk, Theme.Accent, rk, Theme.LeftMid);
            }
            string preview = (s.Content ?? "").Replace("\r", "").Replace("\n", "  ·  ");
            if (preview.Length > 90) preview = TextUtil.Cut(preview, 90) + "…";
            Rectangle rp = new Rectangle(r.X + Theme.Px(14), r.Y + Theme.Px(27), r.Width - Theme.Px(24), Theme.Px(18));
            Theme.Txt(g, preview, Theme.F(9f), selected ? Theme.Dim : Theme.Dim2, rp, Theme.LeftMid);
        }
    }

    /// <summary>左侧分组列表：标题 + 「共有 N 个片段」，可拖动排序。</summary>
    public class GroupFlatList : FlatList
    {
        public List<string> Items = new List<string>();
        public List<int> Counts = new List<int>();

        /// <summary>拖动排序完成：from/to 都是 Items 里的索引（前两项是固定项，不参与）。</summary>
        public event Action<int, int> Reordered;

        public bool Reorderable = true;

        int dragFrom = -1;
        int dragTo = -1;
        bool dragging;
        bool tipShown;
        Point dragStart;

        /// <summary>拖放数据的格式名：其他页面（如以后的收藏网址）也用同一个，方便复用。</summary>
        public const string DragFormat = "QuickSnip.Rows";

        /// <summary>拖拽经过时高亮的那一行；-1 表示没有。</summary>
        public int DropIndex = -1;

        /// <summary>外部行落到某个分组：index 是 Items 下标，ids 是拖过来的条目 Id。</summary>
        public event Action<int, string[]> Dropped;

        /// <summary>拖动经过时悬停的分组变了（0 表示离开）：用来更新跟随提示里的“→ 分组”。</summary>
        public event Action<int> DropHoverChanged;

        public GroupFlatList()
        {
            RowHeight = Theme.Px(52);
            AllowDrop = true;
        }

        protected override void OnDragEnter(DragEventArgs e) { UpdateDropTarget(e); }

        protected override void OnDragOver(DragEventArgs e) { UpdateDropTarget(e); }

        protected override void OnDragLeave(EventArgs e)
        {
            if (DropIndex >= 0) { DropIndex = -1; Invalidate(); if (DropHoverChanged != null) DropHoverChanged(0); }
            base.OnDragLeave(e);
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            int idx = DropIndex;
            DropIndex = -1;
            Invalidate();
            if (DropHoverChanged != null) DropHoverChanged(0);
            base.OnDragDrop(e);
            string[] ids = ReadIds(e.Data);
            if (idx >= 1 && ids != null && ids.Length > 0 && Dropped != null) Dropped(idx, ids);
        }

        void UpdateDropTarget(DragEventArgs e)
        {
            string[] ids = ReadIds(e.Data);
            Point p = PointToClient(new Point(e.X, e.Y));
            int idx = IndexFromPoint(p);
            bool ok = ids != null && idx >= 1;
            e.Effect = ok ? DragDropEffects.Move : DragDropEffects.None;
            int show = ok ? idx : -1;
            if (show != DropIndex) { DropIndex = show; Invalidate(); if (DropHoverChanged != null) DropHoverChanged(show); }
        }

        static string[] ReadIds(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DragFormat)) return null;
            string s = data.GetData(DragFormat) as string;
            if (string.IsNullOrEmpty(s)) return null;
            return s.Split(',');
        }

        protected override int RowCount { get { return Items.Count; } }

        public void BeginUpdate() { }
        public void EndUpdate() { Reload(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            dragStart = e.Location;
            dragging = false;
            if (tipShown) { DragStack.HideTip(); tipShown = false; }
            // 点在右侧竖向滚动条区域：拖动只滚列表，不能当成拖分组
            if (e.X >= RowContentWidth)
            {
                dragFrom = -1;
                dragTo = -1;
                return;
            }
            dragFrom = (Reorderable && e.Button == MouseButtons.Left) ? IndexFromPoint(e.Location) : -1;
            dragTo = dragFrom;
            if (dragFrom >= 0) Capture = true;   // 拖到控件外松手也能收到 MouseUp
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            // 左键已经松开却没等到 MouseUp（拖到窗口外松手）：收掉提示并清掉拖动状态
            if (dragFrom >= 0 && (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                dragFrom = -1;
                dragging = false;
                if (tipShown) { DragStack.HideTip(); tipShown = false; }
                Capture = false;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragFrom >= 0 && dragging && (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                dragFrom = -1;
                dragging = false;
                if (tipShown) { DragStack.HideTip(); tipShown = false; }
                Capture = false;
                Invalidate();
            }
            if (dragFrom >= 0 && e.Button == MouseButtons.Left && !dragging)
            {
                Size ds = SystemInformation.DragSize;
                if (Math.Abs(e.X - dragStart.X) > ds.Width || Math.Abs(e.Y - dragStart.Y) > ds.Height)
                {
                    dragging = true;
                    if (dragFrom >= 2 && dragFrom < Items.Count)
                    {
                        int c = (dragFrom < Counts.Count) ? Counts[dragFrom] : 0;
                        DragStack.ShowGroup(Items[dragFrom], c, RowContentWidth, RowHeight);
                        tipShown = true;
                    }
                    else if (dragFrom >= 0 && dragFrom < Items.Count)
                    {
                        DragStack.ShowLocked(Items[dragFrom]);
                        tipShown = true;
                    }
                }
            }
            if (dragging)
            {
                int to = DragTo(e.Location);
                if (to != dragTo) { dragTo = to; Invalidate(); }
                if (tipShown && (Control.MouseButtons & MouseButtons.Left) == 0)
                {
                    DragStack.HideTip();
                    tipShown = false;
                }
            }
            base.OnMouseMove(e);
        }

        int DragTo(Point location)
        {
            int to = IndexFromPoint(location);
            if (to >= 0) return to;
            // 拖出列表左右边界（例如拖到右侧片段表格上方松手）应视为取消，不能追加到末尾
            if (location.X < 0 || location.X >= RowContentWidth) return -1;
            // 拖到最后一个分组下方：插到分组末尾
            int bottom = RowCount * RowHeight - ScrollY;
            if (location.Y >= bottom && RowCount > 0) return RowCount;
            return -1;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture) return;
            if (dragFrom >= 0 || dragTo >= 0 || dragging || tipShown)
            {
                if (tipShown) { DragStack.HideTip(); tipShown = false; }
                dragFrom = -1;
                dragTo = -1;
                dragging = false;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int from = dragFrom;
            bool wasDragging = dragging;
            dragFrom = -1;
            dragTo = -1;
            dragging = false;
            Capture = false;
            if (tipShown) { DragStack.HideTip(); tipShown = false; }
            Invalidate();
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (from < 2 || !Reorderable || !wasDragging) return;
            int to = DragTo(e.Location);
            if (to < 2 || to == from) return;
            if (Reordered != null) Reordered(from, to);
        }

        protected override void PaintRow(Graphics g, int index, Rectangle bounds, bool selected, bool hover)
        {
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, bounds);
            Rectangle r = new Rectangle(bounds.X + Theme.Px(2), bounds.Y + Theme.Px(2),
                                        bounds.Width - Theme.Px(8), bounds.Height - Theme.Px(4));
            if (dragging && dragFrom >= 0 && index == dragTo && dragTo != dragFrom)
            {
                Theme.FillRound(g, r, Theme.Px(7), Theme.Sel);
                Theme.StrokeRound(g, r, Theme.Px(7), Theme.Accent);
            }
            else if (selected) Theme.FillRound(g, r, Theme.Px(7), Theme.Sel);
            else if (hover) Theme.FillRound(g, r, Theme.Px(7), Theme.Hover);
            if (index == DropIndex && !selected)
            {
                Theme.FillRound(g, r, Theme.Px(7), Theme.AccentSoftHi);
                Theme.StrokeRound(g, r, Theme.Px(7), Theme.Accent);
            }

            // 拖动中：向上拖画在目标行上沿；向下拖画在目标行下沿（与落点语义一致）
            if (dragFrom >= 0 && dragging && index == HoverIndex && index >= 2 && index != dragFrom)
            {
                int lineY = index > dragFrom ? r.Bottom : r.Y;
                using (Pen p = new Pen(Theme.Accent, Theme.Px(2)))
                    g.DrawLine(p, r.X + Theme.Px(4), lineY, r.Right - Theme.Px(4), lineY);
            }

            string text = index < Items.Count ? Items[index] : "";
            int count = (index < Counts.Count) ? Counts[index] : -1;
            int ty = count >= 0 ? r.Y + Theme.Px(7) : r.Y;
            int tx = r.X + Theme.Px(10);
            if (index < 2)
            {
                int isz = Theme.Px(15);
                int iy = ty + (Theme.Px(20) - isz) / 2;
                Color ic = selected ? Theme.Text : Theme.Dim;
                Icons.Draw(g, index == 0 ? "folder-simple" : "folder-simple-dashed",
                    new Rectangle(tx, iy, isz, isz), ic, 0.92f);
                tx += isz + Theme.Px(7);
            }
            Theme.Txt(g, text, Theme.F(10f), selected ? Theme.Text : Theme.Dim,
                new Rectangle(tx, ty, Math.Max(Theme.Px(40), r.Right - tx - Theme.Px(4)), Theme.Px(20)), Theme.LeftMid);
            if (count >= 0)
            {
                Theme.Txt(g, "共有 " + count + " 个片段", Theme.F(8.2f), Theme.Dim2,
                    new Rectangle(tx, r.Y + Theme.Px(24), Math.Max(Theme.Px(40), r.Right - tx - Theme.Px(4)), Theme.Px(16)), Theme.LeftMid);
            }
        }
    }
}

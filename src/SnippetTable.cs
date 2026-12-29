using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 片段表格：表头（片段说明 / 状态 / 关键字 / 文本片段）+ 行内开关 + 行尾插入按钮。
    /// 纯自绘，不依赖 ListView，配色随时跟着 Theme 走。
    /// </summary>
    public class SnippetTable : Control
    {
        public List<Snippet> Rows = new List<Snippet>();
        public event EventHandler SelectionChanged;
        public event EventHandler Toggled;
        public event EventHandler InsertRequested;
        public event EventHandler EditRequested;

        /// <summary>拖动排序完成（from/to 是 Rows 的下标）。</summary>
        public event Action<int, int> Reordered;

        Snippet selected;
        readonly System.Collections.Generic.HashSet<string> checkedIds = new System.Collections.Generic.HashSet<string>();
        public event EventHandler CheckChanged;
        int hoverRow = -1;
        int hoverPart = 0;      // 0=行 1=开关 2=插入按钮
        int offset = 0;
        int dragFrom = -1;
        int dragStartX, dragStartY;
        bool tipShown;
        bool dragActive;

        int dragTo = -1;

        int headerH = 34;
        public int TotalCount = -1;
        public string EmptyText = "这里还没有片段，点右下角「新建片段」开始";
        int rowH = 46;
        int actionW = 52;
        int statusW = 62;
        int keysW = 168;
        int checkableCount;
        Bitmap rowBuf;
        Graphics rowBufG;

        public SnippetTable()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Font = Theme.F(9.5f);
            headerH = Theme.Px(34);
            rowH = Theme.Px(46);
            actionW = Theme.Px(52);
            statusW = Theme.Px(62);
            keysW = Theme.Px(168);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (rowBufG != null) { rowBufG.Dispose(); rowBufG = null; }
                if (rowBuf != null) { rowBuf.Dispose(); rowBuf = null; }
            }
            base.Dispose(disposing);
        }

        public Snippet SelectedRow { get { return selected; } }


        public List<Snippet> CheckedRows()
        {
            List<Snippet> list = new List<Snippet>();
            for (int i = 0; i < Rows.Count; i++)
                if (checkedIds.Contains(Rows[i].Id)) list.Add(Rows[i]);
            return list;
        }

        public void ClearChecked()
        {
            if (checkedIds.Count == 0) return;
            checkedIds.Clear();
            Invalidate();
            if (CheckChanged != null) CheckChanged(this, EventArgs.Empty);
        }

        public void CheckAll(bool on)
        {
            checkedIds.Clear();
            if (on)
                for (int i = 0; i < Rows.Count; i++)
                    if (!string.IsNullOrEmpty(Rows[i].Id)) checkedIds.Add(Rows[i].Id);
            Invalidate();
            if (CheckChanged != null) CheckChanged(this, EventArgs.Empty);
        }

        bool IsChecked(Snippet s)
        {
            return s != null && s.Id != null && checkedIds.Contains(s.Id);
        }

        public void SetRows(List<Snippet> rows, string keepId)
        {
            Rows = rows;
            selected = null;
            checkableCount = 0;
            for (int i = 0; i < rows.Count; i++) if (!string.IsNullOrEmpty(rows[i].Id)) checkableCount++;
            if (checkedIds.Count > 0)
            {
                // 大列表用 HashSet 做 O(1) 判活，避免勾选很多行时每行都做 List.Contains
                HashSet<string> alive = new HashSet<string>();
                for (int i = 0; i < rows.Count; i++) if (rows[i].Id != null) alive.Add(rows[i].Id);
                checkedIds.RemoveWhere(delegate (string id) { return !alive.Contains(id); });
            }
            if (keepId != null)
                for (int i = 0; i < Rows.Count; i++)
                    if (Rows[i].Id == keepId) { selected = Rows[i]; break; }
            if (selected != null) EnsureVisible(selected);
            else { offset = 0; ClampOffset(); }
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        public void SelectRow(Snippet s)
        {
            // 搜索/分组过滤后 s 可能已经不在当前行里；此时若仍把它记为选中项，
            // 屏幕上没有选中行，但 Delete/插入仍作用在它身上，会误删看不见的片段。
            if (s != null && Rows.IndexOf(s) < 0) s = null;
            selected = s;
            EnsureVisible(s);
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }


        void EnsureVisible(Snippet s)
        {
            int idx = Rows.IndexOf(s);
            if (idx < 0) return;
            int view = Math.Max(1, (Height - headerH) / rowH);
            if (idx * rowH < offset) offset = idx * rowH;
            else if ((idx + 1) * rowH > offset + view * rowH) offset = (idx + 1) * rowH - view * rowH;
            ClampOffset();
        }

        void ClampOffset()
        {
            int total = Rows.Count * rowH;
            int view = Height - headerH;
            if (offset > total - view) offset = total - view;
            if (offset < 0) offset = 0;
        }

        int[] Cols()
        {
            int w = Width;
            int rest = w - actionW - statusW - keysW;
            if (rest < Theme.Px(120)) rest = Theme.Px(120);
            int titleW = (int)(rest * 0.44f);
            int contentW = rest - titleW;
            return new int[] { titleW, statusW, keysW, contentW, actionW };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, ClientRectangle);

            int[] cw = Cols();
            int w = Width;
            int h = Height;

            // ---- header
            using (SolidBrush b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, 0, 0, w, headerH);
            using (Pen p = new Pen(Theme.BorderSoft)) g.DrawLine(p, 0, headerH - 1, w, headerH - 1);
            Font fh = Theme.F(9f);
            int hx = Theme.Px(10);
            DrawCheck(g, new Rectangle(hx, (headerH - Theme.Px(16)) / 2, Theme.Px(16), Theme.Px(16)), checkedIds.Count > 0 && checkedIds.Count >= CountCheckable(), false);
            Theme.Txt(g, "片段说明", fh, Theme.Dim, new Rectangle(hx + Theme.Px(24), 0, cw[0] - Theme.Px(34), headerH), Theme.LeftMid);
            hx += cw[0];
            Theme.Txt(g, "状态", fh, Theme.Dim, new Rectangle(hx, 0, cw[1], headerH), Theme.CenterMid);
            hx += cw[1];
            Theme.Txt(g, "关键字", fh, Theme.Dim, new Rectangle(hx, 0, cw[2] - Theme.Px(8), headerH), Theme.LeftMid);
            hx += cw[2];
            Theme.Txt(g, "文本片段", fh, Theme.Dim, new Rectangle(hx, 0, cw[3] - Theme.Px(8), headerH), Theme.LeftMid);
            if (TotalCount >= 0)
                Theme.Txt(g, "共 " + TotalCount + " 条", Theme.F(8.8f), Theme.Dim2,
                    new Rectangle(0, 0, w - Theme.Px(14), headerH),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            if (Rows.Count == 0)
            {
                Theme.Txt(g, EmptyText, Theme.F(10f), Theme.Dim2,
                    new Rectangle(0, headerH, w, h - headerH), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            // ---- rows（画到离屏位图再贴回来：文本走 GDI，不吃 Graphics 裁剪，否则滚动时会盖住表头）
            int viewH = h - headerH;
            if (viewH > 0 && w > 0)
            {
                // 复用离屏位图：大列表滚动/每次重绘不再反复分配整屏位图，减少 GC 抖动
                if (rowBuf == null || rowBuf.Width != w || rowBuf.Height != viewH)
                {
                    if (rowBufG != null) { rowBufG.Dispose(); rowBufG = null; }
                    if (rowBuf != null) { rowBuf.Dispose(); rowBuf = null; }
                    rowBuf = new Bitmap(w, viewH, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                    rowBufG = Graphics.FromImage(rowBuf);
                }
                rowBufG.SmoothingMode = SmoothingMode.AntiAlias;
                rowBufG.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using (SolidBrush nb = new SolidBrush(Theme.Card)) rowBufG.FillRectangle(nb, 0, 0, w, viewH);
                DrawRows(rowBufG, cw, w, viewH);
                System.Drawing.Drawing2D.CompositingMode cm = g.CompositingMode;
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.DrawImageUnscaled(rowBuf, 0, headerH);
                g.CompositingMode = cm;
                using (SolidBrush wb2 = new SolidBrush(Theme.Card))
                {
                    g.FillRectangle(wb2, 0, headerH, w, 1);
                    g.FillRectangle(wb2, 0, headerH, 1, viewH);
                }
            }
            // 滚动条
            int total = Rows.Count * rowH;
            int view = h - headerH;
            if (total > view)
            {
                int barH = Math.Max(Theme.Px(24), view * view / total);
                int barY = headerH + (view - barH) * offset / Math.Max(1, total - view);
                Rectangle br = new Rectangle(w - Theme.Px(5), barY, Theme.Px(3), barH);
                Theme.FillRound(g, br, Theme.Px(2), Theme.Border);
            }
        }

        // 离屏位图里的文字用 GDI+ 画：TextRenderer(GDI) 在这种 24/32bpp 内存位图上会出现重影
        static readonly StringFormat SfLeft = MakeSf();

        static StringFormat MakeSf()
        {
            StringFormat f = new StringFormat(StringFormatFlags.NoWrap);
            f.Alignment = StringAlignment.Near;
            f.LineAlignment = StringAlignment.Center;
            f.Trimming = StringTrimming.EllipsisCharacter;
            return f;
        }

        static void TxtG(Graphics g, string s, Font f, Color c, Rectangle r)
        {
            if (s == null || s.Length == 0) return;
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, r, SfLeft);
        }
        int CountCheckable()
        {
            return checkableCount;
        }

        void DrawRows(Graphics g, int[] cw, int w, int viewH)
        {
            int y = -offset;
            for (int i = 0; i < Rows.Count; i++)
            {
                Snippet s = Rows[i];
                int rh = rowH;
                if (y + rh <= 0) { y += rh; continue; }
                if (y >= viewH) break;

                bool sel = s == selected;
                bool hov = i == hoverRow;
                int target = dragFrom >= 0 && dragTo >= 0 && dragTo < Rows.Count ? dragTo : -1;
                if (target >= Rows.Count - 1 && dragTo >= Rows.Count) target = Rows.Count - 1;
                bool dropTarget = target == i && i != dragFrom;
                // 每条片段的高亮块用圆角矩形，左右和上下留少量内边距，和外层列表的圆角风格一致。
                int rowPadX = Theme.Px(4);
                int rowPadY = Theme.Px(2);
                int rowRad = Theme.Px(8);
                Rectangle rowRect = new Rectangle(rowPadX, y + rowPadY, w - rowPadX * 2, rh - rowPadY * 2);
                if (sel || dropTarget) Theme.FillRound(g, rowRect, rowRad, Theme.Sel);
                else if (hov) Theme.FillRound(g, rowRect, rowRad, Theme.Hover);
                if (!sel && !hov)
                {
                    using (Pen p = new Pen(Theme.BorderSoft)) g.DrawLine(p, Theme.Px(10), y + rh - 1, w - Theme.Px(10), y + rh - 1);
                }
                if (dropTarget && !sel)
                {
                    using (GraphicsPath path = Theme.Round(new Rectangle(rowRect.X, rowRect.Y, rowRect.Width - 1, rowRect.Height - 1), rowRad))
                    using (Pen p = new Pen(Theme.Accent, Math.Max(1.5f, Theme.Px(1))))
                        g.DrawPath(p, path);
                }

                int x = Theme.Px(10);
                bool chk = IsChecked(s);
                DrawCheck(g, new Rectangle(x, y + (rh - Theme.Px(16)) / 2, Theme.Px(16), Theme.Px(16)), chk, sel);
                Font ft = Theme.F(9.8f, FontStyle.Bold);
                string title = (s.Title == null || s.Title.Length == 0) ? "(无标题)" : s.Title;
                TxtG(g, title, ft, sel ? Theme.OnSel : (s.Enabled ? Theme.Text : Theme.Dim),
                    new Rectangle(x + Theme.Px(24), y, cw[0] - Theme.Px(34), rh));
                x += cw[0];

                bool on = s.Enabled;
                int tw = Theme.Px(38), th = Theme.Px(21);
                Rectangle tr = new Rectangle(x + (cw[1] - tw) / 2, y + (rh - th) / 2, tw, th);
                DrawSwitch(g, tr, on, sel);

                x += cw[1];
                string keys = string.Join(" · ", s.KeyList());
                TxtG(g, keys, Theme.F(9f), sel ? Theme.OnSel : Theme.Accent,
                    new Rectangle(x, y, cw[2] - Theme.Px(8), rh));
                x += cw[2];

                string prev = Norm(s.Content);
                TxtG(g, prev, Theme.F(9f), sel ? Theme.Dim : Theme.Dim2,
                    new Rectangle(x, y, cw[3] - Theme.Px(8), rh));
                x += cw[3];

                Rectangle ar = new Rectangle(x + (cw[4] - Theme.Px(26)) / 2 - Theme.Px(8), y + (rh - Theme.Px(26)) / 2, Theme.Px(26), Theme.Px(26));
                bool aHover = hov && hoverPart == 2;
                Theme.FillRound(g, ar, Theme.Px(7), aHover ? Theme.Accent : (sel ? Theme.Hover : Theme.Field));
                Icons.Draw(g, "Enter", new RectangleF(ar.X, ar.Y, ar.Width, ar.Height),
                           aHover ? Theme.OnAccent : Theme.Accent, 0.52f, 0);

                y += rh;
            }
            // 拖动排序：落点画一条强调色插入线（坐标与 DrawRows 一致，是去掉滚动偏移后的内容坐标）
            if (dragFrom >= 0 && dragTo >= 0 && dragTo != dragFrom)
            {
                int ty = dragTo * rowH - offset;
                // 向下拖：实际会插到目标行之后，插入线画在目标行下沿；
                // 向上拖：插到目标行之前，画在上沿。拖到末尾则画在列表底部。
                if (dragTo < Rows.Count && dragTo > dragFrom) ty += rowH;
                if (ty >= 0 && ty <= viewH)
                {
                    using (Pen p = new Pen(Theme.Accent, Math.Max(2f, Theme.Px(2))))
                        g.DrawLine(p, Theme.Px(10), ty, w - Theme.Px(10), ty);
                }
            }
        }

        void DrawCheck(Graphics g, Rectangle r, bool on, bool selRow)
        {
            if (on)
            {
                Theme.FillRound(g, r, Theme.Px(4), Theme.Accent);
                using (Pen p = new Pen(Color.White, Math.Max(1.6f, Theme.Px(2))))
                {
                    p.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    g.DrawLines(p, new Point[] {
                        new Point(r.X + r.Width * 26 / 100, r.Y + r.Height * 52 / 100),
                        new Point(r.X + r.Width * 43 / 100, r.Y + r.Height * 70 / 100),
                        new Point(r.X + r.Width * 74 / 100, r.Y + r.Height * 32 / 100) });
                }
            }
            else
            {
                Theme.FillRound(g, r, Theme.Px(4), Theme.Card);
                Theme.StrokeRound(g, r, Theme.Px(4), Theme.Border);
            }
        }
        void DrawSwitch(Graphics g, Rectangle r, bool on, bool sel)
        {
            Color track = on ? Theme.Accent : Color.FromArgb(198, 203, 213);
            Theme.FillRound(g, r, r.Height / 2, track);
            int kd = r.Height - Theme.Px(2);
            int kx = on ? r.Right - kd - Theme.Px(1) : r.Left + Theme.Px(1);
            Rectangle kr = new Rectangle(kx, r.Y + Theme.Px(1), kd, kd);
            using (SolidBrush b = new SolidBrush(Color.White))
                g.FillEllipse(b, kr);
        }

        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Replace("\r", "").Replace("\n", "  ·  ");
            if (t.Length > 160) t = TextUtil.Cut(t, 160) + "…";
            return t;
        }

        /// <summary>按客户区 Y 选中对应行（右键菜单前调用，避免操作到上一次选中的行）。返回是否命中某一行。</summary>
        public bool SelectAt(int clientY)
        {
            int i = RowAt(clientY);
            if (i < 0 || i >= Rows.Count) return false;
            SelectRow(Rows[i]);
            return true;
        }
        void InvalidateRow(int i)
        {
            if (i < 0) return;
            int y = headerH + i * rowH - offset;
            if (y + rowH < headerH || y > Height) return;
            Invalidate(new Rectangle(0, Math.Max(headerH, y - 1), ClientWidth, Math.Min(rowH + 2, Height - headerH)));
        }

        int ClientWidth { get { return Width; } }

        int RowAt(int y)
        {
            // 拖拽排序会捕获鼠标，拖到表格底栏或窗口外时 y 会超出控件高度：
            // 超出可视区域一律不算命中，才能走下面“拖到底部 = 插到末尾”的分支
            if (y < headerH || y >= Height) return -1;
            int idx = (y - headerH + offset) / rowH;
            if (idx < 0 || idx >= Rows.Count) return -1;
            return idx;
        }

        // 复选框绘制在 [Px(10), Px(10)+Px(16)]：命中区必须跟绘制同样的 DPI 缩放，不能用写死的 Px(26)
        bool OnCheckbox(int x)
        {
            int left = Theme.Px(10);
            return x >= left && x <= left + Theme.Px(16);
        }

        int PartAt(int x, int y)
        {
            if (y < headerH) return 0;
            int[] cw = Cols();
            int acc = cw[0];
            if (x >= acc && x < acc + cw[1]) return 1;
            acc += cw[1] + cw[2] + cw[3];
            if (x >= acc) return 2;
            return 0;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragFrom >= 0 && (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                if (tipShown) { DragStack.HideTip(); tipShown = false; }
                dragFrom = -1; dragTo = -1; dragActive = false;
                Invalidate();
            }
            int r = RowAt(e.Y);
            int part = r >= 0 ? PartAt(e.X, e.Y) : 0;

            // 拖动排序：按住行主体上下拖，落点画插入线
            if (dragFrom >= 0 && (Control.MouseButtons & MouseButtons.Left) == MouseButtons.Left)
            {
                if (!dragActive)
                {
                    // 横向移动也要算进拖动阈值：以前只看纵向，导致按住行直着往左拖出表格时
                    // 一直进不到下面的跨控件拖放分支，必须顺便上下晃一下才能移动分组。
                    if (Math.Abs(e.X - dragStartX) <= Theme.Px(4) && Math.Abs(e.Y - dragStartY) <= Theme.Px(4)) return;
                    dragActive = true;
                }
                // 往左拖出表格 → 进入 OLE 拖放，由左侧分组列表接收（跨控件移动分组）
                if (e.X < 0)
                {
                    List<Snippet> move = null;
                    int from = dragFrom;
                    if (from >= 0 && from < Rows.Count && checkedIds.Contains(Rows[from].Id))
                        move = CheckedRows();
                    if (move == null || move.Count == 0)
                    {
                        move = new List<Snippet>();
                        if (from >= 0 && from < Rows.Count) move.Add(Rows[from]);
                    }
                    if (move.Count > 0)
                    {
                        string ids = "";
                        for (int i = 0; i < move.Count; i++)
                        {
                            if (i > 0) ids += ",";
                            ids += move[i].Id;
                        }
                        // 先取出拖动数据并清状态，最后才能放掉鼠标捕获：
                        // Capture=false 会同步触发 OnMouseCaptureChanged，提前清会把 dragFrom 置 -1 导致取不到条目
                        dragFrom = -1; dragTo = -1; tipShown = false; dragActive = false;
                        Invalidate();
                        Capture = false;   // 交给 DoDragDrop 自己抓鼠标，松手在外面也能结束
                        DragStack.ShowFor(move);
                        try { DoDragDrop(new DataObject(GroupFlatList.DragFormat, ids), DragDropEffects.Move); }
                        finally { DragStack.HideTip(); }
                        return;
                    }
                }
                if (!tipShown && (Math.Abs(e.X - dragStartX) > Theme.Px(4) || Math.Abs(e.Y - dragStartY) > Theme.Px(4)))
                {
                    List<Snippet> mv = null;
                    if (dragFrom >= 0 && dragFrom < Rows.Count && checkedIds.Contains(Rows[dragFrom].Id))
                        mv = CheckedRows();
                    if (mv == null || mv.Count == 0)
                    {
                        mv = new List<Snippet>();
                        if (dragFrom >= 0 && dragFrom < Rows.Count) mv.Add(Rows[dragFrom]);
                    }
                    if (mv.Count > 0) { DragStack.ShowFor(mv); tipShown = true; }
                }
                int to = r;
                if (to < 0 && e.Y >= headerH)
                {
                    int bottom = headerH + Rows.Count * rowH - offset;
                    if (e.Y >= bottom) to = Rows.Count;   // 拖到表格底部以下 = 插到末尾
                }
                if (to != dragTo) { dragTo = to; Invalidate(); }
                Cursor = Cursors.SizeAll;
                return;
            }

            if (r != hoverRow || part != hoverPart)
            {
                int old = hoverRow;
                hoverRow = r; hoverPart = part;
                Cursor = part > 0 ? Cursors.Hand : Cursors.Default;
                // 只重画旧/新这两行：整表重绘时 1000 行要重画整块离屏位图，鼠标划过会明显卡一下
                InvalidateRow(old);
                InvalidateRow(r);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (tipShown) { DragStack.HideTip(); tipShown = false; }
            int from = dragFrom, to = dragActive ? dragTo : -1;
            dragFrom = -1; dragTo = -1; dragActive = false;
            Capture = false;
            Invalidate();
            if (e.Button != MouseButtons.Left) return;
            if (from >= 0 && to >= 0 && from != to && Reordered != null) Reordered(from, to);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && (dragFrom >= 0 || dragTo >= 0 || dragActive || tipShown))
            {
                if (tipShown) { DragStack.HideTip(); tipShown = false; }
                dragFrom = -1; dragTo = -1; dragActive = false;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            // 左键已经松开却没等到 MouseUp（比如在表格外松手）：把跟随提示收掉，避免残留
            if ((Control.MouseButtons & MouseButtons.Left) == 0)
            {
                if (tipShown) { DragStack.HideTip(); tipShown = false; }
                dragFrom = -1; dragTo = -1; dragActive = false;
                Capture = false;
            }
            int old = hoverRow;
            hoverRow = -1; hoverPart = 0;
            Cursor = Cursors.Default;
            InvalidateRow(old);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                int ri = RowAt(e.Y);
                if (ri >= 0 && PartAt(e.X, e.Y) == 0)
                {
                    Snippet s0 = Rows[ri];
                    if (s0 != selected) { selected = s0; Invalidate(); if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty); }
                }
                return;
            }
            Focus();
            dragFrom = -1; dragTo = -1; dragActive = false;

            // 表头：全选 / 全不选
            if (e.Y < headerH && OnCheckbox(e.X))
            {
                CheckAll(!(checkedIds.Count > 0 && checkedIds.Count >= CountCheckable()));
                return;
            }

            int idx = RowAt(e.Y);
            if (idx < 0) return;
            Snippet s = Rows[idx];

            // 行首复选框
            if (OnCheckbox(e.X))
            {
                if (string.IsNullOrEmpty(s.Id)) return;
                if (checkedIds.Contains(s.Id)) checkedIds.Remove(s.Id);
                else checkedIds.Add(s.Id);
                Invalidate();
                if (CheckChanged != null) CheckChanged(this, EventArgs.Empty);
                return;
            }

            int part = PartAt(e.X, e.Y);
            if (s != selected)
            {
                selected = s;
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            }
            if (part == 0)
            {
                // 行主体按下：可以开始拖动排序（松手时再看落点）
                dragFrom = idx; dragStartX = e.X; dragStartY = e.Y;
                dragTo = idx;
                Capture = true;
            }
            else if (part == 1)
            {
                s.Enabled = !s.Enabled;
                Invalidate();
                if (Toggled != null) Toggled(this, EventArgs.Empty);
            }
            else if (part == 2)
            {
                if (InsertRequested != null) InsertRequested(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = RowAt(e.Y);
            bool onCheckbox = OnCheckbox(e.X);
            // 行首复选框属于开关控件，不在双击编辑的命中范围内；否则双击复选框会先切两次勾选再弹出编辑窗
            if (idx >= 0 && !onCheckbox && PartAt(e.X, e.Y) == 0)
            {
                selected = Rows[idx];
                Invalidate();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                if (EditRequested != null) EditRequested(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Delta == 0) return;
            // 先乘后除：触控板小 Delta 按比例滚动，常规滚轮（120）仍是 3 行
            offset -= e.Delta * rowH * 3 / 120;
            ClampOffset();
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Rows.Count == 0) return;
            int idx = selected == null ? -1 : Rows.IndexOf(selected);
            if (e.KeyCode == Keys.Down)
            {
                idx = Math.Min(Rows.Count - 1, idx + 1);
                SelectRow(Rows[idx]);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Up)
            {
                idx = idx <= 0 ? 0 : idx - 1;
                SelectRow(Rows[idx]);
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                if (selected != null && EditRequested != null) EditRequested(this, EventArgs.Empty);
                e.Handled = true;
            }
        }
    }
}

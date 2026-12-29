using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>JSON 历史列表：模态弹层，双击载入、右键删除。</summary>
    public class HistoryDrop : Form
    {
        const int HeadH = 30;

        public string Picked;
        public bool Changed;      // 是否动过历史（保存/删除/清空）

        readonly List<HistoryItem> items = new List<HistoryItem>();
        readonly List<int> rows = new List<int>();
        readonly List<bool> rowsHead = new List<bool>();
        readonly List<string> rowsDay = new List<string>();

        RButton btnClose, btnSave, btnClear, btnDone;
        Label foot;
        int scroll;
        int selected = -1;
        // 展开状态按条目对象引用记（不影响索引 / 删除后的顺序）；不能按时间戳，两条同时间历史会串在一起
        readonly HashSet<HistoryItem> expanded = new HashSet<HistoryItem>();
        // 展开过的超长条目按条目对象引用缓存换行结果，避免滚动/重绘时反复把 400 KB 文本重新切行
        readonly Dictionary<HistoryItem, List<string>> lineCache = new Dictionary<HistoryItem, List<string>>();
        int[] rowTops = new int[0];
        int hoverRow = -1;
        bool dragging;
        bool suppressDoubleClick;
        int[] rowHeights = new int[0];
        const int ExpHeadH = 26, ExpLineH = 18, ExpFootH = 24;
        const int MaxExpandLines = JsonHistory.MaxItemChars + 1;   // 单条上限字符全为换行时最多 409601 个显示行

        string currentText;

        public HistoryDrop(string current) : this(current, null) { }

        public HistoryDrop(string current, Control owner)
        {
            currentText = current == null ? "" : current;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            BackColor = Theme.Bg;
            Rectangle wa = (owner != null && owner.IsHandleCreated)
                ? Screen.FromControl(owner).WorkingArea
                : Screen.PrimaryScreen.WorkingArea;
            int wantW = Math.Min(Theme.Px(780), Math.Max(Theme.Px(320), wa.Width - Theme.Px(80)));
            int wantH = Math.Min(Theme.Px(600), Math.Max(Theme.Px(220), wa.Height - Theme.Px(80)));
            int cw = Math.Min(wa.Width, Math.Max(Theme.Px(560), wantW));
            int ch = Math.Min(wa.Height, Math.Max(Theme.Px(432), wantH));
            ClientSize = new Size(Math.Max(Theme.Px(260), cw), Math.Max(Theme.Px(220), ch));
            DoubleBuffered = true;
            KeyPreview = true;
            Theme.ApplyWindowRegion(this);

            btnClose = new RButton();
            btnClose.Text = "✕";
            btnClose.Kind = BtnKind.Subtle;
            btnClose.Borderless = true;
            btnClose.Font = Theme.F(9f);
            btnClose.TabStop = false;
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            btnSave = new RButton();
            btnSave.Text = "保存当前输入";
            btnSave.Kind = BtnKind.Ghost;
            btnSave.Font = Theme.F(9.2f);
            btnSave.Click += delegate { DoSaveCurrent(); };
            Controls.Add(btnSave);

            btnClear = new RButton();
            btnClear.Text = "清空历史";
            btnClear.Kind = BtnKind.DangerOutline;
            btnClear.Font = Theme.F(9.2f);
            btnClear.Click += delegate { DoClear(); };
            Controls.Add(btnClear);

            btnDone = new RButton();
            btnDone.Text = "关闭";
            btnDone.Kind = BtnKind.Primary;
            btnDone.Font = Theme.F(9.2f);
            btnDone.Click += delegate { Close(); };
            Controls.Add(btnDone);

            foot = new Label();
            foot.AutoSize = false;
            foot.BackColor = Theme.Bg;
            foot.ForeColor = Theme.Dim2;
            foot.Font = Theme.F(8.8f);
            foot.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(foot);

            Reload();

            // 展开行的高度取决于当时的文本宽度：改窗宽必须重算行高，否则变窄截断、变宽留白
            Resize += delegate { lineCache.Clear(); RebuildRows(); LayoutAll(); };
            LayoutAll();

            MouseWheel += delegate (object s, MouseEventArgs e) { if (e.Delta != 0) ScrollBy(-e.Delta * Theme.Px(ExpLineH) * 3 / 120); };
            MouseUp += delegate (object s, MouseEventArgs e) { if (dragging) { dragging = false; Capture = false; } };
            MouseDown += OnListMouseDown;
            MouseMove += OnListMouseMove;
            MouseLeave += delegate { if (hoverRow != -1) { int old = hoverRow; hoverRow = -1; InvalidateItemRow(old); } };
            MouseDoubleClick += OnListDoubleClick;
            KeyDown += OnListKey;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) dragging = false;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // 列表本身没有独立控件，默认焦点会落到第一个按钮「保存当前输入」上；
            // 不收回窗体的话，刚打开按 Enter/空格会误触保存，而不是操作历史列表。
            if (selected < 0 && items.Count > 0) selected = 0;
            ActiveControl = null;
            Focus();
            Invalidate();
        }

        void Reload()
        {
            items.Clear();
            lineCache.Clear();
            items.AddRange(JsonHistory.Items);
            // 清空/删除/重复保存都会换掉 HistoryItem 实例；旧对象的展开状态必须一起丢掉，
            // 否则弹层不关闭时会一直强引用旧对象及其大段 JSON 文本。
            if (expanded.Count > 0)
            {
                expanded.RemoveWhere(delegate(HistoryItem it)
                {
                    if (it == null) return true;
                    for (int i = 0; i < items.Count; i++)
                        if (object.ReferenceEquals(items[i], it)) return false;
                    return true;
                });
            }
            BuildRows();
            if (selected >= items.Count) selected = items.Count - 1;
            ClampScroll();
            foot.Text = "共 " + items.Count + " 条 · 最多保留 " + JsonHistory.MaxItems + " 条 · 只存原始 JSON";
            btnClear.Enabled = items.Count > 0;
            Invalidate();
        }

        void BuildRows()
        {
            rows.Clear(); rowsHead.Clear(); rowsDay.Clear();
            string lastDay = null;
            for (int i = 0; i < items.Count; i++)
            {
                string day = items[i].Time.ToString("yyyy-MM-dd");
                if (day != lastDay)
                {
                    lastDay = day;
                    rows.Add(-1); rowsHead.Add(true); rowsDay.Add(items[i].Time.ToString("yyyy年M月d日 dddd"));
                }
                rows.Add(i); rowsHead.Add(false); rowsDay.Add(null);
            }
            RebuildRows();
        }

        /// <summary>按「是否展开」重算每一行的高度与前缀和。</summary>
        void RebuildRows()
        {
            rowTops = new int[rows.Count];
            rowHeights = new int[rows.Count];
            int acc = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                int hh = rowsHead[i] ? Theme.Px(HeadH) : ItemHeight(rows[i]);
                rowTops[i] = acc;
                rowHeights[i] = hh;
                acc += hh;
            }
            ClampScroll();
            Invalidate();
        }

        const int CollapsedLines = 5;   // 与超级剪切板一致

        /// <summary>展开条目的全部显示行（结果缓存；折叠/重排时清掉对应缓存）。</summary>
        List<string> LinesFor(HistoryItem it)
        {
            List<string> lines;
            if (lineCache.TryGetValue(it, out lines)) return lines;
            lines = TextDraw.Lines(it.Text ?? "", Theme.F(9.0f), TextWidth, MaxExpandLines);
            lineCache[it] = lines;
            return lines;
        }

        /// <summary>折叠状态只需要知道“够不够 6 行”：量到 CollapsedLines+1 就停，长内容不必全量切行。</summary>
        int CollapsedLineCount(HistoryItem it)
        {
            return TextDraw.Count(it.Text ?? "", Theme.F(9.0f), TextWidth, Theme.Px(ExpLineH), CollapsedLines + 1);
        }

        bool HasMore(HistoryItem it)
        {
            return CollapsedLineCount(it) > CollapsedLines;
        }

        int ItemHeight(int idx)
        {
            HistoryItem it = items[idx];
            int shown = expanded.Contains(it) ? LinesFor(it).Count : Math.Min(CollapsedLineCount(it), CollapsedLines);
            if (shown < 1) shown = 1;
            // 行矩形上下各缩进 Px(2)，这里把这两段也计入行高，否则正文高度会比行数少 4px，
            // 单行内容会被 TextDraw.Draw 的“整行放不下”判断直接跳过，只剩时间和底栏。
            return Theme.Px(ExpHeadH) + shown * Theme.Px(ExpLineH) + Theme.Px(ExpFootH) + Theme.Px(2) * 2;
        }

        /// <summary>正文可用宽度：测量与绘制必须用同一个值，否则行高会算少、正文压到下一行外面。</summary>
        int TextWidth
        {
            get { return Math.Max(Theme.Px(60), ListRect.Width - Theme.Px(56)); }
        }

        Rectangle ToggleRect(Rectangle rr)
        {
            return new Rectangle(rr.Right - Theme.Px(80), rr.Bottom - Theme.Px(ExpFootH) + Theme.Px(2), Theme.Px(72), Theme.Px(20));
        }

        void LayoutAll()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            btnClose.SetBounds(w - Theme.Px(42), Theme.Px(12), Theme.Px(30), Theme.Px(28));
            btnSave.SetBounds(Theme.Px(24), h - Theme.Px(56), Theme.Px(122), Theme.Px(34));
            btnClear.SetBounds(Theme.Px(154), h - Theme.Px(56), Theme.Px(100), Theme.Px(34));
            btnDone.SetBounds(w - Theme.Px(112), h - Theme.Px(56), Theme.Px(88), Theme.Px(34));
            foot.SetBounds(Theme.Px(24), h - Theme.Px(94), Math.Max(Theme.Px(120), w - Theme.Px(48)), Theme.Px(22));
            Invalidate();
        }

        Rectangle ListRect
        {
            get
            {
                return new Rectangle(
                    Theme.Px(20), Theme.Px(56),
                    Math.Max(Theme.Px(120), ClientSize.Width - Theme.Px(40)),
                    Math.Max(Theme.Px(80), ClientSize.Height - Theme.Px(160)));
            }
        }

        int RowAt(Point p)
        {
            Rectangle lr = ListRect;
            if (!lr.Contains(p)) return -1;
            // 右侧滚动条区域只负责滚动：不能命中行，否则右键/双击滚动条会误删或误载入历史
            if (p.X >= lr.Right - Theme.Px(12) && ContentHeight > lr.Height) return -1;
            int yy = p.Y - lr.Top + scroll;
            for (int i = 0; i < rows.Count; i++)
            {
                if (yy >= rowTops[i] && yy < rowTops[i] + rowHeights[i]) return i;
            }
            return -1;
        }

        int ContentHeight
        {
            get
            {
                int last = rowTops.Length - 1;
                return last < 0 ? 0 : rowTops[last] + rowHeights[last];
            }
        }

        void ScrollBy(int dy)
        {
            int max = Math.Max(0, ContentHeight - ListRect.Height);
            int v = scroll + dy;
            if (v < 0) v = 0;
            if (v > max) v = max;
            if (v != scroll) { scroll = v; Invalidate(); }
        }

        void ClampScroll()
        {
            int max = Math.Max(0, ContentHeight - ListRect.Height);
            if (scroll < 0) scroll = 0;
            if (scroll > max) scroll = max;
        }

        /// <summary>键盘上下切换选中项后，把选中行滚进列表可视区，避免选中项跑到屏幕外。</summary>
        void EnsureSelectedVisible()
        {
            if (selected < 0 || selected >= items.Count) return;
            int ri = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (!rowsHead[i] && rows[i] == selected) { ri = i; break; }
            }
            if (ri < 0) return;
            int viewH = ListRect.Height;
            int top = rowTops[ri], bottom = top + rowHeights[ri];
            if (top < scroll) scroll = top;
            else if (bottom > scroll + viewH) scroll = bottom - viewH;
            int max = Math.Max(0, ContentHeight - viewH);
            if (scroll < 0) scroll = 0;
            if (scroll > max) scroll = max;
        }

        void SelectRow(int row)
        {
            if (row < 0 || row >= rows.Count || rowsHead[row]) return;
            selected = rows[row];
            Invalidate();
        }

        void LoadSelected()
        {
            if (selected < 0 || selected >= items.Count) return;
            Picked = items[selected].Text;
            DialogResult = DialogResult.OK;
            Close();
        }

        void DeleteSelected()
        {
            if (selected < 0 || selected >= items.Count) return;
            // 键盘 Delete 与右键删除保持一致：先弹确认，免得误按一下永久丢一条；
            // 确认框是模态的，期间可能又有历史入库，所以先记下要删的那条对象，回来按对象重新定位下标。
            HistoryItem hit = items[selected];
            if (!ConfirmForm.Ask(this, "删除这条历史", "确定删除选中的这条历史记录？删除后无法恢复。", "删除")) return;
            DeleteHistoryTarget(hit);
        }

        /// <summary>确认框返回后按对象删除，并尽量把高亮留在原来的选中条目上。</summary>
        void DeleteHistoryTarget(HistoryItem hit)
        {
            List<HistoryItem> src = JsonHistory.Items;
            int idx = hit == null ? -1 : src.IndexOf(hit);
            if (idx < 0) { Reload(); return; }
            HistoryItem keepSel = (selected >= 0 && selected < items.Count) ? items[selected] : null;
            if (!JsonHistory.Delete(idx))
            {
                Reload();
                foot.Text = !string.IsNullOrEmpty(JsonHistory.LastError)
                    ? JsonHistory.LastError
                    : "删除失败：历史记录未能写入磁盘。";
                return;
            }
            Changed = true;
            expanded.Remove(hit);
            lineCache.Remove(hit);
            // 右键删掉选中项前面的行时，选中项下标要跟着前移，不能继续沿用旧下标顺移到下一条。
            int keepPos = (keepSel != null && !object.ReferenceEquals(keepSel, hit)) ? src.IndexOf(keepSel) : -1;
            if (keepPos >= 0)
                selected = keepPos;
            else
                selected = Math.Min(idx, src.Count - 1);
            Reload();
        }

        void DoSaveCurrent()
        {
            if (currentText.Trim().Length == 0)
            {
                foot.Text = "左边还是空的，没有可保存的内容。";
                return;
            }
            // 自动记历史只收合法 JSON，手动“保存当前”也得同一把尺子：否则非法内容进了历史，
            // 以后从下拉里选回来只会得到一条报错，还白占一条记录。
            // 原文不合法但能通过过度转义归一化成合法 JSON 时，保存归一化后的文本；
            // 不能把左侧原文直接写进历史。
            string saveText = currentText;
            string jerr;
            if (JsonParse.Parse(currentText, out jerr) == null)
            {
                string fixedText, n2;
                if (!JsonText.TryNormalize(currentText, out fixedText, out n2)
                    || JsonParse.Parse(fixedText, out jerr) == null)
                {
                    foot.Text = "左边不是合法的 JSON，不能保存到历史：" + jerr;
                    return;
                }
                saveText = fixedText;
            }
            // JsonHistory.Add 单条上限是 400K 字符（比 JSON 页 2 MB 小）：先自己拦下并说清楚，
            // 不能像以前那样 Add 静默返回 false 却照样提示“已保存”
            if (saveText.Length > JsonHistory.MaxItemChars)
            {
                foot.Text = "内容超过 400 KB（JSON 历史单条上限），不能保存到历史，建议精简或分段处理。";
                return;
            }
            if (!JsonHistory.Add(saveText))
            {
                foot.Text = !string.IsNullOrEmpty(JsonHistory.LastError)
                    ? JsonHistory.LastError
                    : "没有保存到历史：内容为空或超过单条上限。";
                return;
            }
            Changed = true;
            selected = 0;
            Reload();
            foot.Text = "已保存到历史（现在共 " + items.Count + " 条）。";
        }

        void DoClear()
        {
            if (items.Count == 0) return;
            if (ConfirmForm.Ask(this, "清空 JSON 历史", "确定清空全部 " + items.Count + " 条历史记录？清空后无法恢复。", "清空"))
            {
                if (!JsonHistory.Clear())
                {
                    Reload();
                    foot.Text = !string.IsNullOrEmpty(JsonHistory.LastError)
                        ? JsonHistory.LastError
                        : "清空失败：历史记录未能写入磁盘。";
                    return;
                }
                Changed = true;
                selected = -1;
                Reload();
            }
        }

        void OnListMouseDown(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                if (!ListRect.Contains(e.X, e.Y)) return;
                int row = RowAt(e.Location);
                if (row >= 0 && !rowsHead[row])
                {
                    // 右键删除历史要有确认：误点一下就永久丢一条
                    // 先把要删的那条记下来：确认框是模态的，期间输入框的防抖定时器可能又存了一条历史，
                    // 只记行号的话确认回来就删到别人头上了。
                    int target = rows[row];
                    HistoryItem hit = (target >= 0 && target < items.Count) ? items[target] : null;
                    if (!ConfirmForm.Ask(this, "删除这条历史", "确定删除选中的这条历史记录？删除后无法恢复。", "删除")) return;
                    DeleteHistoryTarget(hit);
                }
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                // 双击展开/收起按钮时，第二下不应再按“双击条目载入”处理
                if (suppressDoubleClick)
                {
                    if (e.Clicks >= 2) return;
                    suppressDoubleClick = false;
                }
                Rectangle lr0 = ListRect;
                if (lr0.Contains(e.Location) && e.X >= lr0.Right - Theme.Px(12) && ContentHeight > lr0.Height)
                {
                    dragging = true;
                    Capture = true;
                    ScrollToY(e.Y);
                    return;
                }
                if (!ListRect.Contains(e.X, e.Y)) return;
                int row = RowAt(e.Location);
                if (row >= 0 && !rowsHead[row])
                {
                    Rectangle lr2 = ListRect;
                    int yy2 = e.Y - lr2.Top + scroll;
                    Rectangle rr2 = new Rectangle(lr2.X + Theme.Px(6), lr2.Y - scroll + rowTops[row] + Theme.Px(2),
                                                 Math.Max(Theme.Px(60), lr2.Width - Theme.Px(12)), rowHeights[row] - Theme.Px(4));
                    bool more = HasMore(items[rows[row]]);
                    if (more && ToggleRect(rr2).Contains(e.X, e.Y))
                    {
                        HistoryItem openItem = items[rows[row]];
                        if (expanded.Contains(openItem)) { expanded.Remove(openItem); lineCache.Remove(openItem); }
                        else expanded.Add(openItem);
                        suppressDoubleClick = true;
                        RebuildRows();
                        Focus();
                        return;
                    }
                }
                if (row >= 0) SelectRow(row);
                Focus();
            }
        }

        void ScrollToY(int y)
        {
            Rectangle lr = ListRect;
            int total = ContentHeight, view = lr.Height;
            int span = Math.Max(1, total - view);
            double ratio = (double)(y - lr.Top) / Math.Max(1, view);
            int v = (int)(ratio * span);
            if (v < 0) v = 0;
            if (v > span) v = span;
            if (v != scroll) { scroll = v; Invalidate(); }
        }

        void OnListMouseMove(object s, MouseEventArgs e)
        {
            if (dragging) { ScrollToY(e.Y); return; }
            int row = RowAt(e.Location);
            bool over = row >= 0 && !rowsHead[row];
            Cursor = over ? Cursors.Hand : Cursors.Default;
            int hov = over ? rows[row] : -1;
            if (hov != hoverRow)
            {
                int old = hoverRow;
                hoverRow = hov;
                InvalidateItemRow(old);
                InvalidateItemRow(hov);
            }
        }

        /// <summary>只重画这一条，别整块列表闪一下。</summary>
        void InvalidateItemRow(int item)
        {
            if (item < 0) return;
            Rectangle lr = ListRect;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rowsHead[i] || rows[i] != item) continue;
                Invalidate(new Rectangle(0, lr.Y + rowTops[i] - scroll - 2, ClientSize.Width, rowHeights[i] + 4));
                return;
            }
        }

        void OnListDoubleClick(object s, MouseEventArgs e)
        {
            if (suppressDoubleClick) { suppressDoubleClick = false; return; }
            int row = RowAt(e.Location);
            if (row < 0 || rowsHead[row]) return;
            selected = rows[row];
            LoadSelected();
        }

        void OnListKey(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; e.SuppressKeyPress = true; Close(); return; }
            // 底部按钮拿到焦点时（点过“保存当前输入”等，或 Tab 切过去），Enter/空格/Delete/方向键属于该按钮：
            // 窗体会先于子控件收到按键，不能把 Enter 当成载入选中历史而直接关闭弹层。
            if (ActiveControl != null) return;
            if (e.KeyCode == Keys.Enter)
            {
                if (selected < 0 && items.Count > 0) selected = 0;
                e.Handled = true; e.SuppressKeyPress = true;
                LoadSelected();
                return;
            }
            if (e.KeyCode == Keys.Delete)
            {
                e.Handled = true; e.SuppressKeyPress = true;
                DeleteSelected();
                return;
            }
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                if (items.Count == 0) return;
                int idx = selected < 0 ? 0 : selected + (e.KeyCode == Keys.Down ? 1 : -1);
                if (idx < 0) idx = 0;
                if (idx > items.Count - 1) idx = items.Count - 1;
                selected = idx;
                EnsureSelectedVisible();
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (ClientSize.Width <= Theme.Px(60) || ClientSize.Height <= Theme.Px(80))
            {
                Theme.DrawWindowFrame(g, ClientSize.Width, ClientSize.Height);
                return;
            }

            using (SolidBrush b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, ClientRectangle);

            Font fTitle = Theme.F(12f, FontStyle.Bold);
            Font fSmall = Theme.F(8.6f);
            Font fDay = Theme.F(8.8f, FontStyle.Bold);
            Font fTime = Theme.F(9.0f, FontStyle.Bold);

            using (SolidBrush tb = new SolidBrush(Theme.Text))
                g.DrawString("JSON 历史", fTitle, tb, Theme.Px(24), Theme.Px(16));

            Rectangle lr = ListRect;
            using (SolidBrush cb = new SolidBrush(Theme.Card)) g.FillRectangle(cb, lr);
            using (Pen bp = new Pen(Theme.BorderSoft)) g.DrawRectangle(bp, lr.X, lr.Y, lr.Width - 1, lr.Height - 1);

            if (items.Count == 0)
            {
                using (SolidBrush eb = new SolidBrush(Theme.Dim2))
                {
                    float ex = lr.X + Theme.Px(16), ey = lr.Y + Theme.Px(16);
                    g.DrawString("还没有历史。", fSmall, eb, ex, ey);
                    g.DrawString("点下面的「保存当前输入」，或格式化成功后会自动记一条。", fSmall, eb, ex, ey + Theme.Px(22));
                }
                Theme.DrawWindowFrame(g, ClientSize.Width, ClientSize.Height);
                return;
            }

            g.SetClip(lr, System.Drawing.Drawing2D.CombineMode.Intersect);
            int y = lr.Y - scroll;
            for (int i = 0; i < rows.Count; i++)
            {
                // 已经画到列表底部之外：后面的行全部不可见，别再算排版/量文字
                if (y > lr.Bottom + Theme.Px(4)) break;
                if (rowsHead[i])
                {
                    using (SolidBrush db = new SolidBrush(Theme.Dim2))
                        g.DrawString(rowsDay[i], fDay, db, lr.X + Theme.Px(12), y + Theme.Px(7));
                    y += Theme.Px(HeadH);
                    continue;
                }

                int idx = rows[i];
                int hh = rowHeights[i];
                bool sel = idx == selected;
                int inset = Theme.Px(2);
                Rectangle rr = new Rectangle(lr.X + Theme.Px(6), y + inset,
                                             Math.Max(Theme.Px(60), lr.Width - Theme.Px(12)), hh - inset * 2);

                if (sel)
                {
                    using (SolidBrush sb = new SolidBrush(Theme.Sel)) g.FillRectangle(sb, rr);
                }
                else if (idx == hoverRow)
                {
                    Theme.FillRound(g, rr, Theme.Px(8), Theme.Hover);
                }

                // 每行再夹一层裁剪：行高按字体度量算，遇到极端换行仍可能多出一两像素，
                // 不夹的话文字会压到上一行/下一行上（用户看到的就是「超出边框」）。
                g.SetClip(rr, System.Drawing.Drawing2D.CombineMode.Intersect);

                HistoryItem it = items[idx];
                Color main = sel ? Theme.OnSel : Theme.Text;
                Color sub = sel ? Theme.OnSel : Theme.Dim2;
                bool open = expanded.Contains(it);

                // 头部：序号 + 时间
                using (SolidBrush nb = new SolidBrush(sub))
                    g.DrawString((idx + 1).ToString(), fSmall, nb, rr.X + Theme.Px(8), rr.Y + Theme.Px(6));
                using (SolidBrush hb = new SolidBrush(main))
                    g.DrawString(it.Time.ToString("HH:mm:ss"), fTime, hb, rr.X + Theme.Px(34), rr.Y + Theme.Px(4));

                Font fBody = Theme.F(9.0f);
                int tx = rr.X + Theme.Px(34);
                int tw = TextWidth;
                int ty = rr.Y + Theme.Px(ExpHeadH);
                int lineH = Theme.Px(ExpLineH);
                // 折叠与展开必须使用同一字体、同一宽度、同一底部边界，否则点“展开”会重新换行/变高或变矮
                if (open)
                {
                    List<string> lines = LinesFor(it);
                    int shown = Math.Min(lines.Count, MaxExpandLines);
                    int bodyBottom = ty + shown * lineH;
                    // 展开后可能远超列表可视高度：只画落在可见区里的那几行，滚动时才不会卡
                    int viewTop = Math.Max(ty, lr.Top);
                    int viewBottom = Math.Min(bodyBottom, lr.Bottom);
                    if (viewBottom > viewTop)
                    {
                        int first = Math.Max(0, (viewTop - ty) / lineH);
                        int last = Math.Min(shown, (viewBottom - ty + lineH - 1) / lineH);
                        TextDraw.DrawRange(g, lines, fBody, tx, ty, tw, main, first, last, lineH);
                    }
                }
                else
                {
                    int shown = Math.Min(CollapsedLineCount(it), CollapsedLines);
                    if (shown < 1) shown = 1;
                    TextDraw.Draw(g, it.Text, fBody, new Rectangle(tx, ty, tw, shown * lineH),
                                  sub, CollapsedLines, lineH);
                }

                // 底部一条：右侧「大小 · 行数」+「展开/收起」，和超级剪切板同一水平线
                Rectangle tr = ToggleRect(rr);
                int bytes = string.IsNullOrEmpty(it.Text) ? 0 : Encoding.UTF8.GetByteCount(it.Text);
                int linesCount = TextLines(it.Text);
                bool more = HasMore(it);
                string meta = JsonHistory.SizeText(bytes) + " · " + linesCount + " 行";
                Rectangle fr = new Rectangle(rr.X, rr.Bottom - Theme.Px(ExpFootH), rr.Width, Theme.Px(ExpFootH));
                // 三样东西（大小·行数 / 图标 / 文字）都按同一条水平中线摆，
                // 之前 meta 用 fr 居中、图标用 tr 居中、文字又用 GDI 量出来的高度居中还减了 1px，
                // 三套基准叠在一起，看起来就是「没对齐」。
                float cy = fr.Y + fr.Height / 2f;
                using (SolidBrush sb2 = new SolidBrush(sel ? Theme.OnSel : Theme.Dim2))
                {
                    SizeF msz = g.MeasureString(meta, fSmall);
                    float mx = more ? tr.X - msz.Width - Theme.Px(10) : fr.Right - msz.Width - Theme.Px(10);
                    g.DrawString(meta, fSmall, sb2, mx, cy - msz.Height / 2f);
                }
                if (more)
                {
                    using (SolidBrush tb2 = new SolidBrush(sel ? Theme.OnSel : Theme.Accent))
                    {
                        int isz = Theme.Px(16);
                        Font tf = ClipRowDraw.ToggleFont();
                        string label = open ? "收起" : "展开";
                        SizeF tsz = g.MeasureString(label, tf);
                        int cx = tr.X + Theme.Px(3);
                        Icons.Draw(g, open ? "collapse-v" : "expand-v",
                            new Rectangle(cx, (int)Math.Round(cy - isz / 2f), isz, isz), tb2.Color, 0.78f, 0);
                        // 用 DrawString 而不是 TextRenderer：后者是 GDI，不认 Graphics.SetClip，
                        // 列表滚动时会把「展开」画到列表外面的标题栏上去。
                        using (SolidBrush tg = new SolidBrush(tb2.Color))
                            g.DrawString(label, tf, tg,
                                new RectangleF(cx + isz + Theme.Px(3), cy - tsz.Height / 2f, tsz.Width + Theme.Px(6), tsz.Height + Theme.Px(2)));
                    }
                }
                g.SetClip(lr, System.Drawing.Drawing2D.CombineMode.Replace);
                y += hh;
            }
            g.ResetClip();

            int total = ContentHeight, view = lr.Height;
            if (total > view)
            {
                int barH = Math.Max(Theme.Px(24), view * view / total);
                int barY = lr.Y + (view - barH) * scroll / Math.Max(1, total - view);
                using (SolidBrush bb = new SolidBrush(Theme.Border))
                    g.FillRectangle(bb, lr.Right - Theme.Px(7), barY, Theme.Px(3), barH);
            }
            Theme.DrawWindowFrame(g, ClientSize.Width, ClientSize.Height);
        }

        /// <summary>数逻辑行，不分配数组（超长文本每帧 Split 会生成上万个字符串）。</summary>
        static int TextLines(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 1;
            for (int i = 0; i < s.Length; i++) if (s[i] == '\n') n++;
            return n;
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x0084;
            const int WM_NCLBUTTONDBLCLK = 0x00A3;
            // 无边框窗把顶部当标题栏，双击会被系统当成「最大化」铺满屏幕且无法还原
            if (m.Msg == WM_NCLBUTTONDBLCLK) { m.Result = IntPtr.Zero; return; }
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                Point p = PointToClient(new Point(m.LParam.ToInt32()));
                if (p.Y <= Theme.Px(50) && p.X < Width - Theme.Px(60)) m.Result = (IntPtr)2;
                return;
            }
            base.WndProc(ref m);
        }
    }
}

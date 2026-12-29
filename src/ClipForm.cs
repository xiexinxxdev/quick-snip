using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>剪贴板历史面板：搜索 + 分类 + 列表，回车粘贴到刚才的窗口。</summary>
    public class ClipForm : Form
    {
        public ClipItem Picked;
        public bool CloseWithPaste;
        public event EventHandler Changed;

        InputBox search;
        readonly List<ClipItem> rows = new List<ClipItem>();
        bool rowsDirty = true;   // 行高测量很贵，只在数据/展开状态变化时重建
        int sel;
        int hoverRow = -1;
        int scroll;
        bool draggingScroll;
        bool suppressDoubleClick;   // 双击展开/收起按钮的第二下不再按“双击条目粘贴”处理
        int kindFilter = -1;      // -1 全部 / 0 文本 / 1 图片 / 2 文件
        bool onlyPinned;
        // 筛选行右侧那句“右键有更多操作”的位置，运行时按可用宽度算
        int tipX, tipY, tipW, tipH;
        RButton tabAll, tabText, tabImg, tabFile, tabPin;
        RButton btnClear, btnClose, btnCopy, btnPin;
        bool pinned;
        Label lblEmpty;
        ToolTip tips = new ToolTip();
        readonly Dictionary<string, Image> thumbs = new Dictionary<string, Image>();

        readonly HashSet<ClipItem> expanded = new HashSet<ClipItem>();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (thumbs != null)
                {
                    foreach (Image img in thumbs.Values) { if (img != null) { try { img.Dispose(); } catch { } } }
                    thumbs.Clear();
                }
                if (tips != null) { try { tips.Dispose(); } catch { } tips = null; }
            }
            base.Dispose(disposing);
        }
        int[] rowTop = new int[0];
        int[] rowHgt = new int[0];

        public ClipForm()
        {
            Text = "超级剪切板";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Card;
            ClientSize = new Size(Theme.Px(640), Theme.Px(520));
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            search = new InputBox(false);
            search.Placeholder = "搜索剪贴板历史…";
            search.Box.HintWhenFocused = true;
            search.SetBounds(Theme.Px(16), Theme.Px(14), ClientSize.Width - Theme.Px(32), Theme.Px(38));
            search.Box.TextChanged += delegate { ReloadList(true); };
            search.Box.KeyDown += SearchKeyDown;
            // Enter / Esc 会被 HintBox 吞掉（只发 SpecialKey），这里补上
            search.Box.SpecialKey += delegate (Keys k)
            {
                if (k == Keys.Enter) Accept(false);
                else if (k == Keys.Escape) Close();
            };
            Controls.Add(search);

            tabAll = MakeTab("全部", "all", delegate { SetKind(-1); });
            tabText = MakeTab("文本", "text-t", delegate { SetKind(0); });
            tabImg = MakeTab("图片", "images", delegate { SetKind(1); });
            tabFile = MakeTab("文件", "file", delegate { SetKind(2); });
            tabPin = MakeTab("收藏", "favorite", delegate { onlyPinned = !onlyPinned; if (onlyPinned) kindFilter = -1; ReloadList(true); });

            btnCopy = new RButton();
            btnCopy.Text = "";
            btnCopy.Icon = "copy";
            btnCopy.IconScale = 0.5f;
            btnCopy.Kind = BtnKind.Ghost;
            btnCopy.Borderless = true;
            btnCopy.OnCard = true;
            btnCopy.TabStop = false;
            btnCopy.Click += delegate { if (rows.Count > 0 && sel >= 0 && sel < rows.Count) CopyToClipboard(rows[sel]); };
            Controls.Add(btnCopy);
            tips.SetToolTip(btnCopy, "复制到剪贴板");

            // 清空小叉由输入框自己画（ShowClear）：子控件按钮在焦点态下会露出一块底色
            search.ShowClear = true;
            search.ClearClick += delegate { search.Box.Text = ""; ReloadList(true); search.FocusBox(); };
            search.Box.TextChanged += delegate { search.Invalidate(); };

            btnClear = new RButton();
            btnClear.Text = "";
            btnClear.Icon = "trash";
            btnClear.IconScale = 0.5f;
            btnClear.Kind = BtnKind.Ghost;
            btnClear.Borderless = true;
            btnClear.OnCard = true;
            btnClear.TabStop = false;
            btnClear.Click += delegate { ClearAll(); };
            Controls.Add(btnClear);
            tips.SetToolTip(btnClear, "清空历史");

            // 固定窗口：置顶，且选完不自动关；再点一次取消（只本次运行有效）。
            btnPin = new RButton();
            btnPin.Text = "";
            btnPin.Icon = "push-pin-simple";
            btnPin.IconScale = 0.5f;
            btnPin.Kind = BtnKind.Ghost;
            btnPin.Borderless = true;
            btnPin.OnCard = true;
            btnPin.TabStop = false;
            btnPin.Click += delegate { SetPinned(!pinned); };
            Controls.Add(btnPin);
            tips.SetToolTip(btnPin, "固定窗口（置顶）");

            btnClose = new RButton();
            btnClose.Text = "";
            btnClose.Icon = "Clear";
            btnClose.IconScale = 0.5f;
            btnClose.Kind = BtnKind.Ghost;
            btnClose.Borderless = true;
            btnClose.OnCard = true;
            btnClose.TabStop = false;
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);
            tips.SetToolTip(btnClose, "关闭");

            lblEmpty = new Label();
            lblEmpty.AutoSize = false;
            lblEmpty.BackColor = Color.Transparent;
            lblEmpty.ForeColor = Theme.Dim2;
            lblEmpty.Font = Theme.F(9.5f);
            lblEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblEmpty.Text = "还没有记录，复制点什么试试";
            Controls.Add(lblEmpty);

            Load += delegate { Theme.ApplyWindowRegion(this); LayoutAll(); ReloadList(true); };
            Resize += delegate { LayoutAll(); };
            Deactivate += delegate { /* 用键盘关，不自动隐藏，避免误触 */ };
            KeyDown += FormKeyDown;
        }

        RButton MakeTab(string text, string icon, EventHandler onClick)
        {
            RButton b = new RButton();
            b.Text = text;
            b.Icon = icon;
            b.IconLeftOfText = true;
            b.IconScale = 0.42f; b.IconGap = 4;
            b.Kind = BtnKind.Subtle;
            b.Borderless = false;
            b.Radius = Theme.Px(9);     // 和主面板的「全部/文本/…」保持同样的圆角
            // 按钮挂在 Form 上，SyncBackColor 会按 Theme.Bg 铺底，在白色卡片上就是一块直角灰底。
            // 标记 OnCard 让它跟卡片同色，圆角外才不会有方角。
            b.OnCard = true;
            b.Font = Theme.F(9.2f);
            b.TabStop = false;
            b.Click += onClick;
            Controls.Add(b);
            tips.SetToolTip(b, text);
            return b;
        }

        void LayoutAll()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w < 50 || h < 50) return;
            search.SetBounds(Theme.Px(16), Theme.Px(44), w - Theme.Px(32), Theme.Px(38));

            // 清空小叉交给 InputBox 自己画（ShowClear），不再用子控件按钮

            int by = Theme.Px(92), bh = Theme.Px(28), gap = Theme.Px(6);
            int x = Theme.Px(16);
            RButton[] tabs = new RButton[] { tabAll, tabText, tabImg, tabFile, tabPin };
            string[] names = new string[] { "全部", "文本", "图片", "文件", "收藏" };
            for (int i = 0; i < tabs.Length; i++)
            {
                int tw = TextRenderer.MeasureText(names[i], tabs[i].Font).Width + Theme.Px(22);
                tabs[i].SetBounds(x, by, tw, bh);
                x += tw + gap;
            }

            btnPin.SetBounds(w - Theme.Px(64), Theme.Px(10), Theme.Px(26), Theme.Px(26));
            btnClose.SetBounds(w - Theme.Px(34), Theme.Px(10), Theme.Px(26), Theme.Px(26));
            btnClear.SetBounds(w - Theme.Px(36), by - Theme.Px(1), Theme.Px(30), Theme.Px(30));
            btnCopy.SetBounds(w - Theme.Px(72), by - Theme.Px(1), Theme.Px(30), Theme.Px(30));

            // 提示跟在“收藏”后面，宽度不够时自动省略，不挤占右侧两个图标按钮
            tipX = x + Theme.Px(10);
            tipY = by;
            tipH = bh;
            tipW = btnCopy.Left - Theme.Px(8) - tipX;

            lblEmpty.SetBounds(Theme.Px(16), ListTop() + Theme.Px(10), w - Theme.Px(32), Theme.Px(40));
        }

        int ListTop() { return Theme.Px(126); }
        int ListBottom() { return ClientSize.Height - Theme.Px(44); }
        int ListHeight() { return Math.Max(Theme.Px(40), ListBottom() - ListTop()); }
        Rectangle ListBounds() { return new Rectangle(Theme.Px(10), ListTop(), ClientSize.Width - Theme.Px(20), ListHeight()); }

        bool HasMore(ClipItem it) { return ClipRowDraw.HasMore(it, RowWidth()); }

        void BuildRows()
        {
            rowsDirty = false;
            rowHgt = new int[rows.Count];
            rowTop = new int[rows.Count];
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

        Rectangle RowRect(Rectangle list, int i)
        {
            int y = list.Y + rowTop[i] - scroll;
            return new Rectangle(list.X + Theme.Px(6), y + Theme.Px(3), list.Width - Theme.Px(12), rowHgt[i] - Theme.Px(6));
        }

        int MaxScroll() { return Math.Max(0, TotalHeight() - ListHeight()); }

        Rectangle ScrollTrack()
        {
            Rectangle list = ListBounds();
            return new Rectangle(list.Right - Theme.Px(9), list.Y + Theme.Px(6),
                                 Theme.Px(5), Math.Max(1, list.Height - Theme.Px(12)));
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

        void SetKind(int k)
        {
            kindFilter = k;
            onlyPinned = false;
            ReloadList(true);
        }

        public void Reload() { ReloadList(false); }

        static bool SameClip(ClipItem a, ClipItem b)
        {
            return a != null && b != null && a.Hash == b.Hash && a.Time == b.Time;
        }

        static bool SameItemContent(ClipItem a, ClipItem b)
        {
            if (a == null || b == null || a.Kind != b.Kind) return false;
            if (!string.IsNullOrEmpty(a.Hash) && !string.IsNullOrEmpty(b.Hash)) return a.Hash == b.Hash;
            if (a.Kind == ClipItem.KindImage) return string.Equals(a.Image ?? "", b.Image ?? "", StringComparison.Ordinal);
            return string.Equals(a.Text ?? "", b.Text ?? "", StringComparison.Ordinal);
        }

        void ReloadList(bool resetView)
        {
            ClipItem keep = resetView ? null : ((sel >= 0 && sel < rows.Count) ? rows[sel] : null);
            ClipStore.Load();
            PruneThumbs();
            PruneExpanded();
            string q = search.Box.Text;
            rows.Clear();
            rows.AddRange(ClipStore.Filter(q, kindFilter, onlyPinned));
            rowsDirty = true;
            int at = -1;
            if (keep != null)
            {
                for (int i = 0; i < rows.Count; i++)
                    if (SameClip(rows[i], keep)) { at = i; break; }
                // 复制/置顶会刷新 Time，精确匹配不到时按内容找回原记录，避免沿用旧下标选中别的行
                if (at < 0)
                {
                    for (int i = 0; i < rows.Count; i++)
                        if (SameItemContent(rows[i], keep)) { at = i; break; }
                }
            }
            // 旧选中项已删除/过期时回到第一条，不沿用旧下标误选别的记录
            sel = at >= 0 ? at : 0;
            if (sel >= rows.Count) sel = rows.Count - 1;
            if (sel < 0) sel = 0;
            if (resetView || rows.Count == 0 || at < 0) scroll = 0;
            BuildRows();
            ClampScroll();
            if (at >= 0) EnsureRowVisible(at);

            StyleTab(tabAll, kindFilter == -1 && !onlyPinned);
            StyleTab(tabText, kindFilter == 0 && !onlyPinned);
            StyleTab(tabImg, kindFilter == 1 && !onlyPinned);
            StyleTab(tabFile, kindFilter == 2 && !onlyPinned);
            StyleTab(tabPin, onlyPinned);

            lblEmpty.Visible = rows.Count == 0;
            lblEmpty.Text = q.Trim().Length > 0 ? "没有匹配的记录" : (onlyPinned ? "还没有收藏（最多 " + ClipStore.MaxPinned + " 条）" : "还没有记录，复制点什么试试");
            Invalidate();
        }

        void EnsureRowVisible(int idx)
        {
            if (idx < 0 || idx >= rowTop.Length) return;
            int top = rowTop[idx], bottom = top + rowHgt[idx];
            int viewH = ListHeight();
            if (top < scroll) scroll = top;
            else if (bottom > scroll + viewH) scroll = bottom - viewH;
            ClampScroll();
        }

        ClipItem CurrentSelected()
        {
            return (sel >= 0 && sel < rows.Count) ? rows[sel] : null;
        }

        ClipItem ResolveItem(ClipItem hint)
        {
            if (hint == null) return null;
            for (int i = 0; i < ClipStore.Items.Count; i++)
                if (SameClip(ClipStore.Items[i], hint)) return ClipStore.Items[i];
            // 重复复制同一内容会创建新实例并刷新 Time（旧实例随即被移出库）；
            // 固定窗口打开着右键菜单或沿用旧行时，按内容把旧实例重新对应到库里的当前实例。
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

        /// <summary>记录被清空/删除后，释放已不在剪贴板库里的缩略图，避免窗口开着时缓存一直涨。</summary>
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

        /// <summary>选中的筛选用实心 Pill，其余用 Ghost（细边框圆角），和主面板一致。</summary>
        static void StyleTab(RButton b, bool on)
        {
            b.Kind = on ? BtnKind.Pill : BtnKind.Ghost;
            b.Borderless = false;
            b.Invalidate();
        }

        void ClampScroll()
        {
            int max = MaxScroll();
            if (scroll > max) scroll = max;
            if (scroll < 0) scroll = 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle full = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
            Theme.FillRound(g, full, Theme.WindowRadius, Theme.Card);
            Theme.DrawWindowFrame(g, ClientSize.Width, ClientSize.Height);

            // 标题
            using (SolidBrush b = new SolidBrush(Theme.Text))
                g.DrawString("超级剪切板", Theme.F(11f, FontStyle.Bold), b, Theme.Px(18), Theme.Px(12));

            if (tipW > Theme.Px(96))
                TextRenderer.DrawText(g, "* 列表内鼠标右键查看更多操作", Theme.F(10.2f),
                    new Rectangle(tipX, tipY, tipW, tipH), Theme.Dim2,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            // 列表底
            Rectangle list = ListBounds();
            Theme.FillRound(g, list, Theme.Px(10), Theme.Field);

            if (rowsDirty) BuildRows();
            ClipRowDraw.WithClip(g, list, Theme.Field, delegate(Graphics bg)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    int y = ListTop() + rowTop[i] - scroll;
                    if (y > list.Bottom) break;
                    if (y + rowHgt[i] < list.Top) continue;
                    Rectangle rr = RowRect(list, i);
                    rr.Offset(-list.X, -list.Y);
                    DrawRow(bg, rows[i], rr, i == sel, i == hoverRow, i);
                }
            }, Theme.Px(10));

            // 滚动条
            if (MaxScroll() > 0)
            {
                Rectangle tr = ScrollTrack();
                Theme.FillRound(g, tr, tr.Width / 2, Theme.Hover);
                int th = Math.Max(Theme.Px(24), tr.Height * ListHeight() / Math.Max(1, TotalHeight()));
                int ty = tr.Y + (tr.Height - th) * scroll / Math.Max(1, MaxScroll());
                Theme.FillRound(g, new Rectangle(tr.X, ty, tr.Width, th), tr.Width / 2, Theme.Dim);
            }

            // 底部提示
            string tip = rows.Count == 0 ? "" : "↑↓ 选择   Enter 粘贴   Ctrl+D 收藏   Ctrl+Del 删除   Esc 关闭";
            if (tip.Length > 0)
                TextRenderer.DrawText(g, tip, Theme.F(8.6f), new Point(Theme.Px(16), ClientSize.Height - Theme.Px(30)), Theme.Dim2);
        }

        int RowWidth()
        {
            return Math.Max(Theme.Px(200), ClientSize.Width - Theme.Px(32));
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

        void SearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) { MoveSel(e.KeyCode == Keys.Down ? 1 : -1); e.SuppressKeyPress = true; }

            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Delete) { DeleteSel(); e.SuppressKeyPress = true; }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.D) { PinSel(); e.SuppressKeyPress = true; }
        }

        void FormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Close(); return; }
            // Ctrl+F 和主界面的剪贴板页一致：随时把焦点拉回搜索框并全选，方便直接改写关键词。
            if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.F)
            {
                FocusSearch();
                try { search.Box.SelectAll(); } catch { }
                e.Handled = true; e.SuppressKeyPress = true; return;
            }
            bool inSearch = search != null && search.ContainsFocus;
            // 搜索框有焦点时：↑↓、Enter、Ctrl+D、Ctrl+Del 由 SearchKeyDown / SpecialKey 处理；
            // 点过列表行或窗体空白后焦点到了窗体本身，这里补上同一套快捷键，避免按键没反应。
            if (!inSearch)
            {
                if (e.KeyCode == Keys.Down) { MoveSel(1); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.Up) { MoveSel(-1); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.Enter) { Accept(false); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Delete) { DeleteSel(); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.D) { PinSel(); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.Home) { ScrollToEdge(false); e.Handled = true; e.SuppressKeyPress = true; return; }
                if (e.KeyCode == Keys.End) { ScrollToEdge(true); e.Handled = true; e.SuppressKeyPress = true; return; }
            }
            if (e.KeyCode == Keys.PageDown) { ScrollPage(1); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageUp) { ScrollPage(-1); e.Handled = true; e.SuppressKeyPress = true; }
        }

        void MoveSel(int d)
        {
            if (rows.Count == 0) return;
            sel += d;
            if (sel < 0) sel = 0;
            if (sel >= rows.Count) sel = rows.Count - 1;
            if (rowsDirty) BuildRows();
            if (sel < rowTop.Length)
            {
                int top = rowTop[sel], bottom = top + rowHgt[sel];
                if (top < scroll) scroll = top;
                else if (bottom > scroll + ListHeight()) scroll = bottom - ListHeight();
            }
            ClampScroll();
            Invalidate();
        }

        void SetPinned(bool on)
        {
            pinned = on;
            TopMost = on;
            btnPin.IconColorOverride = on ? Theme.Accent : Color.Empty;   // 图标本身变色，肉眼能看出固定状态
            btnPin.Invalidate();
        }

        void Accept(bool forcePaste = false)
        {
            AcceptItem(CurrentSelected(), forcePaste);
        }

        void AcceptItem(ClipItem it, bool forcePaste)
        {
            if (it == null) return;
            ClipItem fresh = ResolveItem(it);
            if (fresh == null) { ReloadList(false); return; }
            if (!CopyToClipboard(fresh)) return;
            Picked = fresh;
            // 固定窗口时不自动收，方便连续复制/粘贴；只有明确“粘贴”或非固定时才关闭并粘贴
            CloseWithPaste = forcePaste || !pinned;
            if (!pinned || forcePaste) Close();
        }

        void DeleteSel()
        {
            DeleteItem(CurrentSelected());
        }

        void DeleteItem(ClipItem it)
        {
            int idx = IndexInStore(it);
            if (idx < 0) { ReloadList(false); return; }
            if (!ClipStore.Delete(idx) && !string.IsNullOrEmpty(ClipStore.LastError))
                ConfirmForm.Tell(this, "快贴", ClipStore.LastError);
            ReloadList(false);
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        void PinSel()
        {
            PinItem(CurrentSelected());
        }

        void PinItem(ClipItem it)
        {
            int idx = IndexInStore(it);
            if (idx < 0) { ReloadList(false); return; }
            string why = ClipStore.PinRefusal(idx);
            if (why != null) ConfirmForm.Tell(this, "不能收藏", why);
            else if (!ClipStore.TogglePin(idx) && !string.IsNullOrEmpty(ClipStore.LastError))
                ConfirmForm.Tell(this, "快贴", ClipStore.LastError);
            ReloadList(false);
        }

        void ClearAll()
        {
            if (ClipStore.UnpinnedCount() == 0)
            {
                if (ClipStore.Items.Count > 0) ConfirmForm.Tell(this, "快贴", "当前没有可清空的未收藏记录，收藏的会保留。");
                return;
            }
            if (!ConfirmForm.Ask(this, "清空剪贴板历史", "只清空未收藏的记录，收藏的会保留。确定继续？", "清空")) return;
            if (!ClipStore.Clear(true) && !string.IsNullOrEmpty(ClipStore.LastError))
                ConfirmForm.Tell(this, "快贴", ClipStore.LastError);
            ReloadList(false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (draggingScroll) { ScrollToY(e.Y); return; }
            int idx = -1;
            Rectangle list = ListBounds();
            bool onScroll = MaxScroll() > 0 && e.X >= list.Right - Theme.Px(16);
            if (list.Contains(e.Location) && !onScroll)
            {
                if (rowsDirty) BuildRows();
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
            if (e.Button == MouseButtons.Left && suppressDoubleClick)
            {
                if (e.Clicks >= 2) return;
                suppressDoubleClick = false;
            }
            Rectangle list = ListBounds();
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
            if (e.Button == MouseButtons.Left && HasMore(rows[idx]))
            {
                if (ExpandRect(RowRect(list, idx)).Contains(e.Location))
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
            }

            if (e.Button == MouseButtons.Right)
            {
                sel = idx;
                Invalidate();
                ShowRowMenu(rows[idx]);
                return;
            }
            sel = idx; Invalidate();
            if (e.Clicks >= 2) Accept(false);
        }

        void ShowRowMenu(ClipItem it)
        {
            ThemedMenu m = new ThemedMenu();
            m.AddItem("粘贴到刚才的窗口", delegate { AcceptItem(it, true); });
            m.AddItem("复制到剪贴板", delegate { ClipItem fresh = ResolveItem(it); if (fresh != null) CopyToClipboard(fresh); else ReloadList(false); });
            m.AddSep();
            m.AddItem(it.Pinned ? "取消收藏" : "收藏", delegate { PinItem(it); });
            m.AddItem("删除这一条", delegate { DeleteItem(it); });
            m.AddSep();
            m.AddItem("清空历史", delegate { ClearAll(); });
            m.Closed += delegate { try { if (!IsDisposed && IsHandleCreated) BeginInvoke((MethodInvoker)delegate { if (!m.IsDisposed) m.Dispose(); }); } catch { } };
            m.Show(Cursor.Position);
        }

        bool CopyToClipboard(ClipItem it)
        {
            if (it == null) return false;
            DateTime prevWatch = DateTime.MinValue;
            bool watchSuppressed = false;
            try
            {
                if (it.Kind == ClipItem.KindFiles)
                {
                    System.Collections.Specialized.StringCollection col = new System.Collections.Specialized.StringCollection();
                    foreach (string p in (it.Text ?? "").Split('\n')) if (p.Trim().Length > 0) col.Add(p.Trim());
                    if (col.Count == 0)
                    {
                        ConfirmForm.Tell(this, "快贴", "这条文件记录里没有有效路径，无法复制。");
                        return false;
                    }
                    if (App.Instance != null) { prevWatch = App.Instance.SuppressClipboardWatch(); watchSuppressed = true; }
                    Clipboard.SetFileDropList(col);
                    watchSuppressed = false;
                }
                else if (it.Kind == ClipItem.KindImage)
                {
                    string p = System.IO.Path.Combine(ClipStore.ImageDir(), it.Image ?? "");
                    if (!File.Exists(p))
                    {
                        ConfirmForm.Tell(this, "快贴", "这条图片的原始文件已经不在了（可能被清理过），无法复制。");
                        return false;
                    }
                    if (App.Instance != null) { prevWatch = App.Instance.SuppressClipboardWatch(); watchSuppressed = true; }
                    using (Image img = Image.FromFile(p)) Clipboard.SetImage(img);
                    watchSuppressed = false;
                }
                else
                {
                    if (App.Instance != null) { prevWatch = App.Instance.SuppressClipboardWatch(); watchSuppressed = true; }
                    ClipboardText.Set(it.Text ?? "");
                    watchSuppressed = false;
                }
                if (App.Instance != null) App.Instance.CancelPendingClipboardRestore();
                bool touched = ClipStore.Touch(it);
                if (Achievements.I != null) Achievements.I.Bump("clip", it.Text);
                if (touched) ReloadList(false);
                if (Changed != null) Changed(this, EventArgs.Empty);
                return true;
            }
            catch (Exception ex)
            {
                if (watchSuppressed && App.Instance != null) App.Instance.RestoreClipboardWatchSuppression(prevWatch);
                Log.W("clip copy fail: " + ex.Message);
                ConfirmForm.Tell(this, "快贴", "复制失败：" + ex.Message);
                return false;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            scroll -= e.Delta * Theme.Px(30) * 2 / 120;
            ClampScroll();
            Invalidate();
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

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084)   // WM_NCHITTEST：顶部 44px 交给系统拖动
            {
                base.WndProc(ref m);
                if ((int)m.Result == 1)
                {
                    Point p = PointToClient(new Point((short)(m.LParam.ToInt32() & 0xFFFF), (short)((m.LParam.ToInt32() >> 16) & 0xFFFF)));
                    if (p.Y <= Theme.Px(44)) m.Result = (IntPtr)2;
                }
                return;
            }
            base.WndProc(ref m);
        }

        public void FocusSearch()
        {
            try { search.FocusBox(); } catch { }
        }
    }
}

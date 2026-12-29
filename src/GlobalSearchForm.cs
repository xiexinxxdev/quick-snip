using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>全局搜索的一条结果。Kind：0=文本片段，1=网址，2=剪贴板收藏文本。</summary>
    public class GlobalSearchHit
    {
        public int Kind;
        public string Id;
        public string Title;
        public string Subtitle;
        public string Url;
        public string Content;
        public int Score;
        public string KindLabel
        {
            get { return Kind == 0 ? "片段" : (Kind == 1 ? "网址" : "收藏"); }
        }
    }

    /// <summary>
    /// 跨模块只读搜索：文本快贴片段、网址快贴、剪贴板里收藏的文本。
    /// 不读取图片/文件类剪贴板项，不修改任何数据；只负责按关键词和评分返回前 N 条。
    /// </summary>
    public static class GlobalSearchService
    {
        public static List<GlobalSearchHit> Search(Store store, string query, int max)
        {
            int total;
            return Search(store, query, max, out total);
        }

        public static List<GlobalSearchHit> Search(Store store, string query, int max, out int total)
        {
            total = 0;
            List<GlobalSearchHit> list = new List<GlobalSearchHit>();
            if (max <= 0) return list;
            string[] terms = Store.SplitSearchTerms(query);
            if (terms.Length == 0) return list;

            if (store != null && store.Snippets != null)
            {
                for (int i = 0; i < store.Snippets.Count; i++)
                {
                    Snippet s = store.Snippets[i];
                    // 停用的片段和文本快贴页自己的筛选规则一致，不进入搜索、也不会被定位到
                    if (s == null || !s.Enabled) continue;
                    if (!Store.ContainsAllTerms(terms, s.Title, s.Keywords, s.Content)) continue;
                    int score = 0;
                    for (int t = 0; t < terms.Length; t++)
                    {
                        string term = terms[t];
                        if (EqualsText(s.Title, term)) score += 100;
                        else if (ContainsText(s.Title, term)) score += 60;
                        // Keywords 是逗号分隔的多个关键字，要和单个关键字逐个比较；
                        // 直接拿整串和 term 比，只有在片段恰好只有一个关键字时才会命中“完全等于”。
                        string[] kw = s.KeyList();
                        bool kwExact = false, kwContains = false;
                        for (int k = 0; k < kw.Length; k++)
                        {
                            if (EqualsText(kw[k], term)) { kwExact = true; break; }
                            if (ContainsText(kw[k], term)) kwContains = true;
                        }
                        if (kwExact) score += 70;
                        else if (kwContains) score += 40;
                        if (ContainsText(s.Content, term)) score += 20;
                    }
                    GlobalSearchHit h = new GlobalSearchHit();
                    h.Kind = 0;
                    h.Id = s.Id;
                    h.Title = Blank(s.Title) ? "（未命名片段）" : s.Title;
                    h.Subtitle = OneLine(s.Content, 120);
                    if (h.Subtitle.Length == 0) h.Subtitle = Blank(s.Keywords) ? "文本片段" : s.Keywords;
                    h.Score = score;
                    list.Add(h);
                }
            }

            SitesStore sites = SitesStore.I;
            if (sites != null && sites.Sites != null)
            {
                for (int i = 0; i < sites.Sites.Count; i++)
                {
                    SiteItem s = sites.Sites[i];
                    if (s == null || Blank(s.Url)) continue;
                    string title = s.Title ?? "";
                    string desc = s.Description ?? "";
                    if (!ContainsAllFields(terms, title, s.Url, desc)) continue;
                    int score = 0;
                    for (int t = 0; t < terms.Length; t++)
                    {
                        string term = terms[t];
                        if (EqualsText(title, term)) score += 90;
                        else if (ContainsText(title, term)) score += 50;
                        if (ContainsText(s.Url, term)) score += 30;
                        if (ContainsText(desc, term)) score += 12;
                    }
                    GlobalSearchHit h = new GlobalSearchHit();
                    h.Kind = 1;
                    h.Id = s.Id;
                    h.Title = Blank(title) ? s.Url : title;
                    h.Subtitle = OneLine(s.Url, 120);
                    h.Url = s.Url;
                    h.Score = score;
                    list.Add(h);
                }
            }

            List<ClipItem> clips = ClipStore.Items;
            if (clips != null)
            {
                for (int i = 0; i < clips.Count; i++)
                {
                    ClipItem c = clips[i];
                    if (c == null || !c.Pinned || c.Kind != ClipItem.KindText || Blank(c.Text)) continue;
                    if (!ContainsAllTerms(c.Text, terms)) continue;
                    int score = 2;
                    for (int t = 0; t < terms.Length; t++)
                        if (ContainsText(c.Text, terms[t])) score += 8;
                    GlobalSearchHit h = new GlobalSearchHit();
                    h.Kind = 2;
                    h.Id = c.Hash;
                    h.Title = OneLine(c.Text, 56);
                    h.Subtitle = OneLine(c.Text, 120);
                    h.Content = c.Text;
                    h.Score = score;
                    list.Add(h);
                }
            }

            list.Sort(delegate(GlobalSearchHit a, GlobalSearchHit b)
            {
                int c = b.Score.CompareTo(a.Score);
                if (c != 0) return c;
                c = a.Kind.CompareTo(b.Kind);
                if (c != 0) return c;
                return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            });
            total = list.Count;
            if (list.Count > max) list = list.GetRange(0, max);
            return list;
        }

        static bool ContainsAllTerms(string text, string[] terms)
        {
            for (int i = 0; i < terms.Length; i++)
                if (!ContainsText(text, terms[i])) return false;
            return true;
        }

        static bool ContainsAllFields(string[] terms, params string[] fields)
        {
            for (int i = 0; i < terms.Length; i++)
            {
                bool hit = false;
                for (int j = 0; j < fields.Length; j++)
                    if (ContainsText(fields[j], terms[i])) { hit = true; break; }
                if (!hit) return false;
            }
            return true;
        }

        static bool ContainsText(string text, string term)
        {
            return !Blank(text) && text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool EqualsText(string text, string term)
        {
            return !Blank(text) && string.Equals(text.Trim(), term, StringComparison.OrdinalIgnoreCase);
        }

        static bool Blank(string s) { return string.IsNullOrEmpty(s) || s.Trim().Length == 0; }

        static string OneLine(string s, int max)
        {
            if (Blank(s) || max <= 0) return "";
            // 一次线性扫描折叠空白，避免超长空白文本反复 Replace 卡住搜索；截断用 TextUtil.Cut 不劈开 emoji 代理对。
            StringBuilder sb = new StringBuilder(max + 2);
            bool pendingSpace = false;
            bool truncated = false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (char.IsWhiteSpace(ch))
                {
                    if (sb.Length > 0) pendingSpace = true;
                    continue;
                }
                int need = pendingSpace ? 2 : 1;
                if (sb.Length + need > max + 1)
                {
                    truncated = true;
                    break;
                }
                if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
                sb.Append(ch);
            }
            string t = sb.ToString();
            if (t.Length > max)
            {
                // 截断位置刚好落在折叠后的空格上时去掉这个尾空格，避免出现“abcd …”。
                t = TextUtil.Cut(t, max).TrimEnd(' ');
                truncated = true;
            }
            return truncated ? t + "…" : t;
        }
    }

    /// <summary>全局搜索结果列表：纯自绘，支持鼠标点选和上下键选中。</summary>
    public class GlobalResultList : Control
    {
        public List<GlobalSearchHit> Rows = new List<GlobalSearchHit>();
        public string EmptyText = "输入关键词，搜索片段、网址和剪贴板收藏";
        public event EventHandler Activated;
        int selected = -1;
        int hover = -1;

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (Rows.Count == 0) { selected = -1; Invalidate(); return; }
                if (value < 0) value = 0;
                if (value >= Rows.Count) value = Rows.Count - 1;
                if (selected == value) return;
                selected = value;
                Invalidate();
            }
        }

        public GlobalSearchHit SelectedHit
        {
            get { return selected >= 0 && selected < Rows.Count ? Rows[selected] : null; }
        }

        public GlobalResultList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        public void SetRows(List<GlobalSearchHit> rows, string emptyText)
        {
            Rows = rows ?? new List<GlobalSearchHit>();
            EmptyText = emptyText ?? "";
            selected = Rows.Count > 0 ? 0 : -1;
            hover = -1;
            Invalidate();
        }

        int RowHeight { get { return Theme.Px(54); } }

        int HitAt(int y)
        {
            if (y < 0) return -1;
            int rh = RowHeight;
            if (rh <= 0) return -1;
            int idx = y / rh;
            return idx >= 0 && idx < Rows.Count ? idx : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitAt(e.Y);
            if (h != hover) { hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover != -1) { hover = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int h = HitAt(e.Y);
            if (h >= 0)
            {
                selected = h;
                Invalidate();
                if (Activated != null) Activated(this, EventArgs.Empty);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            if (Rows.Count == 0)
            {
                Font f = Theme.F(9.2f);
            using (SolidBrush b = new SolidBrush(Theme.Dim2))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(EmptyText ?? "", f, b, new RectangleF(Theme.Px(16), 0, Math.Max(1, Width - Theme.Px(32)), Math.Max(1, Height)), sf);
            }
            return;
            }
            int rh = RowHeight;
            // Theme.F 返回带缓存的字体，不能 using 释放；只释放自己创建的 GDI 对象。
            Font titleFont = Theme.F(9.6f, FontStyle.Bold);
            Font subFont = Theme.F(8.6f);
            Font badgeFont = Theme.F(8f, FontStyle.Bold);
            using (SolidBrush titleBrush = new SolidBrush(Theme.Text))
            using (SolidBrush subBrush = new SolidBrush(Theme.Dim))
            using (SolidBrush badgeBrush = new SolidBrush(Theme.Accent))
            using (SolidBrush badgeBg = new SolidBrush(Theme.AccentSoft))
            using (SolidBrush selBg = new SolidBrush(Theme.Hover))
            {
                for (int i = 0; i < Rows.Count; i++)
                {
                    GlobalSearchHit h = Rows[i];
                    Rectangle row = new Rectangle(Theme.Px(8), i * rh + Theme.Px(3), Width - Theme.Px(16), rh - Theme.Px(6));
                    if (i == selected || i == hover)
                    {
                        using (GraphicsPath p = Theme.Round(row, Theme.Px(9)))
                            g.FillPath(i == selected ? selBg : badgeBg, p);
                    }
                    int badgeX = Theme.Px(18);
                    int badgeY = i * rh + Theme.Px(13);
                    Rectangle badge = new Rectangle(badgeX, badgeY, Theme.Px(44), Theme.Px(22));
                    using (GraphicsPath bp = Theme.Round(badge, Theme.Px(6)))
                        g.FillPath(badgeBg, bp);
                    using (StringFormat bsf = new StringFormat())
                    {
                        bsf.Alignment = StringAlignment.Center;
                        bsf.LineAlignment = StringAlignment.Center;
                        g.DrawString(h.KindLabel, badgeFont, badgeBrush, badge, bsf);
                    }
                    int tx = Theme.Px(74);
                    int tw = Math.Max(10, Width - tx - Theme.Px(18));
                    Rectangle titleRect = new Rectangle(tx, i * rh + Theme.Px(8), tw, Theme.Px(22));
                    Rectangle subRect = new Rectangle(tx, i * rh + Theme.Px(29), tw, Theme.Px(19));
                    TextRenderer.DrawText(g, h.Title ?? "", titleFont, titleRect, Theme.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(g, h.Subtitle ?? "", subFont, subRect, Theme.Dim,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }
        }
    }

    /// <summary>Ctrl+K 全局搜索弹层：搜索片段、网址和剪贴板收藏文本。</summary>
    public class GlobalSearchForm : Form
    {
        public Store Store;
        public GlobalSearchHit Picked;

        InputBox input;
        GlobalResultList list;
        Label footer;
        List<GlobalSearchHit> results = new List<GlobalSearchHit>();
        const int MaxRows = 6;

        public GlobalSearchForm(Store store)
        {
            Store = store;
            FormBorderStyle = FormBorderStyle.None;
            Padding = new Padding(1);
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.Px(620), Theme.Px(132 + 54 * MaxRows));

            input = new InputBox(false);
            input.Placeholder = "搜索片段、网址、剪贴板收藏（空格分隔多个词）…";
            HintBox hb = input.Box as HintBox;
            if (hb != null) hb.HintWhenFocused = true;
            input.SquareInner = true;
            input.Padding = new Padding(Theme.Px(14), Theme.Px(11), Theme.Px(44), Theme.Px(11));
            input.BackColor = Theme.Field;
            input.Box.BackColor = Theme.Field;
            input.SetBounds(Theme.Px(14), Theme.Px(44), Theme.Px(592), Theme.Px(44));
            input.ShowClear = true;
            input.ClearClick += delegate { RefreshResults(); };
            input.Box.TextChanged += delegate { input.Invalidate(); RefreshResults(); };
            Controls.Add(input);

            list = new GlobalResultList();
            list.SetBounds(Theme.Px(12), Theme.Px(96), Theme.Px(596), Theme.Px(54 * MaxRows));
            list.BackColor = Theme.Card;
            list.Activated += delegate { Choose(); };
            Controls.Add(list);

            footer = new Label();
            footer.BackColor = Color.Transparent;
            footer.ForeColor = Theme.Dim2;
            footer.Font = Theme.F(8.8f);
            footer.TextAlign = ContentAlignment.MiddleLeft;
            footer.SetBounds(Theme.Px(20), Theme.Px(424), Theme.Px(580), Theme.Px(26));
            footer.Text = "Ctrl+K 全局搜索    ↑↓ 选择    Enter 执行    Esc 关闭";
            Controls.Add(footer);

            input.Box.SpecialKey += delegate(Keys k)
            {
                if (k == Keys.Enter) Choose();
                else if (k == Keys.Escape) Close();
            };
            KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Up) { MoveSelection(-1); e.SuppressKeyPress = true; e.Handled = true; }
                else if (e.KeyCode == Keys.Down) { MoveSelection(1); e.SuppressKeyPress = true; e.Handled = true; }
                else if (e.KeyCode == Keys.Escape) { Close(); e.SuppressKeyPress = true; e.Handled = true; }
            };
            Paint += delegate(object o, PaintEventArgs pe)
            {
                Theme.DrawWindowFrame(pe.Graphics, ClientSize.Width, ClientSize.Height);
            };
            Load += delegate
            {
                try { Theme.ApplyWindowRegion(this); } catch { }
                RefreshResults();
                input.Box.Focus();
            };
            Resize += delegate { try { Theme.ApplyWindowRegion(this); } catch { } };
        }

        void MoveSelection(int delta)
        {
            if (results.Count == 0) return;
            list.SelectedIndex = list.SelectedIndex + delta;
        }

        void RefreshResults()
        {
            string q = input.Box.Text.Trim();
            int total;
            results = GlobalSearchService.Search(Store, input.Box.Text, MaxRows, out total);
            string empty = q.Length == 0
                ? "输入关键词，搜索片段、网址和剪贴板收藏"
                : "没有找到匹配内容，试试减少关键词";
            list.SetRows(results, empty);
            if (q.Length == 0)
                footer.Text = "Ctrl+K 全局搜索    ↑↓ 选择    Enter 执行    Esc 关闭";
            else if (total > results.Count)
                footer.Text = "找到 " + total + " 条（显示前 " + results.Count + " 条）    ↑↓ 选择    Enter 执行    Esc 关闭";
            else
                footer.Text = "找到 " + total + " 条    ↑↓ 选择    Enter 执行    Esc 关闭";
        }

        void Choose()
        {
            GlobalSearchHit h = list.SelectedHit;
            if (h == null) return;
            Picked = h;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
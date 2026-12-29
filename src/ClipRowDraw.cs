using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>剪贴板历史行的统一绘制（主窗选项卡与 Alt+V 弹层共用，保证两边长得一模一样）。</summary>
    static class ClipRowDraw
    {
        public const int Pad = 12;         // 卡片内边距
        public const int FooterH = 26;     // 底部一行：序号 + 时间 / 展开收起 / 字数
        public const int CollapsedLines = 5;
        public const int ImgMinH = 96;     // 图片折叠时最小高度
        public const int ImgCollapsedH = 200;
        public const int ImgExpandedH = 420;
        public const int ToggleW = 92;
        public const int ToggleH = 24;

        // 大图最多缓存 3 张：超出就淘汰最旧的并释放，避免复制几十张大图把内存吃满
        const int BigCacheMax = 3;
        static readonly Dictionary<string, Image> bigCache = new Dictionary<string, Image>();
        static readonly List<string> bigOrder = new List<string>();
        static readonly Dictionary<string, Size> sizeCache = new Dictionary<string, Size>();
        // 展开后的完整显示行缓存：键含行宽和条目对象引用（不用时间戳——两条同时间记录会互相串行），
        // 避免反复全量切行
        sealed class LineCacheKey
        {
            public readonly ClipItem Item;
            public readonly int Width;
            public LineCacheKey(ClipItem item, int width) { Item = item; Width = width; }
            public override int GetHashCode()
            {
                return (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Item) * 397) ^ Width;
            }
            public override bool Equals(object obj)
            {
                LineCacheKey other = obj as LineCacheKey;
                return other != null && object.ReferenceEquals(other.Item, Item) && other.Width == Width;
            }
        }
        static readonly Dictionary<LineCacheKey, List<string>> lineCache = new Dictionary<LineCacheKey, List<string>>();
        const int MaxExpandLines = 120000;   // 覆盖 ClipStore.MaxEntryChars（10 万字符）全是换行的情况
        const int LineCacheMax = 4;

        /// <summary>原图尺寸（失败返回 0x0）。</summary>
        public static Size ImageSize(ClipItem it)
        {
            if (it == null || string.IsNullOrEmpty(it.Image)) return Size.Empty;
            Size s;
            if (sizeCache.TryGetValue(it.Image, out s)) return s;
            try
            {
                string path = Path.Combine(ClipStore.ImageDir(), it.Image);
                if (!File.Exists(path)) return Size.Empty;
                using (Image raw = Image.FromFile(path)) s = new Size(raw.Width, raw.Height);
            }
            catch { s = Size.Empty; }
            sizeCache[it.Image] = s;
            return s;
        }

        /// <summary>大图缓存（按最大宽高预缩放，画到行里不糊）。</summary>
        public static Image BigImage(ClipItem it)
        {
            if (it == null || string.IsNullOrEmpty(it.Image)) return null;
            Image img;
            if (bigCache.TryGetValue(it.Image, out img))
            {
                bigOrder.Remove(it.Image);
                bigOrder.Add(it.Image);
                return img;
            }
            try
            {
                string path = Path.Combine(ClipStore.ImageDir(), it.Image);
                if (!File.Exists(path)) return null;
                using (Image raw = Image.FromFile(path))
                {
                    int maxW = Theme.Px(720), maxH = Theme.Px(ImgExpandedH);
                    float k = Math.Min(1f, Math.Min((float)maxW / raw.Width, (float)maxH / raw.Height));
                    int w = Math.Max(1, (int)(raw.Width * k)), h = Math.Max(1, (int)(raw.Height * k));
                    Bitmap b = new Bitmap(w, h);
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(raw, 0, 0, w, h);
                    }
                    bigCache[it.Image] = b;
            bigOrder.Add(it.Image);
            while (bigOrder.Count > BigCacheMax)
            {
                string oldKey = bigOrder[0];
                bigOrder.RemoveAt(0);
                Image oldImg;
                if (bigCache.TryGetValue(oldKey, out oldImg))
                {
                    bigCache.Remove(oldKey);
                    try { oldImg.Dispose(); } catch { }
                }
            }
                    return b;
                }
            }
            catch { }
            return null;
        }

        public static Font MonoFont() { return Theme.F(9.2f); }
        public static Font FootFont() { return Theme.F(8.4f); }
        public static Font ToggleFont() { return Theme.F(8.8f); }
        public static Font IndexFont() { return Theme.F(8.6f); }

        static void FootDraw(Graphics g, string text, Font f, Rectangle box, Color c, StringAlignment align)
        {
            using (SolidBrush br = new SolidBrush(c))
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                sf.Alignment = align;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.None;
                g.DrawString(text, f, br, new RectangleF(box.X, box.Y, box.Width, box.Height), sf);
            }
        }

        static int FootWidth(Graphics g, string text, Font f)
        {
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags = StringFormatFlags.NoWrap;
                return (int)Math.Ceiling(g.MeasureString(text, f, 1000, sf).Width);
            }
        }

        public static int LineH() { return Theme.Px(20); }

        static int InnerWidth(int rowW) { return Math.Max(Theme.Px(120), rowW - Theme.Px(Pad * 2)); }

        /// <summary>估算文字行数（按宽度自动换行）；只用于判断是否超过折叠行数，量到 6 行就够。</summary>
        public static int TextLines(ClipItem it, int rowW, out int shown)
        {
            shown = 0;
            if (it.Kind != ClipItem.KindText) return 0;
            int w = InnerWidth(rowW);
            return TextDraw.Count(it.Text ?? "", MonoFont(), w, LineH(), CollapsedLines + 1);
        }

        /// <summary>展开条目的完整显示行（按行宽缓存）；折叠时只量到 5 行，不分配长文本的完整切行。</summary>
        static List<string> ExpandedLines(ClipItem it, int rowW)
        {
            LineCacheKey key = new LineCacheKey(it, rowW);
            List<string> lines;
            if (lineCache.TryGetValue(key, out lines)) return lines;
            if (lineCache.Count >= LineCacheMax) lineCache.Clear();
            lines = TextDraw.Lines(it.Text ?? "", MonoFont(), InnerWidth(rowW), MaxExpandLines);
            lineCache[key] = lines;
            return lines;
        }

        public static int VisibleLines(ClipItem it, int rowW, bool expanded)
        {
            if (it.Kind != ClipItem.KindText) return 0;
            if (expanded) return ExpandedLines(it, rowW).Count;
            int shown;
            int total = TextLines(it, rowW, out shown);
            return Math.Min(total, CollapsedLines);
        }

        /// <summary>是否有「展开/收起」开关：文字超过折叠行数，或图片（可放大看细节）。</summary>
        public static bool HasMore(ClipItem it, int rowW)
        {
            if (it == null) return false;
            if (it.Kind == ClipItem.KindImage) return true;
            int shown;
            return it.Kind == ClipItem.KindText && TextLines(it, rowW, out shown) > CollapsedLines;
        }

        /// <summary>整行高度（含卡片上下内边距）。</summary>
        public static int Measure(ClipItem it, int rowW, bool expanded)
        {
            int inner = InnerWidth(rowW);
            int h;
            if (it.Kind == ClipItem.KindImage) h = ImageAreaHeight(it, inner, expanded);
            else h = Math.Max(1, VisibleLines(it, rowW, expanded)) * LineH();
            return Theme.Px(Pad * 2) + h + Theme.Px(FooterH);
        }

        public static int ImageAreaHeight(ClipItem it, int innerW, bool expanded)
        {
            Size s = ImageSize(it);
            double ratio = 0.56;                     // 未知尺寸时按 16:9 估
            if (s.Width > 0) ratio = s.Height / (double)s.Width;
            int w = Math.Min(innerW, Theme.Px(720));
            int h = (int)(w * ratio);
            int cap = Theme.Px(expanded ? ImgExpandedH : ImgCollapsedH);
            return Math.Max(Theme.Px(ImgMinH), Math.Min(cap, h));
        }

        public static Rectangle ToggleRect(Rectangle card)
        {
            int w = Theme.Px(ToggleW), h = Theme.Px(ToggleH);
            return new Rectangle(card.Right - Theme.Px(Pad) - w,
                                 card.Bottom - Theme.Px(Pad) - Theme.Px(FooterH) + (Theme.Px(FooterH) - h) / 2, w, h);
        }

        static string CountText(ClipItem it)
        {
            // 与 ClipItem.Preview 一致：绘制路径上 Text 为空也要能算出结果
            string text = it.Text ?? "";
            if (it.Kind == ClipItem.KindFiles)
            {
                // Text 为空（旧数据/异常写入）时不能拿空串 Split 出 1 行，报成“1 个文件”
                if (text.Length == 0) return "0 个文件";
                return text.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Length + " 个文件";
            }
            if (it.Kind == ClipItem.KindImage)
            {
                Size s = ImageSize(it);
                return s.Width > 0 ? (s.Width + " × " + s.Height) : "";
            }
            return text.Length + " 字符";
        }

        /// <summary>绘制一整行卡片。index 从 1 开始，用于左侧序号。</summary>
        /// <summary>
        /// 把一段绘制严格限制在 list 矩形内：先画到离屏位图，再整张贴回去（调用方把矩形减去 list 原点）。
        /// TextRenderer.DrawText 走的是 GDI，不吃 Graphics.SetClip，滚动到边界时文字会画到
        /// 列表外面（压到筛选按钮上 / 漏到窗口底部），所以这里用位图边界当裁剪。
        /// </summary>
        static Bitmap clipBuf;
        static bool clipBusy;

        public static void WithClip(Graphics g, Rectangle list, Color back, Action<Graphics> body, int radius = 0)
        {
            if (clipBusy) { body(g); return; }
            clipBusy = true;
            try
            {
            int w = Math.Max(1, list.Width);
            int h = Math.Max(1, list.Height);

            // 复用离屏位图：滚动时每帧都 new 一张全尺寸位图（1000x700 约 2.8MB）太浪费
            if (clipBuf == null || clipBuf.Width != w || clipBuf.Height != h)
            {
                if (clipBuf != null) { clipBuf.Dispose(); clipBuf = null; }
                clipBuf = new Bitmap(w, h);
            }

            using (Graphics bg = Graphics.FromImage(clipBuf))
            {
                bg.SmoothingMode = SmoothingMode.AntiAlias;
                if (radius > 0)
                {
                    bg.Clear(Color.Transparent);
                    using (GraphicsPath path = RoundPath(new Rectangle(0, 0, w, h), radius))
                    {
                        bg.SetClip(path, CombineMode.Replace);
                        using (SolidBrush fill = new SolidBrush(back))
                            bg.FillRectangle(fill, 0, 0, w, h);
                        body(bg);
                    }
                }
                else
                {
                    bg.Clear(back);
                    body(bg);
                }
            }
            g.DrawImageUnscaled(clipBuf, list.X, list.Y);
            }
            finally { clipBusy = false; }
        }

        static GraphicsPath RoundPath(Rectangle r, int radius)
        {
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            int a = d / 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Draw(Graphics g, ClipItem it, Rectangle card, bool sel, bool expanded,
                                Func<ClipItem, Image> thumb, int rowW, int index)
        {
            Draw(g, it, card, sel, false, expanded, thumb, rowW, index);
        }

        /// <summary>hot = 鼠标滑过（未选中时给一层浅底，跟片段列表的悬停态一致）。</summary>
        public static void Draw(Graphics g, ClipItem it, Rectangle card, bool sel, bool hot, bool expanded,
                                Func<ClipItem, Image> thumb, int rowW, int index)
        {
            Theme.FillRound(g, card, Theme.Px(8), sel ? Theme.Sel : (hot ? Theme.Hover : Theme.Card));
            Theme.StrokeRound(g, card, Theme.Px(8), sel ? Theme.Accent : Theme.Border);

            Color c1 = sel ? Theme.OnSel : Theme.Text;
            Color c2 = sel ? Theme.OnSel : Theme.Dim2;
            int inner = InnerWidth(rowW);
            int x = card.X + Theme.Px(Pad);
            int y = card.Y + Theme.Px(Pad);

            if (it.Kind == ClipItem.KindImage)
            {
                int areaH = ImageAreaHeight(it, inner, expanded);
                int w = Math.Min(inner, Theme.Px(720));
                Image img = BigImage(it);
                if (img != null)
                {
                    // 等比缩放后居中
                    float k = Math.Min((float)w / img.Width, (float)areaH / img.Height);
                    int iw = Math.Max(1, (int)(img.Width * k));
                    int ih = Math.Max(1, (int)(img.Height * k));
                    Rectangle box = new Rectangle(x + (inner - iw) / 2, y + (areaH - ih) / 2, iw, ih);
                    g.DrawImage(img, box);
                    Theme.StrokeRound(g, box, Theme.Px(4), Theme.Border);
                }
                else
                {
                    Rectangle box = new Rectangle(x + (inner - Theme.Px(120)) / 2, y, Theme.Px(120), areaH);
                    Theme.FillRound(g, box, Theme.Px(6), Theme.AccentSoft);
                    FootDraw(g, "图片", FootFont(), box, c2, StringAlignment.Center);
                }
            }
            else if (expanded && it.Kind == ClipItem.KindText)
            {
                // 展开后可能远超列表可视高度：只画落在可视区里的行，滚动长文本不卡
                List<string> lines = ExpandedLines(it, rowW);
                int lineH = LineH();
                Rectangle body = new Rectangle(x, y, inner, Math.Max(1, lines.Count) * lineH);
                RectangleF vb = g.VisibleClipBounds;
                int viewTop = Math.Max(body.Top, (int)Math.Floor(vb.Top));
                int viewBottom = Math.Min(body.Bottom, (int)Math.Ceiling(vb.Bottom));
                if (viewBottom > viewTop)
                {
                    int first = Math.Max(0, (viewTop - body.Top) / lineH);
                    int last = Math.Min(lines.Count, (viewBottom - body.Top + lineH - 1) / lineH);
                    TextDraw.DrawRange(g, lines, MonoFont(), x, y, inner, c1, first, last, lineH);
                }
            }
            else
            {
                int lines = Math.Max(1, VisibleLines(it, rowW, expanded));
                int textH = lines * LineH();
                string body = it.Kind == ClipItem.KindFiles ? it.Preview() : (it.Text ?? "");
                TextDraw.Draw(g, body, MonoFont(), new Rectangle(x, y, inner, textH), c1, lines, LineH());
            }

            // ---- 底部一条：序号 | 时间 | … | 字数 | 展开/收起 ----
            Rectangle fr = new Rectangle(x, card.Bottom - Theme.Px(Pad) - Theme.Px(FooterH), inner, Theme.Px(FooterH));
            RectangleF vclip = g.VisibleClipBounds;
            if (fr.Bottom <= vclip.Top || fr.Top >= vclip.Bottom) return;
            int lx = fr.X;
            string idxText = index.ToString();
            int idxW = FootWidth(g, idxText, IndexFont());
            Rectangle idxBox = new Rectangle(lx, fr.Y, idxW + Theme.Px(2), fr.Height);
            FootDraw(g, idxText, IndexFont(), idxBox, c2, StringAlignment.Near);
            lx = idxBox.Right + Theme.Px(8);

            string tm = it.TimeText();
            int tmW = FootWidth(g, tm, FootFont());
            FootDraw(g, tm, FootFont(), new Rectangle(lx, fr.Y, tmW + Theme.Px(2), fr.Height), c2, StringAlignment.Near);
            lx += tmW + Theme.Px(6);

            if (it.Pinned)
            {
                Icons.Draw(g, "favorite", new Rectangle(lx + Theme.Px(2), fr.Y + (fr.Height - Theme.Px(13)) / 2, Theme.Px(13), Theme.Px(13)),
                    sel ? Theme.OnSel : Theme.Accent, 1f, 0);
            }

            bool more = HasMore(it, rowW);
            string count = CountText(it);
            if (count.Length > 0)
            {
                int right = fr.Right - (more ? Theme.Px(ToggleW + 6) : 0);
                FootDraw(g, count, FootFont(), new Rectangle(right - Theme.Px(110), fr.Y, Theme.Px(110), fr.Height),
                    c2, StringAlignment.Far);
            }
            if (more)
            {
                Rectangle tr = ToggleRect(card);
                Color acc = sel ? Theme.OnSel : Theme.Accent;
                int isz = Theme.Px(16);
                Rectangle ib = new Rectangle(tr.Right - Theme.Px(ToggleW) + Theme.Px(6), tr.Y + (tr.Height - isz) / 2, isz, isz);
                Icons.Draw(g, expanded ? "collapse-v" : "expand-v", ib, acc, 0.78f, 0);
                FootDraw(g, expanded ? "收起" : "展开", ToggleFont(),
                    new Rectangle(ib.Right + Theme.Px(4), tr.Y, tr.Right - ib.Right - Theme.Px(4), tr.Height),
                    acc, StringAlignment.Near);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 多行文本绘制：先按 \n 拆逻辑行，再按宽度把过长的行切成"显示行"。
    /// 不能只靠 GDI 的 DT_WORDBREAK：它遇到没有空格的超长 URL / Base64 不会断行，
    /// 会把整行画到框外面（URL 历史展开只看到一截就是这个原因）；
    /// 而 GDI+ 的 DrawString 单次文本超过约 3.2 万字符会直接抛异常，所以显示行还要切得足够短。
    /// </summary>
    static class TextDraw
    {
        /// <summary>单次 DrawString 的安全上限：GDI+ 约 3.2 万字符会抛「GDI+ 中发生一般性错误」。</summary>
        const int ChunkCap = 4000;

        public static string Normalize(string s)
        {
            if (s == null) return "";
            return s.Replace("\r\n", "\n").Replace("\r", "\n");
        }

        /// <summary>缓存一套测量用的 GDI+ 对象：绘制用的是 Graphics.DrawString，这里也必须用同一个 API 量宽。</summary>
        static Bitmap measureBmp;
        static Graphics measureG;
        static StringFormat measureFmt;

        /// <summary>用和 DrawString 相同的 StringFormat 量实际显示宽度，避免 GDI/GDI+ 字宽差异导致裁字。</summary>
        static int MeasureTextWidth(string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            if (measureG == null)
            {
                measureBmp = new Bitmap(1, 1);
                // 与界面使用同一套 DPI 缩放：屏幕缩放 125%/150% 时字号也按对应 DPI 量，否则宽度偏小
                try
                {
                    float dpi = Math.Max(96f, 96f * Theme.S);
                    measureBmp.SetResolution(dpi, dpi);
                }
                catch { }
                measureG = Graphics.FromImage(measureBmp);
                measureFmt = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.LineLimit);
            }
            SizeF sz = measureG.MeasureString(s, f, 1000000, measureFmt);
            return (int)Math.Ceiling(sz.Width);
        }

        /// <summary>从 start 位置取一小段样本，估算这一屏最多能放多少字符（只作为二分查找的起点）。</summary>
        static int SampleChars(string line, int start, Font f, int usable)
        {
            int remain = line.Length - start;
            if (remain <= 0) return 1;
            int n = Math.Min(24, remain);
            int w = MeasureTextWidth(line.Substring(start, n), f);
            double per = Math.Max(1.0, (double)w / n);
            return Math.Max(1, Math.Min(ChunkCap, (int)(usable / per)));
        }

        /// <summary>
        /// 从 start 开始找出能放进 usable 宽度的最长前缀（不超过 ChunkCap）。
        /// 以前只按整行开头 32 个字符估每行字数：一行里前半是英文、后半是中文时，
        /// 进入中文段仍按英文字宽切，结果每行右边被裁掉一大截；这里按实际 GDI+ 文字宽度量。
        /// </summary>
        static int FitChars(string line, int start, Font f, int usable)
        {
            int room = Math.Min(ChunkCap, line.Length - start);
            if (room <= 0) return 0;
            int n = Math.Min(room, SampleChars(line, start, f, usable));
            if (n < 1) n = 1;
            if (MeasureTextWidth(line.Substring(start, n), f) > usable)
            {
                int lo = 1, hi = n - 1, best = 1;
                while (lo <= hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (MeasureTextWidth(line.Substring(start, mid), f) <= usable) { best = mid; lo = mid + 1; }
                    else hi = mid - 1;
                }
                n = best;
            }
            else
            {
                // 样本偏宽（例如开头是中文、后面是英文）时还能继续往后放，别白白提前换行
                while (n < room)
                {
                    int next = Math.Min(room, n + Math.Max(8, n / 4));
                    if (MeasureTextWidth(line.Substring(start, next), f) <= usable)
                    {
                        n = next;
                    }
                    else
                    {
                        int lo = n + 1, hi = next - 1, best = n;
                        while (lo <= hi)
                        {
                            int mid = lo + (hi - lo) / 2;
                            if (MeasureTextWidth(line.Substring(start, mid), f) <= usable) { best = mid; lo = mid + 1; }
                            else hi = mid - 1;
                        }
                        n = best;
                        break;
                    }
                }
            }
            return Math.Max(1, n);
        }

        /// <summary>把一条逻辑行切成若干"显示行"，每段都保证不超过 ChunkCap 且不超出宽度；最多切到 into 总数达到 limit。</summary>
        static void SplitLine(string line, Font f, int width, List<string> into, int limit)
        {
            if (limit < 1) limit = 1;
            if (line.Length == 0)
            {
                if (into.Count < limit) into.Add("");
                return;
            }
            int usable = Math.Max(1, width - 2);
            int i = 0;
            while (i < line.Length && into.Count < limit)
            {
                int n = FitChars(line, i, f, usable);
                // 别把代理对（emoji 等）从中间劈开，否则会画成两个乱码方块
                if (n > 0 && i + n < line.Length && char.IsHighSurrogate(line[i + n - 1])) n--;
                if (n <= 0) n = Math.Min(2, line.Length - i);
                // 尽量在空格处断，读起来更像换行而不是硬切
                if (i + n < line.Length && n > 8)
                {
                    int sp = line.LastIndexOf(' ', i + n - 1, Math.Min(n - 4, 24));
                    if (sp > i + 4) n = sp - i + 1;
                }
                into.Add(line.Substring(i, n));
                i += n;
            }
        }

        /// <summary>估算按宽度换行后的总行数（默认量到 600 行；折叠/展开可用重载指定上限）。</summary>
        public static int Count(string text, Font f, int width, int lineH)
        {
            return Count(text, f, width, lineH, 600);
        }

        public static int Count(string text, Font f, int width, int lineH, int maxLines)
        {
            if (maxLines < 1) maxLines = 1;
            string t = Normalize(text);
            if (t.Length == 0) return 1;
            var buf = new List<string>();
            string[] parts = t.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                SplitLine(parts[i], f, width, buf, maxLines);
                if (buf.Count >= maxLines) return maxLines;
            }
            return Math.Max(1, Math.Min(maxLines, buf.Count));
        }

        /// <summary>把文本按显示宽度切成显示行（用于展开后按可视区只画需要的行）。</summary>
        public static List<string> Lines(string text, Font f, int width, int maxLines)
        {
            if (maxLines < 1) maxLines = 1;
            var buf = new List<string>();
            string t = Normalize(text);
            if (t.Length == 0) { buf.Add(""); return buf; }
            string[] parts = t.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                SplitLine(parts[i], f, width, buf, maxLines);
                if (buf.Count >= maxLines) break;
            }
            if (buf.Count == 0) buf.Add("");
            return buf;
        }

        /// <summary>逐显示行绘制，最多 maxLines 行；返回实际高度。</summary>
        public static int Draw(Graphics g, string text, Font f, Rectangle r, Color c, int maxLines, int lineH)
        {
            if (g == null || f == null || lineH <= 0 || maxLines <= 0) return 0;
            if (r.Width <= 0 || r.Height <= 0) return 0;

            string[] parts = Normalize(text).Split('\n');
            var buf = new List<string>();
            for (int i = 0; i < parts.Length && buf.Count < maxLines; i++)
                SplitLine(parts[i], f, r.Width, buf, maxLines);

            int y = r.Y, used = 0;
            int dh = Math.Max(lineH, f.Height);
            // 用 GDI+ 的 DrawString：它遵守 Graphics.SetClip，滚动时不会画到界外
            using (SolidBrush br = new SolidBrush(c))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.LineLimit))
            {
                for (int i = 0; i < buf.Count && used < maxLines; i++)
                {
                    string line = buf[i];
                    if (y + lineH > r.Bottom) break;
                    try
                    {
                        // 每段都按一行画（NoWrap）；高度给够一行，宁可横向裁掉也不许折到下一行
                        g.DrawString(line, f, br, new RectangleF(r.X, y, r.Width, dh), sf);
                    }
                    catch (ExternalException) { break; }   // 极端字体下也别把 WM_PAINT 打崩
                    y += lineH;
                    used++;
                }
            }
            return used * lineH;
        }

        /// <summary>只绘制显示行列表中 [firstLine, lastLine) 区间的行（超长展开内容按可视野只画需要的行）。</summary>
        public static int DrawRange(Graphics g, List<string> lines, Font f, int x, int topY, int width, Color c, int firstLine, int lastLine, int lineH)
        {
            if (g == null || lines == null || f == null || lineH <= 0 || width <= 0) return 0;
            if (firstLine < 0) firstLine = 0;
            if (lastLine > lines.Count) lastLine = lines.Count;
            if (lastLine <= firstLine) return 0;
            int dh = Math.Max(lineH, f.Height);
            using (SolidBrush br = new SolidBrush(c))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.LineLimit))
            {
                for (int i = firstLine; i < lastLine; i++)
                {
                    int y = topY + i * lineH;
                    try { g.DrawString(lines[i], f, br, new RectangleF(x, y, width, dh), sf); }
                    catch (ExternalException) { break; }
                }
            }
            return (lastLine - firstLine) * lineH;
        }
    }
}

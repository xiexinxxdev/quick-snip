using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 把 SVG path 数据（只含路径，不含滤镜/渐变）渲染成 GDI+ 图形。
    /// 支持 M L H V C S Q T A Z（大小写）与隐式重复，足够这些单色线性图标用。
    /// </summary>
    public static class Icons
    {
        static readonly Dictionary<string, GraphicsPath> cache = new Dictionary<string, GraphicsPath>();

        public static bool Has(string name)
        {
            if (name == null) return false;
            if (name.StartsWith("txt:", StringComparison.Ordinal)) return name.Length > 4;
            return IconData.Paths.ContainsKey(name);
        }

        public static void Draw(Graphics g, string name, RectangleF box, Color color, float scale, int rotateDeg)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 「txt:SM4」这种纯文字图标：SVG 里只有 <text> 没有 <path>，用字排出来
            if (name != null && name.StartsWith("txt:", StringComparison.Ordinal))
            {
                string s = name.Substring(4);
                if (s.Length == 0) return;
                float side0 = Math.Min(box.Width, box.Height) * scale;
                float px = Math.Max(6f, side0 * 1.15f);
                // 文字要缩到图标框里：先按高度给字号，再按实际宽度收一档
                using (Font probe = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    Size sz = TextRenderer.MeasureText(s, probe);
                    if (sz.Width > 1 && sz.Width > box.Width * 0.98f)
                        px = Math.Max(6f, px * (box.Width * 0.98f) / sz.Width);
                }
                using (Font f = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = new StringFormat())
                using (SolidBrush b = new SolidBrush(color))
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(s, f, b, new RectangleF(box.X, box.Y, box.Width, box.Height), sf);
                }
                return;
            }
            GraphicsPath src;
            if (!cache.TryGetValue(name, out src))
            {
                if (!IconData.Paths.ContainsKey(name)) return;
                src = new GraphicsPath();
                float vb = IconData.Box[name];
                foreach (string d in IconData.Paths[name])
                {
                    SvgBuilder.Build(d, src);
                }
                cache[name] = src;
            }

            // 按「实际墨迹包围盒」缩放，保证不同 SVG 的视觉大小一致
            RectangleF ink = src.GetBounds();
            if (box.Width <= 0 || box.Height <= 0 || ink.Width <= 0 || ink.Height <= 0) return;
            float side = Math.Min(box.Width, box.Height) * scale;
            if (side <= 0) return;
            float k = Math.Min(side / Math.Max(1e-3f, ink.Width), side / Math.Max(1e-3f, ink.Height));
            if (k <= 0 || float.IsNaN(k) || float.IsInfinity(k)) return;

            GraphicsState st = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform(box.X + box.Width / 2f, box.Y + box.Height / 2f);
                if (rotateDeg != 0) g.RotateTransform(rotateDeg);
                g.ScaleTransform(k, k);
                g.TranslateTransform(-(ink.X + ink.Width / 2f), -(ink.Y + ink.Height / 2f));
                using (SolidBrush b = new SolidBrush(color))
                    g.FillPath(b, src);
            }
            finally { g.Restore(st); }
        }

        public static void Draw(Graphics g, string name, Rectangle box, Color color)
        {
            Draw(g, name, new RectangleF(box.X, box.Y, box.Width, box.Height), color, 0.62f, 0);
        }

        public static void Draw(Graphics g, string name, Rectangle box, Color color, float scale)
        {
            Draw(g, name, new RectangleF(box.X, box.Y, box.Width, box.Height), color, scale, 0);
        }
    }

    /// <summary>单个 path 的解析器：把 d 字符串转成 GraphicsPath 的子路径。</summary>
    internal class SvgBuilder
    {
        string s;
        int i;
        GraphicsPath p;
        float cx, cy;          // 当前点
        float sx, sy;          // 子路径起点
        float pcx, pcy;        // 上一个控制点（S/T 用）
        char lastCmd = ' ';
        bool any;

        public static void Build(string d, GraphicsPath target)
        {
            SvgBuilder b = new SvgBuilder();
            b.s = d;
            b.i = 0;
            b.p = target;
            b.Run();
        }

        void Run()
        {
            char cmd = ' ';
            while (true)
            {
                SkipSep();
                if (i >= s.Length) break;
                char c = s[i];
                if (char.IsLetter(c)) { cmd = c; i++; }
                else if (cmd == ' ') break;      // 非法：数字开头但没有命令
                else if (cmd == 'M') cmd = 'L';  // 隐式 repeat
                else if (cmd == 'm') cmd = 'l';

                switch (cmd)
                {
                    case 'M': cx = Num(); cy = Num(); MoveTo(cx, cy, true); cmd = 'L'; break;
                    case 'm': cx += Num(); cy += Num(); MoveTo(cx, cy, true); cmd = 'l'; break;
                    case 'L': cx = Num(); cy = Num(); LineTo(cx, cy); break;
                    case 'l': cx += Num(); cy += Num(); LineTo(cx, cy); break;
                    case 'H': cx = Num(); LineTo(cx, cy); break;
                    case 'h': cx += Num(); LineTo(cx, cy); break;
                    case 'V': cy = Num(); LineTo(cx, cy); break;
                    case 'v': cy += Num(); LineTo(cx, cy); break;
                    case 'C':
                        {
                            float x1 = Num(), y1 = Num(), x2 = Num(), y2 = Num(), x = Num(), y = Num();
                            CurveTo(x1, y1, x2, y2, x, y);
                            break;
                        }
                    case 'c':
                        {
                            float x1 = cx + Num(), y1 = cy + Num(), x2 = cx + Num(), y2 = cy + Num(), x = cx + Num(), y = cy + Num();
                            CurveTo(x1, y1, x2, y2, x, y);
                            break;
                        }
                    case 'S':
                        {
                            float x2 = Num(), y2 = Num(), x = Num(), y = Num();
                            SmoothTo(x2, y2, x, y);
                            break;
                        }
                    case 's':
                        {
                            float x2 = cx + Num(), y2 = cy + Num(), x = cx + Num(), y = cy + Num();
                            SmoothTo(x2, y2, x, y);
                            break;
                        }
                    case 'Q':
                        {
                            float qx = Num(), qy = Num(), x = Num(), y = Num();
                            QuadTo(qx, qy, x, y);
                            break;
                        }
                    case 'q':
                        {
                            float qx = cx + Num(), qy = cy + Num(), x = cx + Num(), y = cy + Num();
                            QuadTo(qx, qy, x, y);
                            break;
                        }
                    case 'T':
                        {
                            float x = Num(), y = Num();
                            float qx = 2 * cx - pcx, qy = 2 * cy - pcy;
                            QuadTo(qx, qy, x, y);
                            break;
                        }
                    case 't':
                        {
                            float x = cx + Num(), y = cy + Num();
                            float qx = 2 * cx - pcx, qy = 2 * cy - pcy;
                            QuadTo(qx, qy, x, y);
                            break;
                        }
                    case 'A':
                        {
                            float rx = Num(), ry = Num(), rot = Num();
                            bool large = Num() != 0, sweep = Num() != 0;
                            float x = Num(), y = Num();
                            ArcTo(rx, ry, rot, large, sweep, x, y);
                            break;
                        }
                    case 'a':
                        {
                            float rx = Num(), ry = Num(), rot = Num();
                            bool large = Num() != 0, sweep = Num() != 0;
                            float x = cx + Num(), y = cy + Num();
                            ArcTo(rx, ry, rot, large, sweep, x, y);
                            break;
                        }
                    case 'Z':
                    case 'z':
                        ClosePath();
                        cmd = ' ';
                        break;
                    default:
                        i = s.Length;
                        break;
                }
                lastCmd = cmd;
            }
        }

        void SkipSep()
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == ',' || c == '\t' || c == '\r' || c == '\n') i++;
                else break;
            }
        }

        float Num()
        {
            SkipSep();
            int start = i;
            if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
            while (i < s.Length && char.IsDigit(s[i])) i++;
            if (i < s.Length && s[i] == '.')
            {
                i++;
                while (i < s.Length && char.IsDigit(s[i])) i++;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
                while (i < s.Length && char.IsDigit(s[i])) i++;
            }
            if (start == i) return 0;
            float v;
            float.TryParse(s.Substring(start, i - start), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out v);
            return v;
        }

        void MoveTo(float x, float y, bool start)
        {
            if (any) p.CloseFigure();
            p.StartFigure();
            p.AddLine(x, y, x, y);   // 把当前点钉到新子路径起点，否则 GDI+ 会从上一子路径末端连一条线
            any = true;
            sx = x; sy = y;
            cx = x; cy = y;
            pcx = x; pcy = y;
        }

        void LineTo(float x, float y)
        {
            if (!any) MoveTo(x, y, true);
            p.AddLine(cx, cy, x, y);
            pcx = cx; pcy = cy;
            cx = x; cy = y;
        }

        void CurveTo(float x1, float y1, float x2, float y2, float x, float y)
        {
            if (!any) MoveTo(x1, y1, true);
            p.AddBezier(cx, cy, x1, y1, x2, y2, x, y);
            pcx = x2; pcy = y2;
            cx = x; cy = y;
        }

        void SmoothTo(float x2, float y2, float x, float y)
        {
            char lc = char.ToLower(lastCmd);
            float x1 = cx, y1 = cy;
            if (lc == 'c' || lc == 's') { x1 = 2 * cx - pcx; y1 = 2 * cy - pcy; }
            CurveTo(x1, y1, x2, y2, x, y);
        }

        void QuadTo(float qx, float qy, float x, float y)
        {
            // 二次转三次
            float x1 = cx + 2f / 3f * (qx - cx);
            float y1 = cy + 2f / 3f * (qy - cy);
            float x2 = x + 2f / 3f * (qx - x);
            float y2 = y + 2f / 3f * (qy - y);
            CurveTo(x1, y1, x2, y2, x, y);
            pcx = qx; pcy = qy;
        }

        void ClosePath()
        {
            if (!any) return;
            p.CloseFigure();
            cx = sx; cy = sy;
            any = false;
        }

        /// <summary>椭圆弧按 SVG 规范转成三次贝塞尔。</summary>
        void ArcTo(float rx, float ry, float rotDeg, bool large, bool sweep, float x, float y)
        {
            float x1 = cx, y1 = cy;
            if (rx == 0 || ry == 0) { LineTo(x, y); return; }
            rx = Math.Abs(rx); ry = Math.Abs(ry);

            double phi = rotDeg * Math.PI / 180.0;
            double cosPhi = Math.Cos(phi), sinPhi = Math.Sin(phi);

            double dx2 = (x1 - x) / 2.0, dy2 = (y1 - y) / 2.0;
            double x1p = cosPhi * dx2 + sinPhi * dy2;
            double y1p = -sinPhi * dx2 + cosPhi * dy2;

            double lambda = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry);
            if (lambda > 1) { double sc = Math.Sqrt(lambda); rx = (float)(rx * sc); ry = (float)(ry * sc); }

            double sign = (large != sweep) ? 1.0 : -1.0;
            double num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
            double den = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
            double co = den == 0 ? 0 : sign * Math.Sqrt(Math.Max(0, num / den));
            double cxp = co * (rx * y1p / ry);
            double cyp = co * (-ry * x1p / rx);
            double cxr = cosPhi * cxp - sinPhi * cyp + (x1 + x) / 2.0;
            double cyr = sinPhi * cxp + cosPhi * cyp + (y1 + y) / 2.0;

            double a1 = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
            double a2 = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
            if (!sweep && a2 > 0) a2 -= 2 * Math.PI;
            if (sweep && a2 < 0) a2 += 2 * Math.PI;

            int segs = (int)Math.Ceiling(Math.Abs(a2) / (Math.PI / 2));
            if (segs < 1) segs = 1;
            double step = a2 / segs;
            double t = a1;
            for (int k = 0; k < segs; k++)
            {
                double t2 = t + step;
                double alpha = 4.0 / 3.0 * Math.Tan((t2 - t) / 4.0);
                double c1x = Math.Cos(t) - alpha * Math.Sin(t);
                double c1y = Math.Sin(t) + alpha * Math.Cos(t);
                double c2x = Math.Cos(t2) + alpha * Math.Sin(t2);
                double c2y = Math.Sin(t2) - alpha * Math.Cos(t2);
                double ex = Math.Cos(t2), ey = Math.Sin(t2);

                PointF b1 = Map(c1x, c1y, cxr, cyr, rx, ry, cosPhi, sinPhi);
                PointF b2 = Map(c2x, c2y, cxr, cyr, rx, ry, cosPhi, sinPhi);
                PointF e = Map(ex, ey, cxr, cyr, rx, ry, cosPhi, sinPhi);
                p.AddBezier(cx, cy, b1.X, b1.Y, b2.X, b2.Y, e.X, e.Y);
                cx = e.X; cy = e.Y;
                t = t2;
            }
            pcx = cx; pcy = cy;
        }

        static PointF Map(double ux, double uy, double cxr, double cyr, double rx, double ry, double cosPhi, double sinPhi)
        {
            double px = ux * rx, py = uy * ry;
            return new PointF((float)(cosPhi * px - sinPhi * py + cxr), (float)(sinPhi * px + cosPhi * py + cyr));
        }

        static double Angle(double ux, double uy, double vx, double vy)
        {
            double dot = ux * vx + uy * vy;
            double len = Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
            if (len == 0) return 0;
            double ang = Math.Acos(Math.Max(-1, Math.Min(1, dot / len)));
            if (ux * vy - uy * vx < 0) ang = -ang;
            return ang;
        }
    }
}

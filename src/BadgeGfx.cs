using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace QuickSnip
{
    internal enum Emblem { Gem, Flame, Trophy, Star6, Crown, Clock, Medal, Clip }

    // 成就徽章：参考图那种「紫色底板 + 金色羽翼 + 大圆环 + 切面宝石 + 背后飘带」的扁平矢量风格。
    // 画布 120 x 140，绘制时按 box.Height / 140 缩放。
    // 等级差异靠三件事：羽翼片数、额外部件（光环/底钻/王冠/放射/星点）、配色。
    internal static class BadgeGfx
    {
        public static readonly Color[] TierColors = new Color[]
        {
            Color.FromArgb(0xA9, 0x67, 0x5A),   // 1 见习
            Color.FromArgb(0x9A, 0xA6, 0xB6),   // 2 探索
            Color.FromArgb(0xE0, 0xA8, 0x2C),   // 3 资深
            Color.FromArgb(0x6F, 0xA8, 0xC0),   // 4 精英（青蓝）
            Color.FromArgb(0x5B, 0x8F, 0xD6),   // 5 荣耀（蓝）
            Color.FromArgb(0x7E, 0x5B, 0xC8),   // 6 传奇（紫）
            Color.FromArgb(0xC0, 0x4A, 0x3C),   // 7 至尊（红）
            Color.FromArgb(0x33, 0x33, 0x3A)    // 8 神话（黑金）
        };

        public static readonly string[] TierNames = new string[]
        {
            "见习", "探索", "资深", "精英", "荣耀", "传奇", "至尊", "神话"
        };

        public static string TierName(int level)
        {
            if (level < 1) level = 1;
            if (level > 8) level = 8;
            return TierNames[level - 1];
        }

        static readonly Color Gold = Color.FromArgb(0xF2, 0xB0, 0x2C);
        static readonly Color GoldDeep = Color.FromArgb(0xD6, 0x8E, 0x14);
        static readonly Color RibbonPink = Color.FromArgb(0xF2, 0x5C, 0x8C);
        static readonly Color RingColor = Color.FromArgb(0xC8, 0xB4, 0xE8);
        static readonly Color LockedPlate = Color.FromArgb(0xC9, 0xCC, 0xD4);
        static readonly Color LockedLine = Color.FromArgb(0x9F, 0xA5, 0xB0);

        // 每档：羽翼片数 / 光环 / 飘带 / 底钻 / 王冠 / 放射 / 星点
        static readonly int[] WingCount = { 2, 2, 3, 3, 4, 4, 5, 6 };
        static readonly bool[] HasHalo = { false, false, false, true, true, true, true, true };
        static readonly bool[] HasRibbon = { false, true, true, true, true, true, true, true };
        static readonly bool[] HasPendant = { false, false, false, false, true, true, true, true };
        static readonly bool[] HasCrown = { false, false, false, false, false, true, true, true };
        static readonly bool[] HasRays = { false, false, false, false, false, false, true, true };
        static readonly bool[] HasDots = { false, false, false, false, false, false, false, true };

        static Color Edge(Color c) { return Darken(c, 0.62f); }

        static bool Small(Rectangle box) { return box.Height < 56; }

        // ---------- 对外入口 ----------

        public static void DrawTier(Graphics g, Rectangle box, int tier)
        {
            if (tier < 0) tier = 0;
            if (tier > 7) tier = 7;
            if (BadgeData.DrawTile(g, box, tier, false)) return;
            DrawBadge(g, box, TierColors[tier], WingCount[tier], HasHalo[tier], HasRibbon[tier],
                HasPendant[tier], HasCrown[tier], HasRays[tier], HasDots[tier], true, true);
        }

        public static void Draw(Graphics g, Rectangle box, Emblem kind, Color tint)
        {
            DrawBadge(g, box, tint, 3, true, true, false, false, false, false, true, false);
            DrawEmblem(g, box, kind);
        }

        // 特殊成就：同一套外框，中心是火苗，level 0..4 由小到大
        public static void DrawSpecial(Graphics g, Rectangle box, int level, bool unlocked)
        {
            int ins2 = (int)(box.Width * 0.20f);
            Rectangle fb2 = new Rectangle(box.X + ins2, box.Y + (int)(box.Height * 0.06f), box.Width - ins2 * 2, (int)(box.Height * 0.88f));
            if (SpecialData.DrawTile(g, box, level, !unlocked)) return;
                if (BadgeData.DrawTile(g, box, level, !unlocked))
            {
                DrawFlame(g, fb2, level, unlocked);
                return;
            }
            Color plate = unlocked ? Color.FromArgb(0xB6, 0xBC, 0xC8) : LockedPlate;
            DrawBadge(g, box, plate, 2 + Math.Min(4, level), level >= 3, true, false, false,
                level >= 4, false, unlocked, true);
            DrawFlame(g, fb2, level, unlocked);
        }

        static Color LockedEdge { get { return LockedLine; } }

        // ---------- 主绘制 ----------

        static void DrawBadge(Graphics g, Rectangle box, Color plate, int wings, bool halo, bool ribbon,
            bool pendant, bool crown, bool rays, bool dots, bool lit, bool withGem)
        {
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = box.Height / 140f;
            float ox = box.X + (box.Width - 120f * s) / 2f;
            float oy = box.Y;

            Color line = lit ? Edge(plate) : LockedEdge;
            Color light = lit ? Lighten(plate, 0.35f) : Lighten(plate, 0.18f);

            using (SolidBrush bPlate = new SolidBrush(plate))
            using (SolidBrush bLight = new SolidBrush(light))
            using (SolidBrush bGold = new SolidBrush(lit ? Gold : LockedPlate))
            using (SolidBrush bGoldD = new SolidBrush(lit ? GoldDeep : LockedEdge))
            using (SolidBrush bPink = new SolidBrush(lit ? RibbonPink : LockedPlate))
            using (SolidBrush bRing = new SolidBrush(lit ? RingColor : LockedEdge))
            using (Pen pLine = new Pen(line, Math.Max(1f, 1.1f * s)))
            {
                pLine.LineJoin = LineJoin.Round;
                if (ribbon) DrawRibbons(g, bPink, ox, oy, s);
                DrawWings(g, box, ox, oy, s, wings, bGold, bGoldD, lit);
                if (rays && !Small(box)) DrawRays(g, ox, oy, s, line);

                // 底板（六边形，底尖）
                PointF[] platePts = new PointF[]
                {
                    P(ox, oy, s, 48, 24), P(ox, oy, s, 72, 24), P(ox, oy, s, 80, 40),
                    P(ox, oy, s, 80, 104), P(ox, oy, s, 60, 134), P(ox, oy, s, 40, 104),
                    P(ox, oy, s, 40, 40)
                };
                g.FillPolygon(bPlate, platePts);
                g.DrawPolygon(pLine, platePts);
                // 底板内高光（上半）
                g.FillPolygon(bLight, new PointF[]
                {
                    P(ox, oy, s, 50, 27), P(ox, oy, s, 70, 27), P(ox, oy, s, 76, 40),
                    P(ox, oy, s, 60, 33), P(ox, oy, s, 44, 40)
                });

                // 羽翼（在底板之后、圆环之前）

                // 圆环
                float rr = 30f;
                using (Pen pRing = new Pen(bRing.Color, Math.Max(1.5f, 7f * s)))
                {
                    float bx = ox + (60 - rr) * s, by = oy + (70 - rr) * s;
                    g.DrawEllipse(pRing, bx, by, (float)(2 * rr * s), (float)(2 * rr * s));
                }

                if (withGem) DrawGem(g, ox, oy, s, plate, lit);
                if (pendant) DrawPendant(g, ox, oy, s, bPink, bGold);
                if (crown) DrawCrown(g, ox, oy, s, bGold, bGoldD);
                if (dots && !Small(box)) DrawDots(g, ox, oy, s, bGold);
            }
            g.SmoothingMode = old;
        }

        static void DrawRibbons(Graphics g, Brush b, float ox, float oy, float s)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                PointF[] pts = new PointF[]
                {
                    P(ox, oy, s, 60 + side * 30, 18),
                    P(ox, oy, s, 60 + side * 42, 18),
                    P(ox, oy, s, 60 + side * 42, 124),
                    P(ox, oy, s, 60 + side * 36, 112),
                    P(ox, oy, s, 60 + side * 30, 124)
                };
                g.FillPolygon(b, pts);
            }
        }

        static void DrawWings(Graphics g, Rectangle box, float ox, float oy, float s,
            int count, Brush bGold, Brush bDeep, bool lit)
        {
            // 左右两片羽翼：每侧 1~3 片独立叶形多边形，根部在宝石两侧
            int per = count <= 2 ? 1 : (count <= 4 ? 2 : 3);
            float[] tx = { 104f, 113f, 103f };   // 羽尖（右）
            float[] ty = { 33f, 64f, 95f };
            float[] wd = { 15f, 13f, 12f };
            Pen pe = null;
            if (!Small(box)) { pe = new Pen(lit ? GoldDeep : LockedEdge, Math.Max(1f, 0.9f * s)); pe.LineJoin = LineJoin.Round; }
            for (int side = -1; side <= 1; side += 2)
            {
                float rx = 60f + side * 13f;
                float ry = 66f;
                for (int i = 0; i < per; i++)
                {
                    float tipX = side > 0 ? tx[i] : 120f - tx[i];
                    float tipY = ty[i];
                    float dx = tipX - rx, dy = tipY - ry;
                    float dl = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dl < 1f) continue;
                    float nx = -dy / dl * wd[i], ny = dx / dl * wd[i];
                    PointF[] pts = new PointF[]
                    {
                        P(ox, oy, s, rx, ry - wd[i] * 0.45f),
                        P(ox, oy, s, rx + dx * 0.55f + nx * 0.9f, ry + dy * 0.55f + ny * 0.9f),
                        P(ox, oy, s, tipX, tipY),
                        P(ox, oy, s, rx + dx * 0.55f - nx * 0.35f, ry + dy * 0.55f - ny * 0.35f),
                        P(ox, oy, s, rx, ry + wd[i] * 0.45f)
                    };
                    using (GraphicsPath gp = new GraphicsPath())
                    {
                        gp.AddPolygon(pts);
                        g.FillPath(i == per - 1 && per > 1 ? bDeep : bGold, gp);
                        if (pe != null) g.DrawPath(pe, gp);
                    }
                }
            }
            if (pe != null) pe.Dispose();
        }

        static void DrawGem(Graphics g, float ox, float oy, float s, Color plate, bool lit)
        {
            Color top = lit ? Lighten(plate, 0.62f) : Lighten(plate, 0.30f);
            Color left = lit ? Lighten(plate, 0.30f) : Lighten(plate, 0.16f);
            Color right = plate;
            Color bottom = lit ? Darken(plate, 0.82f) : Darken(plate, 0.9f);

            PointF apex = P(ox, oy, s, 60, 32);
            PointF l = P(ox, oy, s, 36, 66);
            PointF r = P(ox, oy, s, 84, 66);
            PointF mid = P(ox, oy, s, 60, 74);
            PointF bot = P(ox, oy, s, 60, 114);

            using (SolidBrush b1 = new SolidBrush(top))
            using (SolidBrush b2 = new SolidBrush(left))
            using (SolidBrush b3 = new SolidBrush(right))
            using (SolidBrush b4 = new SolidBrush(bottom))
            {
                g.FillPolygon(b1, new PointF[] { apex, l, mid });
                g.FillPolygon(b2, new PointF[] { apex, r, mid });
                g.FillPolygon(b3, new PointF[] { l, bot, mid });
                g.FillPolygon(b4, new PointF[] { r, bot, mid });
            }
            using (Pen pe = new Pen(lit ? Darken(plate, 0.55f) : LockedEdge, Math.Max(1f, 1.1f * s)))
            {
                g.DrawPolygon(pe, new PointF[] { apex, r, bot, l });
                g.DrawLine(pe, l, r);
                g.DrawLine(pe, apex, mid);
                g.DrawLine(pe, mid, bot);
            }
        }

        static void DrawPendant(Graphics g, float ox, float oy, float s, Brush bPink, Brush bGold)
        {
            PointF[] pts = new PointF[]
            {
                P(ox, oy, s, 60, 104), P(ox, oy, s, 68, 114),
                P(ox, oy, s, 60, 128), P(ox, oy, s, 52, 114)
            };
            g.FillPolygon(bPink, pts);
            PointF[] tip = new PointF[]
            {
                P(ox, oy, s, 60, 132), P(ox, oy, s, 65, 138), P(ox, oy, s, 60, 144), P(ox, oy, s, 55, 138)
            };
            g.FillPolygon(bGold, tip);
        }

        static void DrawCrown(Graphics g, float ox, float oy, float s, Brush bGold, Brush bDeep)
        {
            PointF[] pts = new PointF[]
            {
                P(ox, oy, s, 30, 30), P(ox, oy, s, 24, 6), P(ox, oy, s, 40, 20),
                P(ox, oy, s, 60, 0), P(ox, oy, s, 80, 20), P(ox, oy, s, 96, 6),
                P(ox, oy, s, 90, 30)
            };
            g.FillPolygon(bGold, pts);
        }

        static void DrawRays(Graphics g, float ox, float oy, float s, Color c)
        {
            using (Pen p = new Pen(c, Math.Max(1f, 1.3f * s)))
            {
                for (int i = 0; i < 10; i++)
                {
                    double a = i * Math.PI * 2 / 10;
                    float x1 = 60 + (float)Math.Cos(a) * 40f, y1 = 70 + (float)Math.Sin(a) * 40f;
                    float x2 = 60 + (float)Math.Cos(a) * 52f, y2 = 70 + (float)Math.Sin(a) * 52f;
                    g.DrawLine(p, P(ox, oy, s, x1, y1), P(ox, oy, s, x2, y2));
                }
            }
        }

        static void DrawDots(Graphics g, float ox, float oy, float s, Brush b)
        {
            float[][] d = new float[][]
            {
                new float[] { 18, 66, 2.0f }, new float[] { 102, 62, 1.8f },
                new float[] { 24, 44, 1.5f }, new float[] { 96, 40, 1.6f },
                new float[] { 14, 96, 1.4f }, new float[] { 106, 92, 1.5f }
            };
            for (int i = 0; i < d.Length; i++)
            {
                float r = d[i][2] * s;
                g.FillEllipse(b, ox + d[i][0] * s - r, oy + d[i][1] * s - r, r * 2, r * 2);
            }
        }

        // ---------- 中心图案（选项卡徽章用，白色剪影） ----------

        static void DrawEmblem(Graphics g, Rectangle box, Emblem kind)
        {
            float s = box.Height / 140f;
            float ox = box.X + (box.Width - 120f * s) / 2f;
            float oy = box.Y;
            using (SolidBrush w = new SolidBrush(Color.White))
            using (Pen pe = new Pen(Color.White, Math.Max(1f, 2.2f * s)))
            {
                pe.LineJoin = LineJoin.Round;
                switch (kind)
                {
                    case Emblem.Flame: DrawTongue(g, w, ox, oy, s, 60f, 96f, 22f, 46f, 0f); break;
                    case Emblem.Trophy:
                        g.FillEllipse(w, ox + 44 * s, oy + 46 * s, 32 * s, 30 * s);
                        g.FillRectangle(w, ox + 56 * s, oy + 74 * s, 8 * s, 14 * s);
                        g.FillRectangle(w, ox + 46 * s, oy + 88 * s, 28 * s, 6 * s);
                        break;
                    case Emblem.Star6: DrawStar6(g, w, ox, oy, s); break;
                    case Emblem.Crown: DrawCrown(g, ox, oy, s, w, w); break;
                    case Emblem.Clock:
                        g.DrawEllipse(pe, ox + 42 * s, oy + 50 * s, 36 * s, 36 * s);
                        g.DrawLine(pe, P(ox, oy, s, 60, 68), P(ox, oy, s, 60, 56));
                        g.DrawLine(pe, P(ox, oy, s, 60, 68), P(ox, oy, s, 70, 74));
                        break;
                    case Emblem.Medal:
                        g.FillEllipse(w, ox + 44 * s, oy + 56 * s, 32 * s, 32 * s);
                        break;
                    case Emblem.Clip:
                        g.FillRectangle(w, ox + 46 * s, oy + 50 * s, 28 * s, 40 * s);
                        break;
                    default: break;
                }
            }
        }

        static void DrawStar6(Graphics g, Brush b, float ox, float oy, float s)
        {
            PointF[] pts = new PointF[12];
            for (int i = 0; i < 12; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 6;
                float r = (i % 2 == 0) ? 24f : 11f;
                pts[i] = P(ox, oy, s, 60 + (float)Math.Cos(a) * r, 70 + (float)Math.Sin(a) * r);
            }
            g.FillPolygon(b, pts);
        }

        // ---------- 火焰（特殊成就） ----------

        static void DrawFlame(Graphics g, Rectangle box, int level, bool unlocked)
        {
            float s = box.Height / 140f;
            float ox = box.X + (box.Width - 120f * s) / 2f;
            float oy = box.Y;
            Color outer = unlocked ? Color.FromArgb(0xFF, 0xB0, 0x3A) : LockedEdge;
            Color mid = unlocked ? Color.FromArgb(0xFF, 0x7A, 0x1E) : LockedLine;
            Color core = unlocked ? Color.FromArgb(0xFF, 0xE9, 0x9A) : LockedPlate;

            int tongues = Math.Min(6, level + 1);
            float baseY = 100f;
            float baseW = 24f + level * 4f;
            using (SolidBrush bo = new SolidBrush(outer))
            using (SolidBrush bm = new SolidBrush(mid))
            using (SolidBrush bc = new SolidBrush(core))
            {
                for (int i = 0; i < tongues; i++)
                {
                    float t = tongues == 1 ? 0f : (i / (float)(tongues - 1) - 0.5f) * 2f;
                    DrawTongue(g, bo, ox, oy, s, 60f + t * baseW * 0.7f, baseY,
                        baseW * (0.66f - Math.Abs(t) * 0.14f),
                        (36f + level * 6f) * (1f - Math.Abs(t) * 0.40f), t);
                }
                for (int i = 0; i < tongues; i++)
                {
                    float t = tongues == 1 ? 0f : (i / (float)(tongues - 1) - 0.5f) * 2f;
                    DrawTongue(g, bm, ox, oy, s, 60f + t * baseW * 0.55f, baseY,
                        baseW * (0.42f - Math.Abs(t) * 0.10f),
                        (36f + level * 6f) * (1f - Math.Abs(t) * 0.42f) * 0.60f, t);
                }
                DrawTongue(g, bc, ox, oy, s, 60f, baseY, baseW * 0.30f, (36f + level * 6f) * 0.28f, 0f);
            }
        }

        static void DrawTongue(Graphics g, Brush b, float ox, float oy, float s,
            float cx, float baseY, float w, float h, float lean)
        {
            float tipX = cx + lean * w * 0.6f;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddBezier(P(ox, oy, s, cx - w * 0.5f, baseY),
                             P(ox, oy, s, cx - w * 0.62f, baseY - h * 0.45f),
                             P(ox, oy, s, tipX - w * 0.30f, baseY - h * 0.78f),
                             P(ox, oy, s, tipX, baseY - h));
                gp.AddBezier(P(ox, oy, s, tipX, baseY - h),
                             P(ox, oy, s, tipX + w * 0.34f, baseY - h * 0.74f),
                             P(ox, oy, s, cx + w * 0.62f, baseY - h * 0.42f),
                             P(ox, oy, s, cx + w * 0.5f, baseY));
                gp.CloseFigure();
                g.FillPath(b, gp);
            }
        }

        // ---------- 工具 ----------

        static PointF P(float ox, float oy, float s, float x, float y)
        {
            return new PointF(ox + x * s, oy + y * s);
        }

        static Color Lighten(Color c, float k)
        {
            return Color.FromArgb(255,
                Math.Min(255, (int)(c.R + (255 - c.R) * k)),
                Math.Min(255, (int)(c.G + (255 - c.G) * k)),
                Math.Min(255, (int)(c.B + (255 - c.B) * k)));
        }

        static Color Darken(Color c, float k)
        {
            return Color.FromArgb(255, (int)(c.R * k), (int)(c.G * k), (int)(c.B * k));
        }
    }
}

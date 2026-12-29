using System;
using System.Drawing;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 设置 → 成就 页：顶部总成就大徽章 + 陪伴天数 + 等级进度 + 单页成就行 + 6 个特殊成就。
    /// 所有徽章共用同一套 8 枚（BadgeGfx），只按等级换装饰与配色。
    /// </summary>
    internal sealed class AchView : Control
    {
        static readonly string[] TabKeys = { "lib", "clip", "sites", "json", "sm4" };
        static readonly string[] TabNames = { "文本快贴", "超级剪切板", "网址快贴", "JSON 格式化", "SM4 加解密" };

        // 特殊成就：任意一次功能成功 + 5 个陪伴天数
        static readonly string[] SpecialNames = { "小试牛刀", "初露锋芒", "渐入佳境", "崭露头角", "游刃有余", "大成至境" };
        static readonly string[] SpecialHints = { "使用任一功能", "陪伴 7 天", "陪伴 30 天", "陪伴 60 天", "陪伴 180 天", "陪伴 365 天" };
        static readonly int[] SpecialDays = { 0, 7, 30, 60, 180, 365 };

        ToolTip badgeTip;
        int tipKey = -1;
        Rectangle totalBadgeRect;
        readonly Rectangle[] rowBadgeRects = new Rectangle[5];
        readonly Rectangle[] specialBadgeRects = new Rectangle[6];

        public AchView()
        {
            DoubleBuffered = true;
            BackColor = Theme.Card;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            badgeTip = new ToolTip();
            badgeTip.InitialDelay = 250;
            badgeTip.ReshowDelay = 100;
            badgeTip.AutoPopDelay = 10000;
            badgeTip.ShowAlways = true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && badgeTip != null)
            {
                badgeTip.Dispose();
                badgeTip = null;
            }
            base.Dispose(disposing);
        }

        public int ContentHeight
        {
            get { return Theme.Px(712) - HiddenRows * Theme.Px(62); }
        }

        /// <summary>设置里停用的选项卡不在成就页显示（次数仍计入总操作，只是不占一行）。</summary>
        static bool TabOn(string key)
        {
            Store st = App.Instance != null ? App.Instance.Store : null;
            if (st == null) return true;
            switch (key)
            {
                case "json": return st.TabJson;
                case "clip": return st.TabClip;
                case "lib": return st.TabLib;
                case "sm4": return st.TabSm4;
                case "sites": return st.TabSites;
            }
            return true;
        }

        static int HiddenRows
        {
            get
            {
                int n = 0;
                for (int i = 0; i < TabKeys.Length; i++) if (!TabOn(TabKeys[i])) n++;
                return n;
            }
        }

        Achievements A { get { return Achievements.I ?? (Achievements.I = Achievements.LoadOnce()); } }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HideTip();
            base.OnMouseWheel(e);
            ScrollableControl p = Parent as ScrollableControl;
            if (p != null && p.VerticalScroll != null)
            {
                int maxY = p.VerticalScroll.Maximum - p.ClientSize.Height;
                if (maxY < 0) maxY = 0;
                int y = -p.AutoScrollPosition.Y - e.Delta;
                if (y < 0) y = 0;
                if (y > maxY) y = maxY;
                p.AutoScrollPosition = new Point(0, y);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            HideTip();
            base.OnMouseLeave(e);
        }

        void HideTip()
        {
            if (badgeTip != null) badgeTip.Hide(this);
            tipKey = -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string text = null;
            int key = -1;
            if (totalBadgeRect.Contains(e.Location))
            {
                key = 0;
                text = TotalTip();
            }
            if (key < 0)
            {
                for (int i = 0; i < rowBadgeRects.Length; i++)
                {
                    if (rowBadgeRects[i].Contains(e.Location))
                    {
                        key = 10 + i;
                        text = RowTip(i);
                        break;
                    }
                }
            }
            if (key < 0)
            {
                for (int i = 0; i < specialBadgeRects.Length; i++)
                {
                    if (specialBadgeRects[i].Contains(e.Location))
                    {
                        key = 20 + i;
                        text = SpecialTip(i);
                        break;
                    }
                }
            }
            if (key == tipKey) return;
            HideTip();
            tipKey = key;
            if (text == null || badgeTip == null) return;
            Point pt = new Point(e.X + 14, e.Y + 18);
            if (pt.X + 310 > ClientSize.Width) pt.X = Math.Max(0, e.X - 320);
            if (pt.Y + 110 > ClientSize.Height) pt.Y = Math.Max(0, e.Y - 110);
            badgeTip.Show(text, this, pt, 9000);
        }

        string TotalTip()
        {
            int total = A.TotalOps;
            int lv = A.MainLevel;
            string s = "总成就 · Lv." + lv + " " + BadgeGfx.TierName(lv) + "\r\n";
            if (lv <= 1) s += "当前等级：累计操作 0–9 次（初始等级）";
            else s += "解锁条件：累计操作满 " + Achievements.MainSteps[lv - 2] + " 次";
            if (lv >= 8) s += "\r\n已达最高等级";
            else
            {
                int next = Achievements.MainSteps[lv - 1];
                s += "\r\n下一级 Lv." + (lv + 1) + " " + BadgeGfx.TierName(lv + 1) + "：" + next + " 次（还差 " + Math.Max(0, next - total) + " 次）";
            }
            return s;
        }

        string RowTip(int slot)
        {
            if (slot < 0 || slot >= TabKeys.Length) return null;
            int cnt = A.Get(TabKeys[slot]);
            int lv = Math.Max(1, Achievements.TabLevel(cnt));
            string s = TabNames[slot] + " · 本页成就 Lv." + lv + " " + BadgeGfx.TierName(lv) + "\r\n";
            if (lv <= 1) s += "当前等级：本页 0–9 次（初始等级）";
            else s += "解锁条件：本页使用满 " + Achievements.TabSteps[lv - 2] + " 次";
            if (lv >= 8) s += "\r\n已达最高等级";
            else
            {
                int next = Achievements.TabSteps[lv - 1];
                s += "\r\n下一级 Lv." + (lv + 1) + " " + BadgeGfx.TierName(lv + 1) + "：" + next + " 次（还差 " + Math.Max(0, next - cnt) + " 次）";
            }
            return s;
        }

        string SpecialTip(int slot)
        {
            if (slot < 0 || slot >= SpecialNames.Length) return null;
            bool got = slot == 0 ? A.TotalOps >= 1 : A.Days >= SpecialDays[slot];
            string cond = slot == 0 ? "使用任一功能成功 1 次即可解锁" : "陪伴满 " + SpecialDays[slot] + " 天即可解锁";
            return "特殊成就 · " + SpecialNames[slot] + "\r\n" + cond + "\r\n状态：" + (got ? "已解锁" : "未解锁");
        }

        static string TierLabel(int level)
        {
            if (level < 1) level = 1;
            if (level > 8) level = 8;
            return "总成就 Lv." + level + " · " + BadgeGfx.TierName(level);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (SolidBrush bg = new SolidBrush(Theme.Card)) g.FillRectangle(bg, ClientRectangle);

            for (int i = 0; i < rowBadgeRects.Length; i++) rowBadgeRects[i] = Rectangle.Empty;
            for (int i = 0; i < specialBadgeRects.Length; i++) specialBadgeRects[i] = Rectangle.Empty;
            totalBadgeRect = Rectangle.Empty;

            int W = Theme.Px(520);
            int days = A.Days;
            int level = A.MainLevel;
            int total = A.TotalOps;

            // 总成就分区标题
            Theme.Txt(g, "总成就", Theme.F(9.5f, FontStyle.Bold), Theme.Dim,
                new Rectangle(Theme.Px(20), Theme.Px(8), Theme.Px(200), Theme.Px(22)), Theme.LeftMid);
            Theme.Txt(g, "按全部功能操作合计", Theme.F(8.2f), Theme.Dim2,
                new Rectangle(Theme.Px(300), Theme.Px(8), Theme.Px(200), Theme.Px(22)),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // 顶部大徽章 = 总成就
            Rectangle big = new Rectangle(Theme.Px(20), Theme.Px(36), Theme.Px(124), Theme.Px(124));
            totalBadgeRect = big;
            BadgeGfx.DrawTier(g, big, level - 1);

            Font fBig = Theme.F(13.5f, FontStyle.Bold);
            Font fSub = Theme.F(9f);
            Font fLvl = Theme.F(9.5f);
            Font fTiny = Theme.F(8.4f);

            Theme.Txt(g, "已陪伴您 " + days + " 天", fBig, Theme.Text,
                new Rectangle(Theme.Px(158), Theme.Px(42), Theme.Px(360), Theme.Px(28)), Theme.LeftMid);
            Theme.Txt(g, "累计使用 " + A.DaysUsed + " 天 · 总操作 " + total + " 次", fSub, Theme.Dim,
                new Rectangle(Theme.Px(158), Theme.Px(72), Theme.Px(360), Theme.Px(20)), Theme.LeftMid);
            Theme.Txt(g, TierLabel(level), fLvl, Theme.Accent,
                new Rectangle(Theme.Px(158), Theme.Px(96), Theme.Px(360), Theme.Px(20)), Theme.LeftMid);

            Rectangle barBg = new Rectangle(Theme.Px(158), Theme.Px(122), Theme.Px(320), Theme.Px(6));
            Theme.FillRound(g, barBg, Theme.Px(3), Theme.BorderSoft);
            int fw = (int)Math.Round(barBg.Width * A.MainProgress);
            if (fw > 0) Theme.FillRound(g, new Rectangle(barBg.X, barBg.Y, Math.Max(Theme.Px(6), fw), barBg.Height), Theme.Px(3), Theme.Accent);
            int nextMain = Achievements.MainNextStep(total);
            string nextMainText = level >= 8
                ? "已满级 · Lv.8 " + BadgeGfx.TierName(8)
                : "下一级 Lv." + (level + 1) + " " + BadgeGfx.TierName(level + 1) + " · 还差 " + Math.Max(0, nextMain - total) + " 次操作";
            Theme.Txt(g, nextMainText, fTiny, Theme.Dim2,
                new Rectangle(Theme.Px(158), Theme.Px(134), Theme.Px(360), Theme.Px(18)), Theme.LeftMid);

            using (Pen p = new Pen(Theme.BorderSoft, 1))
                g.DrawLine(p, Theme.Px(20), Theme.Px(170), W - Theme.Px(20), Theme.Px(170));

            Theme.Txt(g, "分页成就", Theme.F(9.5f, FontStyle.Bold), Theme.Dim,
                new Rectangle(Theme.Px(20), Theme.Px(178), Theme.Px(200), Theme.Px(22)), Theme.LeftMid);
            Theme.Txt(g, "各功能单独计次", Theme.F(8.2f), Theme.Dim2,
                new Rectangle(Theme.Px(300), Theme.Px(178), Theme.Px(200), Theme.Px(22)),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            int y = Theme.Px(208);
            int step = Theme.Px(62);

            // 总成就在顶部已经有整块展示，这里不再留一行空位
            for (int i = 0; i < TabKeys.Length; i++)
            {
                if (!TabOn(TabKeys[i])) continue;
                int cnt = A.Get(TabKeys[i]);
                int lv = Achievements.TabLevel(cnt);
                DrawRow(g, i, TabNames[i], cnt, Math.Max(1, lv), Achievements.TabSteps, y, fSub);
                y += step;
            }

            // 特殊成就
            int sy = y + Theme.Px(10);
            using (Pen p = new Pen(Theme.BorderSoft, 1))
                g.DrawLine(p, Theme.Px(20), sy, W - Theme.Px(20), sy);
            Theme.Txt(g, "特殊成就", Theme.F(9.5f, FontStyle.Bold), Theme.Dim,
                new Rectangle(Theme.Px(20), sy + Theme.Px(8), Theme.Px(200), Theme.Px(22)), Theme.LeftMid);

            int cell = Theme.Px(80);
            int by = sy + Theme.Px(40);
            for (int i = 0; i < SpecialNames.Length; i++)
            {
                bool got = i == 0 ? total >= 1 : days >= SpecialDays[i];
                int sx = Theme.Px(22) + i * cell;
                Rectangle sb = new Rectangle(sx, by, Theme.Px(60), Theme.Px(60));
                specialBadgeRects[i] = sb;
                BadgeGfx.DrawSpecial(g, sb, i, got);

                Theme.Txt(g, SpecialNames[i], Theme.F(8.8f), got ? Theme.Text : Theme.Dim2,
                    new Rectangle(sx - Theme.Px(8), by + Theme.Px(64), Theme.Px(76), Theme.Px(18)), Theme.CenterMid);
                Theme.Txt(g, SpecialHints[i], Theme.F(8f), Theme.Dim2,
                    new Rectangle(sx - Theme.Px(8), by + Theme.Px(80), Theme.Px(76), Theme.Px(16)), Theme.CenterMid);
            }
        }

        void DrawRow(Graphics g, int slot, string name, int cnt, int lv, int[] steps, int y, Font fSub)
        {
            // 徽章
            Rectangle badge = new Rectangle(Theme.Px(20), y, Theme.Px(40), Theme.Px(40));
            if (slot >= 0 && slot < rowBadgeRects.Length) rowBadgeRects[slot] = badge;
            BadgeGfx.DrawTier(g, badge, Math.Max(0, Math.Min(7, lv - 1)));

            // 名称 + 本页等级（同一行，垂直居中于徽章中心）
            Theme.Txt(g, name, Theme.F(9.8f), Theme.Text,
                new Rectangle(Theme.Px(68), y + Theme.Px(1), Theme.Px(150), Theme.Px(18)), Theme.LeftMid);
            int tier = Math.Max(0, Math.Min(7, lv - 1));
            Theme.Txt(g, "本页成就 Lv." + lv + " · " + BadgeGfx.TierName(lv), Theme.F(8.4f), Theme.Accent,
                new Rectangle(Theme.Px(68), y + Theme.Px(19), Theme.Px(210), Theme.Px(16)), Theme.LeftMid);

            // 右侧计数与下一级提示
            int top = steps[steps.Length - 1];
            bool maxed = cnt >= top;
            int next = Achievements.NextStep(steps, cnt);
            string right = maxed ? "已满级 / " + cnt + " 次" : cnt + " / " + next + " 次";
            Theme.Txt(g, right, fSub, cnt > 0 ? Theme.Accent : Theme.Dim2,
                new Rectangle(Theme.Px(300), y + Theme.Px(1), Theme.Px(200), Theme.Px(18)),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            string nextText = maxed
                ? "已满级 · Lv.8 " + BadgeGfx.TierName(8)
                : "下一级 Lv." + (lv + 1) + " " + BadgeGfx.TierName(lv + 1) + " · " + next + " 次";
            Theme.Txt(g, nextText, Theme.F(8.1f), Theme.Dim2,
                new Rectangle(Theme.Px(300), y + Theme.Px(19), Theme.Px(200), Theme.Px(16)),
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // 进度条
            int prev = lv <= 1 ? 0 : steps[lv - 2];
            double pr = next <= prev ? 1.0 : (cnt - prev) / (double)(next - prev);
            if (pr < 0) pr = 0; if (pr > 1) pr = 1;
            if (cnt >= top) pr = 1;
            Rectangle pb = new Rectangle(Theme.Px(300), y + Theme.Px(37), Theme.Px(200), Theme.Px(4));
            Theme.FillRound(g, pb, Theme.Px(2), Theme.BorderSoft);
            int w2 = (int)Math.Round(pb.Width * pr);
            if (w2 > 0) Theme.FillRound(g, new Rectangle(pb.X, pb.Y, Math.Max(Theme.Px(4), w2), pb.Height), Theme.Px(2), Theme.Accent);
        }
    }
}

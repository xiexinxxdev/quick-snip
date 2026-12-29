using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QuickSnip
{
    internal static class Theme
    {
        // GDI 的 RECT 撑到 int.MaxValue 容易在内部做加减时溢出，量文本高度给个够用的上界
        public const int MeasureCap = 100000;
        public static float S = 1f;
        public static int Px(int v) { return (int)Math.Round(v * S); }

        public const int Dark = 0;
        public const int Light = 1;
        public const int System = 2;

        /// <summary>0 = 深色，1 = 浅色，2 = 跟随系统（每次启动时解析成 0/1）。</summary>
        public static int Mode = Dark;
        public static bool IsLight = false;

        public static Color Bg, Card, Field, FieldFocus, Hover, Border, BorderSoft;
        public static Color Text, Dim, Dim2, Accent, AccentHi, Danger, Sel, OnSel, OnAccent, Shadow;
        public static Color AccentSoft, AccentSoftHi, MarkHi;

        static Theme()
        {
            ApplyFromSetting("dark");
        }


        public static int ModeFromName(string name)
        {
            if (string.Equals(name, "light", StringComparison.OrdinalIgnoreCase)) return Light;
            if (string.Equals(name, "system", StringComparison.OrdinalIgnoreCase)) return System;
            return Dark;
        }

        /// <summary>把 "system/light/dark" 落到具体配色上。</summary>
        public static void ApplyFromSetting(string name)
        {
            int mode = ModeFromName(name);
            Mode = mode;
            bool light = mode == Light || (mode == System && SystemPrefersLight());
            ApplyPalette(light);
        }

        public static bool SystemPrefersLight()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("AppsUseLightTheme");
                    if (v is int) return (int)v != 0;
                }
            }
            catch { }
            return false;
        }

        static Color[] Pal()
        {
            return new Color[]
            {
                Bg, Card, Field, FieldFocus, Hover, Border, BorderSoft,
                Text, Dim, Dim2, Accent, AccentHi, Danger, Sel, OnSel, OnAccent, Shadow,
                AccentSoft, AccentSoftHi
            };
        }

        static readonly System.Collections.Generic.Dictionary<int, Color> map =
            new System.Collections.Generic.Dictionary<int, Color>();

        /// <summary>旧配色 → 新配色的映射表，切换主题时用来修正已经写死在控件上的颜色。</summary>
        public static bool TryRemap(Color c, out Color to)
        {
            return map.TryGetValue(c.ToArgb(), out to);
        }

        public static void ApplyPalette(bool light)
        {
            Color[] before = Pal();
            IsLight = light;
            if (light)
            {
                Bg = Hex("#F2F3F7");
                Card = Hex("#FFFFFF");
                Field = Hex("#F6F7FA");
                FieldFocus = Hex("#FFFFFF");
                Hover = Hex("#E3E7F0");
                Border = Hex("#D8DBE3");
                BorderSoft = Hex("#E6E8EE");
                Text = Hex("#1E232A");
                Dim = Hex("#67707C");
                Dim2 = Hex("#9BA3AF");
                Accent = Hex("#4C7DF0");
                AccentHi = Hex("#6E96F6");
                Danger = Hex("#E0454B");
                Sel = Hex("#E1EAFF");
                OnSel = Hex("#17325F");
                OnAccent = Color.White;
                Shadow = Hex("#C9CDD8");
                AccentSoft = Hex("#E8EEFF");
                AccentSoftHi = Hex("#D7E2FF");
                MarkHi = Hex("#FFEB3B");
            }
            else
            {
                Bg = Hex("#131318");
                Card = Hex("#1B1B22");
                Field = Hex("#23232C");
                FieldFocus = Hex("#272733");
                Hover = Hex("#2C2C38");
                Border = Hex("#33333F");
                BorderSoft = Hex("#262630");
                Text = Hex("#ECECF2");
                Dim = Hex("#8E8E9E");
                Dim2 = Hex("#5F5F6D");
                Accent = Hex("#6E8BFF");
                AccentHi = Hex("#849CFF");
                Danger = Hex("#EE5D6B");
                Sel = Hex("#2A3350");
                OnSel = Color.White;
                OnAccent = Color.White;
                Shadow = Hex("#0B0B0F");
                AccentSoft = Hex("#222C46");
                AccentSoftHi = Hex("#2C3860");
                MarkHi = Hex("#FFEB3B");
            }

            Color[] after = Pal();
            map.Clear();
            // 只登记"确实变了"的槽位；同一颜色若在别的槽位里没变（例如纯白），
            // 仍然按变化槽位映射，否则浅色主题里的白色卡片切到深色时会留着白底
            for (int i = 0; i < before.Length && i < after.Length; i++)
            {
                if (before[i].IsEmpty) continue;
                int k = before[i].ToArgb();
                if (k == after[i].ToArgb()) continue;
                // 纯白在两套调色板里都被多处使用（卡片、选中文字、强调色文字），
                // 靠颜色反查会串味，一律不参与映射
                if (k == Color.White.ToArgb()) continue;
                if (!map.ContainsKey(k)) map[k] = after[i];
            }
        }

        /// <summary>切换主题并把已经打开的窗口重新刷一遍。</summary>
        public static void Switch(string settingName)
        {
            ApplyFromSetting(settingName);
            FormCollection forms = Application.OpenForms;
            for (int i = 0; i < forms.Count; i++) Repaint(forms[i]);
            // 分层圆角描边是独立窗口，不会随目标窗体重绘；不主动 Sync 会保留旧主题的边框色，
            // 表现就是浅→深后四角留着浅色圆弧、深→浅后留着深色线，最小化再恢复才刷新。
            try { WindowFrameLayer.RefreshAll(); } catch { }
        }

        /// <summary>按当前调色板把一棵控件树重新上色（用于主题切换后、或窗口重新显示前）。</summary>
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr h, string app, string id);

        /// <summary>让原生滚动条跟随主题（深色时用 DarkMode_Explorer）。</summary>
        public static void DarkScroll(Control c)
        {
            if (c == null) return;
            try
            {
                IntPtr h = c.Handle;   // 取句柄会强制创建，避免在句柄还没建好时被跳过
                SetWindowTheme(h, IsLight ? "Explorer" : "DarkMode_Explorer", null);
            }
            catch { }
        }

        public static void Restyle(Control root)
        {
            Repaint(root);
        }

        static void Repaint(Control c)
        {
            if (c == null || c.IsDisposed) return;
            if (c is Form)
            {
                c.BackColor = Bg;
            }
            else if (c is ListBox)
            {
                // 原生列表框不参与自绘，颜色必须显式改，否则切换主题后还是白底
                c.BackColor = Theme.Card;
                c.ForeColor = Theme.Text;
                DarkScroll(c);
            }
            else if (c is FlatList)
            {
                // 自绘列表整块用 Theme.Card 绘制，但控件 BackColor 仍会被 WinForms 用来擦边/垫底；
                // 浅色的 Card 是纯白，不参与旧颜色映射。不显式更新的话，浅色切深色后 BackColor 仍停在白色，
                // 列表上边和左边会露出一条白线（深色模式下分组列表白边的来源）。
                c.BackColor = Theme.Card;
                c.ForeColor = Theme.Text;
            }
            else if (c is TextBox || c is ComboBox)
            {
                HintBox hb = c as HintBox;
                c.BackColor = (hb != null && hb.KeepBackColor) ? Theme.Card : Theme.Field;
                c.ForeColor = Theme.Text;
                // 占位提示色是构造时存下来的颜色快照，不重映射会永远停在旧主题
                if (hb != null)
                {
                    Color hint;
                    if (TryRemap(hb.HintColor, out hint)) hb.HintColor = hint;
                }
                DarkScroll(c);
            }
            else if (c is RichTextBox)
            {
                c.BackColor = Theme.Card;
                c.ForeColor = Theme.Text;
                DarkScroll(c);
            }
            else if (c is ScrollBar)
            {
                // 原生滚动条不跟随主题，靠 uxtheme 切深色外观
                DarkScroll(c);
                c.Invalidate();
            }
            else if (c is ScrollableControl && ((ScrollableControl)c).AutoScroll)
            {
                // 可滚动面板：底色也要跟着换，否则深色下露出一整块白底
                Color to;
                if (c.BackColor != Color.Transparent && TryRemap(c.BackColor, out to)) c.BackColor = to;
                if (TryRemap(c.ForeColor, out to)) c.ForeColor = to;
                // 面板自带的滚动条是非客户区，同样只能用 uxtheme 换皮
                DarkScroll(c);
            }
            else
            {
                Color to;
                if (c.BackColor != Color.Transparent && TryRemap(c.BackColor, out to)) c.BackColor = to;
                if (TryRemap(c.ForeColor, out to)) c.ForeColor = to;
            }
            for (int i = 0; i < c.Controls.Count; i++) Repaint(c.Controls[i]);
            c.Invalidate(true);
        }

        static string family;
        public static string Family
        {
            get
            {
                if (family == null)
                {
                    family = "Microsoft YaHei UI";
                    try
                    {
                        using (Font f = new Font(family, 10f))
                        {
                            if (f.Name != family) family = "Segoe UI";
                        }
                    }
                    catch { family = "Segoe UI"; }
                }
                return family;
            }
        }

        public static Color Hex(string s) { return ColorTranslator.FromHtml(s); }

        public static Font F(float pt) { return F(pt, FontStyle.Regular); }

        // 字体缓存：OnPaint 里每次 new Font 会在拖动/滚动时产生大量 GDI 对象，句柄吃紧到一定程度就崩。
        static readonly System.Collections.Generic.Dictionary<string, Font> _fonts = new System.Collections.Generic.Dictionary<string, Font>();

        // 仅离屏视觉回归用：正常启动保持 1；测试时按模拟 DPI 缩放字号，配合 Theme.S 检查 125%/150% 布局。
        internal static float FontScale = 1f;

        public static Font F(float pt, FontStyle st)
        {
            float sz = pt * FontScale;
            string key = Family + "|" + sz.ToString("0.##") + "|" + (int)st;
            Font f;
            if (_fonts.TryGetValue(key, out f)) return f;
            try { f = new Font(Family, sz, st, GraphicsUnit.Point); }
            catch { f = new Font("Segoe UI", sz, st, GraphicsUnit.Point); }
            _fonts[key] = f;
            return f;
        }

        /// <summary>图标字体：优先 Segoe UI Symbol（Win7+ 都有），没有就退回界面字体。</summary>
        public static Font IconFont(float pt)
        {
            float sz = pt * FontScale;
            string key = "ICON|" + sz.ToString("0.##");
            Font f;
            if (_fonts.TryGetValue(key, out f)) return f;
            string[] want = new string[] { "Segoe UI Symbol", "Segoe MDL2 Assets", "Segoe UI" };
            for (int i = 0; i < want.Length; i++)
            {
                Font probe = null;
                try
                {
                    probe = new Font(want[i], sz, FontStyle.Regular, GraphicsUnit.Point);
                    if (probe.Name.Equals(want[i], StringComparison.OrdinalIgnoreCase)) { _fonts[key] = probe; return probe; }
                }
                catch { }
                // 名字不匹配（被字体替换）时探测用的 Font 也要释放，否则每字号泄漏一个 GDI 句柄
                if (probe != null) probe.Dispose();
            }
            f = F(pt);
            _fonts[key] = f;
            return f;
        }

        public static GraphicsPath Round(Rectangle r, int rad)        {
            GraphicsPath p = new GraphicsPath();
            // 宽高 <= 0 时 AddArc 会抛 ArgumentException，而这里常在 OnPaint 里被调用（等于闪退）
            if (r.Width <= 0 || r.Height <= 0)
            {
                p.AddRectangle(new Rectangle(r.X, r.Y, 1, 1));
                return p;
            }
            if (rad <= 0) { p.AddRectangle(r); return p; }
            int d = rad * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // 圆角窗口：Region 必须复用并释放。之前每次 OnResize 都 new Region + new GraphicsPath 且不释放，
        // 拖动窗口时每秒几十次 Resize，GDI 句柄瞬间耗尽 → 程序直接崩溃。
        static readonly System.Collections.Generic.Dictionary<IntPtr, int> _regionKeys = new System.Collections.Generic.Dictionary<IntPtr, int>();

        // 所有顶层窗口统一使用 10px 圆角与内缩 1px 的细边框，避免 Region 把圆弧削掉一半。
        public const int WindowRadiusDip = 10;

        public static int WindowRadius { get { return Px(WindowRadiusDip); } }

        public static void ApplyWindowRegion(Form f)
        {
            ApplyWindowRegion(f, false);
        }

        /// <summary>square=true 用于最大化：铺满工作区时铺直角、不要圆角 Region，并隐藏圆角描边层。</summary>
        public static void ApplyWindowRegion(Form f, bool square)
        {
            if (f == null || f.IsDisposed) return;
            if (square)
            {
                Region old = f.Region;
                f.Region = null;
                if (old != null) old.Dispose();
                try { _regionKeys.Remove(f.Handle); } catch { }
                try { WindowFrameLayer.Ensure(f); } catch { }
                return;
            }
            // 窗体自身底色裁到边框内沿（内缩 1px、半径同步减 1），避免 GDI Region 的硬边
            // 比分层抗锯齿边框多出半个像素，在四个圆角外露出底色小白点。
            ApplyRegionShape(f, Math.Max(1, WindowRadius - 1), 1);
            try { WindowFrameLayer.Ensure(f); } catch { }
        }

        public static void DrawWindowFrame(Graphics g, int width, int height)
        {
            if (g == null || width <= 3 || height <= 3) return;
            SmoothingMode old = g.SmoothingMode;
            PixelOffsetMode oldPx = g.PixelOffsetMode;
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // GDI+ 抗锯齿默认按整数像素中心取样，整数坐标的路径会摊成两行半透明；
                // 用 Half 把路径对齐到像素边界，1px 边框才能在四边都实打实压在最外沿。
                g.PixelOffsetMode = PixelOffsetMode.Half;
                // 用“外圆角填边框色 + 内圆角填底色”的方式画最外圈 1px 边框：
                // 外轮廓正好压住窗口最外沿，四边与四角完全同心，不再在左/上多出一圈底色白边。
                int rad = WindowRadius;
                int inRad = Math.Max(1, rad - 1);
                using (GraphicsPath outer = Round(new Rectangle(0, 0, width, height), rad))
                using (GraphicsPath inner = Round(new Rectangle(1, 1, width - 2, height - 2), inRad))
                using (GraphicsPath ring = new GraphicsPath(FillMode.Alternate))
                using (SolidBrush borderBrush = new SolidBrush(Border))
                {
                    // 只填充最外圈 1px 边框环，不覆盖窗体内部底色：
                    // 有些弹窗（剪切板弹层、分类管理等）本身是 Card 白底，整面填 Bg 会把卡片/按钮衬出白块。
                    ring.AddPath(outer, false);
                    ring.AddPath(inner, false);
                    g.FillPath(borderBrush, ring);
                }
            }
            finally { g.SmoothingMode = old; g.PixelOffsetMode = oldPx; }
        }

        public static void ApplyRegion(Form f, int rad)
        {
            ApplyRegionShape(f, rad, 0);
        }

        static void ApplyRegionShape(Form f, int rad, int inset)
        {
            if (f == null || f.IsDisposed) return;
            Rectangle rc = f.ClientRectangle;
            if (inset > 0) rc = new Rectangle(inset, inset, rc.Width - inset * 2, rc.Height - inset * 2);
            if (rc.Width <= 0 || rc.Height <= 0) return;
            int key = (rc.Width << 16) | (rc.Height & 0xFFFF);
            int old;
            if (_regionKeys.TryGetValue(f.Handle, out old) && old == key) return;
            // HWND 会被系统复用：字典只增不减久了会变大，且新窗口拿到旧 HWND 会命中旧 key
            if (_regionKeys.Count > 256) _regionKeys.Clear();
            _regionKeys[f.Handle] = key;
            using (GraphicsPath p = Round(rc, rad))
            {
                Region nr = new Region(p);
                Region or = f.Region;
                f.Region = nr;
                if (or != null) or.Dispose();
            }
        }
        // 给普通控件（TextBox 等）套圆角 Region：圆角容器里塞矩形控件，四个角会露出直角
        static readonly System.Collections.Generic.Dictionary<IntPtr, int> _ctlKeys = new System.Collections.Generic.Dictionary<IntPtr, int>();

        public static void RoundControl(Control c, int rad)
        {
            if (c == null || c.IsDisposed) return;
            Rectangle rc = c.ClientRectangle;
            if (rc.Width <= 0 || rc.Height <= 0) return;
            int key = (rc.Width << 16) | (rc.Height & 0xFFFF);
            int old;
            if (_ctlKeys.TryGetValue(c.Handle, out old) && old == key) return;
            // 同上：控件句柄也会复用，超过上限就整体清一次（下次绘制会自动重套）
            if (_ctlKeys.Count > 512) _ctlKeys.Clear();
            _ctlKeys[c.Handle] = key;
            using (GraphicsPath p = Round(rc, rad))
            {
                Region nr = new Region(p);
                Region or = c.Region;
                c.Region = nr;
                if (or != null) or.Dispose();
            }
        }
        public static void FillRound(Graphics g, Rectangle r, int rad, Color c)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        public static void StrokeRound(Graphics g, Rectangle r, int rad, Color c)
        {
            if (g == null || r.Width <= 0 || r.Height <= 0) return;
            SmoothingMode oldSm = g.SmoothingMode;
            PixelOffsetMode oldPx = g.PixelOffsetMode;
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                if (r.Width <= 2 || r.Height <= 2)
                {
                    using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r);
                    return;
                }
                // 用外圆减内圆的 1px 环来描边，替代 Pen.DrawPath：
                // DrawPath 的 1px 笔会以路径为中心向外/向内各摊半个像素，落在控件边缘时被裁掉一半，
                // 看起来就像右/下边发淡或缩进去了 1px；环填充完全落在给定矩形内，四边一致。
                int outerRad = Math.Max(1, rad);
                using (GraphicsPath outer = Round(r, outerRad))
                using (GraphicsPath inner = Round(new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), Math.Max(0, rad - 1)))
                using (GraphicsPath ring = new GraphicsPath(FillMode.Alternate))
                using (SolidBrush b = new SolidBrush(c))
                {
                    ring.AddPath(outer, false);
                    ring.AddPath(inner, false);
                    g.FillPath(b, ring);
                }
            }
            finally
            {
                g.SmoothingMode = oldSm;
                g.PixelOffsetMode = oldPx;
            }
        }

        public static void Txt(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags fl)
        {
            TextRenderer.DrawText(g, s, f, r, c, fl);
        }

        public const TextFormatFlags LeftMid = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        public const TextFormatFlags CenterMid = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
    }
}

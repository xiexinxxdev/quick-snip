using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 拖动时跟随光标的提示：最多三张卡真实叠放，前卡显示标题，底部左侧条数、右侧目标。
    /// 用 UpdateLayeredWindow + 32bpp 预乘 alpha 做真正的半透明（卡片外完全透明）。
    /// 文字用 GDI+ 抗锯齿绘制，避免 TextRenderer 在分层窗口上产生“花字”。
    /// </summary>
    sealed class DragStack : Form
    {
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_LAYERED = 0x00080000;
        const int ULW_ALPHA = 0x00000002;
        const int DIB_RGB_COLORS = 0;

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int CX, CY; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey,
            ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hDC, ref BITMAPINFOHEADER bmi,
            int usage, out IntPtr bits, IntPtr hSection, int offset);

        static DragStack cur;

        readonly Timer follow;
        readonly List<Snippet> items = new List<Snippet>();
        readonly List<SiteItem> sites = new List<SiteItem>();
        bool sitesStack;
        string target = "";
        string groupTitle;
        int groupCount;
        int groupW;
        int groupH;
        bool sizedGhost;
        int ghostW, ghostH;
        string ghostSub = "";

        const int CardW = 320;
        const int CardH = 72;
        const int Step = 8;

        Bitmap canvas;
        bool dirty;
        IntPtr memDC, dib, dibBits, oldBmp;
        int dibW, dibH;

        DragStack()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;

            follow = new Timer();
            follow.Interval = 25;
            follow.Tick += delegate { Follow(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED;
                return cp;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        public static void ShowFor(List<Snippet> list)
        {
            if (list == null || list.Count == 0) { HideTip(); return; }
            HideTip();
            cur = new DragStack();
            cur.items.AddRange(list);
            cur.ResizeToFit();
            Point pos = cur.DesiredLocation();
            cur.Bounds = new Rectangle(pos, cur.Size);
            cur.Show();
            cur.Render();
            cur.follow.Start();
        }

        // 网址快贴多选拖动：与文本快贴片段列表一致的多张卡叠加幽灵
        public static void ShowForSites(List<SiteItem> list, int width, int height)
        {
            if (list == null || list.Count == 0) { HideTip(); return; }
            HideTip();
            cur = new DragStack();
            cur.sites.AddRange(list);
            cur.sitesStack = true;
            cur.ghostW = Math.Max(24, width);
            cur.ghostH = Math.Max(24, height);
            cur.ResizeToFit();
            Point pos = cur.DesiredLocation();
            cur.Bounds = new Rectangle(pos, cur.Size);
            cur.Show();
            cur.Render();
            cur.follow.Start();
        }

        public static void ShowGroup(string title, int count)
        {
            ShowGroup(title, count, 0);
        }

        public static void ShowGroup(string title, int count, int width) { ShowGroup(title, count, width, 0); }
        public static void ShowGroup(string title, int count, int width, int height)
        {
            HideTip();
            cur = new DragStack();
            cur.groupTitle = title ?? "";
            cur.groupCount = count;
            cur.groupW = width;
            cur.groupH = height > 0 ? height : Theme.Px(CardH);
            cur.target = "";
            cur.ResizeToFit();
            Point pos = cur.DesiredLocation();
            cur.Bounds = new Rectangle(pos, cur.Size);
            cur.Show();
            cur.Render();
            cur.follow.Start();
        }

        public static void ShowLocked(string title)
        {
            HideTip();
            cur = new DragStack();
            cur.groupTitle = title ?? "";
            cur.groupCount = -1;
            cur.target = "";
            cur.ResizeToFit();
            Point pos = cur.DesiredLocation();
            cur.Bounds = new Rectangle(pos, cur.Size);
            cur.Show();
            cur.Render();
            cur.follow.Start();
        }

        public static void ShowSized(string title, string subtitle, int width, int height)
        {
            HideTip();
            cur = new DragStack();
            cur.groupTitle = title ?? "";
            cur.groupCount = -2;
            cur.target = "";
            cur.sizedGhost = true;
            cur.ghostW = Math.Max(24, width);
            cur.ghostH = Math.Max(24, height);
            cur.ghostSub = subtitle ?? "";
            cur.ResizeToFit();
            Point pos = cur.DesiredLocation();
            cur.Bounds = new Rectangle(pos, cur.Size);
            cur.Show();
            cur.Render();
            cur.follow.Start();
        }

        public static void SetTarget(string text)
        {
            if (cur == null || cur.IsDisposed) return;
            if (cur.target == text) return;
            cur.target = text ?? "";
            cur.Render();
        }

        public static void HideTip()
        {
            if (cur == null) return;
            cur.follow.Stop();
            if (cur.canvas != null) { cur.canvas.Dispose(); cur.canvas = null; }
            if (!cur.IsDisposed) cur.Hide();
            cur.Dispose();
            cur = null;
        }

        void ResizeToFit()
        {
            int n = groupTitle != null ? 1 : Math.Min(3, items.Count);
            if (sitesStack)
            {
                int sn = Math.Min(3, sites.Count);
                Size = new Size(ghostW + Theme.Px(Step * (sn - 1)) + 4, ghostH + Theme.Px(Step * (sn - 1)) + 4);
            }
            else if (sizedGhost) Size = new Size(ghostW + 4, ghostH + 4);
            else if (groupTitle != null && groupW > 0) Size = new Size(groupW + 4, (groupH > 0 ? groupH : Theme.Px(CardH)) + 4);
            else Size = new Size(Theme.Px(CardW + Step * (n - 1) + 4), Theme.Px(CardH + Step * (n - 1) + 4));
        }

        Point DesiredLocation()
        {
            Point p = Cursor.Position;
            int x = p.X + Theme.Px(18);
            int y = p.Y + Theme.Px(18);
            Rectangle wa = Screen.FromPoint(p).WorkingArea;
            if (x + Width > wa.Right) x = p.X - Width - Theme.Px(12);
            if (y + Height > wa.Bottom) y = p.Y - Height - Theme.Px(12);
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            return new Point(x, y);
        }

        void Follow()
        {
            if (IsDisposed) return;
            Bounds = new Rectangle(DesiredLocation(), Size);
            Push();
        }

        void Render()
        {
            if (canvas == null || canvas.Width != Width || canvas.Height != Height)
            {
                if (canvas != null) canvas.Dispose();
                canvas = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            }
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.Transparent);
                DrawTo(g);
            }
            Premultiply();     // 78% 不透明 + 预乘，UpdateLayeredWindow 才能正确混合
            dirty = true;
            if (IsHandleCreated) Push();
        }

        void Premultiply()
        {
            BitmapData bd = canvas.LockBits(new Rectangle(0, 0, canvas.Width, canvas.Height),
                ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                unsafe
                {
                    for (int y = 0; y < bd.Height; y++)
                    {
                        byte* row = (byte*)bd.Scan0 + y * bd.Stride;
                        for (int x = 0; x < bd.Width; x++)
                        {
                            byte* p = row + x * 4;
                            int a = p[3] * 200 / 255;          // 0.78
                            p[0] = (byte)(p[0] * a / 255);
                            p[1] = (byte)(p[1] * a / 255);
                            p[2] = (byte)(p[2] * a / 255);
                            p[3] = (byte)a;
                        }
                    }
                }
            }
            finally { canvas.UnlockBits(bd); }
        }

        void Push()
        {
            if (canvas == null || !IsHandleCreated) return;
            EnsureDib();

            if (dirty)
            {
                BitmapData bd = canvas.LockBits(new Rectangle(0, 0, canvas.Width, canvas.Height),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < bd.Height; y++)
                        CopyMemory(dibBits + y * bd.Width * 4, bd.Scan0 + y * bd.Stride, bd.Width * 4);
                }
                finally { canvas.UnlockBits(bd); }
                dirty = false;
            }

            IntPtr screen = GetDC(IntPtr.Zero);
            try
            {
                POINT dst = new POINT(); dst.X = Left; dst.Y = Top;
                SIZE sz = new SIZE(); sz.CX = Width; sz.CY = Height;
                POINT src = new POINT();
                BLENDFUNCTION bf = new BLENDFUNCTION();
                bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = 1;
                UpdateLayeredWindow(Handle, screen, ref dst, ref sz, memDC, ref src, 0, ref bf, ULW_ALPHA);
            }
            finally { ReleaseDC(IntPtr.Zero, screen); }
        }

        /// <summary>DIB 只在尺寸变化时重建；跟随移动只重推同一张位图，不再每帧分配。</summary>
        void EnsureDib()
        {
            if (memDC != IntPtr.Zero && dibW == Width && dibH == Height) return;
            ReleaseDib();
            IntPtr screen = GetDC(IntPtr.Zero);
            memDC = CreateCompatibleDC(screen);
            ReleaseDC(IntPtr.Zero, screen);

            BITMAPINFOHEADER bmi = new BITMAPINFOHEADER();
            bmi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.biWidth = Width;
            bmi.biHeight = -Height;   // top-down
            bmi.biPlanes = 1;
            bmi.biBitCount = 32;
            bmi.biCompression = 0;
            dib = CreateDIBSection(memDC, ref bmi, DIB_RGB_COLORS, out dibBits, IntPtr.Zero, 0);
            oldBmp = SelectObject(memDC, dib);
            dibW = Width; dibH = Height;
            dirty = true;
        }

        void ReleaseDib()
        {
            // 先把选进 DC 的旧位图换回来，再删 DIB：GDI 不允许删除仍被选中的对象
            if (memDC != IntPtr.Zero && oldBmp != IntPtr.Zero) { SelectObject(memDC, oldBmp); oldBmp = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
            if (memDC != IntPtr.Zero) { DeleteDC(memDC); memDC = IntPtr.Zero; }
            dibBits = IntPtr.Zero; dibW = 0; dibH = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (follow != null) { try { follow.Stop(); } catch { } follow.Dispose(); } ReleaseDib(); if (canvas != null) { canvas.Dispose(); canvas = null; } }
            base.Dispose(disposing);
        }

        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        static extern void CopyMemory(IntPtr dst, IntPtr src, int len);

        public void DrawTo(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            if (sizedGhost)
            {
                Rectangle gr = new Rectangle(0, 0, Math.Max(1, ghostW), Math.Max(1, ghostH));
                int rad0 = Theme.Px(ghostH < Theme.Px(44) ? 8 : 12);
                Theme.FillRound(g, gr, rad0, Theme.Card);
                Theme.StrokeRound(g, gr, rad0, Theme.Border);
                int barTop = Math.Min(Theme.Px(8), gr.Height / 4);
                Theme.FillRound(g, new Rectangle(gr.X + Theme.Px(1), gr.Y + barTop, Theme.Px(3), Math.Max(Theme.Px(6), gr.Height - barTop * 2)), Theme.Px(2), Theme.Accent);
                string t0 = groupTitle != null && groupTitle.Length > 0 ? groupTitle : "未命名";
                if (ghostH >= Theme.Px(44) && ghostSub.Length > 0)
                {
                    // 注意：Theme.F 返回的是共享缓存字体，不能 using/Dispose，
                    // 否则下次拖动再用同一字体时 DrawString 会抛 ArgumentException（参数无效）。
                    Font ft = Theme.F(10.5f, FontStyle.Bold);
                    GhostText(g, t0, ft, Theme.Text,
                        new Rectangle(gr.X + Theme.Px(12), gr.Y + Theme.Px(8), gr.Width - Theme.Px(24), Theme.Px(24)));
                    Font fs = Theme.F(8.6f);
                    GhostText(g, ghostSub, fs, Theme.Dim,
                        new Rectangle(gr.X + Theme.Px(12), gr.Y + Theme.Px(34), gr.Width - Theme.Px(24), Theme.Px(20)));
                }
                else
                {
                    Font ft = Theme.F(ghostH < Theme.Px(36) ? 9.2f : 10f, FontStyle.Bold);
                    GhostText(g, t0, ft, Theme.Text,
                        new Rectangle(gr.X + Theme.Px(12), gr.Y, gr.Width - Theme.Px(22), gr.Height));
                }
                return;
            }
            if (sitesStack)
            {
                int sn = Math.Max(1, Math.Min(3, sites.Count));
                int srad = Theme.Px(12);
                for (int i = sn - 1; i >= 0; i--)
                {
                    int x = Theme.Px(Step) * i;
                    int y = Theme.Px(Step) * (sn - 1 - i);
                    Rectangle r = new Rectangle(x, y, Math.Max(1, ghostW), Math.Max(1, ghostH));
                    Color fill = i == 0 ? Theme.Card : Blend(Theme.Card, Theme.Bg, 0.35f + 0.18f * i);
                    Theme.FillRound(g, r, srad, fill);
                    Theme.StrokeRound(g, r, srad, Theme.Border);
                    if (i != 0) continue;

                    int barTop = Math.Min(Theme.Px(10), r.Height / 4);
                    Theme.FillRound(g, new Rectangle(r.X + Theme.Px(1), r.Y + barTop, Theme.Px(3), Math.Max(Theme.Px(6), r.Height - barTop * 2)), Theme.Px(2), Theme.Accent);

                    SiteItem s0 = sites[0];
                    string title = s0 != null ? (s0.Title ?? "") : "";
                    if (title.Length == 0 && s0 != null) title = SitesStore.TitleOf(s0.Url, "");
                    if (title.Length == 0) title = "未命名网址";
                    int titleTop = r.Height < Theme.Px(70) ? Theme.Px(6) : Theme.Px(10);
                    Font ft = Theme.F(10f, FontStyle.Bold);
                    GhostText(g, title, ft, Theme.Text,
                        new Rectangle(r.X + Theme.Px(12), r.Y + titleTop, r.Width - Theme.Px(24), Theme.Px(20)));

                    int ch = Theme.Px(22);
                    string count = "共 " + sites.Count + " 个网址";
                    Font fc = Theme.F(8.6f, FontStyle.Bold);
                    SizeF ts = g.MeasureString(count, fc);
                    int cw = (int)Math.Ceiling(ts.Width) + Theme.Px(18);
                    int bottomGap = r.Height < Theme.Px(70) ? Theme.Px(5) : Theme.Px(9);
                    Rectangle cr = new Rectangle(r.X + Theme.Px(12), r.Bottom - ch - bottomGap, cw, ch);
                    Theme.FillRound(g, cr, Theme.Px(11), Theme.Accent);
                    using (SolidBrush tb = new SolidBrush(Theme.Bg))
                        g.DrawString(count, fc, tb, new PointF(cr.X + Theme.Px(9), cr.Y + (ch - ts.Height) / 2f));

                    if (target.Length > 0)
                    {
                        Font fr = Theme.F(8.6f);
                        using (SolidBrush tb = new SolidBrush(Theme.Accent))
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center,
                            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                            g.DrawString("→ " + target, fr, tb,
                                new RectangleF(cr.Right + Theme.Px(8), cr.Y, r.Right - cr.Right - Theme.Px(20), ch), sf);
                    }
                }
                return;
            }
            int n = groupTitle != null ? 1 : Math.Min(3, items.Count);
            int rad = Theme.Px(12);

            for (int i = n - 1; i >= 0; i--)
            {
                int x = Theme.Px(Step) * i;
                int y = Theme.Px(Step) * (n - 1 - i);
                int rw = (groupTitle != null && groupW > 0) ? groupW : Theme.Px(CardW);
                Rectangle r = new Rectangle(x, y, rw, groupTitle != null && groupH > 0 ? groupH : Theme.Px(CardH));

                Color fill = i == 0 ? Theme.Card : Blend(Theme.Card, Theme.Bg, 0.35f + 0.18f * i);
                Theme.FillRound(g, r, rad, fill);
                Theme.StrokeRound(g, r, rad, Theme.Border);

                if (i != 0) continue;

                Theme.FillRound(g, new Rectangle(r.X + Theme.Px(1), r.Y + Theme.Px(12),
                    Theme.Px(3), r.Height - Theme.Px(24)), Theme.Px(2), Theme.Accent);

                string title;
                if (groupTitle != null)
                {
                    title = groupTitle.Length > 0 ? groupTitle : "未命名分组";
                }
                else
                {
                    Snippet sn = items[0];
                    title = sn != null ? (sn.Title ?? "") : "";
                    if (title.Length == 0) title = "未命名片段";
                }
                Font ft = Theme.F(groupH > 0 && groupH < Theme.Px(62) ? 9.5f : 10.5f, FontStyle.Bold);
                float titleTop = groupH > 0 && groupH < Theme.Px(62) ? Theme.Px(4) : Theme.Px(10);
                using (SolidBrush tb = new SolidBrush(Theme.Text))
                    using (StringFormat sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(title, ft, tb, new RectangleF(r.X + Theme.Px(12), r.Y + titleTop,
                            r.Width - Theme.Px(24), Theme.Px(groupH > 0 && groupH < Theme.Px(62) ? 20 : 26)), sf);

                Rectangle cr;
                int ch = Theme.Px(22);
                if (groupTitle == null)
                {
                    string count = "共 " + items.Count + " 条";
                    Font fc = Theme.F(8.6f, FontStyle.Bold);
                    SizeF ts = g.MeasureString(count, fc);
                    int cw = (int)Math.Ceiling(ts.Width) + Theme.Px(18);
                    cr = new Rectangle(r.X + Theme.Px(12), r.Bottom - ch - Theme.Px(9), cw, ch);
                    Theme.FillRound(g, cr, Theme.Px(11), Theme.Accent);
                    using (SolidBrush tb = new SolidBrush(Theme.Bg))
                        g.DrawString(count, fc, tb, new PointF(cr.X + Theme.Px(9), cr.Y + (ch - ts.Height) / 2f));
                }
                else
                {
                    cr = new Rectangle(r.X + Theme.Px(12), r.Bottom - ch - (groupH > 0 && groupH < Theme.Px(62) ? Theme.Px(3) : Theme.Px(9)), 0, ch);
                }

                string right;
                if (target.Length > 0) right = "→ " + target;
                else if (groupTitle != null) right = groupCount < 0 ? "固定项，不能拖动" : "拖动排序";
                else right = "拖动排序/分组";
                Font fr = Theme.F(8.6f);
                using (SolidBrush tb = new SolidBrush(target.Length > 0 ? Theme.Accent : Theme.Dim2))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center,
                                           Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        g.DrawString(right, fr, tb,
                            new RectangleF(groupTitle != null ? r.X + Theme.Px(12) : cr.Right + Theme.Px(8), cr.Y,
                                           r.Right - (groupTitle != null ? r.X + Theme.Px(12) : cr.Right + Theme.Px(8)) - Theme.Px(12), ch), sf);
            }
        }

        static Color Blend(Color a, Color b, float t)
        {
            if (t < 0) t = 0; if (t > 1) t = 1;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        // 分层窗口的 32bpp 透明位图必须用 GDI+ 抗锯齿文字；
        // TextRenderer 走 GDI/ClearType，会把彩色次像素和错误 alpha 写进位图，叠在卡片上就是“花字”。
        static void GhostText(Graphics g, string text, Font font, Color color, Rectangle rect)
        {
            if (string.IsNullOrEmpty(text) || rect.Width <= 0 || rect.Height <= 0) return;
            text = text.Replace("\r", " ").Replace("\n", " ");
            using (SolidBrush brush = new SolidBrush(color))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, brush, rect, sf);
            }
        }

    }
}
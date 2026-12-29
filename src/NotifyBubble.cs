using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    /// <summary>
    /// 应用内通知气泡：右下角自绘，7 秒自动关闭、不抢焦点，所有提示统一走这里，
    /// 不依赖 Windows 通知开关、RDP 会话或托盘图标状态。
    /// 用 UpdateLayeredWindow + 32bpp 预乘 alpha 做真正的透明背景和圆角，
    /// 不绘制投影，圆角外不再露出窗体底色（避免白边/白底）。
    /// </summary>
    class NotifyBubble : Form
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
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        static extern void CopyMemory(IntPtr dst, IntPtr src, int len);

        static NotifyBubble current;
        static readonly System.Collections.Generic.Queue<string> pending = new System.Collections.Generic.Queue<string>();
        static Timer pump;
        const int MaxPending = 4;
        const int HoldMs = 7000;
        readonly string message;
        readonly Timer closeTimer;
        readonly int cardW, cardH, radius, padL, padT;
        int remainMs = HoldMs;
        int startedAt;
        bool hovering;
        bool finished;
        Bitmap canvas;
        IntPtr memDC, dib, dibBits, oldBmp;
        int dibW, dibH;

        public static void Show(string msg)
        {
            msg = msg ?? "";
            if (current != null && !current.IsDisposed && !current.finished)
            {
                // 同一条提示正在显示：只重置计时，不再叠一个气泡；等待队列中的相同提示也去重。
                if (current.message == msg) { current.Restart(); return; }
                if (pending.Contains(msg)) return;
                if (pending.Count >= MaxPending)
                {
                    string[] keep = pending.ToArray();
                    pending.Clear();
                    for (int i = 1; i < keep.Length; i++) pending.Enqueue(keep[i]);
                }
                pending.Enqueue(msg);
                return;
            }
            ShowNow(msg);
        }

        static void ShowNow(string msg)
        {
            current = new NotifyBubble(msg);
            current.ShowBubble();
        }

        void Restart()
        {
            remainMs = HoldMs;
            startedAt = Environment.TickCount;
            if (hovering) return;
            closeTimer.Stop();
            closeTimer.Interval = HoldMs;
            closeTimer.Start();
        }

        void Finish()
        {
            if (finished) return;
            finished = true;
            try { closeTimer.Stop(); } catch { }
            Close();
        }

        static void PumpNext()
        {
            if (pending.Count == 0) return;
            if (pump == null)
            {
                pump = new Timer { Interval = 1 };
                pump.Tick += delegate
                {
                    pump.Stop();
                    if (current == null || current.IsDisposed || current.finished)
                    {
                        if (pending.Count > 0) ShowNow(pending.Dequeue());
                    }
                };
            }
            pump.Stop();
            pump.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (ReferenceEquals(current, this))
            {
                current = null;
                // 等旧气泡的关闭流程完全返回后再拉下一条，避免在 FormClosed 里重入 Show。
                PumpNext();
            }
        }

        public NotifyBubble(string msg)
        {
            message = msg ?? "";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Font = Theme.F(9.4f);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            cardW = Theme.Px(380);
            radius = Theme.Px(12);
            // 只留 2px 抗锯齿安全边距，不绘制投影也不为投影扩大透明画布。
            int pad = Theme.Px(2);
            padL = pad;
            padT = pad;
            int padR = pad;
            int padB = pad;

            Font f = Theme.F(9.4f);
            SizeF measured = MeasureMessage(message, f, Math.Max(1f, cardW - Theme.Px(50)));
            cardH = Math.Max(Theme.Px(68), (int)Math.Ceiling(measured.Height) + Theme.Px(56));
            ClientSize = new Size(cardW + padL + padR, cardH + padT + padB);

            closeTimer = new Timer { Interval = HoldMs };
            closeTimer.Tick += delegate { closeTimer.Stop(); Finish(); };
            MouseDown += delegate { Finish(); };
            MouseEnter += delegate
            {
                if (finished || hovering) return;
                hovering = true;
                closeTimer.Stop();
                int elapsed = unchecked(Environment.TickCount - startedAt);
                remainMs = Math.Max(0, remainMs - elapsed);
            };
            MouseLeave += delegate
            {
                if (finished || !hovering) return;
                hovering = false;
                if (remainMs <= 0) { Finish(); return; }
                startedAt = Environment.TickCount;
                closeTimer.Interval = Math.Max(1, remainMs);
                closeTimer.Start();
            };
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

        void ShowBubble()
        {
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            // 卡片距工作区右下角 16px；画布只保留抗锯齿安全边距。
            Location = new Point(area.Right - Theme.Px(16) - cardW - padL,
                                 area.Bottom - Theme.Px(16) - cardH - padT);
            Show();
            Render();
            remainMs = HoldMs;
            startedAt = Environment.TickCount;
            if (ClientRectangle.Contains(PointToClient(Cursor.Position)))
            {
                hovering = true;
            }
            else
            {
                closeTimer.Interval = HoldMs;
                closeTimer.Start();
            }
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
            Premultiply();
            Push();
        }

        void DrawTo(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Rectangle card = new Rectangle(padL, padT, cardW, cardH);

            // 不绘制投影：卡片外其余区域保持完全透明。
            Theme.FillRound(g, card, radius, Theme.Card);
            // 浅色主题用半透明深色细边替代原来的亮灰描边，避免深色背景上的一圈白边。
            if (Theme.IsLight) Theme.StrokeRound(g, card, radius, Color.FromArgb(42, 0, 0, 0));
            else Theme.StrokeRound(g, card, radius, Theme.Border);

            int barTop = Theme.Px(14);
            int barH = Math.Max(Theme.Px(8), cardH - barTop * 2);
            Theme.FillRound(g, new Rectangle(card.X + Theme.Px(10), card.Y + barTop, Theme.Px(3), barH), Theme.Px(2), Theme.Accent);

            // 分层窗口是 32bpp 透明画布，不能走 TextRenderer / ClearType（会画出彩边和重影）；
            // 文本统一改用 GDI+ 灰度抗锯齿绘制，再预乘 alpha 推到分层窗口。
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            // Theme.F 返回全局缓存字体，不能放进 using 释放；否则第二条气泡会拿到已释放字体。
            Font titleFont = Theme.F(9.6f, FontStyle.Bold);
            using (StringFormat sf = new StringFormat())
            using (SolidBrush br = new SolidBrush(Theme.Text))
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString("快贴", titleFont, br,
                    new RectangleF(card.X + Theme.Px(24), card.Y + Theme.Px(11), card.Width - Theme.Px(72), Theme.Px(22)), sf);
            }

            Font closeFont = Theme.F(10f);
            using (StringFormat sf = new StringFormat())
            using (SolidBrush br = new SolidBrush(Theme.Dim2))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString("×", closeFont, br,
                    new RectangleF(card.Right - Theme.Px(36), card.Y + Theme.Px(10), Theme.Px(22), Theme.Px(22)), sf);
            }

            Font msgFont = Theme.F(9.4f);
            using (StringFormat sf = MakeMessageFormat())
            using (SolidBrush br = new SolidBrush(Theme.Dim))
            {
                RectangleF tr = new RectangleF(card.X + Theme.Px(24), card.Y + Theme.Px(35),
                    Math.Max(1f, cardW - Theme.Px(48)), Math.Max(1f, cardH - Theme.Px(44)));
                g.DrawString(message, msgFont, br, tr, sf);
            }
        }

        static StringFormat MakeMessageFormat()
        {
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Near;
            sf.LineAlignment = StringAlignment.Near;
            sf.Trimming = StringTrimming.Word;
            return sf;
        }

        static SizeF MeasureMessage(string text, Font font, float maxWidth)
        {
            using (Bitmap probe = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(probe))
            using (StringFormat sf = MakeMessageFormat())
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                return g.MeasureString(text ?? "", font, new SizeF(Math.Max(1f, maxWidth), 100000f), sf);
            }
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
                            int a = p[3];
                            p[0] = (byte)(p[0] * a / 255);
                            p[1] = (byte)(p[1] * a / 255);
                            p[2] = (byte)(p[2] * a / 255);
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

            BitmapData bd = canvas.LockBits(new Rectangle(0, 0, canvas.Width, canvas.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < bd.Height; y++)
                    CopyMemory(dibBits + y * bd.Width * 4, bd.Scan0 + y * bd.Stride, bd.Width * 4);
            }
            finally { canvas.UnlockBits(bd); }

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
        }

        void ReleaseDib()
        {
            if (memDC != IntPtr.Zero && oldBmp != IntPtr.Zero) { SelectObject(memDC, oldBmp); oldBmp = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { DeleteObject(dib); dib = IntPtr.Zero; }
            if (memDC != IntPtr.Zero) { DeleteDC(memDC); memDC = IntPtr.Zero; }
            dibBits = IntPtr.Zero; dibW = 0; dibH = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (closeTimer != null) { try { closeTimer.Stop(); } catch { } closeTimer.Dispose(); }
                ReleaseDib();
                if (canvas != null) { canvas.Dispose(); canvas = null; }
            }
            base.Dispose(disposing);
        }
    }
}

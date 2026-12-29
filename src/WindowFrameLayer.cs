using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    // 透明圆角描边层：Win10 的 SetWindowRgn 只能裁出硬边（圆角有锯齿）。
    // 在每个无边框顶层窗体上方叠一个透明的分层窗口，只画最外面 3px 的圆角底色和边框，
    // 外轮廓用 32bpp 预乘 alpha 做抗锯齿，中间完全透明并让鼠标穿透。
    class WindowFrameLayer : Form
    {
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_LAYERED = 0x00080000;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int ULW_ALPHA = 0x00000002;
        const int DIB_RGB_COLORS = 0;
        const int WM_NCHITTEST = 0x0084;
        const int HTTRANSPARENT = -1;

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

        static readonly Dictionary<Form, WindowFrameLayer> layers = new Dictionary<Form, WindowFrameLayer>();

        /// <summary>主题/DPI 等外观变化后让所有已存在的描边层重新按当前 Theme 渲染并推送。</summary>
        public static void RefreshAll()
        {
            if (layers.Count == 0) return;
            List<Form> targets = new List<Form>(layers.Keys);
            for (int i = 0; i < targets.Count; i++)
            {
                WindowFrameLayer layer;
                if (!layers.TryGetValue(targets[i], out layer) || layer == null || layer.IsDisposed) continue;
                try { layer.Sync(); } catch { }
            }
        }

        readonly Form target;
        Bitmap canvas;
        IntPtr memDC, dib, dibBits, oldBmp;
        int dibW, dibH;
        Color lastBorder;
        Color lastBackColor;
        int lastRadius;

        static readonly HashSet<Form> waiting = new HashSet<Form>();

        public static void Ensure(Form f)
        {
            if (f == null || f.IsDisposed || !f.TopLevel) return;
            if (f.FormBorderStyle != FormBorderStyle.None) return;
            if (!f.IsHandleCreated) return;
            if (f.Region == null || f.WindowState == FormWindowState.Maximized)
            {
                // 最大化（铺满工作区、无圆角 Region）时只把已有的描边层收起来，不再新建；
                // 还原普通窗口后 ApplyWindowRegion 会重新调用这里把描边层显示出来。
                WindowFrameLayer existing;
                if (layers.TryGetValue(f, out existing) && existing != null && !existing.IsDisposed)
                {
                    try { existing.Sync(); } catch { }
                }
                return;
            }
            if (!f.Visible)
            {
                // 窗体还没显示时只挂监听，等真正可见再建分层窗。
                // 构造阶段提前创建会拖慢启动，而且隐藏窗体本来也看不到边框层。
                if (!waiting.Add(f)) return;
                EventHandler onVisible = null;
                onVisible = delegate
                {
                    if (f.IsDisposed || !f.Visible || !f.IsHandleCreated) return;
                    f.VisibleChanged -= onVisible;
                    waiting.Remove(f);
                    Ensure(f);
                };
                f.VisibleChanged += onVisible;
                f.Disposed += delegate { waiting.Remove(f); };
                return;
            }

            WindowFrameLayer layer;
            if (!layers.TryGetValue(f, out layer) || layer == null || layer.IsDisposed)
            {
                layer = new WindowFrameLayer(f);
                layers[f] = layer;
            }
            layer.Sync();
        }

        WindowFrameLayer(Form f)
        {
            target = f;
            Owner = f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = false;
            TabStop = false;
            Name = "WindowFrameLayer";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            f.Shown += delegate { Sync(); };
            f.Move += delegate { Sync(); };
            f.Resize += delegate { Sync(); };
            f.VisibleChanged += delegate { Sync(); };
            f.FormClosed += delegate { Close(); };
            f.Disposed += delegate { try { if (!IsDisposed) Close(); } catch { } };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = new IntPtr(HTTRANSPARENT);
                return;
            }
            base.WndProc(ref m);
        }

        public void Sync()
        {
            if (target == null || target.IsDisposed || IsDisposed) return;
            if (!target.Visible || target.WindowState == FormWindowState.Minimized
                || target.WindowState == FormWindowState.Maximized || target.Region == null)
            {
                if (Visible) Hide();
                return;
            }
            Rectangle b = target.Bounds;
            if (b.Width <= 4 || b.Height <= 4) return;

            bool redraw = canvas == null || canvas.Width != b.Width || canvas.Height != b.Height
                || lastBorder != Theme.Border || lastRadius != Theme.WindowRadius
                || lastBackColor != target.BackColor;
            if (redraw) Render(b.Width, b.Height);
            if (Bounds != b) Bounds = b;
            if (!Visible) Show();
            Push();
        }

        void Render(int w, int h)
        {
            if (canvas != null) { canvas.Dispose(); canvas = null; }
            int radius = Theme.WindowRadius;
            int inRadius = Math.Max(1, radius - 1);
            canvas = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                // 分层窗只画最外圈 1px 边框，内侧保持透明，由窗体自身绘制真实底色。
                // 之前在内侧再铺 2px Theme.Bg，白底弹窗（剪切板、分类管理、提示框等）会把
                // 这圈浅灰露成一条灰线；现在内沿由窗体自身圆角 Region 贴合，也就不会露白边。
                using (GraphicsPath outer = Theme.Round(new Rectangle(0, 0, w, h), radius))
                using (GraphicsPath edgeInner = Theme.Round(new Rectangle(1, 1, w - 2, h - 2), inRadius))
                using (GraphicsPath edgeDeep = Theme.Round(new Rectangle(3, 3, w - 6, h - 6), Math.Max(1, radius - 3)))
                using (GraphicsPath borderRing = new GraphicsPath(FillMode.Alternate))
                using (GraphicsPath innerBand = new GraphicsPath(FillMode.Alternate))
                using (SolidBrush borderBrush = new SolidBrush(Theme.Border))
                using (SolidBrush bgBrush = new SolidBrush(target.BackColor))
                {
                    // 先把外圈 3px 整个铺上宿主底色，再画边框环：底色必须垫在边框环下面，
                    // 否则边框环内侧抗锯齿像素会直接和桌面背景混色（白底露白弧、深色底/黑色模式露黑弧）。
                    // 用 target.BackColor 而不是固定 Theme.Bg，白底弹窗不会露灰线；内部保持透明不挡控件。
                    innerBand.AddPath(outer, false);
                    innerBand.AddPath(edgeDeep, false);
                    g.FillPath(bgBrush, innerBand);

                    borderRing.AddPath(outer, false);
                    borderRing.AddPath(edgeInner, false);
                    g.FillPath(borderBrush, borderRing);
                }
            }
            Premultiply();
            lastBorder = Theme.Border;
            lastBackColor = target.BackColor;
            lastRadius = radius;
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
            bmi.biHeight = -Height;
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

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Form key = target;
            WindowFrameLayer cur;
            if (key != null && layers.TryGetValue(key, out cur) && ReferenceEquals(cur, this)) layers.Remove(key);
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleaseDib();
                if (canvas != null) { canvas.Dispose(); canvas = null; }
            }
            base.Dispose(disposing);
        }
    }
}

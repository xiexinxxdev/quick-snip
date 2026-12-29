using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace QuickSnip
{
    internal static class Win
    {
        public const int WM_HOTKEY = 0x0312;
        public const int WM_NCHITTEST = 0x0084;
        public const int HTCAPTION = 2;

        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8;
        public const int INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion U; }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL; public ushort wParamH; }

        [StructLayout(LayoutKind.Sequential)]
        public struct GUITHREADINFO
        {
            public int cbSize;
            public uint flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [DllImport("user32.dll", EntryPoint = "RegisterHotKey")] static extern bool RegisterHotKeyRaw(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        /// <summary>按住热键时不让系统连发（否则按住 Alt+V 会反复开关面板、按住片段热键会连续插入）。</summary>
        public const uint MOD_NOREPEAT = 0x4000;

        public static bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk)
        {
            return RegisterHotKeyRaw(hWnd, id, fsModifiers | MOD_NOREPEAT, vk);
        }
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr hWnd);
        [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetFocus();

        [DllImport("user32.dll", EntryPoint = "SetFocus")]
        static extern IntPtr SetFocusNative(IntPtr hWnd);

        /// <summary>把键盘焦点还给本进程里的某个控件（粘贴回自己的窗口时用）。</summary>
        public static bool SetFocusTo(IntPtr h)
        {
            if (h == IntPtr.Zero || !IsWindow(h)) return false;
            try
            {
                // SetFocus 返回的是“原来的焦点窗口”，没有焦点时是 0 —— 不能用它判断成败，
                // 直接回读 GetFocus 看是不是真的切过去了。
                SetFocusNative(h);
                return GetFocus() == h;
            }
            catch { return false; }
        }
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT pt);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadImage(IntPtr hinst, string name, uint type, int cx, int cy, uint fuLoad);

        /// <summary>从 .ico 文件里精确取指定尺寸的那一帧（比 new Icon(path,w,h) 可靠）。</summary>
        public static System.Drawing.Icon LoadIconFile(string path, int size)
        {
            try
            {
                IntPtr h = LoadImage(IntPtr.Zero, path, 1 /*IMAGE_ICON*/, size, size, 0x0010 /*LR_LOADFROMFILE*/);
                if (h == IntPtr.Zero) return null;
                try
                {
                    using (System.Drawing.Icon tmp = System.Drawing.Icon.FromHandle(h)) return (System.Drawing.Icon)tmp.Clone();
                }
                finally { DestroyIcon(h); }
            }
            catch { return null; }
        }

        [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO info);
        public delegate void WinEventProc(IntPtr hHook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        /// <summary>左键物理按下状态。失活事件发生在鼠标消息派发前，Control.MouseButtons 此时可能还是 None，需用异步键状态。</summary>
        public static bool IsLeftMouseDown() { return (GetAsyncKeyState(0x01) & 0x8000) != 0; }
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(int idAttach, int idAttachTo, bool fAttach);
        [DllImport("kernel32.dll")] public static extern int GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);
        [DllImport("user32.dll")] public static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, StringBuilder lParam);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern uint RegisterWindowMessage(string lpString);
        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);
        [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int value);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();

        public static void EnableDpi()
        {
            // manifest 已声明 System DPI Aware；这里的调用用于老系统或缺少 manifest 时的兜底。
            try { if (SetProcessDpiAwareness(1) != 0) SetProcessDPIAware(); }
            catch (DllNotFoundException) { try { SetProcessDPIAware(); } catch { } }
            catch (EntryPointNotFoundException) { try { SetProcessDPIAware(); } catch { } }
            catch { try { SetProcessDPIAware(); } catch { } }
        }

        public static float DetectScale()
        {
            float dpi = 0f;
            try { dpi = GetDpiForSystem(); }
            catch { }
            if (dpi <= 0f)
            {
                try
                {
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
                        dpi = g.DpiX;
                }
                catch { dpi = 96f; }
            }
            if (dpi <= 0f) dpi = 96f;
            return dpi / 96f;
        }

        public static void ForceForeground(IntPtr h)
        {
            if (h == IntPtr.Zero || !IsWindow(h)) return;
            if (IsIconic(h)) ShowWindow(h, 9 /*SW_RESTORE*/);
            int pid;
            int targetThread = GetWindowThreadProcessId(h, out pid);
            IntPtr fg = GetForegroundWindow();
            int fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out pid);
            int curThread = GetCurrentThreadId();
            bool a1 = false, a2 = false;
            try
            {
                // 关键：先把自己的输入队列挂到当前前台线程上，才允许抢焦点
                if (fgThread != 0 && fgThread != curThread) a1 = AttachThreadInput(curThread, fgThread, true);
                if (targetThread != 0 && targetThread != curThread) a2 = AttachThreadInput(curThread, targetThread, true);
                BringWindowToTop(h);
                SetForegroundWindow(h);
                SetActiveWindow(h);
            }
            finally
            {
                if (a2) AttachThreadInput(curThread, targetThread, false);
                if (a1) AttachThreadInput(curThread, fgThread, false);
            }
        }

        /// <summary>
        /// 非模态弹层（下拉、历史列表）关掉之后，把前台和焦点还给我们自己的窗口。
        /// 这类弹层是独立的顶层窗口：用户在弹层里点中一项时，弹层随即销毁，
        /// 系统有时会把前台交给鼠标位置下面的别的程序，主窗就沉到最底层、
        /// 看起来像被最小化了。等这一轮消息处理完再抢回来，才不会和系统的
        /// 激活流程打架。
        /// </summary>
        public static void RestoreAppWindow(Form owner)
        {
            if (owner == null || owner.IsDisposed || !owner.Visible) return;
            try
            {
                if (owner.WindowState == FormWindowState.Minimized)
                    owner.WindowState = FormWindowState.Normal;
                ForceForeground(owner.Handle);
                owner.Activate();
            }
            catch { }
        }

        /// <summary>把前台切到 target，并在 timeoutMs 内确认成功。</summary>
        public static bool EnsureForeground(IntPtr target, int timeoutMs)
        {
            if (target == IntPtr.Zero || !IsWindow(target)) return false;
            int waited = 0;
            while (true)
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == target) return true;
                if (fg != IntPtr.Zero && GetAncestor(fg, 2 /*GA_ROOT*/) == target) return true;

                // 1) 未公开但极有效：切到该窗口（等同于 Alt+Tab 选它）
                try { SwitchToThisWindow(target, true); } catch { }
                // 2) 常规的强制前台（内部已挂 AttachThreadInput）
                ForceForeground(target);
                // 3) 让本线程把挂起的激活/焦点消息消化掉，否则 SetForegroundWindow 会被静默拒绝
                Application.DoEvents();
                Thread.Sleep(50);
                Application.DoEvents();

                waited += 50;
                if (waited >= timeoutMs) break;
            }
            IntPtr now = GetForegroundWindow();
            return now == target || (now != IntPtr.Zero && GetAncestor(now, 2) == target);
        }

        /// <summary>目标窗口所在线程当前真正持有键盘焦点的子窗口（0 表示无法取得）。</summary>
        public static IntPtr FocusWindowOf(IntPtr topLevel)
        {
            try
            {
                int pid;
                uint tid = (uint)GetWindowThreadProcessId(topLevel, out pid);
                GUITHREADINFO gi = new GUITHREADINFO();
                gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (GetGUIThreadInfo(tid, ref gi)) return gi.hwndFocus;
            }
            catch { }
            return IntPtr.Zero;
        }

        /// <summary>焦点是否确实落在目标窗口里（前台窗口正确不代表键盘焦点正确）。</summary>
        public static bool FocusInTarget(IntPtr target)
        {
            IntPtr f = FocusWindowOf(target);
            if (f == IntPtr.Zero) return false;
            IntPtr root = GetAncestor(f, 2 /*GA_ROOT*/);
            return root == target || f == target;
        }

        /// <summary>当前真正拥有键盘焦点的顶层窗口（比 GetForegroundWindow 更贴近光标位置）。</summary>
        public static IntPtr FocusedTopLevel()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                int pid;
                uint tid = (uint)GetWindowThreadProcessId(fg, out pid);
                GUITHREADINFO gi = new GUITHREADINFO();
                gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (GetGUIThreadInfo(tid, ref gi) && gi.hwndFocus != IntPtr.Zero)
                {
                    IntPtr root = GetAncestor(gi.hwndFocus, 2 /*GA_ROOT*/);
                    if (root != IntPtr.Zero) return root;
                }
            }
            catch { }
            return fg;
        }

        /// <summary>鼠标指针下的顶层窗口（排除桌面、任务栏）。</summary>
        public static IntPtr WindowUnderCursor()
        {
            try
            {
                POINT p;
                if (!GetCursorPos(out p)) return IntPtr.Zero;
                IntPtr h = WindowFromPoint(p);
                if (h == IntPtr.Zero) return IntPtr.Zero;
                IntPtr root = GetAncestor(h, 2 /*GA_ROOT*/);
                if (root == IntPtr.Zero) return IntPtr.Zero;
                StringBuilder sb = new StringBuilder(64);
                GetClassName(root, sb, sb.Capacity);
                string cn = sb.ToString();
                if (cn == "Progman" || cn == "WorkerW" || cn == "Shell_TrayWnd" || cn == "Shell_SecondaryTrayWnd" || cn == "NotifyIconOverflowWindow")
                    return IntPtr.Zero;
                return root;
            }
            catch { return IntPtr.Zero; }
        }

        /// <summary>该窗口是否属于当前进程（即我们自己的界面）。</summary>
        public static void SetEditMargins(IntPtr h, int left, int right)
        {
            if (h == IntPtr.Zero) return;
            IntPtr margins = (IntPtr)((right << 16) | (left & 0xFFFF));
            SendMessage(h, 0x00D3 /* EM_SETMARGINS */, (IntPtr)0x0003 /* EC_LEFTMARGIN|EC_RIGHTMARGIN */, margins);
        }

        public static bool IsOwnWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            int pid;
            GetWindowThreadProcessId(h, out pid);
            return pid == System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);

        /// <summary>窗口在屏幕上的外框（含标题栏）。</summary>
        public static System.Drawing.Rectangle WindowRect(IntPtr h)
        {
            RECT r;
            if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return System.Drawing.Rectangle.Empty;
            System.Drawing.Rectangle rect = System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            if (rect.Width < 8 || rect.Height < 8) return System.Drawing.Rectangle.Empty;
            return rect;
        }

        /// <summary>截取屏幕上一块矩形（用于"粘贴是否真的产生变化"的自检）。</summary>
        public static System.Drawing.Bitmap GrabRect(System.Drawing.Rectangle r)
        {
            try
            {
                System.Drawing.Rectangle s = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                System.Drawing.Rectangle full = System.Windows.Forms.SystemInformation.VirtualScreen;
                r.Intersect(full);
                if (r.Width < 8 || r.Height < 8) return null;
                System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                    g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(r.Width, r.Height), System.Drawing.CopyPixelOperation.SourceCopy);
                return bmp;
            }
            catch { return null; }
        }

        /// <summary>粗略比较两张同尺寸位图，返回变化像素数（按 4 像素步长抽样，直接扫内存，几十毫秒级）。</summary>
        public static int DiffPixels(System.Drawing.Bitmap a, System.Drawing.Bitmap b)
        {
            if (a == null || b == null) return -1;
            if (a.Width != b.Width || a.Height != b.Height) return -1;
            int diff = 0;
            try
            {
                System.Drawing.Rectangle rect = new System.Drawing.Rectangle(0, 0, a.Width, a.Height);
                System.Drawing.Imaging.BitmapData da = a.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                System.Drawing.Imaging.BitmapData db = b.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    int stride = da.Stride;
                    int bytes = stride * a.Height;
                    byte[] ba = new byte[bytes];
                    byte[] bb = new byte[bytes];
                    System.Runtime.InteropServices.Marshal.Copy(da.Scan0, ba, 0, bytes);
                    System.Runtime.InteropServices.Marshal.Copy(db.Scan0, bb, 0, bytes);
                    for (int y = 0; y < a.Height; y += 4)
                    {
                        int row = y * stride;
                        for (int x = 0; x < a.Width; x += 4)
                        {
                            int o = row + x * 4;
                            if (ba[o] != bb[o] || ba[o + 1] != bb[o + 1] || ba[o + 2] != bb[o + 2]) diff++;
                        }
                    }
                }
                finally { a.UnlockBits(da); b.UnlockBits(db); }
            }
            catch { return -1; }
            return diff;
        }

        /// <summary>给日志用的窗口描述：类名|标题。</summary>
        public static string Describe(IntPtr h)
        {
            if (h == IntPtr.Zero) return "0";
            try
            {
                StringBuilder c = new StringBuilder(128);
                GetClassName(h, c, c.Capacity);
                StringBuilder t = new StringBuilder(256);
                GetWindowText(h, t, t.Capacity);
                return h + " " + c.ToString() + "|" + t.ToString();
            }
            catch { return h.ToString(); }
        }

        public static IntPtr ClipboardOwnerWindow()
        {
            try { return GetClipboardOwner(); } catch { return IntPtr.Zero; }
        }

        static IntPtr RootWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                IntPtr root = GetAncestor(h, 2 /*GA_ROOT*/);
                return root == IntPtr.Zero ? h : root;
            }
            catch { return h; }
        }

        public static string ProcessNameOfWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            try
            {
                int pid = 0;
                GetWindowThreadProcessId(RootWindow(h), out pid);
                if (pid <= 0) return "";
                using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(pid))
                    return p.ProcessName ?? "";
            }
            catch { return ""; }
        }

        public static string WindowTitleOf(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            try
            {
                StringBuilder t = new StringBuilder(512);
                GetWindowText(RootWindow(h), t, t.Capacity);
                return t.ToString();
            }
            catch { return ""; }
        }

        public static System.Drawing.Rectangle MonitorWorkArea()        {
            POINT p;
            GetCursorPos(out p);
            IntPtr mon = MonitorFromPoint(p, 2 /*MONITOR_DEFAULTTONEAREST*/);
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (GetMonitorInfo(mon, ref mi))
                return System.Drawing.Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);
            return Screen.PrimaryScreen.WorkingArea;
        }

        static INPUT Key(ushort vk, ushort scan, uint flags)
        {
            INPUT i = new INPUT();
            i.type = INPUT_KEYBOARD;
            i.U.ki.wVk = vk;
            i.U.ki.wScan = scan;
            i.U.ki.dwFlags = flags;
            return i;
        }

        static void Tap(ushort vk)
        {
            INPUT[] a = new INPUT[] { Key(vk, 0, 0), Key(vk, 0, KEYEVENTF_KEYUP) };
            SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>
        /// 发送 Ctrl+V。分四次 SendInput 并在中间留间隔：
        /// 一次性塞满 4 个事件的批次在 IDE/浏览器里常被判成"同时按下"而丢弃。
        /// 返回是否全部注入成功（0 表示被 UIPI 拦住或参数错误）。
        /// </summary>
        public static bool SendCtrlV()
        {
            int size = Marshal.SizeOf(typeof(INPUT));
            bool all = true;
            all &= SendInput(1, new INPUT[] { Key(0x11, 0, 0) }, size) == 1;
            Thread.Sleep(24);
            all &= SendInput(1, new INPUT[] { Key(0x56, 0, 0) }, size) == 1;
            Thread.Sleep(28);
            all &= SendInput(1, new INPUT[] { Key(0x56, 0, KEYEVENTF_KEYUP) }, size) == 1;
            Thread.Sleep(24);
            all &= SendInput(1, new INPUT[] { Key(0x11, 0, KEYEVENTF_KEYUP) }, size) == 1;
            if (!all) LastInputError = Marshal.GetLastWin32Error();
            return all;
        }

        /// <summary>最近一次 SendInput 失败的错误码（5 = 权限级别不一致被 UIPI 拦截）。</summary>
        public static int LastInputError = 0;

        public static void SendEnter()
        {
            Tap(0x0D);
        }

        public static void SendLeft(int count)
        {
            for (int i = 0; i < count; i++) Tap(0x25);
        }

        /// <summary>Sends text as unicode key events (works in most terminals).</summary>
        /// <summary>当前剪贴板序列号：每次剪贴板内容被写入都会增加，用来区分“仍是上次写入的文本”和“用户又复制了相同文本”。</summary>
        public static uint ClipboardSequence()
        {
            try { return GetClipboardSequenceNumber(); } catch { return 0; }
        }

        public static void SendText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            System.Collections.Generic.List<INPUT> list = new System.Collections.Generic.List<INPUT>(text.Length * 2 + 4);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n') { list.Add(Key(0x0D, 0, 0)); list.Add(Key(0x0D, 0, KEYEVENTF_KEYUP)); continue; }
                if (c == '\t') { list.Add(Key(0x09, 0, 0)); list.Add(Key(0x09, 0, KEYEVENTF_KEYUP)); continue; }
                if (c == '\u001b') continue;
                list.Add(Key(0, c, KEYEVENTF_UNICODE));
                list.Add(Key(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
            }
            if (list.Count == 0) return;
            INPUT[] a = list.ToArray();
            SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(INPUT)));
        }

    }
}



using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace QuickSnip
{
    /// <summary>
    /// 直接调用 Shell_NotifyIcon 的托盘图标（不用 WinForms 的 NotifyIcon）。
    /// 目的：能拿到真实返回值/错误码，排查"图标没出现"这类问题；
    /// 同时不受 NotifyIcon 内部句柄生命周期的影响。
    /// </summary>
    public class TrayIcon : IDisposable
    {
        const uint NIM_ADD = 0;
        const uint NIM_DELETE = 2;
        const uint NIM_SETVERSION = 4;
        const uint NOTIFYICON_VERSION_4 = 4;

        const uint NIF_MESSAGE = 0x01;
        const uint NIF_ICON = 0x02;
        const uint NIF_TIP = 0x04;
        const uint NIF_SHOWTIP = 0x80;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NOTIFYICONDATA
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA data);

        IntPtr hwnd;
        uint id;
        uint cbMsg;
        bool added;

        public bool Added { get { return added; } }
        public int LastError { get; private set; }
        public string LastTip { get; set; }

        public TrayIcon(IntPtr hwnd, uint id, uint callbackMessage)
        {
            this.hwnd = hwnd;
            this.id = id;
            this.cbMsg = callbackMessage;
            LastTip = "快贴";
        }

        NOTIFYICONDATA Blank()
        {
            NOTIFYICONDATA d = new NOTIFYICONDATA();
            d.cbSize = (uint)Marshal.SizeOf(typeof(NOTIFYICONDATA));
            d.hWnd = hwnd;
            d.uID = id;
            return d;
        }

        /// <summary>注册托盘图标；返回是否成功。</summary>
        public bool Add(Icon icon, string tip)
        {
            NOTIFYICONDATA d = Blank();
            d.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
            d.uCallbackMessage = cbMsg;
            d.hIcon = icon == null ? IntPtr.Zero : icon.Handle;
            d.szTip = tip;
            LastTip = tip;
            lastTipText = tip;
            lastIcon = icon;
            LastError = 0;
            added = Shell_NotifyIcon(NIM_ADD, ref d);
            if (!added) LastError = Marshal.GetLastWin32Error();
            if (added)
            {
                // 告诉 shell 用 v4 协议：回调更可靠，图标也更不容易被当成"老旧图标"丢掉
                NOTIFYICONDATA v = Blank();
                v.uVersion = NOTIFYICON_VERSION_4;
                Shell_NotifyIcon(NIM_SETVERSION, ref v);
            }
            return added;
        }



        public void Remove()
        {
            if (!added) return;
            NOTIFYICONDATA d = Blank();
            Shell_NotifyIcon(NIM_DELETE, ref d);
            added = false;
        }

        Icon lastIcon;
        string lastTipText;

        /// <summary>
        /// 重新挂载（删除 + 新增 + v4 协议）。
        /// Win10 有个已知时序问题：Explorer 还没把通知区准备好时 NIM_ADD 会返回成功但图标被静默丢弃，
        /// 过一两秒删掉再加一次通常就出现了；资源管理器重启（TaskbarCreated）后也用它复位。
        /// </summary>
        public bool Refresh()
        {
            Remove();
            System.Threading.Thread.Sleep(60);
            return Add(lastIcon, lastTipText ?? LastTip);
        }

        public void Dispose()
        {
            Remove();
        }
    }
}

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace QuickSnip
{
    /// <summary>
    /// 原生崩溃取证：托管异常有 Application.ThreadException 兜着，但访问违例、栈溢出这类
    /// 发生在 GDI+/user32 里的崩溃会直接把进程带走，日志里什么都不留（用户看到的就是
    /// “窗口突然没了”）。这里挂一个进程级未处理异常过滤器，把异常码、地址、出问题的模块
    /// 写进 crash.log，并尽量导出一份 minidump，供事后用 WinDbg/VS 打开。
    /// </summary>
    internal static class CrashLog
    {
        [StructLayout(LayoutKind.Sequential)]
        struct EXCEPTION_RECORD
        {
            public uint ExceptionCode;
            public uint ExceptionFlags;
            public IntPtr ExceptionRecord;
            public IntPtr ExceptionAddress;
            public uint NumberParameters;
            public IntPtr ExceptionInformation0;
            public IntPtr ExceptionInformation1;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct EXCEPTION_POINTERS
        {
            public IntPtr ExceptionRecord;
            public IntPtr ContextRecord;
        }

        [DllImport("kernel32.dll")]
        static extern IntPtr SetUnhandledExceptionFilter(IntPtr filter);

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentProcessId();

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        [DllImport("dbghelp.dll", SetLastError = true)]
        static extern bool MiniDumpWriteDump(IntPtr hProcess, uint processId, IntPtr hFile,
            uint dumpType, IntPtr exceptionParam, IntPtr userStreamParam, IntPtr callbackParam);

        [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
        static extern int GetModuleFileNameEx(IntPtr hProcess, IntPtr hModule, StringBuilder name, int size);

        [DllImport("kernel32.dll")]
        static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        delegate int FilterDelegate(IntPtr info);

        static FilterDelegate keepAlive;   // 防止委托被 GC
        static int writing;

        public static void Install()
        {
            try
            {
                keepAlive = new FilterDelegate(OnUnhandled);
                SetUnhandledExceptionFilter(Marshal.GetFunctionPointerForDelegate(keepAlive));
            }
            catch (Exception ex) { Log.W("crash filter install fail: " + ex.Message); }
        }

        static int OnUnhandled(IntPtr info)
        {
            if (Interlocked.Exchange(ref writing, 1) == 1) return 1;   // 过滤器中再次崩溃就别递归
            try
            {
                uint code = 0;
                IntPtr addr = IntPtr.Zero;
                if (info != IntPtr.Zero)
                {
                    EXCEPTION_POINTERS p = (EXCEPTION_POINTERS)Marshal.PtrToStructure(info, typeof(EXCEPTION_POINTERS));
                    if (p.ExceptionRecord != IntPtr.Zero)
                    {
                        EXCEPTION_RECORD r = (EXCEPTION_RECORD)Marshal.PtrToStructure(p.ExceptionRecord, typeof(EXCEPTION_RECORD));
                        code = r.ExceptionCode;
                        addr = r.ExceptionAddress;
                    }
                }

                string where = ModuleOf(addr);
                Log.W("NATIVE CRASH code=0x" + code.ToString("X8")
                      + " addr=0x" + addr.ToInt64().ToString("X")
                      + " module=" + where
                      + " thread=" + GetCurrentThreadId());
                Log.W(code == 0xC00000FD
                      ? "NATIVE CRASH: stack overflow (递归太深或栈帧过大)"
                      : "NATIVE CRASH: 已写 crash.log，正在导出 dump");

                WriteDump(info);
            }
            catch { }
            // 继续交给系统（WER 仍会记录），这里只负责留证据
            return 1;
        }

        static string ModuleOf(IntPtr addr)
        {
            try
            {
                IntPtr h = OpenProcess(0x0410 /*VM_READ|QUERY_INFO*/, false, GetCurrentProcessId());
                if (h == IntPtr.Zero) return "?";
                try
                {
                    // 用 EnumProcessModules 找包含该地址的模块
                    IntPtr[] mods = new IntPtr[512];
                    int need;
                    if (!EnumProcessModules(h, mods, mods.Length * IntPtr.Size, out need)) return "?";
                    int count = Math.Min(mods.Length, need / IntPtr.Size);
                    long a = addr.ToInt64();
                    for (int i = 0; i < count; i++)
                    {
                        MODULEINFO mi;
                        if (!GetModuleInformation(h, mods[i], out mi, Marshal.SizeOf(typeof(MODULEINFO)))) continue;
                        long b = mi.lpBaseOfDll.ToInt64();
                        if (a >= b && a < b + mi.SizeOfImage)
                        {
                            StringBuilder sb = new StringBuilder(512);
                            GetModuleFileNameEx(h, mods[i], sb, sb.Capacity);
                            return Path.GetFileName(sb.ToString()) + "+0x" + (a - b).ToString("X");
                        }
                    }
                }
                finally { CloseHandle(h); }
            }
            catch { }
            return "?";
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MODULEINFO
        {
            public IntPtr lpBaseOfDll;
            public uint SizeOfImage;
            public IntPtr EntryPoint;
        }

        [DllImport("psapi.dll")]
        static extern bool EnumProcessModules(IntPtr hProcess, IntPtr[] modules, int size, out int needed);

        [DllImport("psapi.dll")]
        static extern bool GetModuleInformation(IntPtr hProcess, IntPtr hModule, out MODULEINFO info, int size);

        static void WriteDump(IntPtr info)
        {
            try
            {
                string dir = Path.GetDirectoryName(typeof(CrashLog).Assembly.Location);
                if (string.IsNullOrEmpty(dir)) dir = ".";
                string path = Path.Combine(dir, "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dmp");
                using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    // MiniDumpNormal = 0；不带异常信息也能看所有线程栈，
                    // 且崩溃线程的栈顶就是过滤器，能直接看到出错现场。
                    bool ok = MiniDumpWriteDump(GetCurrentProcess(), GetCurrentProcessId(),
                        fs.SafeFileHandle.DangerousGetHandle(), 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    Log.W("NATIVE CRASH dump " + (ok ? "ok: " : "fail: ") + path);
                }
            }
            catch (Exception ex) { Log.W("NATIVE CRASH dump fail: " + ex.Message); }
        }
    }
}

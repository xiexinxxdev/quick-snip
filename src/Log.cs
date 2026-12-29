using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace QuickSnip
{
    internal static class Log
    {
        static string path;
        static bool? debug;

        public static string Path
        {
            get
            {
                if (path == null)
                {
                    try
                    {
                        string dir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                        path = System.IO.Path.Combine(dir, "quicksnip.log");
                    }
                    catch { path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "quicksnip.log"); }
                }
                return path;
            }
        }

        public static bool DebugOn
        {
            get
            {
                if (debug == null) debug = Environment.GetEnvironmentVariable("QS_DEBUG") == "1";
                return debug.Value;
            }
        }

        public static void D(string msg)
        {
            if (DebugOn) W(msg);
        }

        const long MaxBytes = 262144;
        static StreamWriter writer;
        static readonly object gate = new object();

        public static void W(string msg)
        {
            lock (gate)
            try
            {
                if (writer == null)
                {
                    string p = Path;
                    try
                    {
                        FileInfo fi = new FileInfo(p);
                        if (fi.Exists && fi.Length > MaxBytes) File.Delete(p);
                    }
                    catch { }
                    FileStream fs = new FileStream(p, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    writer = new StreamWriter(fs, new UTF8Encoding(false));
                    writer.AutoFlush = true;
                }
                if (new FileInfo(Path).Length > MaxBytes)
                {
                    writer.Dispose();
                    writer = null;
                    File.Delete(Path);
                    W(msg);
                    return;
                }
                writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg);
            }
            catch { }
        }
    }
}

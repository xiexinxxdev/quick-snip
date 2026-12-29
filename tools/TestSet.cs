using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace QuickSnip
{
    internal static class TestMain
    {
        [DllImport("user32.dll")]
        static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, int flags);

        [STAThread]
        static void Main()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
            Environment.SetEnvironmentVariable("QS_DATA", Path.Combine(root, "test.json"));
            Environment.SetEnvironmentVariable("QS_TEST", "1");
            Store.Load();
            Theme.ApplyFromSetting("light");

            SettingsForm f = new SettingsForm();
            f.Store = Store.Instance;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(80, 60);
            f.Show();
            Application.DoEvents();
            System.Threading.Thread.Sleep(500);
            f.LoadFromStore();
            Application.DoEvents();
            System.Threading.Thread.Sleep(300);

            Console.WriteLine("size=" + f.Width + "x" + f.Height);
            using (Bitmap b = new Bitmap(f.Width, f.Height))
            {
                using (Graphics g = Graphics.FromImage(b)) { IntPtr hdc = g.GetHdc(); PrintWindow(f.Handle, hdc, 2); g.ReleaseHdc(hdc); }
                b.Save(Path.Combine(root, "screenshots", "settings.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine("saved");
            Environment.Exit(0);
        }
    }
}

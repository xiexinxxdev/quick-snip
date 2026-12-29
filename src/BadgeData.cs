using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

namespace QuickSnip
{
    /// <summary>
    /// 8 枚徽章位图（4×2 拼图，每格 160×160），作为嵌入资源打在 exe 里。
    /// 资源缺失时返回 false，调用方回退到 BadgeGfx 的矢量画法。
    /// </summary>
    internal static class BadgeData
    {
        const int Tile = 128;
        static Bitmap sheet;
        static bool loaded;
        static ImageAttributes gray;

        public static bool Ready
        {
            get
            {
                if (!loaded) { loaded = true; sheet = Load(); }
                return sheet != null;
            }
        }

        static Bitmap Load()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string name = null;
                string[] all = asm.GetManifestResourceNames();
                for (int i = 0; i < all.Length; i++)
                {
                    string n = all[i];
                    if (n == "badges.png" || n.EndsWith("badges.png", StringComparison.OrdinalIgnoreCase)) { name = n; break; }
                }
                if (name == null) return null;
                using (Stream s = asm.GetManifestResourceStream(name))
                {
                    if (s == null) return null;
                    using (Image img = Image.FromStream(s))
                        return new Bitmap(img);
                }
            }
            catch { return null; }
        }

        static ImageAttributes Gray()
        {
            if (gray != null) return gray;
            ColorMatrix m = new ColorMatrix(new float[][]
            {
                new float[] { 0.32f, 0.32f, 0.32f, 0, 0 },
                new float[] { 0.34f, 0.34f, 0.34f, 0, 0 },
                new float[] { 0.34f, 0.34f, 0.34f, 0, 0 },
                new float[] { 0, 0, 0, 0.55f, 0 },
                new float[] { 0.10f, 0.10f, 0.10f, 0, 1 }
            });
            gray = new ImageAttributes();
            gray.SetColorMatrix(m, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
            return gray;
        }

        /// <summary>把第 index 枚（0..7）画进 box；grayed 时画成灰化版。</summary>
        public static bool DrawTile(Graphics g, Rectangle box, int index, bool grayed)
        {
            if (!Ready) return false;
            if (index < 0) index = 0;
            if (index > 7) index = 7;

            int col = index % 4, row = index / 4;
            Rectangle src = new Rectangle(col * Tile, row * Tile, Tile, Tile);

            InterpolationMode oldI = g.InterpolationMode;
            PixelOffsetMode oldP = g.PixelOffsetMode;
            CompositingQuality oldC = g.CompositingQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            try
            {
                if (grayed)
                    g.DrawImage(sheet, box, src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel, Gray());
                else
                    g.DrawImage(sheet, box, src, GraphicsUnit.Pixel);
            }
            finally
            {
                g.InterpolationMode = oldI;
                g.PixelOffsetMode = oldP;
                g.CompositingQuality = oldC;
            }
            return true;
        }
    }
}

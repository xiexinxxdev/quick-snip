using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

namespace QuickSnip {
    internal static class SpecialData {
        public const int Tile = 80;
        static Bitmap sheet;
        static bool tried;

        public static bool Ready {
            get { return Load() != null; }
        }

        static Bitmap Load() {
            if (!tried) {
                tried = true;
                try {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    foreach (string n in asm.GetManifestResourceNames()) {
                        if (n.EndsWith("specials.png", StringComparison.OrdinalIgnoreCase)) {
                            using (Stream s = asm.GetManifestResourceStream(n)) {
                                if (s != null) {
                                    using (Image img = Image.FromStream(s)) { sheet = new Bitmap(img); }
                                    break;
                                }
                            }
                        }
                    }
                } catch { sheet = null; }
            }
            return sheet;
        }

        public static bool DrawTile(Graphics g, Rectangle box, int index, bool grayed) {
            Bitmap bmp = Load();
            if (bmp == null || index < 0 || index > 5) return false;
            Rectangle src = new Rectangle(index * Tile, 0, Tile, Tile);
            InterpolationMode old = g.InterpolationMode;
            PixelOffsetMode oldOff = g.PixelOffsetMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            ImageAttributes ia = null;
            try {
                if (grayed) {
                    ia = new ImageAttributes();
                    ColorMatrix cm = new ColorMatrix(new float[][] {
                        new float[] { 0.32f, 0.32f, 0.32f, 0f, 0f },
                        new float[] { 0.34f, 0.34f, 0.34f, 0f, 0f },
                        new float[] { 0.30f, 0.30f, 0.30f, 0f, 0f },
                        new float[] { 0f, 0f, 0f, 0.50f, 0f },
                        new float[] { 0.10f, 0.10f, 0.10f, 0f, 1f }
                    });
                    ia.SetColorMatrix(cm);
                }
                if (ia != null) g.DrawImage(bmp, box, src.X, src.Y, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                else g.DrawImage(bmp, box, src, GraphicsUnit.Pixel);
                return true;
            } finally {
                if (ia != null) ia.Dispose();
                g.InterpolationMode = old;
                g.PixelOffsetMode = oldOff;
            }
        }
    }
}
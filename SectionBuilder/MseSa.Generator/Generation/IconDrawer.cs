using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace MseSa.Generation
{
    /// <summary>Значки инструментов 64×64: по умолчанию рисуются кодом, пользовательский PNG приводится к размеру.</summary>
    internal static class IconDrawer
    {
        private const int Size = 64;

        /// <summary>Значок по умолчанию: плашка цвета от имени и схема стены с георешётками.</summary>
        public static byte[] Default(string name)
        {
            // Цвет — от имени: инструменты одного пакета различаются, а значок не меняется при пересборке.
            int h = 17;
            foreach (char c in name ?? "") h = h * 31 + c;
            Color back = FromHue(Math.Abs(h) % 360);

            using (var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (GraphicsPath plate = RoundedRect(new RectangleF(2, 2, 60, 60), 10))
                using (var brush = new SolidBrush(back))
                    g.FillPath(brush, plate);

                using (var white = new SolidBrush(Color.White))
                using (var pen = new Pen(Color.White, 2f))
                {
                    g.FillRectangle(white, 14, 14, 7, 36);              // лицо стены
                    for (int i = 0; i < 4; i++)                         // георешётки в массиве
                        g.DrawLine(pen, 22, 20 + i * 9, 50, 20 + i * 9);
                    g.FillRectangle(white, 12, 52, 40, 4);              // основание
                }

                return ToPng(bmp);
            }
        }

        /// <summary>Любой PNG/JPG → PNG 64×64. Нечитаемая картинка заменяется ошибкой, а не значком-пустышкой.</summary>
        public static byte[] Normalize(byte[] image)
        {
            using (var ms = new MemoryStream(image))
            using (var src = Image.FromStream(ms))
            using (var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                // Вписать с сохранением пропорций.
                float k = Math.Min((float)Size / src.Width, (float)Size / src.Height);
                float w = src.Width * k, hh = src.Height * k;
                g.DrawImage(src, (Size - w) / 2f, (Size - hh) / 2f, w, hh);
                return ToPng(bmp);
            }
        }

        private static byte[] ToPng(Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2f;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // Тёмные насыщенные цвета: белый глиф читается на любом.
        private static Color FromHue(int hue)
        {
            double h = hue / 60.0, s = 0.55, v = 0.55;
            double c = v * s, x = c * (1 - Math.Abs(h % 2 - 1)), m = v - c;
            double r, g, b;
            if (h < 1) { r = c; g = x; b = 0; }
            else if (h < 2) { r = x; g = c; b = 0; }
            else if (h < 3) { r = 0; g = c; b = x; }
            else if (h < 4) { r = 0; g = x; b = c; }
            else if (h < 5) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }
    }
}

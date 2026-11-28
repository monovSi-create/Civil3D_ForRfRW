using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Civil3D_commands.Ui
{
    /// <summary>Основной рисунок значка — о чём команда.</summary>
    public enum MseGlyph
    {
        Wall,        // кирпичная кладка — облицовка
        Profile,     // продольный профиль со ступенью
        Corridor,    // дорога/коридор в перспективе
        Section,     // линия разреза со стрелками
        Table,       // таблица
        Surface,     // поверхность — треугольники
        Marker,      // вертикальная граница со стрелками ◄ ►
        Crosshair,   // перекрестье — точка
        List,        // ведомость
        Link,        // звенья цепи — связь
        Break,       // разорванная полоса — разрыв
        Step,        // лестница — ступень
        Level,       // два уровня со скачком — смена отметки
        Layers,      // слои
        Area         // контур с площадью
    }

    /// <summary>Знак действия в правом нижнем углу значка.</summary>
    public enum MseBadge { None, Plus, Edit, Refresh, Delete, Rotate, Gear, Save, Info, Arrows, Project, Swap }

    /// <summary>
    /// Значки кнопок ленты. Рисуются кодом (GDI+), а не лежат файлами: сборка остаётся
    /// одним файлом, цвета и формы правятся в одном месте, и картинка любого размера
    /// получается резкой. Рисуется в сетке 128×128 и сжимается до нужного размера.
    ///
    /// Единая система: скруглённый квадрат цвета категории с лёгким градиентом, белый
    /// рисунок по центру, а действие — белая «пуговица» с цветным знаком в углу.
    /// </summary>
    public static class MseIcons
    {
        private const int Canvas = 128;

        // Палитра категорий (основной цвет). Остальное считается от него.
        public static readonly Color Facing   = Color.FromArgb(0xD9, 0x7B, 0x2D); // кирпичный
        public static readonly Color Breaks   = Color.FromArgb(0x2F, 0x6F, 0xDE); // синий
        public static readonly Color Sections = Color.FromArgb(0x8E, 0x44, 0xAD); // фиолетовый
        public static readonly Color Corridor = Color.FromArgb(0x2E, 0x9E, 0x6B); // зелёный
        public static readonly Color Reports  = Color.FromArgb(0xB9, 0x8A, 0x0B); // охра
        public static readonly Color General  = Color.FromArgb(0x34, 0x49, 0x5E); // графит
        public static readonly Color Service  = Color.FromArgb(0x7F, 0x8C, 0x8D); // серый

        /// <summary>Нарисовать значок нужного размера (в пикселях, квадрат).</summary>
        public static Bitmap Render(MseGlyph glyph, MseBadge badge, Color accent, int size)
        {
            using (var big = new Bitmap(Canvas, Canvas, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(big))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);

                    DrawBadgeBackground(g, accent);
                    DrawGlyph(g, glyph, accent);
                    DrawActionBadge(g, badge, accent);
                }

                if (size == Canvas) return (Bitmap)big.Clone();

                var small = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(big, new Rectangle(0, 0, size, size));
                }
                return small;
            }
        }

        public static void SavePng(string path, MseGlyph glyph, MseBadge badge, Color accent, int size)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using (Bitmap bmp = Render(glyph, badge, accent, size))
                bmp.Save(path, ImageFormat.Png);
        }

        /// <summary>PNG в памяти — для ленты (BitmapImage из потока).</summary>
        public static byte[] ToPng(MseGlyph glyph, MseBadge badge, Color accent, int size)
        {
            using (Bitmap bmp = Render(glyph, badge, accent, size))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        // ------------------------------------------------------------------
        //  ФОН И ЗНАК ДЕЙСТВИЯ
        // ------------------------------------------------------------------

        private static void DrawBadgeBackground(Graphics g, Color accent)
        {
            var rect = new RectangleF(4, 4, Canvas - 8, Canvas - 8);

            using (GraphicsPath path = RoundRect(rect, 26))
            using (var brush = new LinearGradientBrush(rect, Lighten(accent, 0.25f), Darken(accent, 0.12f), 90f))
            using (var edge = new Pen(Darken(accent, 0.35f), 3f))
            {
                g.FillPath(brush, path);
                g.DrawPath(edge, path);
            }
        }

        private static void DrawActionBadge(Graphics g, MseBadge badge, Color accent)
        {
            if (badge == MseBadge.None) return;

            // «Пуговица» в правом нижнем углу: белый круг с цветным знаком.
            var circle = new RectangleF(70, 70, 50, 50);
            using (var fill = new SolidBrush(Color.White))
            using (var edge = new Pen(Darken(accent, 0.35f), 3f))
            {
                g.FillEllipse(fill, circle);
                g.DrawEllipse(edge, circle);
            }

            Color ink = Darken(accent, 0.15f);
            float cx = circle.X + circle.Width / 2f, cy = circle.Y + circle.Height / 2f;
            using (var pen = new Pen(ink, 6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(ink))
            {
                switch (badge)
                {
                    case MseBadge.Plus:
                        g.DrawLine(pen, cx - 12, cy, cx + 12, cy);
                        g.DrawLine(pen, cx, cy - 12, cx, cy + 12);
                        break;

                    case MseBadge.Delete:
                        g.DrawLine(pen, cx - 11, cy - 11, cx + 11, cy + 11);
                        g.DrawLine(pen, cx - 11, cy + 11, cx + 11, cy - 11);
                        break;

                    case MseBadge.Edit:   // карандаш
                        g.DrawLine(pen, cx - 11, cy + 11, cx + 9, cy - 9);
                        g.FillPolygon(brush, new[]
                        {
                            new PointF(cx - 14, cy + 14), new PointF(cx - 14, cy + 6), new PointF(cx - 6, cy + 14)
                        });
                        break;

                    case MseBadge.Refresh:
                        DrawCircularArrow(g, pen, brush, cx, cy, 13, 40, 300);
                        break;

                    case MseBadge.Rotate:
                        DrawCircularArrow(g, pen, brush, cx, cy, 13, 200, 250);
                        break;

                    case MseBadge.Gear:
                        g.DrawEllipse(pen, cx - 8, cy - 8, 16, 16);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            g.DrawLine(pen, (float)(cx + Math.Cos(a) * 11), (float)(cy + Math.Sin(a) * 11),
                                            (float)(cx + Math.Cos(a) * 16), (float)(cy + Math.Sin(a) * 16));
                        }
                        break;

                    case MseBadge.Save:   // дискета: корпус, шторка сверху, этикетка снизу
                        using (var fine = new Pen(ink, 4f) { LineJoin = LineJoin.Round })
                        {
                            g.DrawRectangle(fine, cx - 13, cy - 13, 26, 26);
                            g.FillRectangle(brush, cx - 7, cy - 13, 14, 9);
                            g.DrawRectangle(fine, cx - 8, cy + 2, 16, 11);
                        }
                        break;

                    case MseBadge.Info:
                        g.FillEllipse(brush, cx - 3, cy - 14, 7, 7);
                        g.DrawLine(pen, cx, cy - 4, cx, cy + 13);
                        break;

                    case MseBadge.Arrows: // ◄ ►
                        g.DrawLine(pen, cx - 14, cy, cx + 14, cy);
                        g.FillPolygon(brush, new[] { new PointF(cx - 17, cy), new PointF(cx - 6, cy - 8), new PointF(cx - 6, cy + 8) });
                        g.FillPolygon(brush, new[] { new PointF(cx + 17, cy), new PointF(cx + 6, cy - 8), new PointF(cx + 6, cy + 8) });
                        break;

                    case MseBadge.Project: // стрелка вниз на линию
                        g.DrawLine(pen, cx, cy - 13, cx, cy + 6);
                        g.FillPolygon(brush, new[] { new PointF(cx, cy + 12), new PointF(cx - 9, cy + 1), new PointF(cx + 9, cy + 1) });
                        g.DrawLine(pen, cx - 13, cy + 14, cx + 13, cy + 14);
                        break;

                    case MseBadge.Swap:    // две стрелки встречно
                        g.DrawLine(pen, cx - 12, cy - 6, cx + 10, cy - 6);
                        g.FillPolygon(brush, new[] { new PointF(cx + 15, cy - 6), new PointF(cx + 6, cy - 13), new PointF(cx + 6, cy + 1) });
                        g.DrawLine(pen, cx + 12, cy + 7, cx - 10, cy + 7);
                        g.FillPolygon(brush, new[] { new PointF(cx - 15, cy + 7), new PointF(cx - 6, cy), new PointF(cx - 6, cy + 14) });
                        break;
                }
            }
        }

        private static void DrawCircularArrow(Graphics g, Pen pen, Brush brush,
                                              float cx, float cy, float r, float startDeg, float sweepDeg)
        {
            g.DrawArc(pen, cx - r, cy - r, 2 * r, 2 * r, startDeg, sweepDeg);

            double end = (startDeg + sweepDeg) * Math.PI / 180.0;
            float ex = (float)(cx + Math.Cos(end) * r), ey = (float)(cy + Math.Sin(end) * r);
            // Наконечник по касательной к дуге.
            double tx = -Math.Sin(end), ty = Math.Cos(end);
            double nx = Math.Cos(end), ny = Math.Sin(end);
            g.FillPolygon(brush, new[]
            {
                new PointF((float)(ex + tx * 9), (float)(ey + ty * 9)),
                new PointF((float)(ex + nx * 8), (float)(ey + ny * 8)),
                new PointF((float)(ex - nx * 8), (float)(ey - ny * 8))
            });
        }

        // ------------------------------------------------------------------
        //  ГЛИФЫ (белые, в сетке 128×128; рабочее поле ~ 20..108)
        // ------------------------------------------------------------------

        private static void DrawGlyph(Graphics g, MseGlyph glyph, Color accent)
        {
            using (var pen = new Pen(Color.White, 7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var thin = new Pen(Color.White, 4.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var white = new SolidBrush(Color.White))
            using (var soft = new SolidBrush(Color.FromArgb(120, Color.White)))
            {
                switch (glyph)
                {
                    case MseGlyph.Wall:
                    {
                        // Три ряда кирпичей со смещением.
                        float[] ys = { 26, 48, 70 };
                        for (int row = 0; row < 3; row++)
                        {
                            float off = row % 2 == 0 ? 0 : 14;
                            for (int i = -1; i < 3; i++)
                            {
                                float x = 20 + off + i * 28;
                                float x0 = Math.Max(x, 20), x1 = Math.Min(x + 26, 108);
                                if (x1 - x0 < 4) continue;
                                g.FillRectangle(row == 1 ? white : soft, x0, ys[row], x1 - x0, 18);
                            }
                        }
                        break;
                    }

                    case MseGlyph.Profile:
                    {
                        // Линия профиля со ступенькой и осью ниже.
                        g.DrawLines(pen, new[]
                        {
                            new PointF(18, 78), new PointF(48, 78), new PointF(48, 50), new PointF(78, 50), new PointF(78, 34), new PointF(110, 34)
                        });
                        g.DrawLine(thin, 18, 100, 110, 100);
                        break;
                    }

                    case MseGlyph.Corridor:
                    {
                        // Дорога в перспективе + осевая пунктиром.
                        g.DrawLine(pen, 28, 104, 54, 24);
                        g.DrawLine(pen, 100, 104, 74, 24);
                        using (var dash = new Pen(Color.White, 5f) { DashStyle = DashStyle.Dash })
                            g.DrawLine(dash, 64, 100, 64, 28);
                        break;
                    }

                    case MseGlyph.Section:
                    {
                        // Линия выборки со стрелками на концах и кружком-меткой.
                        using (var dash = new Pen(Color.White, 5f) { DashStyle = DashStyle.Dash })
                            g.DrawLine(dash, 22, 64, 106, 64);
                        g.FillPolygon(white, new[] { new PointF(22, 40), new PointF(34, 64), new PointF(10, 64) });
                        g.FillPolygon(white, new[] { new PointF(106, 40), new PointF(118, 64), new PointF(94, 64) });
                        g.DrawEllipse(thin, 50, 24, 28, 28);
                        break;
                    }

                    case MseGlyph.Table:
                    {
                        g.DrawRectangle(pen, 22, 26, 84, 68);
                        g.DrawLine(thin, 22, 50, 106, 50);
                        g.DrawLine(thin, 22, 72, 106, 72);
                        g.DrawLine(thin, 54, 26, 54, 94);
                        g.FillRectangle(soft, 24, 28, 80, 20);
                        break;
                    }

                    case MseGlyph.Surface:
                    {
                        // Сетка треугольников (TIN).
                        PointF a = new PointF(20, 90), b = new PointF(56, 34), c = new PointF(96, 84), d = new PointF(110, 40), e = new PointF(60, 96);
                        g.DrawPolygon(thin, new[] { a, b, c });
                        g.DrawPolygon(thin, new[] { b, c, d });
                        g.DrawLine(thin, a, e);
                        g.DrawLine(thin, e, c);
                        g.DrawLine(thin, b, e);
                        break;
                    }

                    case MseGlyph.Marker:
                    {
                        // Вертикаль границы со стрелками ◄ ► по бокам.
                        using (var dash = new Pen(Color.White, 6f) { DashStyle = DashStyle.Dash })
                            g.DrawLine(dash, 64, 18, 64, 110);
                        g.FillPolygon(white, new[] { new PointF(16, 64), new PointF(40, 46), new PointF(40, 82) });
                        g.FillPolygon(white, new[] { new PointF(112, 64), new PointF(88, 46), new PointF(88, 82) });
                        break;
                    }

                    case MseGlyph.Crosshair:
                    {
                        g.DrawEllipse(pen, 36, 36, 56, 56);
                        g.DrawLine(pen, 64, 14, 64, 44);
                        g.DrawLine(pen, 64, 84, 64, 114);
                        g.DrawLine(pen, 14, 64, 44, 64);
                        g.DrawLine(pen, 84, 64, 114, 64);
                        g.FillEllipse(white, 58, 58, 12, 12);
                        break;
                    }

                    case MseGlyph.List:
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            float y = 30 + i * 20;
                            g.FillEllipse(white, 22, y - 5, 10, 10);
                            g.DrawLine(pen, 44, y, 106, y);
                        }
                        break;
                    }

                    case MseGlyph.Link:
                    {
                        // Два звена цепи.
                        g.DrawEllipse(pen, 18, 42, 52, 44);
                        g.DrawEllipse(pen, 58, 42, 52, 44);
                        break;
                    }

                    case MseGlyph.Break:
                    {
                        // Горизонтальная полоса, разрезанная вертикальной границей.
                        g.FillRectangle(white, 16, 50, 40, 28);
                        g.FillRectangle(soft, 72, 50, 40, 28);
                        using (var dash = new Pen(Color.White, 5f) { DashStyle = DashStyle.Dash })
                            g.DrawLine(dash, 64, 24, 64, 104);
                        break;
                    }

                    case MseGlyph.Step:
                    {
                        g.DrawLines(pen, new[]
                        {
                            new PointF(18, 100), new PointF(18, 80), new PointF(46, 80), new PointF(46, 60),
                            new PointF(74, 60), new PointF(74, 40), new PointF(108, 40)
                        });
                        break;
                    }

                    case MseGlyph.Level:
                    {
                        // Два профиля на разных отметках и вертикальный скачок между ними.
                        g.DrawLine(pen, 14, 80, 56, 80);
                        g.DrawLine(pen, 72, 44, 114, 44);
                        using (var dash = new Pen(Color.White, 5f) { DashStyle = DashStyle.Dash })
                            g.DrawLine(dash, 64, 26, 64, 104);
                        g.FillPolygon(white, new[] { new PointF(64, 80), new PointF(55, 66), new PointF(73, 66) });
                        break;
                    }

                    case MseGlyph.Layers:
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            float y = 40 + i * 18;
                            var poly = new[] { new PointF(64, y - 18), new PointF(112, y), new PointF(64, y + 18), new PointF(16, y) };
                            if (i == 2) g.FillPolygon(soft, poly);
                            g.DrawPolygon(thin, poly);
                        }
                        break;
                    }

                    case MseGlyph.Area:
                    {
                        g.DrawPolygon(pen, new[]
                        {
                            new PointF(24, 90), new PointF(34, 38), new PointF(78, 26), new PointF(108, 64), new PointF(88, 98)
                        });
                        g.FillPolygon(soft, new[]
                        {
                            new PointF(24, 90), new PointF(34, 38), new PointF(78, 26), new PointF(108, 64), new PointF(88, 98)
                        });
                        break;
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        //  ПОМОЩНИКИ
        // ------------------------------------------------------------------

        private static GraphicsPath RoundRect(RectangleF r, float radius)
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

        private static Color Lighten(Color c, float amount) => Mix(c, Color.White, amount);
        private static Color Darken(Color c, float amount) => Mix(c, Color.Black, amount);

        private static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                a.A,
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }
    }
}

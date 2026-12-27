using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MseSa.Engine;
using MseSa.Model;

namespace MseSa.Editor
{
    /// <summary>
    /// Пространство отображения конструкции: фигуры и связи в координатах «смещение — отметка» с равным
    /// масштабом по осям. Колесо — масштаб вокруг курсора, левая кнопка — сдвиг, двойной щелчок — вписать.
    /// Рисует тот же движок, что строит сечение в коридоре, так что картинка совпадает с результатом.
    /// </summary>
    public sealed class PreviewControl : FrameworkElement
    {
        private GeometryCollector _geometry;
        private string _error;
        private PreviewResult _result;
        private Step _selected;
        private HashSet<Step> _highlight = new HashSet<Step>();
        private Point _pressedAt;

        /// <summary>Щелчок по точке или связи: шаг, который её построил.</summary>
        public event Action<Step> Picked;

        // Вид: масштаб (пикселей на метр) и мировая точка в центре.
        private double _scale = 100.0;
        private double _centerO, _centerE;
        private bool _fitted;
        private Point _dragFrom;
        private bool _dragging;

        public PreviewControl()
        {
            ClipToBounds = true;
            Focusable = true;
        }

        public void SetResult(PreviewResult result)
        {
            _geometry = result == null ? null : result.Geometry;
            _error = result == null ? null : result.Error;
            _result = result;
            if (!_fitted || _geometry == null) Fit();
            InvalidateVisual();
        }

        /// <summary>Подсветить всё, что построил шаг (блок — вместе с содержимым).</summary>
        public void Highlight(Step step)
        {
            _selected = step;
            _highlight = step == null ? new HashSet<Step>() : new HashSet<Step>(StepOps.All(new List<Step> { step }));
            InvalidateVisual();
        }

        /// <summary>Вписать всю геометрию в окно.</summary>
        public void Fit()
        {
            if (_geometry == null || _geometry.Points.Count == 0 || ActualWidth < 10 || ActualHeight < 10)
            {
                _fitted = false;
                return;
            }

            double minO = _geometry.Points.Min(p => p.Offset), maxO = _geometry.Points.Max(p => p.Offset);
            double minE = _geometry.Points.Min(p => p.Elevation), maxE = _geometry.Points.Max(p => p.Elevation);

            // Ось сечения (смещение 0) всегда в кадре: по ней видно, где стоит трасса.
            minO = Math.Min(minO, 0.0);
            maxO = Math.Max(maxO, 0.0);

            double w = Math.Max(maxO - minO, 0.5), h = Math.Max(maxE - minE, 0.5);
            const double pad = 36.0;
            _scale = Math.Min((ActualWidth - 2 * pad) / w, (ActualHeight - 2 * pad) / h);
            _centerO = (minO + maxO) / 2.0;
            _centerE = (minE + maxE) / 2.0;
            _fitted = true;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (!_fitted) Fit();
            InvalidateVisual();
        }

        // ---------------- мышь ----------------

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            Point m = e.GetPosition(this);
            Point world = ToWorld(m);

            double k = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
            _scale = Math.Max(1.0, Math.Min(5000.0, _scale * k));

            // Точка под курсором остаётся на месте.
            _centerO = world.X - (m.X - ActualWidth / 2.0) / _scale;
            _centerE = world.Y + (m.Y - ActualHeight / 2.0) / _scale;
            _fitted = true;
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) { Fit(); InvalidateVisual(); return; }

            Focus();
            _dragging = true;
            _dragFrom = e.GetPosition(this);
            _pressedAt = _dragFrom;
            CaptureMouse();
        }

        // Зажатое колесо мыши двигает картинку так же, как левая кнопка.
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                Focus();
                _dragging = true;
                _dragFrom = e.GetPosition(this);
                CaptureMouse();
                Cursor = Cursors.ScrollAll;
                e.Handled = true;
                return;
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                _dragging = false;
                ReleaseMouseCapture();
                Cursor = null;
                e.Handled = true;
                return;
            }

            base.OnMouseUp(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_dragging) return;

            Point p = e.GetPosition(this);
            _centerO -= (p.X - _dragFrom.X) / _scale;
            _centerE += (p.Y - _dragFrom.Y) / _scale;
            _dragFrom = p;
            _fitted = true;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            _dragging = false;
            ReleaseMouseCapture();

            Vector moved = e.GetPosition(this) - _pressedAt;
            if (Math.Abs(moved.X) < 3 && Math.Abs(moved.Y) < 3) Pick(_pressedAt);
        }

        private void Pick(Point at)
        {
            if (_geometry == null || _result == null || Picked == null) return;

            object hit = null;
            double best = 6.0;
            foreach (CollectedPoint p in _geometry.Points)
            {
                double d = (ToScreen(p.Offset, p.Elevation) - at).Length;
                if (d < best) { best = d; hit = p; }
            }

            if (hit == null)
                foreach (CollectedLink l in _geometry.Links)
                {
                    Point a = ToScreen(l.From.Offset, l.From.Elevation), b = ToScreen(l.To.Offset, l.To.Elevation);
                    Vector ab = b - a;
                    double t = ab.LengthSquared < 1e-9 ? 0 : Math.Max(0, Math.Min(1, Vector.Multiply(at - a, ab) / ab.LengthSquared));
                    double d = (at - (a + ab * t)).Length;
                    if (d < best) { best = d; hit = l; }
                }

            Step step;
            if (hit != null && _result.Owners.TryGetValue(hit, out step)) Picked(step);
        }

        private Point ToScreen(double o, double e)
        {
            return new Point(ActualWidth / 2.0 + (o - _centerO) * _scale, ActualHeight / 2.0 - (e - _centerE) * _scale);
        }

        private Point ToWorld(Point s)
        {
            return new Point(_centerO + (s.X - ActualWidth / 2.0) / _scale, _centerE - (s.Y - ActualHeight / 2.0) / _scale);
        }

        // ---------------- рисование ----------------

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xF7)), null, new Rect(0, 0, ActualWidth, ActualHeight));

            if (_geometry == null || _geometry.Points.Count == 0)
            {
                bool failed = !string.IsNullOrEmpty(_error);
                DrawText(dc, failed ? Loc.T("Ошибка построения:") + "\n" + _error : Loc.T("Нечего показывать: модель не создаёт геометрию"),
                         new Point(12, 12), 12, failed ? Brushes.Firebrick : Brushes.Gray, ActualWidth - 24);
                return;
            }

            DrawGrid(dc);
            DrawAxis(dc);

            // Фигуры — заливкой, ниже линий.
            foreach (CollectedShape s in _geometry.Shapes)
            {
                List<CollectedPoint> v = s.Vertices();
                if (v.Count < 3) continue;

                Color c = ColorFor(s.Codes.FirstOrDefault());
                var fig = new StreamGeometry();
                using (StreamGeometryContext ctx = fig.Open())
                {
                    ctx.BeginFigure(ToScreen(v[0].Offset, v[0].Elevation), true, true);
                    for (int i = 1; i < v.Count; i++) ctx.LineTo(ToScreen(v[i].Offset, v[i].Elevation), true, false);
                }

                fig.Freeze();
                var fill = new SolidColorBrush(Color.FromArgb(150, c.R, c.G, c.B));
                var edge = new Pen(new SolidColorBrush(Darker(c)), 0.8);
                dc.DrawGeometry(fill, edge, fig);
            }

            // Связи: тонкая линия цвета первого кода; линии без фигуры (георешётки, геотекстиль) — толще.
            var inShape = new HashSet<CollectedLink>(_geometry.Shapes.SelectMany(s => s.Links));
            foreach (CollectedLink l in _geometry.Links)
            {
                bool free = !inShape.Contains(l);
                Color c = free ? ColorFor(l.Codes.FirstOrDefault()) : Color.FromRgb(0x55, 0x55, 0x55);
                if (!free && l.Codes.Count == 0) continue;

                var pen = new Pen(new SolidColorBrush(free ? Darker(c) : c), free ? 2.0 : 0.6);
                dc.DrawLine(pen, ToScreen(l.From.Offset, l.From.Elevation), ToScreen(l.To.Offset, l.To.Elevation));
            }

            // Точки с кодами.
            foreach (CollectedPoint p in _geometry.Points.Where(p => p.Codes.Count > 0))
                dc.DrawEllipse(Brushes.White, new Pen(Brushes.DimGray, 1.0), ToScreen(p.Offset, p.Elevation), 2.5, 2.5);

            DrawLegend(dc);
            DrawSelection(dc);

            if (!string.IsNullOrEmpty(_error))
                DrawText(dc, Loc.T("Ошибка построения:") + "\n" + _error, new Point(12, 12), 12, Brushes.Firebrick, ActualWidth - 24);
        }

        private void DrawSelection(DrawingContext dc)
        {
            if (_selected == null || _result == null) return;

            var mark = new SolidColorBrush(Color.FromRgb(0xFF, 0x6A, 0x00));
            var pen = new Pen(mark, 3.0);
            Step step;
            foreach (CollectedLink l in _geometry.Links)
                if (_result.Owners.TryGetValue(l, out step) && _highlight.Contains(step))
                    dc.DrawLine(pen, ToScreen(l.From.Offset, l.From.Elevation), ToScreen(l.To.Offset, l.To.Elevation));

            var labelled = new HashSet<string>();      // в цикле одно имя повторяется по этажам — подписывается раз
            foreach (CollectedPoint p in _geometry.Points)
                if (_result.Owners.TryGetValue(p, out step) && _highlight.Contains(step))
                {
                    Point at = ToScreen(p.Offset, p.Elevation);
                    dc.DrawEllipse(mark, null, at, 4, 4);
                    var named = step as MseSa.Model.PointStep;
                    if (named != null && labelled.Count < 40 && labelled.Add(named.Name)) DrawText(dc, named.Name, new Point(at.X + 5, at.Y - 16), 11, mark, 80);
                }
        }

        private void DrawGrid(DrawingContext dc)
        {
            // Шаг сетки — степень десяти, чтобы между линиями было 40–120 px.
            double step = 1.0;
            while (step * _scale < 40.0) step *= 2.0;
            while (step * _scale > 120.0) step /= 2.0;

            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE0)), 1.0);
            Point lo = ToWorld(new Point(0, ActualHeight)), hi = ToWorld(new Point(ActualWidth, 0));

            for (double o = Math.Floor(lo.X / step) * step; o <= hi.X; o += step)
                dc.DrawLine(pen, ToScreen(o, lo.Y), ToScreen(o, hi.Y));
            for (double e = Math.Floor(lo.Y / step) * step; e <= hi.Y; e += step)
                dc.DrawLine(pen, ToScreen(lo.X, e), ToScreen(hi.X, e));
        }

        private void DrawAxis(DrawingContext dc)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x2F, 0x6B, 0x9A)), 1.2) { DashStyle = new DashStyle(new double[] { 6, 4 }, 0) };
            Point a = ToScreen(0, _centerE - ActualHeight / _scale), b = ToScreen(0, _centerE + ActualHeight / _scale);
            dc.DrawLine(pen, a, b);
            DrawText(dc, Loc.T("ось"), new Point(a.X + 4, 4), 10, new SolidColorBrush(Color.FromRgb(0x2F, 0x6B, 0x9A)), 60);
        }

        private void DrawLegend(DrawingContext dc)
        {
            var codes = _geometry.Shapes.Select(s => s.Codes.FirstOrDefault()).Where(c => c != null).Distinct().ToList();
            double y = ActualHeight - 8 - codes.Count * 16;
            foreach (string code in codes)
            {
                dc.DrawRectangle(new SolidColorBrush(ColorFor(code)), null, new Rect(10, y + 2, 10, 10));
                DrawText(dc, code, new Point(26, y), 10.5, Brushes.DimGray, 260);
                y += 16;
            }
        }

        private static void DrawText(DrawingContext dc, string text, Point at, double size, Brush brush, double maxWidth)
        {
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), size, brush);
            ft.MaxTextWidth = Math.Max(20, maxWidth);
            dc.DrawText(ft, at);
        }

        // ---------------- цвета ----------------

        public static Color ColorFor(string code)
        {
            if (string.IsNullOrEmpty(code)) return Color.FromRgb(0x99, 0x99, 0x99);

            string c = code.ToLowerInvariant();
            if (c.Contains("бетон")) return Color.FromRgb(0xB8, 0xB8, 0xB8);
            if (c.Contains("цемент")) return Color.FromRgb(0xCF, 0xC8, 0xB0);
            if (c.Contains("георешет") || c.Contains("триакс")) return Color.FromRgb(0xC2, 0x3B, 0x5A);
            if (c.Contains("геотекст")) return Color.FromRgb(0x3F, 0x9A, 0x4D);
            if (c.Contains("геомембран")) return Color.FromRgb(0x20, 0x20, 0x20);
            if (c.Contains("труб")) return Color.FromRgb(0x4A, 0x6F, 0x9C);
            if (c.Contains("щебень")) return Color.FromRgb(0x9B, 0xA7, 0xB8);
            if (c.Contains("грунт") || c.Contains("засып")) return Color.FromRgb(0xE3, 0xCF, 0x9A);
            if (c.Contains("tw1") || c.Contains("облицов") || c.Contains("блок")) return Color.FromRgb(0xD8, 0xB4, 0x8A);
            if (c.Contains("основан")) return Color.FromRgb(0xC9, 0xBF, 0xAE);

            int h = 17;
            foreach (char ch in code) h = h * 31 + ch;
            return FromHue(Math.Abs(h) % 360);
        }

        private static Color Darker(Color c)
        {
            return Color.FromRgb((byte)(c.R * 0.6), (byte)(c.G * 0.6), (byte)(c.B * 0.6));
        }

        private static Color FromHue(int hue)
        {
            double h = hue / 60.0, s = 0.45, v = 0.85;
            double c = v * s, x = c * (1 - Math.Abs(h % 2 - 1)), m = v - c;
            double r, g, b;
            if (h < 1) { r = c; g = x; b = 0; }
            else if (h < 2) { r = x; g = c; b = 0; }
            else if (h < 3) { r = 0; g = c; b = x; }
            else if (h < 4) { r = 0; g = x; b = c; }
            else if (h < 5) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }
    }
}

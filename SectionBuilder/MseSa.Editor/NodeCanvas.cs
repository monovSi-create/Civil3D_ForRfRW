using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using MseSa.Model;

namespace MseSa.Editor
{
    /// <summary>
    /// Пространство узлов: шаги верхнего уровня модели как узлы, а переменные и точки, которые один шаг
    /// оставляет другому, — как провода между ними. Слева два служебных узла: «Параметры» и «Цели» — они
    /// питают всё, что их читает. Порядок слева направо — по зависимостям, номер в углу узла — порядок
    /// выполнения. Узлы можно двигать мышью (положение запоминается до закрытия окна); подробности
    /// шага (вложенные шаги, поля) — в дереве и панели свойств справа.
    /// </summary>
    public sealed class NodeCanvas : Canvas
    {
        private const double NodeW = 210, NodeH = 58, ColGap = 70, RowGap = 16, Margin0 = 24;

        private sealed class Node
        {
            public object Key;               // Step или строка "params"/"targets"
            public Border Box;
            public double X, Y;
            public int Depth;
            public int Order;                // 0 — служебные, 1… — шаги
        }

        private sealed class Wire
        {
            public Node From, To;
            public Path Line;
            public List<string> Names = new List<string>();
            public bool FromInput;           // от «Параметров» или «Целей»
        }

        private readonly Dictionary<object, Node> _nodes = new Dictionary<object, Node>();
        private readonly List<Wire> _wires = new List<Wire>();
        private readonly Dictionary<object, Point> _manual = new Dictionary<object, Point>();

        private Node _dragNode;
        private Point _dragStart;
        private bool _dragMoved;

        public EditorSession Session { get; set; }

        /// <summary>Щёлкнули по служебному узлу: "params" или "targets" — окно покажет нужную вкладку.</summary>
        public event Action<string> InputNodeClicked;

        public NodeCanvas()
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7));
            SnapsToDevicePixels = true;
        }

        // ------------------------------------------------------------------
        //  ПОСТРОЕНИЕ
        // ------------------------------------------------------------------

        public void Rebuild()
        {
            Children.Clear();
            _nodes.Clear();
            _wires.Clear();
            if (Session == null) return;

            SectionModel model = Session.Model;
            var steps = model.Steps;

            // Забыть положения у шагов, которых больше нет.
            foreach (object k in _manual.Keys.Where(k => k is Step && !steps.Contains((Step)k)).ToList()) _manual.Remove(k);

            var outerLets = new HashSet<string>(steps.OfType<LetStep>().Select(l => l.Name), StringComparer.Ordinal);
            var paramNames = new HashSet<string>(model.Params.Select(p => p.Name), StringComparer.Ordinal);
            var targetNames = new HashSet<string>(model.Targets.Select(t => t.Name), StringComparer.Ordinal);

            var inputs = new Node { Key = "params", Order = 0, Depth = 0 };
            var targets = new Node { Key = "targets", Order = 0, Depth = 0 };
            _nodes["params"] = inputs;
            _nodes["targets"] = targets;

            // Провода: кто последним записал имя — тот и питает читателя.
            var lastWriter = new Dictionary<string, Node>(StringComparer.Ordinal);
            var depth = new Dictionary<Node, int> { { inputs, 0 }, { targets, 0 } };
            int order = 1;

            foreach (Step s in steps)
            {
                var node = new Node { Key = s, Order = order++ };
                _nodes[s] = node;

                DefUse.Info info = DefUse.Analyze(s, outerLets);
                int d = 1;

                var byWriter = new Dictionary<Node, Wire>();
                foreach (string read in info.Reads)
                {
                    Node source = null;
                    bool input = false;

                    if (lastWriter.TryGetValue(read, out source)) { }
                    else if (paramNames.Contains(read)) { source = inputs; input = true; }
                    else if (targetNames.Contains(read) ||
                             (read.StartsWith("has.", StringComparison.Ordinal) && targetNames.Contains(read.Substring(4))))
                    { source = targets; input = true; }

                    if (source == null) continue;

                    Wire w;
                    if (!byWriter.TryGetValue(source, out w))
                    {
                        w = new Wire { From = source, To = node, FromInput = input };
                        byWriter[source] = w;
                        _wires.Add(w);
                    }

                    w.Names.Add(read);
                    d = Math.Max(d, depth[source] + 1);
                }

                depth[node] = d;
                node.Depth = d;

                foreach (string w in info.Writes) lastWriter[w] = node;
            }

            // Положения: колонки по глубине, внутри — сверху вниз в порядке выполнения.
            var columnHeights = new Dictionary<int, double>();
            foreach (Node n in _nodes.Values.OrderBy(n => n.Depth).ThenBy(n => n.Order))
            {
                Point manual;
                if (_manual.TryGetValue(n.Key, out manual)) { n.X = manual.X; n.Y = manual.Y; continue; }

                double y;
                if (!columnHeights.TryGetValue(n.Depth, out y)) y = Margin0;
                n.X = Margin0 + n.Depth * (NodeW + ColGap);
                n.Y = y;
                columnHeights[n.Depth] = y + NodeH + RowGap;
            }

            // Служебные узлы показываются, только если кого-то питают.
            foreach (Wire w in _wires) Children.Add(w.Line = MakeWire(w));

            foreach (Node n in _nodes.Values)
            {
                if (n.Key is string && !_wires.Any(w => w.From == n)) continue;

                n.Box = MakeBox(n, model);
                Children.Add(n.Box);
                Place(n);
            }

            foreach (Wire w in _wires) UpdateWire(w);
            ResizeToContent();
            UpdateSelection();
        }

        private Border MakeBox(Node n, SectionModel model)
        {
            string title, sub, kind;
            Color color;

            var step = n.Key as Step;
            if (step != null)
            {
                kind = StepOps.Kind(step);
                title = StepOps.Title(step);
                sub = StepOps.Summary(step);
                color = KindColor(step);
            }
            else if ((string)n.Key == "params")
            {
                kind = "Входы"; title = "Параметры"; sub = model.Params.Count + " шт.";
                color = Color.FromRgb(0x5B, 0x6B, 0x7F);
            }
            else
            {
                kind = "Входы"; title = "Цели"; sub = model.Targets.Count + " шт.";
                color = Color.FromRgb(0x7A, 0x5B, 0x7F);
            }

            var head = new Border
            {
                Background = new SolidColorBrush(color),
                CornerRadius = new CornerRadius(5, 5, 0, 0),
                Padding = new Thickness(8, 3, 8, 3),
                Child = new DockPanel
                {
                    LastChildFill = true,
                    Children =
                    {
                        RightDocked(new TextBlock { Text = n.Order > 0 ? "#" + n.Order : "", Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), FontSize = 10, VerticalAlignment = VerticalAlignment.Center }),
                        new TextBlock { Text = kind + ": " + title, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis }
                    }
                }
            };

            var body = new TextBlock
            {
                Text = sub,
                Margin = new Thickness(8, 4, 8, 4),
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var box = new Border
            {
                Width = NodeW,
                Height = NodeH,
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(color),
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand,
                Child = new StackPanel { Children = { head, body } },
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1.5, Opacity = 0.18 },
                Tag = n
            };

            box.MouseLeftButtonDown += OnNodeDown;
            box.MouseMove += OnNodeMove;
            box.MouseLeftButtonUp += OnNodeUp;
            return box;
        }

        private static UIElement RightDocked(UIElement e)
        {
            DockPanel.SetDock(e, Dock.Right);
            return e;
        }

        private static Color KindColor(Step s)
        {
            switch (s.TypeName)
            {
                case "group": return Color.FromRgb(0x2F, 0x6B, 0x9A);
                case "let": return Color.FromRgb(0x6E, 0x6E, 0x78);
                case "point": return Color.FromRgb(0x3A, 0x8A, 0x57);
                case "link": return Color.FromRgb(0x2F, 0x8F, 0x8F);
                case "path": return Color.FromRgb(0xC9, 0x7A, 0x2B);
                case "repeat": return Color.FromRgb(0x7B, 0x4F, 0xB0);
                case "if": return Color.FromRgb(0xB0, 0x4F, 0x6E);
                default: return Color.FromRgb(0x77, 0x77, 0x77);
            }
        }

        // ------------------------------------------------------------------
        //  ПРОВОДА
        // ------------------------------------------------------------------

        private Path MakeWire(Wire w)
        {
            return new Path
            {
                Stroke = new SolidColorBrush(w.FromInput ? Color.FromArgb(150, 0x8A, 0x96, 0xA8) : Color.FromRgb(0x4A, 0x6F, 0x9C)),
                StrokeThickness = w.FromInput ? 1.2 : 1.8,
                ToolTip = string.Join(", ", w.Names),
                IsHitTestVisible = true
            };
        }

        private void UpdateWire(Wire w)
        {
            if (w.From.Box == null || w.To.Box == null) { w.Line.Data = null; return; }

            var a = new Point(w.From.X + NodeW, w.From.Y + NodeH / 2.0);
            var b = new Point(w.To.X, w.To.Y + NodeH / 2.0);
            double dx = Math.Max(40.0, Math.Abs(b.X - a.X) / 2.0);

            var fig = new PathFigure { StartPoint = a };
            fig.Segments.Add(new BezierSegment(new Point(a.X + dx, a.Y), new Point(b.X - dx, b.Y), b, true));
            w.Line.Data = new PathGeometry(new[] { fig });
        }

        private void Place(Node n)
        {
            SetLeft(n.Box, n.X);
            SetTop(n.Box, n.Y);
        }

        private void ResizeToContent()
        {
            double w = 0, h = 0;
            foreach (Node n in _nodes.Values.Where(n => n.Box != null))
            {
                w = Math.Max(w, n.X + NodeW + Margin0);
                h = Math.Max(h, n.Y + NodeH + Margin0);
            }

            Width = Math.Max(w, 400);
            Height = Math.Max(h, 300);
        }

        // ------------------------------------------------------------------
        //  МЫШЬ: выбор и перетаскивание
        // ------------------------------------------------------------------

        private void OnNodeDown(object sender, MouseButtonEventArgs e)
        {
            var node = (Node)((Border)sender).Tag;
            _dragNode = node;
            _dragStart = e.GetPosition(this);
            _dragMoved = false;
            ((Border)sender).CaptureMouse();
            e.Handled = true;
        }

        private void OnNodeMove(object sender, MouseEventArgs e)
        {
            if (_dragNode == null || e.LeftButton != MouseButtonState.Pressed) return;

            Point p = e.GetPosition(this);
            double dx = p.X - _dragStart.X, dy = p.Y - _dragStart.Y;
            if (!_dragMoved && Math.Abs(dx) + Math.Abs(dy) < 4) return;

            _dragMoved = true;
            _dragNode.X = Math.Max(0, _dragNode.X + dx);
            _dragNode.Y = Math.Max(0, _dragNode.Y + dy);
            _dragStart = p;
            Place(_dragNode);
            foreach (Wire w in _wires.Where(w => w.From == _dragNode || w.To == _dragNode)) UpdateWire(w);
            ResizeToContent();
        }

        private void OnNodeUp(object sender, MouseButtonEventArgs e)
        {
            var box = (Border)sender;
            box.ReleaseMouseCapture();

            Node node = _dragNode;
            _dragNode = null;
            if (node == null) return;

            if (_dragMoved)
            {
                _manual[node.Key] = new Point(node.X, node.Y);
                return;
            }

            var step = node.Key as Step;
            if (step != null) Session.Select(step);
            else if (InputNodeClicked != null) InputNodeClicked((string)node.Key);
        }

        /// <summary>Сбросить ручное расположение: вернуть автоматическую раскладку.</summary>
        public void ResetLayout()
        {
            _manual.Clear();
            Rebuild();
        }

        public void UpdateSelection()
        {
            Step selected = Session == null ? null : Session.Selected;
            Step topOfSelected = selected == null ? null : TopLevelOf(selected);

            foreach (Node n in _nodes.Values.Where(n => n.Box != null))
            {
                bool on = n.Key is Step && ReferenceEquals(n.Key, topOfSelected);
                n.Box.BorderThickness = new Thickness(on ? 3.0 : 1.2);
            }
        }

        // Выбранный шаг может лежать внутри группы — подсвечиваем узел-хозяина.
        private Step TopLevelOf(Step s)
        {
            foreach (Step top in Session.Model.Steps)
                if (ReferenceEquals(top, s) || StepOps.All(StepOps.Children(top).SelectMany(c => c).ToList()).Contains(s))
                    return top;
            return null;
        }
    }
}

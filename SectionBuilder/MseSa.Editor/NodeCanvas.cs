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
    /// Пространство узлов: шаги верхнего уровня модели как узлы. Провода двух видов:
    ///  - серые и синие — зависимости: что один шаг оставил другому (переменная, точка); их задаёт содержимое шагов;
    ///  - зелёные к узлу «Сечение» справа — включение в построение: узел с таким проводом участвует в алгоритме,
    ///    без него — выключен (пунктир, бледный) и в построение и проверку не попадает.
    /// Провод включения снимается щелчком по нему и клавишей Delete (или двойным щелчком, или правой кнопкой),
    /// ставится протягиванием от кружка на правом краю узла к узлу «Сечение» (или правой кнопкой по узлу).
    /// Колесо мыши, зажатое и ведомое, двигает поле. Узлы можно двигать и удалять (Delete, правая кнопка).
    /// </summary>
    public sealed class NodeCanvas : Canvas
    {
        private const double NodeW = 210, NodeH = 58, ColGap = 70, RowGap = 16, Margin0 = 24, PortR = 6;

        private sealed class Node
        {
            public object Key;               // Step или строка "params" / "targets" / "result"
            public Border Box;
            public Ellipse Port;             // выход (у шагов) или вход (у результата)
            public double X, Y;
            public int Depth;
            public int Order;
        }

        private sealed class Wire
        {
            public Node From, To;
            public Path Line, Hit;
            public List<string> Names = new List<string>();
            public bool FromInput;           // от «Параметров» или «Целей»
            public bool ToResult;            // провод включения
            public bool Dim;                 // приёмник выключен
        }

        private readonly Dictionary<object, Node> _nodes = new Dictionary<object, Node>();
        private readonly List<Wire> _wires = new List<Wire>();
        private readonly Dictionary<object, Point> _manual = new Dictionary<object, Point>();

        private Node _dragNode;
        private Point _dragStart;
        private bool _dragMoved;

        private Node _connectFrom;
        private Path _tempWire;
        private Wire _selectedWire;

        private ScrollViewer _pan;
        private bool _panning;
        private Point _panStart;
        private double _panH, _panV;

        public EditorSession Session { get; set; }

        /// <summary>Щёлкнули по служебному узлу: "params" или "targets" — окно покажет нужную вкладку.</summary>
        public event Action<string> InputNodeClicked;

        public NodeCanvas()
        {
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7));
            SnapsToDevicePixels = true;
            Focusable = true;
            FocusVisualStyle = null;
            KeyDown += OnKeyDown;
        }

        // ------------------------------------------------------------------
        //  ПАНОРАМА: зажатое колесо
        // ------------------------------------------------------------------

        /// <summary>Подключить панораму колесом к прокрутке, в которой лежит холст (событие ловится на ней, а не на холсте: холст может быть меньше окна).</summary>
        public void AttachPan(ScrollViewer sv)
        {
            _pan = sv;
            sv.PreviewMouseDown += (s, e) =>
            {
                if (e.ChangedButton == MouseButton.Middle)
                {
                    _panning = true;
                    _panStart = e.GetPosition(sv);
                    _panH = sv.HorizontalOffset;
                    _panV = sv.VerticalOffset;
                    sv.CaptureMouse();
                    sv.Cursor = Cursors.ScrollAll;
                    e.Handled = true;
                }
                else if (e.ChangedButton == MouseButton.Left)
                {
                    Focus();
                }
            };

            sv.PreviewMouseMove += (s, e) =>
            {
                if (!_panning) return;
                if (e.MiddleButton != MouseButtonState.Pressed) { EndPan(); return; }

                Point p = e.GetPosition(sv);
                sv.ScrollToHorizontalOffset(Math.Max(0, _panH - (p.X - _panStart.X)));
                sv.ScrollToVerticalOffset(Math.Max(0, _panV - (p.Y - _panStart.Y)));
                e.Handled = true;
            };

            sv.PreviewMouseUp += (s, e) =>
            {
                if (_panning && e.ChangedButton == MouseButton.Middle) { EndPan(); e.Handled = true; }
            };
        }

        private void EndPan()
        {
            _panning = false;
            if (_pan == null) return;
            _pan.ReleaseMouseCapture();
            _pan.Cursor = null;
        }

        // ------------------------------------------------------------------
        //  ПОСТРОЕНИЕ
        // ------------------------------------------------------------------

        public void Rebuild()
        {
            Children.Clear();
            _nodes.Clear();
            _wires.Clear();
            _selectedWire = null;
            _connectFrom = null;
            _tempWire = null;
            if (Session == null) return;

            SectionModel model = Session.Model;
            var steps = model.Steps;

            foreach (object k in _manual.Keys.Where(k => k is Step && !steps.Contains((Step)k)).ToList()) _manual.Remove(k);

            var outerLets = new HashSet<string>(steps.OfType<LetStep>().Where(l => !l.Disabled).Select(l => l.Name), StringComparer.Ordinal);
            var paramNames = new HashSet<string>(model.Params.Select(p => p.Name), StringComparer.Ordinal);
            var targetNames = new HashSet<string>(model.Targets.Select(t => t.Name), StringComparer.Ordinal);

            var inputs = new Node { Key = "params", Order = 0, Depth = 0 };
            var targets = new Node { Key = "targets", Order = 0, Depth = 0 };
            var result = new Node { Key = "result", Order = 0 };
            _nodes["params"] = inputs;
            _nodes["targets"] = targets;

            var lastWriter = new Dictionary<string, Node>(StringComparer.Ordinal);
            var depth = new Dictionary<Node, int> { { inputs, 0 }, { targets, 0 } };
            int order = 1;
            int maxDepth = 1;
            var stepNodes = new List<Node>();

            foreach (Step s in steps)
            {
                var node = new Node { Key = s, Order = order++ };
                _nodes[s] = node;
                stepNodes.Add(node);

                // Выключенный шаг разбирается как включённый: провода к нему показываются бледными.
                DefUse.Info info = DefUse.AnalyzeAsEnabled(s, outerLets);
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
                        w = new Wire { From = source, To = node, FromInput = input, Dim = s.Disabled };
                        byWriter[source] = w;
                        _wires.Add(w);
                    }

                    w.Names.Add(read);
                    d = Math.Max(d, depth[source] + 1);
                }

                depth[node] = d;
                node.Depth = d;
                maxDepth = Math.Max(maxDepth, d);

                if (!s.Disabled)
                    foreach (string w in info.Writes) lastWriter[w] = node;
            }

            result.Depth = maxDepth + 1;
            _nodes["result"] = result;

            // Провода включения: от каждого включённого шага к узлу «Сечение».
            foreach (Node n in stepNodes)
                if (!((Step)n.Key).Disabled)
                    _wires.Add(new Wire { From = n, To = result, ToResult = true });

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

            foreach (Wire w in _wires)
            {
                w.Line = MakeWire(w);
                Children.Add(w.Line);

                if (w.ToResult)
                {
                    // Тонкий провод трудно поймать мышью: поверх него невидимый, но толстый.
                    w.Hit = new Path { Stroke = Brushes.Transparent, StrokeThickness = 12, Cursor = Cursors.Hand, ToolTip = w.Line.ToolTip };
                    Wire wire = w;
                    w.Hit.MouseLeftButtonDown += (s, e) =>
                    {
                        Focus();
                        if (e.ClickCount >= 2) Disconnect(wire); else SelectWire(wire);
                        e.Handled = true;
                    };
                    w.Hit.ContextMenu = WireMenu(w);
                    Children.Add(w.Hit);
                }
            }

            foreach (Node n in _nodes.Values)
            {
                if (n.Key is string && (string)n.Key != "result" && !_wires.Any(w => w.From == n)) continue;

                n.Box = MakeBox(n, model);
                Children.Add(n.Box);
                n.Port = MakePort(n);
                Children.Add(n.Port);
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
            bool disabled = false;

            var step = n.Key as Step;
            if (step != null)
            {
                kind = StepOps.Kind(step);
                title = StepOps.Title(step);
                sub = StepOps.Summary(step);
                color = KindColor(step);
                disabled = step.Disabled;
                if (disabled) sub = Loc.T("выключен — не входит в построение");
            }
            else if ((string)n.Key == "params")
            {
                kind = Loc.T("Входы"); title = Loc.T("Параметры"); sub = Loc.F("{0} шт.", model.Params.Count);
                color = Color.FromRgb(0x5B, 0x6B, 0x7F);
            }
            else if ((string)n.Key == "targets")
            {
                kind = Loc.T("Входы"); title = Loc.T("Цели"); sub = Loc.F("{0} шт.", model.Targets.Count);
                color = Color.FromRgb(0x7A, 0x5B, 0x7F);
            }
            else
            {
                int on = model.Steps.Count(s => !s.Disabled);
                kind = Loc.T("Выход"); title = Loc.T("Сечение");
                sub = Loc.F("включено узлов: {0} из {1}", on, model.Steps.Count);
                color = Color.FromRgb(0x2E, 0x7D, 0x4F);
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
                Opacity = disabled ? 0.5 : 1.0,
                Tag = n
            };

            box.MouseLeftButtonDown += OnNodeDown;
            box.MouseMove += OnNodeMove;
            box.MouseLeftButtonUp += OnNodeUp;
            if (step != null) box.ContextMenu = NodeMenu(step);
            return box;
        }

        private static UIElement RightDocked(UIElement e)
        {
            DockPanel.SetDock(e, Dock.Right);
            return e;
        }

        private Ellipse MakePort(Node n)
        {
            bool isResult = (string)(n.Key as string) == "result";
            var step = n.Key as Step;
            bool off = step != null && step.Disabled;

            var port = new Ellipse
            {
                Width = PortR * 2,
                Height = PortR * 2,
                Stroke = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x4F)),
                StrokeThickness = 1.6,
                Fill = off ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x4F)),
                Tag = n,
                Cursor = step != null ? Cursors.Cross : Cursors.Arrow,
                ToolTip = isResult ? Loc.T("Сюда тянут провод от узла, чтобы включить его в построение")
                        : step != null ? Loc.T("Протяните провод от этого кружка к узлу «Сечение», чтобы включить узел в построение")
                        : null
            };

            if (step != null)
            {
                port.MouseLeftButtonDown += OnPortDown;
                port.MouseMove += OnPortMove;
                port.MouseLeftButtonUp += OnPortUp;
            }
            else
            {
                port.IsHitTestVisible = false;
                port.Fill = Brushes.White;
            }

            return port;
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
            Color c = w.ToResult ? Color.FromArgb(200, 0x2E, 0x7D, 0x4F)
                    : w.FromInput ? Color.FromArgb(150, 0x8A, 0x96, 0xA8)
                    : Color.FromRgb(0x4A, 0x6F, 0x9C);

            var p = new Path
            {
                Stroke = new SolidColorBrush(c),
                StrokeThickness = w.ToResult ? 1.6 : w.FromInput ? 1.2 : 1.8,
                IsHitTestVisible = !w.ToResult,
                ToolTip = w.ToResult
                    ? Loc.T("Провод включения: щёлкните и нажмите Delete (или дважды щёлкните), чтобы выключить узел")
                    : Loc.T("Зависимость: ") + string.Join(", ", w.Names)
            };

            if (w.Dim)
            {
                p.Opacity = 0.45;
                p.StrokeDashArray = new DoubleCollection { 3, 3 };
            }

            return p;
        }

        private ContextMenu WireMenu(Wire w)
        {
            var m = new ContextMenu();
            var item = new MenuItem { Header = Loc.T("Отсоединить (выключить узел)") };
            item.Click += (s, e) => Disconnect(w);
            m.Items.Add(item);
            return m;
        }

        private void UpdateWire(Wire w)
        {
            if (w.From.Box == null || w.To.Box == null) { w.Line.Data = null; if (w.Hit != null) w.Hit.Data = null; return; }

            var a = new Point(w.From.X + NodeW, w.From.Y + NodeH / 2.0);
            var b = new Point(w.To.X, w.To.Y + NodeH / 2.0);
            double dx = Math.Max(40.0, Math.Abs(b.X - a.X) / 2.0);

            var fig = new PathFigure { StartPoint = a };
            fig.Segments.Add(new BezierSegment(new Point(a.X + dx, a.Y), new Point(b.X - dx, b.Y), b, true));
            var geo = new PathGeometry(new[] { fig });
            w.Line.Data = geo;
            if (w.Hit != null) w.Hit.Data = geo;
        }

        private void SelectWire(Wire w)
        {
            if (_selectedWire != null && _selectedWire.Line != null)
            {
                _selectedWire.Line.Stroke = new SolidColorBrush(Color.FromArgb(200, 0x2E, 0x7D, 0x4F));
                _selectedWire.Line.StrokeThickness = 1.6;
            }

            _selectedWire = w;
            w.Line.Stroke = Brushes.OrangeRed;
            w.Line.StrokeThickness = 3;
        }

        /// <summary>Снять провод включения: шаг выключается и выпадает из построения.</summary>
        private void Disconnect(Wire w)
        {
            var step = w.From.Key as Step;
            if (step == null || step.Disabled) return;
            Session.Edit(() => step.Disabled = true);
        }

        private void Connect(Step step)
        {
            if (!step.Disabled) return;
            Session.Edit(() => step.Disabled = false);
        }

        private void Place(Node n)
        {
            SetLeft(n.Box, n.X);
            SetTop(n.Box, n.Y);

            if (n.Port != null)
            {
                bool isResult = n.Key is string && (string)n.Key == "result";
                SetLeft(n.Port, (isResult ? n.X : n.X + NodeW) - PortR);
                SetTop(n.Port, n.Y + NodeH / 2.0 - PortR);
            }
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
        //  МЫШЬ: выбор и перетаскивание узлов
        // ------------------------------------------------------------------

        private void OnNodeDown(object sender, MouseButtonEventArgs e)
        {
            Focus();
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
            else if ((string)node.Key != "result" && InputNodeClicked != null) InputNodeClicked((string)node.Key);
        }

        // ---- протягивание провода включения: от кружка узла к узлу «Сечение» ----

        private void OnPortDown(object sender, MouseButtonEventArgs e)
        {
            Focus();
            var port = (Ellipse)sender;
            _connectFrom = (Node)port.Tag;
            _tempWire = new Path
            {
                Stroke = Brushes.OrangeRed,
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 4, 3 },
                IsHitTestVisible = false
            };
            Children.Add(_tempWire);
            port.CaptureMouse();
            e.Handled = true;
        }

        private void OnPortMove(object sender, MouseEventArgs e)
        {
            if (_connectFrom == null || _tempWire == null) return;

            Point a = new Point(_connectFrom.X + NodeW, _connectFrom.Y + NodeH / 2.0);
            Point b = e.GetPosition(this);
            double dx = Math.Max(30.0, Math.Abs(b.X - a.X) / 2.0);

            var fig = new PathFigure { StartPoint = a };
            fig.Segments.Add(new BezierSegment(new Point(a.X + dx, a.Y), new Point(b.X - dx, b.Y), b, true));
            _tempWire.Data = new PathGeometry(new[] { fig });
        }

        private void OnPortUp(object sender, MouseButtonEventArgs e)
        {
            var port = (Ellipse)sender;
            port.ReleaseMouseCapture();

            Node from = _connectFrom;
            Point p = e.GetPosition(this);
            if (_tempWire != null) Children.Remove(_tempWire);
            _tempWire = null;
            _connectFrom = null;
            if (from == null) return;

            Node result;
            if (!_nodes.TryGetValue("result", out result)) return;

            // Бросили на узел «Сечение» (с запасом по краям, чтобы не целиться в пиксель).
            bool onResult = p.X >= result.X - 16 && p.X <= result.X + NodeW + 16 &&
                            p.Y >= result.Y - 12 && p.Y <= result.Y + NodeH + 12;
            var step = from.Key as Step;
            if (onResult && step != null) Connect(step);
            e.Handled = true;
        }

        // ------------------------------------------------------------------
        //  МЕНЮ УЗЛА И УДАЛЕНИЕ
        // ------------------------------------------------------------------

        private ContextMenu NodeMenu(Step step)
        {
            var m = new ContextMenu();

            var toggle = new MenuItem { Header = step.Disabled ? Loc.T("Включить в построение") : Loc.T("Выключить (отсоединить от сечения)") };
            toggle.Click += (s, e) => Session.Edit(() => step.Disabled = !step.Disabled);
            m.Items.Add(toggle);
            m.Items.Add(new Separator());

            var del = new MenuItem { Header = Loc.T("Удалить узел") };
            del.Click += (s, e) => DeleteNode(step, false);
            m.Items.Add(del);

            var delAll = new MenuItem { Header = Loc.T("Удалить узел и ненужные параметры и цели") };
            delAll.ToolTip = Loc.T("Вместе с узлом уйдут параметры и цели, на которые больше никто не ссылается");
            delAll.Click += (s, e) => DeleteNode(step, true);
            m.Items.Add(delAll);
            return m;
        }

        /// <summary>
        /// Удалить узел из модели. С withUnused — ещё и параметры с целями, оставшиеся без читателей
        /// (то, что приносит с собой шаблон); перед этим показывается список.
        /// </summary>
        public void DeleteNode(Step step, bool withUnused)
        {
            SectionModel model = Session.Model;
            int index = model.Steps.IndexOf(step);
            if (index < 0) return;

            List<string> names = new List<string>();
            if (withUnused)
            {
                // Считаем на копии: модель меняется только после согласия.
                SectionModel copy = ModelJson.FromJson(ModelJson.ToJson(model));
                copy.Steps.RemoveAt(index);

                List<ParamDef> ps; List<TargetDef> ts;
                ModelCleanup.Unused(copy, out ps, out ts);
                names.AddRange(ps.Select(p => p.Name));
                names.AddRange(ts.Select(t => t.Name));

                if (names.Count > 0 &&
                    MessageBox.Show(Loc.F("Вместе с узлом «{0}» будут удалены параметры и цели, на которые больше никто не ссылается:\n\n{1}",
                                          StepOps.Title(step), string.Join(", ", names)),
                                    Loc.T("Удаление узла"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    return;
            }

            Session.Edit(() =>
            {
                model.Steps.Remove(step);
                if (names.Count == 0) return;

                model.Params.RemoveAll(p => names.Contains(p.Name));
                model.Targets.RemoveAll(t => names.Contains(t.Name));
            });

            Session.Select(null);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Delete || Session == null) return;

            if (_selectedWire != null)
            {
                Disconnect(_selectedWire);
                e.Handled = true;
                return;
            }

            Step top = Session.Selected == null ? null : TopLevelOf(Session.Selected);
            if (top != null)
            {
                DeleteNode(top, false);
                e.Handled = true;
            }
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

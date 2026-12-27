using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.Editor
{
    /// <summary>
    /// Блок-схема построения, как в Subassembly Composer: элементы сверху вниз в порядке выполнения,
    /// решение — две ветки рядом, цикл и компонент — рамка со своей схемой внутри. Между элементами
    /// «+»: щелчок по нему предлагает элементы, на него же их тащат из палитры. Схема строится из модели
    /// заново после каждой правки.
    /// </summary>
    internal sealed class FlowChart : ScrollViewer
    {
        /// <summary>Формат перетаскивания из палитры.</summary>
        public const string KindFormat = "mse.element";
        private const string StepFormat = "mse.step";
        private const double CardWidth = 270;

        private readonly EditorSession _session;
        private readonly Dictionary<Step, Border> _cards = new Dictionary<Step, Border>();
        private readonly HashSet<Step> _collapsed = new HashSet<Step>();
        private Point _pressed;
        private Step _pressedStep;

        private Point? _panFrom;

        // Зажатое колесо мыши двигает схему.
        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                _panFrom = e.GetPosition(this);
                CaptureMouse();
                Cursor = Cursors.ScrollAll;
                e.Handled = true;
                return;
            }

            base.OnPreviewMouseDown(e);
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            if (_panFrom.HasValue)
            {
                Point p = e.GetPosition(this);
                ScrollToHorizontalOffset(HorizontalOffset - (p.X - _panFrom.Value.X));
                ScrollToVerticalOffset(VerticalOffset - (p.Y - _panFrom.Value.Y));
                _panFrom = p;
                return;
            }

            base.OnPreviewMouseMove(e);
        }

        protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Middle && _panFrom.HasValue)
            {
                _panFrom = null;
                ReleaseMouseCapture();
                Cursor = null;
                e.Handled = true;
                return;
            }

            base.OnPreviewMouseUp(e);
        }

        /// <summary>Пункт «сохранить компонент как заготовку» — делает окно, у него палитра заготовок.</summary>
        public Action<GroupStep> SaveAsTemplate;

        public FlowChart(EditorSession session)
        {
            _session = session;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xF9));
            Focusable = true;
        }

        // ------------------------------------------------------------------
        //  ПОСТРОЕНИЕ
        // ------------------------------------------------------------------

        public void Rebuild()
        {
            double x = HorizontalOffset, y = VerticalOffset;
            _cards.Clear();

            var root = new StackPanel { Margin = new Thickness(20, 12, 20, 40), HorizontalAlignment = HorizontalAlignment.Center };
            root.Children.Add(Terminal(Loc.T("Начало: точка присоединения")));
            root.Children.Add(List(_session.Model.Steps));
            root.Children.Add(Terminal(Loc.T("Конец сечения")));
            Content = root;

            ScrollToHorizontalOffset(x);
            ScrollToVerticalOffset(y);
            UpdateSelection();

            // Другая модель: схема шире окна (вложенные решения) — показать её середину, а не левый край.
            if (_centeredFor != _session.Model.Name)
            {
                _centeredFor = _session.Model.Name;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    UpdateLayout();
                    ScrollToHorizontalOffset(Math.Max(0, (ExtentWidth - ViewportWidth) / 2));
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        private string _centeredFor;

        private static UIElement Terminal(string text)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromRgb(0xDD, 0xE3, 0xEA)),
                Padding = new Thickness(14, 4, 14, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = Ui.Text(text, 11, false, Ui.Muted)
            };
        }

        private StackPanel List(List<Step> steps)
        {
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, MinWidth = CardWidth };
            panel.Children.Add(Connector(steps, 0));
            for (int i = 0; i < steps.Count; i++)
            {
                panel.Children.Add(Node(steps[i]));
                panel.Children.Add(Connector(steps, i + 1));
            }

            return panel;
        }

        // Место вставки: линия и «+».
        private UIElement Connector(List<Step> list, int index)
        {
            var plus = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                Background = Brushes.White, BorderBrush = Ui.NormalBorder, BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = "+", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -3, 0, 0), Foreground = Ui.Muted }
            };

            var holder = new Grid { Height = 30, Background = Brushes.Transparent, AllowDrop = true, HorizontalAlignment = HorizontalAlignment.Stretch };
            holder.Children.Add(new Border { Width = 1.5, Background = Ui.NormalBorder, HorizontalAlignment = HorizontalAlignment.Center });
            holder.Children.Add(plus);

            plus.MouseLeftButtonUp += (s, e) =>
            {
                var menu = new ContextMenu();
                foreach (ElementKind k in FlowActions.Palette)
                {
                    ElementKind kind = k;
                    var item = new MenuItem { Header = FlowActions.Title(kind), ToolTip = FlowActions.Hint(kind) };
                    item.Click += (a, b) => FlowActions.Insert(_session, list, index, kind);
                    menu.Items.Add(item);
                }

                menu.PlacementTarget = plus;
                menu.IsOpen = true;
                e.Handled = true;
            };

            holder.DragOver += (s, e) =>
            {
                bool ok = e.Data.GetDataPresent(KindFormat) ||
                          (e.Data.GetDataPresent(StepFormat) && CanMove((Step)e.Data.GetData(StepFormat), list));
                e.Effects = ok ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.None;
                plus.Background = ok ? Ui.Accent : Brushes.White;
                e.Handled = true;
            };
            holder.DragLeave += (s, e) => plus.Background = Brushes.White;
            holder.Drop += (s, e) =>
            {
                e.Handled = true;
                if (e.Data.GetDataPresent(KindFormat))
                    FlowActions.Insert(_session, list, index, (ElementKind)e.Data.GetData(KindFormat));
                else if (e.Data.GetDataPresent(StepFormat))
                    MoveTo((Step)e.Data.GetData(StepFormat), list, index);
            };
            return holder;
        }

        // Блок нельзя перетащить внутрь самого себя.
        private static bool CanMove(Step step, List<Step> to)
        {
            return StepOps.All(new List<Step> { step }).SelectMany(StepOps.Children).All(c => !ReferenceEquals(c, to));
        }

        private void MoveTo(Step step, List<Step> list, int index)
        {
            List<Step> from = StepOps.ParentList(_session.Model, step);
            if (from == null || !CanMove(step, list)) return;

            int at = from.IndexOf(step);
            if (ReferenceEquals(from, list) && (index == at || index == at + 1)) return;

            _session.Edit(() =>
            {
                from.RemoveAt(at);
                list.Insert(ReferenceEquals(from, list) && index > at ? index - 1 : index, step);
            });
            _session.Select(step);
        }

        private UIElement Node(Step s)
        {
            var iff = s as IfStep;
            if (iff != null)
            {
                var branches = new Grid();
                branches.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                branches.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                AddBranch(branches, 0, Loc.T("Да"), iff.Then);
                AddBranch(branches, 1, Loc.T("Нет"), iff.Else);
                return Frame(s, branches);
            }

            List<Step> body = StepOps.Children(s).FirstOrDefault();
            if (body == null) return Card(s);
            if (!_collapsed.Contains(s)) return Frame(s, List(body));

            TextBlock hidden = Ui.Text(Loc.T("свёрнуто: элементов ") + StepOps.Count(body), 11, false, Ui.Muted);
            hidden.Margin = new Thickness(8);
            return Frame(s, hidden);
        }

        private void AddBranch(Grid grid, int column, string title, List<Step> steps)
        {
            var box = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
            TextBlock t = Ui.Text(title, 11.5, true, Ui.Muted);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            box.Children.Add(t);
            box.Children.Add(List(steps));
            Grid.SetColumn(box, column);
            grid.Children.Add(box);
        }

        private UIElement Frame(Step s, UIElement inside)
        {
            var panel = new StackPanel();
            panel.Children.Add(Card(s));
            panel.Children.Add(inside);

            Color c = ColorOf(s);
            return new Border
            {
                BorderBrush = new SolidColorBrush(c),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(18, c.R, c.G, c.B)),
                Padding = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = panel
            };
        }

        private Border Card(Step s)
        {
            var text = new StackPanel { Margin = new Thickness(8, 4, 8, 5) };
            var head = new DockPanel();

            if (StepOps.Children(s).Any() && !(s is IfStep))
            {
                var fold = new TextBlock { Text = _collapsed.Contains(s) ? "▸" : "▾", Cursor = Cursors.Hand, Padding = new Thickness(6, 0, 0, 0) };
                fold.MouseLeftButtonDown += (a, e) =>
                {
                    if (!_collapsed.Remove(s)) _collapsed.Add(s);
                    e.Handled = true;
                    Rebuild();
                };
                DockPanel.SetDock(fold, Dock.Right);
                head.Children.Add(fold);
            }

            string title = s is LinkStep || s is PathStep || s is IfStep ? "" : " " + StepOps.Title(s);
            head.Children.Add(Ui.Text(StepOps.Kind(s) + title, 12, true));
            text.Children.Add(head);

            string summary = s is LinkStep ? StepOps.Title(s) + "  " + StepOps.Summary(s)
                           : s is PathStep ? string.Join("–", ((PathStep)s).Points) + "  " + string.Join(", ", ((PathStep)s).ShapeCodes)
                           : s is RepeatStep || s is LayersStep || s is IfStep || s is PointStep || s is LetStep ? StepOps.Summary(s)
                           : "";
            if (summary.Length > 0) text.Children.Add(Ui.Text(summary, 11, false, Ui.Muted));
            if (!string.IsNullOrEmpty(s.Comment)) text.Children.Add(Ui.Text(s.Comment, 10.5, false, Ui.Muted));

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new Border { Background = new SolidColorBrush(ColorOf(s)), CornerRadius = new CornerRadius(4, 0, 0, 4) });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            List<Issue> issues = _session.Issues.Where(i => ReferenceEquals(i.Step, s)).ToList();
            var card = new Border
            {
                Width = CardWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = Brushes.White,
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(5),
                Opacity = s.Disabled ? 0.45 : 1.0,
                Child = grid,
                Tag = issues.Any(i => i.Severity == Severity.Error),
                ToolTip = issues.Count == 0 ? null : string.Join("\n", issues.Select(i => i.Message))
            };

            card.MouseLeftButtonDown += (a, e) =>
            {
                Focus();
                _session.Select(s);
                _pressed = e.GetPosition(this);
                _pressedStep = s;
                e.Handled = true;
            };
            card.MouseMove += (a, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || !ReferenceEquals(_pressedStep, s)) return;
                Vector d = e.GetPosition(this) - _pressed;
                if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
                _pressedStep = null;
                DragDrop.DoDragDrop(card, new DataObject(StepFormat, s), DragDropEffects.Move);
            };
            card.ContextMenuOpening += (a, e) => { _session.Select(s); };
            card.ContextMenu = Menu(s);

            _cards[s] = card;
            return card;
        }

        private ContextMenu Menu(Step s)
        {
            var menu = new ContextMenu();
            Add(menu, Loc.T("Выше (раньше выполняется)"), () => _session.Edit(() => StepOps.Move(_session.Model, s, -1)));
            Add(menu, Loc.T("Ниже (позже выполняется)"), () => _session.Edit(() => StepOps.Move(_session.Model, s, 1)));
            Add(menu, Loc.T("Копия"), () => Duplicate(s));
            Add(menu, s.Disabled ? Loc.T("Включить") : Loc.T("Выключить"), () => _session.Edit(() => s.Disabled = !s.Disabled));
            var group = s as GroupStep;
            if (group != null) Add(menu, Loc.T("Сохранить как заготовку…"), () => { if (SaveAsTemplate != null) SaveAsTemplate(group); });
            menu.Items.Add(new Separator());
            Add(menu, Loc.T("Удалить"), () => Delete(s));
            Add(menu, Loc.T("Удалить и ненужные параметры и цели…"), () => DeleteWithUnused(s));
            return menu;
        }

        private static void Add(ContextMenu menu, string header, Action click)
        {
            var item = new MenuItem { Header = header };
            item.Click += (a, b) => click();
            menu.Items.Add(item);
        }

        // ------------------------------------------------------------------
        //  ДЕЙСТВИЯ
        // ------------------------------------------------------------------

        private void Duplicate(Step s)
        {
            Step copy = null;
            _session.Edit(() => copy = StepOps.Duplicate(_session.Model, s));
            if (copy != null) _session.Select(copy);
        }

        private void Delete(Step s)
        {
            if (StepOps.Count(new List<Step> { s }) > 6 &&
                MessageBox.Show(Loc.T("Удалить «") + StepOps.Title(s) + Loc.T("» со всем содержимым?"), Loc.T("Удаление шага"),
                                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _session.Edit(() => StepOps.Delete(_session.Model, s));
        }

        // Параметры и цели, на которые после удаления никто не ссылается; список показывается до удаления.
        private void DeleteWithUnused(Step s)
        {
            SectionModel probe = ModelJson.FromJson(ModelJson.ToJson(_session.Model));
            Step twin = StepAt(probe, _session.PathOf(s));
            if (twin == null) return;
            StepOps.Delete(probe, twin);

            List<ParamDef> parameters;
            List<TargetDef> targets;
            ModelCleanup.Unused(probe, out parameters, out targets);
            var names = parameters.Select(p => p.Name).Concat(targets.Select(t => t.Name)).ToList();

            if (MessageBox.Show(Loc.T("Удалить «") + StepOps.Title(s) + Loc.T("» и неиспользуемые параметры и цели?") +
                                "\n\n" + (names.Count == 0 ? Loc.T("(таких нет)") : string.Join(", ", names)),
                                Loc.T("Удаление шага"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _session.Edit(() =>
            {
                StepOps.Delete(_session.Model, s);
                _session.Model.Params.RemoveAll(p => names.Contains(p.Name));
                _session.Model.Targets.RemoveAll(t => names.Contains(t.Name));
            });
        }

        private static Step StepAt(SectionModel m, List<int> path)
        {
            List<Step> list = m.Steps;
            Step step = null;
            for (int k = 0; path != null && k < path.Count; k += 2)
            {
                step = list[path[k]];
                if (k + 1 < path.Count) list = StepOps.Children(step).ElementAt(path[k + 1]);
            }

            return step;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Step s = _session.Selected;
            if (s != null && e.Key == Key.Delete) { Delete(s); e.Handled = true; return; }
            if (s != null && e.Key == Key.D && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { Duplicate(s); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        public void UpdateSelection()
        {
            foreach (KeyValuePair<Step, Border> kv in _cards)
            {
                bool selected = ReferenceEquals(kv.Key, _session.Selected);
                bool error = (bool)kv.Value.Tag;
                kv.Value.BorderBrush = selected ? Ui.Accent : error ? Ui.ErrorBorder : Ui.NormalBorder;
                kv.Value.Background = selected ? new SolidColorBrush(Color.FromRgb(0xE8, 0xF1, 0xF8)) : Brushes.White;
            }

            Border card;
            if (_session.Selected != null && _cards.TryGetValue(_session.Selected, out card))
                Dispatcher.BeginInvoke(new Action(() => card.BringIntoView()), System.Windows.Threading.DispatcherPriority.Background);
        }

        private static Color ColorOf(Step s)
        {
            switch (s.TypeName)
            {
                case "point": return Color.FromRgb(0x2F, 0x6B, 0x9A);
                case "link": return Color.FromRgb(0x5B, 0x8C, 0x5A);
                case "path": return Color.FromRgb(0xC0, 0x8A, 0x3E);
                case "if": return Color.FromRgb(0x8E, 0x5B, 0xA8);
                case "layers": return Color.FromRgb(0xC2, 0x3B, 0x5A);
                case "repeat": return Color.FromRgb(0xC9, 0x6A, 0x2B);
                case "group": return Color.FromRgb(0x55, 0x66, 0x77);
                default: return Color.FromRgb(0x99, 0x99, 0x99);
            }
        }
    }
}

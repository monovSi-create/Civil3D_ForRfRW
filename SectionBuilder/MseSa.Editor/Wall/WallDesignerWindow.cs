using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MseSa.Model;
using MseSa.Templates.Wall;
using MseSa.Validation;

namespace MseSa.Editor.Wall
{
    /// <summary>
    /// Конструктор стены — простой вход в редактор сечений. Конструкция собирается из шести узлов (облицовка,
    /// омоноличивание, фундамент, основание, слой засыпки, георешётка): в каждом выбирается встроенная или своя
    /// деталь, либо рисуется новая. Как детали расставить — решает вшитая логика стены (<see cref="WallAssembler"/>),
    /// пользователь её не собирает. Справа — значения параметров по умолчанию, в центре — сечение.
    /// Узловой редактор остаётся «экспертным режимом»: он открывается на модели, собранной из конструкции.
    /// </summary>
    public sealed class WallDesignerWindow : Window
    {
        private const int UndoLimit = 80;

        private readonly IEditorHost _host;
        private WallDesign _design;
        private string _filePath;
        private bool _dirty;
        private readonly List<string> _undo = new List<string>();
        private readonly List<string> _redo = new List<string>();

        private SectionModel _model;
        private string _buildError;
        private List<Issue> _issues = new List<Issue>();
        private List<WallPart> _userParts = PartStore.Load();

        // Показ: сторона и цели (сами значения параметров — их значения по умолчанию).
        private double _flip = 1.0;
        private double? _previewTop, _previewBack;

        private readonly StackPanel _slots = new StackPanel { Margin = new Thickness(10) };
        private readonly StackPanel _values = new StackPanel { Margin = new Thickness(10) };
        private readonly ListBox _issueList = new ListBox { BorderThickness = new Thickness(0), MinHeight = 60 };
        private readonly PreviewControl _preview = new PreviewControl();
        private readonly TextBlock _previewNote = Ui.Text("", 11, false, Ui.ErrorBorder);
        private readonly TextBlock _status = Ui.Text("", 11.5, false, Ui.Muted);
        private string _valuesSignature;
        private bool _switching;

        /// <summary>Последнее открытое окно конструктора: плагин выносит его вперёд вместо второго.</summary>
        public static WallDesignerWindow Active { get; private set; }

        public WallDesignerWindow(IEditorHost host, WallDesign design = null, string path = null)
        {
            _host = host;
            _design = design ?? WallLibrary.Tw1Design();
            if (design != null) WallLibrary.RefreshBuiltIns(_design);
            _filePath = path;

            Title = Loc.T("Конструктор стены MSE");
            Width = 1400;
            Height = 880;
            MinWidth = 1000;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            // ---------- левая колонка: конструкция и узлы ----------
            var left = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _slots };

            // ---------- центр: сечение ----------
            var side = new ComboBox { Width = 110, Margin = new Thickness(0, 0, 6, 0), ToolTip = Loc.T("С какой стороны оси показать сечение") };
            side.Items.Add(Loc.T("Справа"));
            side.Items.Add(Loc.T("Слева"));
            side.SelectedIndex = 0;
            side.SelectionChanged += (s, e) => { _flip = side.SelectedIndex == 1 ? -1.0 : 1.0; RefreshPreview(true); };

            var head = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
            var fit = Ui.Button(Loc.T("Вписать"), () => { _preview.Fit(); _preview.InvalidateVisual(); }, Loc.T("Двойной щелчок по картинке — то же"));
            DockPanel.SetDock(fit, Dock.Right);
            DockPanel.SetDock(side, Dock.Right);
            head.Children.Add(fit);
            head.Children.Add(side);
            head.Children.Add(Ui.Text(Loc.T("Сечение стены"), 12.5, true, Ui.Accent));

            var center = new Grid();
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(head, 0);
            Grid.SetRow(_preview, 1);
            _previewNote.Margin = new Thickness(8, 2, 8, 4);
            Grid.SetRow(_previewNote, 2);
            center.Children.Add(head);
            center.Children.Add(_preview);
            center.Children.Add(_previewNote);

            // ---------- правая колонка: значения и проверка ----------
            var right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
            var valuesScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _values };
            var checkHead = Ui.Text(Loc.T("Проверка"), 12.5, true, Ui.Accent);
            checkHead.Margin = new Thickness(10, 6, 10, 2);
            Grid.SetRow(valuesScroll, 0);
            Grid.SetRow(checkHead, 1);
            Grid.SetRow(_issueList, 2);
            right.Children.Add(valuesScroll);
            right.Children.Add(checkHead);
            right.Children.Add(_issueList);

            var main = new Grid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400), MinWidth = 300 });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360), MinWidth = 260 });
            Grid.SetColumn(left, 0);
            var s1 = Splitter(); Grid.SetColumn(s1, 1);
            Grid.SetColumn(center, 2);
            var s2 = Splitter(); Grid.SetColumn(s2, 3);
            Grid.SetColumn(right, 4);
            main.Children.Add(left); main.Children.Add(s1); main.Children.Add(center); main.Children.Add(s2); main.Children.Add(right);

            var root = new DockPanel();
            ToolBar bar = BuildToolbar();
            DockPanel.SetDock(bar, Dock.Top);
            var statusBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xEF, 0xF2)),
                Padding = new Thickness(10, 4, 10, 4),
                Child = _status
            };
            DockPanel.SetDock(statusBar, Dock.Bottom);
            root.Children.Add(bar);
            root.Children.Add(statusBar);
            root.Children.Add(main);
            Content = root;

            CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (s, e) => Save(false)));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (s, e) => Undo(), (s, e) => e.CanExecute = _undo.Count > 0));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (s, e) => Redo(), (s, e) => e.CanExecute = _redo.Count > 0));
            InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Y, ModifierKeys.Control));

            Closing += (s, e) => { if (!_switching && !ConfirmDiscard()) e.Cancel = true; };
            Closed += (s, e) => { if (ReferenceEquals(Active, this)) Active = null; };
            Loaded += (s, e) => { Active = this; RefreshAll(); };
        }

        private static GridSplitter Splitter()
        {
            return new GridSplitter
            {
                Width = 5,
                ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = new SolidColorBrush(Color.FromRgb(0xD9, 0xDB, 0xE0))
            };
        }

        // ------------------------------------------------------------------
        //  ПАНЕЛЬ ИНСТРУМЕНТОВ
        // ------------------------------------------------------------------

        private ToolBar BuildToolbar()
        {
            var bar = new ToolBar();

            var menu = new ContextMenu();
            AddItem(menu, Loc.T("Стена TW1 с дренажом"), () => LoadNew(WallLibrary.Tw1Design()));
            AddItem(menu, Loc.T("Стена из блоков с омоноличиванием"), () => LoadNew(WallLibrary.SimpleDesign()));
            var newButton = new Button { Content = Loc.T("Новая ▾"), Padding = new Thickness(8, 3, 8, 3), ContextMenu = menu };
            newButton.Click += (s, e) => { menu.PlacementTarget = newButton; menu.IsOpen = true; };

            bar.Items.Add(newButton);
            bar.Items.Add(Tool(Loc.T("Открыть…"), Open));
            bar.Items.Add(Tool(Loc.T("Сохранить"), () => Save(false)));
            bar.Items.Add(Tool(Loc.T("Сохранить как…"), () => Save(true)));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool(Loc.T("Отменить"), Undo));
            bar.Items.Add(Tool(Loc.T("Повторить"), Redo));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool(Loc.T("Создать пакет для Civil 3D…"), CreatePackage));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool(Loc.T("Экспертный режим (узлы)…"), OpenExpert));
            bar.Items.Add(new Separator());

            var lang = new ComboBox { Width = 100, ToolTip = "Язык / Language" };
            lang.Items.Add("Русский");
            lang.Items.Add("English");
            lang.SelectedIndex = Loc.English ? 1 : 0;
            lang.SelectionChanged += (s, e) =>
            {
                bool english = lang.SelectedIndex == 1;
                if (english != Loc.English) SwitchLanguage(english);
            };
            bar.Items.Add(lang);
            return bar;
        }

        private static Button Tool(string text, Action click)
        {
            var b = new Button { Content = text, Padding = new Thickness(8, 3, 8, 3) };
            b.Click += (s, e) => click();
            return b;
        }

        private static void AddItem(ContextMenu m, string header, Action click)
        {
            var i = new MenuItem { Header = header };
            i.Click += (s, e) => click();
            m.Items.Add(i);
        }

        private void SwitchLanguage(bool english)
        {
            Loc.English = english;
            var next = new WallDesignerWindow(_host, _design, _filePath)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = Left, Top = Top, Width = ActualWidth, Height = ActualHeight, WindowState = WindowState
            };
            next._dirty = _dirty;
            next._undo.AddRange(_undo);
            next._redo.AddRange(_redo);

            IntPtr owner = new System.Windows.Interop.WindowInteropHelper(this).Owner;
            if (owner != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(next).Owner = owner;

            _switching = true;
            next.Show();
            Close();
        }

        // ------------------------------------------------------------------
        //  ПРАВКИ И ОТМЕНА
        // ------------------------------------------------------------------

        private void Edit(Action change)
        {
            _undo.Add(WallDesignJson.ToJson(_design));
            if (_undo.Count > UndoLimit) _undo.RemoveAt(0);
            _redo.Clear();
            change();
            _dirty = true;
            RefreshAll();
        }

        private void Undo() { Swap(_undo, _redo); }
        private void Redo() { Swap(_redo, _undo); }

        private void Swap(List<string> from, List<string> to)
        {
            if (from.Count == 0) return;
            to.Add(WallDesignJson.ToJson(_design));
            _design = WallDesignJson.FromJson(from[from.Count - 1]);
            from.RemoveAt(from.Count - 1);
            _dirty = true;
            _valuesSignature = null;
            RefreshAll();
        }

        // ------------------------------------------------------------------
        //  ПЕРЕСТРОЕНИЕ
        // ------------------------------------------------------------------

        private void RefreshAll()
        {
            try
            {
                _model = WallAssembler.Build(_design);
                _buildError = null;
                _issues = ModelValidator.Validate(_model);
            }
            catch (Exception ex)
            {
                _model = null;
                _buildError = ex.Message;
                _issues = new List<Issue>();
            }

            // Поле, которое только что отдало значение, не пересоздаётся: иначе Tab терял бы фокус.
            bool quiet = Ui.Committing;
            if (!quiet) Dispatcher.BeginInvoke(new Action(BuildSlots), DispatcherPriority.Background);
            BuildValues(quiet);
            RefreshIssues();
            RefreshPreview(false);
            Title = Loc.T("Конструктор стены MSE — ") + _design.Display + " (" + _design.Name + ")" + (_dirty ? " *" : "");
        }

        private Dictionary<string, double> PreviewTargets()
        {
            var t = new Dictionary<string, double>();
            if (_previewTop.HasValue) t["TopProfile"] = _previewTop.Value;
            if (_previewBack.HasValue) t["BackBoundary"] = _previewBack.Value;
            return t;
        }

        private void RefreshPreview(bool keepStatus)
        {
            PreviewResult r = _model == null ? new PreviewResult { Error = _buildError } : WallPreview.Run(_model, _flip, PreviewTargets());
            _preview.SetResult(r);
            _previewNote.Text = r.Error ?? "";

            int errors = _issues.Count(i => i.Severity == Severity.Error) + (_buildError != null ? 1 : 0);
            _status.Foreground = r.Error != null || errors > 0 ? Ui.ErrorBorder : Ui.Muted;
            _status.Text = (string.IsNullOrEmpty(_filePath) ? Loc.T("не сохранено") : _filePath) +
                (_model != null ? Loc.T("   |   параметров: ") + _model.Params.Count : "") +
                Loc.T("   |   ошибок: ") + errors +
                (r.Geometry != null ? Loc.T("   |   точек: ") + r.Geometry.Points.Count + Loc.T(", фигур: ") + r.Geometry.Shapes.Count : "") +
                (r.Error != null ? Loc.T("   |   ОШИБКА ПОСТРОЕНИЯ") : "");
        }

        private void RefreshIssues()
        {
            _issueList.Items.Clear();
            if (_buildError != null)
                _issueList.Items.Add(new ListBoxItem { Content = new TextBlock { Text = _buildError, TextWrapping = TextWrapping.Wrap }, Foreground = Ui.ErrorBorder });

            foreach (Issue i in _issues)
                _issueList.Items.Add(new ListBoxItem
                {
                    Content = new TextBlock { Text = i.ToString(), TextWrapping = TextWrapping.Wrap },
                    Foreground = i.Severity == Severity.Error ? Ui.ErrorBorder : Brushes.DarkGoldenrod
                });

            if (_buildError == null && _issues.Count == 0)
                _issueList.Items.Add(new ListBoxItem { Content = Loc.T("Замечаний нет: конструкцию можно собрать в пакет."), Foreground = Brushes.SeaGreen });
        }

        // ------------------------------------------------------------------
        //  ЛЕВАЯ КОЛОНКА: КОНСТРУКЦИЯ И УЗЛЫ
        // ------------------------------------------------------------------

        private sealed class PartEntry
        {
            public WallPart Part;          // null — «нет»
            public bool User;
            public bool Embedded;          // есть только в конструкции (из файла)
            public override string ToString()
            {
                if (Part == null) return Loc.T("— нет —");
                return (User ? "★ " : Embedded ? "● " : "") + Loc.T(Part.Display);
            }
        }

        private void BuildSlots()
        {
            _slots.Children.Clear();

            // Конструкция: название и имя.
            var info = Card();
            var form = new FormPanel();
            form.Row(Loc.T("Название"), Ui.Field(_design.Display, v => Edit(() => _design.Display = v)), Loc.T("Как конструкция названа на палитре Civil 3D"));
            form.Row(Loc.T("Имя"), Ui.Field(_design.Name, v => Edit(() => _design.Name = v),
                v => ModelValidator.IsIdentifier(v) ? null : Loc.T("латиница, цифры и _, не с цифры")), Loc.T("Имя класса подсборки и файла пакета"));
            form.Row(Loc.T("Описание"), Ui.Field(_design.Description ?? "", v => Edit(() => _design.Description = v), null, true));
            ((StackPanel)info.Child).Children.Add(Ui.Text(Loc.T("Конструкция"), 13.5, true, Ui.Accent));
            ((StackPanel)info.Child).Children.Add(form);
            _slots.Children.Add(info);

            var hint = Ui.Text(Loc.T("Выберите деталь для каждого узла или нарисуйте свою. Как детали расставить по высоте и слоям, решает логика стены: ряды по высоте, слои между георешётками, омоноличивание до верха."),
                               11, false, Ui.Muted);
            hint.Margin = new Thickness(2, 0, 2, 8);
            _slots.Children.Add(hint);

            foreach (PartKind k in WallAssembler.Kinds) _slots.Children.Add(Slot(k));
        }

        private static Border Card()
        {
            return new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xD0, 0xD4, 0xDA)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Background = Brushes.White,
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new StackPanel()
            };
        }

        private UIElement Slot(PartKind kind)
        {
            Border card = Card();
            var sp = (StackPanel)card.Child;
            sp.Children.Add(Ui.Text(Loc.T(WallAssembler.KindDisplay(kind)), 13, true, Ui.Accent));

            WallPart current = _design.Get(kind);
            var entries = new List<PartEntry>();
            if (!WallAssembler.Required(kind)) entries.Add(new PartEntry());
            foreach (WallPart p in WallLibrary.OfKind(kind)) entries.Add(new PartEntry { Part = p });
            foreach (WallPart p in _userParts.Where(p => p.Kind == kind)) entries.Add(new PartEntry { Part = p, User = true });
            if (current != null && !entries.Any(e => e.Part != null && e.Part.Id == current.Id))
                entries.Add(new PartEntry { Part = current, Embedded = true });

            var combo = new ComboBox { Margin = new Thickness(0, 6, 0, 4), Padding = new Thickness(4, 3, 4, 3) };
            foreach (PartEntry e in entries) combo.Items.Add(e);
            combo.SelectedItem = entries.FirstOrDefault(e => current == null ? e.Part == null : e.Part != null && e.Part.Id == current.Id);
            combo.SelectionChanged += (s, e) =>
            {
                var entry = combo.SelectedItem as PartEntry;
                if (entry == null) return;
                WallPart now = _design.Get(kind);
                if (entry.Part == null ? now == null : now != null && now.Id == entry.Part.Id) return;
                Edit(() => _design.Set(kind, entry.Part == null ? null : entry.Part.Clone()));
            };
            sp.Children.Add(combo);

            if (current != null && !string.IsNullOrEmpty(current.Description))
                sp.Children.Add(Ui.Text(Loc.T(current.Description), 11, false, Ui.Muted));

            var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            buttons.Children.Add(Ui.Button(Loc.T("Нарисовать свою…"), () => EditPart(kind, null),
                Loc.T("Новая деталь из точек, связей и фигур в своей системе координат")));

            var change = Ui.Button(Loc.T("Изменить…"), () => EditPart(kind, current),
                Loc.T("Открыть деталь в конструкторе. Встроенная сохранится как своя копия"));
            change.IsEnabled = current != null && current.IsTable;
            if (current != null && !current.IsTable)
                change.ToolTip = Loc.T("Встроенная деталь со своей логикой (условия, циклы) правится только в экспертном режиме");
            ToolTipService.SetShowOnDisabled(change, true);
            buttons.Children.Add(change);

            WallPart userCurrent = current == null ? null : _userParts.FirstOrDefault(p => p.Id == current.Id);
            if (userCurrent != null)
                buttons.Children.Add(Ui.Button(Loc.T("Удалить из списка"), () => DeleteUserPart(userCurrent),
                    Loc.T("Удалить свою деталь из библиотеки. В этой конструкции она останется")));
            sp.Children.Add(buttons);

            if (kind == PartKind.Geogrid && current != null) sp.Children.Add(GradesPanel());
            return card;
        }

        private UIElement GradesPanel()
        {
            var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            sp.Children.Add(Ui.Text(Loc.T("Марки снизу вверх и число слоёв каждой (больше, чем помещается, — до верха):"), 11, false, Ui.Muted));

            for (int k = 0; k < _design.Grades.Count; k++)
            {
                int index = k;
                GradeDef g = _design.Grades[k];
                var row = new Grid { Margin = new Thickness(0, 3, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBox name = Ui.Field(g.Name, v => Edit(() => g.Name = v.Trim()), v => string.IsNullOrWhiteSpace(v) ? Loc.T("нужно название") : null);
                TextBox count = Ui.Field(g.Count.ToString(CultureInfo.InvariantCulture), v =>
                {
                    int n;
                    if (int.TryParse(v, out n) && n >= 0) Edit(() => g.Count = Math.Min(n, 60));
                }, v => { int n; return int.TryParse(v, out n) && n >= 0 && n <= 60 ? null : Loc.T("целое от 0 до 60"); });
                count.Margin = new Thickness(4, 0, 4, 0);
                count.ToolTip = Loc.T("Число слоёв этой марки (параметр подсборки, правится и в Civil 3D)");

                var del = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0), ToolTip = Loc.T("Убрать марку") };
                del.IsEnabled = _design.Grades.Count > 1;
                del.Click += (s, e) => Edit(() => _design.Grades.RemoveAt(index));

                Grid.SetColumn(name, 0); Grid.SetColumn(count, 1); Grid.SetColumn(del, 2);
                row.Children.Add(name); row.Children.Add(count); row.Children.Add(del);
                sp.Children.Add(row);
            }

            var add = Ui.Button(Loc.T("+ марка"), () => Edit(() => _design.Grades.Add(new GradeDef { Name = "RE" + (500 + 10 * _design.Grades.Count), Count = 0 })));
            add.Margin = new Thickness(0, 4, 0, 0);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(add);
            return sp;
        }

        // ------------------------------------------------------------------
        //  СВОИ ДЕТАЛИ
        // ------------------------------------------------------------------

        /// <summary>
        /// Открыть конструктор детали. Пустая — новая деталь (начинается с простой встроенной своего узла);
        /// встроенная — сохранится своей копией; своя — перезапишется.
        /// </summary>
        private void EditPart(PartKind kind, WallPart start)
        {
            WallPart seed;
            bool isUser = start != null && _userParts.Any(p => p.Id == start.Id);
            if (start == null)
            {
                WallPart sample = WallLibrary.OfKind(kind).FirstOrDefault(p => p.IsTable);
                seed = sample != null ? sample.Clone() : new WallPart { Kind = kind };
                seed.Display = Loc.T("Моя деталь");
                seed.Description = "";
                seed.Id = PartStore.NewId();
            }
            else
            {
                seed = start.Clone();
                if (!isUser) { seed.Id = PartStore.NewId(); seed.Display = start.Display + Loc.T(" (копия)"); }
            }

            seed.BuiltIn = false;
            var dlg = new PartEditorDialog(_design, seed, _flip) { Owner = this };
            if (dlg.ShowDialog() != true || dlg.Result == null) return;

            try
            {
                PartStore.Save(dlg.Result);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.T("Деталь не сохранена в библиотеку"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _userParts = PartStore.Load();
            Edit(() => _design.Set(kind, dlg.Result.Clone()));
        }

        private void DeleteUserPart(WallPart p)
        {
            if (MessageBox.Show(this, Loc.F("Удалить свою деталь «{0}» из библиотеки? В этой конструкции она останется.", p.Display),
                                Loc.T("Удалить деталь"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try
            {
                PartStore.Delete(p);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.T("Деталь не удалена"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _userParts = PartStore.Load();
            BuildSlots();
        }

        // ------------------------------------------------------------------
        //  ПРАВАЯ КОЛОНКА: ЗНАЧЕНИЯ
        // ------------------------------------------------------------------

        private void BuildValues(bool quiet)
        {
            string signature = _model == null ? "" : string.Join("|", _model.Params.Select(p => p.Name)) + (_previewTop.HasValue ? "T" : "") + (_previewBack.HasValue ? "B" : "");
            if (quiet && signature == _valuesSignature) return;
            _valuesSignature = signature;

            _values.Children.Clear();
            _values.Children.Add(Ui.Text(Loc.T("Параметры по умолчанию"), 13.5, true, Ui.Accent));
            var note = Ui.Text(Loc.T("Значения, с которыми конструкция встанет на палитру; в Civil 3D их можно менять у каждой сборки."), 11, false, Ui.Muted);
            note.Margin = new Thickness(0, 0, 0, 6);
            _values.Children.Add(note);

            if (_model == null) return;

            var gradeParams = new HashSet<string>(Enumerable.Range(0, _design.Grades.Count).Select(k => WallAssembler.GradeParam(_design, k)));
            foreach (IGrouping<string, ParamDef> group in _model.Params.Where(p => !gradeParams.Contains(p.Name)).GroupBy(p => p.Group ?? "Общее"))
            {
                TextBlock gh = Ui.Text(Loc.T(group.Key), 12, true);
                gh.Margin = new Thickness(0, 8, 0, 2);
                _values.Children.Add(gh);

                var form = new FormPanel();
                form.ColumnDefinitions[0].Width = new GridLength(170);
                foreach (ParamDef p in group) form.Row(p.DisplayOrName, ValueField(p), p.Name + (string.IsNullOrEmpty(p.Description) ? "" : " — " + p.Description));
                _values.Children.Add(form);
            }

            // Цели — только для показа: в Civil 3D их задают в коридоре.
            TextBlock th = Ui.Text(Loc.T("Показать с целями коридора"), 12, true);
            th.Margin = new Thickness(0, 12, 0, 2);
            _values.Children.Add(th);
            var tf = new FormPanel();
            tf.ColumnDefinitions[0].Width = new GridLength(170);
            tf.Row(Loc.T("Верхний профиль, м"), TargetField(_previewTop, v => _previewTop = v), Loc.T("Высота стены от точки присоединения. Пусто — по параметру «Высота стены без профиля»"));
            tf.Row(Loc.T("Тыльная граница, м"), TargetField(_previewBack, v => _previewBack = v), Loc.T("Смещение тыльной границы засыпки от оси. Пусто — по длине георешёток"));
            _values.Children.Add(tf);
        }

        private UIElement TargetField(double? value, Action<double?> set)
        {
            return Ui.Field(value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "", v =>
            {
                double d;
                set(TryNumber(v, out d) ? d : (double?)null);
                RefreshPreview(false);
            }, v => string.IsNullOrWhiteSpace(v) || TryNumber(v, out _) ? null : Loc.T("число или пусто"));
        }

        private static bool TryNumber(string text, out double v)
        {
            return double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        private UIElement ValueField(ParamDef p)
        {
            if (p.Kind == ParamKind.Enum && p.Items.Count > 0)
            {
                double cur = p.Default is double ? (double)p.Default : 0.0;
                var c = new ComboBox { Padding = new Thickness(3, 2, 3, 2) };
                foreach (EnumItem it in p.Items) c.Items.Add(it.Display);
                c.SelectedIndex = Math.Max(0, p.Items.FindIndex(it => Math.Abs(it.Value - cur) < 1e-9));
                c.SelectionChanged += (s, e) =>
                {
                    if (c.SelectedIndex >= 0) Edit(() => _design.Values[p.Name] = (double)p.Items[c.SelectedIndex].Value);
                };
                return c;
            }

            if (p.Kind == ParamKind.Bool)
                return Ui.Check("", p.Default is bool && (bool)p.Default, v => Edit(() => _design.Values[p.Name] = v ? 1.0 : 0.0));

            if (p.Kind == ParamKind.String)
                return Ui.Field(Convert.ToString(p.Default, CultureInfo.InvariantCulture), v => Edit(() => _design.Values[p.Name] = v));

            string text = p.Default is double ? ((double)p.Default).ToString(CultureInfo.InvariantCulture) : "0";
            return Ui.Field(text, v =>
            {
                double d;
                if (!TryNumber(v, out d)) return;
                if (p.Kind == ParamKind.Long) d = Math.Round(d);
                Edit(() => _design.Values[p.Name] = d);
            }, v =>
            {
                double d;
                if (!TryNumber(v, out d)) return Loc.T("нужно число");
                if (p.Kind == ParamKind.Long && Math.Abs(d - Math.Round(d)) > 1e-9) return Loc.T("нужно целое");
                if (p.Min.HasValue && d < p.Min.Value) return Loc.T("не меньше ") + p.Min.Value.ToString(CultureInfo.InvariantCulture);
                if (p.Max.HasValue && d > p.Max.Value) return Loc.T("не больше ") + p.Max.Value.ToString(CultureInfo.InvariantCulture);
                return null;
            });
        }

        // ------------------------------------------------------------------
        //  ФАЙЛЫ, ПАКЕТ, ЭКСПЕРТНЫЙ РЕЖИМ
        // ------------------------------------------------------------------

        private void LoadNew(WallDesign d)
        {
            if (!ConfirmDiscard()) return;
            Replace(d, null);
        }

        private void Replace(WallDesign d, string path)
        {
            WallLibrary.RefreshBuiltIns(d);
            _design = d;
            _filePath = path;
            _dirty = false;
            _undo.Clear();
            _redo.Clear();
            _valuesSignature = null;
            _preview.Fit();
            RefreshAll();
            _preview.Fit();
            _preview.InvalidateVisual();
        }

        private void Open()
        {
            if (!ConfirmDiscard()) return;
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Конструкция стены (*.json)|*.json"), Title = Loc.T("Открыть конструкцию") };
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                string text = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                if (!WallDesignJson.IsDesign(text))
                {
                    // Модель узлового редактора: открыть там, конструктор её не разберёт на узлы.
                    if (MessageBox.Show(this, Loc.T("Это модель сечения, а не конструкция стены. Открыть её в экспертном режиме?"),
                                        Loc.T("Открыть"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        ShowExpert(ModelJson.FromJson(text));
                    return;
                }

                Replace(WallDesignJson.FromJson(text), dlg.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.T("Файл не прочитан"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private bool Save(bool saveAs)
        {
            string path = _filePath;
            if (saveAs || string.IsNullOrEmpty(path))
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = Loc.T("Конструкция стены (*.json)|*.json"),
                    FileName = _design.Name + ".wall.json",
                    Title = Loc.T("Сохранить конструкцию")
                };
                if (dlg.ShowDialog(this) != true) return false;
                path = dlg.FileName;
            }

            try
            {
                File.WriteAllText(path, WallDesignJson.ToJson(_design), new UTF8Encoding(false));
                _filePath = path;
                _dirty = false;
                RefreshAll();
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.T("Не сохранено"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private bool ConfirmDiscard()
        {
            if (!_dirty) return true;
            MessageBoxResult r = MessageBox.Show(this, Loc.T("Сохранить изменения в конструкции «") + _design.Display + "»?",
                Loc.T("Несохранённые изменения"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            return r == MessageBoxResult.No || Save(false);
        }

        private void CreatePackage()
        {
            if (_model == null || ModelValidator.HasErrors(_issues))
            {
                MessageBox.Show(this, Loc.T("В конструкции есть ошибки — пакет не соберётся. Они перечислены справа внизу, в «Проверке»."),
                    Loc.T("Создать пакет"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            new GenerateDialog(_host, _model) { Owner = this }.ShowDialog();
        }

        private void OpenExpert()
        {
            if (_model == null)
            {
                MessageBox.Show(this, _buildError ?? "", Loc.T("Экспертный режим"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            MessageBox.Show(this,
                Loc.T("В экспертном режиме откроется модель, собранная из конструкции: шаги, циклы и выражения логики стены. Правки там в конструктор не возвращаются — это отдельная модель, её сохраняют отдельным файлом."),
                Loc.T("Экспертный режим"), MessageBoxButton.OK, MessageBoxImage.Information);
            ShowExpert(ModelJson.FromJson(ModelJson.ToJson(_model)));
        }

        private void ShowExpert(SectionModel m)
        {
            var w = new EditorWindow(_host, m);
            IntPtr owner = new System.Windows.Interop.WindowInteropHelper(this).Owner;
            if (owner != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(w).Owner = owner;
            w.Show();
        }
    }
}

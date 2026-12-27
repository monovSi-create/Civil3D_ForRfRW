using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MseSa.Model;
using MseSa.Templates;
using MseSa.Validation;

namespace MseSa.Editor
{
    /// <summary>
    /// Редактор сечений армогрунтовых стен. Слева — палитра элементов и заготовки, в центре — блок-схема
    /// построения, справа — предпросмотр сечения и вкладки: свойства элемента, значения предпросмотра,
    /// параметры, цели, правила вдоль коридора, проверка, сведения о модели.
    /// Всё, что показывают окна, строится из одной модели в <see cref="EditorSession"/>.
    /// </summary>
    public sealed class EditorWindow : Window
    {
        private readonly IEditorHost _host;
        private readonly EditorSession _session;

        private readonly TemplatePalette _palette;
        private readonly FlowChart _chart;
        private readonly PreviewControl _preview;
        private readonly TextBlock _previewNote;
        private readonly StepEditor _stepEditor;
        private readonly IRefreshable _params, _targets, _rules;
        private readonly PreviewInputs _inputs;
        private readonly ListBox _issues;
        private readonly ContentControl _modelForm;
        private readonly TabControl _right;
        private readonly TextBlock _status;

        private readonly Action _onChanged, _onSelection;
        private bool _switching;

        /// <summary>Последнее открытое окно: язык меняется заменой окна, и плагину нужно знать текущее.</summary>
        public static EditorWindow Active { get; private set; }

        public EditorWindow(IEditorHost host, SectionModel model = null)
            : this(host, new EditorSession(model ?? LayerExample.Build()))
        {
        }

        // Окно поверх уже существующего документа: так делается смена языка (интерфейс строится в конструкторе).
        private EditorWindow(IEditorHost host, EditorSession session)
        {
            _host = host;
            _session = session;

            Title = Loc.T("Редактор сечений MSE");
            Width = 1500;
            Height = 900;
            MinWidth = 1000;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            // ---------- панели ----------
            _palette = new TemplatePalette(_session);

            _chart = new FlowChart(_session) { SaveAsTemplate = SaveAsTemplate };
            _preview = new PreviewControl();
            _preview.Picked += s => _session.Select(s);
            _previewNote = Ui.Text("", 11, false, Ui.ErrorBorder);

            _stepEditor = new StepEditor(_session);
            _params = (IRefreshable)ModelEditors.Params(_session);
            _targets = (IRefreshable)ModelEditors.Targets(_session);
            _rules = (IRefreshable)ModelEditors.Rules(_session);
            _inputs = new PreviewInputs(_session, RefreshPreview);
            _issues = new ListBox { BorderThickness = new Thickness(0) };
            _issues.SelectionChanged += (s, e) =>
            {
                var item = _issues.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is Step) _session.Select((Step)item.Tag);
            };
            _modelForm = new ContentControl();
            _status = Ui.Text("", 11.5, false, Ui.Muted);

            // ---------- сборка окна ----------
            _right = new TabControl();
            _right.Items.Add(new TabItem { Header = Loc.T("Свойства"), Content = _stepEditor });
            _right.Items.Add(new TabItem { Header = Loc.T("Значения"), Content = _inputs });
            _right.Items.Add(new TabItem { Header = Loc.T("Параметры"), Content = _params });
            _right.Items.Add(new TabItem { Header = Loc.T("Цели"), Content = _targets });
            _right.Items.Add(new TabItem { Header = Loc.T("Правила"), Content = _rules });
            _right.Items.Add(new TabItem { Header = Loc.T("Проверка"), Content = _issues });
            _right.Items.Add(new TabItem { Header = Loc.T("Модель"), Content = _modelForm });

            var previewBox = new Grid();
            previewBox.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            previewBox.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
            var fit = Ui.Button(Loc.T("Вписать"), () => { _preview.Fit(); _preview.InvalidateVisual(); }, Loc.T("Двойной щелчок по картинке — то же"));
            DockPanel.SetDock(fit, Dock.Right);
            head.Children.Add(fit);
            head.Children.Add(Ui.Text(Loc.T("Сечение"), 12.5, true, Ui.Accent));
            Grid.SetRow(head, 0);
            Grid.SetRow(_preview, 1);
            previewBox.Children.Add(head);
            previewBox.Children.Add(_preview);

            var rightColumn = new Grid();
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.05, GridUnitType.Star) });
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var split2 = RowSplitter();
            Grid.SetRow(previewBox, 0); Grid.SetRow(split2, 1); Grid.SetRow(_right, 2);
            rightColumn.Children.Add(previewBox); rightColumn.Children.Add(split2); rightColumn.Children.Add(_right);

            var center = new Grid();
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var centerHead = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
            centerHead.Children.Add(Ui.Text(Loc.T("Блок-схема: выполняется сверху вниз"), 12.5, true, Ui.Accent));
            Grid.SetRow(centerHead, 0);
            Grid.SetRow(_chart, 1);
            center.Children.Add(centerHead); center.Children.Add(_chart);

            var main = new Grid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

            var left = new TabControl();
            left.Items.Add(new TabItem { Header = Loc.T("Элементы"), Content = Toolbox(_session) });
            left.Items.Add(new TabItem { Header = Loc.T("Заготовки"), Content = _palette });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 300 });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
            Grid.SetColumn(left, 0);
            var vs1 = ColumnSplitter();
            Grid.SetColumn(vs1, 1);
            Grid.SetColumn(center, 2);
            var vs2 = ColumnSplitter();
            Grid.SetColumn(vs2, 3);
            Grid.SetColumn(rightColumn, 4);
            main.Children.Add(left); main.Children.Add(vs1); main.Children.Add(center);
            main.Children.Add(vs2); main.Children.Add(rightColumn);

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

            // ---------- события ----------
            _onChanged = RefreshAll;
            _onSelection = () =>
            {
                _chart.UpdateSelection();
                _preview.Highlight(_session.Selected);
                // Выбор из списка замечаний не уводит со вкладки «Проверка».
                if (_session.Selected != null && _right.SelectedIndex != 5) _right.SelectedIndex = 0;
                if (!Ui.Committing) _stepEditor.Rebuild();
            };
            _session.Changed += _onChanged;
            _session.SelectionChanged += _onSelection;

            Closed += (s, e) =>
            {
                // Сессия переживает окно (смена языка), поэтому подписки снимаются.
                _session.Changed -= _onChanged;
                _session.SelectionChanged -= _onSelection;
                if (ReferenceEquals(Active, this)) Active = null;
            };

            Closing += OnClosing;
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (s, e) => Save(false)));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (s, e) => _session.Undo(), (s, e) => e.CanExecute = _session.CanUndo));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (s, e) => _session.Redo(), (s, e) => e.CanExecute = _session.CanRedo));
            InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Y, ModifierKeys.Control));

            Loaded += (s, e) => { Active = this; RefreshAll(); };
        }

        // У GridSplitter по умолчанию HorizontalAlignment = Right, и при "поведении по выравниванию" он двигает
        // собственную колонку и край уходит не туда, поэтому направление и соседи заданы явно.
        private static GridSplitter ColumnSplitter()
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

        private static GridSplitter RowSplitter()
        {
            return new GridSplitter
            {
                Height = 5,
                ResizeDirection = GridResizeDirection.Rows,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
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
            AddItem(menu, Loc.T("Пример: слои насыпи"), () => LoadNew(LayerExample.Build()));
            AddItem(menu, Loc.T("Эталон: стена МБ1"), () => LoadNew(Mb1Example.Build()));
            AddItem(menu, Loc.T("Стена: габариты (пустая основа)"), () => LoadNew(NewWall()));
            AddItem(menu, Loc.T("Стена TW1 целиком"), () => LoadNew(Tw1()));
            AddItem(menu, Loc.T("Щебёночный матрас со ступенью"), () => LoadNew(TemplateLibrary.SteppedCushion("MseSteppedCushion", Loc.T("Щебёночный матрас со ступенью"))));
            AddItem(menu, Loc.T("Совсем пустая"), () => LoadNew(Blank()));
            var newButton = new Button { Content = Loc.T("Новая ▾"), Padding = new Thickness(8, 3, 8, 3), ContextMenu = menu };
            newButton.Click += (s, e) => { menu.PlacementTarget = newButton; menu.IsOpen = true; };

            bar.Items.Add(newButton);
            bar.Items.Add(Tool(Loc.T("Открыть…"), Open));
            bar.Items.Add(Tool(Loc.T("Сохранить"), () => Save(false)));
            bar.Items.Add(Tool(Loc.T("Сохранить как…"), () => Save(true)));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool(Loc.T("Отменить"), () => _session.Undo()));
            bar.Items.Add(Tool(Loc.T("Повторить"), () => _session.Redo()));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool(Loc.T("Создать пакет для Civil 3D…"), CreatePackage));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool(Loc.T("Конструктор стены…"), OpenDesigner));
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

        /// <summary>
        /// Интерфейс строится в конструкторе, поэтому язык меняется заменой окна: новое окно работает с тем же
        /// документом (модель, отмена, выбор), на том же месте и с тем же размером.
        /// </summary>
        private void SwitchLanguage(bool english)
        {
            Loc.English = english;

            var next = new EditorWindow(_host, _session)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = Left, Top = Top, Width = ActualWidth, Height = ActualHeight,
                WindowState = WindowState
            };

            IntPtr owner = new System.Windows.Interop.WindowInteropHelper(this).Owner;
            if (owner != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(next).Owner = owner;

            _switching = true;
            next.Show();
            Close();
        }

        /// <summary>Выбрать шаг верхнего уровня по номеру (для снимка окна без мыши).</summary>
        public void SelectStep(int index)
        {
            if (index >= 0 && index < _session.Model.Steps.Count) _session.Select(_session.Model.Steps[index]);
        }

        // Палитра элементов: щелчок вставляет к выбранному, перетаскивание — на «+» в схеме.
        internal static UIElement Toolbox(EditorSession session)
        {
            var panel = new StackPanel { Margin = new Thickness(8) };
            panel.Children.Add(Ui.Text(Loc.T("Щелчок — добавить после выбранного (в рамку — внутрь). Или перетащите на «+» в нужном месте схемы."), 11.5, false, Ui.Muted));

            foreach (ElementKind k in FlowActions.Palette)
            {
                ElementKind kind = k;
                var content = new StackPanel();
                content.Children.Add(Ui.Text(FlowActions.Title(kind), 12.5, true));
                content.Children.Add(Ui.Text(FlowActions.Hint(kind), 10.5, false, Ui.Muted));
                var button = new Button
                {
                    Content = content, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 4, 8, 5),
                    HorizontalContentAlignment = HorizontalAlignment.Left
                };

                Point pressed = new Point();
                button.PreviewMouseLeftButtonDown += (s, e) => pressed = e.GetPosition(button);
                button.PreviewMouseMove += (s, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed) return;
                    Vector d = e.GetPosition(button) - pressed;
                    if (Math.Abs(d.X) > 6 || Math.Abs(d.Y) > 6)
                        DragDrop.DoDragDrop(button, new DataObject(FlowChart.KindFormat, kind), DragDropEffects.Copy);
                };
                button.Click += (s, e) => FlowActions.InsertAtSelection(session, kind);
                panel.Children.Add(button);
            }

            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel };
        }

        private void SaveAsTemplate(GroupStep group)
        {
            if (_session.Model.Steps.IndexOf(group) < 0)
            {
                MessageBox.Show(this, Loc.T("Выберите группу верхнего уровня: в шаблон сохраняются целые группы."),
                                Loc.T("Шаблон"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                _palette.SaveGroupAsTemplate(group, group.Name, MseSa.Templates.TemplateTab.Common);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.T("Шаблон не сохранён"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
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

        // ------------------------------------------------------------------
        //  МОДЕЛИ ДЛЯ «НОВАЯ»
        // ------------------------------------------------------------------

        private static SectionModel NewWall()
        {
            SectionModel m = ModelComposer.NewModel("MseWall", Loc.T("Стена"));
            ModelComposer.Add(m, TemplateLibrary.Find("mse.frame"));
            return m;
        }

        private static SectionModel Blank()
        {
            SectionModel m = ModelComposer.NewModel("MseSection", Loc.T("Сечение"));
            m.Params.Add(new ParamDef
            {
                Name = "Side", Kind = ParamKind.Enum, Default = 0.0, Display = Loc.T("Сторона"),
                Items = { new EnumItem { Key = "Right", Display = Loc.T("Справа"), Value = 0 }, new EnumItem { Key = "Left", Display = Loc.T("Слева"), Value = 1 } }
            });
            return m;
        }

        private static SectionModel Tw1()
        {
            SectionModel m = TemplateLibrary.Tw1Wall("MseTw1Wall", Loc.T("АГС TW1: стена с дренажом"));
            // Как в подсборке на VB счётчики по умолчанию нулевые, а сечение без георешёток неинтересно:
            // в новой модели стоит четыре слоя RE560 — любое число правится в «Параметрах».
            ParamDef p = m.FindParam("RE560Count");
            if (p != null) p.Default = 4.0;
            return m;
        }

        private void LoadNew(SectionModel m)
        {
            if (!ConfirmDiscard()) return;
            _session.Load(m, null);
        }

        // ------------------------------------------------------------------
        //  ФАЙЛЫ
        // ------------------------------------------------------------------

        private void Open()
        {
            if (!ConfirmDiscard()) return;

            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Модель сечения (*.json)|*.json"), Title = Loc.T("Открыть модель") };
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                // Конструкция стены открывается собранной моделью — уже без связи с файлом конструкции.
                string text = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                if (MseSa.Templates.Wall.WallDesignJson.IsDesign(text))
                {
                    MseSa.Templates.Wall.WallDesign d = MseSa.Templates.Wall.WallDesignJson.FromJson(text);
                    MseSa.Templates.Wall.WallLibrary.RefreshBuiltIns(d);
                    _session.Load(MseSa.Templates.Wall.WallAssembler.Build(d), null);
                }
                else
                    _session.Load(ModelJson.FromJson(text), dlg.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Loc.T("Файл не прочитан"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private bool Save(bool saveAs)
        {
            string path = _session.FilePath;
            if (saveAs || string.IsNullOrEmpty(path))
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = Loc.T("Модель сечения (*.json)|*.json"),
                    FileName = _session.Model.Name + ".json",
                    Title = Loc.T("Сохранить модель")
                };
                if (dlg.ShowDialog(this) != true) return false;
                path = dlg.FileName;
            }

            try
            {
                File.WriteAllText(path, ModelJson.ToJson(_session.Model), new UTF8Encoding(false));
                _session.MarkSaved(path);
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
            if (!_session.Dirty) return true;

            MessageBoxResult r = MessageBox.Show(this, Loc.T("Сохранить изменения в модели «") + _session.Model.Name + "»?",
                Loc.T("Несохранённые изменения"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            return r == MessageBoxResult.No || Save(false);
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_switching && !ConfirmDiscard()) e.Cancel = true;
        }

        /// <summary>Конструктор стены — отдельным окном; эта модель остаётся открытой здесь.</summary>
        private void OpenDesigner()
        {
            var w = new Wall.WallDesignerWindow(_host);
            IntPtr owner = new System.Windows.Interop.WindowInteropHelper(this).Owner;
            if (owner != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(w).Owner = owner;
            w.Show();
        }

        private void CreatePackage()
        {
            if (ModelValidator.HasErrors(_session.Issues))
            {
                MessageBox.Show(this, Loc.T("В модели есть ошибки — пакет не соберётся. Они перечислены на вкладке «Проверка»."),
                    Loc.T("Создать пакет"), MessageBoxButton.OK, MessageBoxImage.Warning);
                _right.SelectedIndex = 5;
                return;
            }

            new GenerateDialog(_host, _session.Model) { Owner = this }.ShowDialog();
        }

        // ------------------------------------------------------------------
        //  ПЕРЕСТРОЕНИЕ
        // ------------------------------------------------------------------

        /// <summary>
        /// Всё, что показано, строится заново из модели. Если правку только что подтвердило поле на панели
        /// свойств, сама эта панель не пересоздаётся: иначе Tab из поля в поле терял бы фокус.
        /// </summary>
        private void RefreshAll()
        {
            bool quiet = Ui.Committing;

            _chart.Rebuild();
            if (!quiet) _stepEditor.Rebuild();

            _params.Refresh(quiet);
            _targets.Refresh(quiet);
            _rules.Refresh(quiet);
            _inputs.Rebuild();
            if (!quiet) RebuildModelForm();

            RefreshIssues();
            RefreshPreview();
            RefreshTitle();
        }

        private void RefreshPreview()
        {
            PreviewResult r = _session.RunPreview();
            _preview.SetResult(r);
            _preview.Highlight(_session.Selected);
            _previewNote.Text = r.Error ?? "";

            if (r.Error != null) _status.Foreground = Ui.ErrorBorder;
            RefreshStatus(r);
        }

        private void RefreshIssues()
        {
            _issues.Items.Clear();
            foreach (Issue i in _session.Issues)
                _issues.Items.Add(new ListBoxItem
                {
                    Content = i.ToString(),
                    Tag = i.Step,
                    Foreground = i.Severity == Severity.Error ? Ui.ErrorBorder : Brushes.DarkGoldenrod
                });

            if (_session.Issues.Count == 0)
                _issues.Items.Add(new ListBoxItem { Content = Loc.T("Замечаний нет: модель можно собрать в пакет."), Foreground = Brushes.SeaGreen });

            ((TabItem)_right.Items[5]).Header = _session.Issues.Count == 0 ? Loc.T("Проверка ✓") : Loc.T("Проверка (") + _session.Issues.Count + ")";
        }

        private void RefreshStatus(PreviewResult r)
        {
            int errors = _session.Issues.Count(i => i.Severity == Severity.Error);
            int warnings = _session.Issues.Count - errors;

            _status.Foreground = r.Error != null || errors > 0 ? Ui.ErrorBorder : Ui.Muted;
            _status.Text = (string.IsNullOrEmpty(_session.FilePath) ? Loc.T("не сохранено") : _session.FilePath) +
                Loc.T("   |   шагов: ") + StepOps.Count(_session.Model.Steps) +
                Loc.T("   |   параметров: ") + _session.Model.Params.Count +
                Loc.T("   |   целей: ") + _session.Model.Targets.Count +
                Loc.T("   |   ошибок: ") + errors + Loc.T(", предупреждений: ") + warnings +
                (r.Geometry != null ? Loc.T("   |   точек: ") + r.Geometry.Points.Count + Loc.T(", фигур: ") + r.Geometry.Shapes.Count : "") +
                (r.Error != null ? Loc.T("   |   ОШИБКА ПОСТРОЕНИЯ") : "");
        }

        private void RefreshTitle()
        {
            Title = Loc.T("Редактор сечений MSE — ") + _session.Model.Display + " (" + _session.Model.Name + ")" + (_session.Dirty ? " *" : "");
        }

        private void RebuildModelForm()
        {
            SectionModel m = _session.Model;
            var f = new FormPanel { Margin = new Thickness(10) };
            f.Row(Loc.T("Имя"), Ui.Field(m.Name, v => _session.Edit(() => m.Name = v),
                v => ModelValidator.IsIdentifier(v) ? null : Loc.T("латиница, цифры и _, не с цифры")), Loc.T("Имя класса подсборки и файла пакета"));
            f.Row(Loc.T("Название"), Ui.Field(m.Display, v => _session.Edit(() => m.Display = v)), Loc.T("Как инструмент назван на палитре"));
            f.Row(Loc.T("Каталог"), Ui.Field(m.Category, v => _session.Edit(() => m.Category = v)), Loc.T("Вкладка каталога инструментов Civil 3D"));
            f.Row(Loc.T("Единицы"), Ui.Field(m.Units, v => _session.Edit(() => m.Units = v)));
            f.Row(Loc.T("Описание"), Ui.Field(m.Description ?? "", v => _session.Edit(() => m.Description = v), null, true));
            _modelForm.Content = f;
        }
    }
}

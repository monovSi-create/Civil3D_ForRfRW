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
    /// Редактор сечений армогрунтовых стен. Слева — заготовки по вкладкам, в центре — пространство узлов
    /// (шаги модели и провода между ними), справа — предпросмотр сечения и свойства: шаги, узел, параметры,
    /// цели, правила вдоль коридора, значения предпросмотра, проверка, сведения о модели.
    /// Всё, что показывают окна, строится из одной модели в <see cref="EditorSession"/>.
    /// </summary>
    public sealed class EditorWindow : Window
    {
        private readonly IEditorHost _host;
        private readonly EditorSession _session;

        private readonly TemplatePalette _palette;
        private readonly NodeCanvas _canvas;
        private readonly PreviewControl _preview;
        private readonly TextBlock _previewNote;
        private readonly StepTree _tree;
        private readonly StepEditor _stepEditor;
        private readonly IRefreshable _params, _targets, _rules;
        private readonly PreviewInputs _inputs;
        private readonly ListBox _issues;
        private readonly ContentControl _modelForm;
        private readonly TabControl _right;
        private readonly TextBlock _status;

        public EditorWindow(IEditorHost host, SectionModel model = null)
        {
            _host = host;
            _session = new EditorSession(model ?? NewWall());

            Title = "Редактор сечений MSE";
            Width = 1500;
            Height = 900;
            MinWidth = 1000;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            // ---------- панели ----------
            _palette = new TemplatePalette(_session);

            _canvas = new NodeCanvas { Session = _session };
            _canvas.InputNodeClicked += kind => _right.SelectedIndex = kind == "params" ? 2 : 3;

            _preview = new PreviewControl();
            _previewNote = Ui.Text("", 11, false, Ui.ErrorBorder);

            _tree = new StepTree(_session, () => _palette);
            _stepEditor = new StepEditor(_session);
            _params = (IRefreshable)ModelEditors.Params(_session);
            _targets = (IRefreshable)ModelEditors.Targets(_session);
            _rules = (IRefreshable)ModelEditors.Rules(_session);
            _inputs = new PreviewInputs(_session, RefreshPreview);
            _issues = new ListBox { BorderThickness = new Thickness(0) };
            _modelForm = new ContentControl();
            _status = Ui.Text("", 11.5, false, Ui.Muted);

            // ---------- сборка окна ----------
            var steps = new Grid();
            steps.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.1, GridUnitType.Star) });
            steps.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            steps.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(_tree, 0);
            var split = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch };
            Grid.SetRow(split, 1);
            Grid.SetRow(_stepEditor, 2);
            steps.Children.Add(_tree); steps.Children.Add(split); steps.Children.Add(_stepEditor);

            _right = new TabControl();
            _right.Items.Add(new TabItem { Header = "Шаги", Content = steps });
            _right.Items.Add(new TabItem { Header = "Значения", Content = _inputs });
            _right.Items.Add(new TabItem { Header = "Параметры", Content = _params });
            _right.Items.Add(new TabItem { Header = "Цели", Content = _targets });
            _right.Items.Add(new TabItem { Header = "Правила", Content = _rules });
            _right.Items.Add(new TabItem { Header = "Проверка", Content = _issues });
            _right.Items.Add(new TabItem { Header = "Модель", Content = _modelForm });

            var previewBox = new Grid();
            previewBox.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            previewBox.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var head = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
            var fit = Ui.Button("Вписать", () => { _preview.Fit(); _preview.InvalidateVisual(); }, "Двойной щелчок по картинке — то же");
            DockPanel.SetDock(fit, Dock.Right);
            head.Children.Add(fit);
            head.Children.Add(Ui.Text("Сечение", 12.5, true, Ui.Accent));
            Grid.SetRow(head, 0);
            Grid.SetRow(_preview, 1);
            previewBox.Children.Add(head);
            previewBox.Children.Add(_preview);

            var rightColumn = new Grid();
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.05, GridUnitType.Star) });
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var split2 = new GridSplitter { Height = 5, HorizontalAlignment = HorizontalAlignment.Stretch };
            Grid.SetRow(previewBox, 0); Grid.SetRow(split2, 1); Grid.SetRow(_right, 2);
            rightColumn.Children.Add(previewBox); rightColumn.Children.Add(split2); rightColumn.Children.Add(_right);

            var center = new Grid();
            center.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var centerHead = new DockPanel { Margin = new Thickness(8, 4, 8, 4) };
            var reset = Ui.Button("Расположить заново", () => _canvas.ResetLayout(), "Вернуть автоматическую раскладку узлов");
            DockPanel.SetDock(reset, Dock.Right);
            centerHead.Children.Add(reset);
            centerHead.Children.Add(Ui.Text("Узлы: порядок выполнения слева направо, провода — переменные и точки между шагами", 12.5, true, Ui.Accent));
            Grid.SetRow(centerHead, 0);
            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _canvas
            };
            Grid.SetRow(scroll, 1);
            center.Children.Add(centerHead); center.Children.Add(scroll);

            var main = new Grid();
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(500), MinWidth = 380 });
            Grid.SetColumn(_palette, 0);
            var vs1 = new GridSplitter { Width = 5, VerticalAlignment = VerticalAlignment.Stretch };
            Grid.SetColumn(vs1, 1);
            Grid.SetColumn(center, 2);
            var vs2 = new GridSplitter { Width = 5, VerticalAlignment = VerticalAlignment.Stretch };
            Grid.SetColumn(vs2, 3);
            Grid.SetColumn(rightColumn, 4);
            main.Children.Add(_palette); main.Children.Add(vs1); main.Children.Add(center);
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
            _session.Changed += RefreshAll;
            _session.SelectionChanged += () =>
            {
                _canvas.UpdateSelection();
                _tree.UpdateSelection();
                if (!Ui.Committing) _stepEditor.Rebuild();
            };

            Closing += OnClosing;
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (s, e) => Save(false)));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (s, e) => _session.Undo(), (s, e) => e.CanExecute = _session.CanUndo));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (s, e) => _session.Redo(), (s, e) => e.CanExecute = _session.CanRedo));
            InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Y, ModifierKeys.Control));

            Loaded += (s, e) => { RefreshAll(); };
        }

        // ------------------------------------------------------------------
        //  ПАНЕЛЬ ИНСТРУМЕНТОВ
        // ------------------------------------------------------------------

        private ToolBar BuildToolbar()
        {
            var bar = new ToolBar();

            var menu = new ContextMenu();
            AddItem(menu, "Стена: габариты (пустая основа)", () => LoadNew(NewWall()));
            AddItem(menu, "Стена TW1 целиком", () => LoadNew(Tw1()));
            AddItem(menu, "Щебёночный матрас со ступенью", () => LoadNew(TemplateLibrary.SteppedCushion("MseSteppedCushion", "Щебёночный матрас со ступенью")));
            AddItem(menu, "Совсем пустая", () => LoadNew(Blank()));
            var newButton = new Button { Content = "Новая ▾", Padding = new Thickness(8, 3, 8, 3), ContextMenu = menu };
            newButton.Click += (s, e) => { menu.PlacementTarget = newButton; menu.IsOpen = true; };

            bar.Items.Add(newButton);
            bar.Items.Add(Tool("Открыть…", Open));
            bar.Items.Add(Tool("Сохранить", () => Save(false)));
            bar.Items.Add(Tool("Сохранить как…", () => Save(true)));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool("Отменить", () => _session.Undo()));
            bar.Items.Add(Tool("Повторить", () => _session.Redo()));
            bar.Items.Add(new Separator());
            bar.Items.Add(Tool("Создать пакет для Civil 3D…", CreatePackage));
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

        // ------------------------------------------------------------------
        //  МОДЕЛИ ДЛЯ «НОВАЯ»
        // ------------------------------------------------------------------

        private static SectionModel NewWall()
        {
            SectionModel m = ModelComposer.NewModel("MseWall", "Стена");
            ModelComposer.Add(m, TemplateLibrary.Find("mse.frame"));
            return m;
        }

        private static SectionModel Blank()
        {
            SectionModel m = ModelComposer.NewModel("MseSection", "Сечение");
            m.Params.Add(new ParamDef
            {
                Name = "Side", Kind = ParamKind.Enum, Default = 0.0, Display = "Сторона",
                Items = { new EnumItem { Key = "Right", Display = "Справа", Value = 0 }, new EnumItem { Key = "Left", Display = "Слева", Value = 1 } }
            });
            return m;
        }

        private static SectionModel Tw1()
        {
            SectionModel m = TemplateLibrary.Tw1Wall("MseTw1Wall", "АГС TW1: стена с дренажом");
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

            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Модель сечения (*.json)|*.json", Title = "Открыть модель" };
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                _session.Load(ModelJson.FromJson(File.ReadAllText(dlg.FileName, Encoding.UTF8)), dlg.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Файл не прочитан", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private bool Save(bool saveAs)
        {
            string path = _session.FilePath;
            if (saveAs || string.IsNullOrEmpty(path))
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "Модель сечения (*.json)|*.json",
                    FileName = _session.Model.Name + ".json",
                    Title = "Сохранить модель"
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
                MessageBox.Show(this, ex.Message, "Не сохранено", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private bool ConfirmDiscard()
        {
            if (!_session.Dirty) return true;

            MessageBoxResult r = MessageBox.Show(this, "Сохранить изменения в модели «" + _session.Model.Name + "»?",
                "Несохранённые изменения", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            return r == MessageBoxResult.No || Save(false);
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!ConfirmDiscard()) e.Cancel = true;
        }

        private void CreatePackage()
        {
            if (ModelValidator.HasErrors(_session.Issues))
            {
                MessageBox.Show(this, "В модели есть ошибки — пакет не соберётся. Они перечислены на вкладке «Проверка».",
                    "Создать пакет", MessageBoxButton.OK, MessageBoxImage.Warning);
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

            _canvas.Rebuild();
            _tree.Rebuild();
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
                    Foreground = i.Severity == Severity.Error ? Ui.ErrorBorder : Brushes.DarkGoldenrod
                });

            if (_session.Issues.Count == 0)
                _issues.Items.Add(new ListBoxItem { Content = "Замечаний нет: модель можно собрать в пакет.", Foreground = Brushes.SeaGreen });

            ((TabItem)_right.Items[5]).Header = _session.Issues.Count == 0 ? "Проверка ✓" : "Проверка (" + _session.Issues.Count + ")";
        }

        private void RefreshStatus(PreviewResult r)
        {
            int errors = _session.Issues.Count(i => i.Severity == Severity.Error);
            int warnings = _session.Issues.Count - errors;

            _status.Foreground = r.Error != null || errors > 0 ? Ui.ErrorBorder : Ui.Muted;
            _status.Text = (string.IsNullOrEmpty(_session.FilePath) ? "не сохранено" : _session.FilePath) +
                "   |   шагов: " + StepOps.Count(_session.Model.Steps) +
                "   |   параметров: " + _session.Model.Params.Count +
                "   |   целей: " + _session.Model.Targets.Count +
                "   |   ошибок: " + errors + ", предупреждений: " + warnings +
                (r.Geometry != null ? "   |   точек: " + r.Geometry.Points.Count + ", фигур: " + r.Geometry.Shapes.Count : "") +
                (r.Error != null ? "   |   ОШИБКА ПОСТРОЕНИЯ" : "");
        }

        private void RefreshTitle()
        {
            Title = "Редактор сечений MSE — " + _session.Model.Display + " (" + _session.Model.Name + ")" + (_session.Dirty ? " *" : "");
        }

        private void RebuildModelForm()
        {
            SectionModel m = _session.Model;
            var f = new FormPanel { Margin = new Thickness(10) };
            f.Row("Имя", Ui.Field(m.Name, v => _session.Edit(() => m.Name = v),
                v => ModelValidator.IsIdentifier(v) ? null : "латиница, цифры и _, не с цифры"), "Имя класса подсборки и файла пакета");
            f.Row("Название", Ui.Field(m.Display, v => _session.Edit(() => m.Display = v)), "Как инструмент назван на палитре");
            f.Row("Каталог", Ui.Field(m.Category, v => _session.Edit(() => m.Category = v)), "Вкладка каталога инструментов Civil 3D");
            f.Row("Единицы", Ui.Field(m.Units, v => _session.Edit(() => m.Units = v)));
            f.Row("Описание", Ui.Field(m.Description ?? "", v => _session.Edit(() => m.Description = v), null, true));
            _modelForm.Content = f;
        }
    }
}

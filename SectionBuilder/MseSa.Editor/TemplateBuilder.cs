using System;
using System.Collections.Generic;
using System.Linq;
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
    /// Свой шаблон — та же блок-схема, что в главном окне, но на отдельной маленькой модели: точки, связи,
    /// фигуры, решения и циклы, свои параметры и цели. Всё это уходит в шаблон, а при добавлении шаблона
    /// в конструкцию параметры и цели появляются в её списках (общие по имени остаются одними).
    /// </summary>
    internal sealed class TemplateBuilderDialog : Window
    {
        private readonly EditorSession _session;
        private readonly FlowChart _chart;
        private readonly PreviewControl _preview = new PreviewControl();
        private readonly StepEditor _stepEditor;
        private readonly IRefreshable _params, _targets;
        private readonly PreviewInputs _inputs;
        private readonly TabControl _right = new TabControl();
        private readonly ListBox _issues = new ListBox { BorderThickness = new Thickness(0) };
        private readonly TextBox _name, _description;
        private readonly CheckBox _addToModel;
        private readonly TextBlock _status = Ui.Text("", 11.5, false, Ui.Muted);
        private readonly Button _ok;
        private bool _hadGeometry;
        private bool _finished;

        public Template Result { get; private set; }
        public bool AddToModel { get { return _addToModel.IsChecked == true; } }

        /// <summary><paramref name="main"/> — открытая конструкция: из неё можно взять параметры и цели.</summary>
        public TemplateBuilderDialog(EditorSession main, string tabTitle)
        {
            _session = new EditorSession(new SectionModel { Name = "Template", Display = "Template" });

            Title = Loc.T("Новый шаблон") + " — " + tabTitle;
            Width = 1360;
            Height = 800;
            MinWidth = 1000;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _name = new TextBox { Padding = new Thickness(3), Text = Loc.T("Мой элемент"), Width = 260 };
            _description = new TextBox { Padding = new Thickness(3) };
            _addToModel = new CheckBox { Content = Loc.T("Сразу добавить в модель"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            _name.TextChanged += (s, e) => UpdateOk();

            _chart = new FlowChart(_session);
            _stepEditor = new StepEditor(_session) { Library = () => main.Model };
            _params = (IRefreshable)ModelEditors.Params(_session);
            _targets = (IRefreshable)ModelEditors.Targets(_session);
            _inputs = new PreviewInputs(_session, RefreshPreview);
            _preview.Picked += s => _session.Select(s);
            _issues.SelectionChanged += (s, e) =>
            {
                var item = _issues.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is Step) _session.Select((Step)item.Tag);
            };

            // ---------- название ----------
            var top = new DockPanel { Margin = new Thickness(10, 8, 10, 8) };
            foreach (UIElement el in new UIElement[] { Label(Loc.T("Название")), _name, Label(Loc.T("Описание")) })
            {
                DockPanel.SetDock(el, Dock.Left);
                top.Children.Add(el);
            }

            top.Children.Add(_description);

            // ---------- кнопки ----------
            _ok = Ui.Button(Loc.T("Создать шаблон"), Finish);
            var bottom = new DockPanel { Margin = new Thickness(10, 6, 10, 8) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(_addToModel);
            buttons.Children.Add(Ui.Button(Loc.T("Пример"), FillExample, Loc.T("Блок с параметрами и развилкой по цели")));
            buttons.Children.Add(_ok);
            buttons.Children.Add(Ui.Button(Loc.T("Отмена"), () => { DialogResult = false; }));
            DockPanel.SetDock(buttons, Dock.Right);
            bottom.Children.Add(buttons);
            bottom.Children.Add(_status);

            // ---------- панели ----------
            _right.Items.Add(new TabItem { Header = Loc.T("Свойства"), Content = _stepEditor });
            _right.Items.Add(new TabItem { Header = Loc.T("Значения"), Content = _inputs });
            _right.Items.Add(new TabItem { Header = Loc.T("Параметры"), Content = _params });
            _right.Items.Add(new TabItem { Header = Loc.T("Цели"), Content = _targets });
            _right.Items.Add(new TabItem { Header = Loc.T("Проверка"), Content = _issues });

            var rightColumn = new Grid();
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.2, GridUnitType.Star) });
            Grid.SetRow(_right, 1);
            rightColumn.Children.Add(_preview);
            rightColumn.Children.Add(_right);

            var main3 = new Grid();
            main3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            main3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            main3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
            UIElement toolbox = EditorWindow.Toolbox(_session);
            var splitter = new GridSplitter
            {
                Width = 5, ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Background = Ui.NormalBorder
            };
            Grid.SetColumn(_chart, 1);
            Grid.SetColumn(splitter, 2);
            Grid.SetColumn(rightColumn, 3);
            main3.Children.Add(toolbox);
            main3.Children.Add(_chart);
            main3.Children.Add(splitter);
            main3.Children.Add(rightColumn);

            var root = new DockPanel { Background = Brushes.White };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(bottom);
            root.Children.Add(main3);
            Content = root;

            // ---------- события ----------
            _session.Changed += RefreshAll;
            _session.SelectionChanged += () =>
            {
                _chart.UpdateSelection();
                _preview.Highlight(_session.Selected);
                if (_session.Selected != null && _right.SelectedIndex != 4) _right.SelectedIndex = 0;
                if (!Ui.Committing) _stepEditor.Rebuild();
            };
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (s, e) => _session.Undo(), (s, e) => e.CanExecute = _session.CanUndo));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (s, e) => _session.Redo(), (s, e) => e.CanExecute = _session.CanRedo));
            InputBindings.Add(new KeyBinding(ApplicationCommands.Redo, Key.Y, ModifierKeys.Control));
            Closing += (s, e) =>
            {
                if (_finished || _session.Model.Steps.Count == 0 || !IsVisible || !_session.Dirty) return;
                if (MessageBox.Show(this, Loc.T("Закрыть без сохранения шаблона?"), Title, MessageBoxButton.YesNo,
                                    MessageBoxImage.Question) != MessageBoxResult.Yes) e.Cancel = true;
            };
            Loaded += (s, e) => RefreshAll();
        }

        private static TextBlock Label(string text)
        {
            TextBlock t = Ui.Text(text, 11.5, false, Ui.Muted);
            t.Margin = new Thickness(0, 0, 8, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            if (text == Loc.T("Описание")) t.Margin = new Thickness(16, 0, 8, 0);
            return t;
        }

        private void RefreshAll()
        {
            bool quiet = Ui.Committing;

            _chart.Rebuild();
            if (!quiet) _stepEditor.Rebuild();
            _params.Refresh(quiet);
            _targets.Refresh(quiet);
            _inputs.Rebuild();

            List<Issue> issues = Own();
            _issues.Items.Clear();
            foreach (Issue i in issues)
                _issues.Items.Add(new ListBoxItem
                {
                    Content = i.ToString(), Tag = i.Step,
                    Foreground = i.Severity == Severity.Error ? Ui.ErrorBorder : Brushes.DarkGoldenrod
                });
            ((TabItem)_right.Items[4]).Header = issues.Count == 0 ? Loc.T("Проверка ✓") : Loc.T("Проверка (") + issues.Count + ")";

            RefreshPreview();
        }

        // Замечания о самой конструкции («нет Side», «нет ни одной фигуры») к части сечения не относятся.
        private List<Issue> Own()
        {
            return _session.Issues.Where(i => i.Severity == Severity.Error || i.Step != null).ToList();
        }

        private void RefreshPreview()
        {
            PreviewResult r = _session.RunPreview();
            _preview.SetResult(r);
            _preview.Highlight(_session.Selected);

            bool has = r.Geometry != null && r.Geometry.Points.Count > 0;
            if (has && !_hadGeometry) { _preview.Fit(); _preview.InvalidateVisual(); }
            _hadGeometry = has;
            UpdateOk();
        }

        private void UpdateOk()
        {
            if (_ok == null) return;

            PreviewResult r = _session.RunPreview();
            Issue error = _session.Issues.FirstOrDefault(i => i.Severity == Severity.Error);
            bool anyPoint = StepOps.All(_session.Model.Steps).Any(s => s is PointStep);
            bool named = !string.IsNullOrWhiteSpace(_name.Text);

            string problem = r.Error ?? (error != null ? error.ToString()
                : !anyPoint ? Loc.T("Добавьте хотя бы одну точку.")
                : !named ? Loc.T("Задайте название.") : null);

            _ok.IsEnabled = problem == null;
            _status.Foreground = problem == null || !anyPoint ? Ui.Muted : Ui.ErrorBorder;
            _status.Text = problem ?? Loc.F("Параметров: {0}, целей: {1}", _session.Model.Params.Count, _session.Model.Targets.Count);
        }

        private void Finish()
        {
            SectionModel m = _session.Model;
            string description = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim();

            var t = new Template
            {
                Id = "user." + Guid.NewGuid().ToString("N").Substring(0, 8),
                Display = _name.Text.Trim(),
                Description = description
            };
            foreach (ParamDef p in m.Params) t.Body.Params.Add(ModelJson.CloneParam(p));
            foreach (TargetDef x in m.Targets) t.Body.Targets.Add(ModelJson.CloneTarget(x));
            t.Body.Steps.AddRange(ModelJson.CloneSteps(m.Steps));

            Result = t;
            _finished = true;
            DialogResult = true;
        }

        /// <summary>Выбрать развилку примера (для снимка окна без мыши).</summary>
        internal void SelectExample()
        {
            _session.Select(_session.Model.Steps.OfType<IfStep>().FirstOrDefault());
        }

        /// <summary>Закрывать без вопроса о несохранённом (для снимка окна).</summary>
        internal void Discard()
        {
            _finished = true;
        }

        /// <summary>Пример: блок, размеры которого — параметры, а тыл уходит на цель, если она задана.</summary>
        internal void FillExample()
        {
            _session.Edit(() =>
            {
                SectionModel m = _session.Model;
                m.Params.Clear(); m.Targets.Clear(); m.Steps.Clear();
                m.Params.Add(new ParamDef { Name = "Width", Default = 1.0, Display = Loc.T("Ширина") });
                m.Params.Add(new ParamDef { Name = "Height", Default = 0.5, Display = Loc.T("Высота") });
                m.Targets.Add(new TargetDef { Name = "Back", Kind = TargetKind.Offset, Display = Loc.T("Тыльная граница") });

                m.Steps.Add(new PointStep { Name = "P1" });
                m.Steps.Add(new PointStep { Name = "P4", From = "P1", Elevation = "Height" });

                var branch = new IfStep { Cond = "has.Back" };
                branch.Then.Add(new PointStep { Name = "P2", From = "P1", Offset = "Width", OffsetTarget = "Back" });
                branch.Then.Add(new PointStep { Name = "P3", From = "P4", Offset = "Width", OffsetTarget = "Back" });
                branch.Else.Add(new PointStep { Name = "P2", From = "P1", Offset = "Width" });
                branch.Else.Add(new PointStep { Name = "P3", From = "P4", Offset = "Width" });
                foreach (List<Step> side in new[] { branch.Then, branch.Else })
                    side.Add(new PathStep { Closed = true, Points = { "P1", "P2", "P3", "P4" }, ShapeCodes = { Loc.T("Материал") } });
                m.Steps.Add(branch);
            });
        }
    }
}

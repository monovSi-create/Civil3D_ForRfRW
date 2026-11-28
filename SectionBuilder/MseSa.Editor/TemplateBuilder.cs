using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using MseSa.Model;
using MseSa.Templates;
using MseSa.Validation;

namespace MseSa.Editor
{
    internal sealed class PointRow
    {
        public string Name { get; set; } = "";
        public string Offset { get; set; } = "0";
        public string Elevation { get; set; } = "0";
        public string Codes { get; set; } = "";
    }

    internal sealed class LinkRow
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public string Codes { get; set; } = "";
    }

    internal sealed class ShapeRow
    {
        public string Points { get; set; } = "";
        public string Codes { get; set; } = "";
        public string EdgeCodes { get; set; } = "";
    }

    /// <summary>
    /// Свой шаблон из точек, связей и фигур — как в Subassembly Composer: таблицы слева, результат справа.
    /// Точка — имя, смещение и отметка (выражения от точки присоединения), коды; связь — две точки и коды;
    /// фигура — точки по кругу и коды (плюс, если нужно, коды связей по её границе). В выражениях можно
    /// пользоваться параметрами и целями модели. Из строк собирается группа шагов; параметры и цели, которые
    /// она читает, потом попадают в шаблон автоматически.
    /// </summary>
    internal sealed class TemplateBuilderDialog : Window
    {
        private readonly EditorSession _main;
        private readonly ObservableCollection<PointRow> _points = new ObservableCollection<PointRow>();
        private readonly ObservableCollection<LinkRow> _links = new ObservableCollection<LinkRow>();
        private readonly ObservableCollection<ShapeRow> _shapes = new ObservableCollection<ShapeRow>();

        private readonly TextBox _name, _description;
        private readonly CheckBox _addToModel;
        private readonly PreviewControl _preview = new PreviewControl();
        private readonly TextBlock _status = Ui.Text("", 11.5, false, Ui.Muted);
        private readonly Button _ok;
        private bool _hadGeometry;
        private bool _refreshQueued;

        public GroupStep Group { get; private set; }
        public string TemplateName { get { return _name.Text.Trim(); } }
        public bool AddToModel { get { return _addToModel.IsChecked == true; } }

        public TemplateBuilderDialog(EditorSession main, string tabTitle)
        {
            _main = main;

            Title = Loc.T("Новый шаблон") + " — " + tabTitle;
            Width = 1060;
            Height = 680;
            MinWidth = 800;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _name = new TextBox { Padding = new Thickness(3), Text = Loc.T("Мой элемент") };
            _description = new TextBox { Padding = new Thickness(3), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 40 };
            _addToModel = new CheckBox { Content = Loc.T("Сразу добавить в модель"), IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };
            _name.TextChanged += (s, e) => QueueRefresh();

            // ---------- таблицы ----------
            var tabs = new TabControl { MinHeight = 200 };
            tabs.Items.Add(new TabItem
            {
                Header = Loc.T("Точки"),
                Content = Table(_points, new[]
                {
                    Col("Name", "Имя"), Col("Offset", "Смещение"), Col("Elevation", "Отметка"), Col("Codes", "Коды")
                })
            });
            tabs.Items.Add(new TabItem
            {
                Header = Loc.T("Связи"),
                Content = Table(_links, new[] { Col("From", "Из точки"), Col("To", "В точку"), Col("Codes", "Коды") })
            });
            tabs.Items.Add(new TabItem
            {
                Header = Loc.T("Фигуры"),
                Content = Table(_shapes, new[]
                {
                    Col("Points", "Точки по кругу (через запятую)"), Col("Codes", "Коды фигуры"), Col("EdgeCodes", "Коды границы")
                })
            });

            var hint = Ui.Text(
                Loc.T("Смещение растёт от оси наружу, отметка — вверх, обе от точки присоединения; это выражения, в них можно использовать параметры и цели модели. Коды перечисляются через запятую. Последняя пустая строка таблицы — для новой записи."),
                11, false, Ui.Muted);
            hint.Margin = new Thickness(0, 6, 0, 0);

            // ---------- кнопки ----------
            _ok = Ui.Button(Loc.T("Создать шаблон"), () => { Finish(); });
            _ok.IsDefault = true;
            var example = Ui.Button(Loc.T("Пример"), FillExample, Loc.T("Заполнить таблицы прямоугольным блоком"));
            var cancel = Ui.Button(Loc.T("Отмена"), () => { DialogResult = false; });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(_ok);
            buttons.Children.Add(cancel);
            buttons.Children.Add(example);

            var form = new FormPanel { Margin = new Thickness(0, 0, 0, 8) };
            form.Row(Loc.T("Название"), _name);
            form.Row(Loc.T("Описание"), _description);

            var left = new DockPanel { Margin = new Thickness(12) };
            var top = new StackPanel { Children = { form } };
            DockPanel.SetDock(top, Dock.Top);
            var bottom = new StackPanel { Children = { hint, _addToModel, buttons } };
            DockPanel.SetDock(bottom, Dock.Bottom);
            left.Children.Add(top);
            left.Children.Add(bottom);
            left.Children.Add(tabs);

            var right = new Grid { Margin = new Thickness(0, 12, 12, 12) };
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(_preview, 1);
            Grid.SetRow(_status, 2);
            var title = Ui.Text(Loc.T("Результат"), 12.5, true, Ui.Accent);
            title.Margin = new Thickness(0, 0, 0, 4);
            right.Children.Add(title);
            right.Children.Add(_preview);
            right.Children.Add(_status);

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            root.Children.Add(left);
            root.Children.Add(right);
            Content = root;

            _points.CollectionChanged += (s, e) => QueueRefresh();
            _links.CollectionChanged += (s, e) => QueueRefresh();
            _shapes.CollectionChanged += (s, e) => QueueRefresh();
            Loaded += (s, e) => Refresh();
        }

        // ------------------------------------------------------------------

        private static KeyValuePair<string, string> Col(string property, string header)
        {
            return new KeyValuePair<string, string>(property, header);
        }

        private DataGrid Table<T>(ObservableCollection<T> rows, KeyValuePair<string, string>[] columns) where T : class, new()
        {
            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = true,
                CanUserDeleteRows = true,
                CanUserSortColumns = false,
                ItemsSource = rows,
                HeadersVisibility = DataGridHeadersVisibility.All,
                GridLinesVisibility = DataGridGridLinesVisibility.All,
                SelectionUnit = DataGridSelectionUnit.CellOrRowHeader,
                Margin = new Thickness(0, 4, 0, 0)
            };

            foreach (KeyValuePair<string, string> c in columns)
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = Loc.T(c.Value),
                    Binding = new Binding(c.Key) { Mode = BindingMode.TwoWay },
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star)
                });

            // Значение записывается в строку после события, поэтому пересчёт откладывается.
            grid.CellEditEnding += (s, e) => QueueRefresh();
            grid.RowEditEnding += (s, e) => QueueRefresh();
            return grid;
        }

        private void QueueRefresh()
        {
            if (_refreshQueued || !IsLoaded) return;
            _refreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() => { _refreshQueued = false; Refresh(); }), DispatcherPriority.Background);
        }

        internal void FillExample()
        {
            _points.Clear(); _links.Clear(); _shapes.Clear();
            _points.Add(new PointRow { Name = "P1", Offset = "0", Elevation = "0" });
            _points.Add(new PointRow { Name = "P2", Offset = "1", Elevation = "0" });
            _points.Add(new PointRow { Name = "P3", Offset = "1", Elevation = "0.5" });
            _points.Add(new PointRow { Name = "P4", Offset = "0", Elevation = "0.5" });
            _links.Add(new LinkRow { From = "P1", To = "P2", Codes = "Link" });
            _links.Add(new LinkRow { From = "P2", To = "P3", Codes = "Link" });
            _links.Add(new LinkRow { From = "P3", To = "P4", Codes = "Link" });
            _links.Add(new LinkRow { From = "P4", To = "P1", Codes = "Link" });
            _shapes.Add(new ShapeRow { Points = "P1, P2, P3, P4", Codes = "Shape" });
        }

        // ------------------------------------------------------------------
        //  СБОРКА ШАГОВ И ПРЕДПРОСМОТР
        // ------------------------------------------------------------------

        private static List<string> Split(string text)
        {
            return (text ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                               .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        private static string OrZero(string s) { return string.IsNullOrWhiteSpace(s) ? "0" : s.Trim(); }

        /// <summary>Точки, затем связи, затем фигуры: так их порядок не мешает ссылкам друг на друга.</summary>
        private GroupStep BuildGroup()
        {
            var g = new GroupStep { Name = string.IsNullOrWhiteSpace(_name.Text) ? Loc.T("Мой элемент") : _name.Text.Trim() };

            foreach (PointRow p in _points.Where(r => !string.IsNullOrWhiteSpace(r.Name)))
                g.Body.Add(new PointStep { Name = p.Name.Trim(), Offset = OrZero(p.Offset), Elevation = OrZero(p.Elevation), Codes = Split(p.Codes) });

            foreach (LinkRow l in _links.Where(r => !string.IsNullOrWhiteSpace(r.From) && !string.IsNullOrWhiteSpace(r.To)))
                g.Body.Add(new LinkStep { From = l.From.Trim(), To = l.To.Trim(), Codes = Split(l.Codes) });

            foreach (ShapeRow s in _shapes.Where(r => Split(r.Points).Count > 0))
                g.Body.Add(new PathStep { Points = Split(s.Points), Closed = true, ShapeCodes = Split(s.Codes), LinkCodes = Split(s.EdgeCodes) });

            return g;
        }

        private void Refresh()
        {
            GroupStep g = BuildGroup();

            // Модель для показа: переменные верхнего уровня (на них могут ссылаться выражения) и новая группа.
            SectionModel tmp = ModelJson.FromJson(ModelJson.ToJson(_main.Model));
            tmp.Steps.RemoveAll(s => !(s is LetStep) || s.Disabled);
            tmp.Rules.Clear();
            tmp.Steps.Add(g);

            var session = new EditorSession(tmp);
            foreach (KeyValuePair<string, object> kv in _main.PreviewParams)
                if (tmp.FindParam(kv.Key) != null) session.PreviewParams[kv.Key] = kv.Value;
            foreach (KeyValuePair<string, double?> kv in _main.PreviewTargets)
                if (tmp.FindTarget(kv.Key) != null) session.PreviewTargets[kv.Key] = kv.Value;
            session.SyncPreviewInputs();

            PreviewResult r = session.RunPreview();
            _preview.SetResult(r);

            bool has = r.Geometry != null && (r.Geometry.Points.Count > 0 || r.Geometry.Links.Count > 0);
            if (has && !_hadGeometry) { _preview.Fit(); _preview.InvalidateVisual(); }
            _hadGeometry = has;

            // Ошибки только про новую группу: чужие шаги модели в проверку не мешаем.
            List<Issue> errors = session.Issues.Where(i => i.Severity == Severity.Error).ToList();
            bool anyPoint = g.Body.OfType<PointStep>().Any();
            bool ok = anyPoint && r.Error == null && errors.Count == 0 && !string.IsNullOrWhiteSpace(_name.Text);

            _status.Foreground = ok ? Ui.Muted : Ui.ErrorBorder;
            _status.Text = r.Error != null ? r.Error
                         : errors.Count > 0 ? errors[0].ToString()
                         : !anyPoint ? Loc.T("Добавьте хотя бы одну точку.")
                         : Loc.F("Точек: {0}, связей: {1}, фигур: {2}",
                                 g.Body.OfType<PointStep>().Count(), g.Body.OfType<LinkStep>().Count(), g.Body.OfType<PathStep>().Count());
            _ok.IsEnabled = ok;
        }

        private void Finish()
        {
            Group = BuildGroup();
            Group.Comment = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim();
            DialogResult = true;
        }
    }
}

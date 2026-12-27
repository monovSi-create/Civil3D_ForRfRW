using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using MseSa.Model;
using MseSa.Templates.Wall;
using MseSa.Validation;

namespace MseSa.Editor.Wall
{
    internal sealed class PartPointRow
    {
        public string Name { get; set; } = "";
        public string Offset { get; set; } = "0";
        public string Elevation { get; set; } = "0";
        public string Codes { get; set; } = "";
    }

    internal sealed class PartLinkRow
    {
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public string Codes { get; set; } = "";
    }

    internal sealed class PartShapeRow
    {
        public string Points { get; set; } = "";
        public string Codes { get; set; } = "";
        public string EdgeCodes { get; set; } = "";
    }

    internal sealed class PartParamRow
    {
        public string Name { get; set; } = "";
        public string Display { get; set; } = "";
        public string Default { get; set; } = "0";
    }

    /// <summary>
    /// Конструктор детали узла (блок, омоноличивание, фундамент, основание, слой засыпки, георешётка).
    /// Деталь рисуется в СВОЕЙ системе координат — от начала узла (оно описано над таблицами), выражениями,
    /// в которых доступны переменные узла (высота слоя, ширина до тыльной границы…) и параметры. Справа —
    /// вся стена с этой деталью: видно сразу, как логика стены её расставила.
    /// </summary>
    internal sealed class PartEditorDialog : Window
    {
        private readonly WallDesign _design;
        private readonly WallPart _seed;
        private readonly double _flip;

        private readonly ObservableCollection<PartPointRow> _points = new ObservableCollection<PartPointRow>();
        private readonly ObservableCollection<PartLinkRow> _links = new ObservableCollection<PartLinkRow>();
        private readonly ObservableCollection<PartShapeRow> _shapes = new ObservableCollection<PartShapeRow>();
        private readonly ObservableCollection<PartParamRow> _params = new ObservableCollection<PartParamRow>();

        private readonly TextBox _name, _description;
        private readonly Dictionary<string, TextBox> _dims = new Dictionary<string, TextBox>();
        private readonly PreviewControl _preview = new PreviewControl();
        private readonly TextBlock _status = Ui.Text("", 11.5, false, Ui.Muted);
        private readonly Button _ok;
        private bool _refreshQueued;

        public WallPart Result { get; private set; }

        public PartEditorDialog(WallDesign design, WallPart seed, double flip)
        {
            _design = design;
            _seed = seed;
            _flip = flip;

            Title = Loc.T("Деталь") + " — " + Loc.T(WallAssembler.KindDisplay(seed.Kind));
            Width = 1180;
            Height = 760;
            MinWidth = 860;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _name = new TextBox { Padding = new Thickness(3), Text = seed.Display ?? "" };
            _description = new TextBox { Padding = new Thickness(3), Text = seed.Description ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
            _name.TextChanged += (s, e) => QueueRefresh();

            var form = new FormPanel { Margin = new Thickness(0, 0, 0, 6) };
            form.ColumnDefinitions[0].Width = new GridLength(190);
            form.Row(Loc.T("Название"), _name);
            form.Row(Loc.T("Описание"), _description);
            foreach (DimSpec d in WallAssembler.Dims(seed.Kind))
            {
                var box = new TextBox { Padding = new Thickness(3), Text = seed.Dim(d.Name, d.Default), ToolTip = Loc.T(d.Description) };
                box.TextChanged += (s, e) => QueueRefresh();
                _dims[d.Name] = box;
                form.Row(Loc.T(d.Display), box, Loc.T(d.Description));
            }

            // ---------- таблицы ----------
            foreach (PartPoint p in seed.Points) _points.Add(new PartPointRow { Name = p.Name, Offset = p.O, Elevation = p.E, Codes = Join(p.Codes) });
            foreach (PartLink l in seed.Links) _links.Add(new PartLinkRow { From = l.From, To = l.To, Codes = Join(l.Codes) });
            foreach (PartShape s in seed.Shapes) _shapes.Add(new PartShapeRow { Points = Join(s.Points), Codes = Join(s.Codes), EdgeCodes = Join(s.EdgeCodes) });
            foreach (ParamDef p in seed.Body.Params)
                _params.Add(new PartParamRow
                {
                    Name = p.Name, Display = p.Display ?? "",
                    Default = p.Default is double ? ((double)p.Default).ToString(CultureInfo.InvariantCulture) : Convert.ToString(p.Default, CultureInfo.InvariantCulture)
                });

            var tabs = new TabControl { MinHeight = 200 };
            tabs.Items.Add(new TabItem { Header = Loc.T("Точки"), Content = Table(_points, Col("Name", "Имя"), Col("Offset", "Смещение"), Col("Elevation", "Отметка"), Col("Codes", "Коды")) });
            tabs.Items.Add(new TabItem { Header = Loc.T("Связи"), Content = Table(_links, Col("From", "Из точки"), Col("To", "В точку"), Col("Codes", "Коды")) });
            tabs.Items.Add(new TabItem { Header = Loc.T("Фигуры"), Content = Table(_shapes, Col("Points", "Точки по кругу (через запятую)"), Col("Codes", "Коды фигуры"), Col("EdgeCodes", "Коды границы")) });
            tabs.Items.Add(new TabItem { Header = Loc.T("Параметры"), Content = Table(_params, Col("Name", "Имя (латиница)"), Col("Display", "Название"), Col("Default", "По умолчанию")) });

            var help = new ScrollViewer
            {
                MaxHeight = 150,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 6, 0, 0),
                Content = Ui.Text(HelpText(seed.Kind), 11, false, Ui.Muted)
            };

            _ok = Ui.Button(Loc.T("Сохранить деталь"), Finish);
            _ok.IsDefault = true;
            var cancel = Ui.Button(Loc.T("Отмена"), () => { DialogResult = false; });
            cancel.IsCancel = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(_ok);
            buttons.Children.Add(cancel);

            var left = new DockPanel { Margin = new Thickness(12) };
            var origin = Ui.Text(Loc.T(WallAssembler.OriginText(seed.Kind)), 12, true, Ui.Accent);
            origin.Margin = new Thickness(0, 0, 0, 6);
            var top = new StackPanel { Children = { origin, form } };
            DockPanel.SetDock(top, Dock.Top);
            var bottom = new StackPanel { Children = { help, buttons } };
            DockPanel.SetDock(bottom, Dock.Bottom);
            left.Children.Add(top);
            left.Children.Add(bottom);
            left.Children.Add(tabs);

            var right = new Grid { Margin = new Thickness(0, 12, 12, 12) };
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var title = Ui.Text(Loc.T("Стена с этой деталью"), 12.5, true, Ui.Accent);
            title.Margin = new Thickness(0, 0, 0, 4);
            Grid.SetRow(_preview, 1);
            Grid.SetRow(_status, 2);
            right.Children.Add(title);
            right.Children.Add(_preview);
            right.Children.Add(_status);

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            root.Children.Add(left);
            root.Children.Add(right);
            Content = root;

            _points.CollectionChanged += (s, e) => QueueRefresh();
            _links.CollectionChanged += (s, e) => QueueRefresh();
            _shapes.CollectionChanged += (s, e) => QueueRefresh();
            _params.CollectionChanged += (s, e) => QueueRefresh();
            Loaded += (s, e) => { Refresh(); _preview.Fit(); _preview.InvalidateVisual(); };
        }

        private static string HelpText(PartKind kind)
        {
            var sb = new StringBuilder();
            sb.Append(Loc.T("Смещение растёт от лица стены в засыпку, отметка — вверх; обе от начала детали. Это выражения: можно писать числа, параметры, переменные узла и поля других точек (P1.o, P1.e). Коды — через запятую."));
            sb.Append("\n").Append(Loc.T("Переменные узла:"));
            foreach (SlotVar v in WallAssembler.Variables(kind)) sb.Append("\n  ").Append(v.Name).Append(" — ").Append(Loc.T(v.Description));
            return sb.ToString();
        }

        private static string Join(IEnumerable<string> l) { return string.Join(", ", l); }

        private static List<string> Split(string text)
        {
            return (text ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        private static KeyValuePair<string, string> Col(string property, string header) { return new KeyValuePair<string, string>(property, header); }

        private DataGrid Table<T>(ObservableCollection<T> rows, params KeyValuePair<string, string>[] columns) where T : class, new()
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

        // ------------------------------------------------------------------

        private WallPart BuildPart(List<string> problems)
        {
            var p = new WallPart
            {
                Id = _seed.Id,
                Kind = _seed.Kind,
                Display = _name.Text.Trim(),
                Description = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim()
            };

            foreach (KeyValuePair<string, TextBox> kv in _dims) p.Dims[kv.Key] = kv.Value.Text.Trim();

            foreach (PartPointRow r in _points.Where(r => !string.IsNullOrWhiteSpace(r.Name)))
                p.Points.Add(new PartPoint { Name = r.Name.Trim(), O = r.Offset ?? "0", E = r.Elevation ?? "0", Codes = Split(r.Codes) });
            foreach (PartLinkRow r in _links.Where(r => !string.IsNullOrWhiteSpace(r.From) || !string.IsNullOrWhiteSpace(r.To)))
                p.Links.Add(new PartLink { From = (r.From ?? "").Trim(), To = (r.To ?? "").Trim(), Codes = Split(r.Codes) });
            foreach (PartShapeRow r in _shapes.Where(r => Split(r.Points).Count > 0))
                p.Shapes.Add(new PartShape { Points = Split(r.Points), Codes = Split(r.Codes), EdgeCodes = Split(r.EdgeCodes) });

            // Параметры: вид и пределы у знакомых сохраняются, новые — числа.
            foreach (PartParamRow r in _params.Where(r => !string.IsNullOrWhiteSpace(r.Name)))
            {
                string name = r.Name.Trim();
                if (!ModelValidator.IsIdentifier(name)) { problems.Add(Loc.T("Имя параметра «") + name + Loc.T("» — только латиница, цифры и _")); continue; }
                if (WallAssembler.Reserved.Contains(name)) { problems.Add(Loc.T("Имя параметра «") + name + Loc.T("» занято логикой стены")); continue; }

                ParamDef old = _seed.Body.FindParam(name);
                ParamDef def = old != null ? ModelJson.CloneParam(old) : new ParamDef { Name = name, Kind = ParamKind.Double, Group = WallAssembler.KindDisplay(_seed.Kind) };
                def.Display = string.IsNullOrWhiteSpace(r.Display) ? name : r.Display.Trim();

                double d;
                if (def.Kind == ParamKind.String) def.Default = r.Default ?? "";
                else if (double.TryParse((r.Default ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                    def.Default = def.Kind == ParamKind.Bool ? (object)(d != 0.0) : d;
                else problems.Add(Loc.T("Значение параметра «") + name + Loc.T("» — не число"));

                p.Body.Params.Add(def);
            }

            foreach (TargetDef t in _seed.Body.Targets) p.Body.Targets.Add(ModelJson.CloneTarget(t));
            foreach (AlongRule r in _seed.Body.Rules) p.Body.Rules.Add(ModelJson.CloneRule(r));
            return p;
        }

        private void Refresh()
        {
            var problems = new List<string>();
            WallPart part = BuildPart(problems);
            if (string.IsNullOrWhiteSpace(part.Display)) problems.Add(Loc.T("Дайте детали название."));
            if (part.Points.Count == 0) problems.Add(Loc.T("Добавьте хотя бы одну точку."));

            // Деталь меняет и узел, и всё, что от него считается: показывается вся стена.
            WallDesign d = _design.Clone();
            d.Set(part.Kind, part);
            if (part.Kind != PartKind.Facing && d.Get(PartKind.Facing) == null) d.Set(PartKind.Facing, WallLibrary.Find("wall.facing.rect"));

            PreviewResult r = null;
            try
            {
                SectionModel m = WallAssembler.Build(d);
                foreach (Issue i in ModelValidator.Validate(m).Where(i => i.Severity == Severity.Error)) problems.Add(i.ToString());
                r = WallPreview.Run(m, _flip, new Dictionary<string, double>());
                if (r.Error != null) problems.Add(r.Error);
            }
            catch (Exception ex)
            {
                problems.Add(ex.Message);
            }

            _preview.SetResult(r);
            bool ok = problems.Count == 0;
            _status.Foreground = ok ? Ui.Muted : Ui.ErrorBorder;
            _status.Text = ok
                ? Loc.F("Точек: {0}, связей: {1}, фигур: {2}", part.Points.Count, part.Links.Count, part.Shapes.Count)
                : problems[0] + (problems.Count > 1 ? Loc.T("  (и ещё ") + (problems.Count - 1) + ")" : "");
            _ok.IsEnabled = ok;
        }

        private void Finish()
        {
            var problems = new List<string>();
            Result = BuildPart(problems);
            if (problems.Count > 0) { Result = null; Refresh(); return; }
            DialogResult = true;
        }

        /// <summary>Для проверки без Civil 3D: открыть с деталью и нарисовать окно в PNG.</summary>
        internal static void Snapshot(WallDesign design, PartKind kind, string png)
        {
            WallPart seed = (design.Get(kind) ?? WallLibrary.OfKind(kind).First(p => p.IsTable)).Clone();
            var dlg = new PartEditorDialog(design, seed, 1.0);
            dlg.Show();
            SnapshotTool.Render(dlg, png);
            dlg.Close();
        }
    }

    /// <summary>Отрисовка окна в PNG (проверка интерфейса без глаз пользователя).</summary>
    internal static class SnapshotTool
    {
        public static void Render(Window w, string png)
        {
            w.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            w.UpdateLayout();
            var root = (FrameworkElement)w.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (System.IO.FileStream fs = System.IO.File.Create(png)) enc.Save(fs);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Expression = MseSa.Expr.Expression;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.Editor
{
    /// <summary>
    /// Список слева, поля выбранного элемента справа, плюс и минус сверху. Одна основа для параметров,
    /// целей и правил: они отличаются только полями.
    /// </summary>
    internal sealed class ListEditor<T> : Grid, IRefreshable where T : class
    {
        public void Refresh(bool quiet)
        {
            if (!quiet) { Refresh((T)null); return; }

            // Правили поле выбранного элемента: список обновляем (название могло смениться), форму не трогаем.
            _refreshing = true;
            int index = _box.SelectedIndex;
            _box.Items.Clear();
            foreach (T item in _list()) _box.Items.Add(new Entry(item, _title(item)));
            if (index >= 0 && index < _box.Items.Count) _box.SelectedIndex = index;
            _refreshing = false;
        }

        private readonly EditorSession _session;
        private readonly Func<List<T>> _list;
        private readonly Func<T> _create;
        private readonly Func<T, string> _title;
        private readonly Action<T, FormPanel> _form;
        private readonly ListBox _box = new ListBox { MinWidth = 140 };
        private readonly ScrollViewer _detail = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private bool _refreshing;

        public ListEditor(EditorSession session, Func<List<T>> list, Func<T> create,
                          Func<T, string> title, Action<T, FormPanel> form, IEnumerable<KeyValuePair<string, Func<T>>> kinds = null)
        {
            _session = session; _list = list; _create = create; _title = title; _form = form;

            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var bar = new WrapPanel { Margin = new Thickness(4) };     // в узком окне «−» не должен уезжать за край
            if (kinds == null)
            {
                bar.Children.Add(Ui.Button("+", () => Add(_create), Loc.T("Добавить")));
            }
            else
            {
                foreach (KeyValuePair<string, Func<T>> k in kinds)
                {
                    Func<T> make = k.Value;
                    bar.Children.Add(Ui.Button("+ " + k.Key, () => Add(make), Loc.T("Добавить: ") + k.Key));
                }
            }

            bar.Children.Add(Ui.Button("−", Remove, Loc.T("Удалить выбранное")));
            SetRow(bar, 0); SetColumn(bar, 0); SetColumnSpan(bar, 2);
            Children.Add(bar);

            SetRow(_box, 1); SetColumn(_box, 0);
            Children.Add(_box);
            SetRow(_detail, 1); SetColumn(_detail, 1);
            Children.Add(_detail);

            _box.SelectionChanged += (s, e) => { if (!_refreshing) ShowDetail(); };
            _box.KeyDown += (s, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Delete) return;
                Remove();
                e.Handled = true;
            };
        }

        private void Add(Func<T> make)
        {
            T item = make();
            _session.Edit(() => _list().Add(item));
            Refresh(item);
        }

        private void Remove()
        {
            // В списке лежат оболочки с названием, а не сами элементы.
            var entry = _box.SelectedItem as Entry;
            if (entry == null) return;
            T item = entry.Item;
            _session.Edit(() => _list().Remove(item));
            Refresh(null);
        }

        public void Refresh(T select = null)
        {
            _refreshing = true;
            object keep = select ?? _box.SelectedItem;
            int index = _box.SelectedIndex;

            _box.Items.Clear();
            foreach (T item in _list()) _box.Items.Add(item);
            _box.DisplayMemberPath = null;

            // ListBox показывает ToString(): подменяем элементы оболочками с названием.
            _box.Items.Clear();
            foreach (T item in _list()) _box.Items.Add(new Entry(item, _title(item)));

            Entry found = _box.Items.Cast<Entry>().FirstOrDefault(e => ReferenceEquals(e.Item, keep is Entry ? ((Entry)keep).Item : keep));
            if (found != null) _box.SelectedItem = found;
            else if (_box.Items.Count > 0) _box.SelectedIndex = Math.Min(Math.Max(index, 0), _box.Items.Count - 1);

            _refreshing = false;
            ShowDetail();
        }

        private sealed class Entry
        {
            public readonly T Item;
            private readonly string _text;
            public Entry(T item, string text) { Item = item; _text = text; }
            public override string ToString() { return _text; }
        }

        private void ShowDetail()
        {
            var entry = _box.SelectedItem as Entry;
            if (entry == null)
            {
                _detail.Content = new TextBlock { Text = Loc.T("Нечего показывать"), Foreground = Ui.Muted, Margin = new Thickness(12) };
                return;
            }

            var form = new FormPanel { Margin = new Thickness(10) };
            _form(entry.Item, form);
            _detail.Content = form;
        }
    }

    /// <summary>Параметры, цели и правила вдоль коридора: три редактора со своими полями.</summary>
    internal static class ModelEditors
    {
        // ---------------- параметры ----------------

        public static UIElement Params(EditorSession s)
        {
            ListEditor<ParamDef> editor = null;
            editor = new ListEditor<ParamDef>(s,
                () => s.Model.Params,
                () => new ParamDef { Name = UniqueName(s.Model.Params.Select(p => p.Name), "Param"), Kind = ParamKind.Double, Default = 0.0, Display = Loc.T("Параметр") },
                p => p.Name + "  —  " + p.DisplayOrName,
                (p, f) =>
                {
                    f.Row(Loc.T("Имя"), Ui.Field(p.Name, v => s.Edit(() => p.Name = v),
                        v => ModelValidator.IsIdentifier(v) ? null : Loc.T("латиница, цифры и _, не с цифры")),
                        Loc.T("Идентификатор: он же имя в выражениях и в .atc"));
                    f.Row(Loc.T("Название"), Ui.Field(p.Display, v => s.Edit(() => p.Display = v)), Loc.T("Что видит пользователь в Civil 3D"));
                    f.Row(Loc.T("Вид"), Ui.Combo(new[] { "Double", "Long", "String", "Bool", "Enum" }, p.Kind.ToString(), v =>
                    {
                        ParamKind k;
                        if (!Enum.TryParse(v, out k) || k == p.Kind) return;
                        s.Edit(() => { p.Kind = k; p.Default = DefaultFor(k, p.Default); });
                        editor.Refresh(p);
                    }));
                    f.Row(Loc.T("По умолчанию"), Ui.Field(DefaultText(p), v => s.Edit(() => p.Default = ParseDefault(p.Kind, v)),
                        v => p.Kind == ParamKind.String ? null : (TryNumber(v) ? null : Loc.T("число"))));
                    if (p.Kind == ParamKind.Double || p.Kind == ParamKind.Long)
                    {
                        f.Row(Loc.T("Минимум"), Ui.Field(p.Min.HasValue ? Num(p.Min.Value) : "", v => s.Edit(() => p.Min = ParseOpt(v)), v => OptError(v)));
                        f.Row(Loc.T("Максимум"), Ui.Field(p.Max.HasValue ? Num(p.Max.Value) : "", v => s.Edit(() => p.Max = ParseOpt(v)), v => OptError(v)));
                    }

                    if (p.Kind == ParamKind.Enum)
                        f.Row(Loc.T("Элементы"), Ui.Field(string.Join("\n", p.Items.Select(i => i.Key + " | " + i.Display + " | " + i.Value)),
                            v => s.Edit(() => p.Items = ParseItems(v)), null, true),
                            Loc.T("По строке: ключ | название | значение"));

                    f.Row(Loc.T("Раздел"), Ui.Field(p.Group ?? "", v => s.Edit(() => p.Group = string.IsNullOrWhiteSpace(v) ? null : v)));
                    f.Row(Loc.T("Описание"), Ui.Field(p.Description ?? "", v => s.Edit(() => p.Description = string.IsNullOrWhiteSpace(v) ? null : v), null, true));
                });
            return editor;
        }

        // ---------------- цели ----------------

        public static UIElement Targets(EditorSession s)
        {
            ListEditor<TargetDef> editor = null;
            editor = new ListEditor<TargetDef>(s,
                () => s.Model.Targets,
                () => new TargetDef { Name = UniqueName(s.Model.Targets.Select(t => t.Name), "Target"), Kind = TargetKind.Elevation, Display = Loc.T("Цель") },
                t => t.Name + "  —  " + t.Kind,
                (t, f) =>
                {
                    f.Row(Loc.T("Имя"), Ui.Field(t.Name, v => s.Edit(() => t.Name = v),
                        v => ModelValidator.IsIdentifier(v) ? null : Loc.T("латиница, цифры и _, не с цифры")),
                        Loc.T("В выражениях: Имя (значение, NaN если не задана) и has.Имя"));
                    f.Row(Loc.T("Название"), Ui.Field(t.Display, v => s.Edit(() => t.Display = v)), Loc.T("Так цель называется в окне целей коридора"));
                    f.Row(Loc.T("Вид"), Ui.Combo(new[] { "Elevation", "Offset", "Surface" }, t.Kind.ToString(), v =>
                    {
                        TargetKind k;
                        if (!Enum.TryParse(v, out k) || k == t.Kind) return;
                        s.Edit(() => t.Kind = k);
                        editor.Refresh(t);
                    }), Loc.T("Elevation — отметка (профиль), Offset — смещение, Surface — поверхность"));
                    f.Row(Loc.T("Описание"), Ui.Field(t.Description ?? "", v => s.Edit(() => t.Description = string.IsNullOrWhiteSpace(v) ? null : v), null, true));
                });
            return editor;
        }

        // ---------------- правила вдоль коридора ----------------

        public static UIElement Rules(EditorSession s)
        {
            ListEditor<AlongRule> editor = null;
            var kinds = new List<KeyValuePair<string, Func<AlongRule>>>
            {
                new KeyValuePair<string, Func<AlongRule>>(Loc.T("уровни"), () => new LevelCrossingsRule { Target = s.Model.Targets.Select(t => t.Name).FirstOrDefault(), Description = Loc.T("скачок слоёв") }),
                new KeyValuePair<string, Func<AlongRule>>(Loc.T("шаг"), () => new PeriodicRule { Description = Loc.T("доп.сечения по шагу") }),
                new KeyValuePair<string, Func<AlongRule>>(Loc.T("изломы"), () => new ProfileBreaksRule { Target = s.Model.Targets.Select(t => t.Name).FirstOrDefault(), Description = Loc.T("изломы профиля") }),
                new KeyValuePair<string, Func<AlongRule>>(Loc.T("переход"), () => new BoundaryTransitionRule { Description = Loc.T("переход у скачка") })
            };

            editor = new ListEditor<AlongRule>(s,
                () => s.Model.Rules, null,
                r => Describe(r),
                (r, f) =>
                {
                    f.Row(Loc.T("Метка"), Ui.Field(r.Description, v => s.Edit(() => r.Description = v), v => string.IsNullOrWhiteSpace(v) ? Loc.T("обязательно") : null),
                          Loc.T("По метке (плюс имя базовой линии) свои сечения отличают от чужих"));
                    f.Row(Loc.T("Полузазор"), Ui.Field(Num(r.HalfGap), v => s.Edit(() => r.HalfGap = double.Parse(v, CultureInfo.InvariantCulture)),
                          v => { double d; return TryNumber(v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0 && d <= 0.1 ? null : Loc.T("от 0 до 0.1"); }),
                          Loc.T("Пары сечений «до» и «после» излома"));
                    f.Row(Loc.T("Условие"), Ui.Field(r.When ?? "", v => s.Edit(() => r.When = string.IsNullOrWhiteSpace(v) ? null : v),
                          v => string.IsNullOrWhiteSpace(v) ? null : MseSa.Expr.Expression.Validate(v)), Loc.T("Правило действует, пока условие истинно; пусто — всегда"));

                    var lv = r as LevelCrossingsRule;
                    if (lv != null)
                    {
                        f.Row(Loc.T("Цель-профиль"), TargetCombo(s, lv.Target, v => s.Edit(() => lv.Target = v)));
                        f.Row(Loc.T("Нижний уровень"), Expr(s, lv.BaseHeight, v => lv.BaseHeight = v));
                        f.Row(Loc.T("Шаг уровней"), Expr(s, lv.StepHeight, v => lv.StepHeight = v));
                        f.Row(Loc.T("Число уровней"), Expr(s, lv.Count, v => lv.Count = v));
                        f.Row(Loc.T("Привязка к сетке"), Ui.Field(lv.Snap ?? "", v => s.Edit(() => lv.Snap = string.IsNullOrWhiteSpace(v) ? null : v),
                              v => string.IsNullOrWhiteSpace(v) ? null : MseSa.Expr.Expression.Validate(v)),
                              Loc.T("Пикет переносится на ближайший узел сетки от начала области (половина длины блока); пусто — точный"));
                    }

                    var pr = r as PeriodicRule;
                    if (pr != null)
                    {
                        f.Row(Loc.T("Шаг вдоль оси"), Expr(s, pr.Step, v => pr.Step = v));
                        f.Row(Loc.T("Отступ от начала"), Expr(s, pr.Offset, v => pr.Offset = v));
                    }

                    var br = r as ProfileBreaksRule;
                    if (br != null) f.Row(Loc.T("Цель-профиль"), TargetCombo(s, br.Target, v => s.Edit(() => br.Target = v)));

                    var tr = r as BoundaryTransitionRule;
                    if (tr != null)
                    {
                        f.Row(Loc.T("Отступ"), Expr(s, tr.Offset, v => tr.Offset = v));
                        f.Row(Loc.T("Высота"), Expr(s, tr.Height, v => tr.Height = v));
                        f.Row(Loc.T("Заложение"), Expr(s, tr.Slope, v => tr.Slope = v));
                        f.Row(Loc.T("Шаг уровней"), Expr(s, tr.LevelHeight, v => tr.LevelHeight = v));
                        f.Row(Loc.T("Число уровней"), Expr(s, tr.Levels, v => tr.Levels = v));
                        f.Row(Loc.T("Зонд"), Expr(s, tr.Probe, v => tr.Probe = v), Loc.T("На сколько отступить от границы, чтобы увидеть скачок профиля"));
                    }
                }, kinds);
            return editor;
        }

        private static string Describe(AlongRule r)
        {
            switch (r.TypeName)
            {
                case "levels": return Loc.T("Уровни слоёв: ") + r.Description;
                case "periodic": return Loc.T("По шагу: ") + r.Description;
                case "breaks": return Loc.T("Изломы: ") + r.Description;
                case "transition": return Loc.T("Переход у скачка: ") + r.Description;
                default: return r.Description;
            }
        }

        private static TextBox Expr(EditorSession s, string value, Action<string> set)
        {
            return Ui.Field(value, v => s.Edit(() => set(v)), v => Expression.Validate(v));
        }

        private static ComboBox TargetCombo(EditorSession s, string current, Action<string> set)
        {
            IEnumerable<string> names = s.Model.Targets.Where(t => t.Kind == TargetKind.Elevation).Select(t => t.Name);
            return Ui.Combo(names, current, set);
        }

        // ---------------- разбор значений ----------------

        private static string UniqueName(IEnumerable<string> taken, string prefix)
        {
            var set = new HashSet<string>(taken, StringComparer.Ordinal);
            for (int i = 1; ; i++)
                if (!set.Contains(prefix + i)) return prefix + i;
        }

        private static string Num(double d)
        {
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        private static bool TryNumber(string v)
        {
            double d;
            return double.TryParse((v ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }

        private static string OptError(string v)
        {
            return string.IsNullOrWhiteSpace(v) || TryNumber(v) ? null : Loc.T("число или пусто");
        }

        private static double? ParseOpt(string v)
        {
            if (string.IsNullOrWhiteSpace(v) || !TryNumber(v)) return null;
            return double.Parse(v.Trim().Replace(',', '.'), CultureInfo.InvariantCulture);
        }

        private static string DefaultText(ParamDef p)
        {
            if (p.Default is bool) return (bool)p.Default ? "1" : "0";
            if (p.Default is double) return Num((double)p.Default);
            return Convert.ToString(p.Default, CultureInfo.InvariantCulture);
        }

        private static object ParseDefault(ParamKind kind, string v)
        {
            if (kind == ParamKind.String) return v;

            double d = ParseOpt(v) ?? 0.0;
            if (kind == ParamKind.Bool) return Math.Abs(d) > 0.0;
            if (kind == ParamKind.Long || kind == ParamKind.Enum) return Math.Round(d);
            return d;
        }

        private static object DefaultFor(ParamKind kind, object current)
        {
            switch (kind)
            {
                case ParamKind.String: return Convert.ToString(current, CultureInfo.InvariantCulture) ?? "";
                case ParamKind.Bool: return current is bool ? current : (object)false;
                default: return current is double ? Math.Round((double)current, kind == ParamKind.Double ? 6 : 0) : 0.0;
            }
        }

        private static List<EnumItem> ParseItems(string text)
        {
            var list = new List<EnumItem>();
            foreach (string line in (text ?? "").Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = line.Split('|').Select(x => x.Trim()).ToArray();
                if (parts.Length == 0 || parts[0].Length == 0) continue;

                int value = list.Count;
                if (parts.Length > 2) int.TryParse(parts[2], out value);
                list.Add(new EnumItem { Key = parts[0], Display = parts.Length > 1 ? parts[1] : parts[0], Value = value });
            }

            return list;
        }
    }
}

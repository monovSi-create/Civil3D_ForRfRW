using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Expression = MseSa.Expr.Expression;
using MseSa.Model;

namespace MseSa.Editor
{
    /// <summary>Поля выбранного шага. Каждая правка идёт через сессию (отмена, перестроение узлов и предпросмотра).</summary>
    internal sealed class StepEditor : ScrollViewer
    {
        private readonly EditorSession _session;

        /// <summary>Открытая конструкция, из которой можно взять параметры и цели (окно шаблона).</summary>
        public Func<SectionModel> Library;

        public StepEditor(EditorSession session)
        {
            _session = session;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Rebuild();
        }

        public void Rebuild()
        {
            Step s = _session.Selected;
            if (s == null)
            {
                Content = new TextBlock
                {
                    Text = Loc.T("Выберите узел на схеме или шаг в дереве."),
                    Foreground = Ui.Muted,
                    Margin = new Thickness(12),
                    TextWrapping = TextWrapping.Wrap
                };
                return;
            }

            var form = new FormPanel { Margin = new Thickness(10) };
            form.Wide(Ui.Text(StepOps.Kind(s) + ": " + StepOps.Title(s), 14, true, Ui.Accent));
            form.Wide(Ui.Check(Loc.T("Включён в построение"), !s.Disabled, v => Apply(() => s.Disabled = !v)));

            var let = s as LetStep;
            if (let != null)
            {
                form.Row(Loc.T("Имя"), Name(let.Name, v => let.Name = v));
                form.Row(Loc.T("Значение"), Value(let.Value, v => let.Value = v), Loc.T("Выражение. Уже объявленная выше переменная обновляется (так копятся суммы в циклах)."));
            }

            var pt = s as PointStep;
            if (pt != null)
            {
                form.Row(Loc.T("Имя"), Name(pt.Name, v => pt.Name = v), Loc.T("Поля точки в выражениях: имя.o (смещение) и имя.e (отметка)"));
                PointFields(form, pt);
                form.Row(Loc.T("Коды"), Codes(pt.Codes), Loc.T("Коды точки через запятую"));
            }

            var lk = s as LinkStep;
            if (lk != null)
            {
                List<string> points = FlowActions.VisiblePoints(_session.Model, lk);
                form.Row(Loc.T("От точки"), Pick(points, lk.From, v => lk.From = v, null));
                form.Row(Loc.T("До точки"), Pick(points, lk.To, v => lk.To = v, null));
                form.Row(Loc.T("Коды"), Codes(lk.Codes));
            }

            var path = s as PathStep;
            if (path != null)
            {
                form.Row(Loc.T("Точки"), Ui.Field(string.Join(", ", path.Points), v => Apply(() => path.Points = Split(v)), null, true),
                         Loc.T("Имена ранее созданных точек через запятую, по порядку обхода"));
                form.Row(Loc.T("Добавить точку"), Pick(FlowActions.VisiblePoints(_session.Model, path), null, v => path.Points.Add(v), null));
                form.Row("", Ui.Check(Loc.T("Замкнутый контур"), path.Closed, v => Apply(() => path.Closed = v)));
                form.Row(Loc.T("Коды связей"), Codes(path.LinkCodes), Loc.T("Общие для всех рёбер"));
                form.Row(Loc.T("Рёбра"), Ui.Field(EdgesText(path), v => Apply(() => path.Edges = ParseEdges(v)), v => EdgesError(v, path), true),
                         Loc.T("Свои коды ребра: «номер: код1 | код2; номер: код». Заменяют общие."));
                form.Row(Loc.T("Коды фигуры"), Codes(path.ShapeCodes), Loc.T("Замкнутый контур с кодами фигуры даёт материал (shape)"));
            }

            var rep = s as RepeatStep;
            if (rep != null)
            {
                form.Row(Loc.T("Счётчик"), Name(rep.Var, v => rep.Var = v));
                form.Row(Loc.T("От"), Expr(rep.From, v => rep.From = v));
                form.Row(Loc.T("Шаг"), Expr(rep.StepBy, v => rep.StepBy = v));
                form.Row(Loc.T("Повторов"), Expr(rep.Count, v => rep.Count = v), Loc.T("Число повторений. Пусто условие — считается по нему"));
                form.Row(Loc.T("Пока (условие)"), Ui.Field(rep.While ?? "", v => Apply(() => rep.While = string.IsNullOrWhiteSpace(v) ? null : v),
                                                    v => string.IsNullOrWhiteSpace(v) ? null : Expression.Validate(v)),
                         Loc.T("Если задано, цикл идёт, пока условие истинно"));
                form.Row(Loc.T("Предел"), Ui.Field(rep.MaxIterations.ToString(), v =>
                {
                    int n;
                    if (int.TryParse(v, out n) && n > 0) Apply(() => rep.MaxIterations = n);
                }, v => { int n; return int.TryParse(v, out n) && n > 0 ? null : Loc.T("целое число больше нуля"); }),
                         Loc.T("Предохранитель от бесконечного цикла"));
            }

            var ly = s as LayersStep;
            if (ly != null) LayerFields(form, ly);

            var iff = s as IfStep;
            if (iff != null) form.Row(Loc.T("Условие"), ExpressionPicker.Wrap(Expr(iff.Cond, v => iff.Cond = v), _session, Library, true, v => iff.Cond = v),
                                        Loc.T("Истинно — ветка «да», иначе «нет». Кнопка ▾ — условия по параметрам и целям"));

            var grp = s as GroupStep;
            if (grp != null)
            {
                form.Row(Loc.T("Название"), Ui.Field(grp.Name, v => Apply(() => grp.Name = v)));
                Func<string, string> optional = v => string.IsNullOrWhiteSpace(v) ? null : Expression.Validate(v);
                form.Row(Loc.T("Начало: смещение"), Ui.Field(grp.OriginO ?? "", v => Apply(() => grp.OriginO = string.IsNullOrWhiteSpace(v) ? null : v), optional),
                         Loc.T("Пусто — без сдвига. Заданное начало делает группу деталью: точки внутри отсчитываются от него"));
                form.Row(Loc.T("Начало: отметка"), Ui.Field(grp.OriginE ?? "", v => Apply(() => grp.OriginE = string.IsNullOrWhiteSpace(v) ? null : v), optional));
            }

            form.Row(Loc.T("Комментарий"), Ui.Field(s.Comment ?? "", v => Apply(() => s.Comment = string.IsNullOrWhiteSpace(v) ? null : v)));

            // Что этот шаг читает и пишет — по этому на схеме идут провода.
            HashSet<string> outer = new HashSet<string>(_session.Model.Steps.OfType<LetStep>().Select(l => l.Name));
            DefUse.Info info = DefUse.Analyze(s, outer);
            if (info.Reads.Count > 0) form.Wide(Hint(Loc.T("Читает: ") + string.Join(", ", info.Reads.OrderBy(x => x))));
            if (info.Writes.Count > 0) form.Wide(Hint(Loc.T("Задаёт: ") + string.Join(", ", info.Writes.OrderBy(x => x))));

            Content = form;
        }

        // ---------------- точка ----------------

        private void PointFields(FormPanel form, PointStep pt)
        {
            form.Row(Loc.T("От точки"), Pick(FlowActions.VisiblePoints(_session.Model, pt), pt.From, v => pt.From = v, Loc.T("— начало —")),
                     Loc.T("Опорная точка. «Начало» — точка присоединения, а внутри компонента или слоя — его начало"));

            var modes = new[] { Loc.T("Δx и Δy"), Loc.T("Δx и уклон"), Loc.T("Δy и заложение"), Loc.T("Угол и длина") };
            form.Row(Loc.T("Способ"), Ui.Combo(modes, modes[(int)pt.Mode], v => Apply(() => pt.Mode = (PointMode)Array.IndexOf(modes, v))));

            string first, second, firstTip, secondTip;
            switch (pt.Mode)
            {
                case PointMode.Slope:
                    first = "Δx"; firstTip = Loc.T("Приращение смещения: плюс — от оси в засыпку");
                    second = Loc.T("Уклон"); secondTip = Loc.T("Подъём на 1 м по горизонтали; минус — вниз");
                    break;
                case PointMode.Grade:
                    first = Loc.T("Заложение"); firstTip = Loc.T("Сколько метров по горизонтали на 1 м высоты (1:m)");
                    second = "Δy"; secondTip = Loc.T("Приращение отметки");
                    break;
                case PointMode.Angle:
                    first = Loc.T("Угол, °"); firstTip = Loc.T("От горизонтали, против часовой");
                    second = Loc.T("Длина"); secondTip = null;
                    break;
                default:
                    first = "Δx"; firstTip = Loc.T("Приращение смещения: плюс — от оси в засыпку");
                    second = "Δy"; secondTip = Loc.T("Приращение отметки");
                    break;
            }

            form.Row(first, Value(pt.Offset, v => pt.Offset = v), firstTip);
            form.Row(second, Value(pt.Elevation, v => pt.Elevation = v), secondTip);

            SectionModel m = _session.Model;
            form.Row(Loc.T("x на цель"), Pick(m.Targets.Where(t => t.Kind == TargetKind.Offset).Select(t => t.Name).ToList(),
                     pt.OffsetTarget, v => pt.OffsetTarget = v, Loc.T("— нет —")),
                     Loc.T("Заданная в коридоре цель-смещение заменяет вычисленное смещение. Цели объявляются на вкладке «Цели»"));
            form.Row(Loc.T("y на цель"), Pick(m.Targets.Where(t => t.Kind != TargetKind.Offset).Select(t => t.Name).ToList(),
                     pt.ElevationTarget, v => pt.ElevationTarget = v, Loc.T("— нет —")),
                     Loc.T("Заданная цель-отметка или поверхность заменяет вычисленную отметку"));
        }

        // ---------------- цикл слоёв ----------------

        private void LayerFields(FormPanel form, LayersStep ly)
        {
            form.Row(Loc.T("Название"), Ui.Field(ly.Name, v => Apply(() => ly.Name = v)));
            form.Row(Loc.T("Шаг слоя, м"), Value(ly.Height, v => ly.Height = v), Loc.T("Толщина типового слоя"));
            form.Row(Loc.T("До высоты, м"), Value(ly.Total, v => ly.Total = v), Loc.T("Высота от начала цикла. Например: has.TopProfile ? TopProfile : 3"));

            var kinds = new[] { Loc.T("отдельным тонким слоем"), Loc.T("прибавить к верхнему"), Loc.T("не строить") };
            form.Row(Loc.T("Остаток сверху"), Ui.Combo(kinds, kinds[(int)ly.Remainder], v => Apply(() => ly.Remainder = (LayerRemainder)Array.IndexOf(kinds, v))));

            form.Row(Loc.T("Первый слой, м"), Optional(ly.FirstHeight, v => ly.FirstHeight = v), Loc.T("Пусто — как остальные"));
            form.Row(Loc.T("Не больше слоёв"), Optional(ly.MaxLayers, v => ly.MaxLayers = v), Loc.T("Пусто — без ограничения"));
            form.Row(Loc.T("Наклон лица"), Optional(ly.Shift, v => ly.Shift = v), Loc.T("Сдвиг слоя по смещению на 1 м высоты"));
            form.Row(Loc.T("Начало: смещение"), Optional(ly.OriginO, v => ly.OriginO = v));
            form.Row(Loc.T("Начало: отметка"), Optional(ly.OriginE, v => ly.OriginE = v));
            form.Row(Loc.T("Номер слоя"), Name(ly.Var, v => ly.Var = v));
            form.Wide(Hint(Loc.T("Внутри слоя точки отсчитываются от его нижнего угла. Доступны: номер слоя (с 1), LayerH — толщина, LayerZ — низ слоя, LayerCount, isFirst, isTop. Разные слои задаются решением, например: i <= 3")));
        }

        // ---------------- помощники ----------------

        private TextBox Optional(string value, Action<string> set)
        {
            return Ui.Field(value ?? "", v => Apply(() => set(string.IsNullOrWhiteSpace(v) ? null : v)),
                            v => string.IsNullOrWhiteSpace(v) ? null : Expression.Validate(v));
        }

        // Выбор из имён. none — строка «ничего» (null в модели); current вне списка остаётся видимым.
        private ComboBox Pick(List<string> names, string current, Action<string> set, string none)
        {
            var items = new List<string>();
            if (none != null) items.Add(none);
            items.AddRange(names.Distinct());
            if (!string.IsNullOrEmpty(current) && !items.Contains(current)) items.Add(current);

            string selected = string.IsNullOrEmpty(current) ? none : current;
            return Ui.Combo(items, selected, v => Apply(() => set(v == none ? null : v)));
        }

        private TextBlock Hint(string text)
        {
            TextBlock t = Ui.Text(text, 11, false, Ui.Muted);
            t.Margin = new Thickness(0, 8, 0, 0);
            return t;
        }

        private void Apply(Action change)
        {
            _session.Edit(change);
        }

        private TextBox Expr(string value, Action<string> set)
        {
            return Ui.Field(value, v => Apply(() => set(v)), v => Expression.Validate(v));
        }

        // Числовое поле с кнопкой выбора параметра.
        private UIElement Value(string value, Action<string> set)
        {
            return ExpressionPicker.Wrap(Expr(value, set), _session, Library, false, set);
        }

        private TextBox Name(string value, Action<string> set)
        {
            return Ui.Field(value, v => Apply(() => set(v)),
                v => MseSa.Validation.ModelValidator.IsIdentifier(v) ? null : Loc.T("латиница, цифры и _, не с цифры"));
        }

        private TextBox Codes(List<string> list)
        {
            return Ui.Field(string.Join(", ", list), v =>
            {
                List<string> parsed = Split(v);
                Apply(() => { list.Clear(); list.AddRange(parsed); });
            });
        }

        private static List<string> Split(string text)
        {
            return (text ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                               .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        // Рёбра: «0: Бетон | Гидроизоляция; 3: Бетон».
        private static string EdgesText(PathStep p)
        {
            return string.Join("; ", p.Edges.Select(e => e.Index + ": " + string.Join(" | ", e.Codes)));
        }

        private static List<EdgeCodes> ParseEdges(string text)
        {
            var list = new List<EdgeCodes>();
            foreach (string part in (text ?? "").Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = part.IndexOf(':');
                int index;
                if (colon < 0 || !int.TryParse(part.Substring(0, colon).Trim(), out index)) continue;

                list.Add(new EdgeCodes
                {
                    Index = index,
                    Codes = part.Substring(colon + 1).Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList()
                });
            }

            return list;
        }

        private static string EdgesError(string text, PathStep p)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            int edges = p.Closed ? p.Points.Count : p.Points.Count - 1;
            foreach (EdgeCodes e in ParseEdges(text))
                if (e.Index < 0 || e.Index >= edges) return Loc.T("ребра ") + e.Index + Loc.T(" нет (в контуре их ") + edges + ")";

            return text.Split(';').Any(x => x.Trim().Length > 0 && x.IndexOf(':') < 0) ? Loc.T("формат: номер: код | код; номер: код") : null;
        }
    }
}

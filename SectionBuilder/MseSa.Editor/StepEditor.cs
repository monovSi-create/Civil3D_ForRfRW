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
                    Text = "Выберите узел на схеме или шаг в дереве.",
                    Foreground = Ui.Muted,
                    Margin = new Thickness(12),
                    TextWrapping = TextWrapping.Wrap
                };
                return;
            }

            var form = new FormPanel { Margin = new Thickness(10) };
            form.Wide(Ui.Text(StepOps.Kind(s) + ": " + StepOps.Title(s), 14, true, Ui.Accent));

            var let = s as LetStep;
            if (let != null)
            {
                form.Row("Имя", Name(let.Name, v => let.Name = v));
                form.Row("Значение", Expr(let.Value, v => let.Value = v), "Выражение. Уже объявленная выше переменная обновляется (так копятся суммы в циклах).");
            }

            var pt = s as PointStep;
            if (pt != null)
            {
                form.Row("Имя", Name(pt.Name, v => pt.Name = v), "Поля точки в выражениях: имя.o (смещение) и имя.e (отметка)");
                form.Row("Смещение", Expr(pt.Offset, v => pt.Offset = v), "Растёт от оси наружу; сторона учитывается при построении");
                form.Row("Отметка", Expr(pt.Elevation, v => pt.Elevation = v), "От точки присоединения");
                form.Row("Коды", Codes(pt.Codes), "Коды точки через запятую");
            }

            var lk = s as LinkStep;
            if (lk != null)
            {
                form.Row("От точки", Ui.Field(lk.From, v => Apply(() => lk.From = v)));
                form.Row("До точки", Ui.Field(lk.To, v => Apply(() => lk.To = v)));
                form.Row("Коды", Codes(lk.Codes));
            }

            var path = s as PathStep;
            if (path != null)
            {
                form.Row("Точки", Ui.Field(string.Join(", ", path.Points), v => Apply(() => path.Points = Split(v)), null, true),
                         "Имена ранее созданных точек через запятую, по порядку обхода");
                form.Row("", Ui.Check("Замкнутый контур", path.Closed, v => Apply(() => path.Closed = v)));
                form.Row("Коды связей", Codes(path.LinkCodes), "Общие для всех рёбер");
                form.Row("Рёбра", Ui.Field(EdgesText(path), v => Apply(() => path.Edges = ParseEdges(v)), v => EdgesError(v, path), true),
                         "Свои коды ребра: «номер: код1 | код2; номер: код». Заменяют общие.");
                form.Row("Коды фигуры", Codes(path.ShapeCodes), "Замкнутый контур с кодами фигуры даёт материал (shape)");
            }

            var rep = s as RepeatStep;
            if (rep != null)
            {
                form.Row("Счётчик", Name(rep.Var, v => rep.Var = v));
                form.Row("От", Expr(rep.From, v => rep.From = v));
                form.Row("Шаг", Expr(rep.StepBy, v => rep.StepBy = v));
                form.Row("Повторов", Expr(rep.Count, v => rep.Count = v), "Число повторений. Пусто условие — считается по нему");
                form.Row("Пока (условие)", Ui.Field(rep.While ?? "", v => Apply(() => rep.While = string.IsNullOrWhiteSpace(v) ? null : v),
                                                    v => string.IsNullOrWhiteSpace(v) ? null : Expression.Validate(v)),
                         "Если задано, цикл идёт, пока условие истинно");
                form.Row("Предел", Ui.Field(rep.MaxIterations.ToString(), v =>
                {
                    int n;
                    if (int.TryParse(v, out n) && n > 0) Apply(() => rep.MaxIterations = n);
                }, v => { int n; return int.TryParse(v, out n) && n > 0 ? null : "целое число больше нуля"; }),
                         "Предохранитель от бесконечного цикла");
            }

            var iff = s as IfStep;
            if (iff != null) form.Row("Условие", Expr(iff.Cond, v => iff.Cond = v));

            var grp = s as GroupStep;
            if (grp != null) form.Row("Название", Ui.Field(grp.Name, v => Apply(() => grp.Name = v)));

            form.Row("Комментарий", Ui.Field(s.Comment ?? "", v => Apply(() => s.Comment = string.IsNullOrWhiteSpace(v) ? null : v)));

            // Что этот шаг читает и пишет — по этому на схеме идут провода.
            HashSet<string> outer = new HashSet<string>(_session.Model.Steps.OfType<LetStep>().Select(l => l.Name));
            DefUse.Info info = DefUse.Analyze(s, outer);
            if (info.Reads.Count > 0) form.Wide(Hint("Читает: " + string.Join(", ", info.Reads.OrderBy(x => x))));
            if (info.Writes.Count > 0) form.Wide(Hint("Задаёт: " + string.Join(", ", info.Writes.OrderBy(x => x))));

            Content = form;
        }

        // ---------------- помощники ----------------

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

        private TextBox Name(string value, Action<string> set)
        {
            return Ui.Field(value, v => Apply(() => set(v)),
                v => MseSa.Validation.ModelValidator.IsIdentifier(v) ? null : "латиница, цифры и _, не с цифры");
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
                if (e.Index < 0 || e.Index >= edges) return "ребра " + e.Index + " нет (в контуре их " + edges + ")";

            return text.Split(';').Any(x => x.Trim().Length > 0 && x.IndexOf(':') < 0) ? "формат: номер: код | код; номер: код" : null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MseSa.Model;

namespace MseSa.Editor
{
    /// <summary>Элементы палитры блок-схемы.</summary>
    public enum ElementKind { Point, Link, Shape, Let, Decision, Layers, Repeat, Component }

    /// <summary>
    /// Создание и вставка элементов блок-схемы. Новый элемент получает разумные значения из соседей
    /// (точка — от предыдущей, фигура — по точкам того же блока), чтобы в нём было что поправить,
    /// а не пустые поля.
    /// </summary>
    public static class FlowActions
    {
        public static readonly ElementKind[] Palette =
        {
            ElementKind.Point, ElementKind.Link, ElementKind.Shape, ElementKind.Decision,
            ElementKind.Layers, ElementKind.Component, ElementKind.Let, ElementKind.Repeat
        };

        public static string Title(ElementKind kind)
        {
            switch (kind)
            {
                case ElementKind.Point: return Loc.T("Точка");
                case ElementKind.Link: return Loc.T("Связь");
                case ElementKind.Shape: return Loc.T("Фигура");
                case ElementKind.Decision: return Loc.T("Решение");
                case ElementKind.Layers: return Loc.T("Цикл слоёв");
                case ElementKind.Component: return Loc.T("Компонент");
                case ElementKind.Let: return Loc.T("Переменная");
                default: return Loc.T("Цикл");
            }
        }

        public static string Hint(ElementKind kind)
        {
            switch (kind)
            {
                case ElementKind.Point: return Loc.T("Точка от другой точки: смещения, уклон, заложение, угол или цель");
                case ElementKind.Link: return Loc.T("Линия между двумя точками");
                case ElementKind.Shape: return Loc.T("Замкнутый контур по точкам — материал");
                case ElementKind.Decision: return Loc.T("Если условие выполнено — одна ветка, иначе другая");
                case ElementKind.Layers: return Loc.T("Типовой слой, повторяющийся по высоте с заданным шагом");
                case ElementKind.Component: return Loc.T("Часть конструкции со своим началом координат (фундамент, блок, верх)");
                case ElementKind.Let: return Loc.T("Именованное значение, чтобы не повторять выражение");
                default: return Loc.T("Повторить заданное число раз или пока условие истинно");
            }
        }

        /// <summary>
        /// Вставить новый элемент в список на место index (внутри <paramref name="list"/> модели).
        /// Правка идёт через сессию; новый элемент выбирается.
        /// </summary>
        public static void Insert(EditorSession session, List<Step> list, int index, ElementKind kind)
        {
            Step created = Create(session.Model, list, index, kind);
            session.Edit(() => list.Insert(Math.Max(0, Math.Min(index, list.Count)), created));
            session.Select(created);
        }

        /// <summary>
        /// Щелчок по палитре: внутрь выбранного блока (компонент, цикл, ветка «да»), после выбранного
        /// элемента, а без выбора — в конец.
        /// </summary>
        public static void InsertAtSelection(EditorSession session, ElementKind kind)
        {
            Step selected = session.Selected;
            if (selected != null)
            {
                List<Step> inside = StepOps.Children(selected).FirstOrDefault();
                if (inside != null) { Insert(session, inside, inside.Count, kind); return; }

                List<Step> parent = StepOps.ParentList(session.Model, selected);
                if (parent != null) { Insert(session, parent, parent.IndexOf(selected) + 1, kind); return; }
            }

            Insert(session, session.Model.Steps, session.Model.Steps.Count, kind);
        }

        private static Step Create(SectionModel m, List<Step> list, int index, ElementKind kind)
        {
            // Точки, видимые в месте вставки: объявленные раньше в этом блоке и во всех объемлющих.
            var probe = new LetStep();
            var copy = new List<Step>(list);
            copy.Insert(Math.Max(0, Math.Min(index, copy.Count)), probe);
            List<string> local = copy.TakeWhile(s => s != probe).OfType<PointStep>().Select(p => p.Name).ToList();
            List<string> visible = VisiblePoints(m.Steps, list, index);

            var taken = new HashSet<string>(StepOps.All(m.Steps).Select(StepOps.Title), StringComparer.Ordinal);
            foreach (ParamDef p in m.Params) taken.Add(p.Name);
            foreach (TargetDef t in m.Targets) taken.Add(t.Name);
            Func<string, string> unique = prefix =>
            {
                for (int i = 1; ; i++)
                    if (!taken.Contains(prefix + i.ToString(CultureInfo.InvariantCulture))) return prefix + i.ToString(CultureInfo.InvariantCulture);
            };

            switch (kind)
            {
                case ElementKind.Point:
                {
                    string from = local.LastOrDefault();
                    return new PointStep { Name = unique("P"), From = from, Offset = from == null ? "0" : "1", Elevation = "0" };
                }

                case ElementKind.Link:
                {
                    var link = new LinkStep { Codes = { Loc.T("Линия") } };
                    if (visible.Count > 0) link.To = visible[visible.Count - 1];
                    link.From = visible.Count > 1 ? visible[visible.Count - 2] : link.To;
                    return link;
                }

                case ElementKind.Shape:
                {
                    var shape = new PathStep { Closed = true, ShapeCodes = { Loc.T("Материал") } };
                    shape.Points.AddRange(local.Count >= 3 ? local : visible);
                    return shape;
                }

                case ElementKind.Decision:
                    return new IfStep { Cond = "true" };

                case ElementKind.Layers:
                {
                    TargetDef top = m.Targets.FirstOrDefault(t => t.Kind == TargetKind.Elevation);
                    return new LayersStep
                    {
                        Name = Loc.T("Слои"),
                        Height = "0.5",
                        Total = top == null ? "3" : "has." + top.Name + " ? " + top.Name + " : 3"
                    };
                }

                case ElementKind.Component:
                    return new GroupStep { Name = unique(Loc.T("Компонент ")), OriginO = "0", OriginE = "0" };

                case ElementKind.Let:
                    return new LetStep { Name = unique("v"), Value = "0" };

                default:
                    return new RepeatStep { Var = "k", Count = "3" };
            }
        }

        /// <summary>Имена точек, объявленных до места (list, index), с учётом вложенности.</summary>
        public static List<string> VisiblePoints(List<Step> root, List<Step> list, int index)
        {
            var names = new List<string>();
            Collect(root, list, index, names);
            return names;
        }

        /// <summary>Точки, видимые перед шагом.</summary>
        public static List<string> VisiblePoints(SectionModel m, Step step)
        {
            List<Step> list = StepOps.ParentList(m, step);
            return list == null ? new List<string>() : VisiblePoints(m.Steps, list, list.IndexOf(step));
        }

        // true — место найдено в этом списке или глубже; тогда в names остаётся всё видимое на пути к нему.
        private static bool Collect(List<Step> current, List<Step> target, int index, List<string> names)
        {
            if (ReferenceEquals(current, target))
            {
                for (int i = 0; i < index && i < current.Count; i++)
                {
                    var p = current[i] as PointStep;
                    if (p != null) names.Add(p.Name);
                }

                return true;
            }

            foreach (Step s in current)
            {
                foreach (List<Step> child in StepOps.Children(s))
                {
                    int mark = names.Count;
                    if (Collect(child, target, index, names)) return true;
                    names.RemoveRange(mark, names.Count - mark);
                }

                var p = s as PointStep;
                if (p != null) names.Add(p.Name);
            }

            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Expr;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.Editor
{
    /// <summary>Операции над деревом шагов: поиск родителя, перемещение, копирование, описание.</summary>
    public static class StepOps
    {
        /// <summary>Список, в котором лежит шаг (корень модели, тело группы, ветка if…). null — шага в модели нет.</summary>
        public static List<Step> ParentList(SectionModel m, Step target)
        {
            return Find(m.Steps, target);
        }

        private static List<Step> Find(List<Step> list, Step target)
        {
            if (list.Contains(target)) return list;

            foreach (Step s in list)
            {
                foreach (List<Step> child in Children(s))
                {
                    List<Step> found = Find(child, target);
                    if (found != null) return found;
                }
            }

            return null;
        }

        /// <summary>Вложенные списки шагов: тело группы и цикла, обе ветки условия.</summary>
        public static IEnumerable<List<Step>> Children(Step s)
        {
            var g = s as GroupStep;
            if (g != null) yield return g.Body;

            var r = s as RepeatStep;
            if (r != null) yield return r.Body;

            var i = s as IfStep;
            if (i != null) { yield return i.Then; yield return i.Else; }

            var ly = s as LayersStep;
            if (ly != null) yield return ly.Body;
        }

        public static bool Move(SectionModel m, Step s, int delta)
        {
            List<Step> list = ParentList(m, s);
            if (list == null) return false;

            int at = list.IndexOf(s);
            int to = at + delta;
            if (to < 0 || to >= list.Count) return false;

            list.RemoveAt(at);
            list.Insert(to, s);
            return true;
        }

        public static bool Delete(SectionModel m, Step s)
        {
            List<Step> list = ParentList(m, s);
            return list != null && list.Remove(s);
        }

        /// <summary>Копия шага сразу после оригинала; возвращает копию.</summary>
        public static Step Duplicate(SectionModel m, Step s)
        {
            List<Step> list = ParentList(m, s);
            if (list == null) return null;

            Step copy = ModelJson.CloneSteps(new List<Step> { s })[0];
            list.Insert(list.IndexOf(s) + 1, copy);
            return copy;
        }

        /// <summary>Вставить шаг после выбранного (в тот же список); нет выбора — в конец модели.</summary>
        public static void InsertAfter(SectionModel m, Step after, Step step)
        {
            List<Step> list = after == null ? null : ParentList(m, after);
            if (list == null) m.Steps.Add(step);
            else list.Insert(list.IndexOf(after) + 1, step);
        }

        public static IEnumerable<Step> All(List<Step> list)
        {
            foreach (Step s in list)
            {
                yield return s;
                foreach (List<Step> child in Children(s))
                    foreach (Step inner in All(child)) yield return inner;
            }
        }

        // ---------------- заголовки и описания ----------------

        public static string Kind(Step s)
        {
            switch (s.TypeName)
            {
                case "let": return Loc.T("Переменная");
                case "point": return Loc.T("Точка");
                case "link": return Loc.T("Связь");
                case "path": return Loc.T("Фигура");
                case "repeat": return Loc.T("Цикл");
                case "if": return Loc.T("Решение");
                case "layers": return Loc.T("Цикл слоёв");
                case "group": return Loc.T("Группа");
                default: return s.TypeName;
            }
        }

        public static string Title(Step s)
        {
            var let = s as LetStep; if (let != null) return let.Name;
            var pt = s as PointStep; if (pt != null) return pt.Name;
            var g = s as GroupStep; if (g != null) return g.Name;
            var lk = s as LinkStep; if (lk != null) return lk.From + " → " + lk.To;
            var p = s as PathStep; if (p != null) return string.IsNullOrEmpty(p.Name) ? (p.Closed ? Loc.T("замкнутый контур") : Loc.T("цепочка")) : p.Name;
            var r = s as RepeatStep; if (r != null) return Loc.T("для ") + r.Var;
            var i = s as IfStep; if (i != null) return Loc.T("если");
            var ly = s as LayersStep; if (ly != null) return ly.Name;
            return s.TypeName;
        }

        public static string Summary(Step s)
        {
            var let = s as LetStep; if (let != null) return "= " + Cut(let.Value, 34);
            var pt = s as PointStep; if (pt != null) return PointSummary(pt);
            var ly = s as LayersStep; if (ly != null) return Loc.T("шаг ") + Cut(ly.Height, 14) + Loc.T(" до ") + Cut(ly.Total, 18);
            var lk = s as LinkStep; if (lk != null) return string.Join(", ", lk.Codes);
            var p = s as PathStep; if (p != null) return p.Points.Count + Loc.T(" точек") + (p.ShapeCodes.Count > 0 ? Loc.T(", фигура «") + p.ShapeCodes[0] + "»" : "");
            var r = s as RepeatStep;
            if (r != null)
                return (string.IsNullOrEmpty(r.While) ? "×" + Cut(r.Count, 16) : Loc.T("пока ") + Cut(r.While, 20)) + ", " + Count(r.Body) + Loc.T(" шагов");
            var i = s as IfStep; if (i != null) return Cut(i.Cond, 30);
            var g = s as GroupStep; if (g != null) return Count(g.Body) + Loc.T(" шагов");
            return "";
        }

        private static string PointSummary(PointStep pt)
        {
            string a = Cut(pt.Offset, 14), b = Cut(pt.Elevation, 14), text;
            switch (pt.Mode)
            {
                case PointMode.Slope: text = "Δx " + a + Loc.T(", уклон ") + b; break;
                case PointMode.Grade: text = "Δy " + b + Loc.T(", заложение ") + a; break;
                case PointMode.Angle: text = Loc.T("угол ") + a + Loc.T(", длина ") + b; break;
                default: text = string.IsNullOrEmpty(pt.From) ? "(" + a + "; " + b + ")" : "Δx " + a + ", Δy " + b; break;
            }

            if (!string.IsNullOrEmpty(pt.From)) text = Loc.T("от ") + pt.From + ": " + text;
            if (!string.IsNullOrEmpty(pt.OffsetTarget)) text += ", x → " + pt.OffsetTarget;
            if (!string.IsNullOrEmpty(pt.ElevationTarget)) text += ", y → " + pt.ElevationTarget;
            return text;
        }

        public static int Count(List<Step> list)
        {
            return All(list).Count();
        }

        private static string Cut(string s, int n)
        {
            if (s == null) return "";
            return s.Length <= n ? s : s.Substring(0, n - 1) + "…";
        }

        /// <summary>Все выражения шага (без вложенных) — для подсветки ошибок.</summary>
        public static IEnumerable<string> Expressions(Step s)
        {
            var let = s as LetStep; if (let != null) yield return let.Value;
            var pt = s as PointStep; if (pt != null) { yield return pt.Offset; yield return pt.Elevation; }
            var ly = s as LayersStep;
            if (ly != null)
            {
                yield return ly.OriginO; yield return ly.OriginE; yield return ly.Height; yield return ly.FirstHeight;
                yield return ly.Total; yield return ly.Shift; yield return ly.MaxLayers;
            }
            var r = s as RepeatStep;
            if (r != null)
            {
                yield return r.From; yield return r.StepBy;
                yield return string.IsNullOrEmpty(r.While) ? r.Count : r.While;
            }

            var i = s as IfStep; if (i != null) yield return i.Cond;
        }
    }

    /// <summary>
    /// Кто что читает и пишет: по этому строятся провода между узлами. Читает — имена из выражений,
    /// которые не заданы внутри самого шага; пишет — переменные и точки, которые шаг оставляет для следующих.
    /// </summary>
    public static class DefUse
    {
        public sealed class Info
        {
            public readonly HashSet<string> Reads = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Writes = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>outerLets — переменные верхнего уровня: присваивание из вложенного шага попадает в них.</summary>
        public static Info Analyze(Step top, ISet<string> outerLets)
        {
            var info = new Info();
            Walk(top, new List<HashSet<string>>(), info, outerLets, true);
            return info;
        }

        /// <summary>То же, но выключенный верхний шаг разбирается так, будто он включён (для показа проводов к нему).</summary>
        public static Info AnalyzeAsEnabled(Step top, ISet<string> outerLets)
        {
            bool was = top.Disabled;
            top.Disabled = false;
            try { return Analyze(top, outerLets); }
            finally { top.Disabled = was; }
        }

        private static void Walk(Step s, List<HashSet<string>> scopes, Info info, ISet<string> outer, bool isTop)
        {
            if (s.Disabled) return;

            var let = s as LetStep;
            if (let != null)
            {
                Read(let.Value, scopes, info);
                if (isTop) info.Writes.Add(let.Name);
                else if (outer.Contains(let.Name) && !Local(let.Name, scopes)) info.Writes.Add(let.Name);
                else if (!Local(let.Name, scopes) && scopes.Count > 0) scopes[scopes.Count - 1].Add(let.Name);
                return;
            }

            var pt = s as PointStep;
            if (pt != null)
            {
                Read(pt.Offset, scopes, info);
                Read(pt.Elevation, scopes, info);
                ReadName(pt.From, scopes, info);
                ReadName(pt.OffsetTarget, scopes, info);
                ReadName(pt.ElevationTarget, scopes, info);
                ReadCodes(pt.Codes, scopes, info);
                if (isTop) info.Writes.Add(pt.Name);
                else if (scopes.Count > 0) scopes[scopes.Count - 1].Add(pt.Name);
                return;
            }

            var lk = s as LinkStep;
            if (lk != null) { ReadName(lk.From, scopes, info); ReadName(lk.To, scopes, info); ReadCodes(lk.Codes, scopes, info); return; }

            var path = s as PathStep;
            if (path != null)
            {
                foreach (string n in path.Points) ReadName(n, scopes, info);
                ReadCodes(path.LinkCodes, scopes, info);
                ReadCodes(path.ShapeCodes, scopes, info);
                foreach (EdgeCodes e in path.Edges) ReadCodes(e.Codes, scopes, info);
                return;
            }

            var rep = s as RepeatStep;
            if (rep != null)
            {
                Read(rep.From, scopes, info);
                Read(rep.StepBy, scopes, info);
                if (string.IsNullOrEmpty(rep.While)) Read(rep.Count, scopes, info);

                scopes.Add(new HashSet<string>(StringComparer.Ordinal) { rep.Var ?? "i" });
                if (!string.IsNullOrEmpty(rep.While)) Read(rep.While, scopes, info);
                foreach (Step c in rep.Body) Walk(c, scopes, info, outer, false);
                scopes.RemoveAt(scopes.Count - 1);
                return;
            }

            var ly = s as LayersStep;
            if (ly != null)
            {
                foreach (string e in StepOps.Expressions(ly)) Read(e, scopes, info);
                scopes.Add(new HashSet<string>(StringComparer.Ordinal) { ly.Var ?? "i", "LayerZ", "LayerH", "LayerCount", "isFirst", "isTop" });
                foreach (Step c in ly.Body) Walk(c, scopes, info, outer, false);
                scopes.RemoveAt(scopes.Count - 1);
                return;
            }

            var iff = s as IfStep;
            if (iff != null)
            {
                Read(iff.Cond, scopes, info);
                foreach (List<Step> branch in new[] { iff.Then, iff.Else })
                {
                    scopes.Add(new HashSet<string>(StringComparer.Ordinal));
                    foreach (Step c in branch) Walk(c, scopes, info, outer, false);
                    scopes.RemoveAt(scopes.Count - 1);
                }

                return;
            }

            var grp = s as GroupStep;
            if (grp != null)
            {
                Read(grp.OriginO, scopes, info);
                Read(grp.OriginE, scopes, info);
                scopes.Add(new HashSet<string>(StringComparer.Ordinal));
                foreach (Step c in grp.Body) Walk(c, scopes, info, outer, false);
                scopes.RemoveAt(scopes.Count - 1);
            }
        }

        private static bool Local(string name, List<HashSet<string>> scopes)
        {
            return scopes.Any(sc => sc.Contains(name));
        }

        // Выражения в кодах вида «level_{lvl}».
        private static void ReadCodes(List<string> codes, List<HashSet<string>> scopes, Info info)
        {
            foreach (string c in codes)
            {
                if (c == null || c.IndexOf('{') < 0) continue;
                try { foreach (string e in MseSa.Engine.CodeTemplate.Expressions(c)) Read(e, scopes, info); }
                catch (ExprException) { }
            }
        }

        private static void ReadName(string name, List<HashSet<string>> scopes, Info info)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!Local(name, scopes)) info.Reads.Add(name);
        }

        private static void Read(string expr, List<HashSet<string>> scopes, Info info)
        {
            if (string.IsNullOrWhiteSpace(expr)) return;

            List<string> names;
            try { names = Expression.Names(expr); }
            catch (ExprException) { return; }

            foreach (string n in names)
            {
                if (Local(n, scopes)) continue;

                // P1.o → точка P1; has.Top остаётся как есть (это цель Top).
                int dot = n.LastIndexOf('.');
                string baseName = dot > 0 && !n.StartsWith("has.", StringComparison.Ordinal) ? n.Substring(0, dot) : n;
                if (!Local(baseName, scopes)) info.Reads.Add(baseName);
            }
        }
    }
}

namespace MseSa.Editor
{
    /// <summary>Что осталось без дела после удаления узла: параметры и цели, на которые больше никто не ссылается.</summary>
    public static class ModelCleanup
    {
        /// <summary>Параметр Side нужен любой стене (сторона), его не предлагаем к удалению.</summary>
        private static readonly string[] Protected = { "Side" };

        public static void Unused(SectionModel m, out List<ParamDef> parameters, out List<TargetDef> targets)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            var outer = new HashSet<string>(m.Steps.OfType<LetStep>().Select(l => l.Name), StringComparer.Ordinal);

            // Выключенные шаги тоже считаются: их можно включить обратно, и тогда им понадобятся их параметры.
            foreach (Step s in m.Steps)
                foreach (string r in DefUse.AnalyzeAsEnabled(s, outer).Reads)
                    used.Add(r.StartsWith("has.", StringComparison.Ordinal) ? r.Substring(4) : r);

            foreach (AlongRule rule in m.Rules)
                foreach (string e in RuleExpressions(rule))
                {
                    if (string.IsNullOrWhiteSpace(e)) continue;
                    try
                    {
                        foreach (string n in MseSa.Expr.Expression.Names(e))
                        {
                            string b = n.StartsWith("has.", StringComparison.Ordinal) ? n.Substring(4) : n;
                            int dot = b.IndexOf('.');
                            used.Add(dot > 0 ? b.Substring(0, dot) : b);
                        }
                    }
                    catch (MseSa.Expr.ExprException) { }
                }

            foreach (AlongRule rule in m.Rules)
            {
                var lv = rule as LevelCrossingsRule; if (lv != null) used.Add(lv.Target ?? "");
                var br = rule as ProfileBreaksRule; if (br != null) used.Add(br.Target ?? "");
            }

            parameters = m.Params.Where(p => !used.Contains(p.Name) && Array.IndexOf(Protected, p.Name) < 0).ToList();
            targets = m.Targets.Where(t => !used.Contains(t.Name)).ToList();
        }

        private static IEnumerable<string> RuleExpressions(AlongRule r)
        {
            var lv = r as LevelCrossingsRule;
            if (lv != null) return new[] { lv.BaseHeight, lv.StepHeight, lv.Count, lv.Snap, lv.When };
            var pr = r as PeriodicRule;
            if (pr != null) return new[] { pr.Step, pr.Offset, pr.When };
            var tr = r as BoundaryTransitionRule;
            if (tr != null) return new[] { tr.Offset, tr.Height, tr.Slope, tr.LevelHeight, tr.Levels, tr.Probe, tr.When };
            return new[] { r.When };
        }
    }
}

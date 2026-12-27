using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Expr;
using MseSa.Model;

namespace MseSa.Validation
{
    public enum Severity { Error, Warning }

    /// <summary>Замечание к модели. <see cref="Path"/> — где именно: «шаги[2].цикл.тело[0]».</summary>
    public sealed class Issue
    {
        public Severity Severity;
        public string Path;
        public string Message;
        public Step Step;              // шаг с замечанием; null — замечание к модели, параметрам или правилам

        public override string ToString()
        {
            return (Severity == Severity.Error ? "ОШИБКА" : "предупреждение") + " " + Path + ": " + Message;
        }
    }

    /// <summary>Имена, которые подсборка сама кладёт в область видимости выражений.</summary>
    public static class ContextNames
    {
        public static readonly string[] All =
        {
            "station", "regionStart", "regionEnd", "distFromStart", "distToEnd",
            "hasStartStep", "hasEndStep", "isLayout", "flip", "originElevation"
        };
    }

    /// <summary>
    /// Проверка модели ДО генерации. В Civil 3D опечатка в выражении проявилась бы только ошибкой
    /// в журнале коридора на каком-нибудь одном пикете; здесь она находится сразу и с указанием места.
    /// Проверяется: имена и их уникальность, синтаксис каждого выражения, что каждое имя в
    /// выражении объявлено РАНЬШЕ по порядку шагов, ссылки на точки, цели в правилах.
    /// </summary>
    public static class ModelValidator
    {
        private static readonly string[] Reserved =
        {
            "true", "false", "pi", "nan", "has", "and", "or", "not", "if", "at"
        };

        public static List<Issue> Validate(SectionModel m)
        {
            var v = new Checker(m);
            v.Run();
            return v.Issues;
        }

        public static bool HasErrors(IEnumerable<Issue> issues)
        {
            return issues.Any(i => i.Severity == Severity.Error);
        }

        /// <summary>Идентификатор: латиница, цифры, подчёркивание, не с цифры. Идёт в код, .atc и выражения.</summary>
        public static bool IsIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (!(IsAsciiLetter(s[0]) || s[0] == '_')) return false;
            foreach (char c in s)
                if (!(IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '_')) return false;
            return true;
        }

        private static bool IsAsciiLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        }

        private sealed class Checker
        {
            private readonly SectionModel _m;
            public readonly List<Issue> Issues = new List<Issue>();

            // Области видимости имён: корень (параметры, цели, контекст) и вложенные.
            private readonly List<HashSet<string>> _scopes = new List<HashSet<string>>();
            private readonly List<HashSet<string>> _points = new List<HashSet<string>>();

            private Step _current;

            public Checker(SectionModel m) { _m = m; }

            private void Error(string path, string message)
            {
                Issues.Add(new Issue { Severity = Severity.Error, Path = path, Message = message, Step = _current });
            }

            private void Warn(string path, string message)
            {
                Issues.Add(new Issue { Severity = Severity.Warning, Path = path, Message = message, Step = _current });
            }

            public void Run()
            {
                if (!IsIdentifier(_m.Name))
                    Error("модель", "имя «" + _m.Name + "» должно состоять из латиницы, цифр и _ и не начинаться с цифры");

                var root = new HashSet<string>(StringComparer.Ordinal);
                _scopes.Add(root);
                _points.Add(new HashSet<string>(StringComparer.Ordinal));

                foreach (string c in ContextNames.All) root.Add(c);

                CheckParams(root);
                CheckTargets(root);

                if (_m.FindParam("Side") == null)
                    Warn("параметры", "нет параметра Side — сечение всегда будет справа от оси");

                if (_m.Steps.Count == 0) Warn("шаги", "в модели нет ни одного шага");

                bool[] anyShape = { false };
                CheckSteps(_m.Steps, "шаги", anyShape);
                _current = null;
                if (_m.Steps.Count > 0 && !anyShape[0])
                    Warn("шаги", "ни один шаг не создаёт фигуру: у сечения не будет материалов");

                CheckRules();
            }

            // ---------------- параметры и цели ----------------

            private void CheckParams(HashSet<string> root)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < _m.Params.Count; i++)
                {
                    ParamDef p = _m.Params[i];
                    string path = "параметры[" + i + "]" + (p.Name != null ? " «" + p.Name + "»" : "");

                    if (!IsIdentifier(p.Name))
                    {
                        Error(path, "имя должно состоять из латиницы, цифр и _ (русское название — в поле «display»)");
                        continue;
                    }

                    if (Reserved.Contains(p.Name, StringComparer.OrdinalIgnoreCase) || ContextNames.All.Contains(p.Name))
                        Error(path, "имя зарезервировано");
                    else if (!seen.Add(p.Name))
                        Error(path, "имя повторяется");

                    root.Add(p.Name);

                    if (p.Kind == ParamKind.Enum)
                    {
                        if (p.Items.Count == 0) Error(path, "у перечисления нет элементов");

                        var keys = new HashSet<string>(StringComparer.Ordinal);
                        var values = new HashSet<int>();
                        foreach (EnumItem e in p.Items)
                        {
                            if (!IsIdentifier(e.Key)) Error(path, "ключ элемента «" + e.Key + "» должен быть идентификатором");
                            else if (!keys.Add(e.Key)) Error(path, "ключ элемента «" + e.Key + "» повторяется");
                            if (!values.Add(e.Value)) Error(path, "значение " + e.Value + " у двух элементов");
                        }

                        if (p.Default is double && !values.Contains((int)(double)p.Default))
                            Warn(path, "значение по умолчанию не совпадает ни с одним элементом");
                    }

                    if (p.Min.HasValue && p.Max.HasValue && p.Min.Value > p.Max.Value)
                        Error(path, "минимум больше максимума");
                }
            }

            private void CheckTargets(HashSet<string> root)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < _m.Targets.Count; i++)
                {
                    TargetDef t = _m.Targets[i];
                    string path = "цели[" + i + "]" + (t.Name != null ? " «" + t.Name + "»" : "");

                    if (!IsIdentifier(t.Name))
                    {
                        Error(path, "имя должно состоять из латиницы, цифр и _");
                        continue;
                    }

                    if (_m.FindParam(t.Name) != null || ContextNames.All.Contains(t.Name) ||
                        Reserved.Contains(t.Name, StringComparer.OrdinalIgnoreCase))
                        Error(path, "имя совпадает с параметром или зарезервировано");
                    else if (!seen.Add(t.Name))
                        Error(path, "имя повторяется");

                    root.Add(t.Name);
                    root.Add("has." + t.Name);
                }
            }

            // ---------------- шаги ----------------

            private void Push()
            {
                _scopes.Add(new HashSet<string>(StringComparer.Ordinal));
                _points.Add(new HashSet<string>(StringComparer.Ordinal));
            }

            private void Pop()
            {
                _scopes.RemoveAt(_scopes.Count - 1);
                _points.RemoveAt(_points.Count - 1);
            }

            private bool VarKnown(string name)
            {
                foreach (HashSet<string> s in _scopes) if (s.Contains(name)) return true;
                return false;
            }

            private bool PointKnown(string name)
            {
                foreach (HashSet<string> s in _points) if (s.Contains(name)) return true;
                return false;
            }

            private void CheckExpr(string path, string expr)
            {
                if (string.IsNullOrWhiteSpace(expr)) { Error(path, "пустое выражение"); return; }

                string syntax = Expression.Validate(expr);
                if (syntax != null) { Error(path, syntax); return; }

                foreach (string name in Expression.Names(expr))
                {
                    if (VarKnown(name)) continue;

                    int dot = name.LastIndexOf('.');
                    if (dot > 0)
                    {
                        string owner = name.Substring(0, dot);
                        string member = name.Substring(dot + 1);
                        if (PointKnown(owner))
                        {
                            if (member == "o" || member == "e" || member == "offset" || member == "elevation") continue;
                            Error(path, "у точки «" + owner + "» нет поля «" + member + "» (есть o и e)");
                            continue;
                        }
                    }

                    Error(path, "имя «" + name + "» не объявлено выше по порядку шагов в «" + expr + "»");
                }
            }

            private void CheckCodes(string path, List<string> codes)
            {
                foreach (string c in codes)
                {
                    if (c == null || c.IndexOf('{') < 0) continue;
                    try
                    {
                        foreach (string e in MseSa.Engine.CodeTemplate.Expressions(c)) CheckExpr(path + " код «" + c + "»", e);
                    }
                    catch (ExprException ex)
                    {
                        Error(path, ex.Message);
                    }
                }
            }

            private void CheckPointRef(string path, string name)
            {
                if (string.IsNullOrEmpty(name)) Error(path, "не задана точка");
                else if (!PointKnown(name)) Error(path, "точка «" + name + "» не создана выше по порядку шагов");
            }

            private void CheckSteps(List<Step> steps, string path, bool[] anyShape)
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    Step s = steps[i];
                    if (s.Disabled) continue;
                    _current = s;
                    string p = path + "[" + i + "]";

                    var let = s as LetStep;
                    if (let != null)
                    {
                        p += " let «" + let.Name + "»";
                        if (!IsIdentifier(let.Name)) Error(p, "имя переменной должно быть идентификатором");
                        else if (Reserved.Contains(let.Name, StringComparer.OrdinalIgnoreCase))
                            Error(p, "имя зарезервировано");

                        CheckExpr(p, let.Value);                // значение считается ДО объявления
                        if (IsIdentifier(let.Name) && !VarKnown(let.Name)) _scopes[_scopes.Count - 1].Add(let.Name);
                        continue;
                    }

                    var pt = s as PointStep;
                    if (pt != null)
                    {
                        p += " point «" + pt.Name + "»";
                        if (!IsIdentifier(pt.Name)) Error(p, "имя точки должно быть идентификатором");
                        CheckExpr(p + ".offset", pt.Offset);
                        CheckExpr(p + ".elevation", pt.Elevation);
                        if (!string.IsNullOrEmpty(pt.From)) CheckPointRef(p + " от точки", pt.From);
                        CheckPointTarget(p, pt.OffsetTarget, true);
                        CheckPointTarget(p, pt.ElevationTarget, false);
                        CheckCodes(p, pt.Codes);

                        if (IsIdentifier(pt.Name))
                        {
                            if (_points[_points.Count - 1].Contains(pt.Name))
                                Warn(p, "точка с таким именем уже есть в этой области — старая будет перекрыта");
                            _points[_points.Count - 1].Add(pt.Name);
                        }

                        continue;
                    }

                    var lk = s as LinkStep;
                    if (lk != null)
                    {
                        CheckPointRef(p + " link.from", lk.From);
                        CheckPointRef(p + " link.to", lk.To);
                        CheckCodes(p, lk.Codes);
                        continue;
                    }

                    var path2 = s as PathStep;
                    if (path2 != null)
                    {
                        p += " path";
                        if (path2.Points.Count < 2) Error(p, "нужно не меньше двух точек");
                        foreach (string n in path2.Points) CheckPointRef(p, n);

                        if (path2.ShapeCodes.Count > 0)
                        {
                            if (!path2.Closed) Warn(p, "коды фигуры заданы, но цепочка не замкнута — фигуры не будет");
                            else anyShape[0] = true;
                        }

                        CheckCodes(p, path2.LinkCodes);
                        CheckCodes(p, path2.ShapeCodes);

                        foreach (EdgeCodes e in path2.Edges)
                        {
                            CheckCodes(p, e.Codes);
                            int edges = path2.Closed ? path2.Points.Count : path2.Points.Count - 1;
                            if (e.Index < 0 || e.Index >= edges) Error(p, "ребро " + e.Index + " не существует");
                        }

                        continue;
                    }

                    var rep = s as RepeatStep;
                    if (rep != null)
                    {
                        p += " repeat";
                        if (!IsIdentifier(rep.Var)) Error(p, "имя счётчика должно быть идентификатором");
                        if (rep.MaxIterations < 1) Error(p, "предел повторений должен быть не меньше 1");

                        CheckExpr(p + ".from", rep.From);
                        CheckExpr(p + ".stepBy", rep.StepBy);
                        if (string.IsNullOrEmpty(rep.While)) CheckExpr(p + ".count", rep.Count);

                        Push();
                        if (IsIdentifier(rep.Var)) _scopes[_scopes.Count - 1].Add(rep.Var);
                        if (!string.IsNullOrEmpty(rep.While)) CheckExpr(p + ".while", rep.While);
                        CheckSteps(rep.Body, p + ".тело", anyShape);
                        Pop();
                        continue;
                    }

                    var ly = s as LayersStep;
                    if (ly != null)
                    {
                        p += " layers «" + ly.Name + "»";
                        if (!IsIdentifier(ly.Var)) Error(p, "имя номера слоя должно быть идентификатором");

                        CheckExpr(p + ".total", ly.Total);
                        if (!string.IsNullOrWhiteSpace(ly.OriginO)) CheckExpr(p + ".originO", ly.OriginO);
                        if (!string.IsNullOrWhiteSpace(ly.OriginE)) CheckExpr(p + ".originE", ly.OriginE);

                        if (!string.IsNullOrWhiteSpace(ly.Shift)) CheckExpr(p + ".shift", ly.Shift);
                        if (!string.IsNullOrWhiteSpace(ly.MaxLayers)) CheckExpr(p + ".maxLayers", ly.MaxLayers);

                        Push();
                        foreach (string n in new[] { ly.Var, "LayerZ" })
                            if (IsIdentifier(n)) _scopes[_scopes.Count - 1].Add(n);
                        CheckExpr(p + ".height", ly.Height);
                        if (!string.IsNullOrWhiteSpace(ly.FirstHeight)) CheckExpr(p + ".firstHeight", ly.FirstHeight);
                        Pop();

                        Push();
                        foreach (string n in new[] { ly.Var, "LayerZ", "LayerH", "LayerCount", "isFirst", "isTop" })
                            if (IsIdentifier(n)) _scopes[_scopes.Count - 1].Add(n);
                        CheckSteps(ly.Body, p + ".слой", anyShape);
                        Pop();
                        continue;
                    }

                    var iff = s as IfStep;
                    if (iff != null)
                    {
                        p += " if";
                        CheckExpr(p + ".cond", iff.Cond);
                        Push(); CheckSteps(iff.Then, p + ".then", anyShape); Pop();
                        Push(); CheckSteps(iff.Else, p + ".else", anyShape); Pop();
                        continue;
                    }

                    var grp = s as GroupStep;
                    if (grp != null)
                    {
                        p += " group «" + grp.Name + "»";
                        if (!string.IsNullOrWhiteSpace(grp.OriginO)) CheckExpr(p + ".originO", grp.OriginO);
                        if (!string.IsNullOrWhiteSpace(grp.OriginE)) CheckExpr(p + ".originE", grp.OriginE);
                        Push(); CheckSteps(grp.Body, p, anyShape); Pop();
                        continue;
                    }
                }
            }

            private void CheckPointTarget(string path, string name, bool offset)
            {
                if (string.IsNullOrEmpty(name)) return;

                TargetDef t = _m.FindTarget(name);
                if (t == null) Error(path, "цель «" + name + "» не объявлена");
                else if (offset != (t.Kind == TargetKind.Offset))
                    Error(path, offset ? "цель «" + name + "» не является целью-смещением"
                                       : "цель «" + name + "» — смещение, а нужна отметка или поверхность");
            }

            // ---------------- правила вдоль коридора ----------------

            private void CheckRules()
            {
                for (int i = 0; i < _m.Rules.Count; i++)
                {
                    AlongRule r = _m.Rules[i];
                    string p = "правила[" + i + "] " + r.TypeName;

                    if (string.IsNullOrWhiteSpace(r.Description))
                        Error(p, "не задана метка: по ней свои сечения отличают от чужих");
                    if (r.HalfGap <= 0.0 || r.HalfGap > 0.1)
                        Error(p, "полузазор " + r.HalfGap + " вне допустимого диапазона (0; 0.1]");
                    if (!string.IsNullOrWhiteSpace(r.When)) CheckExpr(p + ".when", r.When);

                    var levels = r as LevelCrossingsRule;
                    if (levels != null)
                    {
                        CheckTargetRef(p, levels.Target);
                        CheckExpr(p + ".baseHeight", levels.BaseHeight);
                        Push();
                        _scopes[_scopes.Count - 1].Add("i");
                        CheckExpr(p + ".stepHeight", levels.StepHeight);
                        Pop();
                        CheckExpr(p + ".count", levels.Count);
                        if (!string.IsNullOrWhiteSpace(levels.Snap)) CheckExpr(p + ".snap", levels.Snap);
                    }

                    var breaks = r as ProfileBreaksRule;
                    if (breaks != null) CheckTargetRef(p, breaks.Target);

                    var periodic = r as PeriodicRule;
                    if (periodic != null)
                    {
                        CheckExpr(p + ".step", periodic.Step);
                        CheckExpr(p + ".offset", periodic.Offset);
                    }

                    var tr = r as BoundaryTransitionRule;
                    if (tr != null)
                    {
                        CheckExpr(p + ".offset", tr.Offset);
                        CheckExpr(p + ".height", tr.Height);
                        CheckExpr(p + ".slope", tr.Slope);
                        CheckExpr(p + ".levelHeight", tr.LevelHeight);
                        CheckExpr(p + ".levels", tr.Levels);
                        CheckExpr(p + ".probe", tr.Probe);
                    }
                }
            }

            private void CheckTargetRef(string path, string target)
            {
                TargetDef t = string.IsNullOrEmpty(target) ? null : _m.FindTarget(target);
                if (t == null) Error(path, "цель «" + target + "» не объявлена");
                else if (t.Kind != TargetKind.Elevation) Error(path, "цель «" + target + "» не является целью-отметкой (профилем)");
            }
        }
    }
}

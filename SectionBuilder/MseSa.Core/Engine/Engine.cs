using System;
using System.Collections.Generic;
using System.Globalization;
using MseSa.Expr;
using MseSa.Model;

namespace MseSa.Engine
{
    /// <summary>Коды с подстановкой: «level_{i + 1}», «{Марка}_лицевая».</summary>
    public static class CodeTemplate
    {
        /// <summary>Выражения внутри фигурных скобок, по порядку. Незакрытая скобка — ошибка.</summary>
        public static List<string> Expressions(string code)
        {
            var list = new List<string>();
            for (int at = code.IndexOf('{'); at >= 0; at = code.IndexOf('{', at + 1))
            {
                int end = code.IndexOf('}', at + 1);
                if (end < 0) throw new ExprException("скобка { не закрыта в коде «" + code + "»");
                list.Add(code.Substring(at + 1, end - at - 1));
                at = end;
            }

            return list;
        }

        public static string Expand(string code, Scope scope)
        {
            if (code == null || code.IndexOf('{') < 0) return code;

            string result = code;
            foreach (string e in Expressions(code))
                result = result.Replace("{" + e + "}", Expression.EvalString(e, scope));
            return result;
        }
    }

    /// <summary>Ошибка построения сечения. В тексте — шаг, на котором она случилась.</summary>
    public sealed class EngineException : Exception
    {
        public EngineException(string message) : base(message) { }
        public EngineException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Куда складывается построенная геометрия. В коридоре это точки, связи и фигуры Civil 3D,
    /// в редакторе — коллекция для рисования. Координаты ОТНОСИТЕЛЬНЫЕ — от точки присоединения
    /// подсборки, как у <c>Points.Add</c> в Civil 3D (штатный BasicLane строит от нуля), со стороной,
    /// уже учтённой движком (слева смещение отрицательное).
    /// </summary>
    public interface IGeometrySink
    {
        object AddPoint(double offset, double elevation, IList<string> codes);
        object AddLink(object from, object to, IList<string> codes);
        void AddShape(IList<object> links, IList<string> codes);
    }

    /// <summary>Точка в выражениях: <c>P1.o</c> и <c>P1.e</c> — локальные смещение и отметка.</summary>
    public sealed class PointValue : IMemberProvider
    {
        public object Handle;
        public double O;
        public double E;
        public double AbsO, AbsE;      // от точки присоединения: по ним опорная точка читается из другого слоя

        public bool TryGetMember(string member, out object value)
        {
            switch (member)
            {
                case "o": case "offset": value = O; return true;
                case "e": case "elevation": value = E; return true;
            }

            value = null;
            return false;
        }
    }

    /// <summary>Параметры запуска: в какую сторону от оси смотрит подсборка и где стоит её начало по высоте.</summary>
    public sealed class RunOptions
    {
        /// <summary>
        /// Отметка точки присоединения. На геометрию не влияет (она относительная), а нужна
        /// выражениям и правилам вдоль коридора: <c>originElevation</c>.
        /// </summary>
        public double OriginElevation;

        public double Flip = 1.0;               // 1 — справа, -1 — слева
        public int MaxSteps = 200000;           // предохранитель от бесконечных циклов

        /// <summary>Кто что построил: шаг и то, что вернул приёмник. По этому редактор подсвечивает выбранное.</summary>
        public Action<Step, object> Trace;
    }

    public static class SectionEngine
    {
        /// <summary>
        /// Область видимости для выполнения: параметры (по умолчанию из модели, поверх — заданные),
        /// цели (<c>Имя</c> и <c>has.Имя</c>), контекст коридора (<c>station</c>, <c>regionStart</c>…).
        /// </summary>
        public static Scope CreateScope(
            SectionModel model,
            IDictionary<string, object> paramValues,
            IDictionary<string, double> targetValues,
            IDictionary<string, object> context,
            RunOptions options)
        {
            var scope = new Scope();

            foreach (ParamDef p in model.Params)
            {
                object v = p.Default;
                object given;
                if (paramValues != null && paramValues.TryGetValue(p.Name, out given) && given != null) v = given;
                scope.Set(p.Name, v);
            }

            foreach (TargetDef t in model.Targets)
            {
                double value = double.NaN;
                double given;
                if (targetValues != null && targetValues.TryGetValue(t.Name, out given)) value = given;

                scope.Set(t.Name, value);
                scope.Set("has." + t.Name, !double.IsNaN(value));
            }

            // Контекст коридора: значения по умолчанию — «шаблон без коридора», как в предпросмотре
            // редактора. Подсборка в коридоре перекрывает их своими. Без умолчаний любая модель,
            // читающая distFromStart или hasStartStep, падала бы там, где коридора нет.
            scope.Set("isLayout", true);
            scope.Set("station", 0.0);
            scope.Set("regionStart", 0.0);
            scope.Set("regionEnd", 0.0);
            scope.Set("distFromStart", 0.0);
            scope.Set("distToEnd", 0.0);
            scope.Set("hasStartStep", false);
            scope.Set("hasEndStep", false);

            if (context != null)
                foreach (KeyValuePair<string, object> kv in context) scope.Set(kv.Key, kv.Value);

            if (options != null)
            {
                scope.Set("flip", options.Flip);
                scope.Set("originElevation", options.OriginElevation);
            }

            return scope;
        }

        /// <summary>Построить сечение: выполнить шаги модели по порядку.</summary>
        public static void Run(SectionModel model, Scope scope, IGeometrySink sink, RunOptions options)
        {
            if (model == null) throw new ArgumentNullException("model");
            if (scope == null) throw new ArgumentNullException("scope");
            if (sink == null) throw new ArgumentNullException("sink");

            var runner = new Runner(sink, options ?? new RunOptions());
            runner.RunSteps(model.Steps, new Scope(scope));
        }

        private sealed class Runner
        {
            private readonly IGeometrySink _sink;
            private readonly RunOptions _opt;
            private int _count;

            // Начало текущей детали (группы с началом) от точки присоединения: точки внутри детали
            // задаются и читаются относительно него, а в приёмник уходят с ним.
            private double _baseO, _baseE;

            public Runner(IGeometrySink sink, RunOptions opt) { _sink = sink; _opt = opt; }

            public void RunSteps(List<Step> steps, Scope scope)
            {
                foreach (Step s in steps)
                {
                    if (s.Disabled) continue;
                    if (++_count > _opt.MaxSteps)
                        throw new EngineException("Выполнено больше " + _opt.MaxSteps +
                                                  " шагов — похоже на бесконечный цикл.");

                    try
                    {
                        RunStep(s, scope);
                    }
                    catch (EngineException)
                    {
                        throw;   // место уже указано глубже
                    }
                    catch (ExprException ex)
                    {
                        throw new EngineException(Where(s) + ": " + ex.Message, ex);
                    }
                }
            }

            private static string Where(Step s)
            {
                string label = s.TypeName;
                string name = null;

                var p = s as PointStep; if (p != null) name = p.Name;
                var l = s as LetStep; if (l != null) name = l.Name;
                var g = s as GroupStep; if (g != null) name = g.Name;
                var ly = s as LayersStep; if (ly != null) name = ly.Name;
                var pa = s as PathStep; if (pa != null) name = pa.Name;
                var lk = s as LinkStep; if (lk != null) name = lk.Name;

                if (!string.IsNullOrEmpty(name)) label += " «" + name + "»";
                if (!string.IsNullOrEmpty(s.Comment)) label += " (" + s.Comment + ")";
                return "шаг " + label;
            }

            private void RunStep(Step step, Scope scope)
            {
                var let = step as LetStep;
                if (let != null)
                {
                    RequireName(step, let.Name);
                    scope.Assign(let.Name, Expression.Eval(let.Value, scope));
                    return;
                }

                var pt = step as PointStep;
                if (pt != null) { RunPoint(pt, scope); return; }

                var lk = step as LinkStep;
                if (lk != null) { RunLink(lk, scope); return; }

                var path = step as PathStep;
                if (path != null) { RunPath(path, scope); return; }

                var rep = step as RepeatStep;
                if (rep != null) { RunRepeat(rep, scope); return; }

                var layers = step as LayersStep;
                if (layers != null) { RunLayers(layers, scope); return; }

                var iff = step as IfStep;
                if (iff != null)
                {
                    bool yes = Expression.EvalBool(iff.Cond, scope);
                    RunSteps(yes ? iff.Then : iff.Else, new Scope(scope));
                    return;
                }

                var grp = step as GroupStep;
                if (grp != null) { RunGroup(grp, scope); return; }

                throw new EngineException("Неизвестный шаг " + step.GetType().Name);
            }

            private static void RequireName(Step step, string name)
            {
                if (string.IsNullOrEmpty(name))
                    throw new EngineException(Where(step) + ": не задано имя");
            }

            private void RunPoint(PointStep pt, Scope scope)
            {
                RequireName(pt, pt.Name);

                double o, e;
                Coordinates(pt, scope, out o, out e);

                if (double.IsNaN(o) || double.IsNaN(e) || double.IsInfinity(o) || double.IsInfinity(e))
                    throw new EngineException(Where(pt) + ": координаты не определены (" +
                                              o.ToString(CultureInfo.InvariantCulture) + "; " +
                                              e.ToString(CultureInfo.InvariantCulture) + ")");

                object handle = _sink.AddPoint(_opt.Flip * (_baseO + o), _baseE + e, Codes(pt, pt.Codes, scope));
                Emit(pt, handle);

                scope.Set(pt.Name, new PointValue { Handle = handle, O = o, E = e, AbsO = _baseO + o, AbsE = _baseE + e });
            }

            // Код с фигурными скобками — шаблон: «level_{i + 1}». Пустой после подстановки код отбрасывается.
            private IList<string> Codes(Step step, IList<string> codes, Scope scope)
            {
                bool template = false;
                foreach (string c in codes)
                    if (c != null && c.IndexOf('{') >= 0) template = true;
                if (!template) return codes;

                var result = new List<string>();
                foreach (string c in codes)
                {
                    string text;
                    try { text = CodeTemplate.Expand(c, scope); }
                    catch (ExprException ex) { throw new EngineException(Where(step) + ": " + ex.Message, ex); }
                    if (!string.IsNullOrEmpty(text)) result.Add(text);
                }

                return result;
            }

            private void Emit(Step step, object handle)
            {
                if (_opt.Trace != null) _opt.Trace(step, handle);
            }

            // Координаты точки в текущей системе: опорная точка, способ (как в SAC), поверх — цели.
            private void Coordinates(PointStep pt, Scope scope, out double o, out double e)
            {
                double fo = 0.0, fe = 0.0;
                if (!string.IsNullOrEmpty(pt.From))
                {
                    PointValue from = FindPoint(pt, pt.From, scope);
                    fo = from.AbsO - _baseO;
                    fe = from.AbsE - _baseE;
                }

                // Цели заданы от точки присоединения, а точка — в системе слоя или детали: вычитается начало.
                double to = TargetValue(pt, pt.OffsetTarget, scope) - _baseO;
                double te = TargetValue(pt, pt.ElevationTarget, scope) - _baseE;

                switch (pt.Mode)
                {
                    case PointMode.Slope:
                        o = double.IsNaN(to) ? fo + Expression.EvalDouble(pt.Offset, scope) : to;
                        e = double.IsNaN(te) ? fe + Expression.EvalDouble(pt.Elevation, scope) * Math.Abs(o - fo) : te;
                        return;

                    case PointMode.Grade:
                        e = double.IsNaN(te) ? fe + Expression.EvalDouble(pt.Elevation, scope) : te;
                        o = double.IsNaN(to) ? fo + Expression.EvalDouble(pt.Offset, scope) * Math.Abs(e - fe) : to;
                        return;

                    case PointMode.Angle:
                        double angle = Expression.EvalDouble(pt.Offset, scope) * Math.PI / 180.0;
                        double length = Expression.EvalDouble(pt.Elevation, scope);
                        o = double.IsNaN(to) ? fo + length * Math.Cos(angle) : to;
                        e = double.IsNaN(te) ? fe + length * Math.Sin(angle) : te;
                        return;

                    default:
                        o = double.IsNaN(to) ? fo + Expression.EvalDouble(pt.Offset, scope) : to;
                        e = double.IsNaN(te) ? fe + Expression.EvalDouble(pt.Elevation, scope) : te;
                        return;
                }
            }

            // NaN — цель не названа или не задана в коридоре: остаётся вычисленная по выражению координата.
            private double TargetValue(PointStep pt, string name, Scope scope)
            {
                if (string.IsNullOrEmpty(name)) return double.NaN;

                object v;
                if (scope.TryGet(name, out v) && v is double) return (double)v;
                throw new EngineException(Where(pt) + ": нет цели «" + name + "»");
            }

            private void RunLayers(LayersStep ly, Scope scope)
            {
                double total = Expression.EvalDouble(ly.Total, scope);

                double o = string.IsNullOrWhiteSpace(ly.OriginO) ? 0.0 : Expression.EvalDouble(ly.OriginO, scope);
                double e = string.IsNullOrWhiteSpace(ly.OriginE) ? 0.0 : Expression.EvalDouble(ly.OriginE, scope);
                double shift = string.IsNullOrWhiteSpace(ly.Shift) ? 0.0 : Expression.EvalDouble(ly.Shift, scope);

                if (double.IsNaN(o) || double.IsNaN(e) || double.IsNaN(shift) || double.IsNaN(total))
                    throw new EngineException(Where(ly) + ": начало, наклон или высота цикла не определены");
                const double eps = 1e-6;
                string var = string.IsNullOrEmpty(ly.Var) ? "i" : ly.Var;
                var thickness = new List<double>();
                for (double left = total; left > 0.001;)
                {
                    // Толщина считается для каждого слоя: в ней доступны номер слоя и его низ.
                    var probe = new Scope(scope);
                    probe.Set(var, (double)(thickness.Count + 1));
                    probe.Set("LayerZ", total - left);
                    string text = thickness.Count == 0 && !string.IsNullOrWhiteSpace(ly.FirstHeight) ? ly.FirstHeight : ly.Height;
                    double full = Expression.EvalDouble(text, probe);
                    if (!(full > 0.001))
                        throw new EngineException(Where(ly) + ": толщина слоя должна быть больше нуля");

                    if (left < full - eps)
                    {
                        if (ly.Remainder == LayerRemainder.Thin || (ly.Remainder == LayerRemainder.Merge && thickness.Count == 0))
                            thickness.Add(left);
                        else if (ly.Remainder == LayerRemainder.Merge)
                            thickness[thickness.Count - 1] += left;
                        break;
                    }

                    thickness.Add(full);
                    left -= full;
                    if (thickness.Count > 1000)
                        throw new EngineException(Where(ly) + ": больше 1000 слоёв — проверьте шаг и высоту");
                }

                if (!string.IsNullOrWhiteSpace(ly.MaxLayers))
                {
                    double max = Expression.EvalDouble(ly.MaxLayers, scope);
                    int limit = double.IsNaN(max) || max < 0 ? 0 : (int)Math.Floor(max + 1e-9);
                    if (thickness.Count > limit) thickness.RemoveRange(limit, thickness.Count - limit);
                }

                double savedO = _baseO, savedE = _baseE, z = 0.0;
                try
                {
                    for (int k = 0; k < thickness.Count; k++)
                    {
                        var inner = new Scope(scope);
                        inner.Set(var, (double)(k + 1));
                        inner.Set("LayerZ", z);
                        inner.Set("LayerH", thickness[k]);
                        inner.Set("LayerCount", (double)thickness.Count);
                        inner.Set("isFirst", k == 0);
                        inner.Set("isTop", k == thickness.Count - 1);

                        _baseO = savedO + o + shift * z;
                        _baseE = savedE + e + z;
                        RunSteps(ly.Body, inner);
                        z += thickness[k];
                    }
                }
                finally
                {
                    _baseO = savedO;
                    _baseE = savedE;
                }
            }

            /// <summary>
            /// Группа; с началом — деталь в своей системе координат. Начало считается в объемлющей области
            /// (в её координатах) и добавляется к текущему, после группы прежнее восстанавливается.
            /// </summary>
            private void RunGroup(GroupStep grp, Scope scope)
            {
                if (!grp.HasOrigin) { RunSteps(grp.Body, new Scope(scope)); return; }

                double o = string.IsNullOrWhiteSpace(grp.OriginO) ? 0.0 : Expression.EvalDouble(grp.OriginO, scope);
                double e = string.IsNullOrWhiteSpace(grp.OriginE) ? 0.0 : Expression.EvalDouble(grp.OriginE, scope);
                if (double.IsNaN(o) || double.IsNaN(e) || double.IsInfinity(o) || double.IsInfinity(e))
                    throw new EngineException(Where(grp) + ": начало детали не определено");

                double savedO = _baseO, savedE = _baseE;
                _baseO += o;
                _baseE += e;
                try
                {
                    RunSteps(grp.Body, new Scope(scope));
                }
                finally
                {
                    _baseO = savedO;
                    _baseE = savedE;
                }
            }

            private PointValue FindPoint(Step step, string name, Scope scope)
            {
                object v;
                if (name != null && scope.TryGet(name, out v))
                {
                    var p = v as PointValue;
                    if (p != null) return p;
                }

                throw new EngineException(Where(step) + ": нет точки «" + name + "»");
            }

            private void RunLink(LinkStep lk, Scope scope)
            {
                PointValue a = FindPoint(lk, lk.From, scope);
                PointValue b = FindPoint(lk, lk.To, scope);
                Emit(lk, _sink.AddLink(a.Handle, b.Handle, Codes(lk, lk.Codes, scope)));
            }

            private void RunPath(PathStep path, Scope scope)
            {
                if (path.Points.Count < 2)
                    throw new EngineException(Where(path) + ": нужно не меньше двух точек");

                var pts = new List<PointValue>();
                foreach (string n in path.Points) pts.Add(FindPoint(path, n, scope));

                var links = new List<object>();
                int edges = path.Closed ? pts.Count : pts.Count - 1;

                for (int k = 0; k < edges; k++)
                {
                    PointValue a = pts[k];
                    PointValue b = pts[(k + 1) % pts.Count];

                    IList<string> codes = path.LinkCodes;
                    foreach (EdgeCodes ec in path.Edges)
                        if (ec.Index == k) { codes = ec.Codes; break; }

                    object link = _sink.AddLink(a.Handle, b.Handle, Codes(path, codes, scope));
                    Emit(path, link);
                    links.Add(link);
                }

                if (path.Closed && path.ShapeCodes.Count > 0)
                    _sink.AddShape(links, Codes(path, path.ShapeCodes, scope));
            }

            private void RunRepeat(RepeatStep rep, Scope scope)
            {
                string loopVar = string.IsNullOrEmpty(rep.Var) ? "i" : rep.Var;
                double start = Expression.EvalDouble(rep.From, scope);
                double by = Expression.EvalDouble(rep.StepBy, scope);

                if (string.IsNullOrEmpty(rep.While))
                {
                    double countValue = Expression.EvalDouble(rep.Count, scope);
                    if (double.IsNaN(countValue) || countValue > rep.MaxIterations)
                        throw new EngineException(Where(rep) + ": число повторений " +
                                                  countValue.ToString(CultureInfo.InvariantCulture) +
                                                  " недопустимо (предел " + rep.MaxIterations + ")");

                    int count = (int)Math.Floor(countValue + 1e-9);
                    for (int k = 0; k < count; k++)
                    {
                        var inner = new Scope(scope);
                        inner.Set(loopVar, start + k * by);
                        RunSteps(rep.Body, inner);
                    }

                    return;
                }

                double i = start;
                for (int k = 0; ; k++)
                {
                    if (k >= rep.MaxIterations)
                        throw new EngineException(Where(rep) + ": цикл не завершился за " +
                                                  rep.MaxIterations + " повторений");

                    var inner = new Scope(scope);
                    inner.Set(loopVar, i);
                    if (!Expression.EvalBool(rep.While, inner)) break;

                    RunSteps(rep.Body, inner);
                    i += by;
                }
            }
        }
    }

    // ======================================================================
    //  ПРИЁМНИК ДЛЯ ПРЕДПРОСМОТРА
    // ======================================================================

    /// <summary>Точка, собранная для рисования.</summary>
    public sealed class CollectedPoint
    {
        public int Index;
        public double Offset;
        public double Elevation;
        public List<string> Codes = new List<string>();
    }

    public sealed class CollectedLink
    {
        public int Index;
        public CollectedPoint From;
        public CollectedPoint To;
        public List<string> Codes = new List<string>();
    }

    public sealed class CollectedShape
    {
        public List<CollectedLink> Links = new List<CollectedLink>();
        public List<string> Codes = new List<string>();

        /// <summary>Вершины контура по порядку связей.</summary>
        public List<CollectedPoint> Vertices()
        {
            var v = new List<CollectedPoint>();
            foreach (CollectedLink l in Links)
            {
                if (v.Count == 0) v.Add(l.From);
                v.Add(l.To);
            }

            if (v.Count > 1 && ReferenceEquals(v[0], v[v.Count - 1])) v.RemoveAt(v.Count - 1);
            return v;
        }
    }

    /// <summary>Складывает геометрию в списки: из них редактор рисует сечение, а тесты её проверяют.</summary>
    public sealed class GeometryCollector : IGeometrySink
    {
        public readonly List<CollectedPoint> Points = new List<CollectedPoint>();
        public readonly List<CollectedLink> Links = new List<CollectedLink>();
        public readonly List<CollectedShape> Shapes = new List<CollectedShape>();

        public object AddPoint(double offset, double elevation, IList<string> codes)
        {
            var p = new CollectedPoint { Index = Points.Count, Offset = offset, Elevation = elevation };
            if (codes != null) p.Codes.AddRange(codes);
            Points.Add(p);
            return p;
        }

        public object AddLink(object from, object to, IList<string> codes)
        {
            var l = new CollectedLink
            {
                Index = Links.Count,
                From = (CollectedPoint)from,
                To = (CollectedPoint)to
            };

            if (codes != null) l.Codes.AddRange(codes);
            Links.Add(l);
            return l;
        }

        public void AddShape(IList<object> links, IList<string> codes)
        {
            var s = new CollectedShape();
            foreach (object l in links) s.Links.Add((CollectedLink)l);
            if (codes != null) s.Codes.AddRange(codes);
            Shapes.Add(s);
        }
    }
}

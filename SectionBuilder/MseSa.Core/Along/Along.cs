using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Expr;
using MseSa.Model;

namespace MseSa.Along
{
    /// <summary>Прямолинейный участок профиля (тангенс).</summary>
    public sealed class ProfileSegment
    {
        public double StartStation;
        public double EndStation;
        public double StartElevation;
        public double EndElevation;

        public ProfileSegment(double s0, double e0, double s1, double e1)
        {
            StartStation = s0; StartElevation = e0; EndStation = s1; EndElevation = e1;
        }
    }

    /// <summary>
    /// Профиль для правил. В Civil 3D это обёртка над Profile (отметка в пикете и тангенсы);
    /// в тестах и предпросмотре — набор отрезков.
    /// </summary>
    public interface IProfileSource
    {
        double ElevationAt(double station);
        IList<ProfileSegment> Tangents();
    }

    /// <summary>Профиль из ломаной: для тестов и предпросмотра. Вертикальный скачок — два близких пикета.</summary>
    public sealed class PolylineProfile : IProfileSource
    {
        private readonly List<ProfileSegment> _segments = new List<ProfileSegment>();

        public PolylineProfile(params double[] stationElevationPairs)
        {
            if (stationElevationPairs.Length < 4 || stationElevationPairs.Length % 2 != 0)
                throw new ArgumentException("нужны пары пикет/отметка, не меньше двух точек");

            for (int i = 0; i + 3 < stationElevationPairs.Length; i += 2)
                _segments.Add(new ProfileSegment(
                    stationElevationPairs[i], stationElevationPairs[i + 1],
                    stationElevationPairs[i + 2], stationElevationPairs[i + 3]));
        }

        public IList<ProfileSegment> Tangents() { return _segments; }

        public double ElevationAt(double station)
        {
            foreach (ProfileSegment s in _segments)
            {
                if (station < s.StartStation - 1e-12 || station > s.EndStation + 1e-12) continue;

                double len = s.EndStation - s.StartStation;
                if (len <= 0.0) return s.StartElevation;
                return s.StartElevation + (s.EndElevation - s.StartElevation) * (station - s.StartStation) / len;
            }

            // Вне профиля — ближайший конец.
            ProfileSegment first = _segments[0];
            ProfileSegment last = _segments[_segments.Count - 1];
            return station < first.StartStation ? first.StartElevation : last.EndElevation;
        }
    }

    /// <summary>Контекст расчёта: область коридора, профили и значения переменных для выражений.</summary>
    public sealed class AlongContext
    {
        public double RegionStart;
        public double RegionEnd;
        public double OriginElevation;
        public Scope Scope = new Scope();

        /// <summary>Профиль базовой линии — по нему видны скачки на границах области.</summary>
        public IProfileSource BaselineProfile;

        /// <summary>Профиль цели по имени. null — цель не задана, правило пропускается.</summary>
        public Func<string, IProfileSource> TargetProfile;
    }

    /// <summary>Запрос на дополнительное сечение. Метку (Description) подсборка дополняет именем базовой линии.</summary>
    public sealed class StationRequest
    {
        public double Station;
        public string Description;
    }

    /// <summary>
    /// Вычисление пикетов дополнительных сечений по правилам модели. Ничего не пишет в коридор:
    /// запись, удаление устаревших и защита от повторной записи — дело подсборки
    /// (<see cref="SameStations"/> помогает с последним). Правила взяты из подсборок TW1 и MB1:
    /// уровни слоёв, шаг выпусков, изломы профиля, переход подушки у скачка.
    /// </summary>
    public static class AlongRules
    {
        public static List<StationRequest> Compute(SectionModel model, AlongContext ctx)
        {
            var all = new List<StationRequest>();
            foreach (AlongRule rule in model.Rules)
            {
                foreach (double st in ComputeRule(rule, ctx))
                    all.Add(new StationRequest { Station = st, Description = rule.Description });
            }

            return all.OrderBy(r => r.Station).ToList();
        }

        public static List<double> ComputeRule(AlongRule rule, AlongContext ctx)
        {
            if (!string.IsNullOrWhiteSpace(rule.When) && !Expression.EvalBool(rule.When, ctx.Scope))
                return new List<double>();

            var levels = rule as LevelCrossingsRule;
            if (levels != null) return Levels(levels, ctx);

            var periodic = rule as PeriodicRule;
            if (periodic != null) return Periodic(periodic, ctx);

            var breaks = rule as ProfileBreaksRule;
            if (breaks != null) return Breaks(breaks, ctx);

            var transition = rule as BoundaryTransitionRule;
            if (transition != null) return Transition(transition, ctx);

            throw new InvalidOperationException("Неизвестное правило " + rule.GetType().Name);
        }

        /// <summary>
        /// Есть ли скачок профиля на границах области: отметка перед началом ниже отметки на нём,
        /// после конца ниже отметки на нём. Те же флаги нужны подсборке в сечении (hasStartStep, hasEndStep).
        /// </summary>
        public static void DetectSteps(IProfileSource profile, double regionStart, double regionEnd,
                                       double probe, out bool startStep, out bool endStep)
        {
            startStep = false;
            endStep = false;
            if (profile == null) return;

            startStep = profile.ElevationAt(regionStart - probe) < profile.ElevationAt(regionStart);
            endStep = profile.ElevationAt(regionEnd + probe) < profile.ElevationAt(regionEnd);
        }

        /// <summary>Совпадают ли наборы пикетов с точностью допуска (защита от эха при записи в коридор).</summary>
        public static bool SameStations(IList<double> a, IList<double> b, double tolerance)
        {
            if (a.Count != b.Count) return false;

            var x = a.OrderBy(v => v).ToList();
            var y = b.OrderBy(v => v).ToList();
            for (int i = 0; i < x.Count; i++)
                if (Math.Abs(x[i] - y[i]) > tolerance) return false;
            return true;
        }

        // ------------------------------------------------------------------
        //  УРОВНИ: профиль пересекает высоты слоёв (createSoilAddStations)
        // ------------------------------------------------------------------
        private static List<double> Levels(LevelCrossingsRule r, AlongContext ctx)
        {
            var result = new List<double>();
            IProfileSource profile = ctx.TargetProfile == null ? null : ctx.TargetProfile(r.Target);
            if (profile == null) return result;

            double baseH = Expression.EvalDouble(r.BaseHeight, ctx.Scope);

            int count = (int)Math.Floor(Expression.EvalDouble(r.Count, ctx.Scope) + 1e-9);

            var heights = new List<double>();
            double snap = string.IsNullOrWhiteSpace(r.Snap) ? 0.0 : Expression.EvalDouble(r.Snap, ctx.Scope);

            // Шаг между уровнями может зависеть от номера i (двойное армирование).
            double level = baseH;
            for (int i = 0; i < count; i++)
            {
                if (i > 0)
                {
                    var probe = new Scope(ctx.Scope);
                    probe.Set("i", (double)i);
                    level += Expression.EvalDouble(r.StepHeight, probe);
                }

                heights.Add(level);
            }

            foreach (ProfileSegment seg in profile.Tangents())
            {
                if (Math.Abs(seg.StartElevation - seg.EndElevation) < 1e-12) continue;
                if (seg.EndStation <= ctx.RegionStart || seg.StartStation >= ctx.RegionEnd) continue;

                double segLen = seg.EndStation - seg.StartStation;
                if (segLen <= 0.0) continue;

                double slope = (seg.EndElevation - seg.StartElevation) / segLen;
                double from = Math.Max(seg.StartStation, ctx.RegionStart);
                double to = Math.Min(seg.EndStation, ctx.RegionEnd);

                double hFrom = seg.StartElevation + slope * (from - seg.StartStation) - ctx.OriginElevation;
                double hTo = seg.StartElevation + slope * (to - seg.StartStation) - ctx.OriginElevation;
                double hMin = Math.Min(hFrom, hTo);
                double hMax = Math.Max(hFrom, hTo);

                foreach (double h in heights)
                {
                    // Строго внутри диапазона высот отрезка.
                    if (h <= hMin || h >= hMax) continue;

                    double exact = seg.StartStation + (h + ctx.OriginElevation - seg.StartElevation) / slope;
                    if (exact <= from || exact >= to) continue;

                    if (snap > 1e-6)
                        exact = ctx.RegionStart + Math.Round((exact - ctx.RegionStart) / snap) * snap;
                    if (exact <= ctx.RegionStart || exact >= ctx.RegionEnd) continue;

                    AddPair(result, exact, r.HalfGap, ctx);
                }
            }

            result.Sort();
            return result;
        }

        // ------------------------------------------------------------------
        //  ШАГ ВДОЛЬ ОСИ: выпуски дренажа (createPipeAddStations)
        // ------------------------------------------------------------------
        private static List<double> Periodic(PeriodicRule r, AlongContext ctx)
        {
            var result = new List<double>();
            double step = Expression.EvalDouble(r.Step, ctx.Scope);
            double offset = Expression.EvalDouble(r.Offset, ctx.Scope);
            if (step <= 1e-6) return result;   // нулевой шаг — бесконечный набор

            double st = ctx.RegionStart + offset + step;
            int guard = 0;
            while (st < ctx.RegionEnd - 1e-6 && guard++ < 100000)
            {
                result.Add(Math.Round(st, 4));
                st += step;
            }

            return result;
        }

        // ------------------------------------------------------------------
        //  ИЗЛОМЫ ПРОФИЛЯ (createAddStationsForProfile)
        // ------------------------------------------------------------------
        private static List<double> Breaks(ProfileBreaksRule r, AlongContext ctx)
        {
            var result = new List<double>();
            IProfileSource profile = ctx.TargetProfile == null ? null : ctx.TargetProfile(r.Target);
            if (profile == null) return result;

            foreach (ProfileSegment seg in profile.Tangents())
            {
                // Только наклонные: у горизонтальных излома нет.
                if (Math.Abs(seg.StartElevation - seg.EndElevation) < 1e-12) continue;

                foreach (double st in new[] { seg.StartStation, seg.EndStation })
                {
                    if (st > ctx.RegionStart + 0.001 && st < ctx.RegionEnd - 0.001)
                    {
                        AddValue(result, Math.Round(st - r.HalfGap, 4));
                        AddValue(result, Math.Round(st + r.HalfGap, 4));
                    }
                }
            }

            result.Sort();
            return result;
        }

        // ------------------------------------------------------------------
        //  ПЕРЕХОД У СКАЧКА ПРОФИЛЯ (SubBaseElement.AddStations)
        // ------------------------------------------------------------------
        private static List<double> Transition(BoundaryTransitionRule r, AlongContext ctx)
        {
            var result = new List<double>();

            double offset = Expression.EvalDouble(r.Offset, ctx.Scope);
            double height = Expression.EvalDouble(r.Height, ctx.Scope);
            double slope = Expression.EvalDouble(r.Slope, ctx.Scope);
            double levelH = Expression.EvalDouble(r.LevelHeight, ctx.Scope);
            int levels = (int)Math.Floor(Expression.EvalDouble(r.Levels, ctx.Scope) + 1e-9);
            double eps = Expression.EvalDouble(r.Probe, ctx.Scope);

            if (slope <= 1e-9) return result;

            bool startStep, endStep;
            DetectSteps(ctx.BaselineProfile, ctx.RegionStart, ctx.RegionEnd, eps, out startStep, out endStep);

            if (startStep)
            {
                double lower = ctx.RegionStart + offset;
                double upper = lower + height / slope - eps;

                AddValue(result, lower);
                for (int i = 1; i < levels; i++) AddValue(result, lower + i * levelH / slope - eps);
                AddValue(result, upper);
                AddValue(result, lower + eps);
                AddValue(result, upper - eps);
            }

            if (endStep)
            {
                double lower = ctx.RegionEnd - offset;
                double upper = lower - height / slope + eps;

                AddValue(result, lower);
                for (int i = 1; i < levels; i++) AddValue(result, lower - i * levelH / slope + eps);
                AddValue(result, upper);
                AddValue(result, lower - eps);
                AddValue(result, upper + eps);
            }

            // Сечения за пределами области в коридор не добавляются.
            result.RemoveAll(s => s <= ctx.RegionStart || s >= ctx.RegionEnd);
            result.Sort();
            return result;
        }

        // ------------------------------------------------------------------

        private static void AddPair(List<double> list, double station, double half, AlongContext ctx)
        {
            double before = Math.Round(station - half, 4);
            double after = Math.Round(station + half, 4);

            if (before > ctx.RegionStart) AddValue(list, before);
            if (after < ctx.RegionEnd) AddValue(list, after);
        }

        private static void AddValue(List<double> list, double value)
        {
            double v = Math.Round(value, 4);
            foreach (double x in list)
                if (Math.Abs(x - v) < 1e-9) return;
            list.Add(v);
        }
    }
}

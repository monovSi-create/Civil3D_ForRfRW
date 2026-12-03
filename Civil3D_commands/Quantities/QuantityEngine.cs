using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;

namespace Civil3D_commands.Quantities
{
    /// <summary>Вид материала — от него зависят единица и способ подсчёта.</summary>
    public enum QtyKind
    {
        /// <summary>Плоский: связь (link) с кодом quantity, м².</summary>
        Area = 0,
        /// <summary>Объёмный: форма (shape) с кодом quantity, м³.</summary>
        Volume = 1,
        /// <summary>Линейный: точка с кодом quantity, протянутая вдоль коридора, м.</summary>
        Length = 2
    }

    /// <summary>Материал в таблице: имя (код элемента) и вид.</summary>
    public sealed class QtyMaterial
    {
        public string Name;
        public QtyKind Kind;

        /// <summary>Ключ: один и тот же код может быть и связью, и формой — это разные столбцы.</summary>
        public string Key => ((int)Kind).ToString() + "|" + Name;

        public string Unit
        {
            get
            {
                switch (Kind)
                {
                    case QtyKind.Area: return MseLoc.T("m²");
                    case QtyKind.Volume: return MseLoc.T("m³");
                    default: return MseLoc.T("m");
                }
            }
        }
    }

    /// <summary>Количества одной области коридора — «сырые», без коэффициентов перекрытия.</summary>
    public sealed class RegionQuantities
    {
        public int BaselineIndex;
        public Guid RegionGuid;
        public string RegionName;
        public double Start;
        public double End;

        /// <summary>Ключ материала → уровень (0 — уровень не указан) → количество.</summary>
        public readonly Dictionary<string, Dictionary<int, double>> Raw =
            new Dictionary<string, Dictionary<int, double>>();

        public readonly Dictionary<string, QtyMaterial> Materials = new Dictionary<string, QtyMaterial>();

        public int Sections;
        public int Pairs;
        /// <summary>Область на трассе, к которой группа линий выборки не относится, — не считалась.</summary>
        public bool OtherAlignment;
        /// <summary>Линий выборки в пределах области, на пикете которых у коридора нет сечения.</summary>
        public int MissingStations;
        /// <summary>Пар сечений, где у плоского материала не нашлось точки quantityLength своего уровня.</summary>
        public int GuideMissing;
        /// <summary>Форм, из звеньев которых не собрался замкнутый контур.</summary>
        public int ShapeFailures;

        public IEnumerable<int> Levels =>
            Raw.Values.SelectMany(d => d.Keys).Distinct().OrderBy(l => l == 0 ? int.MaxValue : l);

        internal void Add(QtyMaterial m, int level, double value)
        {
            if (!Materials.ContainsKey(m.Key)) Materials[m.Key] = m;

            Dictionary<int, double> byLevel;
            if (!Raw.TryGetValue(m.Key, out byLevel)) Raw[m.Key] = byLevel = new Dictionary<int, double>();

            double old;
            byLevel.TryGetValue(level, out old);
            byLevel[level] = old + value;
        }
    }

    /// <summary>Количества коридора целиком: по областям всех базовых линий.</summary>
    public sealed class CorridorQuantities
    {
        public Handle CorridorHandle;
        public string CorridorName;
        /// <summary>Группа линий выборки; null — сечения коридора.</summary>
        public QtySource Source;
        public readonly List<RegionQuantities> Regions = new List<RegionQuantities>();

        /// <summary>Откуда сечения — для заголовков и отчёта.</summary>
        public string SourceLabel => Source == null
            ? MseLoc.T("corridor sections")
            : Source.ByStations
                ? MseLoc.F("sample lines \"{0}\", length by alignment stations", Source.Name)
                : MseLoc.F("sample lines \"{0}\"", Source.Name);

        public IEnumerable<QtyMaterial> Materials =>
            Regions.SelectMany(r => r.Materials.Values)
                   .GroupBy(m => m.Key).Select(g => g.First())
                   .OrderBy(m => m.Kind).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase);

        public bool IsEmpty => !Regions.Any(r => r.Raw.Count > 0);
    }

    /// <summary>
    /// Подсчёт материалов по объектам коридора.
    ///
    /// Соглашение о кодах (задаются в подсборке):
    ///   <c>quantity</c>       — элемент считается; материал — его код, не служебный;
    ///   <c>quantityLength</c> — точка, линия которой вдоль коридора служит продольной длиной
    ///                           плоского материала того же уровня;
    ///   <c>level_N</c>        — уровень (ярус) элемента, начиная с 1.
    /// Связь с quantity — плоский материал (м²), форма — объёмный (м³), точка — линейный (м).
    ///
    /// Сечения области берутся по порядку пикетов; сечение ближе 1 см к предыдущему учтённому
    /// пропускается (такие дубли стоят на границах областей). Для каждой пары соседних сечений:
    ///   плоский  — среднее длин связи в двух сечениях × расстояние между точками quantityLength
    ///              того же уровня (3D); нет такой точки — разница пикетов;
    ///   объёмный — среднее площадей формы × разница пикетов;
    ///   линейный — 3D-расстояние между точками.
    /// Материал учитывается в паре, только если он есть в обоих сечениях — то есть
    /// суммируется по непрерывному слою.
    /// </summary>
    public static class QuantityEngine
    {
        public const string CodeQuantity = "quantity";
        public const string CodeQuantityLength = "quantityLength";
        private static readonly Regex LevelCode = new Regex(@"^level_(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Минимальное расстояние между учитываемыми сечениями, м.</summary>
        public const double MinSectionGap = 0.01;

        private sealed class Item
        {
            public string Material;
            public int Level;
            public double Value;     // длина связи / площадь формы
            public Point3d Xyz;      // точка в чертеже
            public double Offset;    // смещение от базовой линии — для сопоставления точек
            public List<double> Ends = new List<double>(); // смещения концов связи — для выбора точки длины
        }

        private sealed class Sample
        {
            public double Station;
            public readonly List<Item> Links = new List<Item>();
            public readonly List<Item> Shapes = new List<Item>();
            public readonly List<Item> Points = new List<Item>();
            public readonly List<Item> Guides = new List<Item>();
        }

        // ------------------------------------------------------------------
        //  КОДЫ
        // ------------------------------------------------------------------

        /// <summary>Разобрать коды элемента. Материал — первый код, не являющийся служебным.</summary>
        public static void ParseCodes(IEnumerable<string> codes, out bool quantity, out bool quantityLength,
                                      out int level, out string material)
        {
            quantity = false;
            quantityLength = false;
            level = 0;
            material = null;

            if (codes == null) return;

            foreach (string raw in codes)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string c = raw.Trim();

                if (string.Equals(c, CodeQuantity, StringComparison.OrdinalIgnoreCase)) { quantity = true; continue; }
                if (string.Equals(c, CodeQuantityLength, StringComparison.OrdinalIgnoreCase)) { quantityLength = true; continue; }

                Match m = LevelCode.Match(c);
                if (m.Success)
                {
                    int n;
                    if (int.TryParse(m.Groups[1].Value, out n)) level = n;
                    continue;
                }

                if (material == null) material = c;
            }
        }

        private static List<string> CodesOf(IEnumerable<string> codes)
        {
            var list = new List<string>();
            if (codes != null) foreach (string c in codes) list.Add(c);
            return list;
        }

        // ------------------------------------------------------------------
        //  ПОДСЧЁТ
        // ------------------------------------------------------------------

        /// <param name="source">Группа линий выборки; null — все сечения коридора.</param>
        public static CorridorQuantities Compute(Transaction tr, Corridor corridor, QtySource source)
        {
            var result = new CorridorQuantities
            {
                CorridorHandle = corridor.Handle,
                CorridorName = corridor.Name,
                Source = source
            };

            int baselineIndex = 0;
            foreach (Baseline baseline in corridor.Baselines)
            {
                bool onAlignment = source == null || baseline.AlignmentId == source.AlignmentId;

                foreach (BaselineRegion region in baseline.BaselineRegions)
                {
                    var rq = new RegionQuantities
                    {
                        BaselineIndex = baselineIndex,
                        RegionGuid = region.RegionGUID,
                        RegionName = region.Name,
                        Start = region.StartStation,
                        End = region.EndStation
                    };

                    if (!onAlignment)
                    {
                        rq.OtherAlignment = true;
                        result.Regions.Add(rq);
                        continue;
                    }

                    List<Sample> samples = ReadSamples(region, rq);
                    if (source != null) samples = KeepSampleLineStations(samples, source, rq);
                    rq.Sections = samples.Count;

                    Sample prev = null;
                    foreach (Sample s in samples.OrderBy(x => x.Station))
                    {
                        if (prev == null) { prev = s; continue; }
                        if (s.Station - prev.Station <= MinSectionGap) continue;

                        Accumulate(prev, s, rq, source != null && source.ByStations);
                        rq.Pairs++;
                        prev = s;
                    }

                    result.Regions.Add(rq);
                }
                baselineIndex++;
            }

            return result;
        }

        private static List<Sample> ReadSamples(BaselineRegion region, RegionQuantities rq)
        {
            var samples = new List<Sample>();

            foreach (AppliedAssembly aa in region.AppliedAssemblies)
            {
                // Своего пикета у AppliedAssembly в API нет — берётся из любой точки
                // сечения (X в StationOffsetElevationToBaseline). Сечение без точек пропускается.
                var s = new Sample { Station = double.NaN };

                foreach (AppliedSubassembly sub in aa.GetAppliedSubassemblies())
                {
                    if (double.IsNaN(s.Station))
                        foreach (CalculatedPoint p in sub.Points)
                        {
                            s.Station = p.StationOffsetElevationToBaseline.X;
                            break;
                        }

                    foreach (CalculatedLink link in sub.Links)
                    {
                        bool q, ql; int level; string mat;
                        ParseCodes(CodesOf(link.CorridorCodes), out q, out ql, out level, out mat);
                        if (!q) continue;

                        var li = new Item { Material = mat ?? MseLoc.T("(unnamed)"), Level = level, Value = LinkLength(link) };
                        foreach (CalculatedPoint lp in link.CalculatedPoints) li.Ends.Add(lp.StationOffsetElevationToBaseline.Y);
                        s.Links.Add(li);
                    }

                    foreach (CalculatedShape shape in sub.Shapes)
                    {
                        bool q, ql; int level; string mat;
                        ParseCodes(CodesOf(shape.CorridorCodes), out q, out ql, out level, out mat);
                        if (!q) continue;

                        double area;
                        if (!TryShapeArea(shape, out area)) { rq.ShapeFailures++; continue; }
                        s.Shapes.Add(new Item { Material = mat ?? MseLoc.T("(unnamed)"), Level = level, Value = area });
                    }

                    foreach (CalculatedPoint pt in sub.Points)
                    {
                        bool q, ql; int level; string mat;
                        ParseCodes(CodesOf(pt.CorridorCodes), out q, out ql, out level, out mat);
                        if (!q && !ql) continue;

                        var item = new Item
                        {
                            Material = mat ?? MseLoc.T("(unnamed)"),
                            Level = level,
                            Xyz = pt.XYZ,
                            Offset = pt.StationOffsetElevationToBaseline.Y
                        };
                        if (ql) s.Guides.Add(item);
                        if (q) s.Points.Add(item);
                    }
                }

                if (!double.IsNaN(s.Station)) samples.Add(s);
            }

            return samples;
        }

        /// <summary>
        /// Оставить сечения на пикетах линий выборки и крайние сечения области.
        /// Сечения ищутся среди сечений самой области (а не по пикету у базовой линии):
        /// на границе двух областей стоят два сечения на одном пикете, и брать надо своё.
        /// </summary>
        private static List<Sample> KeepSampleLineStations(List<Sample> samples, QtySource src, RegionQuantities rq)
        {
            if (samples.Count == 0) return samples;
            var sorted = samples.OrderBy(s => s.Station).ToList();
            Sample first = sorted[0], last = sorted[sorted.Count - 1];
            double tol = QuantitySource.StationTolerance;

            var kept = new List<Sample>();
            foreach (Sample s in sorted)
            {
                if (s == first || s == last || src.Stations.Any(st => Math.Abs(st - s.Station) <= tol))
                    kept.Add(s);
            }

            foreach (double st in src.Stations)
            {
                if (st < rq.Start - tol || st > rq.End + tol) continue;
                if (!sorted.Any(s => Math.Abs(s.Station - st) <= tol)) rq.MissingStations++;
            }
            return kept;
        }

        /// <summary>Длина связи в плоскости сечения (смещение, отметка).</summary>
        private static double LinkLength(CalculatedLink link)
        {
            double len = 0.0;
            Point2d? prev = null;
            foreach (CalculatedPoint p in link.CalculatedPoints)
            {
                Point3d soe = p.StationOffsetElevationToBaseline;
                var cur = new Point2d(soe.Y, soe.Z);
                if (prev.HasValue) len += prev.Value.GetDistanceTo(cur);
                prev = cur;
            }
            return len;
        }

        /// <summary>
        /// Площадь формы в плоскости сечения. Звенья формы не обязаны идти по порядку
        /// и в одну сторону, поэтому контур собирается цепочкой по общим концам.
        /// </summary>
        private static bool TryShapeArea(CalculatedShape shape, out double area)
        {
            area = 0.0;
            const double tol = 1e-6;

            var edges = new List<Point2d[]>();
            foreach (CalculatedLink link in shape.CalculatedLinks)
            {
                var pts = new List<Point2d>();
                foreach (CalculatedPoint p in link.CalculatedPoints)
                {
                    Point3d soe = p.StationOffsetElevationToBaseline;
                    pts.Add(new Point2d(soe.Y, soe.Z));
                }
                for (int i = 1; i < pts.Count; i++)
                    if (pts[i - 1].GetDistanceTo(pts[i]) > tol) edges.Add(new[] { pts[i - 1], pts[i] });
            }
            if (edges.Count < 3) return false;

            var ring = new List<Point2d> { edges[0][0], edges[0][1] };
            var used = new bool[edges.Count];
            used[0] = true;

            for (int step = 1; step < edges.Count; step++)
            {
                Point2d tail = ring[ring.Count - 1];
                int found = -1; bool reversed = false;
                for (int i = 0; i < edges.Count; i++)
                {
                    if (used[i]) continue;
                    if (edges[i][0].GetDistanceTo(tail) < 1e-4) { found = i; break; }
                    if (edges[i][1].GetDistanceTo(tail) < 1e-4) { found = i; reversed = true; break; }
                }
                if (found < 0) return false;
                used[found] = true;
                ring.Add(reversed ? edges[found][0] : edges[found][1]);
            }

            // Последняя вершина обязана вернуться в первую — иначе контур не замкнут.
            if (ring[ring.Count - 1].GetDistanceTo(ring[0]) > 1e-4) return false;

            double s = 0.0;
            for (int i = 0; i < ring.Count - 1; i++)
                s += ring[i].X * ring[i + 1].Y - ring[i + 1].X * ring[i].Y;
            area = Math.Abs(s) / 2.0;
            return area > 0.0;
        }

        /// <param name="byStations">Продольная длина плоских материалов — разница пикетов трассы (без точек quantityLength).</param>
        private static void Accumulate(Sample a, Sample b, RegionQuantities rq, bool byStations)
        {
            double d0 = b.Station - a.Station;

            // --- плоские ---
            var la0 = Groups(a.Links); var lb0 = Groups(b.Links);
            foreach (var key in la0.Keys.Intersect(lb0.Keys).ToList())
            {
                double la = la0[key], lb = lb0[key];
                if (la <= 0 || lb <= 0) continue;

                double dist;
                if (byStations) dist = d0;
                else if (!TryGuideDistance(a, b, key.Item1, key.Item2, out dist)) { dist = d0; rq.GuideMissing++; }

                rq.Add(new QtyMaterial { Name = key.Item1, Kind = QtyKind.Area }, key.Item2, (la + lb) / 2.0 * dist);
            }

            // --- объёмные ---
            var sa = Groups(a.Shapes); var sb = Groups(b.Shapes);
            foreach (var key in sa.Keys.Intersect(sb.Keys).ToList())
                rq.Add(new QtyMaterial { Name = key.Item1, Kind = QtyKind.Volume }, key.Item2, (sa[key] + sb[key]) / 2.0 * d0);

            // --- линейные ---
            var pa = a.Points.GroupBy(p => Tuple.Create(p.Material, p.Level)).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Offset).ToList());
            var pb = b.Points.GroupBy(p => Tuple.Create(p.Material, p.Level)).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Offset).ToList());
            foreach (var key in pa.Keys.Intersect(pb.Keys).ToList())
            {
                int n = Math.Min(pa[key].Count, pb[key].Count);
                double len = 0.0;
                for (int i = 0; i < n; i++) len += pa[key][i].Xyz.DistanceTo(pb[key][i].Xyz);
                rq.Add(new QtyMaterial { Name = key.Item1, Kind = QtyKind.Length }, key.Item2, len);
            }
        }

        private static Dictionary<Tuple<string, int>, double> Groups(List<Item> items) =>
            items.GroupBy(i => Tuple.Create(i.Material, i.Level)).ToDictionary(g => g.Key, g => g.Sum(i => i.Value));

        /// <summary>
        /// Продольная длина между сечениями: 3D-расстояние между точками quantityLength уровня.
        /// На уровне таких точек может быть несколько — у каждого плоского элемента своя
        /// (георешётка, геотекстиль, геомембрана), поставленная у ближнего к оси конца.
        /// Берётся точка, ближайшая по смещению к концам связей этого материала в том же
        /// сечении, — так каждый элемент меряется по своей линии.
        /// </summary>
        private static bool TryGuideDistance(Sample a, Sample b, string material, int level, out double dist)
        {
            dist = 0.0;
            Item ga = NearestGuide(a, material, level);
            Item gb = NearestGuide(b, material, level);
            if (ga == null || gb == null) return false;

            dist = ga.Xyz.DistanceTo(gb.Xyz);
            return true;
        }

        private static Item NearestGuide(Sample s, string material, int level)
        {
            var ends = s.Links.Where(l => l.Material == material && l.Level == level)
                              .SelectMany(l => l.Ends).ToList();
            Item best = null;
            double bestScore = double.MaxValue;
            foreach (Item g in s.Guides)
            {
                if (g.Level != level) continue;
                double score = ends.Count == 0 ? Math.Abs(g.Offset) : ends.Min(e => Math.Abs(e - g.Offset));
                if (score < bestScore) { bestScore = score; best = g; }
            }
            return best;
        }

        // ------------------------------------------------------------------
        //  КОЭФФИЦИЕНТЫ
        // ------------------------------------------------------------------

        /// <summary>
        /// Количество с коэффициентами перекрытия. Плоский: × поперечный × продольный;
        /// линейный: × продольный; объёмный — без коэффициентов.
        /// </summary>
        public static double Apply(QtyMaterial m, double raw, QtyCoefficients k)
        {
            switch (m.Kind)
            {
                case QtyKind.Area: return raw * k.Cross(m.Name) * k.Along(m.Name);
                case QtyKind.Length: return raw * k.Along(m.Name);
                default: return raw;
            }
        }

        public static double Value(RegionQuantities r, QtyMaterial m, int level, QtyCoefficients k)
        {
            Dictionary<int, double> byLevel;
            double raw;
            if (!r.Raw.TryGetValue(m.Key, out byLevel) || !byLevel.TryGetValue(level, out raw)) return 0.0;
            return Apply(m, raw, k);
        }

        public static double Total(RegionQuantities r, QtyMaterial m, QtyCoefficients k)
        {
            Dictionary<int, double> byLevel;
            if (!r.Raw.TryGetValue(m.Key, out byLevel)) return 0.0;
            return Apply(m, byLevel.Values.Sum(), k);
        }

        public static double Total(CorridorQuantities c, QtyMaterial m, QtyCoefficients k) =>
            c.Regions.Sum(r => Total(r, m, k));
    }
}

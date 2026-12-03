using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.Shared;
using SampleLine = Autodesk.Civil.DatabaseServices.SampleLine;
using SampleLineGroup = Autodesk.Civil.DatabaseServices.SampleLineGroup;

namespace Civil3D_commands.Quantities
{
    /// <summary>
    /// Откуда берутся сечения для подсчёта. Без источника — все сечения коридора (его частота).
    /// С группой линий выборки — только сечения на пикетах линий, как в штатном
    /// «Вычислить материалы»; крайние сечения каждой области добавляются всегда, иначе
    /// кусок от границы области до ближайшей линии выпал бы из подсчёта.
    /// </summary>
    public sealed class QtySource
    {
        public Handle GroupHandle;
        public ObjectId AlignmentId;
        public string Name;
        public List<double> Stations = new List<double>();
        /// <summary>
        /// Продольная длина плоских материалов — разница пикетов трассы между линиями выборки,
        /// а не 3D-расстояние между точками quantityLength.
        /// </summary>
        public bool ByStations;
    }

    public static class QuantitySource
    {
        /// <summary>Допуск совпадения пикета линии выборки с пикетом сечения коридора, м.</summary>
        public const double StationTolerance = 0.005;

        /// <summary>Описание добавленного пикета в частоте коридора — по нему видно, откуда он взялся.</summary>
        public const string StationTag = "MSE sample line";

        /// <summary>Источник коридора, сохранённый в чертеже (группа и способ длины); null — сечения коридора.</summary>
        public static QtySource Load(Transaction tr, Database db, Handle corridor)
        {
            bool byStations;
            QtySource src = Resolve(tr, db, QuantityStore.LoadSource(tr, db, corridor, out byStations));
            if (src != null) src.ByStations = byStations;
            return src;
        }

        /// <summary>Группа по хэндлу; null — хэндл пустой или группа стёрта (тогда считается по коридору).</summary>
        public static QtySource Resolve(Transaction tr, Database db, Handle group)
        {
            if (group.Value == 0) return null;
            var g = MseHandles.Open<SampleLineGroup>(tr, db, group, OpenMode.ForRead);
            if (g == null || g.IsErased) return null;

            var src = new QtySource { GroupHandle = g.Handle, AlignmentId = g.ParentAlignmentId, Name = g.Name };
            foreach (ObjectId id in g.GetSampleLineIds())
            {
                var sl = tr.GetObject(id, OpenMode.ForRead) as SampleLine;
                if (sl != null && !sl.IsErased) src.Stations.Add(sl.Station);
            }
            src.Stations.Sort();
            return src;
        }

        /// <summary>Группы линий выборки на трассах базовых линий коридора.</summary>
        public static List<QtySource> ListGroups(Transaction tr, Database db, Corridor corridor)
        {
            var list = new List<QtySource>();
            var seen = new HashSet<ObjectId>();
            foreach (Baseline b in corridor.Baselines)
            {
                if (!seen.Add(b.AlignmentId)) continue;
                var al = tr.GetObject(b.AlignmentId, OpenMode.ForRead) as Alignment;
                if (al == null) continue;
                foreach (ObjectId gId in al.GetSampleLineGroupIds())
                {
                    QtySource s = Resolve(tr, db, gId.Handle);
                    if (s == null) continue;
                    s.Name = al.Name + " / " + s.Name;
                    list.Add(s);
                }
            }
            return list;
        }

        /// <summary>
        /// Добавить в частоту коридора пикеты линий выборки, которых там нет, и перестроить
        /// коридор. Данные сечения (коды, точки) существуют только там, где коридор его
        /// построил: на промежуточном пикете Civil 3D рисует поперечник интерполяцией,
        /// и прочитать из него нечего. Возвращает число добавленных пикетов.
        /// </summary>
        public static int EnsureStations(Transaction tr, Corridor corridor, QtySource src)
        {
            if (src == null || src.Stations.Count == 0) return 0;
            int added = 0;

            if (!corridor.IsWriteEnabled) corridor.UpgradeOpen();

            foreach (Baseline b in corridor.Baselines)
            {
                if (b.AlignmentId != src.AlignmentId) continue;
                foreach (BaselineRegion r in b.BaselineRegions)
                {
                    double[] have = r.SortedStations() ?? new double[0];
                    foreach (double st in src.Stations)
                    {
                        if (st < r.StartStation - StationTolerance || st > r.EndStation + StationTolerance) continue;
                        if (have.Any(h => Math.Abs(h - st) <= StationTolerance)) continue;
                        try { r.AddStation(st, StationTag); added++; }
                        catch (System.Exception) { }
                    }
                }
            }

            if (added > 0) corridor.Rebuild();
            return added;
        }
    }
}

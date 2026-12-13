using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.Shared;
using AcEntity = Autodesk.AutoCAD.DatabaseServices.Entity;
using AcPolyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace Civil3D_commands.AssociativeBreaks
{
    /// <summary>Итог одного перестроения георешёток связи.</summary>
    internal sealed class GeogridResult
    {
        public int FeatureLines;     // линий коридора с кодом георешётки
        public int ProfileLines;     // линий нарисовано в виде профиля
        public int ModelPolylines;   // полилиний в модели (плане/3D)
        public int Erased;           // прежних объектов стёрто
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Георешётки коридора: прямые линии в виде профиля по участкам и полилинии в модели.
    ///
    /// Линии коридора с кодом, содержащим «Георешетка» или «Geogrid», выгружаются в Polyline3d
    /// (так же, как в <c>CorridorPolylineExtractor</c>: <c>ExportAsPolyline3dCollection</c>), читаются
    /// по вершинам, выгруженное стирается. Дальше каждая линия режется по участкам коридора
    /// (<see cref="BaselineRegion"/>) и по скачкам отметки на одном пикете, и из каждого куска строятся:
    ///  • в виде профиля — на каждый ряд решётки в участке ОДНА прямая из двух точек: начальный и конечный
    ///    пикет, общая отметка. Пикеты берутся по горизонтальным звеньям (как у
    ///    <c>MSE_ExtractCorridorPolylines</c>); лицевая и тыльная линии одной решётки — один ряд.
    ///    Слой — <c>MSE_profile.geogrid_&lt;код&gt;</c>, вид берётся из слоя;
    ///  • в модели — 2D-полилиния с <c>Elevation</c> = отметке (как у экстрактора) для горизонтальных кусков
    ///    и Polyline3d для наклонных; из них потом собираются объёмы.
    /// Цвет, тип и вес берутся из стиля линии коридора (его вид «в модели»): в виде профиля они
    /// задаются новому слою, в модели слой и цвет — как у стиля.
    ///
    /// Связь с коридором и видом профиля держит <see cref="BreakReactor"/>: после перестроения коридора
    /// или переноса вида георешётки перерисовываются сами.
    ///
    /// Всё нарисованное помечено XData <c>RW_GEOGRID</c> (ключ связи, вид «PV»/«MODEL», участок, код) и при
    /// перестроении стирается целиком, а затем создаётся заново.
    /// </summary>
    internal static class GeogridProfile
    {
        public const string XAppName = "RW_GEOGRID";

        private const double Eps = 1e-4;          // допуск по пикету/отметке, м
        private const double RegionEps = 0.005;   // допуск попадания пикета в участок, м
        private const double MinLength = 0.01;    // короче — не рисуем, как у экстрактора
        private const double JoinTolerance = 0.01; // разрыв по пикету, который ещё склеивается (допуск экстрактора)
        private const int ZDigits = 4;             // точность отметки, как у экстрактора
        private const double LevelTolerance = 0.001; // отметки ближе — один ряд решётки

        private const string ProfileLayerPrefix = "MSE_profile.geogrid_";

        // Хвосты кодов точек одной решётки (лицевая / тыльная): в виде профиля это один ряд.
        private static readonly string[] SideSuffixes = { "_лицевая", "_тыльная", "_face", "_tail", "_back" };

        private static readonly string[] CodeMarks = { "георешет", "geogrid" };

        /// <summary>Код точки относится к георешётке: содержит «Георешет…» или «Geogrid» (без учёта регистра).</summary>
        public static bool IsGeogridCode(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;
            foreach (string mark in CodeMarks)
                if (code.IndexOf(mark, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // ------------------------------------------------------------------
        //  ТОЧКИ ВХОДА
        // ------------------------------------------------------------------

        /// <summary>Перестроить георешётки всех связей и вывести итог в командную строку.</summary>
        public static void RebuildAll(Document doc, BreakSession session, IEnumerable<BreakLink> links)
        {
            if (doc == null || links == null) return;
            var ed = doc.Editor;

            foreach (BreakLink link in links.ToList())
            {
                try
                {
                    GeogridResult res = Rebuild(doc, link, session);

                    ed.WriteMessage(MseLoc.F(
                        "\nGeogrids of link \"{0}\": feature lines {1}, lines in the profile view {2}, polylines in the model {3}.",
                        link.Label, res.FeatureLines, res.ProfileLines, res.ModelPolylines));

                    foreach (string note in res.Notes) ed.WriteMessage("\n  " + note);
                }
                catch (System.Exception ex)
                {
                    BreakTrace.Step("Geogrids: failed - " + ex.Message);
                    ed.WriteMessage(MseLoc.F("\nGeogrids of link \"{0}\" were not drawn: {1}", link.Label, ex.Message));
                }
            }
        }

        /// <summary>Стереть прежние георешётки связи и нарисовать заново, одной транзакцией.</summary>
        public static GeogridResult Rebuild(Document doc, BreakLink link, BreakSession session)
        {
            var res = new GeogridResult();
            Database db = doc.Database;

            IDisposable guard = session != null ? session.Suspend() : null;
            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BreakTrace.Step("Geogrids: link " + link.Id.ToString("N") + ", erasing the old ones");
                    EnsureRegApp(tr, db);
                    res.Erased = EraseOld(tr, db, link.Id.ToString("N"));
                    BreakTrace.Step("Geogrids: erased " + res.Erased + ", extracting from the corridor");
                    BuildCore(tr, db, link, res);
                    BreakTrace.Step("Geogrids: lines " + res.FeatureLines + ", profile " + res.ProfileLines
                        + ", model " + res.ModelPolylines + ", committing");
                    tr.Commit();
                }
            }
            finally
            {
                if (guard != null) guard.Dispose();
            }

            return res;
        }

        // ------------------------------------------------------------------
        //  СЛУЖЕБНОЕ: XData, стирание прежнего
        // ------------------------------------------------------------------
        private static void EnsureRegApp(Transaction tr, Database db)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rat.Has(XAppName)) return;

            rat.UpgradeOpen();
            var rec = new RegAppTableRecord { Name = XAppName };
            rat.Add(rec);
            tr.AddNewlyCreatedDBObject(rec, true);
        }

        private static bool BelongsTo(AcEntity ent, string key)
        {
            ResultBuffer rb = ent.GetXDataForApplication(XAppName);
            if (rb == null) return false;

            using (rb)
            {
                TypedValue[] values = rb.AsArray();
                return values.Length > 1 && string.Equals(values[1].Value as string, key, StringComparison.Ordinal);
            }
        }

        private static int EraseOld(Transaction tr, Database db, string key)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var doomed = new List<ObjectId>();

            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf != "LWPOLYLINE" && dxf != "POLYLINE") continue;

                var ent = tr.GetObject(id, OpenMode.ForRead) as AcEntity;
                if (ent != null && BelongsTo(ent, key)) doomed.Add(id);
            }

            foreach (ObjectId id in doomed)
            {
                // Слой мог быть заблокирован пользователем: открываем в обход блокировки.
                var ent = tr.GetObject(id, OpenMode.ForWrite, false, true);
                ent.Erase();
            }

            return doomed.Count;
        }

        // ------------------------------------------------------------------
        //  ПОСТРОЕНИЕ
        // ------------------------------------------------------------------
        private sealed class GeoRegion
        {
            public string Name;
            public double Start;
            public double End;
        }

        private sealed class GeoVertex
        {
            public double St;       // пикет по оси
            public Point3d P;       // координаты в модели
        }

        private sealed class GeoStyle
        {
            public string Layer;
            public Autodesk.AutoCAD.Colors.Color Color;
            public string Linetype;
            public LineWeight Weight = LineWeight.ByLayer;
        }

        private static Baseline FindBaseline(Database db, Corridor corridor, BreakLink link)
        {
            ObjectId profId = MseHandles.Resolve(db, link.ProfileHandle);
            ObjectId alId = MseHandles.Resolve(db, link.AlignmentHandle);

            if (!profId.IsNull)
                foreach (Baseline b in corridor.Baselines)
                    if (b.ProfileId == profId) return b;

            // Профиль не нашёлся: берём базовую линию по оси, но только если она одна.
            Baseline only = null;
            int n = 0;
            if (!alId.IsNull)
                foreach (Baseline b in corridor.Baselines)
                    if (b.AlignmentId == alId) { only = b; n++; }

            return n == 1 ? only : null;
        }

        private static void BuildCore(Transaction tr, Database db, BreakLink link, GeogridResult res)
        {
            var corridor = MseHandles.Open<Corridor>(tr, db, link.CorridorHandle, OpenMode.ForRead);
            var view = MseHandles.Open<ProfileView>(tr, db, link.ProfileViewHandle, OpenMode.ForRead);
            var alignment = MseHandles.Open<Alignment>(tr, db, link.AlignmentHandle, OpenMode.ForRead);

            if (corridor == null || view == null || alignment == null)
            {
                res.Notes.Add(MseLoc.T("The corridor, profile view or alignment of the link is missing - geogrids were not drawn."));
                return;
            }

            Baseline baseline = FindBaseline(db, corridor, link);
            if (baseline == null)
            {
                res.Notes.Add(MseLoc.T("The corridor has no baseline for the profile of this link - geogrids were not drawn."));
                return;
            }

            if (corridor.IsOutOfDate)
                res.Notes.Add(MseLoc.T(
                    "The corridor is out of date: geogrids are taken from its last build. MSE_REBUILD redraws them."));

            var regions = new List<GeoRegion>();
            foreach (BaselineRegion r in baseline.BaselineRegions)
                regions.Add(new GeoRegion { Name = r.Name, Start = r.StartStation, End = r.EndStation });
            if (regions.Count == 0)
                regions.Add(new GeoRegion { Name = string.Empty, Start = double.MinValue, End = double.MaxValue });

            var builder = new Builder(tr, db, view, alignment, link.Id.ToString("N"), res);

            var lines = new List<CorridorFeatureLine>();
            foreach (FeatureLineCollection collection in baseline.MainBaselineFeatureLines.FeatureLineCollectionMap)
                foreach (CorridorFeatureLine cfl in collection)
                    if (IsGeogridCode(cfl.CodeName)) lines.Add(cfl);

            builder.KnownCodes(lines.Select(l => l.CodeName));

            foreach (CorridorFeatureLine cfl in lines)
            {
                res.FeatureLines++;
                builder.Process(cfl, regions);
            }

            // Горизонтальные отрезки всех линий собраны — склеиваем и рисуем в виде профиля.
            builder.DrawProfile();

            if (res.FeatureLines == 0)
                res.Notes.Add(MseLoc.T(
                    "No feature lines with a code containing \"Георешетка\" or \"Geogrid\" were found in the corridor."));
            else if (res.ProfileLines == 0)
                res.Notes.Add(MseLoc.T(
                    "No horizontal geogrid rows inside the profile view - nothing was drawn there."));
        }

        /// <summary>Рисует георешётки одной связи; хранит то, что нужно между линиями.</summary>
        private sealed class Builder
        {
            private readonly Transaction _tr;
            private readonly Database _db;
            private readonly ProfileView _view;
            private readonly Alignment _alignment;
            private readonly string _key;
            private readonly GeogridResult _res;
            private readonly BlockTableRecord _ms;
            private readonly Dictionary<string, ObjectId> _layers = new Dictionary<string, ObjectId>(StringComparer.OrdinalIgnoreCase);

            /// <summary>Горизонтальное звено одной решётки в пределах участка.</summary>
            private sealed class Span
            {
                public string Code;          // код решётки без хвоста стороны
                public GeoStyle Style;
                public GeoRegion Region;
                public double Z;
                public double From;          // пикеты
                public double To;
            }

            private readonly List<Span> _spans = new List<Span>();
            private readonly HashSet<string> _codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public Builder(Transaction tr, Database db, ProfileView view, Alignment alignment, string key, GeogridResult res)
            {
                _tr = tr; _db = db; _view = view; _alignment = alignment; _key = key; _res = res;
                _ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            }

            public void Process(CorridorFeatureLine cfl, List<GeoRegion> regions)
            {
                GeoStyle style = ResolveStyle(cfl);

                ObjectIdCollection ids;
                try
                {
                    ids = cfl.ExportAsPolyline3dCollection();
                }
                catch (System.Exception ex)
                {
                    _res.Notes.Add(MseLoc.F("Feature line \"{0}\" was not exported: {1}", cfl.CodeName, ex.Message));
                    return;
                }

                foreach (ObjectId pid in ids)
                {
                    var p3d = _tr.GetObject(pid, OpenMode.ForWrite) as Polyline3d;
                    if (p3d == null) continue;

                    List<GeoVertex> vertices = ReadVertices(p3d);
                    p3d.Erase();   // выгрузка нужна только ради вершин

                    foreach (GeoRegion region in regions)
                    {
                        CollectHorizontal(cfl.CodeName, style, region, vertices);
                        SplitByRegion(cfl.CodeName, style, region, vertices);
                    }
                }
            }

            // --------------------------------------------------------------
            //  ВИД ПРОФИЛЯ: только горизонтальные отрезки
            // --------------------------------------------------------------
            /// <summary>Все коды георешёток коридора: по ним опознаются пары «…1» / «…2».</summary>
            public void KnownCodes(IEnumerable<string> codes)
            {
                foreach (string code in codes) _codes.Add(code);
            }

            // Код решётки без хвоста стороны. Цифры 1/2 отрезаются, только если есть оба кода пары:
            // иначе решётка с именем, кончающимся на цифру, потеряла бы её.
            private string BaseCode(string code)
            {
                foreach (string suffix in SideSuffixes)
                    if (code.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                        return code.Substring(0, code.Length - suffix.Length);

                if (code.EndsWith("1", StringComparison.Ordinal) || code.EndsWith("2", StringComparison.Ordinal))
                {
                    string stem = code.Substring(0, code.Length - 1);
                    if (_codes.Contains(stem + "1") && _codes.Contains(stem + "2")) return stem.TrimEnd('_');
                }

                return code;
            }

            private void CollectHorizontal(string code, GeoStyle style, GeoRegion region, List<GeoVertex> vertices)
            {
                for (int i = 0; i + 1 < vertices.Count; i++)
                {
                    GeoVertex a = vertices[i], b = vertices[i + 1];

                    double z = Math.Round(a.P.Z, ZDigits);
                    if (z != Math.Round(b.P.Z, ZDigits)) continue;   // наклонное звено — не рисуем

                    // Звено, переходящее через границу участка, обрезается по ней.
                    double from = Math.Max(Math.Min(a.St, b.St), region.Start);
                    double to = Math.Min(Math.Max(a.St, b.St), region.End);
                    if (to - from <= Eps) continue;

                    _spans.Add(new Span
                    {
                        Code = BaseCode(code ?? string.Empty),
                        Style = style, Region = region, Z = z, From = from, To = to
                    });
                }
            }

            /// <summary>
            /// Виде профиля: на каждый ряд (решётка, участок, отметка) — прямая из двух точек от начального
            /// пикета до конечного. Линия делится только там, где ряда на этой отметке действительно нет.
            /// </summary>
            public void DrawProfile()
            {
                foreach (var grid in _spans.GroupBy(s => new { s.Code, s.Region }))
                {
                    var row = new List<Span>();
                    foreach (Span s in grid.OrderBy(s => s.Z))
                    {
                        if (row.Count > 0 && s.Z - row[row.Count - 1].Z > LevelTolerance)
                        {
                            DrawRow(row);
                            row.Clear();
                        }
                        row.Add(s);
                    }
                    DrawRow(row);
                }
            }

            private void DrawRow(List<Span> row)
            {
                if (row.Count == 0) return;

                var ordered = row.OrderBy(s => s.From).ToList();
                double from = ordered[0].From, to = ordered[0].To;

                for (int i = 1; i < ordered.Count; i++)
                {
                    if (ordered[i].From <= to + JoinTolerance)
                    {
                        to = Math.Max(to, ordered[i].To);
                        continue;
                    }

                    EmitProfile(ordered[0], from, to);
                    from = ordered[i].From;
                    to = ordered[i].To;
                }

                EmitProfile(ordered[0], from, to);
            }

            private void EmitProfile(Span row, double from, double to)
            {
                if (to - from <= MinLength) return;

                Point3d a, b;
                if (!MseGeometry.TryPointInProfileView(_view, from, row.Z, out a)) return;
                if (!MseGeometry.TryPointInProfileView(_view, to, row.Z, out b)) return;

                var pl = new AcPolyline();
                pl.SetDatabaseDefaults();
                pl.AddVertexAt(0, new Point2d(a.X, a.Y), 0, 0, 0);
                pl.AddVertexAt(1, new Point2d(b.X, a.Y), 0, 0, 0);

                var style = new GeoStyle
                {
                    Layer = SafeName(ProfileLayerPrefix + row.Code),
                    Color = row.Style.Color,
                    Linetype = row.Style.Linetype,
                    Weight = row.Style.Weight
                };

                Append(pl, style, "PV", row.Region, row.Code, true);
                _res.ProfileLines++;
            }

            private List<GeoVertex> ReadVertices(Polyline3d p3d)
            {
                var list = new List<GeoVertex>();
                foreach (ObjectId vid in p3d)
                {
                    var v = _tr.GetObject(vid, OpenMode.ForRead) as PolylineVertex3d;
                    if (v == null) continue;

                    double station;
                    if (!MseGeometry.TryStationOnAlignment(_alignment, v.Position, out station)) continue;

                    list.Add(new GeoVertex { St = station, P = v.Position });
                }
                return list;
            }

            // Куски линии внутри участка. Вершина на границе участков входит в оба: участки рисуются
            // отдельными полилиниями. Скачок отметки на одном пикете (смена конструкции) рвёт линию.
            private void SplitByRegion(string code, GeoStyle style, GeoRegion region, List<GeoVertex> vertices)
            {
                var run = new List<GeoVertex>();

                foreach (GeoVertex v in vertices)
                {
                    bool inside = v.St >= region.Start - RegionEps && v.St <= region.End + RegionEps;
                    if (!inside)
                    {
                        Emit(code, style, region, run);
                        run = new List<GeoVertex>();
                        continue;
                    }

                    if (run.Count > 0)
                    {
                        GeoVertex last = run[run.Count - 1];
                        if (Math.Abs(v.St - last.St) < Eps)
                        {
                            // Тот же пикет: повтор точки пропускаем, скачок отметки — разрыв.
                            if (Math.Abs(v.P.Z - last.P.Z) < Eps) continue;

                            Emit(code, style, region, run);
                            run = new List<GeoVertex>();
                        }
                    }

                    run.Add(v);
                }

                Emit(code, style, region, run);
            }

            private void Emit(string code, GeoStyle style, GeoRegion region, List<GeoVertex> run)
            {
                if (run.Count < 2) return;
                EmitModel(code, style, region, run);
            }

            // --------------------------------------------------------------
            //  МОДЕЛЬ
            // --------------------------------------------------------------
            private static bool IsHorizontal(GeoVertex a, GeoVertex b)
            {
                return Math.Abs(a.P.Z - b.P.Z) <= Eps;
            }

            private void EmitModel(string code, GeoStyle style, GeoRegion region, List<GeoVertex> run)
            {
                int start = 0;
                while (start < run.Count - 1)
                {
                    bool horizontal = IsHorizontal(run[start], run[start + 1]);
                    int end = start + 1;
                    while (end < run.Count - 1 && IsHorizontal(run[end], run[end + 1]) == horizontal) end++;

                    EmitModelPart(code, style, region, run, start, end, horizontal);
                    start = end;
                }
            }

            private void EmitModelPart(string code, GeoStyle style, GeoRegion region,
                                       List<GeoVertex> run, int start, int end, bool horizontal)
            {
                double length = 0.0;
                for (int i = start; i < end; i++) length += run[i].P.DistanceTo(run[i + 1].P);
                if (length < MinLength) return;

                AcEntity ent;
                if (horizontal)
                {
                    var pl = new AcPolyline();
                    pl.SetDatabaseDefaults();
                    pl.Elevation = Math.Round(run[start].P.Z, 4);
                    for (int i = start; i <= end; i++)
                        pl.AddVertexAt(i - start, new Point2d(run[i].P.X, run[i].P.Y), 0, 0, 0);
                    ent = pl;
                }
                else
                {
                    var pts = new Point3dCollection();
                    for (int i = start; i <= end; i++) pts.Add(run[i].P);
                    ent = new Polyline3d(Poly3dType.SimplePoly, pts, false);
                }

                Append(ent, style, "MODEL", region, code);
                _res.ModelPolylines++;
            }

            // --------------------------------------------------------------
            //  ОФОРМЛЕНИЕ
            // --------------------------------------------------------------

            /// <summary>
            /// Стиль «как на модели коридора»: вид линии коридора в модели из её стиля. Нет стиля или слой
            /// в нём «0» — слой по имени кода и цвет по слою.
            /// </summary>
            private GeoStyle ResolveStyle(CorridorFeatureLine cfl)
            {
                var style = new GeoStyle { Layer = SafeName(cfl.CodeName) };

                try
                {
                    ObjectId sid = cfl.StyleId;
                    if (sid.IsNull) return style;

                    var fls = _tr.GetObject(sid, OpenMode.ForRead)
                        as Autodesk.Civil.DatabaseServices.Styles.FeatureLineStyle;
                    var ds = fls != null ? fls.FeatureLineDisplayStyleModel : null;
                    if (ds == null) return style;

                    if (!string.IsNullOrEmpty(ds.Layer) && ds.Layer != "0") style.Layer = SafeName(ds.Layer);
                    style.Color = ds.Color;
                    style.Linetype = ds.Linetype;
                    style.Weight = ds.Lineweight;
                }
                catch (System.Exception)
                {
                    // стиль не прочитался — остаётся слой по коду
                }

                return style;
            }

            private static string SafeName(string name)
            {
                if (string.IsNullOrWhiteSpace(name)) return "Geogrid";

                var chars = name.Trim().ToCharArray();
                for (int i = 0; i < chars.Length; i++)
                    if ("<>/\\\":;?*|=,`".IndexOf(chars[i]) >= 0) chars[i] = '_';
                return new string(chars);
            }

            private ObjectId LayerFor(GeoStyle style)
            {
                ObjectId id;
                if (_layers.TryGetValue(style.Layer, out id)) return id;

                var lt = (LayerTable)_tr.GetObject(_db.LayerTableId, OpenMode.ForRead);
                if (lt.Has(style.Layer))
                {
                    id = lt[style.Layer];

                    var existing = (LayerTableRecord)_tr.GetObject(id, OpenMode.ForRead);
                    if (existing.IsOff || existing.IsFrozen)
                        _res.Notes.Add(MseLoc.F("Layer \"{0}\" is off or frozen - geogrids on it are not shown.", style.Layer));
                }
                else
                {
                    lt.UpgradeOpen();

                    var rec = new LayerTableRecord { Name = style.Layer };
                    rec.Color = style.Color != null && !style.Color.IsByLayer && !style.Color.IsByBlock
                        ? style.Color
                        : Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, 3);

                    var ltt = (LinetypeTable)_tr.GetObject(_db.LinetypeTableId, OpenMode.ForRead);
                    if (HasLinetype(ltt, style.Linetype)) rec.LinetypeObjectId = ltt[style.Linetype];
                    try { rec.LineWeight = style.Weight; }
                    catch (System.Exception) { /* у слоя такого веса быть не может */ }

                    id = lt.Add(rec);
                    _tr.AddNewlyCreatedDBObject(rec, true);
                }

                _layers[style.Layer] = id;
                return id;
            }

            private static bool HasLinetype(LinetypeTable table, string name)
            {
                return !string.IsNullOrEmpty(name)
                    && !name.Equals("ByLayer", StringComparison.OrdinalIgnoreCase)
                    && !name.Equals("ByBlock", StringComparison.OrdinalIgnoreCase)
                    && table.Has(name);
            }

            private void Append(AcEntity ent, GeoStyle style, string kind, GeoRegion region, string code,
                                bool byLayer = false)
            {
                ent.LayerId = LayerFor(style);

                if (!byLayer) Dress(ent, style);
                Mark(ent, kind, region, code);
            }

            // Цвет, тип и вес — на самом объекте (модель). В виде профиля они берутся из слоя.
            private void Dress(AcEntity ent, GeoStyle style)
            {

                if (style.Color != null && !style.Color.IsByLayer && !style.Color.IsByBlock)
                    ent.Color = style.Color;

                var ltt = (LinetypeTable)_tr.GetObject(_db.LinetypeTableId, OpenMode.ForRead);
                if (HasLinetype(ltt, style.Linetype)) ent.Linetype = style.Linetype;

                try { ent.LineWeight = style.Weight; }
                catch (System.Exception) { /* недопустимый вес — остаётся по слою */ }
            }

            private void Mark(AcEntity ent, string kind, GeoRegion region, string code)
            {
                ent.XData = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, XAppName),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, _key),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, kind),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, region.Name ?? string.Empty),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, code ?? string.Empty));

                _ms.AppendEntity(ent);
                _tr.AddNewlyCreatedDBObject(ent, true);
            }
        }
    }
}

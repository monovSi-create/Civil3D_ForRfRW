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
    /// <summary>Итог одного построения георешёток связи.</summary>
    internal sealed class GeogridResult
    {
        public int FeatureLines;     // линий коридора с кодом георешётки (лицевой стороны)
        public int ProfileLines;     // линий нарисовано в виде профиля
        public int ModelPolylines;   // полилиний в модели
        public int Erased;           // прежних объектов стёрто
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Георешётки коридора: полилинии в модели и по одной прямой из двух точек в виде профиля.
    ///
    /// Модель — в точности как в <c>MSE_ExtractCorridorPolylines</c>: линии коридора с кодом георешётки
    /// выгружаются в Polyline3d, взрываются, остаются горизонтальные звенья, они склеиваются по отметке
    /// (допуск 0.01) в 2D-полилинии с <c>Elevation</c>. Слой — имя кода. Берётся только ЛИЦЕВАЯ линия
    /// решётки (один код): тыльная (<c>…_тыльная</c>, <c>…2</c>) и служебные коды <c>quantity</c> пропускаются.
    ///
    /// Вид профиля — на каждую полилинию линия из двух точек: пикет и отметка начала и конца.
    /// Слой — <c>MSE_profile.geogrid_&lt;код&gt;</c>.
    ///
    /// Всё нарисованное помечено XData <c>RW_GEOGRID</c> (ключ связи, вид «PV»/«MODEL», пусто, код) и стирается
    /// целиком при обновлении и удалении — и в модели, и в виде профиля. Пока что-то нарисовано,
    /// реактор перерисовывает георешётки при перестроении коридора и правке вида профиля.
    /// </summary>
    internal static class GeogridProfile
    {
        public const string XAppName = "RW_GEOGRID";

        private const double JoinTolerance = 0.01;   // допуск склейки, как по умолчанию у экстрактора
        private const double MinLength = 0.01;       // короче — не берём, как у экстрактора
        private const string ProfileLayerPrefix = "MSE_profile.geogrid_";

        private static readonly string[] CodeMarks = { "георешет", "geogrid" };
        private static readonly string[] BackSuffixes = { "_тыльная", "_tail", "_back" };
        private static readonly string[] FaceSuffixes = { "_лицевая", "_face" };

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

        /// <summary>Нарисовать заново георешётки связей и вывести итог в командную строку.</summary>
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

        /// <summary>Удалить георешётки связей (модель и вид профиля); возвращает число стёртых объектов.</summary>
        public static int RemoveAll(Document doc, BreakSession session, IEnumerable<BreakLink> links)
        {
            int total = 0;
            foreach (BreakLink link in links.ToList()) total += Remove(doc, link, session);
            return total;
        }

        /// <summary>Стереть георешётки одной связи — и в модели, и в виде профиля.</summary>
        public static int Remove(Document doc, BreakLink link, BreakSession session)
        {
            int erased;
            IDisposable guard = session != null ? session.Suspend() : null;
            try
            {
                using (doc.LockDocument())
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    EnsureRegApp(tr, doc.Database);
                    erased = EraseOld(tr, doc.Database, link.Id.ToString("N"));
                    tr.Commit();
                }
            }
            finally
            {
                if (guard != null) guard.Dispose();
            }
            return erased;
        }

        /// <summary>Есть ли у связи нарисованные георешётки.</summary>
        public static bool Exists(Document doc, BreakLink link)
        {
            Database db = doc.Database;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
                if (!rat.Has(XAppName)) return false;

                bool found = FindOwned(tr, db, link.Id.ToString("N")).Count > 0;
                tr.Commit();
                return found;
            }
        }

        /// <summary>Перерисовать георешётки, если они были нарисованы (реактор, перестроение коридора).</summary>
        public static void RefreshIfPresent(Document doc, BreakLink link, BreakSession session)
        {
            if (Exists(doc, link)) Rebuild(doc, link, session);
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

        private static List<ObjectId> FindOwned(Transaction tr, Database db, string key)
        {
            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            var found = new List<ObjectId>();

            foreach (ObjectId id in ms)
            {
                string dxf = id.ObjectClass.DxfName;
                if (dxf != "LWPOLYLINE" && dxf != "POLYLINE") continue;

                var ent = tr.GetObject(id, OpenMode.ForRead) as AcEntity;
                if (ent != null && BelongsTo(ent, key)) found.Add(id);
            }

            return found;
        }

        private static int EraseOld(Transaction tr, Database db, string key)
        {
            List<ObjectId> doomed = FindOwned(tr, db, key);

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

        private static bool HasSuffix(string code, string[] suffixes)
        {
            foreach (string s in suffixes)
                if (code.EndsWith(s, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Тыльная сторона: хвост «_тыльная»/«_tail»/«_back» либо «…2» при наличии парного «…1».
        private static bool IsBackSide(string code, HashSet<string> all)
        {
            if (HasSuffix(code, BackSuffixes)) return true;
            return code.EndsWith("2", StringComparison.Ordinal)
                && all.Contains(code.Substring(0, code.Length - 1) + "1");
        }

        // Код решётки без указания стороны: по нему называется слой в виде профиля.
        private static string BaseCode(string code, HashSet<string> all)
        {
            foreach (string s in FaceSuffixes.Concat(BackSuffixes))
                if (code.EndsWith(s, StringComparison.OrdinalIgnoreCase))
                    return code.Substring(0, code.Length - s.Length);

            if (code.EndsWith("1", StringComparison.Ordinal)
                && all.Contains(code.Substring(0, code.Length - 1) + "2"))
                return code.Substring(0, code.Length - 1).TrimEnd('_');

            return code;
        }

        private static bool IsServiceCode(string code)
        {
            return code.IndexOf("quantity", StringComparison.OrdinalIgnoreCase) >= 0
                || code.StartsWith("level_", StringComparison.OrdinalIgnoreCase);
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

            // Линии коридора с кодом георешётки.
            var lines = new List<CorridorFeatureLine>();
            foreach (FeatureLineCollection collection in baseline.MainBaselineFeatureLines.FeatureLineCollectionMap)
                foreach (CorridorFeatureLine cfl in collection)
                    if (IsGeogridCode(cfl.CodeName) && !IsServiceCode(cfl.CodeName)) lines.Add(cfl);

            var all = new HashSet<string>(lines.Select(l => l.CodeName), StringComparer.Ordinal);

            // Лицевая сторона — по одному коду на решётку.
            var faceLines = lines.Where(l => !IsBackSide(l.CodeName, all)).ToList();

            if (faceLines.Count == 0)
            {
                res.Notes.Add(MseLoc.T(
                    "No feature lines with a code containing \"Георешетка\" or \"Geogrid\" were found in the corridor."));
                return;
            }

            var builder = new Builder(tr, db, view, alignment, link.Id.ToString("N"), res);

            foreach (var group in faceLines.GroupBy(l => l.CodeName, StringComparer.Ordinal))
            {
                res.FeatureLines += group.Count();
                builder.Process(group.Key, BaseCode(group.Key, all), group.ToList());
            }

            if (res.ModelPolylines > 0 && res.ProfileLines == 0)
                res.Notes.Add(MseLoc.T(
                    "No horizontal geogrid rows inside the profile view - nothing was drawn there."));
        }

        /// <summary>Рисует георешётки одной связи.</summary>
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

            public Builder(Transaction tr, Database db, ProfileView view, Alignment alignment, string key, GeogridResult res)
            {
                _tr = tr; _db = db; _view = view; _alignment = alignment; _key = key; _res = res;
                _ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
            }

            public void Process(string code, string baseCode, List<CorridorFeatureLine> lines)
            {
                GeoStyle style = ResolveStyle(lines[0]);

                // 1. Горизонтальные звенья всех линий этого кода — как в экстракторе.
                var segments = new List<Curve>();
                foreach (CorridorFeatureLine cfl in lines)
                    CollectSegments(cfl, segments);

                // 2. Склейка по отметке в полилинии.
                List<AcPolyline> polylines = CorridorPolylineExtractor.JoinSegmentsByElevation(segments, JoinTolerance);
                foreach (Curve c in segments) c.Dispose();

                // 3. В модель и — линией из двух точек — в вид профиля.
                foreach (AcPolyline pl in polylines)
                {
                    GeoStyle modelStyle = new GeoStyle
                    {
                        Layer = SafeName(code), Color = style.Color, Linetype = style.Linetype, Weight = style.Weight
                    };

                    Point3d first = new Point3d(pl.GetPoint2dAt(0).X, pl.GetPoint2dAt(0).Y, pl.Elevation);
                    Point3d last = new Point3d(pl.GetPoint2dAt(pl.NumberOfVertices - 1).X,
                                               pl.GetPoint2dAt(pl.NumberOfVertices - 1).Y, pl.Elevation);

                    Append(pl, modelStyle, "MODEL", code);
                    _res.ModelPolylines++;

                    EmitProfile(baseCode, code, style, first, last);
                }
            }

            private void CollectSegments(CorridorFeatureLine cfl, List<Curve> segments)
            {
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

                    var exploded = new DBObjectCollection();
                    try { p3d.Explode(exploded); }
                    catch (System.Exception) { continue; }
                    finally { p3d.Erase(); }   // выгрузка нужна только ради звеньев

                    foreach (Autodesk.AutoCAD.DatabaseServices.DBObject obj in exploded)
                    {
                        var curve = obj as Curve;
                        if (curve == null) { obj.Dispose(); continue; }

                        bool horizontal = Math.Round(curve.StartPoint.Z, 4) == Math.Round(curve.EndPoint.Z, 4);
                        bool longEnough = horizontal && curve.GetDistanceAtParameter(curve.EndParam) > MinLength;

                        if (longEnough) segments.Add(curve);
                        else curve.Dispose();
                    }
                }
            }

            // Линия из двух точек: пикет и отметка начала и конца полилинии.
            private void EmitProfile(string baseCode, string code, GeoStyle style, Point3d first, Point3d last)
            {
                double s1, s2;
                if (!MseGeometry.TryStationOnAlignment(_alignment, first, out s1)) return;
                if (!MseGeometry.TryStationOnAlignment(_alignment, last, out s2)) return;

                Point3d a, b;
                if (!MseGeometry.TryPointInProfileView(_view, s1, first.Z, out a)) return;
                if (!MseGeometry.TryPointInProfileView(_view, s2, last.Z, out b)) return;

                var line = new AcPolyline();
                line.SetDatabaseDefaults();
                line.AddVertexAt(0, new Point2d(a.X, a.Y), 0, 0, 0);
                line.AddVertexAt(1, new Point2d(b.X, a.Y), 0, 0, 0);   // горизонтально по построению

                var pvStyle = new GeoStyle
                {
                    Layer = SafeName(ProfileLayerPrefix + baseCode),
                    Color = style.Color, Linetype = style.Linetype, Weight = style.Weight
                };

                Append(line, pvStyle, "PV", code);
                _res.ProfileLines++;
            }

            // --------------------------------------------------------------
            //  ОФОРМЛЕНИЕ
            // --------------------------------------------------------------

            /// <summary>Стиль линии коридора (вид «в модели»): его цвет, тип и вес получает новый слой.</summary>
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

                    style.Color = ds.Color;
                    style.Linetype = ds.Linetype;
                    style.Weight = ds.Lineweight;
                }
                catch (System.Exception)
                {
                    // стиль не прочитался — слой получит цвет по умолчанию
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

            private void Append(AcEntity ent, GeoStyle style, string kind, string code)
            {
                ent.LayerId = LayerFor(style);   // цвет, тип и вес — по слою

                ent.XData = new ResultBuffer(
                    new TypedValue((int)DxfCode.ExtendedDataRegAppName, XAppName),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, _key),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, kind),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, string.Empty),
                    new TypedValue((int)DxfCode.ExtendedDataAsciiString, code ?? string.Empty));

                _ms.AppendEntity(ent);
                _tr.AddNewlyCreatedDBObject(ent, true);
            }
        }
    }
}

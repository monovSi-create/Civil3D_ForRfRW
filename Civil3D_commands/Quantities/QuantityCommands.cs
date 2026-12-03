using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;
using XCell = Civil3D_commands.Quantities.XlsxWriter.XCell;
using Table = Autodesk.AutoCAD.DatabaseServices.Table;

[assembly: CommandClass(typeof(Civil3D_commands.Quantities.QuantityCommands))]

namespace Civil3D_commands.Quantities
{
    /// <summary>
    /// Сбор материалов по кодам коридора (quantity / quantityLength / level_N).
    /// MSE_MATERIALS — окно коэффициентов и выдача: подробные таблицы по областям под
    /// профилем, сводная таблица, Excel. MSE_MATERIALSREFRESH — пересчитать все таблицы.
    /// </summary>
    public class QuantityCommands
    {
        [CommandMethod("MSE_MATERIALS")]
        public static void Materials()
        {
            QuantityReactor.Enable();

            Document doc = AcAp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Database db = doc.Database;
            Editor ed = doc.Editor;

            try
            {
                ObjectId corridorId;
                Handle groupHandle;
                bool byStations;

                // Шаг 1: коридор и источник сечений. Пикеты линий выборки добавляются
                // в частоту коридора и коридор перестраивается — отдельной транзакцией,
                // чтобы подсчёт ниже читал уже перестроенные сечения.
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Corridor corridor = CorridorSurfaceCreator.SelectCorridor(tr, CivilApplication.ActiveDocument.CorridorCollection);
                    if (corridor == null) { tr.Commit(); return; }
                    corridorId = corridor.ObjectId;

                    QtySource src;
                    if (!PickSource(tr, db, corridor, out src)) { tr.Commit(); return; }
                    groupHandle = src != null ? src.GroupHandle : new Handle(0);
                    byStations = src != null && src.ByStations;
                    QuantityStore.SaveSource(tr, db, corridor.Handle, groupHandle, byStations);

                    if (src != null)
                    {
                        int added = QuantitySource.EnsureStations(tr, corridor, src);
                        if (added > 0)
                            ed.WriteMessage(MseLoc.F("\nStations of sample lines added to the corridor frequency: {0}; the corridor is rebuilt.", added));
                    }
                    tr.Commit();
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    var corridor = (Corridor)tr.GetObject(corridorId, OpenMode.ForRead);
                    QtySource src = QuantitySource.Resolve(tr, db, groupHandle);
                    if (src != null) src.ByStations = byStations;
                    CorridorQuantities cq = QuantityEngine.Compute(tr, corridor, src);
                    if (cq.IsEmpty)
                    {
                        ed.WriteMessage(MseLoc.F("\nCorridor \"{0}\": no elements with the \"quantity\" code. Add codes to the subassemblies: material, quantity, level_N; the length line - a point with quantityLength and level_N.", cq.CorridorName));
                        tr.Commit();
                        return;
                    }

                    QtyCoefficients k = QuantityStore.LoadCoefficients(tr, db);
                    var dialog = new QuantityDialog();
                    if (!dialog.Show(cq.CorridorName, cq.Materials, k)) { tr.Commit(); return; }
                    QuantityStore.SaveCoefficients(tr, db, k);

                    Report(ed, cq);

                    if (dialog.Detailed) PlaceDetailed(tr, db, ed, cq, k);
                    if (dialog.Summary) PlaceSummary(tr, db, ed, cq, k);

                    // Коэффициенты поменялись — прочие таблицы чертежа должны это увидеть.
                    QuantityTables.Refresh(tr, db, null);

                    tr.Commit();

                    if (dialog.Excel) ExportExcel(ed, cq, k);
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nMaterials: error - {0}", ex.Message));
            }
        }

        [CommandMethod("MSE_MATERIALSREFRESH")]
        public static void RefreshTables()
        {
            QuantityReactor.Enable();

            Document doc = AcAp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                // Новые линии выборки, появившиеся после прошлого подсчёта, — в частоту коридора.
                // Автообновление этого не делает: оно не должно само перестраивать коридор.
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    int added = 0;
                    var done = new HashSet<Handle>();
                    foreach (Handle h in QuantityStore.LoadTables(tr, doc.Database))
                    {
                        QuantityStore.TableTag tag = QuantityStore.ReadTag(
                            Shared.MseHandles.Open<Table>(tr, doc.Database, h, OpenMode.ForRead));
                        if (tag == null || !done.Add(tag.Corridor)) continue;

                        var corridor = Shared.MseHandles.Open<Corridor>(tr, doc.Database, tag.Corridor, OpenMode.ForRead);
                        QtySource src = QuantitySource.Load(tr, doc.Database, tag.Corridor);
                        if (corridor != null && src != null) added += QuantitySource.EnsureStations(tr, corridor, src);
                    }
                    tr.Commit();
                    if (added > 0)
                        doc.Editor.WriteMessage(MseLoc.F("\nStations of sample lines added to the corridor frequency: {0}; the corridor is rebuilt.", added));
                }

                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    int n = QuantityTables.Refresh(tr, doc.Database, null);
                    tr.Commit();
                    doc.Editor.WriteMessage(MseLoc.F("\nMaterial tables updated: {0}.", n));
                }
            }
            catch (System.Exception ex)
            {
                doc.Editor.WriteMessage(MseLoc.F("\nMaterials: error - {0}", ex.Message));
            }
        }

        // ------------------------------------------------------------------

        /// <summary>
        /// Источник сечений: список «сечения коридора» + группы линий выборки трасс коридора.
        /// Подсвечен прошлый выбор для этого коридора, а без него — первая группа линий.
        /// false — отказ. <paramref name="src"/> = null — сечения коридора.
        /// </summary>
        private static bool PickSource(Transaction tr, Database db, Corridor corridor, out QtySource src)
        {
            src = null;
            List<QtySource> groups = QuantitySource.ListGroups(tr, db, corridor);
            if (groups.Count == 0) return true;   // выбирать не из чего — сечения коридора

            // На каждую группу два варианта: длина плоских материалов по точкам quantityLength
            // (вдоль самого элемента) и по пикетам трассы между линиями выборки.
            var items = new List<string> { MseLoc.T("Corridor sections (corridor frequency)") };
            foreach (QtySource g in groups)
            {
                items.Add(MseLoc.F("Sample lines: {0} ({1} lines)", g.Name, g.Stations.Count));
                items.Add(MseLoc.F("Sample lines: {0} ({1} lines), length by alignment stations", g.Name, g.Stations.Count));
            }

            bool lastByStations;
            Handle last = QuantityStore.LoadSource(tr, db, corridor.Handle, out lastByStations);
            int pre = 1;
            if (QuantityStore.HasSource(tr, db, corridor.Handle))
            {
                int i = groups.FindIndex(g => g.GroupHandle == last);
                pre = i >= 0 ? 1 + i * 2 + (lastByStations ? 1 : 0) : 0;
            }

            int pick = AssociativeBreaks.PickListDialog.Show(MseLoc.T("Sections for the quantities"),
                MseLoc.T("Where to take the sections from. Stations of sample lines are added to the corridor frequency."),
                items, pre);
            if (pick < 0) return false;
            if (pick > 0)
            {
                src = groups[(pick - 1) / 2];
                src.ByStations = (pick - 1) % 2 == 1;
            }
            return true;
        }

        private static void Report(Editor ed, CorridorQuantities cq)
        {
            ed.WriteMessage(MseLoc.F("\nCorridor \"{0}\", {1}:", cq.CorridorName, cq.SourceLabel));
            foreach (RegionQuantities r in cq.Regions)
            {
                if (r.OtherAlignment)
                {
                    ed.WriteMessage(MseLoc.F("\n  {0}: another alignment - not counted", r.RegionName));
                    continue;
                }
                if (r.MissingStations > 0)
                    ed.WriteMessage(MseLoc.F("\n  {0}: no corridor section at {1} sample lines - skipped", r.RegionName, r.MissingStations));
                ed.WriteMessage(MseLoc.F("\n  {0}: sections {1}, pairs {2}, materials {3}", r.RegionName, r.Sections, r.Pairs, r.Materials.Count));
                if (r.GuideMissing > 0)
                    ed.WriteMessage(MseLoc.F("; no quantityLength point of the level in {0} pairs - the station difference was used", r.GuideMissing));
                if (r.ShapeFailures > 0)
                    ed.WriteMessage(MseLoc.F("; shapes without a closed outline skipped: {0}", r.ShapeFailures));
            }
        }

        /// <summary>
        /// Подробные таблицы: по одной на область. Есть таблица этой области — переписывается
        /// на месте. Нет — ставится под профиль по заливке области, а без связи коридор–профиль
        /// спрашивается точка.
        /// </summary>
        private static void PlaceDetailed(Transaction tr, Database db, Editor ed, CorridorQuantities cq, QtyCoefficients k)
        {
            int created = 0, updated = 0;
            Table prev = null;   // последняя созданная в этом запуске — следующая встаёт за ней
            foreach (RegionQuantities r in cq.Regions)
            {
                if (r.Raw.Count == 0) continue;
                List<string[]> grid = QuantityTables.DetailedGrid(cq, r, k);

                Table existing = QuantityTables.FindTable(tr, db, QuantityStore.KindDetailed, cq.CorridorHandle, r.RegionGuid);
                if (existing != null)
                {
                    existing.UpgradeOpen();
                    QuantityTables.Fill(existing, grid);
                    updated++;
                    continue;
                }

                Point3d pos;
                ObjectId space = SymbolUtilityServices.GetBlockModelSpaceId(db);
                bool underProfile = QuantityTables.TryPlaceUnderProfile(tr, db, r.RegionGuid, out pos);

                // Таблицы шире своих областей, поэтому от края области они налезали друг на друга.
                // Следующая встаёт правее предыдущей с промежутком — на той же высоте; область
                // под другим видом профиля (другая высота) начинает новый ряд на своём месте.
                if (prev != null && (!underProfile || Math.Abs(pos.Y - prev.Position.Y) < 1e-6))
                {
                    pos = new Point3d(QuantityTables.RightEdge(prev) + QuantityTables.GapBetweenTables, prev.Position.Y, 0.0);
                    space = prev.OwnerId;
                }
                else if (!underProfile)
                {
                    var opt = new PromptPointOptions(MseLoc.F("\nTable of region \"{0}\": upper left corner (Enter - skip): ", r.RegionName))
                    { AllowNone = true };
                    PromptPointResult res = ed.GetPoint(opt);
                    if (res.Status != PromptStatus.OK) continue;
                    pos = res.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                    space = db.CurrentSpaceId;
                }

                prev = QuantityTables.Create(tr, db, space, pos, grid, new QuantityStore.TableTag
                {
                    Kind = QuantityStore.KindDetailed,
                    Corridor = cq.CorridorHandle,
                    Region = r.RegionGuid
                });
                created++;
            }
            ed.WriteMessage(MseLoc.F("\nRegion tables: created {0}, updated {1}.", created, updated));
        }

        /// <summary>Сводная таблица: место задаёт пользователь (модель или лист — текущее пространство).</summary>
        private static void PlaceSummary(Transaction tr, Database db, Editor ed, CorridorQuantities cq, QtyCoefficients k)
        {
            List<string[]> grid = QuantityTables.SummaryGrid(cq, k);

            Table existing = QuantityTables.FindTable(tr, db, QuantityStore.KindSummary, cq.CorridorHandle, Guid.Empty);
            if (existing != null)
            {
                var kw = new PromptKeywordOptions(MseLoc.T("\nThe corridor already has a summary table. Update it or place a new one?"));
                kw.Keywords.Add("Update", MseLoc.T("Update"), MseLoc.T("Update"));
                kw.Keywords.Add("New", MseLoc.T("New"), MseLoc.T("New"));
                kw.Keywords.Default = "Update";
                kw.AllowNone = true;
                PromptResult kr = ed.GetKeywords(kw);
                if (kr.Status == PromptStatus.Cancel) return;
                if (kr.Status == PromptStatus.None || kr.StringResult == "Update")
                {
                    existing.UpgradeOpen();
                    QuantityTables.Fill(existing, grid);
                    ed.WriteMessage(MseLoc.T("\nSummary table updated."));
                    return;
                }
            }

            PromptPointResult res = ed.GetPoint(MseLoc.T("\nSummary table: upper left corner: "));
            if (res.Status != PromptStatus.OK) return;

            QuantityTables.Create(tr, db, db.CurrentSpaceId, res.Value.TransformBy(ed.CurrentUserCoordinateSystem), grid,
                new QuantityStore.TableTag { Kind = QuantityStore.KindSummary, Corridor = cq.CorridorHandle });
            ed.WriteMessage(MseLoc.T("\nSummary table placed."));
        }

        // ------------------------------------------------------------------
        //  Excel
        // ------------------------------------------------------------------

        private static void ExportExcel(Editor ed, CorridorQuantities cq, QtyCoefficients k)
        {
            var opt = new PromptSaveFileOptions(MseLoc.T("Save materials to Excel"))
            {
                Filter = "Excel (*.xlsx)|*.xlsx",
                InitialFileName = SafeFileName(cq.CorridorName) + ".xlsx"
            };
            PromptFileNameResult fr = ed.GetFileNameForSave(opt);
            if (fr.Status != PromptStatus.OK) return;

            string path = fr.StringResult;
            if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) path += ".xlsx";

            try
            {
                BuildWorkbook(cq, k).Save(path);
                ed.WriteMessage(MseLoc.F("\nExcel file saved: {0}", path));
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nExcel file not saved ({0}). Is it open in Excel?", ex.Message));
            }
        }

        /// <summary>Книга: лист сводки, лист на каждую область, лист коэффициентов.</summary>
        public static XlsxWriter BuildWorkbook(CorridorQuantities cq, QtyCoefficients k)
        {
            var book = new XlsxWriter();

            var summary = new List<XCell[]>
            {
                new[] { XCell.S(MseLoc.F("{0}: materials summary ({1})", cq.CorridorName, cq.SourceLabel), true) },
                new[] { XCell.S(MseLoc.T("Material"), true), XCell.S(MseLoc.T("Unit"), true), XCell.S(MseLoc.T("Quantity"), true) }
            };
            foreach (QtyMaterial m in cq.Materials)
                summary.Add(new[] { XCell.S(m.Name), XCell.S(m.Unit), XCell.N(Math.Round(QuantityEngine.Total(cq, m, k), 2)) });
            book.AddSheet(MseLoc.T("Summary"), summary);

            foreach (RegionQuantities r in cq.Regions)
            {
                if (r.Raw.Count == 0) continue;
                var mats = r.Materials.Values.OrderBy(m => m.Kind).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                var rows = new List<XCell[]>
                {
                    new[] { XCell.S(MseLoc.F("{0} - {1} (st. {2}-{3})", cq.CorridorName, r.RegionName,
                        AssociativeBreaks.BreakOverlay.FormatStation(r.Start), AssociativeBreaks.BreakOverlay.FormatStation(r.End)), true) }
                };

                var head = new List<XCell> { XCell.S(MseLoc.T("Level"), true) };
                head.AddRange(mats.Select(m => XCell.S(m.Name + ", " + m.Unit, true)));
                rows.Add(head.ToArray());

                foreach (int level in r.Levels)
                {
                    var row = new List<XCell> { XCell.S(level == 0 ? MseLoc.T("no level") : MseLoc.F("Level {0}", level)) };
                    foreach (QtyMaterial m in mats)
                    {
                        double v = QuantityEngine.Value(r, m, level, k);
                        row.Add(v > 0 ? XCell.N(Math.Round(v, 2)) : XCell.S(""));
                    }
                    rows.Add(row.ToArray());
                }

                var total = new List<XCell> { XCell.S(MseLoc.T("Total"), true) };
                total.AddRange(mats.Select(m => XCell.N(Math.Round(QuantityEngine.Total(r, m, k), 2), true)));
                rows.Add(total.ToArray());

                book.AddSheet(r.RegionName, rows);
            }

            var coef = new List<XCell[]>
            {
                new[] { XCell.S(MseLoc.T("Material"), true), XCell.S(MseLoc.T("Unit"), true),
                        XCell.S(MseLoc.T("Cross coefficient"), true), XCell.S(MseLoc.T("Along coefficient"), true) }
            };
            foreach (QtyMaterial m in cq.Materials)
                coef.Add(new[]
                {
                    XCell.S(m.Name), XCell.S(m.Unit),
                    m.Kind == QtyKind.Area ? XCell.N(k.Cross(m.Name)) : XCell.S("-"),
                    m.Kind == QtyKind.Volume ? XCell.S("-") : XCell.N(k.Along(m.Name))
                });
            book.AddSheet(MseLoc.T("Coefficients"), coef);

            return book;
        }

        private static string SafeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }
    }

    /// <summary>
    /// Обновление таблиц при изменении коридора. Сам ничего не меняет в событии
    /// ObjectModified — только запоминает коридор; пересчёт идёт в Idle, когда команд нет,
    /// под блокировкой документа. Таблицы — не коридоры, так что своя правка цикла не даёт.
    /// </summary>
    public static class QuantityReactor
    {
        private static bool _enabled;
        private static readonly HashSet<Database> Attached = new HashSet<Database>();
        private static readonly Dictionary<Database, HashSet<Handle>> Dirty = new Dictionary<Database, HashSet<Handle>>();
        private static bool _idleHooked;
        private static bool _busy;

        /// <summary>Идемпотентно: из Initialize и из каждой команды модуля.</summary>
        public static void Enable()
        {
            if (!_enabled)
            {
                _enabled = true;
                AcAp.DocumentManager.DocumentCreated += (s, e) => Attach(e.Document);
                AcAp.DocumentManager.DocumentToBeDestroyed += (s, e) => Detach(e.Document);
            }
            foreach (Document d in AcAp.DocumentManager) Attach(d);
        }

        private static void Attach(Document doc)
        {
            if (doc == null || Attached.Contains(doc.Database)) return;
            Attached.Add(doc.Database);
            doc.Database.ObjectModified += OnObjectModified;
        }

        private static void Detach(Document doc)
        {
            if (doc == null || !Attached.Contains(doc.Database)) return;
            doc.Database.ObjectModified -= OnObjectModified;
            Attached.Remove(doc.Database);
            Dirty.Remove(doc.Database);
        }

        private static void OnObjectModified(object sender, ObjectEventArgs e)
        {
            if (_busy) return;
            try
            {
                if (!(e.DBObject is Corridor)) return;
                var db = e.DBObject.Database;
                if (db == null) return;

                HashSet<Handle> set;
                if (!Dirty.TryGetValue(db, out set)) Dirty[db] = set = new HashSet<Handle>();
                set.Add(e.DBObject.Handle);

                if (!_idleHooked) { AcAp.Idle += OnIdle; _idleHooked = true; }
            }
            catch (System.Exception) { }
        }

        private static void OnIdle(object sender, EventArgs e)
        {
            if (_busy) return;
            if (Dirty.Count == 0) { AcAp.Idle -= OnIdle; _idleHooked = false; return; }

            foreach (Database db in Dirty.Keys.ToList())
            {
                Document doc = AcAp.DocumentManager.GetDocument(db);
                if (doc == null) { Dirty.Remove(db); continue; }

                // Пока идёт команда (в том числе перестроение коридора), ждём следующего Idle.
                if (!string.IsNullOrEmpty(doc.CommandInProgress)) return;

                HashSet<Handle> corridors = Dirty[db];
                Dirty.Remove(db);

                _busy = true;
                try
                {
                    using (doc.LockDocument())
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        QuantityTables.Refresh(tr, db, corridors);
                        tr.Commit();
                    }
                }
                catch (System.Exception) { }
                finally { _busy = false; }
            }
        }
    }
}

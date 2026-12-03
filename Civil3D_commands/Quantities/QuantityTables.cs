using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.AssociativeBreaks;
using Civil3D_commands.Shared;
using AcEntity = Autodesk.AutoCAD.DatabaseServices.Entity;
using Table = Autodesk.AutoCAD.DatabaseServices.Table;

namespace Civil3D_commands.Quantities
{
    /// <summary>
    /// Таблицы AutoCAD с количествами. Таблица — производная от модели (коридор +
    /// коэффициенты в чертеже): при обновлении она переписывается целиком, а положение
    /// остаётся тем, куда её сдвинул пользователь.
    /// </summary>
    public static class QuantityTables
    {
        public const double TextHeight = 2.5;
        /// <summary>Отступ таблицы области вниз от низа вида профиля, ед. чертежа.</summary>
        public const double BelowViewGap = 10.0;

        private const double RowHeight = TextHeight * 2.4;
        private const double CharWidth = TextHeight * 0.85;
        private const double CellPad = TextHeight * 2.0;

        // ------------------------------------------------------------------
        //  Содержимое
        // ------------------------------------------------------------------

        private static string Num(double v) => v.ToString("F2", CultureInfo.CurrentCulture);

        private static string LevelName(int level) =>
            level == 0 ? MseLoc.T("no level") : MseLoc.F("Level {0}", level);

        /// <summary>Сетка подробной таблицы области: строка 0 — заголовок.</summary>
        public static List<string[]> DetailedGrid(CorridorQuantities c, RegionQuantities r, QtyCoefficients k)
        {
            var mats = r.Materials.Values.OrderBy(m => m.Kind)
                        .ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var grid = new List<string[]>();
            int cols = Math.Max(1, mats.Count) + 1;

            var title = new string[cols];
            title[0] = MseLoc.F("{0} - {1} (st. {2}-{3})", c.CorridorName, r.RegionName,
                                BreakOverlay.FormatStation(r.Start), BreakOverlay.FormatStation(r.End));
            grid.Add(title);

            if (mats.Count == 0)
            {
                grid.Add(new[] { MseLoc.T("Level"), MseLoc.T("No elements with the quantity code") });
                return grid;
            }

            var head = new string[cols]; head[0] = MseLoc.T("Level");
            var unit = new string[cols]; unit[0] = "";
            for (int i = 0; i < mats.Count; i++) { head[i + 1] = mats[i].Name; unit[i + 1] = mats[i].Unit; }
            grid.Add(head);
            grid.Add(unit);

            foreach (int level in r.Levels)
            {
                var row = new string[cols]; row[0] = LevelName(level);
                for (int i = 0; i < mats.Count; i++)
                {
                    double v = QuantityEngine.Value(r, mats[i], level, k);
                    row[i + 1] = v > 0 ? Num(v) : "";
                }
                grid.Add(row);
            }

            var total = new string[cols]; total[0] = MseLoc.T("Total");
            for (int i = 0; i < mats.Count; i++) total[i + 1] = Num(QuantityEngine.Total(r, mats[i], k));
            grid.Add(total);
            return grid;
        }

        /// <summary>Сетка сводной таблицы коридора: материал — строка.</summary>
        public static List<string[]> SummaryGrid(CorridorQuantities c, QtyCoefficients k)
        {
            var grid = new List<string[]>
            {
                new[] { MseLoc.F("{0}: materials summary ({1})", c.CorridorName, c.SourceLabel), "", "" },
                new[] { MseLoc.T("Material"), MseLoc.T("Unit"), MseLoc.T("Quantity") }
            };
            foreach (QtyMaterial m in c.Materials)
                grid.Add(new[] { m.Name, m.Unit, Num(QuantityEngine.Total(c, m, k)) });
            if (grid.Count == 2) grid.Add(new[] { MseLoc.T("No elements with the quantity code"), "", "" });
            return grid;
        }

        /// <summary>Переписать таблицу по сетке: размер, тексты, высота 2.5, ширины по содержимому.</summary>
        public static void Fill(Table table, List<string[]> grid)
        {
            int rows = grid.Count;
            int cols = grid.Max(r => r.Length);

            // Объединённый заголовок мешает смене размера — снимаем и объединяем заново.
            try
            {
                if (table.Rows.Count > 0 && table.Columns.Count > 1)
                    table.UnmergeCells(CellRange.Create(table, 0, 0, 0, table.Columns.Count - 1));
            }
            catch (System.Exception) { }

            table.SetSize(rows, cols);

            var widths = new double[cols];
            for (int r = 0; r < rows; r++)
            {
                table.Rows[r].Height = RowHeight;
                for (int c = 0; c < cols; c++)
                {
                    string text = c < grid[r].Length ? (grid[r][c] ?? "") : "";
                    Cell cell = table.Cells[r, c];
                    cell.TextString = text;
                    cell.TextHeight = TextHeight;
                    cell.Alignment = (c == 0 || r <= 1) ? CellAlignment.MiddleLeft : CellAlignment.MiddleCenter;
                    if (r > 0) widths[c] = Math.Max(widths[c], text.Length * CharWidth + CellPad);
                }
            }

            // Заголовок не раздувает первый столбец: он объединён на всю ширину.
            double titleWidth = (grid[0][0] ?? "").Length * CharWidth + CellPad;
            double sum = widths.Sum();
            if (titleWidth > sum) widths[cols - 1] += titleWidth - sum;

            for (int c = 0; c < cols; c++) table.Columns[c].Width = Math.Max(widths[c], TextHeight * 6);

            if (cols > 1) table.MergeCells(CellRange.Create(table, 0, 0, 0, cols - 1));
            table.GenerateLayout();
        }

        /// <summary>Промежуток между подробными таблицами, создаваемыми друг за другом.</summary>
        public const double GapBetweenTables = 5.0;

        /// <summary>Правый край таблицы (габарит, а без него — точка вставки + ширина).</summary>
        public static double RightEdge(Table table)
        {
            try { return table.GeometricExtents.MaxPoint.X; }
            catch (System.Exception) { return table.Position.X + table.Width; }
        }

        /// <summary>Новая таблица в указанном пространстве; помечается и вносится в реестр.</summary>
        public static Table Create(Transaction tr, Database db, ObjectId spaceId, Point3d position,
                                   List<string[]> grid, QuantityStore.TableTag tag)
        {
            var table = new Table();
            table.SetDatabaseDefaults(db);
            table.TableStyle = db.Tablestyle;
            table.Position = position;

            var space = (BlockTableRecord)tr.GetObject(spaceId, OpenMode.ForWrite);
            space.AppendEntity(table);
            tr.AddNewlyCreatedDBObject(table, true);

            Fill(table, grid);
            QuantityStore.Tag(tr, db, table, tag);
            QuantityStore.RegisterTable(tr, db, table.Handle);
            return table;
        }

        // ------------------------------------------------------------------
        //  Поиск существующих таблиц
        // ------------------------------------------------------------------

        public static Table FindTable(Transaction tr, Database db, string kind, Handle corridor, Guid region)
        {
            foreach (Handle h in QuantityStore.LoadTables(tr, db))
            {
                var t = MseHandles.Open<Table>(tr, db, h, OpenMode.ForRead);
                QuantityStore.TableTag tag = QuantityStore.ReadTag(t);
                if (tag == null || tag.Kind != kind || tag.Corridor != corridor) continue;
                if (kind == QuantityStore.KindDetailed && tag.Region != region) continue;
                return t;
            }
            return null;
        }

        // ------------------------------------------------------------------
        //  Место под профилем
        // ------------------------------------------------------------------

        /// <summary>
        /// Верхний левый угол таблицы области: X — левый край заливки этой области в виде
        /// профиля (оформление связи коридор–профиль, XData с Guid области), Y — на
        /// <see cref="BelowViewGap"/> ниже низа вида. false — заливки нет (связи нет).
        /// </summary>
        public static bool TryPlaceUnderProfile(Transaction tr, Database db, Guid region, out Point3d position)
        {
            position = Point3d.Origin;
            if (region == Guid.Empty) return false;

            List<BreakLink> links;
            try { links = BreakLinkStore.LoadAll(db); }
            catch (System.Exception) { return false; }

            var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
            foreach (ObjectId id in ms)
            {
                if (!id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Hatch)))) continue;

                var hatch = tr.GetObject(id, OpenMode.ForRead) as Hatch;
                if (hatch == null || BreakOverlay.GetOverlayRegionId(hatch) != region) continue;

                Guid? linkId = BreakOverlay.GetOverlayLinkId(hatch);
                BreakLink link = linkId.HasValue ? links.FirstOrDefault(l => l.Id == linkId.Value) : null;
                if (link == null) continue;

                var pv = MseHandles.Open<ProfileView>(tr, db, link.ProfileViewHandle, OpenMode.ForRead);
                if (pv == null) continue;

                try
                {
                    Extents3d he = hatch.GeometricExtents;
                    Extents3d ve = ((AcEntity)pv).GeometricExtents;
                    position = new Point3d(he.MinPoint.X, ve.MinPoint.Y - BelowViewGap, 0.0);
                    return true;
                }
                catch (System.Exception) { }
            }
            return false;
        }

        // ------------------------------------------------------------------
        //  Обновление
        // ------------------------------------------------------------------

        /// <summary>
        /// Пересчитать и переписать зарегистрированные таблицы. <paramref name="onlyCorridors"/> —
        /// только таблицы этих коридоров (null — все). Стёртые таблицы уходят из реестра.
        /// Таблица области, которой больше нет, остаётся с пометкой в заголовке.
        /// </summary>
        public static int Refresh(Transaction tr, Database db, ICollection<Handle> onlyCorridors)
        {
            List<Handle> handles = QuantityStore.LoadTables(tr, db);
            var alive = new List<Handle>();
            var cache = new Dictionary<Handle, CorridorQuantities>();
            QtyCoefficients k = QuantityStore.LoadCoefficients(tr, db);
            int updated = 0;

            foreach (Handle h in handles)
            {
                var table = MseHandles.Open<Table>(tr, db, h, OpenMode.ForRead);
                QuantityStore.TableTag tag = QuantityStore.ReadTag(table);
                if (table == null || table.IsErased || tag == null) continue;
                alive.Add(h);

                if (onlyCorridors != null && !onlyCorridors.Contains(tag.Corridor)) continue;

                CorridorQuantities cq;
                if (!cache.TryGetValue(tag.Corridor, out cq))
                {
                    var corridor = MseHandles.Open<Corridor>(tr, db, tag.Corridor, OpenMode.ForRead);
                    QtySource src = corridor != null
                        ? QuantitySource.Load(tr, db, tag.Corridor)
                        : null;
                    cq = corridor != null ? QuantityEngine.Compute(tr, corridor, src) : null;
                    cache[tag.Corridor] = cq;
                }
                if (cq == null) continue;

                List<string[]> grid;
                if (tag.Kind == QuantityStore.KindSummary)
                    grid = SummaryGrid(cq, k);
                else
                {
                    RegionQuantities r = cq.Regions.FirstOrDefault(x => x.RegionGuid == tag.Region);
                    if (r == null)
                    {
                        grid = new List<string[]> { new[] { MseLoc.F("{0}: the region of this table no longer exists", cq.CorridorName) } };
                    }
                    else grid = DetailedGrid(cq, r, k);
                }

                try
                {
                    table.UpgradeOpen();
                    Fill(table, grid);
                    updated++;
                }
                catch (System.Exception)
                {
                    // Таблица на заблокированном слое и т. п. — остальные обновляем.
                }
            }

            if (alive.Count != handles.Count) QuantityStore.SaveTables(tr, db, alive);
            return updated;
        }
    }
}

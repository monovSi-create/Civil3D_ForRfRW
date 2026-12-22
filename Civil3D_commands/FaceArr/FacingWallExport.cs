using System;
using System.Collections.Generic;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Civil3D_commands.Shared;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
using Exception = System.Exception;
using ObjectId = Autodesk.AutoCAD.DatabaseServices.ObjectId;

[assembly: CommandClass(typeof(Civil3D_commands.FaceArr.FacingWallExportCommands))]

namespace Civil3D_commands.FaceArr
{
    /// <summary>
    /// MSE_FacingExport3d — вынести выбранные представления многовидовых блоков
    /// облицовки (например «3D вид МБ-1») в отдельный чертёж.
    ///
    /// Порядок: контроллер облицовки -> по каждому многовидовому блоку стены
    /// выбор его представления -> существующий DWG или новый (папка и имя).
    /// Источник не меняется. Определение блока копируется глубоким клонированием
    /// (слои, типы линий, вложенные блоки приезжают вместе с ним), а в модель
    /// целевого чертежа ставится по одной вставке, чтобы результат был виден.
    /// Одноимённое определение в целевом чертеже заменяется — повторное
    /// извлечение обновляет прежнее.
    /// </summary>
    public class FacingWallExportCommands
    {
        [CommandMethod("MSE_FacingExport3d")]
        public static void Export3d()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            // 1. Контроллер облицовки.
            ObjectId controllerId = FacingWallCommands.SelectController(doc);
            if (controllerId.IsNull) return;

            // 2. Какие многовидовые блоки есть в стене.
            FacingWallDefinition def;
            List<string> mvNames = new List<string>();
            var views = new List<KeyValuePair<string, string>>();   // MV -> выбранный 2D-блок

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                def = FacingWallController.Load(controllerId, tr);
                if (def == null)
                {
                    tr.Commit();
                    ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                    return;
                }

                AddName(mvNames, def.MvBlockDefName);
                AddName(mvNames, def.HalfMvBlockDefName);
                foreach (string n in def.CustomMvBlockNames()) AddName(mvNames, n);

                List<string> inDrawing = FacingWallBuilder.GetMvBlockNames(db, tr);
                mvNames.RemoveAll(n => !inDrawing.Exists(
                    x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)));

                // 3. По каждому блоку — представление для извлечения.
                foreach (string mv in mvNames)
                {
                    List<string> names = FacingWallBuilder.GetViewBlockNames(db, tr, mv);
                    if (names.Count == 0)
                    {
                        ed.WriteMessage(
                            MseLoc.T("\nThe definition \"{0}\" has no ordinary blocks - nothing to extract."), mv);
                        continue;
                    }

                    // Диалог — модальный и не должен держать открытую транзакцию.
                    views.Add(new KeyValuePair<string, string>(mv, null));
                }

                tr.Commit();
            }

            if (views.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo multi-view blocks of this facing were found in the drawing."));
                return;
            }

            var picked = new List<KeyValuePair<string, string>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, string> v in views)
            {
                List<string> names;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    names = FacingWallBuilder.GetViewBlockNames(db, tr, v.Key);
                    tr.Commit();
                }

                string view = SelectFromList(
                    MseLoc.F("View to extract - \"{0}\" (Cancel - skip)", v.Key),
                    names, PreferredView(names));

                if (view == null)
                {
                    ed.WriteMessage(MseLoc.T("\nSkipped: {0}"), v.Key);
                    continue;
                }

                picked.Add(new KeyValuePair<string, string>(v.Key, view));
                seen.Add(view);
            }

            if (seen.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo views selected - nothing to extract."));
                return;
            }

            var blockNames = new List<string>(seen);
            blockNames.Sort(StringComparer.OrdinalIgnoreCase);

            // 4. Куда: существующий чертёж или новый.
            string path;
            bool isNew;
            if (!AskTarget(doc, out path, out isNew)) return;

            // 5. Копирование.
            try
            {
                var viewByMv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, string> p0 in picked) viewByMv[p0.Key] = p0.Value;

                int count = CopyViews(doc, db, def, viewByMv, blockNames, path, isNew);

                foreach (KeyValuePair<string, string> p in picked)
                    ed.WriteMessage(MseLoc.T("\n  {0}  ->  {1}"), p.Key, p.Value);

                ed.WriteMessage(MseLoc.T("\nBlock instances placed: {0}. File: {1}"), count, path);
            }
            catch (Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nExtraction error: {0}", ex.Message));
            }
        }

        // -----------------------------------------------------------------
        //  Цель: существующий чертёж или новый
        // -----------------------------------------------------------------
        private static bool AskTarget(Document doc, out string path, out bool isNew)
        {
            path = null;
            isNew = false;

            Editor ed = doc.Editor;

            // Ключевые слова: латиницей только глобальное имя, Default — тоже
            // глобальным (см. CLAUDE.md).
            var kw = new PromptKeywordOptions(MseLoc.T("\nTarget drawing"));
            kw.Keywords.Add("Existing", MseLoc.T("Existing"), MseLoc.T("Existing"));
            kw.Keywords.Add("New", MseLoc.T("New"), MseLoc.T("New"));
            kw.Keywords.Default = "Existing";
            kw.AllowNone = true;

            PromptResult kr = ed.GetKeywords(kw);
            if (kr.Status != PromptStatus.OK && kr.Status != PromptStatus.None) return false;

            isNew = kr.Status == PromptStatus.OK && kr.StringResult == "New";

            if (!isNew)
            {
                using (var dlg = new System.Windows.Forms.OpenFileDialog())
                {
                    dlg.Title = MseLoc.T("Select the target drawing");
                    dlg.Filter = "DWG (*.dwg)|*.dwg";
                    dlg.CheckFileExists = true;

                    if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return false;
                    path = dlg.FileName;
                    return true;
                }
            }

            string folder;
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = MseLoc.T("Folder for the new drawing");
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return false;
                folder = dlg.SelectedPath;
            }

            var no = new PromptStringOptions(MseLoc.T("\nName of the new drawing"))
            {
                DefaultValue = "MSE_3D_views",
                UseDefaultValue = true,
                AllowSpaces = true
            };
            PromptResult nr = ed.GetString(no);
            if (nr.Status != PromptStatus.OK) return false;

            string name = nr.StringResult.Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (name.Length == 0) return false;
            if (!name.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)) name += ".dwg";

            path = Path.Combine(folder, name);

            if (File.Exists(path))
            {
                var ow = new PromptKeywordOptions(
                    MseLoc.F("\nFile \"{0}\" already exists. Overwrite", name));
                ow.Keywords.Add("Yes", MseLoc.T("Yes"), MseLoc.T("Yes"));
                ow.Keywords.Add("No", MseLoc.T("No"), MseLoc.T("No"));
                ow.Keywords.Default = "No";
                PromptResult or = ed.GetKeywords(ow);
                if (or.Status != PromptStatus.OK || or.StringResult != "Yes") return false;
            }

            return true;
        }

        // -----------------------------------------------------------------
        //  Копирование определений блоков и расстановка вставок
        // -----------------------------------------------------------------
        private static int CopyViews(
            Document srcDoc, Database src, FacingWallDefinition def,
            Dictionary<string, string> viewByMv, List<string> blockNames, string path, bool isNew)
        {
            // Целевой чертёж уже открыт в Civil 3D: работаем с ним самим и не
            // сохраняем — чужой открытый файл записывать нельзя.
            int skipped;
            List<Placement> places = CollectPlacements(src, def, viewByMv, out skipped);
            if (places.Count == 0)
                throw new InvalidOperationException(
                    MseLoc.T("No multi-view blocks of the selected definitions were found in the wall rows."));
            if (skipped > 0)
                srcDoc.Editor.WriteMessage(MseLoc.T("\nBlocks without a selected view (skipped): {0}"), skipped);

            Document open = FindOpenDocument(path);

            using (srcDoc.LockDocument())
            {
                if (open != null)
                {
                    using (open.LockDocument())
                    {
                        int n = CopyInto(src, open.Database, blockNames, places);
                        open.Editor.WriteMessage(
                            MseLoc.T("\nViews added to the open drawing. Save it yourself."));
                        return n;
                    }
                }

                using (var dst = new Database(isNew, true))
                {
                    if (!isNew)
                    {
                        dst.ReadDwgFile(path, FileShare.ReadWrite, true, "");
                        dst.CloseInput(true);
                    }

                    int n = CopyInto(src, dst, blockNames, places);

                    if (isNew) dst.SaveAs(path, DwgVersion.Current);
                    else dst.SaveAs(path, dst.OriginalFileVersion);

                    return n;
                }
            }
        }

        private static int CopyInto(
            Database src, Database dst, List<string> blockNames, List<Placement> places)
        {
            var ids = new ObjectIdCollection();

            using (Transaction tr = src.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(src.BlockTableId, OpenMode.ForRead);
                foreach (string n in blockNames)
                {
                    if (!bt.Has(n))
                        throw new InvalidOperationException(
                            MseLoc.F("Block '{0}' not found in the drawing", n));
                    ids.Add(bt[n]);
                }
                tr.Commit();
            }

            var map = new IdMapping();
            src.WblockCloneObjects(ids, dst.BlockTableId, map,
                DuplicateRecordCloning.Replace, false);

            // Вставки в тех же координатах, с тем же поворотом и масштабом,
            // что у многовидовых блоков стены.
            int placed = 0;
            using (Transaction tr = dst.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(dst.BlockTableId, OpenMode.ForRead);
                var ms = (BlockTableRecord)tr.GetObject(
                    bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                foreach (Placement p in places)
                {
                    if (!bt.Has(p.ViewBlock)) continue;

                    var br = new BlockReference(p.Location, bt[p.ViewBlock]);
                    br.Normal = p.Normal;
                    br.Rotation = p.Rotation;
                    br.ScaleFactors = p.Scale;
                    ms.AppendEntity(br);
                    tr.AddNewlyCreatedDBObject(br, true);
                    placed++;
                }

                tr.Commit();
            }

            return placed;
        }

        private class Placement
        {
            public string ViewBlock;
            public Point3d Location;
            public Vector3d Normal;
            public double Rotation;
            public Scale3d Scale;
        }

        /// <summary>
        /// Все многовидовые блоки стены (по спискам связей рядов) с выбранным для
        /// их определения 2D-блоком: куда и как их ставить в целевом чертеже.
        /// </summary>
        private static List<Placement> CollectPlacements(
            Database db, FacingWallDefinition def,
            Dictionary<string, string> viewByMv, out int skipped)
        {
            var list = new List<Placement>();
            skipped = 0;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var defNames = new Dictionary<ObjectId, string>();

                foreach (FacingWallRowDefinition row in def.Rows)
                {
                    if (row == null || row.BlockIds == null) continue;

                    foreach (ObjectId id in row.BlockIds)
                    {
                        if (id.IsNull || !id.IsValid || id.IsErased) continue;

                        var mv = tr.GetObject(id, OpenMode.ForRead)
                                 as Autodesk.Aec.DatabaseServices.MultiViewBlockReference;
                        if (mv == null) continue;

                        string mvName;
                        if (!defNames.TryGetValue(mv.BlockDefId, out mvName))
                        {
                            var d = tr.GetObject(mv.BlockDefId, OpenMode.ForRead)
                                    as Autodesk.Aec.DatabaseServices.MultiViewBlockDefinition;
                            mvName = d != null ? d.Name : null;
                            defNames[mv.BlockDefId] = mvName;
                        }

                        string view;
                        if (mvName == null || !viewByMv.TryGetValue(mvName, out view))
                        {
                            skipped++;   // для его определения представление не выбрано
                            continue;
                        }

                        Scale3d sc = mv.Scale;
                        list.Add(new Placement
                        {
                            ViewBlock = view,
                            Location = mv.Location,
                            Normal = mv.Normal,
                            Rotation = mv.Rotation,
                            Scale = sc
                        });
                    }
                }

                tr.Commit();
            }

            return list;
        }

        private static Document FindOpenDocument(string path)
        {
            string full = Path.GetFullPath(path);
            foreach (Document d in AcApp.DocumentManager)
            {
                try
                {
                    if (string.Equals(Path.GetFullPath(d.Name), full,
                            StringComparison.OrdinalIgnoreCase))
                        return d;
                }
                catch (Exception)
                {
                    // безымянный чертёж — не он
                }
            }
            return null;
        }

        // -----------------------------------------------------------------
        //  Мелочи
        // -----------------------------------------------------------------
        private static void AddName(List<string> list, string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (!list.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                list.Add(name);
        }

        /// <summary>Объёмное представление по имени («3д», «3d»); иначе первое в списке.</summary>
        private static string PreferredView(List<string> names)
        {
            foreach (string n in names)
            {
                string l = n.ToLowerInvariant();
                if (l.Contains("3д") || l.Contains("3d")) return n;
            }
            return names.Count > 0 ? names[0] : null;
        }

        private static string SelectFromList(string title, List<string> names, string preselect)
        {
            return FacingWallCommands.SelectFromListUI(title, names, preselect);
        }
    }
}

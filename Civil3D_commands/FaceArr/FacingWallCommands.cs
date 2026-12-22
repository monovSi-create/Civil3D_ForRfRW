using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.Shared;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
// Entity и ObjectId есть и в AutoCAD-, и в Civil-пространстве имён — снимаем неоднозначность.
using Entity = Autodesk.AutoCAD.DatabaseServices.Entity;
using ObjectId = Autodesk.AutoCAD.DatabaseServices.ObjectId;

[assembly: CommandClass(typeof(Civil3D_commands.FaceArr.FacingWallCommands))]

namespace Civil3D_commands.FaceArr
{
    /// <summary>
    /// Только команды AutoCAD и диалог с пользователем.
    /// Генерация массива, MVBlock, грипсы и хранение — не здесь.
    /// </summary>
    public class FacingWallCommands
    {
        // =================================================================
        //  СОЗДАНИЕ
        // =================================================================
        [CommandMethod("MSE_FacingCreate")]
        public static void CreateFacingWall()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            FacingWallGrips.Enable();

            // 1. Вид профиля. Трасса определяется через него, отдельно не спрашиваем.
            var pvOpts = new PromptEntityOptions(MseLoc.T("\nSelect a profile view: "));
            pvOpts.SetRejectMessage(MseLoc.T("\nA profile view (ProfileView) is required."));
            pvOpts.AddAllowedClass(typeof(ProfileView), true);

            PromptEntityResult pvRes = ed.GetEntity(pvOpts);
            if (pvRes.Status != PromptStatus.OK) return;

            ObjectId profileViewId = pvRes.ObjectId;
            ObjectId alignmentId;
            double stationStart, stationEnd;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var pv = (ProfileView)tr.GetObject(profileViewId, OpenMode.ForRead);
                alignmentId = pv.AlignmentId;

                var alignment = tr.GetObject(alignmentId, OpenMode.ForRead) as Alignment;
                if (alignment == null)
                {
                    ed.WriteMessage(MseLoc.T("\nThe profile view has no alignment defined."));
                    return;
                }

                stationStart = Math.Max(pv.StationStart, alignment.StartingStation);
                stationEnd = Math.Min(pv.StationEnd, alignment.EndingStation);

                tr.Commit();
            }

            if (stationEnd - stationStart <= 0.0)
            {
                ed.WriteMessage(MseLoc.T("\nThe profile view range does not intersect the alignment."));
                return;
            }

            // 2. Отметка низа стены: вручную или снятая с профиля.
            //    Связь с профилем после этого не сохраняется — только число.
            double baseElevation;
            if (!AskBaseElevation(ed, db, stationStart, stationEnd, out baseElevation)) return;

            // 3. Многовидовой блок.
            List<string> mvNames;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                mvNames = FacingWallBuilder.GetMvBlockNames(db, tr);
                tr.Commit();
            }

            if (mvNames.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo multi-view block definitions in the drawing."));
                return;
            }

            string mvName = SelectMvBlockUI(mvNames);
            if (mvName == null) { ed.WriteMessage(MseLoc.T("\nCancelled.")); return; }

            // 3a. Половинчатый блок. Необязателен: без него перевязка нечётных
            //     рядов остаётся пустой, как было раньше.
            string halfName = SelectFromListUI(
                MseLoc.T("Half block (Cancel - no halves)"), mvNames, null);

            if (halfName == null)
                ed.WriteMessage(MseLoc.T("\nHalf block not set - row edges will be stepped."));

            // 4. Параметры массива.
            double blockWidth = AskDouble(ed, MseLoc.T("Block width along the alignment"), 0.405);
            double blockHeight = AskDouble(ed, MseLoc.T("Block height (row step)"), 0.2);
            int rowCount = AskInt(ed, MseLoc.T("Number of rows"), 5);
            double faceOffset = AskDouble(ed, MseLoc.T("Offset from the alignment to the face"), 0.0, true);
            double scale = AskDouble(ed, MseLoc.T("Block scale"), 1.0);

            if (blockWidth <= 0.0 || blockHeight <= 0.0 || rowCount <= 0)
            {
                ed.WriteMessage(MseLoc.T("\nInvalid array parameters."));
                return;
            }

            var def = new FacingWallDefinition
            {
                AlignmentId = alignmentId,
                ProfileViewId = profileViewId,
                MvBlockDefName = mvName,
                HalfMvBlockDefName = halfName,
                FaceOffset = faceOffset,
                BaseElevation = baseElevation,
                BlockWidth = blockWidth,
                BlockHeight = blockHeight,
                Scale = scale,

                // Область раскладки: якорь и дальняя граница. Дальше их двигают
                // перпендикулярными маркерами в плане.
                LayoutStartStation = stationStart,
                LayoutEndStation = stationEnd
            };

            for (int i = 0; i < rowCount; i++)
                def.Rows.Add(new FacingWallRowDefinition { RowIndex = i });

            // Изначально все ряды на всю область; дальше их уточняют в профиле.
            def.ResetRowsToLayout();

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Point3d position = ControllerPosition(tr, profileViewId);

                    ObjectId controllerId =
                        FacingWallController.CreateArray(db, tr, def, position);

                    tr.Commit();

                    int total = 0;
                    foreach (FacingWallRowDefinition row in def.Rows)
                        total += row.BlockIds.Count;

                    ed.WriteMessage(
                        MseLoc.T("\nArray created. Rows: {0}, blocks: {1}. Controller: {2}"),
                        def.RowCount, total, controllerId.Handle);
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nBuild error: {0}", ex.Message));
                return;
            }

            ed.Regen();
        }

        // =================================================================
        //  ПЕРЕСТРОЕНИЕ ОДНОГО РЯДА
        // =================================================================
        [CommandMethod("MSE_FacingRebuild")]
        public static void RebuildRow()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Editor ed = doc.Editor;
            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            int rowCount;
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                rowCount = def != null ? def.RowCount : 0;
                tr.Commit();
            }

            if (rowCount == 0)
            {
                ed.WriteMessage(MseLoc.T("\nThe controller has no rows."));
                return;
            }

            var opts = new PromptIntegerOptions(
                MseLoc.F("\nRow number (0..{0}): ", (rowCount - 1)))
            {
                LowerLimit = 0,
                UpperLimit = rowCount - 1,
                DefaultValue = 0,
                AllowNone = false
            };

            PromptIntegerResult res = ed.GetInteger(opts);
            if (res.Status != PromptStatus.OK) return;

            try
            {
                FacingWallController.RebuildRow(controllerId, res.Value);
                ed.WriteMessage(MseLoc.T("\nRow {0} rebuilt."), res.Value);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nRebuild error: {0}", ex.Message));
            }

            ed.Regen();
        }

        // =================================================================
        //  ПОЛНОЕ ПЕРЕСТРОЕНИЕ
        // =================================================================
        [CommandMethod("MSE_FacingRebuildAll")]
        public static void RebuildAll()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Editor ed = doc.Editor;
            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            try
            {
                FacingWallController.RebuildAll(controllerId);
                ed.WriteMessage(MseLoc.T("\nArray fully rebuilt."));
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nRebuild error: {0}", ex.Message));
            }

            ed.Regen();
        }

        // =================================================================
        //  УДАЛЕНИЕ
        // =================================================================
        [CommandMethod("MSE_FacingDelete")]
        public static void DeleteArray()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Editor ed = doc.Editor;
            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            try
            {
                FacingWallController.Delete(controllerId);
                ed.WriteMessage(MseLoc.T("\nArray deleted."));
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nDelete error: {0}", ex.Message));
            }

            ed.Regen();
        }

        // =================================================================
        //  РЕДАКТИРОВАНИЕ МАССИВА
        //
        //  Одно место для всего, что меняют уже после создания: определения
        //  блоков (целый, половинчатый, заменители), их длины, количество
        //  рядов и отметка низа. Прежняя FACINGWALLBLOCKS умела только первое
        //  и потому удалена — здесь она вся целиком.
        //
        //  Правки копятся в памяти и применяются ОДНИМ перестроением на
        //  выходе: BuildAll стирает проекции Civil и пересоздаёт все блоки,
        //  делать это после каждого ответа незачем. Побочный полезный
        //  эффект — выход по Esc не оставляет массив на полпути.
        // =================================================================
        [CommandMethod("MSE_FacingEdit")]
        public static void EditArray()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            FacingWallDefinition def;
            List<string> mvNames;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                def = FacingWallController.Load(controllerId, tr);
                mvNames = FacingWallBuilder.GetMvBlockNames(db, tr);
                tr.Commit();
            }

            if (def == null)
            {
                ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                return;
            }

            // Ряды, снятые сверху. Их блоки живут в чертеже до самого
            // применения: вернуть количество обратно — обычное дело, и тогда
            // ряд возвращается со своими объектами, а не строится заново.
            var removed = new List<FacingWallRowDefinition>();
            bool changed = false;

            while (true)
            {
                PrintArrayState(ed, def);

                // Глобальные имена латиницей, подписи русские — иначе ключевое
                // слово не вводится при английской раскладке. Default задаётся
                // ГЛОБАЛЬНЫМ именем: русское бросает eInvalidInput до показа.
                var opts = new PromptKeywordOptions(MseLoc.T("\nWhat to change"));
                opts.Keywords.Add("Whole", MseLoc.T("Whole"), MseLoc.T("Whole"));
                opts.Keywords.Add("Half", MseLoc.T("Half"), MseLoc.T("Half"));
                opts.Keywords.Add("Custom", MseLoc.T("Custom"), MseLoc.T("Custom"));
                opts.Keywords.Add("Rows", MseLoc.T("Rows"), MseLoc.T("Rows"));
                opts.Keywords.Add("Elevation", MseLoc.T("Elevation"), MseLoc.T("Elevation"));
                opts.Keywords.Add("Setback", MseLoc.T("Setback"), MseLoc.T("Setback"));
                opts.Keywords.Add("Direction", MseLoc.T("Direction"), MseLoc.T("Direction"));
                opts.Keywords.Add("Profiles", MseLoc.T("Profiles"), MseLoc.T("Profiles"));
                opts.Keywords.Add("Apply", MseLoc.T("Apply"), MseLoc.T("Apply"));
                opts.Keywords.Default = "Apply";
                opts.AllowNone = true;

                PromptResult res = ed.GetKeywords(opts);
                if (res.Status != PromptStatus.OK)
                {
                    ed.WriteMessage(MseLoc.T("\nCancelled, the array is unchanged."));
                    return;
                }

                if (res.StringResult == "Apply") break;

                switch (res.StringResult)
                {
                    case "Whole":
                        if (ChangeMvBlock(ed, db, def, mvNames, true)) changed = true;
                        break;

                    case "Half":
                        if (ChangeMvBlock(ed, db, def, mvNames, false)) changed = true;
                        break;

                    case "Custom":
                        if (ChangeCustomBlock(ed, db, def, mvNames)) changed = true;
                        break;

                    case "Rows":
                        if (ChangeRowCount(ed, def, removed)) changed = true;
                        break;

                    case "Elevation":
                        if (ChangeBaseElevation(ed, db, def)) changed = true;
                        break;

                    case "Setback":
                        if (ChangeSetback(ed, def)) changed = true;
                        break;

                    case "Direction":
                        if (ChangeDirection(ed, def)) changed = true;
                        break;

                    case "Profiles":
                        if (ChangeProfiles(ed, db, def)) changed = true;
                        break;
                }
            }

            if (!changed)
            {
                ed.WriteMessage(MseLoc.T("\nNothing changed."));
                return;
            }

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    // Снятые ряды: их блоки, проекции и отрезок-ручку стирает
                    // только эта команда — BuildAll о них уже не знает.
                    foreach (FacingWallRowDefinition row in removed)
                    {
                        if (row == null) continue;

                        FacingWallBuilder.EraseAll(tr, row.BlockIds);
                        FacingWallBuilder.EraseAll(tr, row.ProjectionIds);
                        FacingWallProjection.EraseGripLine(tr, row);
                    }

                    FacingWallController.BuildAll(tr, db, controllerId, def);
                    FacingWallController.Save(controllerId, def, tr);
                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nRebuild error: {0}", ex.Message));
                return;
            }

            int total = 0;
            foreach (FacingWallRowDefinition row in def.Rows)
                if (row != null && row.BlockIds != null) total += row.BlockIds.Count;

            ed.WriteMessage(MseLoc.T("\nArray rebuilt. Rows: {0}, blocks: {1}."),
                def.RowCount, total);

            // Проекции Civil ассоциативны, а блоки только что созданы заново.
            if (def.ProjectionMode == FacingWallProjectionMode.MvBlock)
                ed.WriteMessage(
                    MseLoc.T("\nMode \"multi-view\": projections were erased together with the old blocks, restore them with MSE_FacingProject."));

            ed.Regen();
        }

        /// <summary>Что сейчас в массиве — печатается перед каждым вопросом.</summary>
        private static void PrintArrayState(Editor ed, FacingWallDefinition def)
        {
            bool flat = def.ProjectionMode == FacingWallProjectionMode.Block2d;

            ed.WriteMessage(MseLoc.T("\n\n--- Facing array ---"));
            ed.WriteMessage(MseLoc.T("\nWhole block ................. {0}, length {1:F3}{2}"),
                def.MvBlockDefName ?? MseLoc.T("not set"), def.BlockWidth,
                flat ? MseLoc.F(", flat \"{0}\"", (def.ViewBlockName ?? MseLoc.T("auto"))) : "");
            ed.WriteMessage(MseLoc.T("\nHalf block .................. {0}, length {1:F3}{2}{3}"),
                def.HalfMvBlockDefName ?? MseLoc.T("not set"), def.HalfWidth(),
                def.HalfBlockWidth <= 0.0 ? MseLoc.T(" (half a cell)") : "",
                flat ? MseLoc.F(", flat \"{0}\"", (def.HalfViewBlockName ?? MseLoc.T("auto"))) : "");

            foreach (string custom in def.CustomMvBlockNames())
                ed.WriteMessage(MseLoc.T("\nReplacement ................. {0}, length {1:F3}{2}"),
                    custom, CustomWidth(def, custom),
                    flat ? MseLoc.F(", flat \"{0}\"", (def.GetCustomViewBlock(custom) ?? MseLoc.T("auto"))) : "");

            ed.WriteMessage(MseLoc.T("\nRows ........................ {0}"), def.RowCount);
            ed.WriteMessage(MseLoc.T("\nBottom / top elevation ...... {0:F3} / {1:F3}"),
                def.BaseElevation, def.BaseElevation + def.RowCount * def.BlockHeight);
            ed.WriteMessage(MseLoc.T("\nLayout direction ............ {0} ({1:F3} -> {2:F3})"),
                def.LayoutForward() ? MseLoc.T("along the stationing") : MseLoc.T("against the stationing"),
                def.LayoutStartStation, def.LayoutEndStation);

            int gapCount = 0;
            int manualGaps = 0;

            foreach (FacingWallRowDefinition row in def.Rows)
            {
                if (row == null || row.Gaps == null) continue;

                gapCount += row.Gaps.Count;
                foreach (FacingWallRowGap gap in row.Gaps)
                    if (gap != null && gap.Manual) manualGaps++;
            }

            ed.WriteMessage(MseLoc.T("\nGaps ........................ {0} (manual: {1})"),
                gapCount, manualGaps);
            ed.WriteMessage(MseLoc.T("\nDisplay on profile .......... {0}"),
                ModeLabel(def.ProjectionMode));
        }

        /// <summary>
        /// Длина, с которой стоят замены этого определения. Их может быть
        /// несколько с разной длиной — тогда берём первую попавшуюся: в
        /// редакторе она служит только значением по умолчанию.
        /// </summary>
        private static double CustomWidth(FacingWallDefinition def, string mvName)
        {
            foreach (FacingWallRowDefinition row in def.Rows)
            {
                if (row == null || row.Overrides == null) continue;

                foreach (FacingWallBlockOverride ov in row.Overrides)
                    if (ov != null && string.Equals(
                            ov.MvBlockDefName, mvName, StringComparison.OrdinalIgnoreCase))
                        return ov.Width;
            }

            return def.BlockWidth;
        }

        /// <summary>
        /// Сменить определение целого или половинчатого блока. Возвращает,
        /// изменилось ли что-нибудь на самом деле: перестраивать массив
        /// из-за повторного выбора того же блока незачем.
        /// </summary>
        private static bool ChangeMvBlock(
            Editor ed, Database db, FacingWallDefinition def,
            List<string> mvNames, bool whole)
        {
            if (mvNames == null || mvNames.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo multi-view block definitions in the drawing."));
                return false;
            }

            string currentMv = whole ? def.MvBlockDefName : def.HalfMvBlockDefName;
            string currentView = whole ? def.ViewBlockName : def.HalfViewBlockName;

            string picked = SelectFromListUI(
                whole ? MseLoc.T("Whole block") : MseLoc.T("Half block"), mvNames, currentMv);

            if (picked == null) { ed.WriteMessage(MseLoc.T("\nCancelled.")); return false; }

            bool sameMv = string.Equals(picked, currentMv, StringComparison.OrdinalIgnoreCase);

            string viewBlock = null;
            if (def.ProjectionMode == FacingWallProjectionMode.Block2d)
                viewBlock = AskViewBlock(
                    ed, db,
                    whole ? MseLoc.T("Flat block for the profile view - whole") : MseLoc.T("Flat block for the profile view - half"),
                    picked, sameMv ? currentView : null);

            // Определение не менялось и плоский блок не выбран — оставляем как было.
            // Сменилось определение — прежний плоский блок принадлежал другому
            // MVBlock и должен уйти, даже если нового не выбрали.
            string newView = (sameMv && viewBlock == null) ? currentView : viewBlock;

            // Длина: у нового определения она своя, у прежнего может остаться
            // прежней. Предлагаем текущую — Enter оставляет как было.
            double currentWidth = whole ? def.BlockWidth : def.HalfWidth();
            double newWidth = AskDouble(ed,
                whole ? MseLoc.T("Whole block length") : MseLoc.T("Half block length"), currentWidth);

            if (newWidth <= 0.0)
            {
                ed.WriteMessage(MseLoc.T("\nThe length must be positive, the previous one is kept."));
                newWidth = currentWidth;
            }

            if (!whole && newWidth > def.HalfStep() + 1e-9)
            {
                // Ячейка сетки — BlockWidth/2, и половинка шире неё налезла бы
                // на соседний целый блок. Саму сетку не трогаем: на ней держатся
                // ручки, перевязка и привязка замен к пикетам.
                ed.WriteMessage(
                    MseLoc.T("\nA half cannot be longer than half a cell ({0:F3}) - shortened to it."), def.HalfStep());
                newWidth = def.HalfStep();
            }

            bool result =
                !sameMv ||
                !string.Equals(newView, currentView, StringComparison.OrdinalIgnoreCase) ||
                Math.Abs(newWidth - currentWidth) > 1e-9;

            if (whole)
            {
                def.MvBlockDefName = picked;
                def.ViewBlockName = newView;
                def.BlockWidth = newWidth;
            }
            else
            {
                def.HalfMvBlockDefName = picked;
                def.HalfViewBlockName = newView;

                // Ровно половина ячейки хранится как «не задано»: так массив
                // продолжает следовать за шириной целого блока, если её меняют.
                def.HalfBlockWidth =
                    Math.Abs(newWidth - def.HalfStep()) < 1e-9 ? 0.0 : newWidth;
            }

            if (result)
                ed.WriteMessage(MseLoc.T("\n{0} block: \"{1}\", length {2:F3}{3}."),
                    whole ? MseLoc.T("Whole") : MseLoc.T("Half"), picked, newWidth,
                    newView == null ? "" : MseLoc.F(", flat \"{0}\"", newView));
            else
                ed.WriteMessage(MseLoc.T("\nBlock unchanged."));

            return result;
        }

        /// <summary>
        /// Заменители (MSE_FacingReplace): определение, его длина и плоское
        /// представление. Правка идёт ПО ОПРЕДЕЛЕНИЮ и разом по всем местам,
        /// где оно стоит: замена привязана к месту на трассе, и перебирать
        /// их поштучно в командной строке было бы мучением.
        /// </summary>
        private static bool ChangeCustomBlock(
            Editor ed, Database db, FacingWallDefinition def, List<string> mvNames)
        {
            List<string> customNames = def.CustomMvBlockNames();

            if (customNames.Count == 0)
            {
                ed.WriteMessage(
                    MseLoc.T("\nNo replaced blocks in the array. Replacements are placed by the command MSE_FacingReplace."));
                return false;
            }

            string target = customNames.Count == 1
                ? customNames[0]
                : SelectFromListUI(MseLoc.T("Which replacement to edit"), customNames, null);

            if (target == null) { ed.WriteMessage(MseLoc.T("\nCancelled.")); return false; }

            double currentWidth = CustomWidth(def, target);
            string currentView = def.GetCustomViewBlock(target);

            string picked = SelectFromListUI(
                MseLoc.F("Definition instead of \"{0}\"", target), mvNames, target);

            if (picked == null) { ed.WriteMessage(MseLoc.T("\nCancelled.")); return false; }

            bool sameMv = string.Equals(picked, target, StringComparison.OrdinalIgnoreCase);

            double newWidth = AskDouble(ed, MseLoc.T("Replacement block length"), currentWidth);
            if (newWidth <= 0.0)
            {
                ed.WriteMessage(MseLoc.T("\nThe length must be positive, the previous one is kept."));
                newWidth = currentWidth;
            }

            string viewBlock = null;
            if (def.ProjectionMode == FacingWallProjectionMode.Block2d)
                viewBlock = AskViewBlock(
                    ed, db, MseLoc.F("Flat block for the profile view - replacement \"{0}\"", picked),
                    picked, sameMv ? currentView : null);

            string newView = (sameMv && viewBlock == null) ? currentView : viewBlock;

            bool result =
                !sameMv ||
                Math.Abs(newWidth - currentWidth) > 1e-9 ||
                !string.Equals(newView, currentView, StringComparison.OrdinalIgnoreCase);

            if (!result)
            {
                ed.WriteMessage(MseLoc.T("\nReplacement unchanged."));
                return false;
            }

            int touched = 0;

            foreach (FacingWallRowDefinition row in def.Rows)
            {
                if (row == null || row.Overrides == null) continue;

                foreach (FacingWallBlockOverride ov in row.Overrides)
                {
                    if (ov == null) continue;
                    if (!string.Equals(ov.MvBlockDefName, target,
                                       StringComparison.OrdinalIgnoreCase)) continue;

                    ov.MvBlockDefName = picked;
                    ov.Width = newWidth;
                    touched++;
                }
            }

            // Прежнее определение больше нигде не стоит — его плоский блок
            // в записи не нужен, иначе карта копила бы мусор.
            if (!sameMv) def.SetCustomViewBlock(target, null);
            def.SetCustomViewBlock(picked, newView);

                ed.WriteMessage(MseLoc.T("\nReplacement: \"{0}\", length {1:F3}{2}. Places: {3}."),
                picked, newWidth,
                newView == null ? "" : MseLoc.F(", flat \"{0}\"", newView), touched);

            return true;
        }

        /// <summary>
        /// Изменить количество рядов. Ряды снимаются и добавляются СВЕРХУ:
        /// номер ряда задаёт его отметку (BaseElevation + RowIndex*BlockHeight)
        /// и фазу перевязки, поэтому нумерация обязана оставаться сплошной
        /// от нуля.
        /// </summary>
        private static bool ChangeRowCount(
            Editor ed, FacingWallDefinition def, List<FacingWallRowDefinition> removed)
        {
            int current = def.RowCount;
            int wanted = AskInt(ed, MseLoc.T("Number of rows"), current);

            if (wanted <= 0)
            {
                ed.WriteMessage(MseLoc.T("\nThere must be at least one row."));
                return false;
            }

            if (wanted == current) return false;

            while (def.RowCount > wanted)
            {
                FacingWallRowDefinition top = TopRow(def);
                if (top == null) break;

                def.Rows.Remove(top);
                removed.Add(top);
            }

            while (def.RowCount < wanted)
            {
                FacingWallRowDefinition top = TopRow(def);
                int index = top == null ? 0 : top.RowIndex + 1;

                // Ряд этого номера могли снять в этом же сеансе — возвращаем его
                // вместе со связями, иначе его блоки остались бы в чертеже ничьими.
                FacingWallRowDefinition back =
                    removed.Find(r => r != null && r.RowIndex == index);

                if (back != null)
                {
                    removed.Remove(back);
                }
                else
                {
                    // Новый ряд занимает всю область раскладки; подрезать его
                    // отдельно — дело профильных ручек.
                    back = new FacingWallRowDefinition
                    {
                        RowIndex = index,
                        StartStation = def.LayoutStartStation,
                        EndStation = def.LayoutEndStation
                    };
                }

                def.Rows.Add(back);
            }

                ed.WriteMessage(MseLoc.T("\nRows: {0} -> {1}, wall top {2:F3}."),
                current, def.RowCount,
                def.BaseElevation + def.RowCount * def.BlockHeight);

            return true;
        }

        /// <summary>
        /// Сменить направление раскладки: по ходу пикетажа или против него.
        ///
        /// Физически стена остаётся на месте — меняется край, с которого
        /// начинают ложиться блоки. Видно это по половинке: она переезжает
        /// на противоположный конец ряда, потому что сетка перевязки теперь
        /// отсчитывается от другого края. Ради этого всё и делается: половинку
        /// обычно хотят с определённой стороны.
        /// </summary>
        private static bool ChangeDirection(Editor ed, FacingWallDefinition def)
        {
            bool forward = def.LayoutForward();

            var opts = new PromptKeywordOptions(
                MseLoc.F("\nLayout direction (currently {0})", forward ? MseLoc.T("along the stationing") : MseLoc.T("against the stationing")));

            // Латиницей только глобальное имя: второй и третий параметры обязаны
            // быть тем самым русским словом, которое показано пользователю.
            opts.Keywords.Add("Forward", MseLoc.T("Forward"), MseLoc.T("Forward"));
            opts.Keywords.Add("Back", MseLoc.T("Backward"), MseLoc.T("Backward"));
            opts.Keywords.Default = forward ? "Forward" : "Back";   // глобальное имя
            opts.AllowNone = true;

            PromptResult res = ed.GetKeywords(opts);
            if (res.Status != PromptStatus.OK) return false;

            bool wanted = res.StringResult == "Forward";
            if (wanted == forward)
            {
                ed.WriteMessage(MseLoc.T("\nDirection unchanged."));
                return false;
            }

            def.ReverseLayout();

            ed.WriteMessage(
                MseLoc.T("\nThe layout runs {0}; anchor {1:F3}, far boundary {2:F3}.\nHalf blocks moved to the other end of the rows."),
                wanted ? MseLoc.T("along the stationing") : MseLoc.T("against the stationing"),
                def.LayoutStartStation, def.LayoutEndStation);

            return true;
        }

        /// <summary>
        /// Профили подрезки: заменить верхний, заменить нижний или снять оба.
        ///
        /// Сама подрезка здесь не выполняется — только запоминаются профили.
        /// Считает по ним MSE_FacingByProfile, и разделение намеренное: сменить
        /// профиль и пересчитать стену — разные решения, и второе бывает
        /// дорогим на длинной стене.
        /// </summary>
        private static bool ChangeProfiles(Editor ed, Database db, FacingWallDefinition def)
        {
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ed.WriteMessage(
                    MseLoc.T("\nCurrently: top \"{0}\", bottom \"{1}\"."),
                    ProfileName(tr, def.TopProfileId), ProfileName(tr, def.BottomProfileId));
                tr.Commit();
            }

            var opts = new PromptKeywordOptions(MseLoc.T("\nWhich profile"));
            opts.Keywords.Add("Top", MseLoc.T("Top"), MseLoc.T("Top"));
            opts.Keywords.Add("Bottom", MseLoc.T("Bottom"), MseLoc.T("Bottom"));
            opts.Keywords.Add("Clear", MseLoc.T("Clear"), MseLoc.T("Clear"));
            opts.Keywords.Default = "Top";   // глобальное имя
            opts.AllowNone = true;

            PromptResult res = ed.GetKeywords(opts);
            if (res.Status != PromptStatus.OK) return false;

            if (res.StringResult == "Clear")
            {
                if (!def.HasProfiles())
                {
                    ed.WriteMessage(MseLoc.T("\nThe profiles are already not set."));
                    return false;
                }

                def.TopProfileId = ObjectId.Null;
                def.BottomProfileId = ObjectId.Null;

                ed.WriteMessage(
                    MseLoc.T("\nProfiles cleared. The breaks they placed remain until the next MSE_FacingByProfile - the wall does not recalculate itself."));
                return true;
            }

            bool top = res.StringResult == "Top";

            ObjectId id;
            if (!AskProfile(ed, top ? MseLoc.T("\nTOP profile - the wall must stay below it") : MseLoc.T("\nBOTTOM profile - the wall must stay above it"), out id))
                return false;

            if (top) def.TopProfileId = id;
            else def.BottomProfileId = id;

            ed.WriteMessage(
                MseLoc.T("\nProfile {0} {1}. Recalculate the wall: MSE_FacingByProfile."),
                top ? MseLoc.T("top") : MseLoc.T("bottom"), id.IsNull ? MseLoc.T("cleared") : MseLoc.T("set"));

            return true;
        }

        /// <summary>Самый верхний ряд — у него наибольший номер.</summary>
        private static FacingWallRowDefinition TopRow(FacingWallDefinition def)
        {
            FacingWallRowDefinition top = null;

            foreach (FacingWallRowDefinition row in def.Rows)
            {
                if (row == null) continue;
                if (top == null || row.RowIndex > top.RowIndex) top = row;
            }

            return top;
        }

        /// <summary>
        /// Сменить отметку низа. Спрашивается тем же диалогом, что и при
        /// создании: числом или снятием минимума с профиля в границах раскладки.
        /// </summary>
        private static bool ChangeBaseElevation(
            Editor ed, Database db, FacingWallDefinition def)
        {
            double current = def.BaseElevation;
            double elevation;

            if (!AskBaseElevation(
                    ed, db, def.LayoutLowStation(), def.LayoutHighStation(), out elevation))
            {
                ed.WriteMessage(MseLoc.T("\nElevation unchanged."));
                return false;
            }

            if (Math.Abs(elevation - current) < 1e-9)
            {
                ed.WriteMessage(MseLoc.T("\nElevation unchanged."));
                return false;
            }

            def.BaseElevation = elevation;

                ed.WriteMessage(MseLoc.T("\nBottom elevation: {0:F3} -> {1:F3}."), current, elevation);
            return true;
        }

        /// <summary>
        /// Каким 2D-блоком показывать это определение на виде профиля.
        /// null — «подобрать самому»: вид спереди, а если такого назначения
        /// в определении нет, первый блок состава.
        /// </summary>
        private static string AskViewBlock(
            Editor ed, Database db, string title, string mvName, string current)
        {
            List<string> names;
            string preferred;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                names = FacingWallBuilder.GetViewBlockNames(db, tr, mvName);
                preferred = FacingWallBuilder.GetProfileViewBlockName(db, tr, mvName);
                tr.Commit();
            }

            if (names.Count == 0)
            {
                ed.WriteMessage(
                    MseLoc.T("\nThe definition \"{0}\" has no ordinary blocks - there is nothing to show it with in the profile view."), mvName);
                return null;
            }

            return SelectFromListUI(title, names, current ?? preferred);
        }

        // =================================================================
        //  ПОДРЕЗКА РЯДОВ ПОД ПРОФИЛЬ
        //
        //  Стена выстраивается ступенями между своей отметкой низа и выбранным
        //  профилем: ряд обрывается на последнем блоке, который целиком помещается
        //  ПОД профилем, не коснувшись его контуром.
        //
        //  Ряды считаются от границ раскладки, а не от нынешней своей длины.
        //  Иначе команда умела бы только укорачивать: второй запуск давал бы
        //  не тот же результат, что первый, а ряд, обнулённый низким профилем,
        //  было бы нечем вернуть. Плата за это — профильные уточнения рядов,
        //  сделанные ручками, командой сбрасываются.
        //
        //  Связь с профилем НЕ сохраняется: профиль изменили — команду надо
        //  выполнить заново. Ассоциативность здесь означала бы реактор,
        //  как в ProfCorrLink, и это отдельная задача.
        // =================================================================
        /// <summary>
        /// Отскок — горизонтальный уступ каждого ряда относительно нижнего.
        /// Нижний ряд стоит на нуле, каждый следующий отступает ещё на эту
        /// величину, и стена получает наклон.
        ///
        /// Знак не проверяется: смещение отмеряет сам Alignment по нормали,
        /// и куда у него положительная сторона — свойство трассы, а не наше.
        /// Наклонило не туда — задайте отрицательный отскок.
        /// </summary>
        private static bool ChangeSetback(Editor ed, FacingWallDefinition def)
        {
            ed.WriteMessage(
                MseLoc.T("\nSetback now: {0:F3} (top row offset: {1:F3})."),
                def.RowSetback,
                def.RowSetback * Math.Max(def.RowCount - 1, 0));

            var opts = new PromptDoubleOptions(
                MseLoc.T("\nSetback per row (0 - vertical wall, negative - lean the other way)"))
            {
                DefaultValue = def.RowSetback,
                UseDefaultValue = true,
                AllowNegative = true,
                AllowZero = true
            };

            PromptDoubleResult res = ed.GetDouble(opts);
            if (res.Status != PromptStatus.OK) return false;

            if (Math.Abs(res.Value - def.RowSetback) < 1e-9) return false;

            def.RowSetback = res.Value;
            return true;
        }

        // =================================================================
        //  ТАБЛИЧКИ СЛЕВА ОТ ВИДА ПРОФИЛЯ
        // =================================================================

        /// <summary>
        /// Построить (или обновить) две таблички: сколько блоков в каждом ряду
        /// и сколько всего по каждому наименованию.
        ///
        /// Заведённые однажды, дальше они обновляются сами при каждом
        /// перестроении массива — см. FacingWallController.BuildAll.
        /// </summary>
        [CommandMethod("MSE_FacingTable")]
        public static void BuildTables()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            var opts = new PromptKeywordOptions(MseLoc.T("\nTables"));
            opts.Keywords.Add("Build", MseLoc.T("Build"), MseLoc.T("Build"));
            opts.Keywords.Add("Delete", MseLoc.T("Delete"), MseLoc.T("Delete"));
            opts.Keywords.Default = "Build";   // глобальное имя, не подпись
            opts.AllowNone = true;

            PromptResult res = ed.GetKeywords(opts);
            if (res.Status != PromptStatus.OK) return;

            bool remove = res.StringResult == "Delete";
            bool done = false;
            int total = 0;

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                    if (def == null)
                    {
                        ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                        tr.Commit();
                        return;
                    }

                    if (remove)
                    {
                        FacingWallTables.Erase(tr, def);
                        done = true;
                    }
                    else
                    {
                        var alignment = tr.GetObject(def.AlignmentId, OpenMode.ForRead) as Alignment;
                        total = FacingWallTables.CountBlocks(def, alignment).Total;
                        done = FacingWallTables.Rebuild(tr, db, def);
                    }

                    FacingWallController.Save(controllerId, def, tr);
                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nTable build error: {0}", ex.Message));
                return;
            }

            if (remove)
                ed.WriteMessage(MseLoc.T("\nTables deleted."));
            else if (done)
                ed.WriteMessage(
                    MseLoc.T("\nTables built to the left of the profile view. Total blocks: {0}.\nFrom now on they update by themselves on every array rebuild."), total);
            else
                ed.WriteMessage(
                    MseLoc.T("\nTables not built: the profile view was not found or is not drawn yet.\nShow the view on screen and repeat the command."));

            ed.Regen();
        }

        // =================================================================
        //  РАЗРЫВ В РЯДУ
        //
        //  Нужен, когда стена идёт «горбами»: верхние ряды существуют только
        //  над возвышениями. Разрыв НЕ режет ряд на два самостоятельных —
        //  сетка перевязки идёт сквозь него, и блоки за разрывом стоят на тех
        //  же швах, на которых стояли бы без него.
        // =================================================================

        [CommandMethod("MSE_FacingGap")]
        public static void EditRowGaps()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            var opts = new PromptKeywordOptions(MseLoc.T("\nGap in a row"));
            opts.Keywords.Add("Add", MseLoc.T("Add"), MseLoc.T("Add"));
            opts.Keywords.Add("Clear", MseLoc.T("Clear"), MseLoc.T("Clear"));
            opts.Keywords.Default = "Add";   // глобальное имя, не подпись
            opts.AllowNone = true;

            PromptResult modeRes = ed.GetKeywords(opts);
            if (modeRes.Status != PromptStatus.OK) return;
            bool clear = modeRes.StringResult == "Clear";

            // Какие ряды трогаем. «Все» — обычный случай: провал рельефа
            // проходит стену насквозь.
            int rowIndex;
            if (!AskRowIndex(ed, out rowIndex)) return;

            double from = 0.0, to = 0.0;

            if (!clear)
            {
                Point3d p1, p2;
                if (!AskPoint(ed, MseLoc.T("\nGap start (in the profile view or in plan)"), out p1)) return;
                if (!AskPoint(ed, MseLoc.T("\nGap end"), out p2)) return;

                if (!ToStations(doc, controllerId, p1, p2, out from, out to))
                {
                    ed.WriteMessage(
                        MseLoc.T("\nThe points are neither in the profile view nor on the alignment - gap not created.\nClick inside the profile view grid or near the alignment in plan."));
                    return;
                }

                if (Math.Abs(to - from) < 1e-6)
                {
                    ed.WriteMessage(MseLoc.T("\nZero gap length - nothing changed."));
                    return;
                }

                ed.WriteMessage(MseLoc.T("\nGap {0:F3} .. {1:F3}."), Math.Min(from, to), Math.Max(from, to));
            }

            int touched = 0;

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                    if (def == null)
                    {
                        ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                        tr.Commit();
                        return;
                    }

                    foreach (FacingWallRowDefinition row in def.Rows)
                    {
                        if (row == null) continue;
                        if (rowIndex >= 0 && row.RowIndex != rowIndex) continue;

                        if (clear)
                        {
                            if (row.Gaps.Count == 0) continue;

                            // Отрезки-ручки стираются вместе с разрывами:
                            // иначе в чертеже остались бы ручки, которым нечем
                            // управлять.
                            FacingWallProjection.EraseGapLines(tr, row);
                            row.Gaps.Clear();
                        }
                        else
                        {
                            // Границы — на швы перевязки: край стены обязан
                            // совпасть с краем блока, иначе блок, наполовину
                            // заехавший в разрыв, пропадёт целиком, и стена
                            // оборвётся не там, где провёл пользователь.
                            row.Gaps.Add(new FacingWallRowGap
                            {
                                Start = FacingWallBuilder.SnapToSeam(def, from),
                                End = FacingWallBuilder.SnapToSeam(def, to),
                                Manual = true   // расчёт по профилям его не сотрёт
                            });

                            // Лёг вплотную к соседнему — значит это один разрыв.
                            FacingWallBuilder.NormalizeGaps(row);
                        }

                        touched++;
                    }

                    if (touched > 0)
                    {
                        FacingWallController.BuildAll(tr, db, controllerId, def);
                        FacingWallController.Save(controllerId, def, tr);
                    }

                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nGap edit error: {0}", ex.Message));
                return;
            }

            ed.WriteMessage(clear ? MseLoc.F("\nGaps removed in rows: {0}.", touched) : MseLoc.F("\nGap added in rows: {0}.", touched));

            if (touched == 0)
                ed.WriteMessage(MseLoc.T("\nNo suitable rows found - check the row number."));

            ed.Regen();
        }

        /// <summary>Номер ряда или −1 для «всех». Ряды нумеруются с нуля снизу.</summary>
        private static bool AskRowIndex(Editor ed, out int rowIndex)
        {
            rowIndex = -1;

            var opts = new PromptIntegerOptions(
                MseLoc.T("\nRow number (0 - bottom)"))
            {
                AllowNegative = false,
                AllowZero = true,
                DefaultValue = 0,
                UseDefaultValue = true
            };
            opts.Keywords.Add("All", MseLoc.T("All"), MseLoc.T("All"));
            opts.AppendKeywordsToMessage = true;

            PromptIntegerResult res = ed.GetInteger(opts);

            if (res.Status == PromptStatus.Keyword && res.StringResult == "All")
            {
                rowIndex = -1;
                return true;
            }

            if (res.Status != PromptStatus.OK) return false;

            rowIndex = res.Value;
            return true;
        }

        private static bool AskPoint(Editor ed, string message, out Point3d point)
        {
            point = Point3d.Origin;

            PromptPointResult res = ed.GetPoint(message);
            if (res.Status != PromptStatus.OK) return false;

            point = res.Value;
            return true;
        }

        /// <summary>
        /// Две точки → два пикета. Точку сначала пробуем в виде профиля, затем
        /// сносим на трассу: так разрыв задаётся откуда удобнее, тем же приёмом,
        /// что и разрыв коридора в MSE_CREATEBREAK.
        /// </summary>
        private static bool ToStations(
            Document doc, ObjectId controllerId, Point3d p1, Point3d p2,
            out double from, out double to)
        {
            from = 0.0;
            to = 0.0;

            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                if (def == null) { tr.Commit(); return false; }

                var pv = tr.GetObject(def.ProfileViewId, OpenMode.ForRead) as ProfileView;
                var al = tr.GetObject(def.AlignmentId, OpenMode.ForRead) as Alignment;

                bool ok = ToStation(pv, al, p1, out from) && ToStation(pv, al, p2, out to);

                tr.Commit();
                return ok;
            }
        }

        private static bool ToStation(ProfileView pv, Alignment al, Point3d point, out double station)
        {
            if (MseGeometry.TryStationInProfileView(pv, point, out station)) return true;
            return MseGeometry.TryStationOnAlignment(al, point, out station);
        }

        [CommandMethod("MSE_FacingByProfile")]
        public static void FitRowsToProfile()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            // Профили, с которыми стену подрезали в прошлый раз. Теперь они
            // хранятся у неё самой: подрезка — не разовая операция, профиль
            // правят и стену пересчитывают, и выбирать оба заново после каждой
            // правки значит превращать уточнение в обряд.
            ObjectId topId = ObjectId.Null;
            ObjectId bottomId = ObjectId.Null;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                FacingWallDefinition stored = FacingWallController.Load(controllerId, tr);
                if (stored != null)
                {
                    topId = Alive(stored.TopProfileId);
                    bottomId = Alive(stored.BottomProfileId);
                }
                tr.Commit();
            }

            bool reuse = false;

            if (!topId.IsNull || !bottomId.IsNull)
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    ed.WriteMessage(
                        MseLoc.T("\nProfiles remembered: top \"{0}\", bottom \"{1}\"."),
                        ProfileName(tr, topId), ProfileName(tr, bottomId));
                    tr.Commit();
                }

                var kw = new PromptKeywordOptions(MseLoc.T("\nProfiles"));
                kw.Keywords.Add("Keep", MseLoc.T("Keep"), MseLoc.T("Keep"));
                kw.Keywords.Add("Pick", MseLoc.T("Pick"), MseLoc.T("Pick"));
                kw.Keywords.Default = "Keep";   // глобальное имя, не подпись
                kw.AllowNone = true;

                PromptResult kwRes = ed.GetKeywords(kw);
                if (kwRes.Status != PromptStatus.OK) return;
                reuse = kwRes.StringResult != "Pick";
            }

            if (!reuse)
            {
                // Профилей два, и оба необязательны: стену подрезает верхний,
                // а нижний выбивает нижние ряды там, где земля поднялась выше
                // их низа. Задать можно любой один — или оба сразу.
                if (!AskProfile(ed, MseLoc.T("\nTOP profile - the wall must stay below it"), out topId)) return;
                if (!AskProfile(ed, MseLoc.T("\nBOTTOM profile - the wall must stay above it"), out bottomId)) return;
            }

            if (topId.IsNull && bottomId.IsNull)
            {
                ed.WriteMessage(MseLoc.T("\nNo profiles set - nothing to trim."));
                return;
            }

            bool leaveGaps = true;

            if (bottomId.IsNull)
            {
                // Что делать там, где профиль опускается ниже стены. Разрывы — то,
                // ради чего команда и переделана: стена с несколькими возвышениями
                // («горбами») иначе обрывалась на первом же провале.
                var modeOpts = new PromptKeywordOptions(
                    MseLoc.T("\nWhere the profile is below the wall"));
                modeOpts.Keywords.Add("Gaps", MseLoc.T("Gaps"), MseLoc.T("Gaps"));
                modeOpts.Keywords.Add("Trim", MseLoc.T("Trim"), MseLoc.T("Trim"));
                modeOpts.Keywords.Default = "Gaps";   // глобальное имя, не подпись
                modeOpts.AllowNone = true;

                PromptResult modeRes = ed.GetKeywords(modeOpts);
                if (modeRes.Status != PromptStatus.OK) return;
                leaveGaps = modeRes.StringResult != "Trim";
            }
            else
            {
                // «Оборвать» умеет отрезать только хвост ряда, а профиль низа
                // выбивает блоки из СЕРЕДИНЫ: земля поднимается там, где ей
                // угодно. Выразить это обрывом нельзя, поэтому режим не спрашиваем.
                ed.WriteMessage(
                    MseLoc.T("\nWith a bottom profile the rows are cut by gaps: trimming can only cut off the tail, while the ground also rises in the middle of the wall."));
            }

            int shortened = 0;
            int emptied = 0;
            int total = 0;
            int gaps = 0;
            int kept = 0;
            int added = 0;
            string coverage = null;

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                    if (def == null) { tr.Commit(); return; }

                    var topProfile = OpenProfile(tr, topId);
                    var bottomProfile = OpenProfile(tr, bottomId);

                    if (topProfile == null && bottomProfile == null)
                    {
                        ed.WriteMessage(MseLoc.T("\nFailed to open the profile."));
                        tr.Commit();
                        return;
                    }

                    // Профили запоминаются у стены — следующий запуск не будет
                    // спрашивать их заново.
                    def.TopProfileId = topProfile != null ? topId : ObjectId.Null;
                    def.BottomProfileId = bottomProfile != null ? bottomId : ObjectId.Null;

                    coverage = DescribeCoverage(def, topProfile, bottomProfile);

                    // Стена умела только УБЫВАТЬ: где земля поднималась, ей
                    // не хватало рядов, и подрезка молча оставляла её низкой.
                    // Теперь ряды добавляются — верхние всё равно будут выбиты
                    // разрывами там, где они не нужны.
                    if (leaveGaps) added = GrowRowsToProfile(def, topProfile);

                    def.ResetRowsToLayout();

                    foreach (FacingWallRowDefinition row in def.Rows)
                    {
                        if (row == null) continue;

                        // Сбрасываются только СВОИ разрывы прошлого запуска:
                        // команда считает от границ раскладки, иначе второй
                        // запуск давал бы не тот же результат, что первый.
                        // Поставленные человеком остаются — их правка не должна
                        // пропадать от пересчёта.
                        FacingWallBuilder.ClearAutoGaps(row);
                        kept += row.Gaps.Count;

                        double full = row.EndStation;

                        if (leaveGaps)
                        {
                            int fitted;
                            row.Gaps.AddRange(GapsByProfiles(
                                def, row, topProfile, bottomProfile, out fitted));

                            // Ручные и расчётные разрывы могли наложиться —
                            // сводим их в непересекающийся набор.
                            FacingWallBuilder.NormalizeGaps(row);

                            if (fitted == 0) emptied++;
                            else if (row.Gaps.Count > 0) shortened++;

                            gaps += row.Gaps.Count;
                        }
                        else
                        {
                            row.EndStation = FitRowUnderProfile(def, row, topProfile);

                            if (Math.Abs(row.EndStation - row.StartStation) < 1e-9) emptied++;
                            else if (Math.Abs(row.EndStation - full) > 1e-9) shortened++;
                        }

                        total++;
                    }

                    FacingWallController.BuildAll(tr, db, controllerId, def);
                    FacingWallController.Save(controllerId, def, tr);
                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nTrim error: {0}", ex.Message));
                return;
            }

            if (added > 0)
                ed.WriteMessage(MseLoc.T("\nRows added under the top profile: {0}."), added);

            ed.WriteMessage(
                MseLoc.T("\nRows: {0}, changed: {1}, empty: {2}{3}."),
                total, shortened, emptied,
                leaveGaps ? MseLoc.F(", gaps: {0}", gaps) : string.Empty);

            if (kept > 0)
                ed.WriteMessage(MseLoc.T("\nManual gaps kept: {0}."), kept);

            if (coverage != null) ed.WriteMessage(coverage);

            if (emptied == total && total > 0)
                ed.WriteMessage(
                    MseLoc.T("\nNot a single block fit between the profiles. Check that the top profile is above the wall bottom elevation, and the bottom profile is below the wall top."));
            else if (emptied > 0)
                ed.WriteMessage(
                    MseLoc.T("\nEmpty rows were not removed: the command counts from the layout boundaries, and with another profile they will return. To remove them completely use MSE_FacingEdit."));

            ed.WriteMessage(
                MseLoc.T("\nProfiles remembered: the next run will offer the same ones.\nGap boundaries are edited with the grips of the red segments in the profile view."));

            ed.Regen();
        }

        /// <summary>Живой ли объект. Стёртый профиль — всё равно что незаданный.</summary>
        private static ObjectId Alive(ObjectId id)
        {
            return !id.IsNull && id.IsValid && !id.IsErased ? id : ObjectId.Null;
        }

        /// <summary>Имя профиля для сообщения. «не задан» — если его нет.</summary>
        private static string ProfileName(Transaction tr, ObjectId id)
        {
            Profile profile = OpenProfile(tr, id);
            return profile == null ? MseLoc.T("not set") : profile.Name;
        }

        /// <summary>
        /// Докуда профили дотягиваются по пикету относительно раскладки.
        ///
        /// Печатается всегда, а не только при беде: «стена обрезана раньше, чем
        /// я ждал» почти всегда означает, что профиль просто короче раскладки,
        /// и увидеть это надо сразу, а не после получаса поисков.
        /// </summary>
        private static string DescribeCoverage(
            FacingWallDefinition def, Profile topProfile, Profile bottomProfile)
        {
            double lo = def.LayoutLowStation();
            double hi = def.LayoutHighStation();

            var text = new System.Text.StringBuilder();
            text.AppendFormat(MseLoc.T("\nLayout {0:F3}..{1:F3}"), lo, hi);

            AppendCoverage(text, MseLoc.T("top"), topProfile, lo, hi);
            AppendCoverage(text, MseLoc.T("bottom"), bottomProfile, lo, hi);

            return text.ToString();
        }

        private static void AppendCoverage(
            System.Text.StringBuilder text, string what, Profile profile, double lo, double hi)
        {
            if (profile == null) return;

            double from = profile.StartingStation;
            double to = profile.EndingStation;

            text.AppendFormat(MseLoc.T("\n  profile {0}: {1:F3}..{2:F3}"), what, from, to);

            if (from > lo + 1e-6 || to < hi - 1e-6)
                text.Append(MseLoc.T(" - shorter than the layout; beyond its limits the wall is built without trimming"));
        }

        /// <summary>
        /// Нарастить стену так, чтобы её верх всюду доставал до профиля верха.
        ///
        /// Стена задаётся числом рядов, а подрезка умеет только убирать блоки —
        /// поэтому на подъёме земли ей просто НЕЧЕМ было дотянуться, и команда
        /// «не работала при росте высоты». Считаем самое высокое место профиля
        /// в границах раскладки и добавляем ряды до него; лишние в низких
        /// местах выбьются разрывами, как и раньше.
        ///
        /// Ряды только ДОБАВЛЯЮТСЯ. Снимать их здесь нельзя: ряд — это ещё и
        /// замены блоков, и ручные разрывы, и снять его молча значит потерять
        /// чужую работу. Лишние ряды убирает MSE_FacingEdit, где об этом
        /// спрашивают.
        /// </summary>
        private static int GrowRowsToProfile(FacingWallDefinition def, Profile profile)
        {
            if (profile == null || def == null) return 0;
            if (def.BlockHeight <= 1e-9) return 0;

            double lo = def.LayoutLowStation();
            double hi = def.LayoutHighStation();
            if (hi - lo <= 1e-9) return 0;

            // Шаг опроса — полблока: мельче незачем, ряды всё равно целые,
            // а на длинной стене частый опрос профиля стоит заметно.
            double step = def.HalfStep();
            if (step <= 1e-9) step = 1.0;

            double highest = double.NegativeInfinity;

            for (double station = lo; station <= hi + 1e-9; station += step)
            {
                double elevation;
                if (!TryElevationAt(profile, station, out elevation)) continue;
                if (elevation > highest) highest = elevation;
            }

            // Конец раскладки в цикл мог не попасть, а он-то и бывает верхом стены.
            double last;
            if (TryElevationAt(profile, hi, out last) && last > highest) highest = last;

            if (double.IsNegativeInfinity(highest)) return 0;

            // Ряд считается нужным, только если помещается ЦЕЛИКОМ: наполовину
            // торчащий над профилем ряд всё равно был бы выбит разрывами весь.
            int needed = (int)Math.Floor((highest - def.BaseElevation) / def.BlockHeight + 1e-6);
            if (needed <= def.RowCount) return 0;

            // Предохранитель от опечатки в высоте блока: без него ошибка в разряде
            // даёт тысячи рядов и повисший Civil.
            const int limit = 500;
            if (needed > limit) needed = limit;

            int added = 0;

            while (def.RowCount < needed)
            {
                FacingWallRowDefinition top = TopRow(def);
                int index = top == null ? 0 : top.RowIndex + 1;

                def.Rows.Add(new FacingWallRowDefinition
                {
                    RowIndex = index,
                    StartStation = def.LayoutStartStation,
                    EndStation = def.LayoutEndStation
                });

                added++;
            }

            return added;
        }

        /// <summary>
        /// Отметка профиля на пикете. false — профиль сюда не дотягивается.
        /// Civil бросает исключение за пределами профиля, поэтому try/catch,
        /// а не проверка диапазона: у профиля с разрывами их несколько.
        /// </summary>
        private static bool TryElevationAt(Profile profile, double station, out double elevation)
        {
            elevation = 0.0;
            if (profile == null) return false;

            try
            {
                elevation = profile.ElevationAt(station);
                return !double.IsNaN(elevation);
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Разрывы ряда там, где он не помещается между профилями: верхний
        /// срезает стену сверху, нижний выбивает нижние ряды там, где земля
        /// поднялась выше их низа. Любой из двух может быть null.
        ///
        /// Проверки симметричны, и это не совпадение: сверху блок обязан быть
        /// целиком НИЖЕ профиля, снизу — целиком ВЫШЕ. Поэтому нижние ряды
        /// подстраиваются под низ ровно так же, как верхние под верх, и стена
        /// получает ступени с обеих сторон.
        ///
        /// В отличие от <see cref="FitRowUnderProfile"/> ряд не обрывается на
        /// первом непоместившемся блоке, а продолжается за провалом: стена
        /// с несколькими возвышениями («горбами») именно так и выглядит.
        /// Ряд остаётся во всю область раскладки, а пустыми объявляются
        /// отдельные её куски.
        ///
        /// Соседние непоместившиеся места сливаются в один разрыв: иначе на
        /// каждый блок завёлся бы свой, и запись раздулась бы на ровном месте.
        /// Слияние идёт по отсортированным отрезкам, а не по ходу перечисления:
        /// при обратной раскладке пикеты убывают, и «следующий» там левее.
        ///
        /// Разрыв закрывает ЯЧЕЙКУ сетки целиком, а не ширину самого блока.
        /// Половинчатый блок бывает уже своей ячейки, и разрыв по его ширине
        /// оставлял бы позади огрызок ячейки: следующий разрыв к нему уже
        /// не примыкал бы, слияние не срабатывало, а на виде профиля между
        /// двумя разрывами оставалась щель шириной с половинку — ровно та,
        /// в которой половинки «пропадали». Ячейка задаётся парой
        /// Station/NextStation и в обе стороны раскладки считается одинаково.
        /// </summary>
        private static List<FacingWallRowGap> GapsByProfiles(
            FacingWallDefinition def, FacingWallRowDefinition row,
            Profile topProfile, Profile bottomProfile, out int fitted)
        {
            const double eps = 1e-6;

            double bottom = FacingWallBuilder.RowElevation(def, row);
            double top = bottom + def.BlockHeight;

            var raw = new List<FacingWallRowGap>();
            fitted = 0;

            foreach (FacingWallBlockPlacement block in FacingWallBuilder.EnumerateBlocks(def, row))
            {
                // Место годится, только если блок целиком между профилями.
                // Незаданный профиль ничего не запрещает — так одна и та же
                // проверка обслуживает и «только верх», и «только низ», и оба.
                bool ok = (topProfile == null || IsUnderProfile(topProfile, block, top))
                       && (bottomProfile == null || IsAboveProfile(bottomProfile, block, bottom));

                if (ok) { fitted++; continue; }

                raw.Add(new FacingWallRowGap
                {
                    Start = Math.Min(block.Station, block.NextStation),
                    End = Math.Max(block.Station + block.Width, block.NextStation)
                });
            }

            raw.Sort((a, b) => a.Low.CompareTo(b.Low));

            var merged = new List<FacingWallRowGap>();

            foreach (FacingWallRowGap gap in raw)
            {
                if (merged.Count > 0)
                {
                    FacingWallRowGap last = merged[merged.Count - 1];

                    // Соприкасающиеся отрезки — это один разрыв. Допуск тот же
                    // eps: блоки стоят вплотную, и «касание» здесь точное.
                    if (gap.Low <= last.High + eps)
                    {
                        if (gap.High > last.High) last.End = gap.High;
                        continue;
                    }
                }

                merged.Add(new FacingWallRowGap { Start = gap.Low, End = gap.High });
            }

            return merged;
        }

        /// <summary>
        /// Докуда ряд помещается под профилем.
        ///
        /// Блоки перебираются в порядке укладки, от якоря наружу, и ряд
        /// обрывается на ПЕРВОМ, который профиля касается: ряд сплошной, и
        /// оставить блоки за провалом профиля всё равно нельзя. Возвращается
        /// шов сетки за последним поместившимся блоком (NextStation), а не его
        /// край: у половинки со своей шириной это разные точки, и обрезка по
        /// краю выбросила бы сам этот блок из укоротившегося ряда.
        /// </summary>
        private static double FitRowUnderProfile(
            FacingWallDefinition def, FacingWallRowDefinition row, Profile profile)
        {
            if (profile == null) return row.EndStation;   // подрезать нечем

            double top = FacingWallBuilder.RowElevation(def, row) + def.BlockHeight;
            double edge = row.StartStation;   // ничего не поместилось — ряд пуст

            foreach (FacingWallBlockPlacement block in FacingWallBuilder.EnumerateBlocks(def, row))
            {
                if (!IsUnderProfile(profile, block, top)) break;
                edge = block.NextStation;
            }

            return edge;
        }

        /// <summary>
        /// Весь контур блока строго ниже профиля?
        ///
        /// Профиль между двумя пикетами может провисать (вертикальная кривая),
        /// поэтому проверяются не только края блока. Шаг опроса держим около
        /// 0.1 м: у облицовочного блока это те же 4-5 точек, что и раньше, а
        /// у длинного блока-заменителя провал профиля больше не проскочит
        /// между краями.
        ///
        /// Пикет, до которого профиль НЕ ДОТЯГИВАЕТСЯ, запретом не считается.
        /// Прежде считался — и это выбивало стене края: профиль рисуют по
        /// фактическому участку, он почти всегда короче раскладки, и за его
        /// концом стена пропадала без всякой на то причины. Нет профиля — нет
        /// и запрета: там стена строится как обычно, а докуда профиль достал,
        /// команда печатает.
        /// </summary>
        private static bool IsUnderProfile(
            Profile profile, FacingWallBlockPlacement block, double top)
        {
            const double eps = 1e-6;

            int samples = (int)Math.Ceiling(block.Width / 0.1);
            if (samples < 4) samples = 4;
            if (samples > 200) samples = 200;

            for (int k = 0; k <= samples; k++)
            {
                double station = block.Station + block.Width * k / samples;

                double elevation;
                if (!TryElevationAt(profile, station, out elevation)) continue;

                if (elevation <= top + eps) return false;
            }

            return true;
        }

        /// <summary>
        /// Весь контур блока строго ВЫШЕ профиля низа?
        ///
        /// Зеркало <see cref="IsUnderProfile"/>, и оговорки те же: профиль между
        /// пикетами может выгибаться вверх, поэтому проверяются не только края
        /// блока, а пикет, до которого профиль не дотягивается, запретом
        /// не считается.
        ///
        /// Последнее здесь и было главной бедой: профиль низа рисуют по факту,
        /// он почти всегда короче раскладки, и прежнее правило «не достаёт —
        /// значит нельзя» съедало стене края.
        /// </summary>
        private static bool IsAboveProfile(
            Profile profile, FacingWallBlockPlacement block, double bottom)
        {
            const double eps = 1e-6;

            int samples = (int)Math.Ceiling(block.Width / 0.1);
            if (samples < 4) samples = 4;
            if (samples > 200) samples = 200;

            for (int k = 0; k <= samples; k++)
            {
                double station = block.Station + block.Width * k / samples;

                double elevation;
                if (!TryElevationAt(profile, station, out elevation)) continue;

                if (elevation >= bottom - eps) return false;
            }

            return true;
        }

        /// <summary>
        /// Спросить профиль, разрешив его не задавать.
        ///
        /// Пустой ответ — не отказ от команды, а «этой границы нет»: подрезать
        /// можно и только сверху, и только снизу.
        /// </summary>
        private static bool AskProfile(Editor ed, string message, out ObjectId profileId)
        {
            profileId = ObjectId.Null;

            var opts = new PromptEntityOptions(message + " ");
            opts.SetRejectMessage(MseLoc.T("\nA profile (Profile) is required."));
            opts.AddAllowedClass(typeof(Profile), true);
            opts.Keywords.Add("Skip", MseLoc.T("Skip"), MseLoc.T("Skip"));
            opts.AllowNone = true;
            opts.AppendKeywordsToMessage = true;

            PromptEntityResult res = ed.GetEntity(opts);

            // Пустой ввод и ключевое слово означают одно и то же — профиля нет.
            if (res.Status == PromptStatus.None) return true;
            if (res.Status == PromptStatus.Keyword) return true;
            if (res.Status != PromptStatus.OK) return false;

            profileId = res.ObjectId;
            return true;
        }

        private static Profile OpenProfile(Transaction tr, ObjectId id)
        {
            if (id.IsNull) return null;

            try
            {
                return tr.GetObject(id, OpenMode.ForRead) as Profile;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        // =================================================================
        //  ПОВОРОТ БЛОКОВ
        //
        //  Ориентация геометрии внутри определения блока — не наше дело, она
        //  зависит от того, как блок нарисован. Поэтому поправка задаётся
        //  пользователем, а не угадывается.
        // =================================================================
        [CommandMethod("MSE_FacingRotate")]
        public static void RotateBlocks()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;
            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            double current;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                FacingWallDefinition loaded = FacingWallController.Load(controllerId, tr);
                if (loaded == null)
                {
                    ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                    tr.Commit();
                    return;
                }

                current = loaded.BlockRotationOffset;
                tr.Commit();
            }

            ed.WriteMessage(MseLoc.T("\nCurrent correction: {0:F2}°."), current * 180.0 / Math.PI);

            var opts = new PromptKeywordOptions(MseLoc.T("\nRotate blocks"));
            opts.Keywords.Add("Flip", MseLoc.T("Flip180"), MseLoc.T("Flip180"));
            opts.Keywords.Add("Left", MseLoc.T("Left90"), MseLoc.T("Left90"));
            opts.Keywords.Add("Right", MseLoc.T("Right90"), MseLoc.T("Right90"));
            opts.Keywords.Add("Angle", MseLoc.T("Angle"), MseLoc.T("Angle"));
            opts.Keywords.Add("Reset", MseLoc.T("Reset"), MseLoc.T("Reset"));
            opts.Keywords.Default = "Flip";
            opts.AllowNone = true;

            PromptResult res = ed.GetKeywords(opts);
            if (res.Status != PromptStatus.OK) return;

            double offset;
            switch (res.StringResult)
            {
                case "Left": offset = current + Math.PI / 2.0; break;
                case "Right": offset = current - Math.PI / 2.0; break;
                case "Reset": offset = 0.0; break;

                case "Angle":
                    double deg = AskDouble(ed, MseLoc.T("Correction, degrees"), 0.0, true);
                    offset = deg * Math.PI / 180.0;
                    break;

                default: offset = current + Math.PI; break;
            }

            // держим в пределах круга, чтобы поправка не накапливалась без конца
            offset = offset - Math.Floor(offset / (2.0 * Math.PI)) * 2.0 * Math.PI;

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                    if (def == null) { tr.Commit(); return; }

                    def.BlockRotationOffset = offset;

                    FacingWallController.BuildAll(tr, db, controllerId, def);
                    FacingWallController.Save(controllerId, def, tr);
                    tr.Commit();
                }

                ed.WriteMessage(MseLoc.T("\nCorrection: {0:F2}°. Array rebuilt."),
                    offset * 180.0 / Math.PI);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nRotation error: {0}", ex.Message));
            }

            ed.Regen();
        }

        // =================================================================
        //  ДИАГНОСТИКА ПОВОРОТА
        //
        //  Печатает фактический угол блока, направление оси и разницу. По ней
        //  сразу видно, постоянная это ошибка (лечится поправкой) или зависит
        //  от кривизны (значит, дело в способе построения).
        // =================================================================
        [CommandMethod("MSE_FacingAngle")]
        public static void DiagnoseAngle()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            var opts = new PromptEntityOptions(MseLoc.T("\nSelect an array block in plan: "));
            PromptEntityResult res = ed.GetEntity(opts);
            if (res.Status != PromptStatus.OK) return;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                FacingWallDefinition def = null;
                FacingWallRowDefinition row = null;
                double station = 0.0;

                foreach (ObjectId id in FacingWallController.FindAll(db, tr))
                {
                    FacingWallDefinition candidate = FacingWallController.Load(id, tr);
                    if (candidate == null) continue;

                    if (TryLocateBlock(tr, candidate, res.ObjectId, out row, out station))
                    {
                        def = candidate;
                        break;
                    }
                }

                if (def == null)
                {
                    ed.WriteMessage(MseLoc.T("\nThis is not a facing array block."));
                    tr.Commit();
                    return;
                }

                var alignment = tr.GetObject(def.AlignmentId, OpenMode.ForRead) as Alignment;
                var ent = tr.GetObject(res.ObjectId, OpenMode.ForRead);

                double actual = RotationOf(ent);
                double tangent;
                bool haveTangent = FacingWallBuilder.TryTangentAngle(alignment, station, out tangent);

                ed.WriteMessage(MseLoc.T("\n=== FACINGWALL: block angle ==="));
                ed.WriteMessage(MseLoc.T("\nRow ......................... {0}"), row.RowIndex);
                ed.WriteMessage(MseLoc.T("\nBlock center station ........ {0:F3}"), station);
                ed.WriteMessage(MseLoc.T("\nBlock rotation .............. {0:F3}°"), Deg(actual));

                if (haveTangent)
                {
                    ed.WriteMessage(MseLoc.T("\nAlignment direction ......... {0:F3}°"), Deg(tangent));
                    ed.WriteMessage(MseLoc.T("\nBlock minus alignment ....... {0:F3}°"),
                        Deg(Normalize(actual - tangent)));
                }
                else
                {
                    ed.WriteMessage(MseLoc.T("\nAlignment direction ......... undefined"));
                }

                ed.WriteMessage(MseLoc.T("\nSpecified correction ........ {0:F3}°"),
                    Deg(def.BlockRotationOffset));
                ed.WriteMessage(
                    MseLoc.T("\n\nIf the difference is the same for blocks on a straight and on a curve - it is a constant error, fixed by MSE_FacingRotate. If on a curve it differs - it is down to the build method, report both numbers."));

                tr.Commit();
            }
        }

        // DBObject, как и Entity, есть в обоих пространствах имён — уточняем.
        private static double RotationOf(Autodesk.AutoCAD.DatabaseServices.DBObject obj)
        {
            var mv = obj as Autodesk.Aec.DatabaseServices.MultiViewBlockReference;
            if (mv != null) return mv.Rotation;

            var br = obj as BlockReference;
            if (br != null) return br.Rotation;

            return 0.0;
        }

        private static double Deg(double radians)
        {
            return radians * 180.0 / Math.PI;
        }

        /// <summary>Угол в (-Pi, Pi] — чтобы разница читалась как отклонение.</summary>
        private static double Normalize(double radians)
        {
            double a = radians - Math.Floor(radians / (2.0 * Math.PI)) * 2.0 * Math.PI;
            if (a > Math.PI) a -= 2.0 * Math.PI;
            return a;
        }

        // =================================================================
        //  ЗАМЕНА ОТДЕЛЬНЫХ БЛОКОВ
        //
        //  Выбранные блоки заменяются другим определением заданной длины;
        //  всё, что стоит после них в ряду, пересобирается под новую длину.
        //  Замена привязана к месту на трассе (см. FacingWallBlockOverride).
        // =================================================================
        [CommandMethod("MSE_FacingReplace")]
        public static void ReplaceBlocks()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;
            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            var pick = new PromptSelectionOptions
            {
                MessageForAdding = MseLoc.T("\nSelect blocks to replace (in plan or on the profile)")
            };

            PromptSelectionResult sel = ed.GetSelection(pick);
            if (sel.Status != PromptStatus.OK) return;

            List<string> mvNames;
            FacingWallDefinition loaded;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                loaded = FacingWallController.Load(controllerId, tr);
                mvNames = FacingWallBuilder.GetMvBlockNames(db, tr);
                tr.Commit();
            }

            if (loaded == null)
            {
                ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                return;
            }

            if (mvNames.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo multi-view block definitions in the drawing."));
                return;
            }

            string picked = SelectFromListUI(MseLoc.T("Replacement block"), mvNames, null);
            if (picked == null) { ed.WriteMessage(MseLoc.T("\nCancelled.")); return; }

            double width = AskDouble(ed, MseLoc.T("Replacement block length"), loaded.BlockWidth);
            if (width <= 0.0)
            {
                ed.WriteMessage(MseLoc.T("\nThe length must be positive."));
                return;
            }

            // Плоское представление спрашивается ПО ОПРЕДЕЛЕНИЮ: заменителей
            // в массиве может быть сколько угодно разных, и вид спереди назначен
            // далеко не у каждого — без этого их места на профиле оставались
            // пустыми ровно так же, как раньше половинки.
            string customView = null;
            if (loaded.ProjectionMode == FacingWallProjectionMode.Block2d)
                customView = AskViewBlock(
                    ed, db, MseLoc.F("Flat block for the profile view - replacement \"{0}\"", picked),
                    picked, loaded.GetCustomViewBlock(picked));

            int added = 0;

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                    if (def == null) { tr.Commit(); return; }

                    foreach (ObjectId id in sel.Value.GetObjectIds())
                    {
                        FacingWallRowDefinition row;
                        double station;

                        if (!TryLocateBlock(tr, def, id, out row, out station)) continue;

                        row.Overrides.RemoveAll(o =>
                            o != null && Math.Abs(o.Station - station) < def.BlockWidth / 4.0);

                        row.Overrides.Add(new FacingWallBlockOverride
                        {
                            Station = station,
                            Width = width,
                            MvBlockDefName = picked
                        });

                        added++;
                    }

                    if (added > 0)
                    {
                        def.SetCustomViewBlock(picked, customView);

                        FacingWallController.BuildAll(tr, db, controllerId, def);
                        FacingWallController.Save(controllerId, def, tr);
                    }

                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nReplacement error: {0}", ex.Message));
                return;
            }

            if (added == 0)
                ed.WriteMessage(
                    MseLoc.T("\nNone of the selected objects are blocks of this array. In \"Multi-view\" mode Civil creates the projections and they cannot be recognized - select blocks in plan."));
            else
                ed.WriteMessage(MseLoc.T("\nPlaces replaced: {0}. Rows reassembled."), added);

            ed.Regen();
        }

        /// <summary>
        /// Какому ряду и какому пикету принадлежит выбранный объект.
        ///
        /// Ряд ищется по спискам связей контроллера — так работает и для блоков
        /// в плане, и для наших объектов на профиле. Пикет берётся из геометрии:
        /// в плане сносом на трассу, на профиле — обратным пересчётом координат
        /// вида. Проекции Civil сюда не попадают: они не наши.
        /// </summary>
        private static bool TryLocateBlock(
            Transaction tr, FacingWallDefinition def, ObjectId id,
            out FacingWallRowDefinition row, out double station)
        {
            row = null;
            station = 0.0;

            bool inPlan = false;

            foreach (FacingWallRowDefinition candidate in def.Rows)
            {
                if (candidate == null) continue;

                if (candidate.BlockIds != null && candidate.BlockIds.Contains(id))
                {
                    row = candidate;
                    inPlan = true;
                    break;
                }

                if (candidate.ProjectionIds != null && candidate.ProjectionIds.Contains(id))
                {
                    row = candidate;
                    break;
                }
            }

            if (row == null) return false;

            var ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
            if (ent == null) return false;

            // Берём ЦЕНТР габаритов, а не угол: блок в плане повёрнут, и его
            // угол по пикету может уехать к соседнему месту. Центр же остаётся
            // внутри своего блока при любом повороте.
            Point3d p;
            try
            {
                Extents3d ext = ent.GeometricExtents;
                p = new Point3d(
                    (ext.MinPoint.X + ext.MaxPoint.X) / 2.0,
                    (ext.MinPoint.Y + ext.MaxPoint.Y) / 2.0,
                    0.0);
            }
            catch (System.Exception)
            {
                return false;
            }

            try
            {
                if (inPlan)
                {
                    var alignment = tr.GetObject(def.AlignmentId, OpenMode.ForRead) as Alignment;
                    if (alignment == null) return false;

                    double s = 0.0, o = 0.0;
                    alignment.StationOffset(p.X, p.Y, ref s, ref o);
                    if (double.IsNaN(s)) return false;

                    station = s;
                }
                else
                {
                    var pv = tr.GetObject(def.ProfileViewId, OpenMode.ForRead) as ProfileView;
                    if (pv == null) return false;

                    double s = 0.0, e = 0.0;
                    pv.FindStationAndElevationAtXY(p.X, p.Y, ref s, ref e);
                    if (double.IsNaN(s)) return false;

                    station = s;
                }
            }
            catch (System.Exception)
            {
                return false;
            }

            return true;
        }

        // =================================================================
        //  РЕЖИМ ОТОБРАЖЕНИЯ НА ВИДЕ ПРОФИЛЯ
        //
        //  Меняет только профильную часть: блоки в плане не трогаются.
        // =================================================================
        [CommandMethod("MSE_FacingMode")]
        public static void SetProjectionMode()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            // 1. Текущее состояние и состав многовидовых блоков — целого и
            //    половинчатого. Состав у них РАЗНЫЙ, поэтому и списки разные:
            //    один вопрос на оба блока показывал бы для половинки чужие имена.
            FacingWallProjectionMode current;
            string mvName, halfMvName;
            string currentView, currentHalfView;
            List<string> viewBlocks, halfViewBlocks;
            string frontBlock, halfFrontBlock;
            List<string> customMvNames;
            FacingWallDefinition loaded;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                loaded = FacingWallController.Load(controllerId, tr);
                if (loaded == null)
                {
                    ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                    tr.Commit();
                    return;
                }

                current = loaded.ProjectionMode;
                mvName = loaded.MvBlockDefName;
                halfMvName = loaded.HalfMvBlockDefName;
                currentView = loaded.ViewBlockName;
                currentHalfView = loaded.HalfViewBlockName;
                customMvNames = loaded.CustomMvBlockNames();

                viewBlocks = FacingWallBuilder.GetViewBlockNames(db, tr, mvName);
                frontBlock = FacingWallBuilder.GetFrontViewBlockName(db, tr, mvName);

                halfViewBlocks = FacingWallBuilder.GetViewBlockNames(db, tr, halfMvName);
                halfFrontBlock = FacingWallBuilder.GetFrontViewBlockName(db, tr, halfMvName);

                ed.WriteMessage(MseLoc.T("\nCurrent mode: {0}"), ModeLabel(current));
                if (current == FacingWallProjectionMode.Block2d)
                    ed.WriteMessage(MseLoc.T("  (whole \"{0}\", half \"{1}\")"),
                        currentView ?? MseLoc.T("auto"), currentHalfView ?? MseLoc.T("auto"));

                tr.Commit();
            }

            // 2. Новый режим.
            var opts = new PromptKeywordOptions(MseLoc.T("\nDisplay in the profile view"));
            opts.Keywords.Add("Outline", MseLoc.T("Outline"), MseLoc.T("Outline"));
            opts.Keywords.Add("MvBlock", MseLoc.T("MultiView"), MseLoc.T("MultiView"));
            opts.Keywords.Add("Block2d", MseLoc.T("Flat"), MseLoc.T("Flat"));
            opts.Keywords.Default = current.ToString();
            opts.AllowNone = true;

            PromptResult res = ed.GetKeywords(opts);
            if (res.Status != PromptStatus.OK) return;

            FacingWallProjectionMode mode;
            switch (res.StringResult)
            {
                case "MvBlock": mode = FacingWallProjectionMode.MvBlock; break;
                case "Block2d": mode = FacingWallProjectionMode.Block2d; break;
                default: mode = FacingWallProjectionMode.Outline; break;
            }

            // 3. Для плоского режима — какими именно 2D-блоками показывать целый
            //    блок и половинку. Половинку спрашиваем отдельно: раньше её не
            //    спрашивали вовсе, брали вид спереди её MVBlock, а если такого
            //    назначения не было — половинки на профиле не появлялись совсем.
            string viewBlockName = null;
            string halfViewBlockName = null;
            bool askedHalf = false;
            var customViews = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (mode == FacingWallProjectionMode.Block2d)
            {
                if (viewBlocks.Count == 0)
                {
                    ed.WriteMessage(
                        MseLoc.T("\nIn the definition '{0}' no ordinary blocks were found. Mode unchanged."), mvName);
                    return;
                }

                viewBlockName = SelectFromListUI(
                    MseLoc.T("Flat block for the profile view - whole"),
                    viewBlocks, currentView ?? frontBlock);

                if (viewBlockName == null) { ed.WriteMessage(MseLoc.T("\nCancelled.")); return; }

                if (frontBlock != null && viewBlockName == frontBlock)
                    ed.WriteMessage(MseLoc.T("\nA front-view block was selected - just what the elevation view needs."));

                if (string.IsNullOrEmpty(halfMvName))
                {
                    ed.WriteMessage(
                        MseLoc.T("\nNo half block is set for the array - halves are not placed (set with the MSE_FacingEdit command)."));
                }
                else if (halfViewBlocks.Count == 0)
                {
                    ed.WriteMessage(
                        MseLoc.T("\nIn the half definition '{0}' no ordinary blocks were found - there is nothing to show it with in the profile view."), halfMvName);
                }
                else
                {
                    halfViewBlockName = SelectFromListUI(
                        MseLoc.T("Flat block for the profile view - half"),
                        halfViewBlocks, currentHalfView ?? halfFrontBlock);

                    if (halfViewBlockName == null) { ed.WriteMessage(MseLoc.T("\nCancelled.")); return; }

                    askedHalf = true;
                }

                // Заменители: у каждого определения своё плоское представление,
                // поэтому вопрос задаётся ПО КАЖДОМУ, а не один на всех.
                foreach (string customMv in customMvNames)
                {
                    string answer = AskViewBlock(
                        ed, db,
                        MseLoc.F("Flat block for the profile view - replacement \"{0}\"", customMv),
                        customMv, loaded.GetCustomViewBlock(customMv));

                    if (answer != null) customViews[customMv] = answer;
                }
            }

            // 4. Записать и пересобрать только проекции.
            FacingWallDefinition saved = null;

            try
            {
                using (doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    FacingWallDefinition def = FacingWallController.Load(controllerId, tr);
                    if (def == null) { tr.Commit(); return; }

                    def.ProjectionMode = mode;
                    if (mode == FacingWallProjectionMode.Block2d)
                    {
                        def.ViewBlockName = viewBlockName;

                        // Если половинку спросить было негде (не задана или в её
                        // определении нет обычных блоков), прежний выбор не
                        // затираем: массив мог быть настроен раньше.
                        if (askedHalf) def.HalfViewBlockName = halfViewBlockName;

                        foreach (KeyValuePair<string, string> pair in customViews)
                            def.SetCustomViewBlock(pair.Key, pair.Value);
                    }

                    // Проекции Civil принадлежат только режиму MvBlock: уходя из
                    // него — стираем, входя — стираем прежние, чтобы не копились.
                    FacingWallCivilProjection.Erase(tr, def);

                    FacingWallProjection.ProjectAll(tr, db, def);
                    FacingWallController.Save(controllerId, def, tr);

                    saved = def;
                    tr.Commit();
                }

                ed.WriteMessage(MseLoc.T("\nMode: {0}. Projections rebuilt."), ModeLabel(mode));
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nMode change error: {0}", ex.Message));
                return;
            }

            ed.Regen();

            // Штатный инструмент запускаем последним: он интерактивен и уйдёт
            // в очередь команд, то есть начнётся уже после нашей.
            if (mode == FacingWallProjectionMode.MvBlock && saved != null)
                FacingWallCivilProjection.Launch(doc, controllerId, saved);
        }

        // =================================================================
        //  ПОВТОРНОЕ ПРОЕЦИРОВАНИЕ ШТАТНЫМ ИНСТРУМЕНТОМ
        //
        //  Нужна после каждого перестроения массива: проекции Civil
        //  ассоциативны, а блоки при перестроении создаются заново.
        // =================================================================
        [CommandMethod("MSE_FacingProject")]
        public static void ProjectByCivil()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Editor ed = doc.Editor;
            FacingWallGrips.Enable();

            ObjectId controllerId = SelectController(doc);
            if (controllerId.IsNull) return;

            FacingWallDefinition def;
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                def = FacingWallController.Load(controllerId, tr);
                tr.Commit();
            }

            if (def == null)
            {
                ed.WriteMessage(MseLoc.T("\nFailed to read the controller."));
                return;
            }

            if (def.ProjectionMode != FacingWallProjectionMode.MvBlock)
                ed.WriteMessage(
                    MseLoc.T("\nWarning: the array mode is \"{0}\". The projections will lie over it."),
                    ModeLabel(def.ProjectionMode));

            FacingWallCivilProjection.Launch(doc, controllerId, def);
        }

        private static string ModeLabel(FacingWallProjectionMode mode)
        {
            switch (mode)
            {
                case FacingWallProjectionMode.MvBlock: return MseLoc.T("multi-view block");
                case FacingWallProjectionMode.Block2d: return MseLoc.T("flat block");
                default: return MseLoc.T("outline");
            }
        }

        // =================================================================
        //  ДИАГНОСТИКА: почему нет грипс.
        //  Печатает состояние оверрула и разбирает выбранный объект по шагам —
        //  видно, на каком именно из них обрывается цепочка.
        // =================================================================
        [CommandMethod("MSE_FacingDiag")]
        public static void Diagnose()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            ed.WriteMessage(MseLoc.T("\n=== FACINGWALL: diagnostics ==="));
            ed.WriteMessage(MseLoc.T("\nOverrule.Overruling ......... {0}"), Overrule.Overruling);
            ed.WriteMessage(MseLoc.T("\nOverrule registered ......... {0}"), FacingWallGrips.IsRegistered);
            ed.WriteMessage(MseLoc.T("\nIsApplicable calls .......... {0}"), FacingWallGrips.IsApplicableCalls);
            ed.WriteMessage(MseLoc.T("\nMoveGripPointsAt (GripData) . {0}"), FacingWallGrips.GripDataMoveCalls);
            ed.WriteMessage(MseLoc.T("\nMoveGripPointsAt (Point3d) .. {0}"), FacingWallGrips.LegacyMoveCalls);
            ed.WriteMessage(MseLoc.T("\nRows moved .................. {0}"), FacingWallGrips.RowMoves);
            ed.WriteMessage(MseLoc.T("\nLast action ................. {0}"), FacingWallGrips.LastAction);
            ed.WriteMessage(MseLoc.T("\nLast error .................. {0}"),
                FacingWallGrips.LastError ?? MseLoc.T("(none)"));

            foreach (string sv in new[] { "GRIPS", "GRIPOBJLIMIT", "GRIPSIZE" })
            {
                object v = null;
                try { v = AcApp.GetSystemVariable(sv); }
                catch (System.Exception) { }
                ed.WriteMessage("\n{0,-27} {1}", sv + " " + new string('.', Math.Max(1, 24 - sv.Length)),
                    v == null ? "?" : v.ToString());
            }

            var opts = new PromptEntityOptions(
                MseLoc.T("\n\nSelect a controller or a row grip segment: "));
            PromptEntityResult res = ed.GetEntity(opts);
            if (res.Status != PromptStatus.OK) return;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var ent = tr.GetObject(res.ObjectId, OpenMode.ForRead) as Entity;

                // Отрезок-ручка: показываем, на какой контроллер и ряд он указывает.
                ObjectId taggedController;
                int taggedRow;
                if (FacingWallProjection.TryReadGripTag(ent, out taggedController, out taggedRow))
                {
                    ed.WriteMessage(MseLoc.T("\n\nThis is a grip segment."));
                    ed.WriteMessage(MseLoc.T("\nRow ......................... {0}"), taggedRow);
                    ed.WriteMessage(MseLoc.T("\nController .................. {0}"), taggedController.Handle);
                    ed.WriteMessage(MseLoc.T("\nOverrule considers it ours .. {0}"),
                        FacingWallGrips.IsRegistered);

                    // Числится ли отрезок в контроллере. Не числится — это копия:
                    // XData у неё та же, а модель о ней не знает, и ручки молчат.
                    FacingWallDefinition taggedDef =
                        FacingWallController.Load(taggedController, tr);
                    ed.WriteMessage(MseLoc.T("\nListed in the controller .... {0}"),
                        taggedDef != null && taggedDef.GetGripLineId(taggedRow) == res.ObjectId ? MseLoc.T("yes") : MseLoc.T("NO (copy?)"));
                    ed.WriteMessage(
                        MseLoc.T("\n\nDrag the segment ends - AutoCAD draws the grips itself."));
                    tr.Commit();
                    return;
                }

                var br = ent as BlockReference;
                if (br == null)
                {
                    ed.WriteMessage(MseLoc.T("\nThis is neither a controller nor a grip segment."));
                    tr.Commit();
                    return;
                }

                var blockDef = tr.GetObject(br.BlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                ed.WriteMessage(MseLoc.T("\n\nBlock name .................. {0}"),
                    blockDef != null ? blockDef.Name : "?");

                bool hasXData = FacingWallController.IsController(br);
                ed.WriteMessage(MseLoc.T("\nXData '{0}' ......... {1}"),
                    FacingWallController.XAppName, hasXData);

                bool hasDict = !br.ExtensionDictionary.IsNull;
                ed.WriteMessage(MseLoc.T("\nExtension dictionary ........ {0}"), hasDict);

                bool hasXrec = false;
                if (hasDict)
                {
                    var dict = tr.GetObject(br.ExtensionDictionary, OpenMode.ForRead) as DBDictionary;
                    hasXrec = dict != null && dict.Contains(FacingWallController.XRecordKey);
                }
                ed.WriteMessage(MseLoc.T("\nXrecord '{0}' ....... {1}"),
                    FacingWallController.XRecordKey, hasXrec);

                FacingWallDefinition def;
                FacingWallRecordStatus status = FacingWallController.Inspect(br, tr, out def);
                ed.WriteMessage(MseLoc.T("\nRecord state ................ {0}"), status);
                ed.WriteMessage(MseLoc.T("\nDefinition read ............. {0}"), def != null);

                if (def == null)
                {
                    ed.WriteMessage(MseLoc.T("\n>>> Break here: the data cannot be read."));
                    tr.Commit();
                    return;
                }

                ed.WriteMessage(MseLoc.T("\nOwn handle in the record .... {0} (actual {1})"),
                    string.IsNullOrEmpty(def.SelfHandle) ? MseLoc.T("none (record before version 10)") : def.SelfHandle,
                    br.Handle);

                if (def.IsDetachedCopy)
                    ed.WriteMessage(
                        MseLoc.T("\n>>> This is a COPY of the controller: links reset, grips disabled. Fixed by MSE_FacingRebuildAll."));

                ed.WriteMessage(MseLoc.T("\nRows ........................ {0}"), def.RowCount);
                ed.WriteMessage(MseLoc.T("\nBlockWidth / BlockHeight .... {0} / {1}"),
                    def.BlockWidth, def.BlockHeight);
                ed.WriteMessage(MseLoc.T("\nBaseElevation ............... {0}"), def.BaseElevation);

                ed.WriteMessage(MseLoc.T("\nAlignmentId valid ........... {0}"),
                    !def.AlignmentId.IsNull && def.AlignmentId.IsValid);
                ed.WriteMessage(MseLoc.T("\nProfileViewId valid ......... {0}"),
                    !def.ProfileViewId.IsNull && def.ProfileViewId.IsValid);

                if (def.ProfileViewId.IsNull)
                {
                    ed.WriteMessage(MseLoc.T("\n>>> Break here: the profile view is not saved."));
                    tr.Commit();
                    return;
                }

                var pv = tr.GetObject(def.ProfileViewId, OpenMode.ForRead) as ProfileView;
                ed.WriteMessage(MseLoc.T("\nProfile view opened ......... {0}"), pv != null);

                if (pv == null)
                {
                    ed.WriteMessage(MseLoc.T("\n>>> Break here: the profile view is unavailable."));
                    tr.Commit();
                    return;
                }

                ed.WriteMessage(MseLoc.T("\n\nGrip segments by row:"));

                int missing = 0;
                foreach (FacingWallRowDefinition row in def.Rows)
                {
                    if (row == null) continue;

                    bool ok = !row.GripLineId.IsNull &&
                              row.GripLineId.IsValid &&
                              !row.GripLineId.IsErased;

                    if (!ok) missing++;

                    ed.WriteMessage(
                        MseLoc.T("\n  row {0}: {1:F3}..{2:F3}  blocks {3}  segment {4}"),
                        row.RowIndex, row.StartStation, row.EndStation,
                        row.BlockIds.Count,
                        ok ? row.GripLineId.Handle.ToString() : MseLoc.T("NO"));

                    // Что раскладка НАМЕРЕНА поставить в этом ряду, по видам
                    // блоков. Сравнение с числом созданных объектов выше и с
                    // числом проекций ниже показывает, на каком шаге место
                    // потерялось: в раскладке, в плане или на виде профиля.
                    int whole = 0, half = 0, custom = 0;

                    foreach (FacingWallBlockPlacement place in
                             FacingWallBuilder.EnumerateBlocks(def, row))
                    {
                        if (place.Kind == FacingWallBlockKind.Half) half++;
                        else if (place.Kind == FacingWallBlockKind.Custom) custom++;
                        else whole++;
                    }

                    ed.WriteMessage(
                        MseLoc.T("\n      layout: whole {0}, halves {1}, replacements {2}; projections {3}"),
                        whole, half, custom,
                        row.ProjectionIds == null ? 0 : row.ProjectionIds.Count);

                    if (row.Gaps != null && row.Gaps.Count > 0)
                        foreach (FacingWallRowGap gap in row.Gaps)
                        {
                            if (gap == null) continue;

                            bool gapLine = !gap.GripLineId.IsNull &&
                                           gap.GripLineId.IsValid &&
                                           !gap.GripLineId.IsErased;

                            ed.WriteMessage(
                                MseLoc.T("\n      gap {0:F3}..{1:F3} ({2}), segment {3}"),
                                gap.Low, gap.High, gap.Manual ? MseLoc.T("manual") : MseLoc.T("by profile"),
                                gapLine ? gap.GripLineId.Handle.ToString() : MseLoc.T("NO"));
                        }
                }

                bool planOk = IsAlive(def.PlanStartGripId) && IsAlive(def.PlanEndGripId) &&
                              IsAlive(def.ProfileStartGripId) && IsAlive(def.ProfileEndGripId);

                ed.WriteMessage(
                    MseLoc.T("\n\nAnchor markers  plan/profile . {0} / {1}"),
                    IsAlive(def.PlanStartGripId) ? def.PlanStartGripId.Handle.ToString() : MseLoc.T("NO"),
                    IsAlive(def.ProfileStartGripId) ? def.ProfileStartGripId.Handle.ToString() : MseLoc.T("NO"));
                ed.WriteMessage(
                    MseLoc.T("\nBoundary markers plan/profile  {0} / {1}"),
                    IsAlive(def.PlanEndGripId) ? def.PlanEndGripId.Handle.ToString() : MseLoc.T("NO"),
                    IsAlive(def.ProfileEndGripId) ? def.ProfileEndGripId.Handle.ToString() : MseLoc.T("NO"));
                ed.WriteMessage(
                    MseLoc.T("\nLayout ...................... {0:F3} -> {1:F3} ({2})"),
                    def.LayoutStartStation, def.LayoutEndStation,
                    def.LayoutEndStation >= def.LayoutStartStation ? MseLoc.T("increasing station") : MseLoc.T("reverse direction"));

                if (missing > 0 || !planOk)
                    ed.WriteMessage(
                        MseLoc.T("\n\n>>> Grip objects are missing (rows without a grip: {0}{1}). The array was created by an old version - run MSE_FacingRebuildAll."),
                        missing, planOk ? "" : MseLoc.T(", plan markers are missing too"));
                else
                    ed.WriteMessage(
                        MseLoc.T("\n\nLayers {0} and {1} are the layout boundaries (equal, dragged in any view), layer {2} refines rows in the profile."),
                        FacingWallLayoutGrip.PlanLayerName,
                        FacingWallLayoutGrip.ProfileLayerName,
                        FacingWallProjection.GripLayerName);

                tr.Commit();
            }
        }

        // =================================================================
        //  ДИАЛОГ С ПОЛЬЗОВАТЕЛЕМ
        // =================================================================

        private static bool AskBaseElevation(
            Editor ed, Database db, double stationStart, double stationEnd, out double elevation)
        {
            elevation = 0.0;

            // Глобальные имена ключевых слов держим латиницей: русские нельзя
            // ввести в командной строке при английской раскладке.
            var opts = new PromptKeywordOptions(MseLoc.T("\nWall bottom elevation"));
            opts.Keywords.Add("Input", MseLoc.T("Input"), MseLoc.T("Input"));
            opts.Keywords.Add("Profile", MseLoc.T("Profile"), MseLoc.T("Profile"));
            opts.Keywords.Default = "Input";
            opts.AllowNone = true;

            PromptResult res = ed.GetKeywords(opts);
            if (res.Status != PromptStatus.OK) return false;

            if (res.StringResult == "Input")
            {
                var dOpts = new PromptDoubleOptions(MseLoc.T("\nWall bottom elevation: "))
                {
                    AllowNone = false
                };

                PromptDoubleResult dRes = ed.GetDouble(dOpts);
                if (dRes.Status != PromptStatus.OK) return false;

                elevation = dRes.Value;
                return true;
            }

            // Профиль нужен только чтобы взять число — связь с ним не сохраняется.
            var pOpts = new PromptEntityOptions(MseLoc.T("\nSelect the wall bottom profile: "));
            pOpts.SetRejectMessage(MseLoc.T("\nA profile (Profile) is required."));
            pOpts.AddAllowedClass(typeof(Profile), true);

            PromptEntityResult pRes = ed.GetEntity(pOpts);
            if (pRes.Status != PromptStatus.OK) return false;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var profile = (Profile)tr.GetObject(pRes.ObjectId, OpenMode.ForRead);
                bool found = TryMinElevation(profile, stationStart, stationEnd, out elevation);
                tr.Commit();

                if (!found)
                {
                    ed.WriteMessage(MseLoc.T("\nFailed to read the elevation from the profile in this range."));
                    return false;
                }
            }

                ed.WriteMessage(MseLoc.T("\nBottom elevation: {0:F3}"), elevation);
            return true;
        }

        /// <summary>
        /// Минимальная отметка профиля в диапазоне. Профиль может не покрывать
        /// весь диапазон, поэтому опрос точечный и с защитой.
        /// </summary>
        private static bool TryMinElevation(
            Profile profile, double stationStart, double stationEnd, out double elevation)
        {
            const int samples = 200;

            elevation = double.MaxValue;
            bool any = false;

            double step = (stationEnd - stationStart) / samples;
            if (step <= 0.0) step = 1.0;

            for (double s = stationStart; s <= stationEnd + 1e-6; s += step)
            {
                try
                {
                    double e = profile.ElevationAt(s);
                    if (double.IsNaN(e)) continue;

                    if (e < elevation) elevation = e;
                    any = true;
                }
                catch (System.Exception)
                {
                    // профиль не покрывает этот пикет
                }
            }

            if (!any) elevation = 0.0;
            return any;
        }

        private static bool IsAlive(ObjectId id)
        {
            return !id.IsNull && id.IsValid && !id.IsErased;
        }

        internal static ObjectId SelectController(Document doc)
        {
            Editor ed = doc.Editor;

            var opts = new PromptEntityOptions(MseLoc.T("\nSelect an array controller: "));
            opts.SetRejectMessage(MseLoc.T("\nA facing array controller block is required."));
            opts.AddAllowedClass(typeof(BlockReference), true);

            PromptEntityResult res = ed.GetEntity(opts);
            if (res.Status != PromptStatus.OK) return ObjectId.Null;

            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                var br = tr.GetObject(res.ObjectId, OpenMode.ForRead) as BlockReference;
                bool ok = FacingWallController.IsController(br);

                FacingWallDefinition def = null;
                FacingWallRecordStatus status = FacingWallRecordStatus.NotController;
                if (ok) status = FacingWallController.Inspect(br, tr, out def);

                tr.Commit();

                if (!ok)
                {
                    ed.WriteMessage(MseLoc.T("\nThis is not a facing array controller."));
                    return ObjectId.Null;
                }

                switch (status)
                {
                    case FacingWallRecordStatus.NewerVersion:
                        // Работать нельзя: записать эту сборку поверх — значит
                        // потерять то, чего она не умеет читать.
                        ed.WriteMessage(
                            MseLoc.T("\nThe record was written by a newer plugin version. Update the build - this one will not understand the data and will overwrite it lossily."));
                        return ObjectId.Null;

                    case FacingWallRecordStatus.Corrupt:
                        ed.WriteMessage(MseLoc.T("\nThe controller record is damaged and unreadable."));
                        return ObjectId.Null;

                    case FacingWallRecordStatus.NoRecord:
                        ed.WriteMessage(MseLoc.T("\nThis controller has no array data record."));
                        return ObjectId.Null;

                    case FacingWallRecordStatus.DetachedCopy:
                        // Копия работать может, но своими объектами ещё не обзавелась.
                        ed.WriteMessage(
                            MseLoc.T("\nThis is a copy of the controller ({0} rows): links to the original's objects are reset.\nMSE_FacingRebuildAll will build its own objects; the blocks copied together with it will be orphaned - erase them manually."),
                            def == null ? 0 : def.RowCount);
                        break;
                }
            }

            return res.ObjectId;
        }

        /// <summary>Контроллер ставим у левого верхнего угла вида профиля.</summary>
        private static Point3d ControllerPosition(Transaction tr, ObjectId profileViewId)
        {
            var pv = (ProfileView)tr.GetObject(profileViewId, OpenMode.ForRead);

            double x = 0.0, y = 0.0;
            pv.FindXYAtStationAndElevation(pv.StationStart, pv.ElevationMax, ref x, ref y);

            return new Point3d(x, y, 0.0);
        }

        private static double AskDouble(Editor ed, string msg, double defValue, bool allowNegative = false)
        {
            var opts = new PromptDoubleOptions("\n" + msg + ": ")
            {
                DefaultValue = defValue,
                AllowNone = true,
                AllowNegative = allowNegative
            };

            PromptDoubleResult res = ed.GetDouble(opts);
            return res.Status == PromptStatus.OK ? res.Value : defValue;
        }

        private static int AskInt(Editor ed, string msg, int defValue)
        {
            var opts = new PromptIntegerOptions("\n" + msg + ": ")
            {
                DefaultValue = defValue,
                AllowNone = true,
                AllowNegative = false,
                AllowZero = false
            };

            PromptIntegerResult res = ed.GetInteger(opts);
            return res.Status == PromptStatus.OK ? res.Value : defValue;
        }

        private static string SelectMvBlockUI(List<string> names)
        {
            return SelectFromListUI(MseLoc.T("Select a multi-view block"), names, null);
        }

        /// <summary>
        /// Выбор имени из списка. preselect — что подсветить изначально;
        /// если его нет в списке, встаём на первую строку.
        /// </summary>
        internal static string SelectFromListUI(
            string title, List<string> names, string preselect)
        {
            if (names == null || names.Count == 0) return null;

            using (var form = new System.Windows.Forms.Form())
            {
                form.Text = title;
                form.Size = new System.Drawing.Size(320, 260);
                form.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;

                var listBox = new System.Windows.Forms.ListBox
                {
                    Dock = System.Windows.Forms.DockStyle.Fill
                };
                listBox.Items.AddRange(names.ToArray());

                int index = preselect != null ? names.IndexOf(preselect) : -1;
                listBox.SelectedIndex = index >= 0 ? index : 0;

                var btnOk = new System.Windows.Forms.Button
                {
                    Text = "OK",
                    Dock = System.Windows.Forms.DockStyle.Bottom,
                    DialogResult = System.Windows.Forms.DialogResult.OK
                };

                form.Controls.Add(listBox);
                form.Controls.Add(btnOk);
                form.AcceptButton = btnOk;

                if (form.ShowDialog() == System.Windows.Forms.DialogResult.OK &&
                    listBox.SelectedItem != null)
                    return listBox.SelectedItem.ToString();

                return null;
            }
        }
    }
}

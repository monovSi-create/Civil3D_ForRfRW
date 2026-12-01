using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.Shared;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3D_commands.AssociativeBreaks
{
    public partial class BreakCommands
    {
        // Прежний ввод высоты. Живёт, пока открыт Civil 3D: смены отметки обычно
        // идут подряд с одним и тем же шагом, и набирать его каждый раз незачем.
        private static double _lastBottomStep;
        private static bool _hasLastBottomStep;

        // ------------------------------------------------------------------
        //  СМЕНА ОТМЕТКИ: профиль и коридор режутся на две части
        //
        //  Меню: «Создать» / «Изменить» (→ «Высота» / «Положение») / «Удалить» —
        //  по образцу MSE_CREATEBREAK и ветки «Разрыв» в MSE_EDITMODE.
        //
        //  Вид и профиль не спрашиваются: профиль, служащий базовой линией коридора,
        //  известен из связи (MSE_LINKPROFILECORRIDOR). После первой смены отметки у
        //  коридора несколько связей — по одной на каждую базовую линию; пикет
        //  определяет, на какой из них делить, так что операцию можно повторять
        //  внутри новых базовых линий.
        // ------------------------------------------------------------------
        [CommandMethod("MSE_BOTTOMSTEP")]
        public void BottomStep()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            var ed = doc.Editor;
            var session = BreakSession.Current;

            if (session == null) { ed.WriteMessage(MseLoc.T("\nModule session not created.")); return; }
            BottomStepMenu(doc, session);
        }

        /// <summary>
        /// Меню «Создать / Изменить / Удалить» смены отметки. Вызывается и командой
        /// MSE_BOTTOMSTEP, и веткой «Отметка» редактора связи (MSE_EDITMODE) — это
        /// один и тот же функционал.
        /// </summary>
        internal static void BottomStepMenu(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            if (session.Links.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nRun MSE_LINKPROFILECORRIDOR first - a corridor-to-profile-view link is required."));
                return;
            }

            // Ключевые слова латиницей (глобальное имя) с русскими подписями; первые
            // буквы у слов разные — иначе AutoCAD не разберёт, что набрано.
            var kw = new PromptKeywordOptions(MseLoc.T("\nCorridor elevation change"));
            kw.Keywords.Add("Create", MseLoc.T("Create"), MseLoc.T("Create"));
            kw.Keywords.Add("Edit", MseLoc.T("Edit"), MseLoc.T("Edit"));
            kw.Keywords.Add("Delete", MseLoc.T("Delete"), MseLoc.T("Delete"));
            kw.Keywords.Default = "Create";   // глобальное имя, не подпись
            kw.AppendKeywordsToMessage = true;

            PromptResult res = ed.GetKeywords(kw);
            if (res.Status != PromptStatus.OK) return;

            switch (res.StringResult)
            {
                case "Create": BottomStepCreate(doc, session); break;
                case "Edit": BottomStepEdit(doc, session); break;
                case "Delete": BottomStepDelete(doc, session); break;
            }
        }

        // ------------------------------------------------------------------
        //  СОЗДАТЬ
        // ------------------------------------------------------------------
        private static void BottomStepCreate(Document doc, BreakSession session)
        {
            var ed = doc.Editor;
            var db = doc.Database;

            BreakLink active = session.ActiveLink;
            if (active == null)
            {
                ed.WriteMessage(MseLoc.T("\nThere are several links in the drawing - pick the one you need: MSE_EDITMODE"));
                return;
            }

            ed.WriteMessage(MseLoc.F("\nLink: \"{0}\".", active.Label));

            // 1) Пикет: щелчок в виде профиля или в плане — как у MSE_CREATEBREAK.
            var ptRes = ed.GetPoint(MseLoc.T("\nSpecify the elevation change station (in the profile view or in plan)"));
            if (ptRes.Status != PromptStatus.OK) return;

            double station = double.NaN;
            BreakLink target = null;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var pv = MseHandles.Open<ProfileView>(tr, db, active.ProfileViewHandle, OpenMode.ForRead);
                var al = MseHandles.Open<Alignment>(tr, db, active.AlignmentHandle, OpenMode.ForRead);

                bool ok = (pv != null && MseGeometry.TryStationInProfileView(pv, ptRes.Value, out station))
                       || (al != null && MseGeometry.TryStationOnAlignment(al, ptRes.Value, out station));

                if (!ok)
                {
                    tr.Commit();
                    ed.WriteMessage(
                        MseLoc.T("\nThe point is neither in the profile view nor on the alignment - elevation change not created.\nClick inside the profile view grid or near the alignment in plan."));
                    return;
                }

                // Связь этого же коридора, чей профиль накрывает пикет. Именно по ней
                // и делим: после смены отметки у коридора несколько базовых линий.
                target = LinkAtStation(tr, db, session, active, station);

                tr.Commit();
            }

            if (target == null)
            {
                ed.WriteMessage(
                    MseLoc.F("\nStation {0:F3} is not within any profile of this corridor - elevation change not created.", station));
                return;
            }

            ed.WriteMessage(target == active ? MseLoc.F("\nStation {0:F3}.", station) : MseLoc.F("\nStation {0:F3} lies on the link \"{1}\".", station, target.Label));

            // 2) Высота. Знак: + поднимает, − опускает отметку после пикета.
            var hOpt = new PromptDoubleOptions(
                MseLoc.T("\nBy how much to shift the elevation after the station (+ raise, - lower)"))
            {
                AllowNegative = true,
                AllowZero = false
            };

            if (_hasLastBottomStep)
            {
                hOpt.DefaultValue = _lastBottomStep;
                hOpt.UseDefaultValue = true;
            }

            var hRes = ed.GetDouble(hOpt);
            if (hRes.Status != PromptStatus.OK) return;

            // Запоминаем сразу: если построение откажет, повторный запуск
            // предложит то же число.
            _lastBottomStep = hRes.Value;
            _hasLastBottomStep = true;

            // 3) Деление профиля и коридора.
            var notes = new List<string>();
            ObjectId rightId;
            string corridorInfo;
            try
            {
                rightId = session.Manager.SplitProfileOnly(
                    Resolve(db, target.ProfileHandle), Resolve(db, target.ProfileViewHandle),
                    station, hRes.Value, notes, out corridorInfo);
            }
            catch (System.Exception ex)
            {
                // Транзакция откатилась: профиль и коридор не тронуты.
                ed.WriteMessage(MseLoc.F("\nFailed to create the elevation change: {0}\nOperation log: {1}", ex.Message, BreakTrace.Path));
                return;
            }

            string rightName = "?";
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var right = tr.GetObject(rightId, OpenMode.ForRead) as Profile;
                if (right != null) rightName = right.Name;
                tr.Commit();
            }

            ed.WriteMessage(
                MseLoc.F("\nProfile \"{0}\" ends at station {1:F3}.\nThe new profile \"{2}\" starts at the same station, shift {3:+0.###;-0.###}.\nA proxy with arrows sits at the station: click an arrow and drag the boundary with the mouse. To edit or delete, run MSE_BOTTOMSTEP again.", target.ProfileName, station, rightName, hRes.Value));

            ed.WriteMessage(corridorInfo != null ? "\n" + corridorInfo : MseLoc.T("\nCorridor not affected."));

            foreach (string note in notes)
                ed.WriteMessage(MseLoc.F("\nNote: {0}", note));

            ed.Regen();
        }

        // ------------------------------------------------------------------
        //  ИЗМЕНИТЬ
        // ------------------------------------------------------------------
        private static void BottomStepEdit(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            // Прокси лежат на заблокированном слое: на время выбора защита снимается.
            using (new BoundaryUnlock(doc, session))
            {
                StationMarker m = PickSplitMarker(doc, session);
                if (m == null) return;

                var kw = new PromptKeywordOptions(
                    MseLoc.F("\nElevation change at station {0:F3}, shift {1:+0.###;-0.###}. What to change?", m.Station, m.StepHeight));
                kw.Keywords.Add("Height", MseLoc.T("Height"), MseLoc.T("Height"));
                kw.Keywords.Add("Position", MseLoc.T("Position"), MseLoc.T("Position"));
                kw.Keywords.Default = "Position";
                kw.AppendKeywordsToMessage = true;

                PromptResult res = ed.GetKeywords(kw);
                if (res.Status != PromptStatus.OK) return;

                if (res.StringResult == "Position")
                {
                    // Тот же jig, что и по щелчку по стрелке.
                    MoveMarkerCore(doc, session, m);
                    return;
                }

                var hOpt = new PromptDoubleOptions(
                    MseLoc.T("\nNew elevation change height (+ up, - down)"))
                {
                    AllowNegative = true,
                    AllowZero = false,
                    DefaultValue = m.StepHeight,
                    UseDefaultValue = true
                };
                var hRes = ed.GetDouble(hOpt);
                if (hRes.Status != PromptStatus.OK) return;

                _lastBottomStep = hRes.Value;
                _hasLastBottomStep = true;

                var notes = new List<string>();
                try
                {
                    session.Manager.ChangeSplitHeight(m, hRes.Value, notes);
                }
                catch (System.Exception ex)
                {
                    ed.WriteMessage(MseLoc.F("\nFailed to change the height: {0}\nOperation log: {1}", ex.Message, BreakTrace.Path));
                    return;
                }

                ed.WriteMessage(
                    MseLoc.F("\nElevation change height at station {0:F3} is now {1:+0.###;-0.###}. The right profile and everything to the right of it are shifted, the corridor is rebuilt.", m.Station, hRes.Value));
                foreach (string note in notes) ed.WriteMessage(MseLoc.F("\nNote: {0}", note));
                ed.Regen();
            }
        }

        // ------------------------------------------------------------------
        //  УДАЛИТЬ
        // ------------------------------------------------------------------
        private static void BottomStepDelete(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            using (new BoundaryUnlock(doc, session))
            {
                StationMarker m = PickSplitMarker(doc, session);
                if (m == null) return;

                DeleteSplitInteractive(doc, session, m);
            }
        }

        /// <summary>
        /// Правка смены отметки в ветке «Разрыв» редактора связи — то же, что у
        /// обычного разрыва: свойства (вместо ступени — высота) и конструкции
        /// участков слева и справа. Участки лежат в разных базовых линиях, поэтому
        /// каждый правится через свою связь.
        /// </summary>
        internal static void EditSplitCore(Document doc, BreakSession session, StationMarker m)
        {
            var ed = doc.Editor;
            var db = doc.Database;

            ed.WriteMessage(
                MseLoc.F("\nElevation change at station {0:F3}: shift {1:+0.###;-0.###;0}.", m.Station, m.StepHeight));

            // 1) Высота. Enter оставляет прежнюю.
            var hOpt = new PromptDoubleOptions(
                MseLoc.T("\nElevation change height (+ up, - down)"))
            {
                AllowNegative = true,
                AllowZero = false,
                DefaultValue = m.StepHeight,
                UseDefaultValue = true
            };
            var hRes = ed.GetDouble(hOpt);
            if (hRes.Status != PromptStatus.OK) return;
            double newHeight = hRes.Value;

            // 2) Конструкции участков по обе стороны границы.
            string leftName = "—", rightName = "—", leftAsmName = null, rightAsmName = null;

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var corridor = MseHandles.Open<Corridor>(tr, db, m.CorridorHandle, OpenMode.ForRead);
                Baseline bl = session.GetBaselineByProfile(tr, corridor, m.ProfileHandle);
                Baseline br = session.GetBaselineByProfile(tr, corridor, m.NextProfileHandle);

                if (bl != null)
                {
                    foreach (BaselineRegion r in bl.BaselineRegions)
                        if (r.RegionGUID == m.LeftRegionId) { leftName = r.Name; break; }
                    leftAsmName = AssemblyNameOf(tr, bl, m.LeftRegionId);
                }

                if (br != null)
                {
                    foreach (BaselineRegion r in br.BaselineRegions)
                        if (r.RegionGUID == m.RightRegionId) { rightName = r.Name; break; }
                    rightAsmName = AssemblyNameOf(tr, br, m.RightRegionId);
                }

                tr.Commit();
            }

            bool hasCorridor = m.CorridorHandle.Value != 0;
            ObjectId leftAsm = ObjectId.Null, rightAsm = ObjectId.Null;

            if (hasCorridor)
            {
                leftAsm = AskAssembly(doc, MseLoc.F("the previous region \"{0}\"", leftName), leftAsmName);
                rightAsm = AskAssembly(doc, MseLoc.F("the next region \"{0}\"", rightName), rightAsmName);
            }

            // Применяется по очереди; каждый шаг своей транзакцией, как у остальных веток.
            try
            {
                if (Math.Abs(newHeight - m.StepHeight) > 1e-9)
                    session.Manager.ChangeSplitHeight(m, newHeight, new List<string>());

                if (!leftAsm.IsNull)
                    session.Manager.SetRegionAssembly(
                        session.FindLinkByProfile(m.ProfileHandle, m.CorridorHandle),
                        m.LeftRegionId, leftAsm);

                if (!rightAsm.IsNull)
                    session.Manager.SetRegionAssembly(
                        session.FindLinkByProfile(m.NextProfileHandle, m.CorridorHandle),
                        m.RightRegionId, rightAsm);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nFailed to edit the elevation change: {0}\nOperation log: {1}", ex.Message, BreakTrace.Path));
                return;
            }

            ed.WriteMessage(MseLoc.T("\nElevation change properties updated, the corridor is rebuilt."));
            ed.Regen();
        }

        /// <summary>
        /// Связь того же коридора и той же оси, чей профиль накрывает пикет.
        /// После смены отметки у коридора несколько базовых линий — по связи на
        /// каждую, и разрыв надо создавать именно на той, где лежит пикет.
        /// Общая для MSE_BOTTOMSTEP и MSE_CREATEBREAK. null — пикет вне всех профилей.
        /// </summary>
        internal static BreakLink LinkAtStation(Transaction tr, Database db, BreakSession session,
                                                BreakLink active, double station)
        {
            foreach (BreakLink l in session.Links.Where(x =>
                         x.CorridorHandle == active.CorridorHandle &&
                         x.AlignmentHandle == active.AlignmentHandle))
            {
                var p = MseHandles.Open<Profile>(tr, db, l.ProfileHandle, OpenMode.ForRead);
                if (p == null) continue;
                if (station < p.StartingStation || station > p.EndingStation) continue;

                return l;
            }

            return null;
        }

        /// <summary>
        /// Подтвердить и удалить смену отметки. Общая для пункта «Удалить» команды
        /// MSE_BOTTOMSTEP и для MSE_DELETEBREAK, наведённой на её прокси: прокси
        /// выполняют одну и ту же роль, как бы их ни вызвали.
        /// </summary>
        internal static void DeleteSplitInteractive(Document doc, BreakSession session, StationMarker m)
        {
            var ed = doc.Editor;

            var kw = new PromptKeywordOptions(
                MseLoc.F("\nDelete the elevation change at station {0:F3}? The corridor profiles and baselines will be merged back, the right profile and its link erased.", m.Station));
            kw.Keywords.Add("Yes", MseLoc.T("Yes"), MseLoc.T("Yes"));
            kw.Keywords.Add("No", MseLoc.T("No"), MseLoc.T("No"));
            kw.Keywords.Default = "No";   // необратимо, поэтому «по Enter» — отказ
            PromptResult res = ed.GetKeywords(kw);
            if (res.Status != PromptStatus.OK || res.StringResult != "Yes") return;

            var notes = new List<string>();
            try
            {
                session.Manager.DeleteSplit(m, notes);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nFailed to delete the elevation change: {0}\nOperation log: {1}", ex.Message, BreakTrace.Path));
                return;
            }

            ed.WriteMessage(MseLoc.T("\nElevation change deleted: profiles and baselines merged."));
            foreach (string note in notes) ed.WriteMessage(MseLoc.F("\nNote: {0}", note));
            ed.Regen();
        }

        /// <summary>
        /// Выбрать прокси смены отметки. Обычный разрыв и концевая граница не
        /// подходят: у них свои команды.
        /// </summary>
        private static StationMarker PickSplitMarker(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            var opt = new PromptEntityOptions(MseLoc.T("\nSelect an elevation change proxy"));
            opt.SetRejectMessage(MseLoc.T("\nAn elevation change proxy is required"));
            opt.AddAllowedClass(typeof(Line), false);
            var res = ed.GetEntity(opt);
            if (res.Status != PromptStatus.OK) return null;

            StationMarker m = session.Store.GetByProxy(res.ObjectId.Handle);
            if (m == null)
            {
                ed.WriteMessage(MseLoc.T("\nThis line is not listed in the model - not a proxy, or a copy of one."));
                return null;
            }

            if (!m.IsSplit)
            {
                ed.WriteMessage(MseLoc.T("\nThis is the proxy of a regular break or corridor end - use MSE_EDITMODE and MSE_DELETEBREAK for those."));
                return null;
            }

            return m;
        }
    }
}

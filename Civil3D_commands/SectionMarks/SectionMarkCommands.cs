using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Civil3D_commands.AssociativeBreaks;
using Civil3D_commands.Shared;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;
using Alignment = Autodesk.Civil.DatabaseServices.Alignment;
using ObjectId = Autodesk.AutoCAD.DatabaseServices.ObjectId;
using ProfileView = Autodesk.Civil.DatabaseServices.ProfileView;
using SampleLine = Autodesk.Civil.DatabaseServices.SampleLine;
using SampleLineGroup = Autodesk.Civil.DatabaseServices.SampleLineGroup;
using Site = Autodesk.Civil.DatabaseServices.Site;

[assembly: CommandClass(typeof(Civil3D_commands.SectionMarks.SectionMarkCommands))]

namespace Civil3D_commands.SectionMarks
{
    /// <summary>
    /// Отметки разрезов на продольном профиле. Всё сводится к двум командам:
    /// MSE_SECTIONMARKS — вынести сечения на вид, MSE_SECTIONMARKEDIT — править
    /// их отображение. Подробности — README.md модуля.
    /// </summary>
    public class SectionMarkCommands
    {
        /// <summary>Включить оверрул и реактор. Идемпотентно, зовётся из каждой команды.</summary>
        internal static SectionMarkReactor Activate(Document doc)
        {
            SectionMarkGrips.Enable();
            return SectionMarkReactor.For(doc);
        }

        // =================================================================
        //  MSE_SECTIONMARKS — вынести поперечные сечения на вид профиля
        // =================================================================
        [CommandMethod("MSE_SECTIONMARKS")]
        public void CreateMarks()
        {
            Document doc = AcAp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            SectionMarkReactor reactor = Activate(doc);

            var opt = new PromptEntityOptions(MseLoc.T("\nSelect the profile view to place the sections on"));
            opt.SetRejectMessage(MseLoc.T("\nA ProfileView is required"));
            opt.AddAllowedClass(typeof(ProfileView), true);
            PromptEntityResult res = ed.GetEntity(opt);
            if (res.Status != PromptStatus.OK) return;
            ObjectId pvId = res.ObjectId;

            // Откуда брать сечения. Указание в плане — основной путь: так выбирают
            // сечения соседней трассы; «Группа» — когда их много и щёлкать лень.
            var kw = new PromptKeywordOptions(MseLoc.T("\nSections: Pick in plan / Group of sample lines / Own alignment?"));
            kw.Keywords.Add("Pick", MseLoc.T("Pick"), MseLoc.T("Pick"));
            kw.Keywords.Add("Group", MseLoc.T("Group"), MseLoc.T("Group"));
            kw.Keywords.Add("Own", MseLoc.T("Own"), MseLoc.T("Own"));
            kw.Keywords.Default = "Pick";   // глобальное имя, не подпись
            PromptResult kr = ed.GetKeywords(kw);
            if (kr.Status != PromptStatus.OK) return;

            List<ObjectId> lineIds;
            switch (kr.StringResult)
            {
                case "Group": lineIds = PickGroups(doc, pvId, false); break;
                case "Own": lineIds = PickGroups(doc, pvId, true); break;
                default: lineIds = PickInPlan(ed, db); break;
            }

            if (lineIds == null || lineIds.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo sample lines selected."));
                return;
            }

            int created = 0, updated = 0;
            var missed = new List<string>();

            using (reactor.Suspend())
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var pv = (ProfileView)tr.GetObject(pvId, OpenMode.ForRead);
                List<SectionMark> marks = SectionMarkStore.LoadAll(tr, db);
                string blockName = SectionMarkStore.GetDefaultBlock(tr, db);

                foreach (ObjectId slId in lineIds)
                {
                    var sl = tr.GetObject(slId, OpenMode.ForRead) as SampleLine;
                    if (sl == null) continue;

                    SectionMark m = marks.Find(x =>
                        x.SampleLineHandle == sl.Handle && x.ProfileViewHandle == pv.Handle);

                    bool isNew = m == null;
                    if (isNew)
                    {
                        m = new SectionMark
                        {
                            ProfileViewHandle = pv.Handle,
                            SampleLineHandle = sl.Handle,
                            BlockName = blockName
                        };
                    }

                    if (!SectionMarkBuilder.Sync(tr, db, m)) continue;

                    // Ничего не нарисовано: линия не пересекает трассу вида или
                    // пересечение за краем вида. Новую запись не заводим.
                    if (m.BlockHandle.Value == 0 && isNew)
                    {
                        missed.Add(sl.Name);
                        continue;
                    }

                    if (isNew) marks.Add(m);
                    SectionMarkStore.Save(tr, db, m);
                    if (isNew) created++; else updated++;
                }

                tr.Commit();
                reactor.Reindex(marks);
            }

            ed.WriteMessage(MseLoc.F("\nSections placed: {0}, updated: {1}.", created, updated));
            if (missed.Count > 0)
                ed.WriteMessage(MseLoc.F("\nNot crossing the view alignment or beyond its edge ({0}): {1}", missed.Count, string.Join(", ", missed)));
            ed.WriteMessage(MseLoc.T("\nBlock, direction, delete: MSE_SECTIONMARKEDIT."));
        }

        /// <summary>Линии выборки, указанные мышью в плане.</summary>
        private static List<ObjectId> PickInPlan(Editor ed, Database db)
        {
            var so = new PromptSelectionOptions
            {
                MessageForAdding = MseLoc.T("\nSelect sample lines (sections) in the plan")
            };
            PromptSelectionResult sr = ed.GetSelection(so);
            if (sr.Status != PromptStatus.OK) return null;

            var result = new List<ObjectId>();
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in sr.Value.GetObjectIds())
                    if (tr.GetObject(id, OpenMode.ForRead) is SampleLine) result.Add(id);

                tr.Commit();
            }

            return result;
        }

        /// <summary>
        /// Группы линий выборки в окне с флажками. ownOnly — только трассы вида.
        /// </summary>
        private static List<ObjectId> PickGroups(Document doc, ObjectId pvId, bool ownOnly)
        {
            Database db = doc.Database;

            var labels = new List<string>();
            var groups = new List<ObjectId>();

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                var pv = (ProfileView)tr.GetObject(pvId, OpenMode.ForRead);

                foreach (ObjectId alId in AllAlignmentIds(tr))
                {
                    if (ownOnly && alId != pv.AlignmentId) continue;

                    var al = tr.GetObject(alId, OpenMode.ForRead) as Alignment;
                    if (al == null) continue;

                    foreach (ObjectId gId in al.GetSampleLineGroupIds())
                    {
                        var g = tr.GetObject(gId, OpenMode.ForRead) as SampleLineGroup;
                        if (g == null) continue;

                        labels.Add(string.Format(MseLoc.T("Alignment \"{0}\" - group \"{1}\" ({2} lines)"),
                                                 al.Name, g.Name, g.GetSampleLineIds().Count));
                        groups.Add(gId);
                    }
                }

                tr.Commit();
            }

            if (groups.Count == 0)
            {
                doc.Editor.WriteMessage(MseLoc.T("\nNo sample line groups found."));
                return null;
            }

            List<int> chosen = CheckListDialog.Show(
                MseLoc.T("Sample line groups"),
                MseLoc.T("Check the groups whose sections should be placed on the profile view."),
                labels, null);
            if (chosen == null) return null;

            var result = new List<ObjectId>();
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (int i in chosen)
                {
                    var g = (SampleLineGroup)tr.GetObject(groups[i], OpenMode.ForRead);
                    foreach (ObjectId id in g.GetSampleLineIds()) result.Add(id);
                }

                tr.Commit();
            }

            return result;
        }

        /// <summary>Все трассы чертежа, в том числе лежащие в площадках.</summary>
        private static List<ObjectId> AllAlignmentIds(Transaction tr)
        {
            var seen = new HashSet<ObjectId>();
            var result = new List<ObjectId>();
            CivilDocument civ = CivilApplication.ActiveDocument;

            foreach (ObjectId id in civ.GetAlignmentIds())
                if (seen.Add(id)) result.Add(id);

            foreach (ObjectId id in civ.GetSitelessAlignmentIds())
                if (seen.Add(id)) result.Add(id);

            foreach (ObjectId siteId in civ.GetSiteIds())
            {
                var site = tr.GetObject(siteId, OpenMode.ForRead) as Site;
                if (site == null) continue;

                foreach (ObjectId id in site.GetAlignmentIds())
                    if (seen.Add(id)) result.Add(id);
            }

            return result;
        }

        // =================================================================
        //  MSE_SECTIONMARKEDIT — редактировать отображение сечений
        // =================================================================
        [CommandMethod("MSE_SECTIONMARKEDIT")]
        public void EditMarks()
        {
            Document doc = AcAp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            SectionMarkReactor reactor = Activate(doc);

            while (true)
            {
                var kw = new PromptKeywordOptions(
                    MseLoc.T("\nSection marks: Block / Flip arrows / Delete / Refresh (Enter to exit)"));
                kw.AllowNone = true;
                kw.Keywords.Add("Block", MseLoc.T("Block"), MseLoc.T("Block"));
                kw.Keywords.Add("Flip", MseLoc.T("Flip"), MseLoc.T("Flip"));
                kw.Keywords.Add("Delete", MseLoc.T("Delete"), MseLoc.T("Delete"));
                kw.Keywords.Add("Refresh", MseLoc.T("Refresh"), MseLoc.T("Refresh"));

                PromptResult res = ed.GetKeywords(kw);
                if (res.Status != PromptStatus.Keyword) return;

                switch (res.StringResult)
                {
                    case "Block": ChooseBlockCore(doc, reactor); break;
                    case "Flip": FlipCore(doc, reactor); break;
                    case "Delete": DeleteCore(doc, reactor); break;
                    case "Refresh": RefreshCore(doc, reactor); break;
                }
            }
        }

        /// <summary>Блок отметки из блоков чертежа: ко всем отметкам и по умолчанию.</summary>
        private static void ChooseBlockCore(Document doc, SectionMarkReactor reactor)
        {
            Editor ed = doc.Editor;
            Database db = doc.Database;

            List<string> blocks;
            string current;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                blocks = SectionMarkBuilder.ListBlocks(tr, db);
                current = SectionMarkStore.GetDefaultBlock(tr, db);
                tr.Commit();
            }

            int pre = blocks.FindIndex(n => string.Equals(n, current, StringComparison.OrdinalIgnoreCase));
            int pick = PickListDialog.Show(
                MseLoc.T("Section mark block"),
                MseLoc.T("The block is taken from the drawing. The section name is written to its attribute (NAME, or the first one if there is none)."),
                blocks, pre);
            if (pick < 0) return;

            string chosen = blocks[pick];
            int changed = 0;

            using (reactor.Suspend())
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                SectionMarkStore.SetDefaultBlock(tr, db, chosen);

                List<SectionMark> marks = SectionMarkStore.LoadAll(tr, db);
                foreach (SectionMark m in marks)
                {
                    m.BlockName = chosen;
                    if (SectionMarkBuilder.Sync(tr, db, m)) { SectionMarkStore.Save(tr, db, m); changed++; }
                }

                tr.Commit();
                reactor.Reindex(marks);
            }

            ed.WriteMessage(MseLoc.F("\nBlock \"{0}\" set as default; marks replaced: {1}.", chosen, changed));
        }

        /// <summary>Развернуть стрелки отметки, указанной по любой её части.</summary>
        private static void FlipCore(Document doc, SectionMarkReactor reactor)
        {
            Editor ed = doc.Editor;
            Database db = doc.Database;

            PromptEntityResult res = ed.GetEntity(MseLoc.T("\nSelect a mark block, tick or arrow"));
            if (res.Status != PromptStatus.OK) return;

            bool done = false;
            using (reactor.Suspend())
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<SectionMark> marks = SectionMarkStore.LoadAll(tr, db);
                SectionMark m = FindByDrawnPart(marks, res.ObjectId.Handle);

                if (m != null)
                {
                    m.Reverse = !m.Reverse;
                    if (SectionMarkBuilder.Sync(tr, db, m)) { SectionMarkStore.Save(tr, db, m); done = true; }
                }

                tr.Commit();
                reactor.Reindex(marks);
            }

            ed.WriteMessage(done ? MseLoc.T("\nView direction changed.") : MseLoc.T("\nThis is not part of a section mark."));
        }

        /// <summary>
        /// Удалить отметку, указанную по любой её части, или все отметки вида профиля.
        /// Линия выборки при этом остаётся: удаляется только вынос на профиль.
        /// </summary>
        private static void DeleteCore(Document doc, SectionMarkReactor reactor)
        {
            Editor ed = doc.Editor;
            Database db = doc.Database;

            var opt = new PromptEntityOptions(MseLoc.T("\nSelect a mark block or tick [View = all marks of a profile view]"));
            opt.Keywords.Add("View", MseLoc.T("View"), MseLoc.T("View"));
            opt.AllowNone = false;
            PromptEntityResult res = ed.GetEntity(opt);

            Handle pvHandle = new Handle(0);
            Handle picked = new Handle(0);

            if (res.Status == PromptStatus.Keyword)
            {
                var po = new PromptEntityOptions(MseLoc.T("\nSelect a profile view"));
                po.SetRejectMessage(MseLoc.T("\nA ProfileView is required"));
                po.AddAllowedClass(typeof(ProfileView), true);
                PromptEntityResult pr = ed.GetEntity(po);
                if (pr.Status != PromptStatus.OK) return;
                pvHandle = pr.ObjectId.Handle;
            }
            else if (res.Status == PromptStatus.OK)
            {
                picked = res.ObjectId.Handle;
            }
            else
            {
                return;
            }

            int removed = 0;
            using (reactor.Suspend())
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<SectionMark> marks = SectionMarkStore.LoadAll(tr, db);

                List<SectionMark> victims = pvHandle.Value != 0
                    ? marks.Where(x => x.ProfileViewHandle == pvHandle).ToList()
                    : new List<SectionMark>();

                if (picked.Value != 0)
                {
                    SectionMark one = FindByDrawnPart(marks, picked);
                    if (one != null) victims.Add(one);
                }

                foreach (SectionMark m in victims)
                {
                    SectionMarkBuilder.EraseDrawn(tr, db, m);
                    SectionMarkStore.Remove(tr, db, m);
                    marks.Remove(m);
                    removed++;
                }

                tr.Commit();
                reactor.Reindex(marks);
            }

            ed.WriteMessage(removed > 0 ? MseLoc.F("\nMarks deleted: {0}.", removed) : MseLoc.T("\nThis is not part of a section mark."));
        }

        /// <summary>Перерисовать все отметки: вернуть стёртое, убрать осиротевшие.</summary>
        private static void RefreshCore(Document doc, SectionMarkReactor reactor)
        {
            Editor ed = doc.Editor;
            Database db = doc.Database;

            int ok = 0, removed = 0;
            using (reactor.Suspend())
            using (doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<SectionMark> marks = SectionMarkStore.LoadAll(tr, db);
                foreach (SectionMark m in new List<SectionMark>(marks))
                {
                    SectionMarkBuilder.ReadTicks(tr, db, m);

                    if (SectionMarkBuilder.Sync(tr, db, m))
                    {
                        SectionMarkStore.Save(tr, db, m);
                        ok++;
                    }
                    else
                    {
                        SectionMarkBuilder.EraseDrawn(tr, db, m);
                        SectionMarkStore.Remove(tr, db, m);
                        marks.Remove(m);
                        removed++;
                    }
                }

                tr.Commit();
                reactor.Reindex(marks);
            }

            ed.WriteMessage(MseLoc.F("\nMarks redrawn: {0}, orphans deleted: {1}.", ok, removed));
        }

        /// <summary>Отметка, чьей нарисованной частью (блок, чёрточка, стрелка) является объект.</summary>
        private static SectionMark FindByDrawnPart(List<SectionMark> marks, Handle picked)
        {
            return marks.Find(x =>
            {
                foreach (var link in x.Links())
                    if (link.Key == picked && link.Value <= MarkPart.BotArrow) return true;
                return false;
            });
        }

        // =================================================================
        //  MSE_SECTIONMARKDIAG — состояние модуля
        // =================================================================
        [CommandMethod("MSE_SECTIONMARKDIAG")]
        public void Diag()
        {
            Document doc = AcAp.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;

            // Намеренно без Activate: диагностика не должна сама включать то, о чём спрашивает.
            ed.WriteMessage(MseLoc.F("\nTick overrule enabled: {0}\nMark events: {1}, syncs: {2}, deletions: {3}\nLast error: {4}", SectionMarkGrips.IsRegistered, SectionMarkReactor.Events, SectionMarkReactor.Syncs, SectionMarkReactor.Deletes, SectionMarkReactor.LastError ?? MseLoc.T("(none)")));

            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                ed.WriteMessage(MseLoc.F("\nMarks in drawing: {0}", SectionMarkStore.LoadAll(tr, doc.Database).Count));
                ed.WriteMessage(MseLoc.F("\nDefault block: {0}", SectionMarkStore.GetDefaultBlock(tr, doc.Database)));
                tr.Commit();
            }
        }
    }
}

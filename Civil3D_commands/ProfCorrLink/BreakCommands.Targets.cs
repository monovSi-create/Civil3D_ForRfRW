using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.Shared;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3D_commands.AssociativeBreaks
{
    public partial class BreakCommands
    {
        // ------------------------------------------------------------------
        //  ПЕРЕСТРОИТЬ КОРИДОРЫ
        //
        //  Правки связей, разрывов и смен отметки коридор не перестраивают
        //  (см. CorridorRebuild): на длинной трассе одно перестроение занимает
        //  минуты, а правок за заход бывает много. Здесь — одно перестроение
        //  после всех правок.
        // ------------------------------------------------------------------
        [CommandMethod("MSE_REBUILD")]
        public void RebuildCorridors()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            RebuildCore(doc, BreakSession.Current);
        }

        /// <summary>Цели элемента конструкции сразу всем участкам коридора (то же, что ветка Targets в MSE_EDITMODE).</summary>
        [CommandMethod("MSE_TARGETS")]
        public void SetCorridorTargets()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            TargetsCore(doc, BreakSession.Current);
        }

        private static void RebuildCore(Document doc, BreakSession session)
        {
            var ed = doc.Editor;

            List<Handle> extra = session == null
                ? new List<Handle>()
                : session.Links.Select(l => l.CorridorHandle).Distinct().ToList();

            ed.WriteMessage(MseLoc.T("\nRebuilding corridors - this can take a while..."));

            string errors;
            int done;
            IDisposable guard = session != null ? session.Suspend() : null;
            try { done = CorridorRebuild.RebuildAll(doc, extra, out errors); }
            finally { if (guard != null) guard.Dispose(); }

            ed.WriteMessage(done == 0 ? MseLoc.T("\nNothing to rebuild: no corridor is waiting for it.") : MseLoc.F("\nCorridors rebuilt: {0}. Automatic rebuild is back on.", done));

            if (errors != null) ed.WriteMessage(MseLoc.F("\nErrors: {0}", errors));

            // Коридор перестроен, отметки могли измениться — уже нарисованные георешётки
            // (в виде профиля и в модели) перерисовываются по новому коридору.
            if (done > 0 && session != null)
                foreach (BreakLink link in session.Links.ToList())
                {
                    try { GeogridProfile.RefreshIfPresent(doc, link, session); }
                    catch (System.Exception) { }
                }

            ed.Regen();
        }

        // ------------------------------------------------------------------
        //  ЦЕЛИ ВСЕХ УЧАСТКОВ КОРИДОРА
        //
        //  Одна цель одного элемента конструкции задаётся сразу всем участкам
        //  выбранного коридора: элемент -> графа цели -> профиль, трасса,
        //  поверхность или объект чертежа. Участки без такого элемента
        //  пропускаются. Коридор после этого не перестраивается (MSE_REBUILD).
        // ------------------------------------------------------------------
        private sealed class TargetSlot
        {
            public string Group, Element, Logical, Display;
            public SubassemblyLogicalNameType Type;
            public int Regions;

            public string ElementKey { get { return Group + "\u0001" + Element; } }

            public bool Matches(SubassemblyTargetInfo i)
            {
                return (i.AssemblyGroupName ?? "") == Group && (i.SubassemblyName ?? "") == Element &&
                       (i.LogicalName ?? "") == Logical && i.TargetType == Type;
            }
        }

        private sealed class Candidate
        {
            public ObjectId Id;
            public string Label;
        }

        private static void TargetsCore(Document doc, BreakSession session)
        {
            var ed = doc.Editor;
            var db = doc.Database;
            var civDoc = CivilApplication.ActiveDocument;

            // ---- 1) коридор ----
            Handle corridorHandle = ChooseCorridor(doc, session);
            if (corridorHandle.Value == 0) return;

            // ---- 2) что есть в коридоре и что можно назначить (чтение) ----
            string corridorName;
            List<TargetSlot> slots;
            List<Candidate> profiles = new List<Candidate>(), alignments = new List<Candidate>(), surfaces = new List<Candidate>();

            using (var tr = db.TransactionManager.StartTransaction())
            {
                var corridor = MseHandles.Open<Corridor>(tr, db, corridorHandle, OpenMode.ForRead);
                if (corridor == null) { ed.WriteMessage(MseLoc.T("\nCorridor not found.")); return; }

                corridorName = corridor.Name;
                slots = CollectSlots(corridor);

                foreach (ObjectId aid in civDoc.GetAlignmentIds())
                {
                    var al = tr.GetObject(aid, OpenMode.ForRead) as Alignment;
                    if (al == null) continue;

                    alignments.Add(new Candidate { Id = aid, Label = al.Name });
                    foreach (ObjectId pid in al.GetProfileIds())
                    {
                        var p = tr.GetObject(pid, OpenMode.ForRead) as Autodesk.Civil.DatabaseServices.Profile;
                        if (p != null) profiles.Add(new Candidate { Id = pid, Label = al.Name + " / " + p.Name });
                    }
                }

                foreach (ObjectId sid in civDoc.GetSurfaceIds())
                {
                    var s = tr.GetObject(sid, OpenMode.ForRead) as Autodesk.Civil.DatabaseServices.Entity;
                    if (s != null) surfaces.Add(new Candidate { Id = sid, Label = s.Name });
                }

                tr.Commit();
            }

            if (slots.Count == 0)
            {
                ed.WriteMessage(MseLoc.F("\nCorridor \"{0}\" has no assembly targets to set.", corridorName));
                return;
            }

            // ---- 3) элемент конструкции ----
            var elements = slots.GroupBy(s => s.ElementKey).Select(g => g.First()).ToList();

            ed.WriteMessage(MseLoc.F("\nApplied elements of corridor \"{0}\":", corridorName));
            for (int i = 0; i < elements.Count; i++)
                ed.WriteMessage(MseLoc.F("\n  {0}. {1}{2}  (target slots: {3})", (i + 1), (string.IsNullOrEmpty(elements[i].Group) ? "" : elements[i].Group + " / "), elements[i].Element, slots.Count(s => s.ElementKey == elements[i].ElementKey)));

            int e = AskNumber(ed, MseLoc.T("\nElement number"), elements.Count);
            if (e < 1) return;
            TargetSlot element = elements[e - 1];

            // ---- 4) графа цели этого элемента ----
            List<TargetSlot> mine = slots.Where(s => s.ElementKey == element.ElementKey).ToList();

            ed.WriteMessage(MseLoc.F("\nTarget slots of \"{0}\":", element.Element));
            for (int i = 0; i < mine.Count; i++)
                ed.WriteMessage(MseLoc.F("\n  {0}. {1}  [{2}]  - regions: {3}", (i + 1), mine[i].Display, TypeName(mine[i].Type), mine[i].Regions));

            int s1 = AskNumber(ed, MseLoc.T("\nTarget slot number"), mine.Count);
            if (s1 < 1) return;
            TargetSlot slot = mine[s1 - 1];

            // ---- 5) профиль / трасса / поверхность / объект ----
            List<Candidate> pool = PoolFor(slot.Type, profiles, alignments, surfaces);
            string what = slot.Type == SubassemblyLogicalNameType.Surface ? "surfaces"
                        : slot.Type == SubassemblyLogicalNameType.Alignment || slot.Type == SubassemblyLogicalNameType.Offset ||
                          slot.Type == SubassemblyLogicalNameType.OffsetPipe ? "alignments" : "profiles";

            ed.WriteMessage(MseLoc.F("\nAvailable {0} for \"{1}\":", what, slot.Display));
            for (int i = 0; i < pool.Count; i++) ed.WriteMessage("\n  " + (i + 1) + ". " + pool[i].Label);
            if (pool.Count == 0) ed.WriteMessage(MseLoc.T("\n  (none in the drawing)"));

            ObjectId source = ChooseSource(ed, pool, out string sourceLabel);
            if (source.IsNull) return;

            // ---- 6) назначение всем участкам ----
            int regions = 0, baselines = 0, skipped = 0;

            try
            {
                using (doc.LockDocument())
                using (session != null ? session.Suspend() : null)
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var corridor = CorridorRebuild.OpenHeld(tr, db, corridorHandle);

                    foreach (Baseline bl in corridor.Baselines)
                    {
                        bool touched = false;
                        foreach (BaselineRegion r in bl.BaselineRegions)
                        {
                            SubassemblyTargetInfoCollection infos = r.GetTargets();
                            bool changed = false;

                            for (int k = 0; k < infos.Count; k++)
                            {
                                if (!slot.Matches(infos[k])) continue;
                                infos[k].TargetIds = new ObjectIdCollection(new[] { source });
                                changed = true;
                            }

                            if (!changed) { skipped++; continue; }

                            r.SetTargets(infos);
                            regions++;
                            touched = true;
                        }

                        if (touched) baselines++;
                    }

                    CorridorRebuild.Defer(corridor);
                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage(MseLoc.F("\nFailed to set the targets: {0}", ex.Message));
                return;
            }

            ed.WriteMessage(MseLoc.F("\n\"{0}\" of \"{1}\" = {2}: regions updated {3} (baselines {4}){5}.", slot.Display, element.Element, sourceLabel, regions, baselines, (skipped > 0 ? MseLoc.F(", regions without this element {0}", skipped) : "")));
        }

        private static Handle ChooseCorridor(Document doc, BreakSession session)
        {
            var ed = doc.Editor;
            var db = doc.Database;

            BreakLink active = session == null ? null : session.ActiveLink;
            string activeName = null;
            if (active != null)
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var c = MseHandles.Open<Corridor>(tr, db, active.CorridorHandle, OpenMode.ForRead);
                    activeName = c == null ? null : c.Name;
                    tr.Commit();
                }

            var peo = new PromptEntityOptions(activeName != null ? MseLoc.F("\nSelect a corridor (Enter - \"{0}\")", activeName) : MseLoc.T("\nSelect a corridor"));
            peo.SetRejectMessage(MseLoc.T("\nA corridor is required."));
            peo.AddAllowedClass(typeof(Corridor), true);
            peo.AllowNone = activeName != null;

            PromptEntityResult r = ed.GetEntity(peo);
            if (r.Status == PromptStatus.None && active != null) return active.CorridorHandle;
            if (r.Status != PromptStatus.OK) return new Handle(0);

            using (var tr = db.TransactionManager.StartTransaction())
            {
                Handle h = tr.GetObject(r.ObjectId, OpenMode.ForRead).Handle;
                tr.Commit();
                return h;
            }
        }

        /// <summary>Все цели всех участков: по строке на (элемент, графа, вид), с числом участков, где она есть.</summary>
        private static List<TargetSlot> CollectSlots(Corridor corridor)
        {
            var map = new Dictionary<string, TargetSlot>();
            var order = new List<TargetSlot>();

            foreach (Baseline bl in corridor.Baselines)
                foreach (BaselineRegion r in bl.BaselineRegions)
                {
                    SubassemblyTargetInfoCollection infos;
                    try { infos = r.GetTargets(); }
                    catch (System.Exception) { continue; }

                    for (int k = 0; k < infos.Count; k++)
                    {
                        SubassemblyTargetInfo i = infos[k];
                        var slot = new TargetSlot
                        {
                            Group = i.AssemblyGroupName ?? "",
                            Element = i.SubassemblyName ?? "",
                            Logical = i.LogicalName ?? "",
                            Display = string.IsNullOrEmpty(i.DisplayName) ? (i.LogicalName ?? "") : i.DisplayName,
                            Type = i.TargetType
                        };

                        string key = slot.ElementKey + "\u0001" + slot.Logical + "\u0001" + (int)slot.Type;
                        TargetSlot known;
                        if (!map.TryGetValue(key, out known)) { map[key] = known = slot; order.Add(slot); }
                        known.Regions++;
                    }
                }

            return order;
        }

        private static List<Candidate> PoolFor(SubassemblyLogicalNameType type, List<Candidate> profiles,
                                               List<Candidate> alignments, List<Candidate> surfaces)
        {
            switch (type)
            {
                case SubassemblyLogicalNameType.Surface: return surfaces;
                case SubassemblyLogicalNameType.Alignment:
                case SubassemblyLogicalNameType.Offset:
                case SubassemblyLogicalNameType.OffsetPipe: return alignments;
                default: return profiles;   // Profile, Elevation, ElevationPipe
            }
        }

        private static string TypeName(SubassemblyLogicalNameType type)
        {
            switch (type)
            {
                case SubassemblyLogicalNameType.Surface: return MseLoc.T("surface");
                case SubassemblyLogicalNameType.Alignment: return MseLoc.T("alignment");
                case SubassemblyLogicalNameType.Profile: return MseLoc.T("profile");
                case SubassemblyLogicalNameType.Offset: return MseLoc.T("offset");
                case SubassemblyLogicalNameType.Elevation: return MseLoc.T("elevation");
                case SubassemblyLogicalNameType.OffsetPipe: return MseLoc.T("pipe offset");
                case SubassemblyLogicalNameType.ElevationPipe: return MseLoc.T("pipe elevation");
                default: return type.ToString();
            }
        }

        private static int AskNumber(Editor ed, string message, int max)
        {
            var pio = new PromptIntegerOptions(message + " (1-" + max + ")")
            {
                LowerLimit = 1,
                UpperLimit = max,
                AllowNone = false
            };

            PromptIntegerResult r = ed.GetInteger(pio);
            return r.Status == PromptStatus.OK ? r.Value : 0;
        }

        /// <summary>Номер из списка либо ключевое слово Object — выбрать объект чертежа (полилиния, 3D-полилиния, линия объекта).</summary>
        private static ObjectId ChooseSource(Editor ed, List<Candidate> pool, out string label)
        {
            label = null;

            var pio = new PromptIntegerOptions(MseLoc.T("\nSource number or [Object]"))
            {
                LowerLimit = 1,
                UpperLimit = Math.Max(1, pool.Count),
                AllowNone = false
            };
            pio.Keywords.Add("Object", MseLoc.T("Object"), MseLoc.T("Object"));
            if (pool.Count == 0) pio.Keywords.Default = "Object";

            PromptIntegerResult r = ed.GetInteger(pio);

            if (r.Status == PromptStatus.OK && r.Value >= 1 && r.Value <= pool.Count)
            {
                label = pool[r.Value - 1].Label;
                return pool[r.Value - 1].Id;
            }

            if (r.Status != PromptStatus.Keyword) return ObjectId.Null;

            var peo = new PromptEntityOptions(MseLoc.T("\nSelect a drawing object (polyline, 3D polyline, feature line...)"));
            PromptEntityResult er = ed.GetEntity(peo);
            if (er.Status != PromptStatus.OK) return ObjectId.Null;

            label = MseLoc.F("object {0} {1}", er.ObjectId.ObjectClass.DxfName, er.ObjectId.Handle);
            return er.ObjectId;
        }
    }
}

using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.Civil.DatabaseServices;
using Civil3D_commands.Shared;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3D_commands.AssociativeBreaks
{
    /// <summary>
    /// Отложенное перестроение коридоров. Каждое перестроение коридора с длинной трассой занимает минуты,
    /// а правка связи, разрыва или смены отметки меняет профиль и области по нескольку раз подряд, поэтому
    /// автоперестроение (<c>Corridor.RebuildAutomatic</c>) на время правок выключается, а сам коридор
    /// перестраивается одной командой <c>MSE_REBUILD</c> после всех правок.
    ///
    /// Исходное значение <c>RebuildAutomatic</c> запоминается при первом выключении и возвращается после
    /// перестроения. Память живёт до закрытия Civil 3D: если сеанс закрыли раньше, у коридора останется
    /// выключенное автоперестроение, и <c>MSE_REBUILD</c> в новом сеансе включает его обратно (для связанных
    /// коридоров чертежа).
    /// </summary>
    internal static class CorridorRebuild
    {
        // Коридор (Handle) -> значение RebuildAutomatic до того, как мы его выключили.
        private static readonly Dictionary<long, bool> Original = new Dictionary<long, bool>();

        // Коридоры, у которых правка действительно просила перестроения.
        private static readonly HashSet<long> Dirty = new HashSet<long>();

        /// <summary>Сколько коридоров сейчас держится без автоперестроения.</summary>
        public static int HeldCount { get { return Original.Count; } }

        public static bool AnyPending { get { return Original.Count > 0; } }

        /// <summary>Коридор открыт на запись: выключить ему автоперестроение (один раз запомнив прежнее значение).</summary>
        public static void Hold(Corridor corridor)
        {
            if (corridor == null) return;

            try
            {
                long h = corridor.Handle.Value;
                if (!Original.ContainsKey(h)) Original[h] = corridor.RebuildAutomatic;
                if (corridor.RebuildAutomatic) corridor.RebuildAutomatic = false;
            }
            catch (System.Exception)
            {
                // Нет прав на запись и т. п. — правка пойдёт как раньше, просто с автоперестроением.
            }
        }

        /// <summary>Вместо <c>corridor.Rebuild()</c>: коридор помечается «требует перестроения», а само оно откладывается.</summary>
        public static void Defer(Corridor corridor)
        {
            if (corridor == null) return;
            Hold(corridor);
            try { Dirty.Add(corridor.Handle.Value); } catch (System.Exception) { }

            try
            {
                AcAp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(Reminder);
            }
            catch (System.Exception) { }
        }

        /// <summary>Открыть коридор на запись и сразу выключить ему автоперестроение.</summary>
        public static Corridor OpenHeld(Transaction tr, Database db, Handle handle)
        {
            var corridor = MseHandles.Open<Corridor>(tr, db, handle, OpenMode.ForWrite);
            Hold(corridor);
            return corridor;
        }

        /// <summary>Выключить автоперестроение у коридоров по Handle (включение режима правки связи).</summary>
        public static void HoldByHandles(Document doc, IEnumerable<Handle> corridors)
        {
            if (doc == null) return;

            try
            {
                using (doc.LockDocument())
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    foreach (Handle h in corridors)
                    {
                        if (h.Value == 0) continue;
                        Hold(MseHandles.Open<Corridor>(tr, doc.Database, h, OpenMode.ForWrite));
                    }

                    tr.Commit();
                }
            }
            catch (System.Exception)
            {
            }
        }

        /// <summary>
        /// Перестроить все удерживаемые коридоры (и те, что названы в <paramref name="extra"/>) и вернуть
        /// им прежнее автоперестроение. Возвращает число перестроенных.
        /// </summary>
        public static int RebuildAll(Document doc, IEnumerable<Handle> extra, out string errors)
        {
            errors = null;
            var known = new HashSet<long>(Original.Keys);
            known.UnionWith(Dirty);
            var handles = new HashSet<long>(known);
            if (extra != null)
                foreach (Handle h in extra) if (h.Value != 0) handles.Add(h.Value);

            int done = 0;
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                foreach (long value in handles)
                {
                    try
                    {
                        var corridor = MseHandles.Open<Corridor>(tr, doc.Database, new Handle(value), OpenMode.ForWrite);
                        if (corridor == null) continue;

                        // Коридор не из этого сеанса: перестраиваем, только если ему кто-то выключил автоперестроение
                        // (сеанс закрыли до MSE_REBUILD); обычный коридор не трогаем.
                        if (!known.Contains(value) && corridor.RebuildAutomatic) continue;

                        // Автоперестроение выключено — Rebuild явный и один; затем прежнее значение.
                        if (corridor.RebuildAutomatic) corridor.RebuildAutomatic = false;
                        corridor.Rebuild();

                        bool original;
                        corridor.RebuildAutomatic = !Original.TryGetValue(value, out original) || original;
                        done++;
                    }
                    catch (System.Exception ex)
                    {
                        errors = (errors == null ? "" : errors + "; ") + ex.Message;
                    }
                }

                tr.Commit();
            }

            Original.Clear();
            Dirty.Clear();
            return done;
        }

        public static string Reminder
        {
            get
            {
                return MseLoc.F("\nCorridor rebuild is deferred ({0} held). Run MSE_REBUILD when all edits are done.", HeldCount);
            }
        }
    }
}

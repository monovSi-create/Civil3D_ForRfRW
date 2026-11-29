using Autodesk.AutoCAD.DatabaseServices;

namespace Civil3D_commands
{
    /// <summary>
    /// Слои плагина. 29 ноября 2026 слои переименованы из <c>RW_*</c> в <c>MSE_*</c> (имя аддона). В уже размеченных
    /// чертежах слои со старыми именами есть, и объекты лежат на них: чтобы не плодить второй набор слоёв, при первом
    /// обращении старый слой переименовывается (объекты остаются на нём). Ключи данных (XData, словари) не менялись.
    /// </summary>
    internal static class MseLayers
    {
        private const string NewPrefix = "MSE_";
        private const string OldPrefix = "RW_";

        /// <summary>
        /// Если слоя <paramref name="name"/> ещё нет, а есть прежний <c>RW_*</c> — переименовать прежний.
        /// <paramref name="lt"/> открыта на чтение; переименование открывает запись у самого слоя.
        /// </summary>
        public static void MigrateLegacy(Transaction tr, LayerTable lt, string name)
        {
            try
            {
                if (lt.Has(name) || !name.StartsWith(NewPrefix, System.StringComparison.Ordinal)) return;

                string old = OldPrefix + name.Substring(NewPrefix.Length);
                if (!lt.Has(old)) return;

                var rec = (LayerTableRecord)tr.GetObject(lt[old], OpenMode.ForWrite);
                rec.Name = name;
            }
            catch (System.Exception)
            {
                // Не удалось (слой занят, чертёж только для чтения) — будет создан новый слой.
            }
        }
    }
}

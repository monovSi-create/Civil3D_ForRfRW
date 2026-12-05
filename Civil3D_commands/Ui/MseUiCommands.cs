using Autodesk.AutoCAD.Runtime;

[assembly: CommandClass(typeof(Civil3D_commands.Ui.MseUiCommands))]

namespace Civil3D_commands.Ui
{
    /// <summary>Команды самого плагина (не проектные): лента.</summary>
    public class MseUiCommands
    {
        /// <summary>
        /// Создать вкладку «MSE Стена» заново и открыть её. Нужна, если вкладка пропала
        /// (смена рабочего пространства, сброс ленты) или плагин загружен вручную.
        /// </summary>
        [CommandMethod("MSE_RIBBON")]
        public void ShowRibbon()
        {
            MseRibbon.Create();
            MseRibbon.Activate();

            // Сколько раз вкладка возвращалась сама после смены рабочего пространства.
            Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument?
                .Editor.WriteMessage(MseLoc.F("\nRibbon tab \"MSE Wall\": restored automatically {0} time(s). Error: {1}", MseRibbon.Restored, MseRibbon.LastError ?? MseLoc.T("(none)")));
        }

        /// <summary>
        /// Язык интерфейса плагина и строки без перевода. Язык определяется по коду языка профиля
        /// программы в реестре (русская программа — русский интерфейс, прочие — английский); переопределить его можно
        /// переменной окружения MSE_LANG (ru / en), заданной до запуска программы.
        /// Список непереведённых строк копится по мере работы: чтобы он был полным, сначала
        /// прогоните нужные команды.
        /// </summary>
        [CommandMethod("MSE_LANG")]
        public void ShowLanguage()
        {
            var ed = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument?.Editor;
            if (ed == null) return;

            // Служебная команда: тексты намеренно не идут через таблицу переводов.
            string head = MseLoc.IsRussian
                ? "Интерфейс плагина: русский (переводов в таблице: " + MseLocRu.Table.Count + ")."
                : "Plugin interface: English (Russian entries in the table: " + MseLocRu.Table.Count + ").";
            ed.WriteMessage("\n" + head);

            string[] missing = MseLoc.MissingStrings();
            if (!MseLoc.IsRussian || missing.Length == 0) return;

            string gap = "Нет перевода у строк, показанных в этом сеансе: " + missing.Length;
            ed.WriteMessage("\n" + gap);
            foreach (string s in missing) ed.WriteMessage("\n  " + s);
        }
    }
}

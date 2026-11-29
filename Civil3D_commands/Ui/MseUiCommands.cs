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
                .Editor.WriteMessage(string.Format(
                    "\nRibbon tab \"MSE Wall\": restored automatically {0} time(s). Error: {1}",
                    MseRibbon.Restored, MseRibbon.LastError ?? "(none)"));
        }
    }
}

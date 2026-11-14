using Autodesk.AutoCAD.Runtime;

[assembly: CommandClass(typeof(Civil3D_commands.Ui.RwUiCommands))]

namespace Civil3D_commands.Ui
{
    /// <summary>Команды самого плагина (не проектные): лента.</summary>
    public class RwUiCommands
    {
        /// <summary>
        /// Создать вкладку «RW Стена» заново и открыть её. Нужна, если вкладка пропала
        /// (смена рабочего пространства, сброс ленты) или плагин загружен вручную.
        /// </summary>
        [CommandMethod("RW_RIBBON")]
        public void ShowRibbon()
        {
            RwRibbon.Create();
            RwRibbon.Activate();
        }
    }
}

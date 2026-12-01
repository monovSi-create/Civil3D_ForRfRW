using System;
using System.IO;
using System.Reflection;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(Civil3D_commands.Ui.MseSectionEditorCommand))]

namespace Civil3D_commands.Ui
{
    /// <summary>
    /// MSE_SECTIONEDITOR: окно редактора сечений. Библиотеки редактора лежат в папке SectionEditor рядом
    /// с плагином (в пакете установщика) или, при отладке, в выходной папке MseSa.EditorApp. Загружаются
    /// отражением, чтобы плагин не зависел от WPF-сборки и работал без них.
    /// </summary>
    public class MseSectionEditorCommand
    {
        [CommandMethod("MSE_SECTIONEDITOR")]
        public void OpenEditor()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            Autodesk.AutoCAD.EditorInput.Editor ed = doc == null ? null : doc.Editor;

            try
            {
                string folder = FindEditorFolder();
                if (folder == null)
                {
                    if (ed != null)
                        ed.WriteMessage(MseLoc.T("\nSection editor not found: no SectionEditor folder next to the plugin."));
                    return;
                }

                Assembly asm = Assembly.LoadFrom(Path.Combine(folder, "MseSa.Editor.dll"));
                ApplyLanguage(asm);
                MethodInfo show = asm.GetType("MseSa.Editor.EditorLauncher").GetMethod("Show");

                string acad = Path.GetDirectoryName(typeof(Document).Assembly.Location);
                string output = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MSE_Sections");

                show.Invoke(null, new object[]
                {
                    Path.Combine(folder, "MseSa.Cli.exe"), acad, output, AcApp.MainWindow.Handle, null
                });
            }
            catch (System.Exception ex)
            {
                System.Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                if (ed != null) ed.WriteMessage(MseLoc.F("\nSection editor failed to open: {0}", inner.Message));
            }
        }

        private static bool _languageApplied;

        /// <summary>
        /// Окно редактора говорит на языке Civil 3D. У редактора свой переключатель языка (он запоминается
        /// в файле), поэтому язык программы ставится один раз за сеанс — при первом открытии: иначе каждое
        /// открытие сбрасывало бы выбор, сделанный в самом окне.
        /// </summary>
        private static void ApplyLanguage(Assembly editor)
        {
            if (_languageApplied) return;
            _languageApplied = true;

            try
            {
                Type loc = editor.GetType("MseSa.Editor.Loc");
                PropertyInfo english = loc == null ? null : loc.GetProperty("English");
                if (english != null) english.SetValue(null, !MseLoc.IsRussian, null);
            }
            catch (System.Exception)
            {
                // язык окна — удобство: останется прежним (из файла или по языку системы)
            }
        }

        private static string FindEditorFolder()
        {
            string here = Path.GetDirectoryName(typeof(MseSectionEditorCommand).Assembly.Location);

            string[] candidates =
            {
                Path.Combine(here, "SectionEditor"),
                // Отладка: bin\Debug плагина -> SectionBuilder\MseSa.EditorApp\bin\Release\net48
                Path.GetFullPath(Path.Combine(here, @"..\..\..\SectionBuilder\MseSa.EditorApp\bin\Release\net48"))
            };

            foreach (string c in candidates)
                if (File.Exists(Path.Combine(c, "MseSa.Editor.dll"))) return c;
            return null;
        }
    }
}

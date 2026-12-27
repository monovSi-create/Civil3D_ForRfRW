using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using MseSa.Editor.Wall;
using MseSa.Model;
using MseSa.Templates.Wall;

namespace MseSa.Editor
{
    /// <summary>
    /// Вход для плагина Civil 3D: плагин грузит MseSa.Editor.dll отражением и зовёт этот метод простыми
    /// типами, поэтому ему не нужны ни ссылки на WPF, ни на библиотеки редактора (и один и тот же плагин
    /// годится для 2024 на .NET Framework и для 2025–2026 на .NET 8).
    /// </summary>
    public static class EditorLauncher
    {
        private sealed class FixedHost : IEditorHost
        {
            public string AutodeskDir { get; set; }
            public string GeneratorExe { get; set; }
            public string DefaultOutputDir { get; set; }
        }

        /// <summary>
        /// Открыть редактор (одно окно на сеанс); если он уже открыт — вынести вперёд. Без файла и с файлом
        /// модели сечения открывается редактор с блок-схемой, с файлом конструкции — конструктор стены.
        /// </summary>
        public static void Show(string generatorExe, string autodeskDir, string outputDir, IntPtr owner, string modelFile)
        {
            Window open = (Window)WallDesignerWindow.Active ?? EditorWindow.Active;
            if (open != null && open.IsLoaded)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return;
            }

            var host = new FixedHost
            {
                GeneratorExe = generatorExe,
                AutodeskDir = autodeskDir,
                DefaultOutputDir = outputDir
            };

            string text = string.IsNullOrEmpty(modelFile) ? null : File.ReadAllText(modelFile, Encoding.UTF8);
            Window window = text != null && WallDesignJson.IsDesign(text)
                ? (Window)new WallDesignerWindow(host, WallDesignJson.FromJson(text), modelFile)
                : new EditorWindow(host, text == null ? null : ModelJson.FromJson(text));

            if (owner != IntPtr.Zero) new WindowInteropHelper(window).Owner = owner;
            window.Show();
        }

        /// <summary>Для проверки без Civil 3D: нарисовать конструктор стены в PNG.</summary>
        public static void SnapshotDesigner(WallDesign design, string png)
        {
            var w = new WallDesignerWindow(new FixedHost(), design);
            w.Show();
            SnapshotTool.Render(w, png);
            w.Close();
        }

        /// <summary>Для проверки без Civil 3D: нарисовать конструктор детали узла в PNG.</summary>
        public static void SnapshotPart(WallDesign design, PartKind kind, string png)
        {
            PartEditorDialog.Snapshot(design ?? WallLibrary.SimpleDesign(), kind, png);
        }

        /// <summary>Для проверки без Civil 3D: нарисовать конструктор шаблона с примером в PNG.</summary>
        public static void SnapshotBuilder(SectionModel model, string png)
        {
            var dlg = new TemplateBuilderDialog(new EditorSession(model), "test");
            dlg.Show();
            dlg.FillExample();
            dlg.SelectExample();
            dlg.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            dlg.UpdateLayout();
            var root = (FrameworkElement)dlg.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (FileStream fs = File.Create(png)) enc.Save(fs);
            dlg.Discard();
            dlg.Close();
        }
    }
}

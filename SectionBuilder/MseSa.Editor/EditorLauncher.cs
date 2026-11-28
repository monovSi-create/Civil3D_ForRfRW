using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using MseSa.Model;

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

        /// <summary>Открыть окно редактора (одно на сеанс); если оно уже открыто — вынести вперёд.</summary>
        public static void Show(string generatorExe, string autodeskDir, string outputDir, IntPtr owner, string modelFile)
        {
            EditorWindow open = EditorWindow.Active;
            if (open != null && open.IsLoaded)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return;
            }

            SectionModel model = string.IsNullOrEmpty(modelFile) ? null
                : ModelJson.FromJson(File.ReadAllText(modelFile, Encoding.UTF8));

            var window = new EditorWindow(new FixedHost
            {
                GeneratorExe = generatorExe,
                AutodeskDir = autodeskDir,
                DefaultOutputDir = outputDir
            }, model);

            if (owner != IntPtr.Zero) new WindowInteropHelper(window).Owner = owner;
            window.Show();
        }

        /// <summary>Для проверки без Civil 3D: нарисовать конструктор шаблона с примером в PNG.</summary>
        public static void SnapshotBuilder(SectionModel model, string png)
        {
            var dlg = new TemplateBuilderDialog(new EditorSession(model), "test");
            dlg.Show();
            dlg.FillExample();
            dlg.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            dlg.UpdateLayout();
            var root = (FrameworkElement)dlg.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using (FileStream fs = File.Create(png)) enc.Save(fs);
            dlg.Close();
        }
    }
}

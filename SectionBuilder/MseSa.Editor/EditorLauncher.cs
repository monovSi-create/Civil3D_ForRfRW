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

        private static EditorWindow _window;

        /// <summary>Открыть окно редактора (одно на сеанс); если оно уже открыто — вынести вперёд.</summary>
        public static void Show(string generatorExe, string autodeskDir, string outputDir, IntPtr owner, string modelFile)
        {
            if (_window != null && _window.IsLoaded)
            {
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
                return;
            }

            SectionModel model = string.IsNullOrEmpty(modelFile) ? null
                : ModelJson.FromJson(File.ReadAllText(modelFile, Encoding.UTF8));

            _window = new EditorWindow(new FixedHost
            {
                GeneratorExe = generatorExe,
                AutodeskDir = autodeskDir,
                DefaultOutputDir = outputDir
            }, model);

            if (owner != IntPtr.Zero) new WindowInteropHelper(_window).Owner = owner;
            _window.Closed += (s, e) => _window = null;
            _window.Show();
        }
    }
}

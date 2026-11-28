using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using MseSa.Model;

namespace MseSa.Editor
{
    /// <summary>
    /// Окружение редактора: где библиотеки Civil 3D и где лежит генератор. Окно ничего не знает ни об
    /// AutoCAD, ни о Roslyn: пакет собирает отдельный процесс (MseSa.Cli), чтобы Roslyn и его сборки
    /// не загружались в процесс Civil 3D и не конфликтовали с его собственными.
    /// </summary>
    public interface IEditorHost
    {
        /// <summary>Папка Autodesk с acdbmgd.dll (для компиляции подсборки). Пусто — генерация недоступна.</summary>
        string AutodeskDir { get; }

        /// <summary>Путь к MseSa.Cli.exe.</summary>
        string GeneratorExe { get; }

        string DefaultOutputDir { get; }
    }

    /// <summary>Окружение без Civil 3D: генератор рядом с окном, библиотеки — из известных мест установки.</summary>
    public sealed class StandaloneHost : IEditorHost
    {
        public string AutodeskDir
        {
            get
            {
                return new[] { @"D:\Apps\AutoCAD\AutoCAD 2024", @"C:\Program Files\Autodesk\AutoCAD 2024" }
                    .FirstOrDefault(d => File.Exists(Path.Combine(d, "acdbmgd.dll")));
            }
        }

        public string GeneratorExe
        {
            get
            {
                string here = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(here, "MseSa.Cli.exe");
            }
        }

        public string DefaultOutputDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MSE_Sections"); }
        }
    }

    internal sealed class GeneratorResult
    {
        public bool Success;
        public string Log;
        public string PktPath;
    }

    internal static class GeneratorRunner
    {
        /// <summary>Записать модель во временную папку и вызвать генератор. Работает долго (Roslyn) — звать не из потока окна.</summary>
        public static GeneratorResult Run(IEditorHost host, SectionModel model, string package, string category,
                                          string outDir, string iconPath)
        {
            var r = new GeneratorResult();

            if (host == null || string.IsNullOrEmpty(host.AutodeskDir))
            {
                r.Log = Loc.T("Не найдена папка Autodesk с библиотеками Civil 3D — генерация невозможна.");
                return r;
            }

            if (!File.Exists(host.GeneratorExe))
            {
                r.Log = Loc.T("Не найден генератор: ") + host.GeneratorExe;
                return r;
            }

            string temp = Path.Combine(Path.GetTempPath(), "MseSa_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(temp);
            Directory.CreateDirectory(outDir);

            try
            {
                string json = Path.Combine(temp, model.Name + ".json");
                File.WriteAllText(json, ModelJson.ToJson(model), new UTF8Encoding(false));

                var args = new StringBuilder();
                args.Append("generate ").Append(Q(json));
                args.Append(" -o ").Append(Q(outDir));
                args.Append(" -a ").Append(Q(host.AutodeskDir.TrimEnd('\\', '/')));
                args.Append(" -n ").Append(Q(package));
                if (!string.IsNullOrWhiteSpace(category)) args.Append(" -c ").Append(Q(category));
                if (!string.IsNullOrWhiteSpace(iconPath)) args.Append(" -i ").Append(Q(iconPath));

                var psi = new ProcessStartInfo(host.GeneratorExe, args.ToString())
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                using (Process p = Process.Start(psi))
                {
                    Task<string> err = Task.Run(() => p.StandardError.ReadToEnd());
                    string output = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(300000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        r.Log = Loc.T("Генератор не ответил за 5 минут.");
                        return r;
                    }

                    r.Log = (output + "\n" + err.Result).Trim();
                    r.Success = p.ExitCode == 0;
                    r.PktPath = Path.Combine(outDir, package + ".pkt");
                }
            }
            catch (Exception ex)
            {
                r.Log = Loc.T("Генератор не запустился: ") + ex.Message;
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }

            return r;
        }

        private static string Q(string s)
        {
            // Завершающий обратный слеш перед кавычкой экранирует её — срезаем.
            return "\"" + (s ?? "").TrimEnd('\\') + "\"";
        }
    }

    /// <summary>Окно «Создать пакет»: имя, каталог на палитре, папка, значок; ход сборки показывается в журнале.</summary>
    internal sealed class GenerateDialog : Window
    {
        private readonly IEditorHost _host;
        private readonly SectionModel _model;
        private readonly TextBox _package, _category, _folder, _icon, _log;
        private readonly Button _go;

        public GenerateDialog(IEditorHost host, SectionModel model)
        {
            _host = host;
            _model = model;

            Title = Loc.T("Создать пакет конструкции для Civil 3D");
            Width = 640;
            Height = 560;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            _package = new TextBox { Text = model.Name, Padding = new Thickness(3) };
            _category = new TextBox { Text = string.IsNullOrEmpty(model.Category) ? "MSE" : model.Category, Padding = new Thickness(3) };
            _folder = new TextBox { Text = host == null ? "" : host.DefaultOutputDir, Padding = new Thickness(3) };
            _icon = new TextBox { Padding = new Thickness(3), ToolTip = Loc.T("PNG, лучше квадратный; приводится к 64×64. Пусто — значок рисуется по умолчанию.") };
            _log = new TextBox
            {
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0), MinHeight = 160
            };

            var form = new FormPanel { Margin = new Thickness(0, 0, 0, 6) };
            form.Row(Loc.T("Имя пакета"), _package, Loc.T("Файл .pkt и имя сборки: латиница, цифры, _"));
            form.Row(Loc.T("Каталог в палитре"), _category, Loc.T("Название вкладки каталога инструментов Civil 3D"));
            form.Row(Loc.T("Папка"), _folder);
            form.Row(Loc.T("Значок (PNG)"), _icon);

            _go = Ui.Button(Loc.T("Создать пакет"), Go);
            _go.IsDefault = true;

            var root = new DockPanel { Margin = new Thickness(14) };
            var top = new StackPanel
            {
                Children =
                {
                    Ui.Text(Loc.T("Модель: ") + model.Display + " (" + model.Name + ")", 13, true, Ui.Accent),
                    new Border { Height = 8 }, form,
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { _go, Ui.Button(Loc.T("Закрыть"), Close) } }
                }
            };
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            root.Children.Add(_log);
            Content = root;

            if (host == null || string.IsNullOrEmpty(host.AutodeskDir))
                _log.Text = Loc.T("Папка Autodesk с библиотеками Civil 3D не найдена — собрать пакет не получится.");
        }

        private void Go()
        {
            _go.IsEnabled = false;
            _log.Text = Loc.T("Идёт сборка: компиляция подсборки через Roslyn занимает несколько секунд…");

            string package = _package.Text.Trim(), category = _category.Text.Trim(), folder = _folder.Text.Trim(), icon = _icon.Text.Trim();

            Task.Run(() => GeneratorRunner.Run(_host, _model, package, category, folder, icon)).ContinueWith(t =>
            {
                Dispatcher.Invoke(new Action(() =>
                {
                    _go.IsEnabled = true;
                    GeneratorResult r = t.Result;
                    _log.Text = r.Log + (r.Success
                        ? Loc.T("\n\nГотово. Импортируйте пакет в Civil 3D: палитра инструментов → правая кнопка → «Импорт…» → ") + r.PktPath
                        : Loc.T("\n\nПакет не создан."));

                    if (r.Success && File.Exists(r.PktPath))
                        Process.Start("explorer.exe", "/select,\"" + r.PktPath + "\"");
                }));
            });
        }
    }
}

using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MseSa.Editor;
using MseSa.Model;

namespace MseSa.EditorApp
{
    /// <summary>
    ///   MseSa.EditorApp [модель.json] [--snapshot файл.png] [--select N]
    /// --snapshot: построить окно, нарисовать в PNG и выйти (для проверки интерфейса без глаз пользователя).
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string file = null, snapshot = null, lang = null;
            int disable = -1;
            string builderSnapshot = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--snapshot") snapshot = args[++i];
                else if (args[i] == "--builder") builderSnapshot = args[++i];
                else if (args[i] == "--lang") lang = args[++i];
                else if (args[i] == "--disable") disable = int.Parse(args[++i]);
                else file = args[i];
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

            SectionModel model = file == null ? null : ModelJson.FromJson(File.ReadAllText(file, Encoding.UTF8));
            if (lang != null) Loc.English = lang == "en";
            if (model != null && disable >= 0) model.Steps[disable].Disabled = true;
            if (builderSnapshot != null)
            {
                EditorLauncher.SnapshotBuilder(model ?? new SectionModel(), builderSnapshot);
                app.Shutdown();
                return 0;
            }

            var window = new EditorWindow(new StandaloneHost(), model);

            if (snapshot == null)
            {
                window.Closed += (s, e) => app.Shutdown();
                window.Show();
                app.Run();
                return 0;
            }

            window.Show();
            window.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();

            var root = (FrameworkElement)window.Content;
            int w = (int)root.ActualWidth, h = (int)root.ActualHeight;
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (FileStream fs = File.Create(snapshot)) enc.Save(fs);
            Console.WriteLine("Снимок: " + snapshot + " (" + w + "x" + h + ")");
            window.Close();
            app.Shutdown();
            return 0;
        }
    }
}

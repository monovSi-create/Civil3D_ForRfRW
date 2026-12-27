using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MseSa.Engine;
using MseSa.Model;
using MseSa.Templates.Wall;

namespace MseSa.Editor.Wall
{
    /// <summary>
    /// Свои детали пользователя: по файлу на деталь в %APPDATA%\MSE\Parts, имя файла — идентификатор детали.
    /// Конструкция хранит детали копией, поэтому удаление файла её не ломает — пропадает только пункт в списке.
    /// </summary>
    internal static class PartStore
    {
        public static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MSE", "Parts"); }
        }

        public static List<WallPart> Load()
        {
            var list = new List<WallPart>();
            try
            {
                if (!Directory.Exists(Folder)) return list;
                foreach (string f in Directory.GetFiles(Folder, "*.json").OrderBy(x => x))
                {
                    try { list.Add(WallPartJson.FromJson(File.ReadAllText(f, Encoding.UTF8))); }
                    catch (Exception) { /* битый файл не должен ломать окно */ }
                }
            }
            catch (Exception) { }
            return list;
        }

        public static void Save(WallPart p)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FileOf(p), WallPartJson.ToJson(p), new UTF8Encoding(false));
        }

        public static void Delete(WallPart p)
        {
            string f = FileOf(p);
            if (File.Exists(f)) File.Delete(f);
        }

        private static string FileOf(WallPart p)
        {
            string name = p.Id ?? "part";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return Path.Combine(Folder, name + ".json");
        }

        public static string NewId() { return "user." + Guid.NewGuid().ToString("N").Substring(0, 10); }
    }

    /// <summary>Построение сечения для показа: значения параметров — по умолчанию модели, цели — заданные для показа.</summary>
    internal static class WallPreview
    {
        public static PreviewResult Run(SectionModel m, double flip, IDictionary<string, double> targets)
        {
            var r = new PreviewResult();
            try
            {
                var sink = new GeometryCollector();
                var opt = new RunOptions { Flip = flip };
                SectionEngine.Run(m, SectionEngine.CreateScope(m, null, targets, null, opt), sink, opt);
                r.Geometry = sink;
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
            }

            return r;
        }
    }
}

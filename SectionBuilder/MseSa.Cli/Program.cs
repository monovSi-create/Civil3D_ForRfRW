using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MseSa.Generation;
using MseSa.Model;
using MseSa.Templates;
using MseSa.Templates.Wall;
using MseSa.Validation;

namespace MseSa.Cli
{
    /// <summary>
    /// Командная строка генератора: проверить модель, собрать пакет .pkt, записать образец.
    ///
    ///   MseSa.Cli sample [файл.json]
    ///   MseSa.Cli validate модель.json ...
    ///   MseSa.Cli generate модель.json ... [-o папка] [-a папка Autodesk] [-n имя пакета] [-c название каталога]
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            if (args.Length == 0) return Usage();

            string command = args[0].ToLowerInvariant();
            List<string> rest = args.Skip(1).ToList();

            try
            {
                switch (command)
                {
                    case "sample": return Sample(rest);
                    case "templates": return ListTemplates();
                    case "validate": return Validate(rest);
                    case "generate": return Generate(rest);
                    default: return Usage();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Ошибка: " + ex.Message);
                return 1;
            }
        }

        private static int Usage()
        {
            Console.WriteLine("MseSa.Cli sample [mb1|layers|layerwall|tw1wall|cushion|wall-tw1|wall-blocks] [файл.json]");
            Console.WriteLine("MseSa.Cli templates");
            Console.WriteLine("MseSa.Cli validate модель.json ...");
            Console.WriteLine("MseSa.Cli generate модель.json ... [-o папка] [-a папка Autodesk] [-n имя пакета] [-c каталог] [-i значок.png]");
            return 2;
        }

        // sample [layerwall | tw1wall | cushion] [файл.json]
        private static int Sample(List<string> a)
        {
            string kind = a.Count > 0 && !a[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? a[0].ToLowerInvariant() : "layerwall";
            string path = a.FirstOrDefault(x => x.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

            // Конструкции стены (файл конструктора, а не модель).
            if (kind == "wall-tw1" || kind == "wall-blocks")
            {
                WallDesign d = kind == "wall-tw1" ? WallLibrary.Tw1Design() : WallLibrary.SimpleDesign();
                path = path ?? d.Name + ".wall.json";
                File.WriteAllText(path, WallDesignJson.ToJson(d), new UTF8Encoding(false));
                Console.WriteLine("Записана конструкция «" + kind + "»: " + Path.GetFullPath(path));
                return 0;
            }

            SectionModel model;
            switch (kind)
            {
                case "tw1wall": model = TemplateLibrary.Tw1Wall("MseTw1Wall", "АГС TW1: стена с дренажом"); break;
                case "cushion": model = TemplateLibrary.SteppedCushion("MseSteppedCushion", "Щебёночный матрас со ступенью"); break;
                case "layerwall": model = SampleModels.LayerWall(); break;
                case "layers": model = LayerExample.Build(); break;
                case "mb1": model = Mb1Example.Build(); break;
                default:
                    Console.Error.WriteLine("Неизвестный образец «" + kind + "»: mb1, layers, layerwall, tw1wall, cushion, wall-tw1, wall-blocks.");
                    return 2;
            }

            path = path ?? model.Name + ".json";
            File.WriteAllText(path, ModelJson.ToJson(model), new UTF8Encoding(false));
            Console.WriteLine("Записан образец «" + kind + "»: " + Path.GetFullPath(path));
            return 0;
        }

        private static int ListTemplates()
        {
            foreach (var tab in new[] { TemplateTab.Common, TemplateTab.Facing, TemplateTab.Reinforcement, TemplateTab.Fill, TemplateTab.Base })
            {
                Console.WriteLine(tab);
                foreach (Template t in TemplateLibrary.OfTab(tab))
                    Console.WriteLine("  " + t.Id + " — " + t.Display +
                                      (t.Requires.Count > 0 ? "  [нужно: " + string.Join(", ", t.Requires) + "]" : "") +
                                      (t.Provides.Count > 0 ? "  [выдаёт: " + string.Join(", ", t.Provides) + "]" : ""));
            }

            return 0;
        }

        // Файл — модель сечения или конструкция стены из конструктора (тогда модель собирается из неё).
        private static SectionModel Load(string file)
        {
            string text = File.ReadAllText(file, Encoding.UTF8);
            if (!WallDesignJson.IsDesign(text)) return ModelJson.FromJson(text);

            // Встроенные детали — как в конструкторе: нынешние из библиотеки.
            WallDesign d = WallDesignJson.FromJson(text);
            WallLibrary.RefreshBuiltIns(d);
            return WallAssembler.Build(d);
        }

        private static int Validate(List<string> files)
        {
            if (files.Count == 0) return Usage();

            int errors = 0;
            foreach (string f in files)
            {
                SectionModel m = Load(f);
                List<Issue> issues = ModelValidator.Validate(m);
                Console.WriteLine(m.Name + ": " + (issues.Count == 0 ? "замечаний нет" : issues.Count + " замеч."));
                foreach (Issue i in issues) Console.WriteLine("  " + i);
                errors += issues.Count(i => i.Severity == Severity.Error);
            }

            return errors == 0 ? 0 : 1;
        }

        private static int Generate(List<string> a)
        {
            var o = new GenerationOptions { OutputDir = Path.Combine(Directory.GetCurrentDirectory(), "out") };
            var files = new List<string>();
            string iconPath = null;

            for (int i = 0; i < a.Count; i++)
            {
                switch (a[i])
                {
                    case "-o": o.OutputDir = Path.GetFullPath(a[++i]); break;
                    case "-a": o.AutodeskDir = a[++i]; break;
                    case "-n": o.PackageName = a[++i]; break;
                    case "-c": o.CategoryDisplay = a[++i]; break;
                    case "-i": iconPath = a[++i]; break;
                    default: files.Add(a[i]); break;
                }
            }

            if (files.Count == 0) return Usage();
            if (string.IsNullOrEmpty(o.AutodeskDir)) o.AutodeskDir = FindAcadDir();

            var models = files.Select(Load).ToList();

            // Один значок на все модели вызова: редактор собирает по одной модели.
            if (!string.IsNullOrEmpty(iconPath))
                foreach (SectionModel m in models) o.Icons[m.Name] = File.ReadAllBytes(iconPath);

            GenerationResult r = SubassemblyGenerator.Generate(models, o);

            foreach (string m in r.Messages) Console.WriteLine(m);
            foreach (string e in r.Errors) Console.Error.WriteLine(e);
            Console.WriteLine(r.Success ? "ГОТОВО" : "НЕ ГОТОВО");
            return r.Success ? 0 : 1;
        }

        private static string FindAcadDir()
        {
            return new[] { @"D:\Apps\AutoCAD\AutoCAD 2024", @"C:\Program Files\Autodesk\AutoCAD 2024" }
                .FirstOrDefault(c => File.Exists(Path.Combine(c, "acdbmgd.dll")));
        }
    }
}

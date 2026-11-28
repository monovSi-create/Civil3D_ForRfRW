using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace MseSaSpike
{
    /// <summary>
    /// Проверка конвейера «код → DLL → .atc + значок → .pkt» без редактора.
    ///
    /// Собирает одну фиксированную подсборку (прямоугольный блок с целями) тем же путём,
    /// каким потом будет собирать генератор по модели. Результат кладётся в папку out:
    /// MseSpike.pkt — его и нужно импортировать в Civil 3D (палитра инструментов → Импорт).
    ///
    /// Использование: MseSaSpike.exe [папка вывода] [папка Autodesk, со слешем на конце]
    /// </summary>
    internal static class Program
    {
        private const string AssemblyName = "MseSa_Spike";
        private const string ClassFullName = "MseSa.Generated.MseSpikeBlock";
        private const string ToolName = "MSE Блок (проверка)";
        private const string CategoryName = "MSE_Spike";

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            // PowerShell портит путь с завершающим слешем в кавычках (слеш экранирует кавычку),
            // поэтому лишние кавычки и пробелы с краёв срезаются.
            string outDir = args.Length > 0 ? args[0].Trim('"', ' ') : Path.Combine(Directory.GetCurrentDirectory(), "out");
            string acadDir = args.Length > 1 ? args[1].Trim('"', ' ') : FindAcadDir();

            if (acadDir == null || !File.Exists(Path.Combine(acadDir, "acdbmgd.dll")))
            {
                Console.Error.WriteLine("Не найдена установка AutoCAD/Civil 3D. Передайте второй аргумент: путь со слешем на конце.");
                return 2;
            }

            Directory.CreateDirectory(outDir);
            string work = Path.Combine(outDir, "pkg");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(Path.Combine(work, "Images"));

            Console.WriteLine("Autodesk: " + acadDir);

            // 1) Компиляция.
            string dllPath = Path.Combine(work, AssemblyName + ".dll");
            if (!Compile(acadDir, dllPath)) return 1;

            // 2) Проверка метаданных: класс и четыре метода, которые ищет Civil.
            if (!Verify(acadDir, dllPath)) return 1;

            // 3) Значок и .atc.
            string iconName = "MseSpikeBlock.png";
            WriteIcon(Path.Combine(work, "Images", iconName));

            string atcPath = Path.Combine(work, CategoryName + ".atc");
            File.WriteAllText(atcPath, BuildAtc(iconName), new UTF8Encoding(false));
            Console.WriteLine("Записан " + atcPath);

            // 4) Архив. Имена записей — со слешами, не с обратными (так Civil и читает).
            string pkt = Path.Combine(outDir, "MseSpike.pkt");
            WriteZip(pkt, work);
            Console.WriteLine("Готово: " + pkt + " (" + new FileInfo(pkt).Length + " байт)");
            return 0;
        }

        // ------------------------------------------------------------------
        //  КОМПИЛЯЦИЯ
        // ------------------------------------------------------------------

        private static bool Compile(string acadDir, string dllPath)
        {
            var trees = new List<SyntaxTree>();
            foreach (string resource in new[] { "SaBase.txt", "SpikeBlock.txt" })
                trees.Add(CSharpSyntaxTree.ParseText(ReadResource(resource), path: resource));

            var references = new List<MetadataReference>();

            // Системные сборки берутся у самой программы: net48 — mscorlib, System, System.Core.
            foreach (Type t in new[] { typeof(object), typeof(Uri), typeof(Enumerable) })
                references.Add(MetadataReference.CreateFromFile(t.Assembly.Location));

            string[] autodesk =
            {
                Path.Combine(acadDir, "accoremgd.dll"),
                Path.Combine(acadDir, "acdbmgd.dll"),
                Path.Combine(acadDir, "acmgd.dll"),
                Path.Combine(acadDir, "AecBaseMgd.dll"),
                Path.Combine(acadDir, "C3D", "AeccDbMgd.dll")
            };

            foreach (string path in autodesk)
            {
                if (!File.Exists(path))
                {
                    Console.Error.WriteLine("Нет библиотеки: " + path);
                    return false;
                }

                references.Add(MetadataReference.CreateFromFile(path));
            }

            var options = new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release,
                platform: Platform.AnyCpu,
                allowUnsafe: false);

            CSharpCompilation compilation = CSharpCompilation.Create(
                AssemblyName, trees, references, options);

            var result = compilation.Emit(dllPath);

            foreach (Diagnostic d in result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning))
                Console.WriteLine("  " + d);

            if (!result.Success)
            {
                Console.Error.WriteLine("Компиляция не удалась.");
                return false;
            }

            Console.WriteLine("Скомпилирован " + dllPath + " (" + new FileInfo(dllPath).Length + " байт)");
            return true;
        }

        private static string ReadResource(string name)
        {
            Assembly asm = typeof(Program).Assembly;
            string full = asm.GetManifestResourceNames().First(n => n.EndsWith(name, StringComparison.Ordinal));

            using (Stream s = asm.GetManifestResourceStream(full))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }

        // ------------------------------------------------------------------
        //  ПРОВЕРКА
        // ------------------------------------------------------------------

        private static bool Verify(string acadDir, string dllPath)
        {
            string[] dirs = { acadDir, Path.Combine(acadDir, "C3D"), Path.Combine(acadDir, "ACA") };

            ResolveEventHandler resolver = (s, e) =>
            {
                string simple = e.Name.Split(',')[0];
                foreach (string d in dirs)
                {
                    string p = Path.Combine(d, simple + ".dll");
                    if (File.Exists(p)) return Assembly.ReflectionOnlyLoadFrom(p);
                }

                return Assembly.ReflectionOnlyLoad(e.Name);
            };

            AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += resolver;
            try
            {
                Assembly asm = Assembly.ReflectionOnlyLoadFrom(dllPath);
                Type type = asm.GetType(ClassFullName);
                if (type == null)
                {
                    Console.Error.WriteLine("В сборке нет класса " + ClassFullName);
                    return false;
                }

                bool ok = true;
                foreach (string name in new[] { "GetLogicalNames", "GetInputParameters", "GetOutputParameters", "Draw" })
                {
                    MethodInfo m = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
                    bool has = m != null && m.GetParameters().Length == 0;
                    Console.WriteLine("  метод " + name + ": " + (has ? "есть" : "НЕТ"));
                    ok &= has;
                }

                bool ctor = type.GetConstructor(Type.EmptyTypes) != null;
                Console.WriteLine("  публичный конструктор без параметров: " + (ctor ? "есть" : "НЕТ"));
                return ok && ctor;
            }
            finally
            {
                AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve -= resolver;
            }
        }

        // ------------------------------------------------------------------
        //  .ATC
        // ------------------------------------------------------------------

        private sealed class ParamSpec
        {
            public string Key;
            public string Type;          // Long | Double | String
            public string Value;
            public string Display;
            public string Description = " ";
            public string[][] Enum;      // {ключ, подпись, значение}
        }

        private static string BuildAtc(string iconName)
        {
            // Параметры описываются и в .atc (значения по умолчанию видны в палитре сразу,
            // не дожидаясь Draw), и в коде класса. Ключ — тот же, что в коде.
            var ps = new[]
            {
                new ParamSpec
                {
                    Key = "Side", Type = "Long", Value = "0", Display = "Сторона", Description = "Сторона установки",
                    Enum = new[] { new[] { "Right", "Справа", "0" }, new[] { "Left", "Слева", "1" } }
                },
                new ParamSpec { Key = "Width", Type = "Double", Value = "1", Display = "Ширина" },
                new ParamSpec { Key = "Height", Type = "Double", Value = "0.5", Display = "Высота" },
                new ParamSpec { Key = "AssemblyName", Type = "String", Value = "\"Блок\"", Display = "Имя участка" }
            };

            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\"?>");
            sb.AppendLine("<Category xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">");
            sb.AppendLine("  <ItemID idValue=\"" + Id("category:" + CategoryName) + "\" />");
            sb.AppendLine("  <Properties>");
            sb.AppendLine("    <ItemName>" + X(CategoryName) + "</ItemName>");
            sb.AppendLine("    <Images>");
            sb.AppendLine("      <Image cx=\"93\" cy=\"123\" />");
            sb.AppendLine("    </Images>");
            sb.AppendLine("  </Properties>");
            sb.AppendLine("  <CustomData />");
            sb.AppendLine("  <Source />");
            sb.AppendLine("  <Palettes />");
            sb.AppendLine("  <Packages />");
            sb.AppendLine("  <Tools>");
            sb.AppendLine("    <Tool>");
            sb.AppendLine("      <ItemID idValue=\"" + Id("tool:" + ClassFullName) + "\" />");
            sb.AppendLine("      <Properties>");
            sb.AppendLine("        <ItemName>" + X(ToolName) + "</ItemName>");
            sb.AppendLine("        <Images>");
            sb.AppendLine("          <Image cx=\"64\" cy=\"64\" src=\".\\Images\\" + X(iconName) + "\" />");
            sb.AppendLine("        </Images>");
            sb.AppendLine("        <Description>Проверка конвейера: прямоугольный блок с целями TopProfile и BackBoundary.</Description>");
            sb.AppendLine("        <Keywords>MSE блок проверка subassembly</Keywords>");
            sb.AppendLine("        <Help>");
            sb.AppendLine("          <HelpFile />");
            sb.AppendLine("          <HelpCommand />");
            sb.AppendLine("          <HelpData />");
            sb.AppendLine("        </Help>");
            sb.AppendLine("      </Properties>");
            sb.AppendLine("      <Source />");
            sb.AppendLine("      <StockToolRef idValue=\"{7F55AAC0-0256-48D7-BFA5-914702663FDE}\" />");
            sb.AppendLine("      <Data>");
            sb.AppendLine("        <AeccDbSubassembly>");
            sb.AppendLine("          <GeometryGenerateMode>UseDotNet</GeometryGenerateMode>");
            sb.AppendLine("          <DotNetClass Assembly=\".\\" + AssemblyName + ".dll\">" + ClassFullName + "</DotNetClass>");
            sb.AppendLine("          <Params>");

            foreach (ParamSpec p in ps)
            {
                sb.Append("            <" + p.Key + " DataType=\"" + p.Type + "\" DisplayName=\"" + X(p.Display) +
                          "\" Description=\"" + X(p.Description) + "\">" + X(p.Value));

                if (p.Enum != null)
                {
                    sb.Append("<Enum>");
                    foreach (string[] e in p.Enum)
                        sb.Append("<" + e[0] + " DisplayName=\"" + X(e[1]) + "\">" + e[2] + "</" + e[0] + ">");
                    sb.Append("</Enum>");
                }

                sb.AppendLine("</" + p.Key + ">");
            }

            sb.AppendLine("          </Params>");
            sb.AppendLine("        </AeccDbSubassembly>");
            sb.AppendLine("        <Units>m</Units>");
            sb.AppendLine("      </Data>");
            sb.AppendLine("    </Tool>");
            sb.AppendLine("  </Tools>");
            sb.AppendLine("  <StockTools />");
            sb.AppendLine("</Category>");
            return sb.ToString();
        }

        // Постоянный идентификатор от имени: повторная сборка даёт тот же ItemID,
        // и Civil при импорте заменяет инструмент, а не плодит копии.
        private static string Id(string seed)
        {
            using (var md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes("MseSa|" + seed));
                return "{" + new Guid(hash).ToString().ToLowerInvariant() + "}";
            }
        }

        private static string X(string s)
        {
            return System.Security.SecurityElement.Escape(s);
        }

        // ------------------------------------------------------------------
        //  ЗНАЧОК И АРХИВ
        // ------------------------------------------------------------------

        // Значок по умолчанию: скруглённая плашка и схема блока. Позже — свой PNG из редактора.
        private static void WriteIcon(string path)
        {
            using (var bmp = new Bitmap(64, 64, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (var plate = RoundedRect(new RectangleF(2, 2, 60, 60), 10))
                using (var back = new SolidBrush(Color.FromArgb(0x2F, 0x6B, 0x9A)))
                    g.FillPath(back, plate);

                using (var white = new SolidBrush(Color.White))
                using (var pen = new Pen(Color.FromArgb(0x2F, 0x6B, 0x9A), 2f))
                {
                    g.FillRectangle(white, 14, 22, 36, 24);
                    g.DrawRectangle(pen, 14, 22, 36, 24);
                    g.DrawLine(pen, 14, 34, 50, 34);
                }

                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2f;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static void WriteZip(string zipPath, string folder)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);

            using (FileStream fs = File.Create(zipPath))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    // Слеши прямые: так записи читаются и Civil, и любым распаковщиком.
                    string entryName = file.Substring(folder.Length).TrimStart('\\', '/').Replace('\\', '/');

                    ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                    using (Stream es = entry.Open())
                    using (FileStream src = File.OpenRead(file))
                        src.CopyTo(es);

                    Console.WriteLine("  в архиве: " + entryName);
                }
            }
        }

        private static string FindAcadDir()
        {
            string[] candidates =
            {
                @"D:\Apps\AutoCAD\AutoCAD 2024\",
                @"C:\Program Files\Autodesk\AutoCAD 2024\"
            };

            return candidates.FirstOrDefault(c => File.Exists(Path.Combine(c, "acdbmgd.dll")));
        }
    }
}

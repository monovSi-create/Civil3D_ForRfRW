using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.Generation
{
    public sealed class GenerationOptions
    {
        /// <summary>Папка Autodesk со слешем или без: из неё берутся библиотеки Civil 3D, против которых компилируется подсборка.</summary>
        public string AutodeskDir;

        /// <summary>Куда класть результат. Внутри создаётся папка pkg с содержимым пакета.</summary>
        public string OutputDir;

        /// <summary>Имя пакета (файла .pkt и каталога инструментов): латиница, цифры, _.</summary>
        public string PackageName = "MseSections";

        /// <summary>Название каталога на палитре инструментов. Пусто — берётся из первой модели.</summary>
        public string CategoryDisplay;

        /// <summary>Свои значки инструментов: имя модели → PNG. Нет значка — рисуется по умолчанию.</summary>
        public Dictionary<string, byte[]> Icons = new Dictionary<string, byte[]>();

        /// <summary>Сохранять рядом исходный C# и JSON моделей — для разбора, если что-то не собралось.</summary>
        public bool KeepSources = true;
    }

    public sealed class GenerationResult
    {
        public bool Success;
        public string PktPath;
        public string DllPath;
        public List<string> Messages = new List<string>();
        public List<string> Errors = new List<string>();
    }

    /// <summary>
    /// Модели сечений → пакет подсборок Civil 3D. Шаги: проверка моделей, генерация C#,
    /// компиляция вместе с ядром, проверка метаданных, .atc, значки, архив .pkt.
    /// </summary>
    public static class SubassemblyGenerator
    {
        public const string Namespace = "MseSa.Generated";

        public static GenerationResult Generate(IList<SectionModel> models, GenerationOptions options)
        {
            var result = new GenerationResult();
            try
            {
                Run(models, options, result);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Errors.Add("Сбой генератора: " + ex.GetType().Name + ": " + ex.Message);
            }

            return result;
        }

        private static void Run(IList<SectionModel> models, GenerationOptions o, GenerationResult r)
        {
            if (models == null || models.Count == 0) { r.Errors.Add("Нет ни одной модели."); return; }
            if (string.IsNullOrEmpty(o.OutputDir)) { r.Errors.Add("Не задана папка вывода."); return; }
            if (!ModelValidator.IsIdentifier(o.PackageName)) { r.Errors.Add("Имя пакета «" + o.PackageName + "» должно состоять из латиницы, цифр и _."); return; }

            string acad = (o.AutodeskDir ?? "").Trim('"', ' ');
            if (!File.Exists(Path.Combine(acad, "acdbmgd.dll")))
            {
                r.Errors.Add("Не найдена папка Autodesk: " + acad);
                return;
            }

            // 1) Проверка моделей: ошибка в выражении находится здесь, а не в журнале коридора.
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SectionModel m in models)
            {
                if (!names.Add(m.Name ?? ""))
                    r.Errors.Add("Две модели с именем «" + m.Name + "».");

                foreach (Issue issue in ModelValidator.Validate(m))
                {
                    string line = "[" + m.Name + "] " + issue;
                    if (issue.Severity == Severity.Error) r.Errors.Add(line); else r.Messages.Add(line);
                }
            }

            if (r.Errors.Count > 0) return;

            string work = Path.Combine(o.OutputDir, "pkg");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(Path.Combine(work, "Images"));

            // 2) Исходники: ядро, основа, рабочая часть и по классу на модель.
            string assemblyName = "MseSa_" + o.PackageName;
            var trees = new List<SyntaxTree>();
            var parse = new CSharpParseOptions(LanguageVersion.CSharp10);

            foreach (string res in ResourceNames("core/"))
                trees.Add(CSharpSyntaxTree.ParseText(ReadResource(res), parse, path: res));

            trees.Add(CSharpSyntaxTree.ParseText(ReadResource("tpl/Base.txt"), parse, path: "Base.cs"));
            trees.Add(CSharpSyntaxTree.ParseText(ReadResource("tpl/Runtime.txt"), parse, path: "Runtime.cs"));

            var generated = new StringBuilder();
            generated.AppendLine("namespace " + Namespace);
            generated.AppendLine("{");
            foreach (SectionModel m in models)
            {
                string json = ModelJson.ToJson(m);
                generated.AppendLine("    public sealed class " + m.Name + " : MseSa.MseModelSubassembly");
                generated.AppendLine("    {");
                generated.AppendLine("        protected override string ModelText");
                generated.AppendLine("        {");
                generated.AppendLine("            get { return @\"" + json.Replace("\"", "\"\"") + "\"; }");
                generated.AppendLine("        }");
                generated.AppendLine("    }");
            }

            generated.AppendLine("}");
            string generatedSource = generated.ToString();
            trees.Add(CSharpSyntaxTree.ParseText(generatedSource, parse, path: "Generated.cs"));

            // 3) Компиляция.
            string dllPath = Path.Combine(work, assemblyName + ".dll");
            if (!Compile(acad, assemblyName, trees, dllPath, r)) return;

            // 4) Метаданные: класс и четыре метода, которые Civil ищет по имени.
            if (!Verify(acad, dllPath, models, r)) return;

            // 5) Значки, .atc, архив.
            var icons = new Dictionary<string, string>();
            foreach (SectionModel m in models)
            {
                string file = m.Name + ".png";
                byte[] png;
                if (!o.Icons.TryGetValue(m.Name, out png) || png == null) png = IconDrawer.Default(m.Name);
                else png = IconDrawer.Normalize(png);

                File.WriteAllBytes(Path.Combine(work, "Images", file), png);
                icons[m.Name] = file;
            }

            string atcName = o.PackageName + ".atc";
            File.WriteAllText(Path.Combine(work, atcName),
                              AtcWriter.Build(models, assemblyName + ".dll", Namespace, icons,
                                              string.IsNullOrEmpty(o.CategoryDisplay) ? models[0].Category : o.CategoryDisplay,
                                              o.PackageName),
                              new UTF8Encoding(false));

            string pkt = Path.Combine(o.OutputDir, o.PackageName + ".pkt");
            PktWriter.Write(pkt, work);

            if (o.KeepSources)
            {
                File.WriteAllText(Path.Combine(o.OutputDir, o.PackageName + ".Generated.cs"), generatedSource, new UTF8Encoding(false));
                foreach (SectionModel m in models)
                    File.WriteAllText(Path.Combine(o.OutputDir, m.Name + ".model.json"), ModelJson.ToJson(m), new UTF8Encoding(false));
            }

            r.DllPath = dllPath;
            r.PktPath = pkt;
            r.Success = true;
            r.Messages.Add("Пакет: " + pkt + " (" + new FileInfo(pkt).Length + " байт), моделей: " + models.Count);
        }

        // ------------------------------------------------------------------
        //  КОМПИЛЯЦИЯ
        // ------------------------------------------------------------------

        private static bool Compile(string acad, string assemblyName, List<SyntaxTree> trees, string dllPath, GenerationResult r)
        {
            var references = new List<MetadataReference>();
            references.AddRange(FrameworkReferences());

            foreach (string rel in new[]
            {
                "accoremgd.dll", "acdbmgd.dll", "acmgd.dll", "AecBaseMgd.dll", Path.Combine("C3D", "AeccDbMgd.dll")
            })
            {
                string path = Path.Combine(acad, rel);
                if (!File.Exists(path)) { r.Errors.Add("Нет библиотеки: " + path); return false; }
                references.Add(MetadataReference.CreateFromFile(path));
            }

            var options = new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release,
                platform: Platform.AnyCpu);

            CSharpCompilation compilation = CSharpCompilation.Create(assemblyName, trees, references, options);
            var emit = compilation.Emit(dllPath);

            foreach (Diagnostic d in emit.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning))
            {
                if (d.Severity == DiagnosticSeverity.Error) r.Errors.Add(d.ToString());
                else r.Messages.Add(d.ToString());
            }

            if (!emit.Success)
            {
                r.Errors.Insert(0, "Компиляция не удалась.");
                return false;
            }

            return true;
        }

        private static IEnumerable<MetadataReference> FrameworkReferences()
        {
#if NETFRAMEWORK
            // .NET Framework: mscorlib, System, System.Core — подсборка и ядро ничего больше не используют.
            foreach (Type t in new[] { typeof(object), typeof(Uri), typeof(Enumerable) })
                yield return MetadataReference.CreateFromFile(t.Assembly.Location);
#else
            // .NET 8: справочные сборки берутся у самого процесса, чтобы DLL собрался под тот же рантайм.
            string tpa = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
            foreach (string path in tpa.Split(Path.PathSeparator))
            {
                string file = Path.GetFileName(path);
                if (file.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                    file.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase) ||
                    file.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase))
                    yield return MetadataReference.CreateFromFile(path);
            }
#endif
        }

        private static bool Verify(string acad, string dllPath, IList<SectionModel> models, GenerationResult r)
        {
#if NETFRAMEWORK
            string[] dirs = { acad, Path.Combine(acad, "C3D"), Path.Combine(acad, "ACA") };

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
                foreach (SectionModel m in models)
                {
                    Type type = asm.GetType(Namespace + "." + m.Name);
                    if (type == null) { r.Errors.Add("В сборке нет класса " + m.Name); return false; }

                    foreach (string name in new[] { "GetLogicalNames", "GetInputParameters", "GetOutputParameters", "Draw" })
                    {
                        MethodInfo method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
                        if (method == null || method.GetParameters().Length != 0)
                        {
                            r.Errors.Add("У класса " + m.Name + " нет метода " + name + "()");
                            return false;
                        }
                    }

                    if (type.GetConstructor(Type.EmptyTypes) == null)
                    {
                        r.Errors.Add("У класса " + m.Name + " нет конструктора без параметров");
                        return false;
                    }
                }
            }
            finally
            {
                AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve -= resolver;
            }
#endif
            // На .NET 8 сборку без рантайма Civil 3D не загрузить: проверка остаётся за самим Civil.
            return true;
        }

        // ------------------------------------------------------------------
        //  РЕСУРСЫ
        // ------------------------------------------------------------------

        private static IEnumerable<string> ResourceNames(string prefix)
        {
            return typeof(SubassemblyGenerator).Assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal);
        }

        private static string ReadResource(string name)
        {
            using (Stream s = typeof(SubassemblyGenerator).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) throw new InvalidOperationException("Нет встроенного ресурса " + name);
                using (var reader = new StreamReader(s, Encoding.UTF8)) return reader.ReadToEnd();
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;

namespace Civil3D_commands
{
    /// <summary>
    /// Язык интерфейса плагина: русский в русской Civil 3D, английский во всех остальных.
    ///
    /// Исходные строки в коде — английские, они же ключи таблицы <see cref="MseLocRu"/>.
    /// Любая строка без перевода показывается как есть (по-английски): неполная таблица
    /// портит вид, но не ломает работу. Список непереведённых строк в живом сеансе даёт
    /// команда <c>MSE_LANG</c>.
    ///
    /// Определение языка: переменная окружения <c>MSE_LANG</c> (<c>ru</c> / <c>en</c>, для отладки),
    /// затем код языка в ключе профиля программы в реестре (<c>ACAD-xxxx:409</c> / <c>:419</c>),
    /// затем язык интерфейса Windows. Не <c>LOCALE</c>: та отдаёт региональные настройки Windows.
    ///
    /// Ключи данных чертежа (имена слоёв, XData, наборы характеристик, словари) не переводятся:
    /// от них зависят уже размеченные чертежи.
    /// </summary>
    internal static class MseLoc
    {
        private static int _lang;   // 0 — не определён, 1 — английский, 2 — русский
        private static readonly HashSet<string> Missing = new HashSet<string>();

        public static bool IsRussian
        {
            get
            {
                if (_lang == 0) _lang = Detect() ? 2 : 1;
                return _lang == 2;
            }
        }

        /// <summary>Сбросить определённый язык (после смены в среде отладки).</summary>
        public static void Reset() { _lang = 0; }

        private static bool Detect()
        {
            string env = Environment.GetEnvironmentVariable("MSE_LANG");
            if (!string.IsNullOrEmpty(env))
                return env.StartsWith("ru", StringComparison.OrdinalIgnoreCase);

            // Язык программы — код языка в ключе профиля реестра: «...\R24.3\ACAD-7100:409»
            // (409 — английская, 419 — русская). Системная переменная LOCALE для этого
            // не годится: она отдаёт региональные настройки Windows, и английская Civil 3D
            // в Windows с русскими форматами давала «RUS» — плагин говорил по-русски.
            try
            {
                string key = HostApplicationServices.Current.UserRegistryProductRootKey;
                int colon = key == null ? -1 : key.LastIndexOf(':');
                int lcid;
                if (colon >= 0 && int.TryParse(key.Substring(colon + 1).TrimEnd('\\'),
                        NumberStyles.HexNumber, CultureInfo.InvariantCulture, out lcid))
                    return new CultureInfo(lcid).TwoLetterISOLanguageName == "ru";
            }
            catch (System.Exception)
            {
                // ключа нет или код не распознан — ниже язык интерфейса
            }

            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";
        }

        /// <summary>Перевести строку (одну или несколько, разделённых переводом строки).</summary>
        public static string T(string en)
        {
            if (string.IsNullOrEmpty(en) || !IsRussian) return en;

            string ru;
            if (MseLocRu.Table.TryGetValue(en, out ru)) return ru;

            // Многострочный текст переводится построчно: строки в нём независимы.
            if (en.IndexOf('\n') >= 0)
            {
                string[] lines = en.Split('\n');
                var sb = new StringBuilder(en.Length);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i > 0) sb.Append('\n');
                    sb.Append(TranslateLine(lines[i]));
                }
                return sb.ToString();
            }

            return TranslateLine(en);
        }

        private static string TranslateLine(string line)
        {
            if (line.Length == 0) return line;

            string ru;
            if (MseLocRu.Table.TryGetValue(line, out ru)) return ru;

            // Пробелы по краям строки не часть смысла (отступы, «: » в конце).
            string trimmed = line.Trim();
            if (trimmed.Length != line.Length && trimmed.Length > 0 &&
                MseLocRu.Table.TryGetValue(trimmed, out ru))
            {
                int lead = line.IndexOf(trimmed, StringComparison.Ordinal);
                return line.Substring(0, lead) + ru + line.Substring(lead + trimmed.Length);
            }

            if (trimmed.Length > 0) lock (Missing) Missing.Add(trimmed);
            return line;
        }

        /// <summary>Перевести шаблон и подставить значения (как <c>string.Format</c>).</summary>
        public static string F(string fmt, params object[] args)
        {
            return string.Format(T(fmt), args);
        }

        /// <summary>Строки, для которых в этом сеансе не нашлось перевода (только для русского языка).</summary>
        public static string[] MissingStrings()
        {
            lock (Missing)
            {
                var list = new List<string>(Missing);
                list.Sort(StringComparer.Ordinal);
                return list.ToArray();
            }
        }
    }
}

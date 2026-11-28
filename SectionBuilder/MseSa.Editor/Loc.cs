using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MseSa.Editor
{
    /// <summary>
    /// Язык интерфейса редактора: русский (как написан в коде) или английский.
    /// Ключ перевода — русская строка, как она стоит в исходнике; нет перевода — остаётся русская.
    /// Составные строки ("шагов: " + n) переводятся по кускам, поэтому куски есть в таблице отдельно.
    /// Язык хранится в %APPDATA%\MSE\SectionEditor.lang; без файла берётся язык системы.
    /// Переводится интерфейс редактора, названия и описания заготовок. Не переводятся: сообщения проверки
    /// модели и ошибки построения (приходят из ядра), а также данные самой модели (имена, названия
    /// параметров, коды материалов), включая то, что заготовка пишет в модель.
    /// </summary>
    public static class Loc
    {
        private static bool _english;
        private static Dictionary<string, string> _en;

        public static bool English
        {
            get { return _english; }
            set
            {
                _english = value;
                Save();
            }
        }

        static Loc()
        {
            try
            {
                string file = SettingsFile();
                if (File.Exists(file)) _english = File.ReadAllText(file).Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase);
                else _english = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ru";
            }
            catch (Exception) { }
        }

        private static string SettingsFile()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MSE", "SectionEditor.lang");
        }

        private static void Save()
        {
            try
            {
                string file = SettingsFile();
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, _english ? "en" : "ru", new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        /// <summary>Перевести строку (русская — как есть, английская — из таблицы).</summary>
        public static string T(string ru)
        {
            if (!_english || string.IsNullOrEmpty(ru)) return ru;

            if (_en == null) _en = LocTable.English();

            string en;
            return _en.TryGetValue(ru, out en) ? en : ru;
        }

        /// <summary>string.Format по переведённому шаблону.</summary>
        public static string F(string ruFormat, params object[] args)
        {
            return string.Format(T(ruFormat), args);
        }

        /// <summary>Для слов, которые нужно показать в обоих языках одинаково (идентификаторы, коды).</summary>
        public static string Raw(string s) { return s; }
    }
}

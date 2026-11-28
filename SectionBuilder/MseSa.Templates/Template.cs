using System;
using System.Collections.Generic;
using MseSa.Json;
using MseSa.Model;

namespace MseSa.Templates
{
    /// <summary>Вкладка редактора, на которой лежит заготовка.</summary>
    public enum TemplateTab
    {
        Common,          // общее: габариты стены
        Facing,          // «Облицовочные элементы»
        Reinforcement,   // «Армирующие элементы»
        Fill,            // «Слои засыпки»
        Base             // «Основание»
    }

    /// <summary>
    /// Заготовка: часть сечения со своими параметрами, целями, шагами и правилами. Пользователь
    /// собирает модель из заготовок; при добавлении шаги копируются в модель группой, параметры и
    /// цели сливаются по имени (общие — например Side или LayerStep — остаются одними на всех).
    ///
    /// Заготовки связаны через ОБЩИЕ ПЕРЕМЕННЫЕ: то, что одна выдаёт (<see cref="Provides"/>:
    /// точка вставки засыпки, высота стены), другая читает (<see cref="Requires"/>). Это замена
    /// выходных точек подсборок на VB.NET (outputPoint), без передачи объектов между вызовами.
    /// </summary>
    public sealed class Template
    {
        public string Id;
        public string Display;
        public TemplateTab Tab;
        public string Description;

        /// <summary>Общие переменные, которые заготовке нужны от предыдущих (имена).</summary>
        public List<string> Requires = new List<string>();

        /// <summary>Общие переменные, которые заготовка задаёт для следующих.</summary>
        public List<string> Provides = new List<string>();

        /// <summary>Содержание: параметры, цели, шаги и правила (имя и название модели не используются).</summary>
        public SectionModel Body = new SectionModel();
    }

    /// <summary>Заготовки в JSON — так будут храниться пользовательские шаблоны.</summary>
    public static class TemplateJson
    {
        public static string ToJson(Template t)
        {
            var o = new Dictionary<string, object>();
            o["format"] = 1.0;
            o["id"] = t.Id;
            o["display"] = t.Display;
            o["tab"] = t.Tab.ToString();
            o["description"] = t.Description;
            o["requires"] = ToList(t.Requires);
            o["provides"] = ToList(t.Provides);
            o["body"] = ModelJson.Save(t.Body);
            return JsonText.Write(o, true);
        }

        public static Template FromJson(string text)
        {
            Dictionary<string, object> o = JsonText.AsObject(JsonText.Parse(text));
            if (o == null) throw new FormatException("Шаблон: ожидался объект JSON");
            if (JsonText.GetInt(o, "format", 1) > 1)
                throw new FormatException("Шаблон сделан более новой версией редактора");

            TemplateTab tab;
            if (!Enum.TryParse(JsonText.GetString(o, "tab", "Common"), true, out tab)) tab = TemplateTab.Common;

            return new Template
            {
                Id = JsonText.GetString(o, "id", null),
                Display = JsonText.GetString(o, "display", null),
                Tab = tab,
                Description = JsonText.GetString(o, "description", null),
                Requires = JsonText.GetStrings(o, "requires"),
                Provides = JsonText.GetStrings(o, "provides"),
                Body = ModelJson.Load(JsonText.GetObject(o, "body"))
            };
        }

        private static List<object> ToList(List<string> l)
        {
            var r = new List<object>();
            foreach (string s in l) r.Add(s);
            return r;
        }
    }
}

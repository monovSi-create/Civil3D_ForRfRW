using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MseSa.Json;
using MseSa.Model;

namespace MseSa.Templates.Wall
{
    /// <summary>Узел конструкции стены: у каждого — своя деталь и своё место в логике построения.</summary>
    public enum PartKind
    {
        Facing,        // облицовка: один ряд (блок), повторяется по высоте
        Cap,           // омоноличивание (выравнивающий слой) по верхнему блоку
        Foundation,    // фундамент под нижним рядом
        Base,          // основание (подушка) под фундаментом
        Fill,          // слой засыпки между георешётками, повторяется по слоям
        Geogrid        // георешётка одного уровня, повторяется по слоям и маркам
    }

    // ======================================================================
    //  ДЕТАЛЬ
    // ======================================================================

    public sealed class PartPoint
    {
        public string Name = "";
        public string O = "0";
        public string E = "0";
        public List<string> Codes = new List<string>();
    }

    public sealed class PartLink
    {
        public string From = "";
        public string To = "";
        public List<string> Codes = new List<string>();
    }

    /// <summary>Фигура: точки по кругу (контур замыкается сам), коды фигуры и коды связей её границы.</summary>
    public sealed class PartShape
    {
        public List<string> Points = new List<string>();
        public List<string> Codes = new List<string>();
        public List<string> EdgeCodes = new List<string>();
    }

    /// <summary>
    /// Деталь конструкции: геометрия одного узла (блок облицовки, слой засыпки, фундамент…) в СВОЕЙ системе
    /// координат. Где деталь стоит, сколько раз повторяется и какие размеры получает, решает сборщик
    /// (<see cref="WallAssembler"/>) — это и есть вшитая логика построения стены; деталь только рисует себя
    /// от своего начала, пользуясь переменными узла (высота слоя, ширина до тыльной границы…).
    ///
    /// Геометрия задаётся либо таблицами (<see cref="Points"/>, <see cref="Links"/>, <see cref="Shapes"/>) —
    /// так их рисует пользователь, — либо шагами модели (<see cref="Body"/>.Steps) — так написаны встроенные
    /// детали со своими условиями (нижний блок TW1, дренажная призма). Параметры, цели и правила вдоль
    /// коридора детали — в <see cref="Body"/>; при сборке они сливаются с остальными по имени.
    /// </summary>
    public sealed class WallPart
    {
        public string Id;
        public PartKind Kind;
        public string Display;
        public string Description;

        /// <summary>Встроенная (из библиотеки): не сохраняется в папку пользователя и не правится на месте.</summary>
        public bool BuiltIn;

        /// <summary>Размеры, которые нужны логике стены (высота ряда, глубина подошвы…): выражения.</summary>
        public Dictionary<string, string> Dims = new Dictionary<string, string>(StringComparer.Ordinal);

        public List<PartPoint> Points = new List<PartPoint>();
        public List<PartLink> Links = new List<PartLink>();
        public List<PartShape> Shapes = new List<PartShape>();

        public SectionModel Body = new SectionModel();

        /// <summary>Деталь из таблиц: её можно открыть в конструкторе детали и поправить.</summary>
        public bool IsTable { get { return Body.Steps.Count == 0; } }

        public string Dim(string name, string fallback)
        {
            string v;
            return Dims.TryGetValue(name, out v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;
        }

        /// <summary>Шаги детали в её системе координат: таблицы — точки, затем связи, затем фигуры.</summary>
        public List<Step> BuildSteps()
        {
            if (!IsTable) return ModelJson.CloneSteps(Body.Steps);

            var steps = new List<Step>();
            foreach (PartPoint p in Points.Where(x => !string.IsNullOrWhiteSpace(x.Name)))
                steps.Add(new PointStep { Name = p.Name.Trim(), Offset = OrZero(p.O), Elevation = OrZero(p.E), Codes = new List<string>(p.Codes) });

            foreach (PartLink l in Links.Where(x => !string.IsNullOrWhiteSpace(x.From) && !string.IsNullOrWhiteSpace(x.To)))
                steps.Add(new LinkStep { From = l.From.Trim(), To = l.To.Trim(), Codes = new List<string>(l.Codes) });

            foreach (PartShape s in Shapes.Where(x => x.Points.Count > 1))
                steps.Add(new PathStep
                {
                    Points = new List<string>(s.Points),
                    Closed = true,
                    ShapeCodes = new List<string>(s.Codes),
                    LinkCodes = new List<string>(s.EdgeCodes)
                });

            return steps;
        }

        private static string OrZero(string s) { return string.IsNullOrWhiteSpace(s) ? "0" : s.Trim(); }

        public WallPart Clone()
        {
            WallPart c = WallPartJson.Load(WallPartJson.Save(this));
            c.BuiltIn = BuiltIn;
            return c;
        }
    }

    // ======================================================================
    //  КОНСТРУКЦИЯ
    // ======================================================================

    /// <summary>Марка георешётки: слои идут снизу вверх партиями по маркам, у каждой — свой счётчик.</summary>
    public sealed class GradeDef
    {
        public string Name = "RE560";
        public int Count = 60;
    }

    /// <summary>
    /// Конструкция армогрунтовой стены, как её собирает пользователь: по детали на узел (нет детали — узла нет),
    /// марки георешёток и значения параметров по умолчанию. Детали хранятся в конструкции целиком (копией),
    /// поэтому файл конструкции самодостаточен: его можно передать, и пакет из него соберётся так же.
    /// Модель сечения из неё строит <see cref="WallAssembler.Build"/>.
    /// </summary>
    public sealed class WallDesign
    {
        public string Name = "MseWall";
        public string Display = "Армогрунтовая стена";
        public string Description = "";
        public string Category = "MSE";

        public readonly Dictionary<PartKind, WallPart> Parts = new Dictionary<PartKind, WallPart>();
        public List<GradeDef> Grades = new List<GradeDef>();

        /// <summary>Значения параметров по умолчанию поверх тех, что объявили детали: double или string.</summary>
        public readonly Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.Ordinal);

        public WallPart Get(PartKind kind)
        {
            WallPart p;
            return Parts.TryGetValue(kind, out p) ? p : null;
        }

        public void Set(PartKind kind, WallPart part)
        {
            if (part == null) Parts.Remove(kind); else Parts[kind] = part;
        }

        public WallDesign Clone() { return WallDesignJson.FromJson(WallDesignJson.ToJson(this)); }
    }

    // ======================================================================
    //  JSON
    // ======================================================================

    public static class WallPartJson
    {
        public static string ToJson(WallPart p) { return JsonText.Write(Save(p), true); }

        public static WallPart FromJson(string text) { return Load(JsonText.AsObject(JsonText.Parse(text))); }

        public static Dictionary<string, object> Save(WallPart p)
        {
            var o = new Dictionary<string, object>();
            o["format"] = 1.0;
            o["type"] = "mse.part";
            o["id"] = p.Id;
            o["kind"] = p.Kind.ToString();
            o["display"] = p.Display;
            if (!string.IsNullOrEmpty(p.Description)) o["description"] = p.Description;

            var dims = new Dictionary<string, object>();
            foreach (KeyValuePair<string, string> kv in p.Dims) dims[kv.Key] = kv.Value;
            o["dims"] = dims;

            var pts = new List<object>();
            foreach (PartPoint pt in p.Points)
                pts.Add(new Dictionary<string, object> { { "name", pt.Name }, { "o", pt.O }, { "e", pt.E }, { "codes", Strs(pt.Codes) } });
            o["points"] = pts;

            var lks = new List<object>();
            foreach (PartLink l in p.Links)
                lks.Add(new Dictionary<string, object> { { "from", l.From }, { "to", l.To }, { "codes", Strs(l.Codes) } });
            o["links"] = lks;

            var shs = new List<object>();
            foreach (PartShape s in p.Shapes)
                shs.Add(new Dictionary<string, object> { { "points", Strs(s.Points) }, { "codes", Strs(s.Codes) }, { "edgeCodes", Strs(s.EdgeCodes) } });
            o["shapes"] = shs;

            o["body"] = ModelJson.Save(p.Body);
            return o;
        }

        public static WallPart Load(Dictionary<string, object> o)
        {
            if (o == null) throw new FormatException("Деталь: ожидался объект JSON");
            if (JsonText.GetInt(o, "format", 1) > 1) throw new FormatException("Деталь сделана более новой версией редактора");

            PartKind kind;
            string kindText = JsonText.GetString(o, "kind", null);
            if (!Enum.TryParse(kindText ?? "", true, out kind))
                throw new FormatException("Деталь: неизвестный узел «" + kindText + "»");

            var p = new WallPart
            {
                Id = JsonText.GetString(o, "id", null),
                Kind = kind,
                Display = JsonText.GetString(o, "display", "Деталь"),
                Description = JsonText.GetString(o, "description", null)
            };

            Dictionary<string, object> dims = JsonText.GetObject(o, "dims");
            if (dims != null)
                foreach (KeyValuePair<string, object> kv in dims)
                    p.Dims[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);

            List<object> pts = JsonText.GetList(o, "points");
            if (pts != null)
                foreach (object x in pts)
                {
                    Dictionary<string, object> d = JsonText.AsObject(x);
                    p.Points.Add(new PartPoint
                    {
                        Name = JsonText.GetString(d, "name", ""),
                        O = JsonText.GetString(d, "o", "0"),
                        E = JsonText.GetString(d, "e", "0"),
                        Codes = JsonText.GetStrings(d, "codes")
                    });
                }

            List<object> lks = JsonText.GetList(o, "links");
            if (lks != null)
                foreach (object x in lks)
                {
                    Dictionary<string, object> d = JsonText.AsObject(x);
                    p.Links.Add(new PartLink
                    {
                        From = JsonText.GetString(d, "from", ""),
                        To = JsonText.GetString(d, "to", ""),
                        Codes = JsonText.GetStrings(d, "codes")
                    });
                }

            List<object> shs = JsonText.GetList(o, "shapes");
            if (shs != null)
                foreach (object x in shs)
                {
                    Dictionary<string, object> d = JsonText.AsObject(x);
                    p.Shapes.Add(new PartShape
                    {
                        Points = JsonText.GetStrings(d, "points"),
                        Codes = JsonText.GetStrings(d, "codes"),
                        EdgeCodes = JsonText.GetStrings(d, "edgeCodes")
                    });
                }

            Dictionary<string, object> body = JsonText.GetObject(o, "body");
            if (body != null) p.Body = ModelJson.Load(body);
            return p;
        }

        internal static List<object> Strs(IEnumerable<string> l)
        {
            var r = new List<object>();
            foreach (string s in l) r.Add(s);
            return r;
        }
    }

    public static class WallDesignJson
    {
        public const string TypeTag = "mse.wall";

        public static string ToJson(WallDesign d)
        {
            var o = new Dictionary<string, object>();
            o["format"] = 1.0;
            o["type"] = TypeTag;
            o["name"] = d.Name;
            o["display"] = d.Display;
            o["description"] = d.Description ?? "";
            o["category"] = d.Category;

            var parts = new Dictionary<string, object>();
            foreach (KeyValuePair<PartKind, WallPart> kv in d.Parts.OrderBy(k => k.Key))
            {
                Dictionary<string, object> pj = WallPartJson.Save(kv.Value);
                if (kv.Value.BuiltIn) pj["builtIn"] = true;
                parts[kv.Key.ToString()] = pj;
            }
            o["parts"] = parts;

            var grades = new List<object>();
            foreach (GradeDef g in d.Grades)
                grades.Add(new Dictionary<string, object> { { "name", g.Name }, { "count", (double)g.Count } });
            o["grades"] = grades;

            var values = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> kv in d.Values.OrderBy(k => k.Key, StringComparer.Ordinal)) values[kv.Key] = kv.Value;
            o["values"] = values;

            return JsonText.Write(o, true);
        }

        /// <summary>Файл — конструкция стены (а не модель сечения для узлового редактора)?</summary>
        public static bool IsDesign(string text)
        {
            try
            {
                Dictionary<string, object> o = JsonText.AsObject(JsonText.Parse(text));
                return o != null && JsonText.GetString(o, "type", null) == TypeTag;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static WallDesign FromJson(string text)
        {
            Dictionary<string, object> o = JsonText.AsObject(JsonText.Parse(text));
            if (o == null) throw new FormatException("Конструкция: ожидался объект JSON");
            if (JsonText.GetString(o, "type", null) != TypeTag) throw new FormatException("Файл — не конструкция стены");
            if (JsonText.GetInt(o, "format", 1) > 1) throw new FormatException("Конструкция сделана более новой версией редактора");

            var d = new WallDesign
            {
                Name = JsonText.GetString(o, "name", "MseWall"),
                Display = JsonText.GetString(o, "display", "Стена"),
                Description = JsonText.GetString(o, "description", ""),
                Category = JsonText.GetString(o, "category", "MSE")
            };

            Dictionary<string, object> parts = JsonText.GetObject(o, "parts");
            if (parts != null)
                foreach (KeyValuePair<string, object> kv in parts)
                {
                    Dictionary<string, object> pj = JsonText.AsObject(kv.Value);
                    WallPart p = WallPartJson.Load(pj);
                    p.BuiltIn = JsonText.GetBool(pj, "builtIn", false);
                    d.Parts[p.Kind] = p;
                }

            List<object> grades = JsonText.GetList(o, "grades");
            if (grades != null)
                foreach (object x in grades)
                {
                    Dictionary<string, object> g = JsonText.AsObject(x);
                    d.Grades.Add(new GradeDef { Name = JsonText.GetString(g, "name", "Grid"), Count = JsonText.GetInt(g, "count", 0) });
                }

            Dictionary<string, object> values = JsonText.GetObject(o, "values");
            if (values != null)
                foreach (KeyValuePair<string, object> kv in values)
                    if (kv.Value is double || kv.Value is string) d.Values[kv.Key] = kv.Value;

            return d;
        }
    }
}

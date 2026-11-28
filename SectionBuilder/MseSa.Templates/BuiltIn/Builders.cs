using System.Collections.Generic;
using System.Globalization;
using MseSa.Model;

namespace MseSa.Templates.BuiltIn
{
    /// <summary>Короткие конструкторы шагов и параметров: встроенные заготовки читаются почти как формулы VB-кода.</summary>
    internal static class B
    {
        public static string N(double v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        public static PointStep P(string name, string o, string e, params string[] codes)
        {
            return new PointStep { Name = name, Offset = o, Elevation = e, Codes = new List<string>(codes) };
        }

        public static LetStep Let(string name, string value, string comment = null)
        {
            return new LetStep { Name = name, Value = value, Comment = comment };
        }

        public static LinkStep L(string from, string to, params string[] codes)
        {
            return new LinkStep { From = from, To = to, Codes = new List<string>(codes) };
        }

        public static EdgeCodes E(int index, params string[] codes)
        {
            return new EdgeCodes { Index = index, Codes = new List<string>(codes) };
        }

        public static string[] C(params string[] codes)
        {
            return codes;
        }

        /// <summary>Цепочка связей через точки; замкнутая с кодами фигуры даёт ещё и фигуру.</summary>
        public static PathStep Path(string[] points, bool closed, string[] linkCodes, string[] shapeCodes,
                                    params EdgeCodes[] edges)
        {
            var p = new PathStep { Closed = closed };
            p.Points.AddRange(points);
            if (linkCodes != null) p.LinkCodes.AddRange(linkCodes);
            if (shapeCodes != null) p.ShapeCodes.AddRange(shapeCodes);
            p.Edges.AddRange(edges);
            return p;
        }

        public static string[] Names(string prefix, int from, int to)
        {
            var list = new List<string>();
            for (int i = from; i <= to; i++) list.Add(prefix + i);
            return list.ToArray();
        }

        public static RepeatStep Rep(string var, string count, string from = "0", string comment = null)
        {
            return new RepeatStep { Var = var, Count = count, From = from, Comment = comment };
        }

        public static IfStep If(string cond, string comment = null)
        {
            return new IfStep { Cond = cond, Comment = comment };
        }

        // ---------------- параметры ----------------

        public static ParamDef D(string name, double def, string display, double? min = null, double? max = null,
                                 string group = null, string description = null)
        {
            return new ParamDef
            {
                Name = name, Kind = ParamKind.Double, Default = def, Display = display,
                Min = min, Max = max, Group = group, Description = description
            };
        }

        public static ParamDef I(string name, int def, string display, double? min = null, double? max = null,
                                 string group = null, string description = null)
        {
            return new ParamDef
            {
                Name = name, Kind = ParamKind.Long, Default = (double)def, Display = display,
                Min = min, Max = max, Group = group, Description = description
            };
        }

        /// <summary>Сторона установки: 0 — справа, 1 — слева.</summary>
        public static ParamDef Side()
        {
            return new ParamDef
            {
                Name = "Side", Kind = ParamKind.Enum, Default = 0.0, Display = "Сторона",
                Description = "Сторона установки относительно оси",
                Items =
                {
                    new EnumItem { Key = "Right", Display = "Справа", Value = 0 },
                    new EnumItem { Key = "Left", Display = "Слева", Value = 1 }
                }
            };
        }

        // Общие параметры стены: одинаковые определения во всех заготовках, поэтому при склейке
        // сливаются в один параметр.
        public static ParamDef FaceAngle() { return D("FaceAngle", 4.0, "Наклон лицевой грани, °", 0.0, 30.0, "Общее"); }
        public static ParamDef LayerStep() { return D("LayerStep", 0.45, "Шаг георешёток, м", 0.05, null, "Армирование"); }
        public static ParamDef BaseLayerStep() { return D("BaseLayerStep", 0.15, "Отступ первого слоя георешётки, м", 0.0, null, "Армирование"); }
        public static ParamDef GridLength() { return D("GridLength", 3.0, "Длина георешёток, м", 0.5, null, "Армирование"); }
        public static ParamDef PrepHeight() { return D("PrepHeight", 0.02, "Толщина подготовки, м", 0.0, null, "Основание"); }
        public static ParamDef FoundWidth() { return D("FoundWidth", 0.8, "Ширина фундамента, м", 0.1, null, "Основание"); }
        public static ParamDef FoundHeight() { return D("FoundHeight", 0.3, "Высота фундамента, м", 0.05, null, "Основание"); }
        public static ParamDef GeotextileOverlap() { return D("GeotextileOverlap", 0.3, "Перехлёст геотекстиля, м", 0.0, null, "Засыпка"); }

        /// <summary>Счётчик слоёв георешёток данного типа (RE520…RE580 — по порядку снизу вверх: 580, 570, 560, 540, 520).</summary>
        public static ParamDef ReCount(string type)
        {
            return I("RE" + type + "Count", 0, "Кол-во RE" + type, 0, 60, "Армирование");
        }

        public static TargetDef TopProfile()
        {
            return new TargetDef { Name = "TopProfile", Kind = TargetKind.Elevation, Display = "Верхний профиль", Description = "Отметка верха стены" };
        }

        public static TargetDef BackBoundary()
        {
            return new TargetDef { Name = "BackBoundary", Kind = TargetKind.Offset, Display = "Тыльная граница", Description = "Тыльная граница засыпки" };
        }
    }
}

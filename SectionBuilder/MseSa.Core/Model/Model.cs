using System;
using System.Collections.Generic;
using System.Globalization;
using MseSa.Json;

namespace MseSa.Model
{
    // ======================================================================
    //  ПАРАМЕТРЫ И ЦЕЛИ
    // ======================================================================

    public enum ParamKind { Double, Long, String, Bool, Enum }

    public sealed class EnumItem
    {
        public string Key;       // латиница: идёт в .atc и в код
        public string Display;   // что видит пользователь
        public int Value;
    }

    /// <summary>
    /// Входной параметр подсборки. <see cref="Name"/> — идентификатор (латиница, цифры, _):
    /// он же имя в коде, имя элемента в .atc и имя переменной в выражениях.
    /// Русское название — <see cref="Display"/>.
    /// </summary>
    public sealed class ParamDef
    {
        public string Name;
        public ParamKind Kind = ParamKind.Double;
        public object Default = 0.0;       // double | string | bool
        public string Display;
        public string Description;
        public string Group;               // раздел в списке свойств редактора
        public double? Min;
        public double? Max;
        public List<EnumItem> Items = new List<EnumItem>();

        public string DisplayOrName { get { return string.IsNullOrEmpty(Display) ? Name : Display; } }
    }

    public enum TargetKind { Elevation, Offset, Surface }

    /// <summary>
    /// Цель, которую в Civil 3D задают подсборке в коридоре (отметка, смещение, поверхность).
    /// В выражениях доступна как <c>Имя</c> (значение; NaN, если цель не задана) и <c>has.Имя</c>.
    /// Отметка и смещение — относительно точки присоединения, смещение — от оси к наружной стороне.
    /// </summary>
    public sealed class TargetDef
    {
        public string Name;
        public TargetKind Kind = TargetKind.Elevation;
        public string Display;
        public string Description;

        public string DisplayOrName { get { return string.IsNullOrEmpty(Display) ? Name : Display; } }
    }

    // ======================================================================
    //  ШАГИ ПОСТРОЕНИЯ
    // ======================================================================

    /// <summary>
    /// Шаг построения сечения. Шаги выполняются по порядку; циклы и условия содержат вложенные шаги.
    /// Координаты в выражениях — локальные: смещение растёт от оси наружу (сторона учитывается
    /// при выводе), отметка отсчитывается от точки присоединения.
    /// </summary>
    public abstract class Step
    {
        public string Comment;

        /// <summary>Шаг выключен: в построении и проверке его нет (узел отсоединён от результата).</summary>
        public bool Disabled;

        public abstract string TypeName { get; }
    }

    /// <summary>Переменная: <c>Имя = выражение</c>. Уже объявленная выше обновляется (суммы в циклах).</summary>
    public sealed class LetStep : Step
    {
        public string Name;
        public string Value;
        public override string TypeName { get { return "let"; } }
    }

    /// <summary>Как по паре чисел <c>Offset</c> и <c>Elevation</c> получить точку от опорной (как в SAC).</summary>
    public enum PointMode
    {
        Offsets,   // Offset — приращение смещения, Elevation — приращение отметки
        Slope,     // Offset — приращение смещения, Elevation — уклон (подъём на 1 м по горизонтали)
        Grade,     // Elevation — приращение отметки, Offset — заложение (смещение на 1 м высоты)
        Angle      // Offset — угол от горизонтали в градусах, Elevation — длина
    }

    /// <summary>Точка сечения. После создания доступны <c>Имя.o</c> (смещение) и <c>Имя.e</c> (отметка).</summary>
    public sealed class PointStep : Step
    {
        public string Name;
        public string Offset = "0";
        public string Elevation = "0";
        public string From;                    // опорная точка; пусто — начало координат
        public PointMode Mode = PointMode.Offsets;
        public string OffsetTarget;            // цель-смещение: задана — заменяет вычисленное смещение
        public string ElevationTarget;         // цель-отметка или поверхность: заменяет вычисленную отметку
        public List<string> Codes = new List<string>();
        public override string TypeName { get { return "point"; } }
    }

    /// <summary>Связь между двумя уже созданными точками.</summary>
    public sealed class LinkStep : Step
    {
        public string Name;
        public string From;
        public string To;
        public List<string> Codes = new List<string>();
        public override string TypeName { get { return "link"; } }
    }

    public sealed class EdgeCodes
    {
        public int Index;
        public List<string> Codes = new List<string>();
    }

    /// <summary>
    /// Цепочка связей через точки. Замкнутая и с кодами фигуры даёт ещё и фигуру (shape).
    /// Коды отдельных рёбер задаются в <see cref="Edges"/> и заменяют общие.
    /// </summary>
    public sealed class PathStep : Step
    {
        public string Name;
        public List<string> Points = new List<string>();
        public bool Closed;
        public List<string> LinkCodes = new List<string>();
        public List<EdgeCodes> Edges = new List<EdgeCodes>();
        public List<string> ShapeCodes = new List<string>();
        public override string TypeName { get { return "path"; } }
    }

    /// <summary>
    /// Цикл. Со счётчиком: <c>Var</c> идёт от <c>From</c> с шагом <c>StepBy</c>, <c>Count</c> раз.
    /// С условием (<c>While</c>): пока оно истинно, но не больше <c>MaxIterations</c> раз.
    /// </summary>
    public sealed class RepeatStep : Step
    {
        public string Var = "i";
        public string From = "0";
        public string Count = "1";
        public string StepBy = "1";
        public string While;
        public int MaxIterations = 1000;
        public List<Step> Body = new List<Step>();
        public override string TypeName { get { return "repeat"; } }
    }

    /// <summary>Что делать с неполным слоем наверху.</summary>
    public enum LayerRemainder
    {
        Thin,      // отдельный слой меньшей толщины
        Merge,     // прибавить к предыдущему
        Skip       // не строить
    }

    /// <summary>
    /// Цикл слоёв: типовой слой (тело) ставится этаж за этажом от начала цикла до высоты <see cref="Total"/>.
    /// Внутри слоя точки отсчитываются от его нижнего угла, доступны номер слоя <c>Var</c> (с 1),
    /// <c>LayerZ</c> (низ слоя от начала цикла), <c>LayerH</c> (его толщина), <c>LayerCount</c>,
    /// <c>isFirst</c> и <c>isTop</c>.
    /// </summary>
    public sealed class LayersStep : Step
    {
        public string Name = "Слои";
        public string Var = "i";
        public string OriginO;                 // начало первого слоя в объемлющей области
        public string OriginE;
        public string Height = "0.5";          // толщина типового слоя (шаг)
        public string FirstHeight;             // толщина первого слоя, если отличается
        public string Total = "3";             // до какой высоты от начала цикла строить
        public string Shift;                   // сдвиг слоя по смещению на 1 м высоты (наклон лица)
        public string MaxLayers;               // не больше слоёв, чем
        public LayerRemainder Remainder = LayerRemainder.Thin;
        public List<Step> Body = new List<Step>();
        public override string TypeName { get { return "layers"; } }
    }

    public sealed class IfStep : Step
    {
        public string Cond;
        public List<Step> Then = new List<Step>();
        public List<Step> Else = new List<Step>();
        public override string TypeName { get { return "if"; } }
    }

    /// <summary>
    /// Именованная группа шагов — для порядка в редакторе («Облицовка», «Дренаж»).
    /// С заданным началом (<see cref="OriginO"/>, <see cref="OriginE"/>) группа — деталь в своей системе
    /// координат: начало считается в объемлющей области, а точки внутри задаются и читаются (<c>P.o</c>, <c>P.e</c>)
    /// относительно него. Так одна и та же деталь (блок, слой засыпки) ставится в любое место сечения.
    /// </summary>
    public sealed class GroupStep : Step
    {
        public string Name;
        public string OriginO;                 // null или пусто — без сдвига
        public string OriginE;
        public List<Step> Body = new List<Step>();

        public bool HasOrigin { get { return !string.IsNullOrWhiteSpace(OriginO) || !string.IsNullOrWhiteSpace(OriginE); } }
        public override string TypeName { get { return "group"; } }
    }

    // ======================================================================
    //  ПРАВИЛА ВДОЛЬ КОРИДОРА
    // ======================================================================

    /// <summary>
    /// Правило расстановки дополнительных сечений вдоль области коридора. Правило только
    /// ВЫЧИСЛЯЕТ пикеты (<see cref="MseSa.Along"/>); писать их в коридор будет подсборка.
    /// <see cref="Description"/> — метка в коридоре: по ней свои сечения отличают от чужих.
    /// </summary>
    public abstract class AlongRule
    {
        public string Description;
        public double HalfGap = 0.0005;        // пары сечений «до» и «после» излома
        public string When;                    // правило действует, пока условие истинно; пусто — всегда
        public abstract string TypeName { get; }
    }

    /// <summary>
    /// Пикеты, где целевой профиль пересекает уровни: высоты слоёв засыпки, георешёток, блоков.
    /// Уровни: <c>BaseHeight</c>, затем <c>Count</c>-1 раз по <c>StepHeight</c>.
    /// </summary>
    public sealed class LevelCrossingsRule : AlongRule
    {
        public string Target;                  // имя цели-отметки
        public string BaseHeight = "0";
        public string StepHeight = "0.5";
        public string Count = "1";
        public string Snap;                    // шаг сетки от начала области: пикет пересечения притягивается к ней
        public override string TypeName { get { return "levels"; } }
    }

    /// <summary>Пикеты с постоянным шагом вдоль области: выпуски дренажа и подобное.</summary>
    public sealed class PeriodicRule : AlongRule
    {
        public string Step = "5";
        public string Offset = "0";            // от начала области
        public override string TypeName { get { return "periodic"; } }
    }

    /// <summary>Пары сечений на каждом изломе целевого профиля внутри области.</summary>
    public sealed class ProfileBreaksRule : AlongRule
    {
        public string Target;
        public override string TypeName { get { return "breaks"; } }
    }

    /// <summary>
    /// Переход у границы области, где профиль имеет скачок (щебёночная подушка): от границы
    /// на <c>Offset</c> — полная высота, дальше линейный переход длиной <c>Height</c>/<c>Slope</c>
    /// с остановками на каждом из <c>Levels</c> уровней по <c>LevelHeight</c>.
    /// Скачок в начале области — отметка перед границей ниже отметки на ней; в конце — после границы ниже.
    /// </summary>
    public sealed class BoundaryTransitionRule : AlongRule
    {
        public string Offset = "0";            // отступ от границы до начала перехода
        public string Height = "0.3";          // высота перехода
        public string Slope = "1.5";           // заложение: расстояние вдоль оси на 1 м высоты
        public string LevelHeight = "0.3";     // шаг уровней внутри перехода
        public string Levels = "1";            // число уровней
        public string Probe = "0.01";          // на сколько отступить от границы, чтобы увидеть скачок
        public override string TypeName { get { return "transition"; } }
    }

    // ======================================================================
    //  МОДЕЛЬ СЕЧЕНИЯ
    // ======================================================================

    public sealed class SectionModel
    {
        public int FormatVersion = 1;
        public string Name = "MseSection";       // имя класса и сборки: латиница, цифры, _
        public string Display = "Сечение";      // название на палитре
        public string Description = "";
        public string Category = "MSE";
        public string Units = "m";

        public List<ParamDef> Params = new List<ParamDef>();
        public List<TargetDef> Targets = new List<TargetDef>();
        public List<Step> Steps = new List<Step>();
        public List<AlongRule> Rules = new List<AlongRule>();

        public ParamDef FindParam(string name)
        {
            return Params.Find(p => string.Equals(p.Name, name, StringComparison.Ordinal));
        }

        public TargetDef FindTarget(string name)
        {
            return Targets.Find(t => string.Equals(t.Name, name, StringComparison.Ordinal));
        }
    }

    // ======================================================================
    //  JSON
    // ======================================================================

    public static class ModelJson
    {
        public static string ToJson(SectionModel m)
        {
            return JsonText.Write(Save(m), true);
        }

        public static SectionModel FromJson(string text)
        {
            return Load(JsonText.AsObject(JsonText.Parse(text)));
        }

        // -------- копирование: шаблоны переиспользуются, их шаги нельзя отдавать моделям как есть --------

        public static List<Step> CloneSteps(List<Step> steps)
        {
            return LoadSteps(SaveSteps(steps));
        }

        public static AlongRule CloneRule(AlongRule rule)
        {
            return LoadRule(SaveRule(rule));
        }

        public static ParamDef CloneParam(ParamDef p)
        {
            return LoadParam(SaveParam(p));
        }

        public static TargetDef CloneTarget(TargetDef t)
        {
            return new TargetDef { Name = t.Name, Kind = t.Kind, Display = t.Display, Description = t.Description };
        }

        // -------- запись --------

        public static Dictionary<string, object> Save(SectionModel m)
        {
            var o = new Dictionary<string, object>();
            o["format"] = (double)m.FormatVersion;
            o["name"] = m.Name;
            o["display"] = m.Display;
            o["description"] = m.Description;
            o["category"] = m.Category;
            o["units"] = m.Units;

            var ps = new List<object>();
            foreach (ParamDef p in m.Params) ps.Add(SaveParam(p));
            o["params"] = ps;

            var ts = new List<object>();
            foreach (TargetDef t in m.Targets)
            {
                var d = new Dictionary<string, object>();
                d["name"] = t.Name;
                d["kind"] = t.Kind.ToString();
                d["display"] = t.Display;
                if (!string.IsNullOrEmpty(t.Description)) d["description"] = t.Description;
                ts.Add(d);
            }

            o["targets"] = ts;
            o["steps"] = SaveSteps(m.Steps);

            var rs = new List<object>();
            foreach (AlongRule r in m.Rules) rs.Add(SaveRule(r));
            o["rules"] = rs;
            return o;
        }

        private static Dictionary<string, object> SaveParam(ParamDef p)
        {
            var d = new Dictionary<string, object>();
            d["name"] = p.Name;
            d["kind"] = p.Kind.ToString();
            d["default"] = p.Default;
            d["display"] = p.Display;
            if (!string.IsNullOrEmpty(p.Description)) d["description"] = p.Description;
            if (!string.IsNullOrEmpty(p.Group)) d["group"] = p.Group;
            if (p.Min.HasValue) d["min"] = p.Min.Value;
            if (p.Max.HasValue) d["max"] = p.Max.Value;

            if (p.Items.Count > 0)
            {
                var items = new List<object>();
                foreach (EnumItem e in p.Items)
                {
                    var ed = new Dictionary<string, object>();
                    ed["key"] = e.Key;
                    ed["display"] = e.Display;
                    ed["value"] = (double)e.Value;
                    items.Add(ed);
                }

                d["items"] = items;
            }

            return d;
        }

        private static List<object> SaveSteps(List<Step> steps)
        {
            var list = new List<object>();
            foreach (Step s in steps) list.Add(SaveStep(s));
            return list;
        }

        private static List<object> Strs(List<string> l)
        {
            var r = new List<object>();
            foreach (string s in l) r.Add(s);
            return r;
        }

        private static Dictionary<string, object> SaveStep(Step s)
        {
            var d = new Dictionary<string, object>();
            d["type"] = s.TypeName;
            if (!string.IsNullOrEmpty(s.Comment)) d["comment"] = s.Comment;
            if (s.Disabled) d["disabled"] = true;

            var let = s as LetStep;
            if (let != null) { d["name"] = let.Name; d["value"] = let.Value; return d; }

            var pt = s as PointStep;
            if (pt != null)
            {
                d["name"] = pt.Name; d["offset"] = pt.Offset; d["elevation"] = pt.Elevation;
                if (!string.IsNullOrEmpty(pt.From)) d["from"] = pt.From;
                if (pt.Mode != PointMode.Offsets) d["mode"] = pt.Mode.ToString();
                if (!string.IsNullOrEmpty(pt.OffsetTarget)) d["offsetTarget"] = pt.OffsetTarget;
                if (!string.IsNullOrEmpty(pt.ElevationTarget)) d["elevationTarget"] = pt.ElevationTarget;
                if (pt.Codes.Count > 0) d["codes"] = Strs(pt.Codes);
                return d;
            }

            var lk = s as LinkStep;
            if (lk != null)
            {
                if (!string.IsNullOrEmpty(lk.Name)) d["name"] = lk.Name;
                d["from"] = lk.From; d["to"] = lk.To;
                if (lk.Codes.Count > 0) d["codes"] = Strs(lk.Codes);
                return d;
            }

            var path = s as PathStep;
            if (path != null)
            {
                if (!string.IsNullOrEmpty(path.Name)) d["name"] = path.Name;
                d["points"] = Strs(path.Points);
                if (path.Closed) d["closed"] = true;
                if (path.LinkCodes.Count > 0) d["linkCodes"] = Strs(path.LinkCodes);

                if (path.Edges.Count > 0)
                {
                    var edges = new List<object>();
                    foreach (EdgeCodes e in path.Edges)
                    {
                        var ed = new Dictionary<string, object>();
                        ed["index"] = (double)e.Index;
                        ed["codes"] = Strs(e.Codes);
                        edges.Add(ed);
                    }

                    d["edges"] = edges;
                }

                if (path.ShapeCodes.Count > 0) d["shapeCodes"] = Strs(path.ShapeCodes);
                return d;
            }

            var rep = s as RepeatStep;
            if (rep != null)
            {
                d["var"] = rep.Var;
                if (!string.IsNullOrEmpty(rep.While)) d["while"] = rep.While;
                else d["count"] = rep.Count;
                d["from"] = rep.From;
                d["stepBy"] = rep.StepBy;
                d["max"] = (double)rep.MaxIterations;
                d["body"] = SaveSteps(rep.Body);
                return d;
            }

            var ly = s as LayersStep;
            if (ly != null)
            {
                d["name"] = ly.Name;
                d["var"] = ly.Var;
                if (!string.IsNullOrWhiteSpace(ly.OriginO)) d["originO"] = ly.OriginO;
                if (!string.IsNullOrWhiteSpace(ly.OriginE)) d["originE"] = ly.OriginE;
                d["height"] = ly.Height;
                if (!string.IsNullOrWhiteSpace(ly.FirstHeight)) d["firstHeight"] = ly.FirstHeight;
                d["total"] = ly.Total;
                if (!string.IsNullOrWhiteSpace(ly.Shift)) d["shift"] = ly.Shift;
                if (!string.IsNullOrWhiteSpace(ly.MaxLayers)) d["maxLayers"] = ly.MaxLayers;
                d["remainder"] = ly.Remainder.ToString();
                d["body"] = SaveSteps(ly.Body);
                return d;
            }

            var iff = s as IfStep;
            if (iff != null)
            {
                d["cond"] = iff.Cond;
                d["then"] = SaveSteps(iff.Then);
                if (iff.Else.Count > 0) d["else"] = SaveSteps(iff.Else);
                return d;
            }

            var grp = s as GroupStep;
            if (grp != null)
            {
                d["name"] = grp.Name;
                if (!string.IsNullOrWhiteSpace(grp.OriginO)) d["originO"] = grp.OriginO;
                if (!string.IsNullOrWhiteSpace(grp.OriginE)) d["originE"] = grp.OriginE;
                d["body"] = SaveSteps(grp.Body);
                return d;
            }

            throw new InvalidOperationException("Неизвестный шаг " + s.GetType().Name);
        }

        private static Dictionary<string, object> SaveRule(AlongRule r)
        {
            var d = new Dictionary<string, object>();
            d["type"] = r.TypeName;
            d["description"] = r.Description;
            d["halfGap"] = r.HalfGap;
            if (!string.IsNullOrWhiteSpace(r.When)) d["when"] = r.When;

            var lv = r as LevelCrossingsRule;
            if (lv != null)
            {
                d["target"] = lv.Target; d["baseHeight"] = lv.BaseHeight;
                d["stepHeight"] = lv.StepHeight; d["count"] = lv.Count;
                if (!string.IsNullOrWhiteSpace(lv.Snap)) d["snap"] = lv.Snap;
                return d;
            }

            var pr = r as PeriodicRule;
            if (pr != null) { d["step"] = pr.Step; d["offset"] = pr.Offset; return d; }

            var br = r as ProfileBreaksRule;
            if (br != null) { d["target"] = br.Target; return d; }

            var tr = r as BoundaryTransitionRule;
            if (tr != null)
            {
                d["offset"] = tr.Offset; d["height"] = tr.Height; d["slope"] = tr.Slope;
                d["levelHeight"] = tr.LevelHeight; d["levels"] = tr.Levels; d["probe"] = tr.Probe;
                return d;
            }

            throw new InvalidOperationException("Неизвестное правило " + r.GetType().Name);
        }

        // -------- чтение --------

        public static SectionModel Load(Dictionary<string, object> o)
        {
            if (o == null) throw new FormatException("Модель: ожидался объект JSON");

            var m = new SectionModel();
            m.FormatVersion = JsonText.GetInt(o, "format", 1);
            if (m.FormatVersion > 1)
                throw new FormatException("Модель сделана более новой версией редактора (формат " + m.FormatVersion + ")");

            m.Name = JsonText.GetString(o, "name", "MseSection");
            m.Display = JsonText.GetString(o, "display", m.Name);
            m.Description = JsonText.GetString(o, "description", "");
            m.Category = JsonText.GetString(o, "category", "MSE");
            m.Units = JsonText.GetString(o, "units", "m");

            List<object> ps = JsonText.GetList(o, "params");
            if (ps != null) foreach (object p in ps) m.Params.Add(LoadParam(JsonText.AsObject(p)));

            List<object> ts = JsonText.GetList(o, "targets");
            if (ts != null)
            {
                foreach (object t in ts)
                {
                    Dictionary<string, object> d = JsonText.AsObject(t);
                    m.Targets.Add(new TargetDef
                    {
                        Name = JsonText.GetString(d, "name", null),
                        Kind = ParseEnum(JsonText.GetString(d, "kind", "Elevation"), TargetKind.Elevation),
                        Display = JsonText.GetString(d, "display", null),
                        Description = JsonText.GetString(d, "description", null)
                    });
                }
            }

            m.Steps = LoadSteps(JsonText.GetList(o, "steps"));

            List<object> rs = JsonText.GetList(o, "rules");
            if (rs != null) foreach (object r in rs) m.Rules.Add(LoadRule(JsonText.AsObject(r)));

            return m;
        }

        private static T ParseEnum<T>(string text, T fallback) where T : struct
        {
            T v;
            return Enum.TryParse(text, true, out v) ? v : fallback;
        }

        private static ParamDef LoadParam(Dictionary<string, object> d)
        {
            var p = new ParamDef
            {
                Name = JsonText.GetString(d, "name", null),
                Kind = ParseEnum(JsonText.GetString(d, "kind", "Double"), ParamKind.Double),
                Display = JsonText.GetString(d, "display", null),
                Description = JsonText.GetString(d, "description", null),
                Group = JsonText.GetString(d, "group", null)
            };

            object def;
            d.TryGetValue("default", out def);
            switch (p.Kind)
            {
                case ParamKind.String: p.Default = def == null ? "" : Convert.ToString(def, CultureInfo.InvariantCulture); break;
                case ParamKind.Bool: p.Default = def is bool ? (bool)def : false; break;
                default: p.Default = def is double ? (double)def : 0.0; break;
            }

            if (d.ContainsKey("min")) p.Min = JsonText.GetDouble(d, "min", 0.0);
            if (d.ContainsKey("max")) p.Max = JsonText.GetDouble(d, "max", 0.0);

            List<object> items = JsonText.GetList(d, "items");
            if (items != null)
            {
                foreach (object i in items)
                {
                    Dictionary<string, object> id = JsonText.AsObject(i);
                    p.Items.Add(new EnumItem
                    {
                        Key = JsonText.GetString(id, "key", null),
                        Display = JsonText.GetString(id, "display", null),
                        Value = JsonText.GetInt(id, "value", 0)
                    });
                }
            }

            return p;
        }

        private static List<Step> LoadSteps(List<object> list)
        {
            var steps = new List<Step>();
            if (list == null) return steps;
            foreach (object o in list) steps.Add(LoadStep(JsonText.AsObject(o)));
            return steps;
        }

        private static Step LoadStep(Dictionary<string, object> d)
        {
            if (d == null) throw new FormatException("Шаг: ожидался объект");

            string type = JsonText.GetString(d, "type", "");
            Step s;
            switch (type)
            {
                case "let":
                    s = new LetStep
                    {
                        Name = JsonText.GetString(d, "name", null),
                        Value = JsonText.GetString(d, "value", "0")
                    };
                    break;

                case "point":
                    s = new PointStep
                    {
                        Name = JsonText.GetString(d, "name", null),
                        Offset = JsonText.GetString(d, "offset", "0"),
                        Elevation = JsonText.GetString(d, "elevation", "0"),
                        From = JsonText.GetString(d, "from", null),
                        Mode = ParseEnum(JsonText.GetString(d, "mode", "Offsets"), PointMode.Offsets),
                        OffsetTarget = JsonText.GetString(d, "offsetTarget", null),
                        ElevationTarget = JsonText.GetString(d, "elevationTarget", null),
                        Codes = JsonText.GetStrings(d, "codes")
                    };
                    break;

                case "link":
                    s = new LinkStep
                    {
                        Name = JsonText.GetString(d, "name", null),
                        From = JsonText.GetString(d, "from", null),
                        To = JsonText.GetString(d, "to", null),
                        Codes = JsonText.GetStrings(d, "codes")
                    };
                    break;

                case "path":
                {
                    var path = new PathStep
                    {
                        Name = JsonText.GetString(d, "name", null),
                        Points = JsonText.GetStrings(d, "points"),
                        Closed = JsonText.GetBool(d, "closed", false),
                        LinkCodes = JsonText.GetStrings(d, "linkCodes"),
                        ShapeCodes = JsonText.GetStrings(d, "shapeCodes")
                    };

                    List<object> edges = JsonText.GetList(d, "edges");
                    if (edges != null)
                    {
                        foreach (object e in edges)
                        {
                            Dictionary<string, object> ed = JsonText.AsObject(e);
                            path.Edges.Add(new EdgeCodes
                            {
                                Index = JsonText.GetInt(ed, "index", 0),
                                Codes = JsonText.GetStrings(ed, "codes")
                            });
                        }
                    }

                    s = path;
                    break;
                }

                case "repeat":
                    s = new RepeatStep
                    {
                        Var = JsonText.GetString(d, "var", "i"),
                        From = JsonText.GetString(d, "from", "0"),
                        Count = JsonText.GetString(d, "count", "1"),
                        StepBy = JsonText.GetString(d, "stepBy", "1"),
                        While = JsonText.GetString(d, "while", null),
                        MaxIterations = JsonText.GetInt(d, "max", 1000),
                        Body = LoadSteps(JsonText.GetList(d, "body"))
                    };
                    break;

                case "layers":
                    s = new LayersStep
                    {
                        Name = JsonText.GetString(d, "name", "Слои"),
                        Var = JsonText.GetString(d, "var", "i"),
                        OriginO = JsonText.GetString(d, "originO", null),
                        OriginE = JsonText.GetString(d, "originE", null),
                        Height = JsonText.GetString(d, "height", "0.5"),
                        FirstHeight = JsonText.GetString(d, "firstHeight", null),
                        Total = JsonText.GetString(d, "total", "3"),
                        Shift = JsonText.GetString(d, "shift", null),
                        MaxLayers = JsonText.GetString(d, "maxLayers", null),
                        Remainder = ParseEnum(JsonText.GetString(d, "remainder", "Thin"), LayerRemainder.Thin),
                        Body = LoadSteps(JsonText.GetList(d, "body"))
                    };
                    break;

                case "if":
                    s = new IfStep
                    {
                        Cond = JsonText.GetString(d, "cond", "true"),
                        Then = LoadSteps(JsonText.GetList(d, "then")),
                        Else = LoadSteps(JsonText.GetList(d, "else"))
                    };
                    break;

                case "group":
                    s = new GroupStep
                    {
                        Name = JsonText.GetString(d, "name", null),
                        OriginO = JsonText.GetString(d, "originO", null),
                        OriginE = JsonText.GetString(d, "originE", null),
                        Body = LoadSteps(JsonText.GetList(d, "body"))
                    };
                    break;

                default:
                    throw new FormatException("Неизвестный тип шага «" + type + "»");
            }

            s.Comment = JsonText.GetString(d, "comment", null);
            s.Disabled = JsonText.GetBool(d, "disabled", false);
            return s;
        }

        private static AlongRule LoadRule(Dictionary<string, object> d)
        {
            if (d == null) throw new FormatException("Правило: ожидался объект");

            string type = JsonText.GetString(d, "type", "");
            AlongRule r;
            switch (type)
            {
                case "levels":
                    r = new LevelCrossingsRule
                    {
                        Target = JsonText.GetString(d, "target", null),
                        BaseHeight = JsonText.GetString(d, "baseHeight", "0"),
                        StepHeight = JsonText.GetString(d, "stepHeight", "0.5"),
                        Count = JsonText.GetString(d, "count", "1"),
                        Snap = JsonText.GetString(d, "snap", null)
                    };
                    break;

                case "periodic":
                    r = new PeriodicRule
                    {
                        Step = JsonText.GetString(d, "step", "5"),
                        Offset = JsonText.GetString(d, "offset", "0")
                    };
                    break;

                case "breaks":
                    r = new ProfileBreaksRule { Target = JsonText.GetString(d, "target", null) };
                    break;

                case "transition":
                    r = new BoundaryTransitionRule
                    {
                        Offset = JsonText.GetString(d, "offset", "0"),
                        Height = JsonText.GetString(d, "height", "0.3"),
                        Slope = JsonText.GetString(d, "slope", "1.5"),
                        LevelHeight = JsonText.GetString(d, "levelHeight", "0.3"),
                        Levels = JsonText.GetString(d, "levels", "1"),
                        Probe = JsonText.GetString(d, "probe", "0.01")
                    };
                    break;

                default:
                    throw new FormatException("Неизвестный тип правила «" + type + "»");
            }

            r.Description = JsonText.GetString(d, "description", "доп.сечения");
            r.HalfGap = JsonText.GetDouble(d, "halfGap", 0.0005);
            r.When = JsonText.GetString(d, "when", null);
            return r;
        }
    }
}

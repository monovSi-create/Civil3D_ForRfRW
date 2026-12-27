using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MseSa.Model;
using static MseSa.Templates.BuiltIn.B;

namespace MseSa.Templates.Wall
{
    /// <summary>Размер детали, нужный логике стены: имя, подпись, выражение по умолчанию.</summary>
    public sealed class DimSpec
    {
        public string Name;
        public string Display;
        public string Default;
        public string Description;
    }

    /// <summary>Переменная, которую логика стены даёт детали: имя и что значит.</summary>
    public sealed class SlotVar
    {
        public string Name;
        public string Description;
        public SlotVar(string name, string description) { Name = name; Description = description; }
    }

    /// <summary>
    /// Вшитая логика армогрунтовой стены (по TW1_Typical.vb): из конструкции — деталей по узлам — строит
    /// модель сечения, которую генератор превращает в подсборку. Деталь рисует только себя в своих
    /// координатах; сборщик решает, где она стоит и сколько раз повторяется:
    ///
    ///  • облицовка — рядами снизу вверх: число рядов по высоте стены (с учётом наименьшей толщины
    ///    омоноличивания), каждый ряд сдвинут на «сдвиг ряда», верх стены — над осью;
    ///  • омоноличивание — один раз, на верхнем ряду, высотой до верха стены;
    ///  • фундамент — под нижним рядом, основание — под подошвой фундамента;
    ///  • слои засыпки — нижний до первой георешётки, затем по слою между георешётками, сверху остаток;
    ///  • георешётки — на каждом уровне слоя, партиями по маркам снизу вверх; слоёв не больше, чем
    ///    помещается под облицовкой (MaxLayers/CapLayers из wallCreate);
    ///  • дополнительные сечения коридора — где профиль пересекает уровни слоёв, плюс правила деталей.
    /// </summary>
    public static class WallAssembler
    {
        /// <summary>В кодах детали георешётки заменяется названием марки.</summary>
        public const string GradePlaceholder = "{grade}";

        /// <summary>Узлы в порядке показа.</summary>
        public static readonly PartKind[] Kinds =
        {
            PartKind.Facing, PartKind.Cap, PartKind.Foundation, PartKind.Base, PartKind.Fill, PartKind.Geogrid
        };

        public static string KindDisplay(PartKind k)
        {
            switch (k)
            {
                case PartKind.Facing: return "Облицовка";
                case PartKind.Cap: return "Омоноличивание по верхнему блоку";
                case PartKind.Foundation: return "Фундамент";
                case PartKind.Base: return "Основание";
                case PartKind.Fill: return "Слой засыпки";
                default: return "Георешётка";
            }
        }

        /// <summary>Узел обязателен: без облицовки логике стены не от чего считать ряды.</summary>
        public static bool Required(PartKind k) { return k == PartKind.Facing; }

        /// <summary>Где у детали начало координат — то, от чего пользователь рисует.</summary>
        public static string OriginText(PartKind k)
        {
            switch (k)
            {
                case PartKind.Facing: return "Начало — нижний лицевой угол ряда. Деталь повторяется рядами снизу вверх.";
                case PartKind.Cap: return "Начало — лицевой верхний угол верхнего ряда облицовки. Ставится один раз.";
                case PartKind.Foundation: return "Начало — нижний лицевой угол нижнего ряда облицовки.";
                case PartKind.Base: return "Начало — середина нижнего ряда на отметке подошвы фундамента.";
                case PartKind.Fill: return "Начало — нижний угол слоя у тыла облицовки. Деталь повторяется по слоям.";
                default: return "Начало — точка крепления к облицовке на уровне слоя. Деталь повторяется по слоям и маркам.";
            }
        }

        /// <summary>Размеры, которые деталь этого узла сообщает логике стены.</summary>
        public static List<DimSpec> Dims(PartKind k)
        {
            var l = new List<DimSpec>();
            switch (k)
            {
                case PartKind.Facing:
                    l.Add(new DimSpec { Name = "Height", Display = "Высота ряда, м", Default = "0.2", Description = "Высота одного блока: шаг рядов = высота + зазор" });
                    l.Add(new DimSpec { Name = "Width", Display = "Ширина ряда, м", Default = "0.3", Description = "Толщина облицовки от лица до тыла" });
                    l.Add(new DimSpec { Name = "Setback", Display = "Сдвиг ряда назад, м", Default = "0", Description = "На сколько каждый следующий ряд отступает от лица: задаёт наклон стены" });
                    l.Add(new DimSpec { Name = "Back", Display = "Засыпка от лица ряда, м", Default = "BW", Description = "Где начинается засыпка и крепятся георешётки, от лица ряда" });
                    break;
                case PartKind.Foundation:
                    l.Add(new DimSpec { Name = "Depth", Display = "Подошва ниже облицовки, м", Default = "0.3", Description = "От низа нижнего ряда до подошвы фундамента: отсюда начинается основание" });
                    l.Add(new DimSpec { Name = "FillDepth", Display = "Низ засыпки ниже облицовки, м", Default = "0", Description = "На сколько засыпка начинается ниже низа нижнего ряда (подготовка)" });
                    break;
                case PartKind.Cap:
                    l.Add(new DimSpec { Name = "MinHeight", Display = "Наименьшая толщина, м", Default = "0", Description = "Ряды облицовки не доходят до верха стены ближе этого: место под омоноличивание" });
                    break;
            }

            return l;
        }

        /// <summary>Переменные, доступные в выражениях детали этого узла (кроме параметров).</summary>
        public static List<SlotVar> Variables(PartKind k)
        {
            var l = new List<SlotVar>();
            switch (k)
            {
                case PartKind.Facing:
                    l.Add(new SlotVar("r", "номер ряда, с 0"));
                    l.Add(new SlotVar("isBottom", "нижний ряд"));
                    l.Add(new SlotVar("isTop", "верхний ряд"));
                    break;
                case PartKind.Cap:
                    l.Add(new SlotVar("CH", "высота от верха верхнего ряда до верха стены"));
                    l.Add(new SlotVar("BX", "тыльная граница засыпки от начала детали"));
                    break;
                case PartKind.Foundation:
                    l.Add(new SlotVar("FD", "подошва фундамента ниже облицовки"));
                    l.Add(new SlotVar("FS", "низ засыпки ниже облицовки"));
                    break;
                case PartKind.Base:
                    l.Add(new SlotVar("BX", "тыльная граница засыпки от начала детали"));
                    l.Add(new SlotVar("FD", "подошва фундамента ниже облицовки"));
                    break;
                case PartKind.Fill:
                    l.Add(new SlotVar("i", "номер слоя: 0 — до первой георешётки, Layers+1 — остаток сверху"));
                    l.Add(new SlotVar("LH", "высота слоя"));
                    l.Add(new SlotVar("fo", "сдвиг лица на высоту слоя (LH·TA)"));
                    l.Add(new SlotVar("BX", "тыльная граница засыпки от начала слоя"));
                    l.Add(new SlotVar("isBottom", "нижний слой"));
                    l.Add(new SlotVar("isTop", "верхний слой (остаток)"));
                    break;
                case PartKind.Geogrid:
                    l.Add(new SlotVar("i", "номер слоя армирования, с 1"));
                    l.Add(new SlotVar("LH", "шаг георешёток (высота слоя)"));
                    l.Add(new SlotVar("BX", "тыльная граница засыпки от точки крепления"));
                    l.Add(new SlotVar("isTop", "верхняя георешётка"));
                    l.Add(new SlotVar(GradePlaceholder, "в кодах: название марки"));
                    break;
            }

            l.Add(new SlotVar("WallH", "высота стены"));
            l.Add(new SlotVar("BH", "высота ряда облицовки"));
            l.Add(new SlotVar("BW", "ширина ряда облицовки"));
            l.Add(new SlotVar("BS", "шаг рядов"));
            l.Add(new SlotVar("TA", "наклон лица: сдвиг на 1 м высоты"));
            l.Add(new SlotVar("Rows", "число рядов"));
            l.Add(new SlotVar("Layers", "число слоёв армирования"));
            l.Add(new SlotVar("LayerStep", "шаг георешёток"));
            l.Add(new SlotVar("GridLength", "длина георешёток"));
            return l;
        }

        /// <summary>Имена, которые занимает логика стены: параметр детали с таким именем испортил бы расчёт.</summary>
        public static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.Ordinal)
        {
            "WallH", "BH", "BW", "BO", "BS", "TA", "CapMin", "Rows", "O0", "BB", "FD", "FS", "SoilO", "SoilE",
            "BlocksTop", "CH", "BackX", "LL", "perLayer", "blocksAbove", "MaxLayers", "CapLayers", "Total", "Layers",
            "eTopG", "eL", "oL", "eG", "oG", "LH", "fo", "BX", "isBottom", "isTop", "r", "i"
        };

        /// <summary>Имя параметра-счётчика слоёв марки: из названия марки, если оно годится в идентификатор.</summary>
        public static string GradeParam(WallDesign d, int index)
        {
            var sb = new StringBuilder();
            foreach (char c in d.Grades[index].Name ?? "")
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_') sb.Append(c);

            string baseName = sb.Length == 0 || char.IsDigit(sb[0]) ? "Grid" + (index + 1) : sb.ToString();
            string name = baseName + "Count";
            for (int k = 0; k < index; k++)
                if (GradeParam(d, k) == name) return "Grid" + (index + 1) + "Count";
            return name;
        }

        // ------------------------------------------------------------------
        //  СБОРКА
        // ------------------------------------------------------------------

        /// <summary>
        /// Модель сечения из конструкции. Бросает <see cref="InvalidOperationException"/> с понятным текстом,
        /// если конструкцию собрать нельзя (нет облицовки, параметр детали занимает имя логики или объявлен
        /// у двух деталей разного вида).
        /// </summary>
        public static SectionModel Build(WallDesign d)
        {
            WallPart facing = d.Get(PartKind.Facing);
            if (facing == null) throw new InvalidOperationException("Не выбрана облицовка: от неё логика стены считает ряды и наклон.");

            WallPart cap = d.Get(PartKind.Cap), found = d.Get(PartKind.Foundation), basePart = d.Get(PartKind.Base);
            WallPart fill = d.Get(PartKind.Fill), grid = d.Get(PartKind.Geogrid);

            var m = new SectionModel
            {
                Name = d.Name,
                Display = d.Display,
                Description = d.Description ?? "",
                Category = string.IsNullOrWhiteSpace(d.Category) ? "MSE" : d.Category
            };

            // ---------- параметры и цели логики ----------
            m.Params.Add(Side());
            m.Params.Add(D("WallHeight", 3.0, "Высота стены без профиля, м", 0.1, null, "Общее",
                           "Используется, пока верхний профиль не задан (шаблон конструкции)"));
            m.Params.Add(D("BlockDeltaH", 0.0, "Вертикальный зазор между рядами, м", 0.0, 0.05, "Облицовка"));
            m.Params.Add(LayerStep());
            m.Params.Add(BaseLayerStep());
            m.Params.Add(GridLength());
            if (grid != null)
                for (int k = 0; k < d.Grades.Count; k++)
                    m.Params.Add(I(GradeParam(d, k), d.Grades[k].Count, "Кол-во слоёв " + d.Grades[k].Name, 0, 60, "Армирование",
                                   "Слои идут снизу вверх по маркам; больше, чем помещается, — значит до верха стены"));
            m.Targets.Add(TopProfile());
            m.Targets.Add(BackBoundary());

            foreach (PartKind k in Kinds)
            {
                WallPart p = d.Get(k);
                if (p != null) Merge(m, p);
            }

            foreach (ParamDef p in m.Params)
            {
                object v;
                if (!d.Values.TryGetValue(p.Name, out v)) continue;
                if (p.Kind == ParamKind.String) p.Default = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
                else if (v is double) p.Default = p.Kind == ParamKind.Bool ? (object)((double)v != 0.0) : v;
            }

            // ---------- общие величины ----------
            List<Step> s = m.Steps;
            s.Add(Let("WallH", "has.TopProfile ? TopProfile : WallHeight", "высота стены от точки присоединения"));
            s.Add(Let("BH", Paren(facing.Dim("Height", "0.2")), "высота ряда облицовки"));
            s.Add(Let("BW", Paren(facing.Dim("Width", "0.3")), "ширина ряда облицовки"));
            s.Add(Let("BO", Paren(facing.Dim("Setback", "0")), "сдвиг каждого следующего ряда"));
            s.Add(Let("BS", "BH + BlockDeltaH", "шаг рядов"));
            s.Add(Let("TA", "BO / BS", "наклон лица: сдвиг на 1 м высоты"));
            s.Add(Let("CapMin", cap == null ? "0" : Paren(cap.Dim("MinHeight", "0")), "место под омоноличивание"));
            s.Add(Let("Rows", "max(1, floor((WallH - CapMin) / BS + 0.000001))", "число рядов облицовки"));
            s.Add(Let("O0", "-(WallH * BO / BS)", "лицо нижнего ряда: верх стены встаёт над осью"));
            s.Add(Let("BB", Paren(facing.Dim("Back", "BW")), "засыпка от лица ряда"));
            s.Add(Let("FD", found == null ? "0" : Paren(found.Dim("Depth", "0")), "подошва фундамента ниже облицовки"));
            s.Add(Let("FS", found == null ? "0" : Paren(found.Dim("FillDepth", "0")), "низ засыпки ниже облицовки"));
            s.Add(Let("SoilO", "O0 + BB", "точка вставки засыпки"));
            s.Add(Let("SoilE", "-FS"));
            s.Add(Let("BlocksTop", "(Rows - 1) * BS + BH", "верх верхнего ряда"));
            s.Add(Let("CH", "max(0, WallH - BlocksTop)", "от верха рядов до верха стены"));
            s.Add(Let("BackX", "has.BackBoundary ? BackBoundary : SoilO + GridLength + 1", "тыльная граница засыпки"));

            // Слои армирования (wallCreate): не выше рядов облицовки.
            s.Add(Let("LL", "BaseLayerStep + FS", "высота нижнего слоя до первой георешётки"));
            s.Add(Let("perLayer", "max(1, round(LayerStep / BH))", "рядов в одном слое армирования"));
            s.Add(Let("blocksAbove", "Rows - trunc(LL / BH + 0.000001)", "рядов выше первой георешётки"));
            s.Add(Let("MaxLayers", "max(0, trunc(blocksAbove / perLayer))", "наибольшее число слоёв под облицовкой"));
            s.Add(Let("CapLayers", "max(0, (perLayer > 1 && blocksAbove - MaxLayers * perLayer == 0) ? MaxLayers - 1 : MaxLayers)",
                      "до скольки обрезается число слоёв, если задано больше"));

            string total = grid == null || d.Grades.Count == 0 ? "0"
                         : string.Join(" + ", Enumerable.Range(0, d.Grades.Count).Select(k => GradeParam(d, k)));
            s.Add(Let("Total", total, "слоёв армирования по счётчикам марок"));
            s.Add(Let("Layers", "Total > MaxLayers ? CapLayers : Total", "слоёв не больше, чем помещается под облицовкой"));

            // ---------- узлы ----------
            if (basePart != null)
                s.Add(Part(basePart, "O0 + BW / 2", "-FD", Let("BX", "BackX - (O0 + BW / 2)")));

            if (found != null)
                s.Add(Part(found, "O0", "0"));

            RepeatStep rows = Rep("r", "Rows", "0", "ряды облицовки снизу вверх");
            rows.Body.Add(Let("isBottom", "r == 0"));
            rows.Body.Add(Let("isTop", "r == Rows - 1"));
            rows.Body.Add(Part(facing, "O0 + r * BO", "r * BS"));
            s.Add(rows);

            if (cap != null)
                s.Add(Part(cap, "O0 + (Rows - 1) * BO", "BlocksTop", Let("BX", "BackX - (O0 + (Rows - 1) * BO)")));

            if (fill != null)
            {
                s.Add(Let("eTopG", "SoilE + LL + Layers * LayerStep", "низ остатка над последней георешёткой"));
                RepeatStep layers = Rep("i", "Layers + 2", "0", "слои засыпки: нижний, между георешётками, остаток сверху");
                layers.Body.Add(Let("eL", "i == 0 ? SoilE : SoilE + LL + (i - 1) * LayerStep"));
                layers.Body.Add(Let("LH", "i == 0 ? LL : (i <= Layers ? LayerStep : WallH - eTopG)"));
                IfStep any = If("LH > 0.001", "слой ненулевой высоты");
                any.Then.Add(Let("oL", "SoilO + (eL - SoilE) * TA"));
                any.Then.Add(Let("fo", "LH * TA"));
                any.Then.Add(Let("BX", "BackX - oL"));
                any.Then.Add(Let("isBottom", "i == 0"));
                any.Then.Add(Let("isTop", "i == Layers + 1"));
                any.Then.Add(Part(fill, "oL", "eL"));
                layers.Body.Add(any);
                s.Add(layers);
            }

            if (grid != null)
            {
                string prior = "0";
                for (int k = 0; k < d.Grades.Count; k++)
                {
                    string count = GradeParam(d, k);
                    RepeatStep rep = Rep("i", "max(0, min(" + count + ", Layers - (" + prior + ")))", "1 + (" + prior + ")",
                                         "георешётки " + d.Grades[k].Name);
                    rep.Body.Add(Let("eG", "SoilE + LL + (i - 1) * LayerStep"));
                    rep.Body.Add(Let("oG", "SoilO + (eG - SoilE) * TA"));
                    rep.Body.Add(Let("BX", "BackX - oG"));
                    rep.Body.Add(Let("LH", "LayerStep"));
                    rep.Body.Add(Let("isTop", "i == Layers"));
                    GroupStep g = Part(grid, "oG", "eG");
                    ReplaceCodes(g.Body, GradePlaceholder, d.Grades[k].Name ?? "");
                    g.Name = grid.Display + " " + d.Grades[k].Name;
                    rep.Body.Add(g);
                    s.Add(rep);
                    prior += " + " + count;
                }
            }

            // ---------- вдоль коридора ----------
            if (fill != null || grid != null)
                m.Rules.Add(new LevelCrossingsRule
                {
                    Target = "TopProfile", BaseHeight = "BaseLayerStep", StepHeight = "LayerStep", Count = "60",
                    Description = "скачок засыпки"
                });

            foreach (PartKind k in Kinds)
            {
                WallPart p = d.Get(k);
                if (p == null) continue;
                foreach (AlongRule r in p.Body.Rules) m.Rules.Add(ModelJson.CloneRule(r));
            }

            return m;
        }

        private static string Paren(string expr) { return "(" + expr + ")"; }

        /// <summary>Деталь — группа со своим началом; служебные переменные узла идут первыми в её теле.</summary>
        private static GroupStep Part(WallPart p, string originO, string originE, params Step[] prelude)
        {
            var g = new GroupStep
            {
                Name = KindDisplay(p.Kind) + ": " + p.Display,
                Comment = p.Description,
                OriginO = originO,
                OriginE = originE
            };
            g.Body.AddRange(prelude);
            g.Body.AddRange(p.BuildSteps());
            return g;
        }

        private static void Merge(SectionModel m, WallPart part)
        {
            foreach (ParamDef p in part.Body.Params)
            {
                if (Reserved.Contains(p.Name))
                    throw new InvalidOperationException("Параметр «" + p.Name + "» детали «" + part.Display +
                                                        "» занимает имя из логики стены. Переименуйте параметр.");

                ParamDef existing = m.FindParam(p.Name);
                if (existing == null) { m.Params.Add(ModelJson.CloneParam(p)); continue; }
                if (existing.Kind != p.Kind)
                    throw new InvalidOperationException("Параметр «" + p.Name + "» уже есть как " + existing.Kind +
                                                        ", а деталь «" + part.Display + "» объявляет его как " + p.Kind + ".");
            }

            foreach (TargetDef t in part.Body.Targets)
            {
                TargetDef existing = m.FindTarget(t.Name);
                if (existing == null) { m.Targets.Add(ModelJson.CloneTarget(t)); continue; }
                if (existing.Kind != t.Kind)
                    throw new InvalidOperationException("Цель «" + t.Name + "» уже есть как " + existing.Kind +
                                                        ", а деталь «" + part.Display + "» объявляет её как " + t.Kind + ".");
            }
        }

        /// <summary>Подставить строку в коды всех шагов (марка георешётки вместо {grade}).</summary>
        public static void ReplaceCodes(List<Step> steps, string from, string to)
        {
            foreach (Step st in steps)
            {
                var pt = st as PointStep; if (pt != null) Replace(pt.Codes, from, to);
                var lk = st as LinkStep; if (lk != null) Replace(lk.Codes, from, to);
                var pa = st as PathStep;
                if (pa != null)
                {
                    Replace(pa.LinkCodes, from, to);
                    Replace(pa.ShapeCodes, from, to);
                    foreach (EdgeCodes e in pa.Edges) Replace(e.Codes, from, to);
                }

                var rep = st as RepeatStep; if (rep != null) ReplaceCodes(rep.Body, from, to);
                var iff = st as IfStep; if (iff != null) { ReplaceCodes(iff.Then, from, to); ReplaceCodes(iff.Else, from, to); }
                var grp = st as GroupStep; if (grp != null) ReplaceCodes(grp.Body, from, to);
                var ly = st as LayersStep; if (ly != null) ReplaceCodes(ly.Body, from, to);
            }
        }

        private static void Replace(List<string> codes, string from, string to)
        {
            for (int k = 0; k < codes.Count; k++) codes[k] = codes[k].Replace(from, to);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Engine;
using MseSa.Model;
using MseSa.Templates.Wall;
using MseSa.Validation;

namespace MseSa.CoreTests
{
    /// <summary>
    /// Конструктор стены: деталь в своей системе координат (начало группы в движке) и вшитая логика
    /// стены — число рядов, слоёв и георешёток по марках, омоноличивание до верха, зеркальность.
    /// </summary>
    internal static class WallTests
    {
        private static GeometryCollector Run(SectionModel m, double flip = 1.0, IDictionary<string, object> pv = null,
                                             IDictionary<string, double> tv = null)
        {
            var sink = new GeometryCollector();
            var opt = new RunOptions { Flip = flip };
            SectionEngine.Run(m, SectionEngine.CreateScope(m, pv, tv, null, opt), sink, opt);
            return sink;
        }

        private static int ShapesWith(GeometryCollector g, string code) { return g.Shapes.Count(s => s.Codes.Contains(code)); }
        private static int LinksWith(GeometryCollector g, string code) { return g.Links.Count(l => l.Codes.Contains(code)); }

        public static void Run(Action<bool, string> check, Action<double, double, string> near)
        {
            // ---------------- начало координат группы ----------------
            var m = new SectionModel { Name = "Origin" };
            var outer = new GroupStep { Name = "деталь", OriginO = "1", OriginE = "2" };
            outer.Body.Add(new PointStep { Name = "A", Offset = "0.5", Elevation = "0.5" });
            outer.Body.Add(new LetStep { Name = "ao", Value = "A.o" });
            var inner = new GroupStep { Name = "вложенная", OriginO = "A.o", OriginE = "0" };
            inner.Body.Add(new PointStep { Name = "B", Offset = "ao", Elevation = "1" });
            outer.Body.Add(inner);
            m.Steps.Add(outer);
            m.Steps.Add(new PointStep { Name = "C", Offset = "0", Elevation = "0" });

            check(!ModelValidator.HasErrors(ModelValidator.Validate(m)), "группа с началом проходит проверку");
            GeometryCollector g = Run(m);
            near(g.Points[0].Offset, 1.5, "точка детали: начало + своё смещение");
            near(g.Points[0].Elevation, 2.5, "точка детали: начало + своя отметка");
            near(g.Points[1].Offset, 2.0, "вложенная деталь: начала складываются, A.o внутри — локальное");
            near(g.Points[1].Elevation, 3.0, "вложенная деталь: отметки складываются");
            near(g.Points[2].Offset, 0.0, "после детали начало возвращается");
            g = Run(m, -1.0);
            near(g.Points[0].Offset, -1.5, "слева деталь зеркалится вместе с началом");
            check(ModelJson.ToJson(ModelJson.FromJson(ModelJson.ToJson(m))).Contains("\"originO\""), "начало группы переживает JSON");

            // ---------------- библиотека ----------------
            List<WallPart> all = WallLibrary.All();
            check(all.Select(p => p.Id).Distinct().Count() == all.Count, "идентификаторы деталей уникальны");
            foreach (PartKind k in WallAssembler.Kinds)
                check(WallLibrary.OfKind(k).Count >= 2, "у узла «" + WallAssembler.KindDisplay(k) + "» не меньше двух встроенных деталей");
            foreach (WallPart p in all)
                check(WallPartJson.ToJson(WallPartJson.FromJson(WallPartJson.ToJson(p))) == WallPartJson.ToJson(p), "JSON детали «" + p.Display + "»");

            // ---------------- TW1 ----------------
            WallDesign tw1 = WallLibrary.Tw1Design();
            SectionModel wall = WallAssembler.Build(tw1);
            List<Issue> issues = ModelValidator.Validate(wall);
            check(!ModelValidator.HasErrors(issues), "стена TW1 из конструктора проходит проверку: " +
                  string.Join("; ", issues.Where(i => i.Severity == Severity.Error)));
            check(wall.Params.Select(p => p.Name).Distinct().Count() == wall.Params.Count, "параметры деталей слиты по имени");
            check(wall.Rules.Count == 2, "правила: уровни слоёв и выпуски дренажа");
            check(WallDesignJson.ToJson(WallDesignJson.FromJson(WallDesignJson.ToJson(tw1))) == WallDesignJson.ToJson(tw1), "конструкция переживает JSON");
            check(WallDesignJson.IsDesign(WallDesignJson.ToJson(tw1)) && !WallDesignJson.IsDesign(ModelJson.ToJson(wall)), "конструкция отличается от модели по файлу");

            // Высота 2.0, ряд 0.15: 13 рядов; LL = 0.15 + 0.02, по 3 ряда на слой, рядов выше первой
            // георешётки 12 → 4 слоя, но без остатка рядов — 3 (CapLayers), счётчик 60 обрезается до 3.
            g = Run(wall);
            check(ShapesWith(g, "TW1") == 13, "13 рядов блоков TW1, а не " + ShapesWith(g, "TW1"));
            check(LinksWith(g, "RE560") == 3, "3 слоя RE560, а не " + LinksWith(g, "RE560"));
            check(ShapesWith(g, "Бетон фундамента") == 1 && ShapesWith(g, "Щебень основания") == 1, "фундамент и подушка на месте");
            check(ShapesWith(g, "Дренажная труба") == 1, "одна дренажная труба (первый дренажный слой)");
            check(ShapesWith(g, "Выравнивающий слой под МШБ") == 1, "выравнивающий слой над рядами");

            double top = g.Points.Max(p => p.Elevation);
            near(top, 2.0, "верх стены — на высоте стены");
            double faceTop = g.Points.Where(p => p.Codes.Contains("Верх выравнивающего слоя")).Select(p => p.Offset).Single();
            check(Math.Abs(faceTop) < 0.02, "верх лица стены у оси: " + faceTop);

            CollectedLink grid1 = g.Links.First(l => l.Codes.Contains("RE560"));
            near(grid1.From.Elevation, -0.02 + 0.17, "первая георешётка — на LL над низом засыпки");
            near(grid1.To.Offset - grid1.From.Offset, 3.0, "длина георешётки — GridLength");

            GeometryCollector left = Run(wall, -1.0);
            near(left.Points.Min(p => p.Offset), -g.Points.Max(p => p.Offset), "левая сторона зеркальна правой");

            // ---------------- блоки с омоноличиванием ----------------
            WallDesign simple = WallLibrary.SimpleDesign();
            SectionModel sw = WallAssembler.Build(simple);
            issues = ModelValidator.Validate(sw);
            check(!ModelValidator.HasErrors(issues), "стена из блоков проходит проверку: " + string.Join("; ", issues.Where(i => i.Severity == Severity.Error)));
            g = Run(sw);
            // Высота 3.0, наименьшая толщина омоноличивания 0.1, блок 0.2: floor(2.9 / 0.2) = 14 рядов.
            check(ShapesWith(g, "Облицовочный блок") == 14, "14 рядов блоков, а не " + ShapesWith(g, "Облицовочный блок"));
            check(ShapesWith(g, "Омоноличивание") == 1, "одно омоноличивание");
            near(g.Points.Where(p => p.Codes.Contains("Верх стены")).Select(p => p.Elevation).Single(), 3.0, "омоноличивание доходит до верха стены");
            double capBottom = g.Points.Where(p => p.Codes.Contains("Верх стены")).Select(p => p.Elevation).Single() - 0.2 - 0.05;
            near(g.Shapes.First(s => s.Codes.Contains("Омоноличивание")).Vertices().Min(v => v.Elevation), capBottom,
                 "омоноличивание заходит на верхний блок на CapWrap");

            // Профиль задан: высота по цели.
            g = Run(sw, 1.0, null, new Dictionary<string, double> { { "TopProfile", 1.5 } });
            near(g.Points.Max(p => p.Elevation), 1.5, "высота стены по верхнему профилю");

            // ---------------- марки георешёток ----------------
            simple.Grades.Clear();
            simple.Grades.Add(new GradeDef { Name = "RE580", Count = 2 });
            simple.Grades.Add(new GradeDef { Name = "RE520", Count = 60 });
            sw = WallAssembler.Build(simple);
            g = Run(sw);
            check(LinksWith(g, "RE580") == 2, "первая марка — два нижних слоя");
            check(LinksWith(g, "RE520") > 0, "вторая марка — до верха");
            double maxLow = g.Links.Where(l => l.Codes.Contains("RE580")).Max(l => l.From.Elevation);
            double minHigh = g.Links.Where(l => l.Codes.Contains("RE520")).Min(l => l.From.Elevation);
            check(maxLow < minHigh, "марки идут снизу вверх");
            check(sw.FindParam("RE580Count") != null && sw.FindParam("RE520Count") != null, "счётчики марок — параметры подсборки");
            check(!g.Points.Any(p => p.Codes.Any(c => c.Contains(WallAssembler.GradePlaceholder))), "{grade} заменён названием марки");

            // ---------------- значения и ошибки ----------------
            simple.Values["WallHeight"] = 1.2;
            near(Run(WallAssembler.Build(simple)).Points.Max(p => p.Elevation), 1.2, "значение по умолчанию из конструкции");

            WallPart bad = WallLibrary.Find("wall.facing.rect").Clone();
            bad.Body.Params.Add(new ParamDef { Name = "BW", Kind = ParamKind.Double, Default = 1.0 });
            simple.Set(PartKind.Facing, bad);
            try { WallAssembler.Build(simple); check(false, "параметр с именем из логики должен отвергаться"); }
            catch (InvalidOperationException ex) { check(ex.Message.Contains("BW"), "ошибка называет занятое имя"); }

            simple.Set(PartKind.Facing, null);
            try { WallAssembler.Build(simple); check(false, "конструкция без облицовки должна отвергаться"); }
            catch (InvalidOperationException) { check(true, "без облицовки — понятная ошибка"); }

            // Встроенные детали в сохранённой конструкции обновляются из библиотеки, свои — нет.
            WallDesign stale = WallDesignJson.FromJson(WallDesignJson.ToJson(WallLibrary.SimpleDesign()));
            stale.Get(PartKind.Base).Points.RemoveAt(0);
            WallPart mine = WallLibrary.Find("wall.fill.simple").Clone();
            mine.BuiltIn = false; mine.Id = "user.test"; mine.Points.RemoveAt(0);
            stale.Set(PartKind.Fill, mine);
            check(WallLibrary.RefreshBuiltIns(stale) == 1, "обновлена одна встроенная деталь");
            check(stale.Get(PartKind.Base).Points.Count == WallLibrary.Find("wall.base.rect").Points.Count, "встроенная деталь — нынешняя из библиотеки");
            check(stale.Get(PartKind.Fill).Points.Count == 3, "своя деталь осталась как сохранена");

            // Минимальная конструкция: только облицовка.
            var bare = new WallDesign();
            bare.Set(PartKind.Facing, WallLibrary.Find("wall.facing.rect"));
            SectionModel bm = WallAssembler.Build(bare);
            check(!ModelValidator.HasErrors(ModelValidator.Validate(bm)) && bm.Rules.Count == 0, "одна облицовка: без ошибок и без правил");
            check(ShapesWith(Run(bm), "Облицовочный блок") == 15, "одна облицовка: 15 рядов по 0.2 на 3 м");
        }
    }
}

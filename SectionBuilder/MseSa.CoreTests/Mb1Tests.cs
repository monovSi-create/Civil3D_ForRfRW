using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Along;
using MseSa.Engine;
using MseSa.Expr;
using MseSa.Model;
using MseSa.Templates;
using MseSa.Validation;

namespace MseSa.CoreTests
{
    /// <summary>МБ1 из элементов против чисел, посчитанных по формулам MB1_Typical.vb.</summary>
    internal static class Mb1Tests
    {
        public static void Run(Action<bool, string> check, Action<double, double, string> near)
        {
            SectionModel m = Mb1Example.Build();
            List<Issue> issues = ModelValidator.Validate(m);
            foreach (Issue i in issues) Console.WriteLine("    " + i);
            check(!ModelValidator.HasErrors(issues), "МБ1: модель без ошибок");

            // ---------- без целей: высота по числу слоёв (режим шаблона) ----------
            GeometryCollector g = Build(m, null, null, null);
            // H = 0.25 + 6·0.5 + 0.1 = 3.35; рядов 6
            near(Shapes(g, "Облицовочный блок МБ1"), 6, "МБ1: 6 рядов блоков");
            near(g.Points.Max(p => p.Elevation), 3.35, "МБ1: верх засыпки");

            List<CollectedLink> grids = g.Links.Where(l => l.Codes.Contains("Георешетка RE520")).ToList();
            near(grids.Count, 6, "МБ1: 6 георешёток");
            for (int k = 0; k < grids.Count; k++)
            {
                near(grids[k].From.Elevation, 0.2 + 0.5 * k, "МБ1: отметка георешётки " + (k + 1));
                near(grids[k].From.Offset, 0.35, "МБ1: начало георешётки");
                near(grids[k].To.Offset, 3.35, "МБ1: конец георешётки");
                check(grids[k].Codes.Contains("level_" + (k + 1)), "МБ1: ярус георешётки " + (k + 1));
            }

            // нижний слой + 6 полных + остаток 0.15 + засыпка у фундамента
            near(Shapes(g, "Дренирующий грунт"), 9, "МБ1: фигуры засыпки");
            near(Shapes(g, "Щебень дренажной призмы"), 6, "МБ1: дренаж со второго слоя");
            near(Shapes(g, "Дренажная труба"), 1, "МБ1: одна труба");
            near(Shapes(g, "Выравнивающая лента"), 1, "МБ1: выравнивающая лента");
            check(!g.Shapes.Any(s => s.Codes.Contains("level_8")), "МБ1: верхние слои — один ярус 7, как в VB");
            near(g.Shapes.Count(s => s.Codes[0] == "Дренирующий грунт" && s.Codes.Contains("level_7")), 2, "МБ1: два слоя яруса 7");

            CollectedLink top = g.Links.Single(l => l.Codes.Contains("Верх дренирующего грунта"));
            near(top.From.Elevation, 3.35, "МБ1: верхняя связь");
            near(top.To.Offset, 0.35 + 4.0, "МБ1: ширина засыпки = длина + 1");
            check(g.Points.Any(p => p.Codes.Contains("Засыпка по тыльной стороне")), "МБ1: код тыльной точки");

            CollectedPoint axis = g.Points.Single(p => p.Codes.Contains("Ось дренажной трубы"));
            near(axis.Offset, 0.35 + 0.13, "МБ1: ось трубы по горизонтали");
            near(axis.Elevation, 0.7 + 2.5 * 0.05 + 0.08, "МБ1: ось трубы по высоте в начале области");

            // ---------- проектный профиль и тыльный ----------
            var targets = new Dictionary<string, double> { { "DesignProf", 2.2 }, { "BackProf", 2.6 } };
            g = Build(m, targets, null, null);
            near(Shapes(g, "Облицовочный блок МБ1"), 4, "профиль 2.2: 4 ряда");
            near(g.Links.Count(l => l.Codes.Contains("Георешетка RE520")), 4, "профиль 2.2: георешёток не выше облицовки");
            top = g.Links.Single(l => l.Codes.Contains("Верх дренирующего грунта"));
            near(top.From.Elevation, 2.2, "профиль 2.2: верх с лица");
            near(top.To.Elevation, 2.6, "профиль 2.2: верх с тыла по BackProf");

            // цели «граница» и «лицевой профиль»
            targets = new Dictionary<string, double> { { "BackBoundary", 5.5 }, { "FrontProf", 1.5 } };
            g = Build(m, targets, null, null);
            near(g.Points.Max(p => p.Offset), 5.5, "граница засыпки по цели");
            near(g.Shapes.Where(s => s.Codes[0] == "Дренирующий грунт").SelectMany(s => s.Vertices()).Max(p => p.Elevation), 1.5, "засыпка по лицевому профилю");
            check(!g.Links.Any(l => l.Codes.Contains("Верх дренирующего грунта")), "слоёв выше решёток нет — нет и кода верха (как в VB)");
            near(g.Links.Count(l => l.Codes.Contains("Георешетка RE520")), 6, "георешётки по профилю лицевой стороны не режутся");

            // ---------- сторона ----------
            g = Build(m, null, new Dictionary<string, object> { { "Side", 1.0 } }, null);
            near(g.Points.Min(p => p.Offset), -(0.35 + 4.0), "слева — зеркально");

            // ---------- зоны и марки ----------
            var p2 = new Dictionary<string, object> { { "Zones", true }, { "Zone1Length", 4.0 }, { "Zone2Length", 2.0 }, { "Zone1Rows", 2.0 }, { "RE580", 2.0 }, { "RE520", 4.0 } };
            g = Build(m, null, p2, null);
            near(g.Links.Count(l => l.Codes.Contains("Георешетка RE580")), 2, "марка нижних рядов");
            near(g.Links.First(l => l.Codes.Contains("Георешетка RE580")).To.Offset, 4.35, "длина зоны 1");
            near(g.Links.First(l => l.Codes.Contains("Георешетка RE520")).To.Offset, 2.35, "длина зоны 2");

            // ---------- двойное армирование: 2 ряда блоков снизу ----------
            var dual = new Dictionary<string, object> { { "DualReinf", true }, { "DualLow", 2.0 }, { "RE520", 8.0 } };
            g = Build(m, null, dual, null);
            var levels = g.Links.Where(l => l.Codes.Contains("Георешетка RE520")).Select(l => Math.Round(l.From.Elevation, 3)).ToList();
            // H = 0.25 + 8·0.5 + 0.1 − 0.5·2 = 3.35 → 6 рядов; слоёв min по VB: rows + low = 8
            near(levels.Count, 8, "двойное армирование: число георешёток");
            double[] expected = { 0.2, 0.45, 0.7, 0.95, 1.45, 1.95, 2.45, 2.95 };   // половинный шаг при i < 2·low — три раза, как в VB
            for (int k = 0; k < expected.Length && k < levels.Count; k++) near(levels[k], expected[k], "двойное: уровень " + (k + 1));

            // ---------- скачки вдоль области ----------
            // профиль растёт 1.2 → 3.7 на 0..20; ряды меняются на границах полублоков (0.7025)
            var profile = new PolylineProfile(0, 1.2, 20, 3.7);
            var scope = SectionEngine.CreateScope(m, null, new Dictionary<string, double> { { "DesignProf", 1.2 } }, null, new RunOptions());
            var ctx = new AlongContext { RegionStart = 0, RegionEnd = 20, Scope = scope, TargetProfile = n => n == "DesignProf" ? profile : null };
            List<double> st = AlongRules.ComputeRule(m.Rules[0], ctx);
            // уровень 1.5: пикет 2.4 → ближайшая граница 3·0.7025 = 2.1075
            near(st[0], 2.1070, "скачок облицовки: пара до");
            near(st[1], 2.1080, "скачок облицовки: пара после");

            var withBlocks = SectionEngine.CreateScope(m, null, new Dictionary<string, double> { { "blocksTop", 1.0 } }, null, new RunOptions());
            ctx.Scope = withBlocks;
            near(AlongRules.ComputeRule(m.Rules[0], ctx).Count, 0, "с профилем блоков скачки по проектному не ставятся");

            // ---------- at(): число рядов — по середине полублока ----------
            var context = new Dictionary<string, object> { { "distFromStart", 2.11 }, { "station", 2.11 } };
            var sampled = SectionEngine.CreateScope(m, null, new Dictionary<string, double> { { "DesignProf", 1.46 } }, context, new RunOptions());
            sampled.Set(TargetSampler.Name, new TargetSampler((n, at) => profile.ElevationAt(at)));
            var sink = new GeometryCollector();
            SectionEngine.Run(m, sampled, sink, new RunOptions());
            // середина клетки 3.5·0.7025 = 2.459 → профиль 1.507 → 3 ряда, хотя в самом сечении 1.46
            near(Shapes(sink, "Облицовочный блок МБ1"), 3, "ряды по середине полублока");

            SectionModel back = ModelJson.FromJson(ModelJson.ToJson(m));
            check(ModelJson.ToJson(back) == ModelJson.ToJson(m), "МБ1 переживает JSON");
        }

        private static int Shapes(GeometryCollector g, string code)
        {
            return g.Shapes.Count(s => s.Codes.Count > 0 && s.Codes[0] == code);
        }

        private static GeometryCollector Build(SectionModel m, Dictionary<string, double> targets,
                                               Dictionary<string, object> values, Dictionary<string, object> context)
        {
            var sink = new GeometryCollector();
            var side = 0.0;
            object v;
            if (values != null && values.TryGetValue("Side", out v)) side = (double)v;
            var options = new RunOptions { Flip = side == 1.0 ? -1.0 : 1.0 };
            SectionEngine.Run(m, SectionEngine.CreateScope(m, values, targets, context, options), sink, options);
            return sink;
        }
    }
}

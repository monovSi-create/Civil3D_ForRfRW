using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MseSa.Engine;
using MseSa.Model;
using MseSa.Templates;
using MseSa.Validation;

namespace MseSa.CoreTests
{
    /// <summary>
    /// Проверка заготовок на числах из формул VB-кода: ожидаемые значения здесь посчитаны отдельно
    /// от движка, по тем же формулам, что в TW1_Typical.vb и SubBaseElement.vb.
    /// </summary>
    internal static class TemplateTests
    {
        private static double TanDeg(double deg) { return Math.Tan(deg * Math.PI / 180.0); }

        private static GeometryCollector Run(SectionModel m, IDictionary<string, object> pv = null,
            IDictionary<string, double> tv = null, IDictionary<string, object> ctx = null, double flip = 1.0)
        {
            var sink = new GeometryCollector();
            var opt = new RunOptions { Flip = flip };
            SectionEngine.Run(m, SectionEngine.CreateScope(m, pv, tv, ctx, opt), sink, opt);
            return sink;
        }

        private static List<CollectedLink> WithCode(GeometryCollector g, string code)
        {
            return g.Links.Where(l => l.Codes.Contains(code)).ToList();
        }

        private static List<CollectedShape> Shapes(GeometryCollector g, string code)
        {
            return g.Shapes.Where(s => s.Codes.Contains(code)).ToList();
        }

        private static IDictionary<string, object> Grids(int re560)
        {
            return new Dictionary<string, object> { { "RE560Count", (double)re560 } };
        }

        public static void Run(Action<bool, string> check, Action<double, double, string> near)
        {
            // ---------------- библиотека ----------------
            List<Template> all = TemplateLibrary.All();
            check(all.Select(t => t.Id).Distinct().Count() == all.Count, "идентификаторы заготовок уникальны");
            check(all.Select(t => t.Tab).Distinct().Count() == 5, "заготовки на всех вкладках, включая общую");
            check(TemplateLibrary.OfTab(TemplateTab.Base).Count == 3, "на вкладке «Основание» три заготовки");

            // Каждая заготовка переживает JSON и остаётся равной себе.
            foreach (Template t in all)
            {
                Template rt = TemplateJson.FromJson(TemplateJson.ToJson(t));
                check(TemplateJson.ToJson(rt) == TemplateJson.ToJson(t), "JSON заготовки «" + t.Display + "»");
            }

            // ---------------- склейка ----------------
            SectionModel wall = TemplateLibrary.Tw1Wall("MseTw1Wall", "АГС TW1");
            List<Issue> issues = ModelValidator.Validate(wall);
            check(!ModelValidator.HasErrors(issues), "стена TW1 проходит проверку: " + string.Join("; ", issues.Where(i => i.Severity == Severity.Error)));
            check(wall.Params.Select(p => p.Name).Distinct().Count() == wall.Params.Count, "общие параметры слиты по имени (дублей нет)");
            check(wall.FindParam("FaceAngle") != null && wall.FindParam("LayerStep") != null && wall.FindParam("Side") != null, "общие параметры на месте");
            check(wall.Rules.Count == 2, "правила вдоль коридора перенесены из засыпки");
            check(ModelJson.ToJson(ModelJson.FromJson(ModelJson.ToJson(wall))) == ModelJson.ToJson(wall), "стена TW1 переживает JSON");

            var lonely = ModelComposer.NewModel("Lone", "Lone");
            try { ModelComposer.Add(lonely, TemplateLibrary.Find("mse.base.foundation")); check(false, "заготовка без нужной переменной должна отвергаться"); }
            catch (InvalidOperationException ex) { check(ex.Message.Contains("WallH"), "ошибка называет недостающую переменную: " + ex.Message); }

            var clash = ModelComposer.NewModel("Clash", "Clash");
            clash.Params.Add(new ParamDef { Name = "FaceAngle", Kind = ParamKind.String, Default = "x" });
            try { ModelComposer.Add(clash, TemplateLibrary.Find("mse.frame")); check(false, "параметр другого вида должен отвергаться"); }
            catch (InvalidOperationException ex) { check(ex.Message.Contains("FaceAngle"), "конфликт параметра называет имя"); }

            // ---------------- облицовка TW1 ----------------
            // Высота по параметру 2.0, шаг рядов 0.15: floor(2 / 0.15) = 13 рядов.
            IDictionary<string, object> pv = Grids(4);
            GeometryCollector g = Run(wall, pv);
            check(Shapes(g, "TW1").Count == 13, "облицовка: 13 рядов блоков, получено " + Shapes(g, "TW1").Count);
            check(Shapes(g, "Выравнивающий слой под МШБ").Count == 1, "выравнивающий слой сверху");
            check(g.Shapes.First(s => s.Codes.Contains("TW1")).Links.Count == 12, "нижний блок — 12 связей");
            check(g.Shapes.Where(s => s.Codes.Contains("TW1")).Skip(1).All(s => s.Links.Count == 16), "остальные блоки — 16 связей");

            double o0 = -(2.0 * 0.010459 / 0.15);
            near(g.Points[0].Offset, o0 + 0.01, "первая точка нижнего блока: O0 + фаска");

            // Ряды сдвинуты на 0.010459 по смещению и на шаг по высоте (первая точка каждого блока).
            List<CollectedShape> blocks = Shapes(g, "TW1");
            near(blocks[1].Vertices()[0].Offset - blocks[2].Vertices()[0].Offset, -0.010459, "ряд сдвинут на 0.010459");
            near(blocks[2].Vertices()[0].Elevation - blocks[1].Vertices()[0].Elevation, 0.15, "ряд выше на высоту блока");

            // ---------------- георешётки ----------------
            double ta = TanDeg(4.0);
            double soilO = o0 + 0.214 - 0.01;
            List<CollectedLink> grids = WithCode(g, "Георешетка RE560");
            check(grids.Count == 4, "4 георешётки RE560, получено " + grids.Count);
            near(grids[0].From.Elevation, 0.15, "первая георешётка на BaseLayerStep");
            near(grids[0].From.Offset, soilO + 0.17 * ta, "первая георешётка: SoilO + LL·tg");
            near(grids[3].From.Elevation, 0.15 + 3 * 0.45, "четвёртая георешётка выше на 3 шага");
            near(grids[3].From.Offset - grids[0].From.Offset, 3 * 0.45 * ta, "лицо георешёток сдвигается на tg за слой");
            near(grids[0].To.Offset - grids[0].From.Offset, 3.0, "длина георешётки GridLength");
            check(grids[0].From.Codes.Contains("Георешетка RE560_лицевая") && grids[0].From.Codes.Contains("Коннектор"), "коды лицевой точки");

            // Типы идут партиями снизу вверх: RE580 ниже RE560.
            var mixed = new Dictionary<string, object> { { "RE580Count", 2.0 }, { "RE560Count", 2.0 } };
            g = Run(wall, mixed);
            check(WithCode(g, "Георешетка RE580").Max(l => l.From.Elevation) < WithCode(g, "Георешетка RE560").Min(l => l.From.Elevation),
                  "типы георешёток: 580 ниже 560");

            // ---------------- засыпка и дренаж ----------------
            g = Run(wall, pv);
            // Нижний слой + слой 1 без призмы + слои 2..4 с призмами + верхний слой (остаток 0.05) с призмой.
            check(Shapes(g, "Щебень дренажной призмы").Count == 4, "призм дренажа: 3 слоя + верхний, получено " + Shapes(g, "Щебень дренажной призмы").Count);
            check(Shapes(g, "Дренирующий грунт").Count == 6, "слоёв грунта: нижний, 1 без призмы, 3 с призмами, верхний = 6, получено " + Shapes(g, "Дренирующий грунт").Count);
            check(Shapes(g, "Дренажная труба").Count == 1 && Shapes(g, "Дренажная труба")[0].Links.Count == 12, "труба — один 12-угольник");
            check(WithCode(g, "Геомембрана").Count == 3, "геомембрана из трёх связей");
            check(g.Points.Any(p => p.Codes.Contains("Низ дренажной трубы")) && g.Points.Any(p => p.Codes.Contains("Ось дренажной трубы")), "коды трубы");

            // Верх стены: самая высокая точка засыпки — верх стены.
            near(g.Shapes.Where(s => s.Codes.Contains("Дренирующий грунт")).Max(s => s.Vertices().Max(v => v.Elevation)), 2.0, "верх засыпки — верх стены");

            // Труба идёт «пилой» вдоль оси: центр ниже в начале периода и выше к выпуску.
            double Pipe(double dist)
            {
                var ctx = new Dictionary<string, object> { { "distFromStart", dist } };
                GeometryCollector x = Run(wall, pv, null, ctx);
                return x.Points.First(p => p.Codes.Contains("Ось дренажной трубы")).Elevation;
            }

            double r = 0.16 / 2;
            // Первый дренажный слой — второй: его низ на BaseLayerStep + LayerStep = 0.60 над подошвой.
            near(Pipe(0.0), 0.60 + 5.0 * 0.05 + r, "труба в начале периода: низ слоя + высота пилы + радиус");
            near(Pipe(5.0), 0.60 + r, "труба у выпуска: только радиус над низом слоя");
            near(Pipe(10.0), Pipe(0.0), "период пилы 2·PipeStep");

            // Тыльная граница задана: песок упирается в неё.
            var tv = new Dictionary<string, double> { { "BackBoundary", 2.5 } };
            g = Run(wall, pv, tv);
            check(g.Shapes.Where(s => s.Codes.Contains("Дренирующий грунт")).All(s => Math.Abs(s.Vertices().Max(v => v.Offset) - 2.5) < 1e-9),
                  "каждый слой песка упирается в тыльную границу 2.5");

            // Верхний профиль задан: высота 1.0.
            var top = new Dictionary<string, double> { { "TopProfile", 1.0 } };
            g = Run(wall, pv, top);
            check(Shapes(g, "TW1").Count == 6, "по профилю 1.0: 6 рядов (floor(1/0.15)), получено " + Shapes(g, "TW1").Count);
            near(g.Shapes.Where(s => s.Codes.Contains("Дренирующий грунт")).Max(s => s.Vertices().Max(v => v.Elevation)), 1.0, "засыпка до профиля");
            // 6 рядов: над первой георешёткой 5 блоков, на слой 3 блока → помещается один слой, хотя задано 4.
            check(WithCode(g, "Георешетка RE560").Count == 1, "слоёв георешёток не больше, чем помещается под облицовкой (задано 4, влезло 1), получено " + WithCode(g, "Георешетка RE560").Count);

            // Левая сторона — зеркало правой.
            GeometryCollector right = Run(wall, pv);
            GeometryCollector left = Run(wall, pv, null, null, -1.0);
            check(right.Points.Count == left.Points.Count, "слева столько же точек");
            check(Enumerable.Range(0, right.Points.Count).All(i =>
                      Math.Abs(right.Points[i].Offset + left.Points[i].Offset) < 1e-9 &&
                      Math.Abs(right.Points[i].Elevation - left.Points[i].Elevation) < 1e-9), "левая сторона зеркальна правой");

            // ---------------- фундамент и подушка ----------------
            g = Run(wall, pv);
            check(Shapes(g, "Бетон фундамента").Count == 1 && Shapes(g, "Цементная подготовка").Count == 1, "фундамент и подготовка");
            check(WithCode(g, "Гидроизоляция фундамента").Count >= 5, "гидроизоляция по контуру");
            check(Shapes(g, "Щебень основания").Count == 1 && Shapes(g, "Щебень основания")[0].Links.Count == 12, "подушка из 12 связей");
            check(WithCode(g, "Георешетка TX").Count == 3, "три слоя геосетки TX в подушке");

            double f1o = 0.214 / 2 - 2.0 * 0.010459 / 0.15;
            CollectedShape concrete = Shapes(g, "Бетон фундамента")[0];
            near(concrete.Vertices()[0].Offset, f1o + 0.4, "угол фундамента: F1.o + половина ширины");
            near(concrete.Vertices()[0].Elevation, -0.02, "верх фундамента ниже блока на толщину подготовки");
            near(concrete.Vertices()[1].Elevation, -0.32, "низ фундамента на высоту 0.3");

            CollectedShape cushion = Shapes(g, "Щебень основания")[0];
            near(cushion.Vertices()[0].Offset, f1o + 0.4, "подушка начинается в углу фундамента");
            near(cushion.Vertices()[7].Elevation, -0.02 - 3 * 0.3, "дно котлована: три ступени по 0.3 от верха подушки");

            // ---------------- матрас со ступенью у скачка ----------------
            SectionModel mat = TemplateLibrary.SteppedCushion("MseMat", "Матрас");
            check(!ModelValidator.HasErrors(ModelValidator.Validate(mat)), "матрас проходит проверку");
            check(mat.Rules.Count == 1 && mat.Rules[0] is BoundaryTransitionRule, "правило перехода у скачка перенесено");

            Func<double, double, bool, bool, GeometryCollector> section = (fromStart, toEnd, startStep, endStep) =>
                Run(mat, null, null, new Dictionary<string, object>
                {
                    { "distFromStart", fromStart }, { "distToEnd", toEnd },
                    { "hasStartStep", startStep }, { "hasEndStep", endStep }
                });

            // Обычная глубина: 2 слоя по 0.3 → призма на 0.6, две георешётки.
            GeometryCollector plain = section(50, 50, true, true);
            check(WithCode(plain, "Триакс").Count == 0, "коды Триакс не заданы — проверяем по связям TX");
            check(plain.Links.Count(l => l.Codes.Contains("Георешетка TX")) == 2, "обычная глубина: 2 георешётки");
            near(plain.Points[0].Elevation, -0.6, "обычная глубина: дно призмы на 0.6");

            // У начала области со скачком: полная глубина 0.6 + ступень 0.5, два ряда по две георешётки.
            GeometryCollector start = section(0.1, 50, true, false);
            near(start.Points[0].Elevation, -1.1, "у скачка: дно на 1.1");
            check(start.Links.Count(l => l.Codes.Contains("Георешетка TX")) == 4, "у скачка: два ряда георешёток");

            // Откос перехода (B): глубина 0.6 + 0.5 − (0.5 − 0.3)·1 = 0.9; глубже прослойки → нижняя решётка + ряд.
            GeometryCollector slope = section(0.5, 50, true, false);
            near(slope.Points[0].Elevation, -0.9, "откос перехода: глубина по линейному закону");
            check(slope.Links.Count(l => l.Codes.Contains("Георешетка TX")) == 3, "откос: нижняя решётка и ряд из двух");

            // Конец области (C и D), скачок только в конце.
            near(section(50, 0.1, false, true).Points[0].Elevation, -1.1, "у конца со скачком: полная глубина");
            near(section(50, 0.5, false, true).Points[0].Elevation, -0.9, "откос у конца: тот же закон от конца");

            // Скачка нет — зоны не включаются, даже у самой границы.
            near(section(0.0, 0.0, false, false).Points[0].Elevation, -0.6, "без скачка глубина обычная и у границы");

            // Тыльная граница задана: призма доходит до неё, решётки растут с одной стороны.
            var back = new Dictionary<string, double> { { "BackBoundary", 4.0 } };
            GeometryCollector withBack = Run(mat, null, back, new Dictionary<string, object>
                { { "distFromStart", 50.0 }, { "distToEnd", 50.0 }, { "hasStartStep", false }, { "hasEndStep", false } });
            near(withBack.Points[1].Offset, 4.0, "призма доходит до тыльной границы (начало −MatOffset, ширина BackBoundary + MatOffset)");
        }
    }
}

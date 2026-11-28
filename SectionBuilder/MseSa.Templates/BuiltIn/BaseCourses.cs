using System.Collections.Generic;
using MseSa.Model;
using static MseSa.Templates.BuiltIn.B;

namespace MseSa.Templates.BuiltIn
{
    /// <summary>
    /// Основание: фундамент с подготовкой, щебёночная подушка (из TW1_Typical.vb) и щебёночный
    /// матрас со ступенью у скачка профиля (SubBaseElement.vb).
    /// </summary>
    internal static class BaseCourses
    {
        private const string Concrete = "Бетон фундамента";
        private const string Waterproof = "Гидроизоляция фундамента";
        private const string Leveling = "Цементная подготовка";
        private const string Film = "Полиэтиленовая пленка";
        private const string Gravel = "Щебень основания";
        private const string Pit = "Котлован";
        private const string Geotextile = "Геотекстиль";
        private const string Grid = "Георешетка TX";

        /// <summary>
        /// Ленточный фундамент под облицовкой: бетон, цементная подготовка под блоками,
        /// гидроизоляция по контуру и полиэтиленовая плёнка под бетоном (Foundation).
        /// Выдаёт FoundO, FoundE — угол фундамента, от которого строится подушка.
        /// </summary>
        public static Template Foundation()
        {
            var t = new Template
            {
                Id = "mse.base.foundation",
                Display = "Фундамент и подготовка",
                Tab = TemplateTab.Base,
                Description = "Бетонный фундамент под облицовкой, цементная подготовка под блоками, гидроизоляция, плёнка.",
                Requires = { "WallH" },
                Provides = { "FoundO", "FoundE" }
            };

            t.Body.Params.Add(FoundWidth());
            t.Body.Params.Add(FoundHeight());
            t.Body.Params.Add(PrepHeight());

            List<Step> s = t.Body.Steps;
            s.Add(Let("BW", "0.214", "ширина блока"));
            s.Add(Let("BH", "0.15", "высота блока"));
            s.Add(Let("BO", "0.010459", "сдвиг ряда"));

            s.Add(P("F1", "BW / 2 - WallH * BO / BH", "0"));
            s.Add(P("F2", "F1.o + FoundWidth / 2", "F1.e - PrepHeight"));
            s.Add(P("F3", "F2.o", "F2.e - FoundHeight"));
            s.Add(P("F4", "F3.o - FoundWidth", "F3.e"));
            s.Add(P("F5", "F4.o", "F4.e + FoundHeight"));
            s.Add(P("F6", "F1.o", "F1.e - FoundHeight - PrepHeight", "Ось фундамента"));
            s.Add(Path(new[] { "F2", "F3", "F4", "F5" }, true, C(Concrete), C(Concrete),
                       E(0, Concrete, Waterproof), E(2, Concrete, Waterproof)));

            s.Add(P("F7", "F1.o + BW / 2", "F1.e"));
            s.Add(P("F8", "F1.o - BW / 2", "F1.e"));
            s.Add(Path(new[] { "F2", "F7", "F8", "F5" }, true, C(Leveling, Waterproof), C(Leveling),
                       E(3, Leveling)));

            s.Add(P("G1", "F4.o - 0.001", "F4.e"));
            s.Add(P("G2", "F5.o", "F5.e"));
            s.Add(P("G3", "F8.o", "F8.e"));
            s.Add(P("G4", "F7.o", "F7.e"));
            s.Add(P("G5", "F2.o", "F2.e"));
            s.Add(P("G6", "F3.o + 0.001", "F3.e"));
            s.Add(Path(Names("G", 1, 6), false, C(Waterproof), null));

            s.Add(P("PL1", "F6.o - 0.5", "F6.e"));
            s.Add(P("PL2", "F6.o + 0.5", "F6.e"));
            s.Add(L("PL1", "PL2", Film));

            s.Add(Let("FoundO", "F2.o"));
            s.Add(Let("FoundE", "F2.e"));
            return t;
        }

        /// <summary>
        /// Щебёночная подушка в котловане со ступенями (SubBase): 12-точечный контур, геотекстиль по лицу,
        /// три слоя геосетки TX. Ширина — по тыльной границе, если она задана, иначе GridLength + 1.
        /// </summary>
        public static Template CushionTw1()
        {
            var t = new Template
            {
                Id = "mse.base.cushion.tw1",
                Display = "Щебёночная подушка (котлован со ступенями)",
                Tab = TemplateTab.Base,
                Description = "Щебёночное основание в котловане, геотекстиль и три слоя геосетки TX под стеной TW1.",
                Requires = { "FoundO", "FoundE" }
            };

            t.Body.Params.Add(FoundWidth());
            t.Body.Params.Add(FoundHeight());
            t.Body.Params.Add(GridLength());
            t.Body.Params.Add(BaseLayerStep());
            t.Body.Params.Add(PrepHeight());
            t.Body.Params.Add(FaceAngle());
            t.Body.Params.Add(GeotextileOverlap());
            t.Body.Targets.Add(BackBoundary());

            List<Step> s = t.Body.Steps;
            s.Add(Let("BW", "0.214", "ширина блока"));
            s.Add(Let("W1", "GridLength + 1", "ширина, если тыльная граница не задана"));

            s.Add(P("U1", "FoundO", "FoundE"));
            s.Add(P("U2", "U1.o", "U1.e - FoundHeight"));
            s.Add(P("U3", "U2.o - FoundWidth", "U2.e"));
            s.Add(P("U4", "U3.o", "U1.e"));
            s.Add(P("U5", "U4.o - 0.3", "U4.e"));
            s.Add(P("U6", "U5.o - 0.3", "U5.e - 0.3"));
            s.Add(P("U7", "U6.o + 0.15", "U6.e - 0.3"));
            s.Add(P("U8", "U7.o + 0.15", "U7.e - 0.3", Pit));
            s.Add(P("U9", "U8.o + 1.5", "U8.e", Pit));
            s.Add(P("U10", "U9.o + 0.3", "U9.e + 0.3", Pit));
            s.Add(Let("toP11", "(FoundWidth - BW) / 2 + abs(U10.o) - abs(U1.o)", "отступ точки 11 без цели"));
            s.Add(P("U11", "has.BackBoundary ? BackBoundary : U10.o + (W1 - toP11)", "U10.e", Pit));
            s.Add(P("U12", "has.BackBoundary ? U11.o : U11.o + 0.6", "U1.e"));
            s.Add(Path(Names("U", 1, 12), true, C(Gravel), C(Gravel)));

            // Геотекстиль по контуру и лицу.
            s.Add(P("T1", "U12.o", "U12.e"));
            s.Add(P("T2", "U1.o", "U1.e"));
            s.Add(P("T3", "U1.o - (FoundWidth - BW) / 2", "U1.e + PrepHeight"));
            s.Add(P("T4", "T3.o + rad(FaceAngle) * BaseLayerStep", "BaseLayerStep"));
            s.Add(P("T5", "T4.o + GeotextileOverlap", "T4.e"));
            s.Add(Path(Names("T", 1, 5), false, C(Geotextile), null));

            // Три слоя геосетки.
            s.Add(P("X1", "U8.o", "U8.e"));
            s.Add(P("X2", "U9.o", "U9.e"));
            s.Add(L("X1", "X2", Grid));
            s.Add(P("Y1", "U7.o", "U7.e"));
            s.Add(P("Y2", "U11.o", "U11.e"));
            s.Add(L("Y1", "Y2", Grid));
            s.Add(P("Z1", "U2.o", "U2.e"));
            s.Add(P("Z2", "has.BackBoundary ? U11.o : (U12.o + U11.o) / 2", "U2.e"));
            s.Add(L("Z1", "Z2", Grid));
            return t;
        }

        /// <summary>
        /// Щебёночный матрас из слоёв геосетки, который у границы области со скачком профиля получает
        /// ступень (SubBaseElement): рядом со скачком — на высоту ступени глубже, затем линейный переход.
        /// Зоны по пикету относительно границы: A/D — полная глубина у границы, B/C — откос перехода,
        /// иначе обычная глубина. Условия берутся из контекста коридора (distFromStart, hasStartStep…).
        /// </summary>
        public static Template CushionStepped()
        {
            var t = new Template
            {
                Id = "mse.base.cushion.stepped",
                Display = "Щебёночный матрас со ступенью у скачка",
                Tab = TemplateTab.Base,
                Description = "Матрас из слоёв геосетки; у границы области со скачком профиля углубляется на высоту ступени.",
            };

            t.Body.Params.Add(D("MatWidth", 3.0, "Ширина призмы, м", 0.1, null, "Матрас"));
            t.Body.Params.Add(D("MatLayer", 0.3, "Толщина слоя, м", 0.05, null, "Матрас"));
            t.Body.Params.Add(D("MatOffset", 1.0, "Отступ от оси, м", 0.0, null, "Матрас"));
            t.Body.Params.Add(I("MatCount", 2, "Количество слоёв геосетки", 1, 10, "Матрас"));
            t.Body.Params.Add(D("MatStep", 0.5, "Высота ступени, м", 0.0, null, "Ступень"));
            t.Body.Params.Add(D("MatStepOffset", 0.3, "Отступ ступени вдоль оси, м", 0.0, null, "Ступень"));
            t.Body.Params.Add(D("MatSlope", 1.0, "Заложение откоса", 0.1, null, "Ступень"));
            t.Body.Targets.Add(BackBoundary());

            // Станции перехода у скачка профиля.
            t.Body.Rules.Add(new BoundaryTransitionRule
            {
                Offset = "MatStepOffset", Height = "MatStep", Slope = "MatSlope", LevelHeight = "MatLayer",
                Levels = "MatCount", Probe = "0.01", Description = "доп.сечения для ступеней матраса"
            });

            List<Step> s = t.Body.Steps;
            s.Add(Let("H0", "MatCount * MatLayer", "обычная глубина"));
            s.Add(Let("l2", "MatStep / MatSlope", "длина откоса перехода вдоль оси"));
            s.Add(Let("W0", "has.BackBoundary ? BackBoundary + MatOffset : MatWidth", "ширина призмы"));
            s.Add(Let("k2", "has.BackBoundary ? 1 : 2", "рост ширины за слой: с одной стороны при заданной границе, иначе с двух"));

            s.Add(Let("zA", "hasStartStep && distFromStart <= MatStepOffset", "полная глубина у начала"));
            s.Add(Let("zB", "hasStartStep && distFromStart > MatStepOffset && distFromStart < MatStepOffset + l2", "откос у начала"));
            s.Add(Let("zC", "hasEndStep && distToEnd > MatStepOffset && distToEnd < MatStepOffset + l2", "откос у конца"));
            s.Add(Let("zD", "hasEndStep && distToEnd <= MatStepOffset", "полная глубина у конца"));
            s.Add(Let("mode", "(zA || zD) ? 2 : ((zB || zC) ? 1 : 0)", "2 — максимум, 1 — откос, 0 — обычная"));
            s.Add(Let("tH", "(zA || zD) ? H0 + MatStep : (zB ? H0 + MatStep - (distFromStart - MatStepOffset) * MatSlope : " +
                            "(zC ? H0 + (MatStepOffset + l2 - distToEnd) * MatSlope : H0))", "глубина призмы в этом сечении"));

            // Накопители положения очередной георешётки.
            s.Add(Let("io", "-MatOffset"));
            s.Add(Let("ie", "-tH"));
            s.Add(Let("gw", "W0"));

            // Призма щебня.
            s.Add(P("V1", "io", "ie", Pit));
            s.Add(P("V2", "V1.o + W0", "V1.e", Pit));
            s.Add(P("V3", "has.BackBoundary ? V2.o : V2.o + tH / MatSlope", "V2.e + tH", Gravel));
            s.Add(P("V4", "V1.o - tH / MatSlope", "V1.e + tH", Gravel));
            s.Add(Path(Names("V", 1, 4), true, null, C(Gravel), E(2, Gravel)));

            IfStep standard = If("mode == 0", "обычная глубина");
            standard.Then.Add(GridLoop());
            s.Add(standard);

            IfStep max = If("mode == 2", "у границы: нижний ряд, подъём на ступень, верхний ряд");
            max.Then.Add(GridLoop());
            max.Then.Add(Let("io", "io + MatLayer / MatSlope"));
            max.Then.Add(Let("ie", "ie - MatLayer"));
            max.Then.Add(Let("toLower", "MatLayer - (MatCount * MatLayer - MatStep)", "подъём верхнего ряда"));
            max.Then.Add(Let("io", "io - toLower"));
            max.Then.Add(Let("ie", "ie + toLower"));
            max.Then.Add(Let("gw", "gw + (-MatLayer + toLower) / MatSlope * k2"));
            max.Then.Add(GridLoop());
            s.Add(max);

            IfStep slope = If("mode == 1", "откос перехода");
            slope.Then.Add(Let("maxH", "MatCount * MatLayer + MatStep"));
            IfStep deep = If("tH >= maxH - MatLayer", "сечение глубже прослойки между рядами: добавляется нижняя решётка");
            deep.Then.Add(Let("lowH", "maxH - MatLayer"));
            deep.Then.Add(Let("io", "io - abs(tH - lowH) / MatSlope"));
            deep.Then.Add(Let("ie", "-lowH"));
            deep.Then.Add(Let("gw", "W0 + abs(tH - lowH) / MatSlope * k2"));
            deep.Then.Add(P("N1", "io", "ie", Grid + "_1"));
            deep.Then.Add(P("N2", "io + gw", "ie", Grid + "_2"));
            deep.Then.Add(L("N1", "N2", Grid));
            slope.Then.Add(deep);
            slope.Then.Add(Let("io", "-(MatOffset + (tH - MatCount * MatLayer) / MatSlope)"));
            slope.Then.Add(Let("ie", "-MatCount * MatLayer"));
            slope.Then.Add(Let("gw", "W0 + (tH - MatCount * MatLayer) / MatSlope * k2"));
            slope.Then.Add(GridLoop());
            s.Add(slope);
            return t;
        }

        // Ряд георешёток: по одной на слой, каждая следующая на слой выше и шире.
        private static RepeatStep GridLoop()
        {
            RepeatStep r = Rep("k", "MatCount", "0", "по георешётке на слой");
            r.Body.Add(P("GA", "io", "ie", Grid + "_1"));
            r.Body.Add(P("GB", "io + gw", "ie", Grid + "_2"));
            r.Body.Add(L("GA", "GB", Grid));
            r.Body.Add(Let("io", "io - MatLayer / MatSlope"));
            r.Body.Add(Let("ie", "ie + MatLayer"));
            r.Body.Add(Let("gw", "gw + k2 * MatLayer / MatSlope"));
            return r;
        }
    }
}

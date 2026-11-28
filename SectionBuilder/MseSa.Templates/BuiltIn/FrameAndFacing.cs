using System.Collections.Generic;
using MseSa.Model;
using static MseSa.Templates.BuiltIn.B;

namespace MseSa.Templates.BuiltIn
{
    /// <summary>Габариты стены и облицовка TW1.</summary>
    internal static class FrameAndFacing
    {
        /// <summary>
        /// Габариты стены: сторона, высота (по верхнему профилю или параметром), наклон лица.
        /// Выдаёт WallH (высота от точки присоединения) и TA (тангенс наклона лица).
        /// </summary>
        public static Template WallFrame()
        {
            var t = new Template
            {
                Id = "mse.frame",
                Display = "Габариты стены",
                Tab = TemplateTab.Common,
                Description = "Сторона установки, высота стены (по верхнему профилю или параметром) и наклон лицевой грани.",
                Provides = { "WallH", "TA" }
            };

            t.Body.Params.Add(Side());
            t.Body.Params.Add(FaceAngle());
            t.Body.Params.Add(D("WallHeight", 2.0, "Высота стены без профиля, м", 0.1, null, "Общее",
                                "Используется, пока верхний профиль не задан (шаблон конструкции)"));
            t.Body.Targets.Add(TopProfile());
            t.Body.Targets.Add(BackBoundary());

            t.Body.Steps.Add(Let("WallH", "has.TopProfile ? TopProfile : WallHeight", "высота стены от точки присоединения"));
            t.Body.Steps.Add(Let("TA", "tand(FaceAngle)", "тангенс наклона лицевой грани"));
            return t;
        }

        /// <summary>
        /// Облицовка из блоков TW1 по createBlock/createLowerBlock/createFacingTW: нижний блок
        /// из 12 точек, остальные ряды — из 16, каждый ряд сдвинут на 0.010459 м, сверху выравнивающий
        /// слой. Выдаёт SoilO, SoilE — точку вставки засыпки (серединa нижнего блока за вычетом фаски).
        /// </summary>
        public static Template FacingTw1()
        {
            var t = new Template
            {
                Id = "mse.facing.tw1",
                Display = "Облицовка TW1 (блоки)",
                Tab = TemplateTab.Facing,
                Description = "Облицовочные блоки TW1: ряды со сдвигом, нижний блок, выравнивающий слой сверху.",
                Requires = { "WallH" },
                Provides = { "SoilO", "SoilE", "MaxLayers", "CapLayers" }
            };

            t.Body.Params.Add(D("BlockDeltaH", 0.0, "Вертикальный зазор между блоками, м", 0.0, 0.05, "Облицовка"));
            t.Body.Params.Add(PrepHeight());
            t.Body.Params.Add(LayerStep());
            t.Body.Params.Add(BaseLayerStep());

            List<Step> s = t.Body.Steps;
            s.Add(Let("BH", "0.15", "высота блока"));
            s.Add(Let("BW", "0.214", "ширина блока"));
            s.Add(Let("BO", "0.010459", "сдвиг каждого следующего ряда"));
            s.Add(Let("BS", "BH + BlockDeltaH", "шаг рядов"));
            s.Add(Let("f", "0.01", "фаска"));
            s.Add(Let("Rows", "max(1, floor(WallH / BS + 0.000001))", "число рядов"));
            s.Add(Let("O0", "-(WallH * BO / BS)", "смещение нижнего блока: верх стены встаёт над осью"));

            // Нижний блок: 12 точек и ось первого ряда.
            s.Add(P("A1", "O0 + f", "0"));
            s.Add(P("A2", "A1.o - f", "A1.e + f"));
            s.Add(P("A3", "A2.o", "A2.e + BH - 2 * f"));
            s.Add(P("A4", "A3.o + f", "A3.e + f"));
            s.Add(P("A5", "A3.o + 0.045", "A4.e"));
            s.Add(P("A6", "A5.o + 0.009", "A5.e - 0.025"));
            s.Add(P("A7", "A5.o + 0.105", "A6.e"));
            s.Add(P("A8", "A7.o", "A5.e"));
            s.Add(P("A9", "A8.o + 0.054", "A8.e"));
            s.Add(P("A10", "A9.o + f", "A9.e - f"));
            s.Add(P("A11", "A10.o", "A10.e - BH + 2 * f"));
            s.Add(P("A12", "A11.o - f", "A11.e - f"));
            s.Add(P("A13", "O0 + BW / 2", "0", "Ось первого ряда блоков"));
            s.Add(Path(Names("A", 1, 12), true, C("TW1"), C("TW1"),
                       E(0, "TW1", "Лицевая грань блока"), E(1, "TW1", "Лицевая грань блока"), E(2, "TW1", "Лицевая грань блока")));

            // Остальные ряды: 16 точек.
            RepeatStep rows = Rep("r", "Rows - 1", "1", "ряды 2…Rows");
            rows.Body.Add(Let("o", "O0 + r * BO"));
            rows.Body.Add(Let("e", "r * BS"));
            rows.Body.Add(P("R1", "o + f", "e"));
            rows.Body.Add(P("R2", "R1.o - f", "R1.e + f"));
            rows.Body.Add(P("R3", "R2.o", "R2.e + BH - 2 * f"));
            rows.Body.Add(P("R4", "R3.o + f", "R3.e + f"));
            rows.Body.Add(P("R5", "R3.o + 0.045", "R4.e"));
            rows.Body.Add(P("R6", "R5.o + 0.009", "R5.e - 0.025"));
            rows.Body.Add(P("R7", "R5.o + 0.105", "R6.e"));
            rows.Body.Add(P("R8", "R7.o", "R5.e"));
            rows.Body.Add(P("R9", "R8.o + 0.054", "R8.e"));
            rows.Body.Add(P("R10", "R9.o + f", "R9.e - f"));
            rows.Body.Add(P("R11", "R10.o", "R10.e - BH + 2 * f"));
            rows.Body.Add(P("R12", "R11.o - f", "R11.e - f"));
            rows.Body.Add(P("R13", "R12.o - 0.111", "R12.e"));
            rows.Body.Add(P("R14", "R13.o - 0.009", "R13.e - 0.024"));
            rows.Body.Add(P("R15", "R14.o - 0.041", "R14.e"));
            rows.Body.Add(P("R16", "R15.o - 0.009", "R1.e", "ось раскладки блоков"));
            rows.Body.Add(Path(Names("R", 1, 16), true, C("TW1"), C("TW1"),
                               E(0, "TW1", "Лицевая грань блока"), E(1, "TW1", "Лицевая грань блока"), E(2, "TW1", "Лицевая грань блока")));
            s.Add(rows);

            // Выравнивающий слой под верхнюю часть стены.
            s.Add(Let("LowE", "Rows * BS"));
            s.Add(Let("TopE", "max(WallH, LowE)"));
            s.Add(P("V1", "0", "LowE", "Низ выравнивающего слоя"));
            s.Add(P("V2", "0", "TopE", "Верх выравнивающего слоя"));
            s.Add(P("V3", "0.21", "TopE"));
            s.Add(P("V4", "0.21", "LowE"));
            s.Add(Path(Names("V", 1, 4), true, C("Выравнивающий слой под МШБ"), C("Выравнивающий слой под МШБ")));

            // Точка вставки засыпки.
            s.Add(Let("SoilO", "O0 + BW - 0.01", "середина нижнего блока + половина блока без фаски"));
            s.Add(Let("SoilE", "-PrepHeight"));

            // Сколько слоёв армирования помещается под облицовку (из wallCreate): слои не выше блоков.
            s.Add(Let("perLayer", "max(1, round(LayerStep / BH))", "блоков в одном слое армирования"));
            s.Add(Let("blocksAbove", "Rows - trunc((BaseLayerStep + PrepHeight) / BH + 0.000001)", "блоков выше первой георешётки"));
            s.Add(Let("MaxLayers", "max(0, trunc(blocksAbove / perLayer))", "наибольшее целое число слоёв под облицовкой"));
            s.Add(Let("CapLayers", "max(0, (perLayer > 1 && blocksAbove - MaxLayers * perLayer == 0) ? MaxLayers - 1 : MaxLayers)",
                      "до скольки обрезается число слоёв, если задано больше: у малого блока без остатка — на слой меньше"));
            return t;
        }
    }
}

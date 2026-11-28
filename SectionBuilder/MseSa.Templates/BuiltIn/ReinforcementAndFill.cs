using System;
using System.Collections.Generic;
using MseSa.Model;
using static MseSa.Templates.BuiltIn.B;

namespace MseSa.Templates.BuiltIn
{
    /// <summary>Георешётки и слои засыпки с пристеночным дренажом (по wallCreate из TW1_Typical.vb).</summary>
    internal static class ReinforcementAndFill
    {
        // Типы георешёток снизу вверх: 580, 570, 560, 540, 520 — как в gridlayers.
        private static readonly string[] Types = { "580", "570", "560", "540", "520" };

        /// <summary>
        /// Слои георешёток: на каждом уровне линия длиной GridLength; слои идут снизу вверх партиями
        /// по типам (RE580Count слоёв, затем RE570Count…). Уровень i лежит на BaseLayerStep + (i-1)·LayerStep
        /// над подошвой, со сдвигом лица на tg(наклона) за каждый слой.
        /// </summary>
        public static Template Geogrids()
        {
            var t = new Template
            {
                Id = "mse.reinforcement.geogrids",
                Display = "Георешётки по слоям",
                Tab = TemplateTab.Reinforcement,
                Description = "Слои георешёток RE580…RE520 по числу слоёв каждого типа; шаг, длина и отступ первого слоя — параметры.",
                Requires = { "SoilO", "SoilE", "TA", "MaxLayers", "CapLayers" }
            };

            t.Body.Params.Add(LayerStep());
            t.Body.Params.Add(BaseLayerStep());
            t.Body.Params.Add(GridLength());
            t.Body.Params.Add(PrepHeight());
            foreach (string type in Types) t.Body.Params.Add(ReCount(type));

            t.Body.Steps.Add(Let("LL", "BaseLayerStep + PrepHeight", "высота нижнего слоя засыпки до первой георешётки"));

            t.Body.Steps.Add(Let("Total", "RE580Count + RE570Count + RE560Count + RE540Count + RE520Count", "слоёв армирования по счётчикам"));
            t.Body.Steps.Add(Let("Layers", "Total > MaxLayers ? CapLayers : Total", "слоёв не больше, чем помещается под облицовкой"));

            // prior — сколько слоёв заняли предыдущие типы; из оставшихся (Layers − prior) берётся не больше счётчика.
            string prior = "0";
            foreach (string type in Types)
            {
                string name = "Георешетка RE" + type;
                string count = "max(0, min(RE" + type + "Count, Layers - (" + prior + ")))";
                RepeatStep rep = Rep("i", count, "1 + (" + prior + ")", "тип RE" + type);
                rep.Body.Add(Let("o", "SoilO + LL * TA + (i - 1) * LayerStep * TA"));
                rep.Body.Add(Let("e", "SoilE + LL + (i - 1) * LayerStep"));
                rep.Body.Add(P("GF", "o", "e", name + "_лицевая", "Коннектор"));
                rep.Body.Add(P("GB", "o + GridLength", "e", name + "_тыльная"));
                rep.Body.Add(L("GF", "GB", name));
                t.Body.Steps.Add(rep);

                prior += " + RE" + type + "Count";
            }

            return t;
        }

        /// <summary>
        /// Слои засыпки: нижний слой до первой георешётки, слои с первого по DrainStartLayer — дренирующий
        /// грунт в геотекстиле, выше — щебёночная призма пристеночного дренажа с песком и геотекстилем,
        /// в первом дренажном слое труба и геомембрана; сверху — остаток до верха стены.
        /// Труба ходит «пилой» вдоль оси с периодом 2·PipeStep (уклон к выпускам), как createPipeAxis.
        /// </summary>
        public static Template FillDrain()
        {
            var t = new Template
            {
                Id = "mse.fill.drain",
                Display = "Засыпка и пристеночный дренаж",
                Tab = TemplateTab.Fill,
                Description = "Дренирующий грунт слоями, щебёночные призмы дренажа с геотекстилем, дренажная труба и геомембрана.",
                Requires = { "SoilO", "SoilE", "TA", "WallH", "MaxLayers", "CapLayers" }
            };

            t.Body.Params.Add(LayerStep());
            t.Body.Params.Add(BaseLayerStep());
            t.Body.Params.Add(GridLength());
            t.Body.Params.Add(PrepHeight());
            t.Body.Params.Add(GeotextileOverlap());
            t.Body.Params.Add(I("DrainStartLayer", 1, "Слой, до которого засыпка без призмы", 0, 60, "Дренаж",
                                "Призмы дренажа начинаются со следующего слоя (в подсборке «Отступ первого слоя дренажа»)"));
            t.Body.Params.Add(D("DrainWidth", 0.3, "Ширина дренажных призм, м", 0.0, null, "Дренаж"));
            t.Body.Params.Add(D("DrainSlope", 1.5, "Заложение дренажных призм", 0.0, null, "Дренаж"));
            t.Body.Params.Add(D("PipeStep", 5.0, "Шаг дренажных выпусков, м", 0.5, null, "Дренаж"));
            t.Body.Params.Add(D("PipeSlope", 0.05, "Уклон дренажной трубы", 0.0, 1.0, "Дренаж"));
            t.Body.Params.Add(D("PipeDiameter", 0.16, "Диаметр дренажной трубы, м", 0.05, null, "Дренаж"));
            foreach (string type in Types) t.Body.Params.Add(ReCount(type));
            t.Body.Targets.Add(BackBoundary());

            // Дополнительные сечения: пикеты, где профиль пересекает уровни слоёв, и выпуски дренажа.
            t.Body.Targets.Add(TopProfile());
            t.Body.Rules.Add(new LevelCrossingsRule
            {
                Target = "TopProfile", BaseHeight = "BaseLayerStep", StepHeight = "LayerStep", Count = "60",
                Description = "скачок засыпки"
            });
            t.Body.Rules.Add(new PeriodicRule { Step = "PipeStep", Offset = "0", Description = "доп.сечения дренажной трубы" });

            List<Step> s = t.Body.Steps;
            s.Add(Let("Total", "RE580Count + RE570Count + RE560Count + RE540Count + RE520Count", "слоёв армирования по счётчикам"));
            s.Add(Let("Layers", "Total > MaxLayers ? CapLayers : Total", "слоёв не больше, чем помещается под облицовкой"));
            s.Add(Let("LL", "BaseLayerStep + PrepHeight"));
            s.Add(Let("W1", "GridLength + 1", "ширина засыпки, если тыльная граница не задана"));

            // Нижний слой песка до первой георешётки.
            s.Add(P("LA", "SoilO", "SoilE"));
            s.Add(P("LB", "LA.o + LL * TA", "LA.e + LL"));
            s.Add(P("LC", "has.BackBoundary ? BackBoundary : LB.o + W1", "LB.e"));
            s.Add(P("LD", "has.BackBoundary ? BackBoundary : LA.o + W1", "LA.e"));
            s.Add(Path(new[] { "LA", "LB", "LC", "LD" }, true,
                       C("Дренирующий грунт"), C("Дренирующий грунт"),
                       E(1, "Низ дренирующего грунта"), E(3, "Дренирующий грунт")));

            // Слои 1…Layers.
            RepeatStep layers = Rep("i", "Layers", "1", "слои засыпки между георешётками");
            layers.Body.Add(Let("o", "SoilO + LL * TA + (i - 1) * LayerStep * TA"));
            layers.Body.Add(Let("e", "SoilE + LL + (i - 1) * LayerStep"));
            layers.Body.Add(Let("LH", "LayerStep", "высота слоя"));
            layers.Body.AddRange(OneLayer());
            s.Add(layers);

            // Остаток над последней георешёткой до верха стены.
            s.Add(Let("eTop", "SoilE + LL + Layers * LayerStep"));
            s.Add(Let("oTop", "SoilO + LL * TA + Layers * LayerStep * TA"));
            s.Add(Let("rem", "WallH - eTop", "остаток до верха стены"));
            IfStep top = If("rem > 0.001", "верхний слой выше последней георешётки");
            top.Then.Add(Let("i", "Layers + 1"));
            top.Then.Add(Let("o", "oTop"));
            top.Then.Add(Let("e", "eTop"));
            top.Then.Add(Let("LH", "rem"));
            top.Then.AddRange(OneLayer());
            s.Add(top);

            return t;
        }

        /// <summary>
        /// Один слой засыпки: переменные i (номер), o, e (низ слоя у лица), LH (высота) заданы снаружи.
        /// До DrainStartLayer — слой песка с геотекстилем; выше — призма, песок, геотекстиль, а в первом
        /// дренажном слое ещё труба и геомембрана.
        /// </summary>
        private static List<Step> OneLayer()
        {
            var steps = new List<Step>();
            steps.Add(Let("fo", "LH * TA", "сдвиг лица на высоте слоя"));

            IfStep plain = If("i <= DrainStartLayer", "слой без призмы");
            // Песок.
            plain.Then.Add(P("S1", "o", "e"));
            plain.Then.Add(P("S2", "S1.o + fo", "S1.e + LH"));
            plain.Then.Add(P("S3", "has.BackBoundary ? BackBoundary : S2.o + W1", "S2.e"));
            plain.Then.Add(P("S4", "has.BackBoundary ? BackBoundary : S1.o + W1", "S1.e"));
            plain.Then.Add(Path(new[] { "S1", "S2", "S3", "S4" }, true, C(), C("Дренирующий грунт"),
                                E(0, "Дренирующий грунт"), E(2, "Дренирующий грунт")));
            // Геотекстиль; у последнего слоя под призмами верхний конец заходит под призму.
            plain.Then.Add(Let("under", "i == DrainStartLayer && Layers > i", "над этим слоем есть призма"));
            plain.Then.Add(P("T1", "S1.o + GeotextileOverlap", "S1.e"));
            plain.Then.Add(P("T2", "S1.o", "S1.e"));
            plain.Then.Add(P("T3", "S2.o", "S2.e"));
            plain.Then.Add(P("T4", "S2.o + GeotextileOverlap + (under ? DrainWidth : 0)", "S2.e"));
            plain.Then.Add(Path(new[] { "T1", "T2", "T3", "T4" }, false, C("Геотекстиль"), null));

            // Слой с призмой.
            plain.Else.Add(Let("dO", "LH * DrainSlope", "уширение призмы на высоте слоя"));
            plain.Else.Add(P("D1", "o", "e"));
            plain.Else.Add(P("D2", "D1.o + fo", "D1.e + LH"));
            plain.Else.Add(P("D3", "D1.o + DrainWidth + dO", "D2.e"));
            plain.Else.Add(P("D4", "D1.o + DrainWidth", "D1.e"));
            plain.Else.Add(Path(new[] { "D1", "D2", "D3", "D4" }, true, C("Щебень дренажной призмы"), C("Щебень дренажной призмы")));

            plain.Else.Add(P("S1", "D4.o", "D4.e"));
            plain.Else.Add(P("S2", "D3.o", "D3.e"));
            plain.Else.Add(P("S3", "has.BackBoundary ? BackBoundary : D2.o + W1", "D3.e"));
            plain.Else.Add(P("S4", "has.BackBoundary ? BackBoundary : D1.o + W1", "D4.e"));
            plain.Else.Add(Path(new[] { "S1", "S2", "S3", "S4" }, true, C(), C("Дренирующий грунт"),
                                E(2, "Дренирующий грунт")));

            plain.Else.Add(Let("first", "i == DrainStartLayer + 1", "первый дренажный слой"));
            plain.Else.Add(P("T1", "first ? S1.o + GeotextileOverlap : S1.o + GeotextileOverlap + dO - fo", "S1.e"));
            plain.Else.Add(P("T2", "S1.o", "S1.e"));
            plain.Else.Add(P("T3", "S2.o", "S2.e"));
            plain.Else.Add(P("T4", "S2.o + GeotextileOverlap", "S2.e"));
            plain.Else.Add(Path(new[] { "T1", "T2", "T3", "T4" }, false, C("Геотекстиль"), null));

            // Труба и геомембрана в основании призмы первого дренажного слоя.
            IfStep pipe = If("first", "труба и геомембрана в основании дренажа");
            pipe.Then.Add(Let("r", "PipeDiameter / 2"));
            pipe.Then.Add(Let("t", "mod(distFromStart, 2 * PipeStep)", "положение по периоду выпусков"));
            pipe.Then.Add(Let("pe", "abs(PipeStep * PipeSlope - t * PipeSlope) + r", "отметка оси трубы: пила вдоль оси"));
            pipe.Then.Add(P("PC", "o + r + 0.05", "e + pe", "Ось дренажной трубы"));
            for (int k = 0; k < 12; k++)
            {
                string angle = k + " * pi / 6";
                pipe.Then.Add(k == 9
                    ? P("Q" + k, "PC.o + cos(" + angle + ") * r", "PC.e + sin(" + angle + ") * r", "Низ дренажной трубы")
                    : P("Q" + k, "PC.o + cos(" + angle + ") * r", "PC.e + sin(" + angle + ") * r"));
            }

            pipe.Then.Add(Path(Names("Q", 0, 11), true, null, C("Дренажная труба")));

            pipe.Then.Add(P("M1", "o + 0.3 * TA", "e + 0.3"));
            pipe.Then.Add(P("M2", "o", "e"));
            pipe.Then.Add(P("M3", "o + DrainWidth", "e"));
            pipe.Then.Add(P("M4", "M3.o + LH * DrainSlope", "e + LH"));
            pipe.Then.Add(Path(Names("M", 1, 4), false, C("Геомембрана"), null));
            plain.Else.Add(pipe);

            steps.Add(plain);
            return steps;
        }
    }
}

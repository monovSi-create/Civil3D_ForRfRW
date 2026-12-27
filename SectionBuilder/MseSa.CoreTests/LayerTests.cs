using System;
using System.Collections.Generic;
using MseSa.Engine;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.CoreTests
{
    /// <summary>Способы построения точки (как в SAC) и цикл слоёв.</summary>
    internal static class LayerTests
    {
        public static void Run(Action<bool, string> check, Action<double, double, string> near)
        {
            // ---------- точки от опорной ----------
            var m = new SectionModel();
            m.Targets.Add(new TargetDef { Name = "Top", Kind = TargetKind.Elevation });
            m.Targets.Add(new TargetDef { Name = "Back", Kind = TargetKind.Offset });
            m.Steps.Add(new PointStep { Name = "A", Offset = "1", Elevation = "2" });
            m.Steps.Add(new PointStep { Name = "B", From = "A", Offset = "0.5", Elevation = "-1" });
            m.Steps.Add(new PointStep { Name = "S", From = "A", Mode = PointMode.Slope, Offset = "-2", Elevation = "0.5" });
            m.Steps.Add(new PointStep { Name = "G", From = "A", Mode = PointMode.Grade, Offset = "1.5", Elevation = "-2" });
            m.Steps.Add(new PointStep { Name = "N", From = "A", Mode = PointMode.Angle, Offset = "90", Elevation = "3" });
            m.Steps.Add(new PointStep { Name = "T", From = "A", Offset = "1", Elevation = "1", ElevationTarget = "Top", OffsetTarget = "Back" });
            m.Steps.Add(new PointStep { Name = "U", From = "A", Mode = PointMode.Grade, Offset = "1", Elevation = "1", ElevationTarget = "Top" });

            GeometryCollector g = Build(m, null);
            near(g.Points[1].Offset, 1.5, "смещения: x"); near(g.Points[1].Elevation, 1.0, "смещения: y");
            near(g.Points[2].Offset, -1.0, "уклон: x"); near(g.Points[2].Elevation, 3.0, "уклон: y растёт на уклон·|dx|");
            near(g.Points[3].Offset, 4.0, "заложение: x"); near(g.Points[3].Elevation, 0.0, "заложение: y");
            near(g.Points[4].Offset, 1.0, "угол: x"); near(g.Points[4].Elevation, 5.0, "угол: y");
            near(g.Points[5].Offset, 2.0, "цели не заданы — по выражению x"); near(g.Points[5].Elevation, 3.0, "цели не заданы — по выражению y");

            g = Build(m, new Dictionary<string, double> { { "Top", 6.0 }, { "Back", 7.0 } });
            near(g.Points[5].Offset, 7.0, "цель-смещение"); near(g.Points[5].Elevation, 6.0, "цель-отметка");
            near(g.Points[6].Offset, 5.0, "заложение до цели-отметки: x по фактической высоте");
            check(!ModelValidator.HasErrors(ModelValidator.Validate(m)), "модель с точками без ошибок");

            // ---------- цикл слоёв ----------
            var lm = new SectionModel();
            lm.Targets.Add(new TargetDef { Name = "Top", Kind = TargetKind.Elevation });
            var layers = new LayersStep { OriginE = "1", Height = "0.5", Total = "1.2", Shift = "0.1" };
            layers.Body.Add(new PointStep { Name = "P", Offset = "0", Elevation = "0" });
            layers.Body.Add(new PointStep { Name = "Q", From = "P", Offset = "3", Elevation = "LayerH" });
            layers.Body.Add(new LinkStep { From = "P", To = "Q" });
            lm.Steps.Add(layers);

            g = Build(lm, null);
            check(g.Links.Count == 3, "остаток отдельным слоем: три слоя");
            near(g.Links[1].From.Elevation, 1.5, "низ второго слоя");
            near(g.Links[1].From.Offset, 0.05, "наклон лица: сдвиг второго слоя");
            near(g.Links[2].To.Elevation, 2.2, "верх остатка");

            layers.Remainder = LayerRemainder.Merge;
            g = Build(lm, null);
            check(g.Links.Count == 2, "остаток прибавлен: два слоя");
            near(g.Links[1].To.Elevation, 2.2, "верх объединённого слоя");

            layers.Remainder = LayerRemainder.Skip;
            check(Build(lm, null).Links.Count == 2, "остаток не строится");

            layers.Remainder = LayerRemainder.Thin;
            layers.FirstHeight = "0.2";
            layers.MaxLayers = "2";
            g = Build(lm, null);
            check(g.Links.Count == 2, "не больше заданного числа слоёв");
            near(g.Links[1].From.Elevation, 1.2, "второй слой над тонким первым");

            // Цель внутри слоя — в координатах слоя, а не точки присоединения.
            layers.MaxLayers = null;
            layers.FirstHeight = null;
            ((PointStep)layers.Body[1]).ElevationTarget = "Top";
            g = Build(lm, new Dictionary<string, double> { { "Top", 4.0 } });
            near(g.Links[1].To.Elevation, 4.0, "цель-отметка внутри слоя");

            var decision = new IfStep { Cond = "i <= 1 && isFirst && LayerCount == 3" };
            decision.Then.Add(new PointStep { Name = "F", Offset = "9", Elevation = "0" });
            layers.Body.Add(decision);
            check(Build(lm, null).Points.Count == 7, "разные слои по номеру: решение внутри цикла");

            // ---------- сохранение и проверка ----------
            SectionModel back = ModelJson.FromJson(ModelJson.ToJson(lm));
            check(ModelJson.ToJson(back) == ModelJson.ToJson(lm), "цикл слоёв переживает JSON");
            check(!ModelValidator.HasErrors(ModelValidator.Validate(lm)), "модель со слоями без ошибок");

            ((PointStep)layers.Body[1]).ElevationTarget = "Nope";
            check(ModelValidator.HasErrors(ModelValidator.Validate(lm)), "неизвестная цель точки — ошибка");
        }

        public static void Example(Action<bool, string> check, Action<double, double, string> near)
        {
            SectionModel m = MseSa.Templates.LayerExample.Build();
            check(!ModelValidator.HasErrors(ModelValidator.Validate(m)), "пример слоёв без ошибок");
            GeometryCollector g = Build(m, null);
            near(g.Shapes.Count, 1 + 12 + 6, "фундамент, 12 рядов, 6 слоёв");
            near(g.Links.FindAll(l => l.Codes.Contains("Георешетка")).Count, 5, "георешётки со второго слоя");
        }

        private static GeometryCollector Build(SectionModel m, Dictionary<string, double> targets)
        {
            var sink = new GeometryCollector();
            var options = new RunOptions();
            SectionEngine.Run(m, SectionEngine.CreateScope(m, null, targets, null, options), sink, options);
            return sink;
        }
    }
}

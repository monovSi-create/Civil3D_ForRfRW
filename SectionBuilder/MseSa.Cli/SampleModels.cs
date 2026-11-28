using System.Collections.Generic;
using MseSa.Model;

namespace MseSa.Cli
{
    /// <summary>
    /// Образцовая модель: армогрунтовая стена слоями. Показывает всё, что умеет ядро:
    /// параметры (с перечислением стороны), цели (профиль и граница засыпки), цикл по слоям,
    /// условие «цель задана или считаем по параметрам», коды связей и фигур, правила вдоль коридора.
    /// Редактор будет собирать такие же модели мышью.
    /// </summary>
    internal static class SampleModels
    {
        public static SectionModel LayerWall()
        {
            var m = new SectionModel
            {
                Name = "MseLayerWall",
                Display = "АГС: слои засыпки (пример)",
                Description = "Облицовка, послойная засыпка с георешётками и основание. Высота — по верхнему профилю, ширина — по границе засыпки.",
                Category = "MSE"
            };

            m.Params.Add(new ParamDef
            {
                Name = "Side", Kind = ParamKind.Enum, Default = 0.0, Display = "Сторона",
                Description = "Сторона установки относительно оси",
                Items =
                {
                    new EnumItem { Key = "Right", Display = "Справа", Value = 0 },
                    new EnumItem { Key = "Left", Display = "Слева", Value = 1 }
                }
            });
            m.Params.Add(new ParamDef { Name = "Layers", Kind = ParamKind.Long, Default = 4.0, Display = "Число слоёв (если профиль не задан)", Min = 1, Max = 60, Group = "Засыпка" });
            m.Params.Add(new ParamDef { Name = "LayerStep", Kind = ParamKind.Double, Default = 0.45, Display = "Шаг георешёток, м", Min = 0.05, Group = "Засыпка" });
            m.Params.Add(new ParamDef { Name = "GridLength", Kind = ParamKind.Double, Default = 3.0, Display = "Длина георешёток, м", Min = 0.5, Group = "Засыпка" });
            m.Params.Add(new ParamDef { Name = "FaceThickness", Kind = ParamKind.Double, Default = 0.3, Display = "Толщина облицовки, м", Min = 0.05, Group = "Облицовка" });
            m.Params.Add(new ParamDef { Name = "BaseThickness", Kind = ParamKind.Double, Default = 0.3, Display = "Толщина основания, м", Min = 0.05, Group = "Основание" });
            m.Params.Add(new ParamDef { Name = "DrainStep", Kind = ParamKind.Double, Default = 5.0, Display = "Шаг дренажных выпусков, м", Min = 0.5, Group = "Вдоль оси" });
            m.Params.Add(new ParamDef { Name = "AssemblyName", Kind = ParamKind.String, Default = "Участок", Display = "Имя участка" });

            m.Targets.Add(new TargetDef { Name = "TopProfile", Kind = TargetKind.Elevation, Display = "Верхний профиль", Description = "Отметка верха стены" });
            m.Targets.Add(new TargetDef { Name = "BackBoundary", Kind = TargetKind.Offset, Display = "Граница засыпки", Description = "Тыльная граница армогрунта" });

            m.Steps.Add(new LetStep { Name = "H", Value = "has.TopProfile ? TopProfile : Layers * LayerStep", Comment = "высота стены" });
            m.Steps.Add(new LetStep { Name = "W", Value = "has.BackBoundary ? BackBoundary : FaceThickness + GridLength", Comment = "ширина до тыльной границы" });
            m.Steps.Add(new LetStep { Name = "N", Value = "max(1, ceil(H / LayerStep - 0.000001))", Comment = "число слоёв засыпки" });

            var ground = new GroupStep { Name = "Основание" };
            ground.Body.AddRange(Box("G", "0", "-BaseThickness", "W", "BaseThickness", "Основание"));
            m.Steps.Add(ground);

            var face = new GroupStep { Name = "Облицовка" };
            face.Body.AddRange(Box("F", "0", "0", "FaceThickness", "H", "Облицовка"));
            ((PathStep)face.Body[4]).Edges.Add(new EdgeCodes { Index = 3, Codes = { "Облицовка", "Лицо" } });
            m.Steps.Add(face);

            var fill = new GroupStep { Name = "Засыпка" };
            var layers = new RepeatStep { Var = "i", Count = "N", Comment = "по слою на шаг георешёток" };
            layers.Body.Add(new LetStep { Name = "top", Value = "min((i + 1) * LayerStep, H)" });
            layers.Body.AddRange(Box("S", "FaceThickness", "i * LayerStep", "W - FaceThickness", "top - i * LayerStep", "Засыпка"));

            var grid = new IfStep { Cond = "(i + 1) * LayerStep <= H + 0.000001", Comment = "георешётка поверх полного слоя" };
            grid.Then.Add(new PointStep { Name = "GA", Offset = "FaceThickness", Elevation = "top" });
            grid.Then.Add(new PointStep { Name = "GB", Offset = "W", Elevation = "top" });
            grid.Then.Add(new LinkStep { From = "GA", To = "GB", Codes = { "Георешётка" } });
            layers.Body.Add(grid);
            fill.Body.Add(layers);
            m.Steps.Add(fill);

            m.Rules.Add(new LevelCrossingsRule
            {
                Target = "TopProfile", BaseHeight = "LayerStep", StepHeight = "LayerStep", Count = "60",
                Description = "скачок засыпки"
            });
            m.Rules.Add(new PeriodicRule { Step = "DrainStep", Offset = "0", Description = "доп.сечения дренажа" });
            return m;
        }

        // Прямоугольник из четырёх точек и замкнутой цепочки с фигурой.
        private static List<Step> Box(string prefix, string o0, string e0, string w, string h, string code)
        {
            string a = prefix + "A", b = prefix + "B", c = prefix + "C", d = prefix + "D";
            return new List<Step>
            {
                new PointStep { Name = a, Offset = o0, Elevation = e0 },
                new PointStep { Name = b, Offset = "(" + o0 + ") + (" + w + ")", Elevation = e0 },
                new PointStep { Name = c, Offset = "(" + o0 + ") + (" + w + ")", Elevation = "(" + e0 + ") + (" + h + ")" },
                new PointStep { Name = d, Offset = o0, Elevation = "(" + e0 + ") + (" + h + ")" },
                new PathStep
                {
                    Points = { a, b, c, d }, Closed = true,
                    LinkCodes = { code }, ShapeCodes = { code }
                }
            };
        }
    }
}

using MseSa.Model;

namespace MseSa.Templates
{
    /// <summary>
    /// Образец для блок-схемы: фундамент, ряды блоков и слои насыпи, собранные из элементов (точка,
    /// фигура, решение) и двух циклов слоёв. Им начинают, когда хотят посмотреть, как устроено построение.
    /// </summary>
    public static class LayerExample
    {
        public static SectionModel Build()
        {
            var m = new SectionModel { Name = "MseLayers", Display = "АГС: слои насыпи" };

            m.Params.Add(new ParamDef
            {
                Name = "Side", Kind = ParamKind.Enum, Default = 0.0, Display = "Сторона",
                Items = { new EnumItem { Key = "Right", Display = "Справа", Value = 0 }, new EnumItem { Key = "Left", Display = "Слева", Value = 1 } }
            });
            m.Params.Add(Number("WallHeight", 3.0, "Высота стены без профиля, м"));
            m.Params.Add(Number("BlockHeight", 0.25, "Высота блока, м"));
            m.Params.Add(Number("BlockWidth", 0.3, "Ширина блока, м"));
            m.Params.Add(Number("Batter", 0.04, "Наклон лица: сдвиг на 1 м высоты"));
            m.Params.Add(Number("LayerStep", 0.5, "Шаг слоёв насыпи, м"));
            m.Params.Add(Number("GridLength", 3.0, "Длина георешёток, м"));

            m.Targets.Add(new TargetDef { Name = "TopProfile", Kind = TargetKind.Elevation, Display = "Верхний профиль" });
            m.Targets.Add(new TargetDef { Name = "BackBoundary", Kind = TargetKind.Offset, Display = "Тыльная граница засыпки" });

            m.Steps.Add(new LetStep { Name = "H", Value = "has.TopProfile ? TopProfile : WallHeight", Comment = "высота стены" });

            var found = new GroupStep { Name = "Фундамент", OriginO = "0", OriginE = "0" };
            found.Body.Add(Point("F1", null, "-0.1", "-0.3"));
            found.Body.Add(Point("F2", "F1", "BlockWidth + 0.2", "0"));
            found.Body.Add(Point("F3", "F2", "0", "0.3"));
            found.Body.Add(Point("F4", "F1", "0", "0.3"));
            found.Body.Add(Shape("Бетон фундамента", "F1", "F2", "F3", "F4"));
            m.Steps.Add(found);

            var rows = new LayersStep { Name = "Ряды облицовки", Var = "r", Height = "BlockHeight", Total = "H", Shift = "Batter" };
            rows.Body.Add(Point("B1", null, "0", "0"));
            rows.Body.Add(Point("B2", "B1", "BlockWidth", "0"));
            rows.Body.Add(Point("B3", "B2", "0", "LayerH"));
            rows.Body.Add(Point("B4", "B1", "0", "LayerH"));
            rows.Body.Add(Shape("Облицовочный блок", "B1", "B2", "B3", "B4"));
            m.Steps.Add(rows);

            var soil = new LayersStep { Name = "Слои насыпи", Var = "i", OriginO = "BlockWidth", Height = "LayerStep", Total = "H", Shift = "Batter" };
            soil.Body.Add(Point("S1", null, "0", "0"));
            PointStep s2 = Point("S2", "S1", "GridLength + 1", "0");
            s2.OffsetTarget = "BackBoundary";
            soil.Body.Add(s2);
            soil.Body.Add(Point("S3", "S2", "0", "LayerH"));
            soil.Body.Add(Point("S4", "S1", "Batter * LayerH", "LayerH"));
            soil.Body.Add(Shape("Дренирующий грунт", "S1", "S2", "S3", "S4"));

            var grid = new IfStep { Cond = "i > 1", Comment = "под нижним слоем георешётки нет" };
            grid.Then.Add(Point("G1", "S1", "0", "0"));
            grid.Then.Add(Point("G2", "G1", "GridLength", "0"));
            grid.Then.Add(new LinkStep { From = "G1", To = "G2", Codes = { "Георешетка" } });
            soil.Body.Add(grid);
            m.Steps.Add(soil);

            m.Rules.Add(new LevelCrossingsRule
            {
                Target = "TopProfile", BaseHeight = "LayerStep", StepHeight = "LayerStep", Count = "60",
                Description = "скачок засыпки"
            });

            return m;
        }

        private static ParamDef Number(string name, double value, string display)
        {
            return new ParamDef { Name = name, Default = value, Display = display };
        }

        private static PointStep Point(string name, string from, string o, string e)
        {
            return new PointStep { Name = name, From = from, Offset = o, Elevation = e };
        }

        private static PathStep Shape(string code, params string[] points)
        {
            var p = new PathStep { Closed = true, ShapeCodes = { code } };
            p.Points.AddRange(points);
            return p;
        }
    }
}

using System.Globalization;
using MseSa.Model;

namespace MseSa.Templates
{
    /// <summary>
    /// Эталонная конструкция: стена МБ1 из элементов блок-схемы. Геометрия, коды и правила перенесены
    /// из <c>MB1_Typical.vb</c>; начало координат — ось раскладки блоков, как у подсборки на VB.NET.
    /// Что перенесено не один к одному — в SectionBuilder/DESIGN.md.
    /// </summary>
    public static class Mb1Example
    {
        // Коды материалов и служебные коды подсчёта (QtyCodes.vb).
        private const string Quantity = "quantity";
        private const string QuantityLength = "quantityLength";
        private const string Soil = "Дренирующий грунт";
        private const string Drain = "Щебень дренажной призмы";
        private const string Geotextile = "Геотекстиль";
        private const string Membrane = "Геомембрана";
        private const string SoilTop = "Верх дренирующего грунта";
        private const string Concrete = "Бетон фундамента";
        private const string Preparation = "Цементная подготовка";
        private const string Waterproofing = "Гидроизоляция фундамента";

        private const string All = "(RE580 + RE570 + RE560 + RE540 + RE520)";
        private const string SoilLevel = "level_{lvl}";

        // Размеры блока МБ1 (константы подсборки). PX, PY — низ армогрунта у тыла блока.
        private const string PX = "(cutL + baseL2 + baseL1 + toothL)";
        private const string PY = "(0 - toothH)";

        public static SectionModel Build()
        {
            var m = new SectionModel
            {
                Name = "MseMB1", Display = "АГС МБ1",
                Description = "Армогрунтовая стена с облицовкой МБ1, пристеночным дренажом и фундаментом"
            };

            Parameters(m);
            Targets(m);
            Variables(m);
            m.Steps.Add(Foundation());
            m.Steps.Add(Leveling());
            m.Steps.Add(Blocks());
            m.Steps.Add(LowerLayer());
            m.Steps.Add(Layers());
            Rules(m);
            return m;
        }

        private static void Parameters(SectionModel m)
        {
            m.Params.Add(new ParamDef
            {
                Name = "Side", Kind = ParamKind.Enum, Default = 0.0, Display = "Сторона",
                Items = { new EnumItem { Key = "Right", Display = "Справа", Value = 0 }, new EnumItem { Key = "Left", Display = "Слева", Value = 1 } }
            });

            const string grids = "Георешётки";
            Num(m, "GridLength", 3, "Длина георешеток", grids);
            Num(m, "LayerStep", 0.5, "Шаг георешеток", grids);
            Num(m, "BaseLayer", 0.25, "Отступ первого слоя георешетки", grids);
            Int(m, "RE580", 0, "Кол-во RE580", grids);
            Int(m, "RE570", 0, "Кол-во RE570", grids);
            Int(m, "RE560", 0, "Кол-во RE560", grids);
            Int(m, "RE540", 0, "Кол-во RE540", grids);
            Int(m, "RE520", 6, "Кол-во RE520", grids);

            const string dual = "Двойное армирование";
            Flag(m, "DualReinf", false, "Двойное армирование", dual);
            Int(m, "DualLow", 0, "Нижних рядов блоков", dual);
            Int(m, "DualUp", 0, "Верхних рядов блоков", dual);
            Flag(m, "DualToMiddle", false, "Выпуск георешетки из середины блока", dual);

            const string zones = "Разная глубина армирования";
            Flag(m, "Zones", false, "Разная глубина армирования", zones);
            Int(m, "Zone1Rows", 3, "Зона 1: рядов георешеток", zones);
            Num(m, "Zone1Length", 3, "Зона 1: длина георешеток", zones);
            Int(m, "Zone2Rows", 6, "Зона 2: рядов георешеток", zones);
            Num(m, "Zone2Length", 3, "Зона 2: длина георешеток", zones);
            Num(m, "Zone3Length", 3, "Зона 3: длина георешеток", zones);

            const string drain = "Дренаж";
            Num(m, "DrainSlope", 1.5, "Заложение дренажных призм", drain);
            Num(m, "DrainWidth", 0.3, "Ширина дренажных призм", drain);
            Int(m, "DrainStart", 1, "Отступ первого слоя дренажа", drain);
            Num(m, "Overlap", 0.3, "Перехлест геотекстиля", drain);
            Flag(m, "BaseGeotextile", true, "Геотекстиль в основании", drain);
            Num(m, "PipeSlope", 0.05, "Уклон дренажной трубы", drain);
            Num(m, "PipeStep", 5, "Шаг дренажных выпусков", drain);
            Num(m, "PipeDiameter", 0.16, "Диаметр дренажной трубы", drain);

            const string blocks = "Облицовка и фундамент";
            Num(m, "BlocksDeltaH", 0, "Зазор между рядами блоков", blocks);
            Num(m, "BlockLength", 1.405, "Длина блока", blocks);
            Num(m, "PrepThickness", 0.02, "Толщина подготовки", blocks);
            Num(m, "FoundationWidth", 0.8, "Ширина фундамента", blocks);
            Num(m, "FoundationHeight", 0.3, "Высота фундамента", blocks);
        }

        private static void Targets(SectionModel m)
        {
            Target(m, "DesignProf", TargetKind.Elevation, "Проектный профиль");
            Target(m, "blocksTop", TargetKind.Elevation, "Профиль облицовочных блоков");
            Target(m, "BackBoundary", TargetKind.Offset, "Граница засыпки");
            Target(m, "BackProf", TargetKind.Elevation, "Профиль тыльной стороны");
            Target(m, "FrontProf", TargetKind.Elevation, "Профиль лицевой стороны");
        }

        private static void Variables(SectionModel m)
        {
            var g = new GroupStep { Name = "Расчёт" };

            // блок МБ1
            Let(g, "baseL1", "0.165");
            Let(g, "baseL2", "0.135");
            Let(g, "toothH", "0.05");
            Let(g, "toothL", "0.02");
            Let(g, "cutL", "0.03");
            Let(g, "faceH", "0.44");
            m.Steps.AddRange(g.Body);       // переменные нужны всей схеме — объявляются в корне
            g.Body.Clear();

            Let(m, "all", All);
            Let(m, "H", "has.DesignProf ? DesignProf : BaseLayer + all * LayerStep + 0.1 - (DualReinf ? LayerStep * (DualLow + DualUp) : 0)",
                "высота стены");
            Let(m, "BlockStep", "0.5 + BlocksDeltaH");
            Let(m, "slice", "BlockLength / 2", "скачок ряда — на границе полублока");
            Let(m, "rowsH", "has.DesignProf ? at(DesignProf, regionStart + (floor(distFromStart / slice) + 0.5) * slice) : H",
                "высота в середине полублока");
            Let(m, "rows", "max(0, has.blocksTop ? round(blocksTop / BlockStep) : floor(rowsH / BlockStep + 0.001))",
                "число рядов блоков");

            Let(m, "Htop", "has.FrontProf ? FrontProf : H", "верх засыпки у лица");
            Let(m, "lowN", "DualReinf ? DualLow : 0");
            Let(m, "upN", "DualReinf ? DualUp : 0");
            Let(m, "layers",
                "all > rows && rows < lowN ? rows * 2 : " +
                "all > rows && rows < all - upN * 2 - lowN ? rows + lowN : " +
                "all > rows ? rows + lowN + (rows - (all - upN * 2 - lowN)) : all",
                "слоёв не выше облицовки");
            Let(m, "N", "max(layers, 1)");

            Let(m, "maxLength",
                "!Zones ? GridLength : max(Zone3Length, Zone1Rows > 0 ? Zone1Length : 0, Zone2Rows > 0 ? Zone2Length : 0)");
            Let(m, "reach", "maxLength + 1", "ширина засыпки без цели");

            Let(m, "zone", "0", "высота, занятая слоями с георешётками");
            var sum = new RepeatStep { Var = "k", From = "1", Count = "N" };
            sum.Body.Add(new LetStep { Name = "zone", Value = "zone + (k >= N ? LayerStep : " + StepOf("k", "all") + ")" });
            m.Steps.Add(sum);
        }

        // Шаг между георешётками k и k+1: двойное армирование снизу и сверху (как в wallCreate).
        private static string StepOf(string k, string all)
        {
            return "(DualReinf && " + k + " == DualLow * 2 && DualToMiddle ? LayerStep - BaseLayer : " +
                   "DualReinf && " + k + " == " + all + " - DualUp * 2 && DualUp > 0 ? LayerStep - BaseLayer : " +
                   "DualReinf && (" + k + " < DualLow * 2 || " + k + " > " + all + " - DualUp * 2) ? LayerStep / 2 : LayerStep)";
        }

        // ------------------------------------------------------------------
        //  Фундамент, подготовка, гидроизоляция, засыпка у фундамента
        // ------------------------------------------------------------------
        private static GroupStep Foundation()
        {
            var g = new GroupStep { Name = "Фундамент" };

            Let(g, "ix", "(baseL1 + baseL2 + toothL + cutL) / 2 - toothL / 2", "ось раскладки фундамента");

            Point(g, "F1", "ix - cos(atan(toothL / toothH)) * PrepThickness", "0 - PrepThickness");
            Point(g, "F2", "F1.o - (FoundationWidth / 2 - toothL / 2)", "F1.e");
            Point(g, "F3", "F2.o", "F2.e - (FoundationHeight + toothH)");
            Point(g, "F4", "F3.o + FoundationWidth", "F3.e");
            Point(g, "F5", "F4.o", "F4.e + FoundationHeight");
            Point(g, "F6", "F1.o + toothL", "F5.e");
            Point(g, "FA", "F3.o + FoundationWidth / 2", "F3.e", "Ось фундамента", QuantityLength);
            Contour(g, new[] { "F1", "F2", "F3", "F4", "F5", "F6" }, Concrete, Concrete, Quantity);

            Point(g, "P7", "F2.o", "F2.e + PrepThickness");
            Point(g, "P8", "ix", "0");
            Point(g, "P9", "ix + toothL", "0 - toothH");
            Point(g, "P10", "F4.o", "F5.e + PrepThickness");
            Contour(g, new[] { "F2", "P7", "P8", "P9", "P10", "F5", "F6", "F1" }, Preparation, Preparation, Quantity);

            Point(g, "W1", "F3.o - 0.001", "F3.e", Waterproofing + "1");
            Point(g, "W2", "P7.o", "P7.e");
            Point(g, "W3", "P8.o - (cutL + baseL2)", "P8.e");
            Point(g, "W4", "F4.o + 0.001", "F4.e", Waterproofing + "2");
            Point(g, "W5", "P10.o", "P10.e");
            Point(g, "W6", "P9.o + baseL1", "P9.e");
            Chain(g, new[] { "W1", "W2", "W3" }, Waterproofing, Quantity);
            Chain(g, new[] { "W4", "W5", "W6" }, Waterproofing, Quantity);

            Point(g, "U1", "F4.o", "F4.e");
            Point(g, "U2", "P10.o", "P10.e");
            Boundary(Point(g, "U3", PX + " + reach", "P10.e"));
            Boundary(Point(g, "U4", PX + " + reach", "F4.e"));
            PathStep fill = Contour(g, new[] { "U1", "U2", "U3", "U4" }, Soil, Soil, Quantity);
            fill.Edges.Add(Edge(1));

            var under = new IfStep { Cond = "BaseGeotextile", Comment = "геотекстиль в основании" };
            Boundary(Point(under.Then, "T1", PX + " + reach", "F4.e"));
            Point(under.Then, "T2", "F4.o - 0.001", "F4.e", QuantityLength);
            Point(under.Then, "T3", "P10.o", "P10.e");
            Point(under.Then, "T4", "W6.o", "W6.e");
            Point(under.Then, "T5", "T4.o + 0.001", "T4.e + BaseLayer");
            Point(under.Then, "T6", "T5.o + Overlap", "T5.e");
            Chain(under.Then, new[] { "T1", "T2", "T3", "T4", "T5", "T6" }, Geotextile, Quantity);
            g.Body.Add(under);

            Point(g, "V1", "F3.o - 0.1", "F3.e");
            Point(g, "V2", "F4.o + 0.1", "F4.e");
            Chain(g, new[] { "V1", "V2" }, "Полиэтиленовая пленка", Quantity);
            return g;
        }

        // ------------------------------------------------------------------
        //  Облицовка
        // ------------------------------------------------------------------
        private static GroupStep Leveling()
        {
            var g = new GroupStep { Name = "Выравнивающая лента" };
            Let(g, "low", "rows * BlockStep");
            Let(g, "top", "max(H, low)");

            Point(g, "L1", "cutL", "low", "Низ выравнивающего слоя");
            Point(g, "L2", "cutL", "top", "Верх выравнивающего слоя");
            Point(g, "L3", "cutL + baseL1 + baseL2 + toothL", "top");
            Point(g, "L4", "cutL + baseL2", "low");
            Point(g, "L5", "L4.o + toothL", "low - toothH");
            Point(g, "L6", "L5.o + baseL1", "L5.e");
            Contour(g, new[] { "L1", "L2", "L3", "L6", "L5", "L4" }, null, "Выравнивающая лента", Quantity);
            return g;
        }

        private static LayersStep Blocks()
        {
            var rows = new LayersStep { Name = "Ряды облицовки", Var = "r", Height = "BlockStep", Total = "rows * BlockStep" };
            var b = rows.Body;

            Point(b, "B1", "cutL + baseL2", "0", "Точка раскладки облицовочных блоков");
            Point(b, "B2", "B1.o - baseL2", "0");
            Point(b, "B3", "B2.o - cutL", "B2.e + cutL");
            Point(b, "B4", "B3.o", "B3.e + faceH");
            Point(b, "B5", "B4.o + cutL", "B4.e + cutL");
            Point(b, "B6", "B5.o + baseL2", "B5.e");
            Point(b, "B7", "B6.o + toothL", "B6.e - toothH");
            Point(b, "B8", "B7.o + baseL1", "B7.e");
            Point(b, "B9", "B8.o", "B8.e - 0.5");
            Point(b, "B10", "B9.o - baseL1", "B9.e");

            PathStep block = Contour(b, new[] { "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B9", "B10" },
                                     null, "Облицовочный блок МБ1", Quantity);
            for (int k = 4; k <= 6; k++) block.Edges.Add(Edge(k, "Верхняя грань облицовочного блока"));

            // звено для площади облицовки
            Point(b, "FL1", "0", "0", QuantityLength);
            Point(b, "FL2", "0.001", "cutL * 2 + faceH");
            Chain(b, new[] { "FL1", "FL2" }, "Лицевая грань облицовочного блока", Quantity);
            return rows;
        }

        // ------------------------------------------------------------------
        //  Армогрунт
        // ------------------------------------------------------------------
        private static GroupStep LowerLayer()
        {
            var g = new GroupStep { Name = "Нижний слой", OriginO = PX, OriginE = PY };
            Point(g, "A1", "0", "0");
            Point(g, "A2", "0", "BaseLayer");
            Boundary(Point(g, "A3", "reach", "BaseLayer"));
            Boundary(Point(g, "A4", "reach", "0"));
            PathStep s = Contour(g, new[] { "A1", "A2", "A3", "A4" }, Soil, Soil, Quantity, "level_1");
            s.Edges.Add(Edge(1));
            s.Edges.Add(Edge(3, "Низ дренирующего грунта"));
            return g;
        }

        private static LayersStep Layers()
        {
            var layers = new LayersStep
            {
                Name = "Слои насыпи", Var = "i", OriginO = PX, OriginE = PY + " + BaseLayer",
                Height = "i >= N ? LayerStep : " + StepOf("i", "all"),
                Total = "max(zone, Htop - (" + PY + " + BaseLayer))"
            };

            var b = layers.Body;
            Let(b, "Y", PY + " + BaseLayer + LayerZ", "отметка низа слоя");
            Let(b, "hs", "min(LayerH, Htop - Y)", "засыпка не выше своей цели");
            Let(b, "lvl", "min(i, N) + 1", "ярус для подсчёта");
            Let(b, "drain", "min(i, N) > DrainStart", "слой с пристеночным дренажом");
            Let(b, "cap", "i >= N && Htop - Y <= LayerStep + 0.000001", "самый верхний слой");
            Let(b, "backE", "cap && has.BackProf && BackProf >= Y ? BackProf - Y : hs", "верх засыпки с тыла");

            var fill = new IfStep { Cond = "hs > 0.001", Comment = "слой ниже верха засыпки" };
            var kind = new IfStep { Cond = "drain", Comment = "с дренажом" };
            DrainLayer(kind.Then);
            PlainLayer(kind.Else);
            fill.Then.Add(kind);
            b.Add(fill);

            var grid = new IfStep { Cond = "i <= N && i <= all", Comment = "георешётка по низу слоя" };
            Let(grid.Then, "len",
                "!Zones ? GridLength : i <= Zone1Rows ? Zone1Length : i <= Zone1Rows + Zone2Rows ? Zone2Length : Zone3Length");
            Let(grid.Then, "mark",
                "i <= RE580 ? 'RE580' : i <= RE580 + RE570 ? 'RE570' : i <= RE580 + RE570 + RE560 ? 'RE560' : " +
                "i <= RE580 + RE570 + RE560 + RE540 ? 'RE540' : 'RE520'", "марка по номеру ряда");
            Point(grid.Then, "GA", "0", "0", "Георешетка {mark}_лицевая", QuantityLength, "level_{i}");
            Point(grid.Then, "GB", "len", "0", "Георешетка {mark}_тыльная");
            grid.Then.Add(new LinkStep { From = "GA", To = "GB", Codes = { "Георешетка {mark}", Quantity, "level_{i}" } });
            b.Add(grid);
            return layers;
        }

        // createNonDrenageLayer и createLastNonDrenageLayer
        private static void PlainLayer(System.Collections.Generic.List<Step> b)
        {
            Point(b, "S1", "0", "0");
            Point(b, "S2", "0", "hs", "{cap ? 'Засыпка по лицевой стороне' : ''}");
            Boundary(Point(b, "S3", "reach", "backE", "{cap ? 'Засыпка по тыльной стороне' : ''}"));
            Boundary(Point(b, "S4", "reach", "0"));
            PathStep soil = Contour(b, new[] { "S1", "S2", "S3", "S4" }, Soil, Soil, Quantity, SoilLevel);
            soil.Edges.Add(Edge(1, "{cap ? '" + SoilTop + "' : ''}"));
            soil.Edges.Add(Edge(3));

            Point(b, "G1", "Overlap", "0");
            Point(b, "G2", "0", "0", QuantityLength, SoilLevel);
            Point(b, "G3", "0.001", "hs");
            Point(b, "G4", "Overlap + (!cap && i >= DrainStart && layers > DrainStart ? DrainWidth : 0)", "hs");
            Chain(b, new[] { "G1", "G2", "G3", "G4" }, Geotextile, Quantity, SoilLevel);
        }

        // createDrenageLayer и createLastDrenageLayer
        private static void DrainLayer(System.Collections.Generic.List<Step> b)
        {
            Let(b, "dOff", "hs * DrainSlope");
            Let(b, "first", "i == DrainStart + 1", "нижний слой дренажа");

            Point(b, "D1", "0", "0");
            Point(b, "D2", "0", "hs", "{cap ? 'Пристеночный дренаж верх по лицевой грани' : ''}");
            Point(b, "D3", "DrainWidth + dOff", "hs", "{cap ? 'Пристеночный дренаж верх по засыпке' : ''}");
            Point(b, "D4", "DrainWidth", "0", "{cap ? 'Пристеночный дренаж низ по засыпке' : ''}");
            PathStep gravel = Contour(b, new[] { "D1", "D2", "D3", "D4" }, Drain, Drain, Quantity, SoilLevel);
            gravel.Edges.Add(Edge(1, "{cap ? 'Верх дренажа' : '" + Drain + "'}"));

            Point(b, "E1", "D4.o", "D4.e");
            Point(b, "E2", "D3.o", "D3.e", "{cap ? 'Засыпка по лицевой стороне' : ''}");
            Boundary(Point(b, "E3", "reach", "backE", "{cap ? 'Засыпка по тыльной стороне' : ''}"));
            Boundary(Point(b, "E4", "reach", "0"));
            PathStep soil = Contour(b, new[] { "E1", "E2", "E3", "E4" }, null, Soil, Quantity, SoilLevel);
            soil.Edges.Add(Edge(1, "{cap ? '" + SoilTop + "' : ''}"));
            soil.Edges.Add(Edge(2, Soil));

            Point(b, "G1", "E1.o + Overlap + (first ? 0 : cap ? LayerStep * DrainSlope : dOff)", "0");
            Point(b, "G2", "E1.o", "E1.e", QuantityLength, SoilLevel);
            Point(b, "G3", "E2.o", "E2.e");
            Point(b, "G4", "E2.o + Overlap", "E2.e");
            Chain(b, new[] { "G1", "G2", "G3", "G4" }, Geotextile, Quantity, SoilLevel);

            var bottom = new IfStep { Cond = "first && !cap", Comment = "труба и геомембрана у основания дренажа" };
            Pipe(bottom.Then);
            b.Add(bottom);
        }

        private static void Pipe(System.Collections.Generic.List<Step> b)
        {
            Point(b, "PC", "PipeDiameter / 2 + 0.05",
                  "abs(PipeStep / 2 - mod(distFromStart, PipeStep)) * PipeSlope + PipeDiameter / 2",
                  "Ось дренажной трубы", Quantity, SoilLevel);

            var ring = new string[12];
            for (int k = 0; k < ring.Length; k++)
            {
                ring[k] = "R" + k.ToString(CultureInfo.InvariantCulture);
                PointStep p = Point(b, ring[k], (k * 30).ToString(CultureInfo.InvariantCulture), "PipeDiameter / 2");
                p.From = "PC";
                p.Mode = PointMode.Angle;
                if (k == 9) p.Codes.Add("Низ дренажной трубы");
            }

            Contour(b, ring, null, "Дренажная труба");

            Point(b, "M1", "0.001", "0.3");
            Point(b, "M2", "0", "0", QuantityLength, SoilLevel);
            Point(b, "M3", "DrainWidth", "0");
            Point(b, "M4", "DrainWidth + hs * DrainSlope", "hs");
            Chain(b, new[] { "M1", "M2", "M3", "M4" }, Membrane, Quantity, SoilLevel);
        }

        // ------------------------------------------------------------------
        //  Дополнительные сечения
        // ------------------------------------------------------------------
        private static void Rules(SectionModel m)
        {
            m.Rules.Add(new LevelCrossingsRule
            {
                Target = "DesignProf", BaseHeight = "0.5 + BlocksDeltaH", StepHeight = "0.5 + BlocksDeltaH",
                Count = "60", Snap = "BlockLength / 2", When = "!has.blocksTop", Description = "скачок облицовки"
            });
            m.Rules.Add(new ProfileBreaksRule { Target = "blocksTop", Description = "доп.сечения облицовочных блоков" });
            m.Rules.Add(new LevelCrossingsRule
            {
                Target = "DesignProf", BaseHeight = "BaseLayer - 0.05", StepHeight = StepOf("i", All),
                Count = All, Description = "скачок засыпки"
            });
            m.Rules.Add(new PeriodicRule { Step = "PipeStep / 2", Description = "доп.сечения дренажной трубы" });
        }

        // ------------------------------------------------------------------
        //  Мелочи
        // ------------------------------------------------------------------
        private static void Num(SectionModel m, string name, double value, string display, string group)
        {
            m.Params.Add(new ParamDef { Name = name, Default = value, Display = display, Group = group });
        }

        private static void Int(SectionModel m, string name, int value, string display, string group)
        {
            m.Params.Add(new ParamDef { Name = name, Kind = ParamKind.Long, Default = (double)value, Display = display, Group = group, Min = 0 });
        }

        private static void Flag(SectionModel m, string name, bool value, string display, string group)
        {
            m.Params.Add(new ParamDef { Name = name, Kind = ParamKind.Bool, Default = value, Display = display, Group = group });
        }

        private static void Target(SectionModel m, string name, TargetKind kind, string display)
        {
            m.Targets.Add(new TargetDef { Name = name, Kind = kind, Display = display });
        }

        private static void Let(SectionModel m, string name, string value, string comment = null)
        {
            m.Steps.Add(new LetStep { Name = name, Value = value, Comment = comment });
        }

        private static void Let(GroupStep g, string name, string value, string comment = null)
        {
            Let(g.Body, name, value, comment);
        }

        private static void Let(System.Collections.Generic.List<Step> steps, string name, string value, string comment = null)
        {
            steps.Add(new LetStep { Name = name, Value = value, Comment = comment });
        }

        private static PointStep Point(GroupStep g, string name, string o, string e, params string[] codes)
        {
            return Point(g.Body, name, o, e, codes);
        }

        private static PointStep Point(System.Collections.Generic.List<Step> steps, string name, string o, string e, params string[] codes)
        {
            var p = new PointStep { Name = name, Offset = o, Elevation = e };
            p.Codes.AddRange(codes);
            steps.Add(p);
            return p;
        }

        // Тыльный край засыпки: цель «Граница засыпки», без неё — по выражению точки.
        private static void Boundary(PointStep p)
        {
            p.OffsetTarget = "BackBoundary";
        }

        private static PathStep Contour(GroupStep g, string[] points, string linkCode, params string[] shapeCodes)
        {
            return Contour(g.Body, points, linkCode, shapeCodes);
        }

        private static PathStep Contour(System.Collections.Generic.List<Step> steps, string[] points, string linkCode,
                                        params string[] shapeCodes)
        {
            var p = new PathStep { Closed = true };
            p.Points.AddRange(points);
            if (linkCode != null) p.LinkCodes.Add(linkCode);
            p.ShapeCodes.AddRange(shapeCodes);
            steps.Add(p);
            return p;
        }

        private static void Chain(GroupStep g, string[] points, params string[] codes)
        {
            Chain(g.Body, points, codes);
        }

        private static void Chain(System.Collections.Generic.List<Step> steps, string[] points, params string[] codes)
        {
            var p = new PathStep();
            p.Points.AddRange(points);
            p.LinkCodes.AddRange(codes);
            steps.Add(p);
        }

        private static EdgeCodes Edge(int index, params string[] codes)
        {
            var e = new EdgeCodes { Index = index };
            e.Codes.AddRange(codes);
            return e;
        }
    }
}

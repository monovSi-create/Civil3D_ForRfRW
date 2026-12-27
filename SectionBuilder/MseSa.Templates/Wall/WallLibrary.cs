using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Model;
using MseSa.Templates.BuiltIn;
using static MseSa.Templates.BuiltIn.B;

namespace MseSa.Templates.Wall
{
    /// <summary>
    /// Встроенные детали по узлам и готовые конструкции. Детали TW1 перенесены из заготовок (FrameAndFacing,
    /// BaseCourses, ReinforcementAndFill) в свою систему координат: где они стоят, теперь решает сборщик.
    /// Простые детали заданы таблицами — их можно взять за основу своей.
    /// </summary>
    public static class WallLibrary
    {
        public static List<WallPart> All()
        {
            var l = new List<WallPart>
            {
                FacingTw1(), FacingRect(),
                CapMonolith(), CapLeveling(),
                FoundationTw1(), FoundationRect(),
                BaseTw1(), BaseStepped(), BaseRect(),
                FillDrain(), FillSimple(),
                GridStraight(), GridWrap()
            };
            foreach (WallPart p in l) p.BuiltIn = true;
            return l;
        }

        public static List<WallPart> OfKind(PartKind k) { return All().Where(p => p.Kind == k).ToList(); }

        public static WallPart Find(string id) { return All().FirstOrDefault(p => p.Id == id); }

        /// <summary>
        /// Встроенные детали конструкции заменить нынешними из библиотеки: исправление встроенной детали должно
        /// доходить и до сохранённых конструкций. Свои детали пользователя не трогаются — они хранятся как есть.
        /// Возвращает число обновлённых.
        /// </summary>
        public static int RefreshBuiltIns(WallDesign d)
        {
            int n = 0;
            foreach (PartKind k in d.Parts.Keys.ToList())
            {
                WallPart p = d.Parts[k];
                if (!p.BuiltIn) continue;
                WallPart fresh = Find(p.Id);
                if (fresh == null || WallPartJson.ToJson(fresh) == WallPartJson.ToJson(p)) continue;
                d.Parts[k] = fresh;
                n++;
            }

            return n;
        }

        // ------------------------------------------------------------------
        //  ГОТОВЫЕ КОНСТРУКЦИИ
        // ------------------------------------------------------------------

        /// <summary>Стена TW1, как её строит TW1_Typical.vb: блоки, выравнивающий слой, фундамент, подушка, дренаж.</summary>
        public static WallDesign Tw1Design()
        {
            var d = new WallDesign
            {
                Name = "MseTw1Wall",
                Display = "АГС TW1: стена с дренажом",
                Description = "Армогрунтовая стена с облицовкой TW1: слои георешёток, дренирующая засыпка, пристеночный дренаж, фундамент и щебёночная подушка."
            };
            d.Set(PartKind.Facing, Find("wall.facing.tw1"));
            d.Set(PartKind.Cap, Find("wall.cap.leveling"));
            d.Set(PartKind.Foundation, Find("wall.found.tw1"));
            d.Set(PartKind.Base, Find("wall.base.tw1"));
            d.Set(PartKind.Fill, Find("wall.fill.drain"));
            d.Set(PartKind.Geogrid, Find("wall.grid.straight"));
            d.Grades.Add(new GradeDef { Name = "RE560", Count = 60 });
            d.Values["WallHeight"] = 2.0;
            return d;
        }

        /// <summary>Простая стена из прямоугольных блоков с омоноличиванием: основа для своих деталей.</summary>
        public static WallDesign SimpleDesign()
        {
            var d = new WallDesign
            {
                Name = "MseBlockWall",
                Display = "АГС из блоков с омоноличиванием",
                Description = "Армогрунтовая стена из прямоугольных блоков, монолитное омоноличивание по верхнему блоку, засыпка слоями, георешётки."
            };
            d.Set(PartKind.Facing, Find("wall.facing.rect"));
            d.Set(PartKind.Cap, Find("wall.cap.monolith"));
            d.Set(PartKind.Foundation, Find("wall.found.rect"));
            d.Set(PartKind.Base, Find("wall.base.rect"));
            d.Set(PartKind.Fill, Find("wall.fill.simple"));
            d.Set(PartKind.Geogrid, Find("wall.grid.straight"));
            d.Grades.Add(new GradeDef { Name = "Георешётка", Count = 60 });
            return d;
        }

        // ------------------------------------------------------------------
        //  ОБЛИЦОВКА
        // ------------------------------------------------------------------

        /// <summary>Блок TW1: нижний ряд — 12 точек, остальные — 16 (createBlock/createLowerBlock).</summary>
        private static WallPart FacingTw1()
        {
            var p = New("wall.facing.tw1", PartKind.Facing, "Блоки TW1",
                        "Облицовочные блоки TW1 150×214 мм со сдвигом ряда 10.459 мм; нижний ряд — свой профиль.");
            p.Dims["Height"] = "0.15";
            p.Dims["Width"] = "0.214";
            p.Dims["Setback"] = "0.010459";
            p.Dims["Back"] = "BW - 0.01";

            List<Step> s = p.Body.Steps;
            s.Add(Let("f", "0.01", "фаска"));
            string[] faceCodes = { "TW1" };

            IfStep bottom = If("isBottom", "нижний ряд — 12 точек");
            bottom.Then.Add(P("A1", "f", "0"));
            bottom.Then.Add(P("A2", "A1.o - f", "A1.e + f"));
            bottom.Then.Add(P("A3", "A2.o", "A2.e + BH - 2 * f"));
            bottom.Then.Add(P("A4", "A3.o + f", "A3.e + f"));
            bottom.Then.Add(P("A5", "A3.o + 0.045", "A4.e"));
            bottom.Then.Add(P("A6", "A5.o + 0.009", "A5.e - 0.025"));
            bottom.Then.Add(P("A7", "A5.o + 0.105", "A6.e"));
            bottom.Then.Add(P("A8", "A7.o", "A5.e"));
            bottom.Then.Add(P("A9", "A8.o + 0.054", "A8.e"));
            bottom.Then.Add(P("A10", "A9.o + f", "A9.e - f"));
            bottom.Then.Add(P("A11", "A10.o", "A10.e - BH + 2 * f"));
            bottom.Then.Add(P("A12", "A11.o - f", "A11.e - f"));
            bottom.Then.Add(P("A13", "BW / 2", "0", "Ось первого ряда блоков"));
            bottom.Then.Add(Path(Names("A", 1, 12), true, faceCodes, faceCodes,
                                 E(0, "TW1", "Лицевая грань блока"), E(1, "TW1", "Лицевая грань блока"), E(2, "TW1", "Лицевая грань блока")));

            bottom.Else.Add(P("R1", "f", "0"));
            bottom.Else.Add(P("R2", "R1.o - f", "R1.e + f"));
            bottom.Else.Add(P("R3", "R2.o", "R2.e + BH - 2 * f"));
            bottom.Else.Add(P("R4", "R3.o + f", "R3.e + f"));
            bottom.Else.Add(P("R5", "R3.o + 0.045", "R4.e"));
            bottom.Else.Add(P("R6", "R5.o + 0.009", "R5.e - 0.025"));
            bottom.Else.Add(P("R7", "R5.o + 0.105", "R6.e"));
            bottom.Else.Add(P("R8", "R7.o", "R5.e"));
            bottom.Else.Add(P("R9", "R8.o + 0.054", "R8.e"));
            bottom.Else.Add(P("R10", "R9.o + f", "R9.e - f"));
            bottom.Else.Add(P("R11", "R10.o", "R10.e - BH + 2 * f"));
            bottom.Else.Add(P("R12", "R11.o - f", "R11.e - f"));
            bottom.Else.Add(P("R13", "R12.o - 0.111", "R12.e"));
            bottom.Else.Add(P("R14", "R13.o - 0.009", "R13.e - 0.024"));
            bottom.Else.Add(P("R15", "R14.o - 0.041", "R14.e"));
            bottom.Else.Add(P("R16", "R15.o - 0.009", "R1.e", "ось раскладки блоков"));
            bottom.Else.Add(Path(Names("R", 1, 16), true, faceCodes, faceCodes,
                                 E(0, "TW1", "Лицевая грань блока"), E(1, "TW1", "Лицевая грань блока"), E(2, "TW1", "Лицевая грань блока")));
            s.Add(bottom);
            return p;
        }

        private static WallPart FacingRect()
        {
            var p = New("wall.facing.rect", PartKind.Facing, "Прямоугольный блок",
                        "Блок-прямоугольник: высота, ширина и сдвиг ряда — параметры.");
            p.Body.Params.Add(D("BlockHeight", 0.2, "Высота блока, м", 0.05, 2.0, "Облицовка"));
            p.Body.Params.Add(D("BlockWidth", 0.3, "Ширина блока, м", 0.05, 2.0, "Облицовка"));
            p.Body.Params.Add(D("BlockSetback", 0.01, "Сдвиг ряда назад, м", 0.0, 0.5, "Облицовка"));
            p.Dims["Height"] = "BlockHeight";
            p.Dims["Width"] = "BlockWidth";
            p.Dims["Setback"] = "BlockSetback";
            p.Dims["Back"] = "BW";

            Pt(p, "K1", "0", "0");
            Pt(p, "K2", "0", "BH", "Лицо облицовки");
            Pt(p, "K3", "BW", "BH");
            Pt(p, "K4", "BW", "0");
            Shape(p, new[] { "K1", "K2", "K3", "K4" }, new[] { "Облицовочный блок" }, new[] { "Облицовка" });
            return p;
        }

        // ------------------------------------------------------------------
        //  ОМОНОЛИЧИВАНИЕ
        // ------------------------------------------------------------------

        /// <summary>Монолитный пояс по верхнему ряду: охватывает блок сверху и с боков, со свесом.</summary>
        private static WallPart CapMonolith()
        {
            var p = New("wall.cap.monolith", PartKind.Cap, "Омоноличивание по верхнему блоку",
                        "Монолитный бетон поверх верхнего ряда до верха стены: свес с обеих сторон и заход на блок сверху вниз.");
            p.Body.Params.Add(D("CapMinHeight", 0.1, "Наименьшая толщина омоноличивания, м", 0.02, 1.0, "Омоноличивание"));
            p.Body.Params.Add(D("CapOverhang", 0.02, "Свес омоноличивания, м", 0.0, 0.5, "Омоноличивание"));
            p.Body.Params.Add(D("CapWrap", 0.05, "Заход на верхний блок, м", 0.005, 1.0, "Омоноличивание"));
            p.Dims["MinHeight"] = "CapMinHeight";

            Pt(p, "C1", "-CapOverhang", "-CapWrap");
            Pt(p, "C2", "-CapOverhang", "CH", "Верх стены");
            Pt(p, "C3", "BW + CapOverhang", "CH");
            Pt(p, "C4", "BW + CapOverhang", "-CapWrap");
            Pt(p, "C5", "BW", "-CapWrap");
            Pt(p, "C6", "BW", "0");
            Pt(p, "C7", "0", "0");
            Pt(p, "C8", "0", "-CapWrap");
            Shape(p, Names("C", 1, 8), new[] { "Омоноличивание" }, new[] { "Омоноличивание" });
            return p;
        }

        /// <summary>Выравнивающий слой TW1 под верхом стены (шириной 0.21 м), только если над рядами есть место.</summary>
        private static WallPart CapLeveling()
        {
            var p = New("wall.cap.leveling", PartKind.Cap, "Выравнивающий слой TW1",
                        "Выравнивающий слой шириной 0.21 м от верха рядов до верха стены, как в TW1.");
            p.Dims["MinHeight"] = "0";

            IfStep any = If("CH > 0.001", "над рядами есть место");
            any.Then.Add(P("V1", "0", "0", "Низ выравнивающего слоя"));
            any.Then.Add(P("V2", "0", "CH", "Верх выравнивающего слоя"));
            any.Then.Add(P("V3", "0.21", "CH"));
            any.Then.Add(P("V4", "0.21", "0"));
            any.Then.Add(Path(Names("V", 1, 4), true, C("Выравнивающий слой под МШБ"), C("Выравнивающий слой под МШБ")));
            p.Body.Steps.Add(any);
            return p;
        }

        // ------------------------------------------------------------------
        //  ФУНДАМЕНТ
        // ------------------------------------------------------------------

        private const string Concrete = "Бетон фундамента";
        private const string Waterproof = "Гидроизоляция фундамента";

        /// <summary>Ленточный фундамент TW1: бетон, цементная подготовка, гидроизоляция, плёнка (Foundation).</summary>
        private static WallPart FoundationTw1()
        {
            var p = New("wall.found.tw1", PartKind.Foundation, "Ленточный фундамент TW1",
                        "Бетонный фундамент под облицовкой, цементная подготовка под блоками, гидроизоляция по контуру, плёнка.");
            p.Body.Params.Add(FoundWidth());
            p.Body.Params.Add(FoundHeight());
            p.Body.Params.Add(PrepHeight());
            p.Dims["Depth"] = "PrepHeight + FoundHeight";
            p.Dims["FillDepth"] = "PrepHeight";

            List<Step> s = p.Body.Steps;
            s.Add(P("F1", "BW / 2", "0"));
            s.Add(P("F2", "F1.o + FoundWidth / 2", "F1.e - PrepHeight"));
            s.Add(P("F3", "F2.o", "F2.e - FoundHeight"));
            s.Add(P("F4", "F3.o - FoundWidth", "F3.e"));
            s.Add(P("F5", "F4.o", "F4.e + FoundHeight"));
            s.Add(P("F6", "F1.o", "F1.e - FoundHeight - PrepHeight", "Ось фундамента"));
            s.Add(Path(new[] { "F2", "F3", "F4", "F5" }, true, C(Concrete), C(Concrete),
                       E(0, Concrete, Waterproof), E(2, Concrete, Waterproof)));

            s.Add(P("F7", "F1.o + BW / 2", "F1.e"));
            s.Add(P("F8", "F1.o - BW / 2", "F1.e"));
            s.Add(Path(new[] { "F2", "F7", "F8", "F5" }, true, C("Цементная подготовка", Waterproof), C("Цементная подготовка"),
                       E(3, "Цементная подготовка")));

            s.Add(P("G1", "F4.o - 0.001", "F4.e"));
            s.Add(P("G2", "F5.o", "F5.e"));
            s.Add(P("G3", "F8.o", "F8.e"));
            s.Add(P("G4", "F7.o", "F7.e"));
            s.Add(P("G5", "F2.o", "F2.e"));
            s.Add(P("G6", "F3.o + 0.001", "F3.e"));
            s.Add(Path(Names("G", 1, 6), false, C(Waterproof), null));

            s.Add(P("PL1", "F6.o - 0.5", "F6.e"));
            s.Add(P("PL2", "F6.o + 0.5", "F6.e"));
            s.Add(L("PL1", "PL2", "Полиэтиленовая пленка"));
            return p;
        }

        private static WallPart FoundationRect()
        {
            var p = New("wall.found.rect", PartKind.Foundation, "Прямоугольный фундамент",
                        "Бетонный прямоугольник под нижним рядом, по оси ряда.");
            p.Body.Params.Add(FoundWidth());
            p.Body.Params.Add(FoundHeight());
            p.Dims["Depth"] = "FoundHeight";
            p.Dims["FillDepth"] = "0";

            Pt(p, "F1", "BW / 2 - FoundWidth / 2", "0");
            Pt(p, "F2", "BW / 2 + FoundWidth / 2", "0");
            Pt(p, "F3", "F2.o", "-FoundHeight");
            Pt(p, "F4", "F1.o", "-FoundHeight");
            Shape(p, Names("F", 1, 4), new[] { Concrete }, new[] { Concrete });
            return p;
        }

        // ------------------------------------------------------------------
        //  ОСНОВАНИЕ
        // ------------------------------------------------------------------

        private const string Gravel = "Щебень основания";
        private const string Pit = "Котлован";
        private const string Grid = "Георешетка TX";

        /// <summary>Щебёночная подушка в котловане со ступенями (SubBase): контур, геотекстиль, три слоя геосетки.</summary>
        private static WallPart BaseTw1()
        {
            var p = New("wall.base.tw1", PartKind.Base, "Щебёночная подушка TW1 (котлован со ступенями)",
                        "Щебёночное основание в котловане, геотекстиль по лицу и три слоя геосетки TX.");
            p.Body.Params.Add(FoundWidth());
            p.Body.Params.Add(FoundHeight());
            p.Body.Params.Add(PrepHeight());
            p.Body.Params.Add(GeotextileOverlap());

            List<Step> s = p.Body.Steps;
            s.Add(P("U1", "FoundWidth / 2", "FD - PrepHeight"));
            s.Add(P("U2", "U1.o", "0"));
            s.Add(P("U3", "U2.o - FoundWidth", "U2.e"));
            s.Add(P("U4", "U3.o", "U1.e"));
            s.Add(P("U5", "U4.o - 0.3", "U4.e"));
            s.Add(P("U6", "U5.o - 0.3", "U5.e - 0.3"));
            s.Add(P("U7", "U6.o + 0.15", "U6.e - 0.3"));
            s.Add(P("U8", "U7.o + 0.15", "U7.e - 0.3", Pit));
            s.Add(P("U9", "U8.o + 1.5", "U8.e", Pit));
            s.Add(P("U10", "U9.o + 0.3", "U9.e + 0.3", Pit));
            s.Add(P("U11", "max(BX, U10.o + 0.1)", "U10.e", Pit));
            s.Add(P("U12", "has.BackBoundary ? U11.o : U11.o + 0.6", "U1.e"));
            s.Add(Path(Names("U", 1, 12), true, C(Gravel), C(Gravel)));

            s.Add(P("T1", "U12.o", "U12.e"));
            s.Add(P("T2", "U1.o", "U1.e"));
            s.Add(P("T3", "U1.o - (FoundWidth - BW) / 2", "FD"));
            s.Add(P("T4", "T3.o + TA * BaseLayerStep", "T3.e + BaseLayerStep"));
            s.Add(P("T5", "T4.o + GeotextileOverlap", "T4.e"));
            s.Add(Path(Names("T", 1, 5), false, C("Геотекстиль"), null));

            s.Add(P("X1", "U8.o", "U8.e"));
            s.Add(P("X2", "U9.o", "U9.e"));
            s.Add(L("X1", "X2", Grid));
            s.Add(P("Y1", "U7.o", "U7.e"));
            s.Add(P("Y2", "U11.o", "U11.e"));
            s.Add(L("Y1", "Y2", Grid));
            s.Add(P("Z1", "U2.o", "U2.e"));
            s.Add(P("Z2", "has.BackBoundary ? U11.o : (U12.o + U11.o) / 2", "U2.e"));
            s.Add(L("Z1", "Z2", Grid));
            return p;
        }

        /// <summary>Матрас со ступенью у скачка профиля (SubBaseElement): ширина — до тыльной границы засыпки.</summary>
        private static WallPart BaseStepped()
        {
            Template t = BaseCourses.CushionStepped();
            var p = New("wall.base.stepped", PartKind.Base, "Щебёночный матрас со ступенью у скачка",
                        "Матрас из слоёв геосетки; у границы области со скачком профиля углубляется на высоту ступени.");
            p.Body.Params.AddRange(t.Body.Params.Select(ModelJson.CloneParam));
            p.Body.Rules.AddRange(t.Body.Rules.Select(ModelJson.CloneRule));
            p.Body.Steps.AddRange(ModelJson.CloneSteps(t.Body.Steps));

            foreach (LetStep l in p.Body.Steps.OfType<LetStep>())
                if (l.Name == "W0") l.Value = "has.BackBoundary ? BX + MatOffset : MatWidth";
            return p;
        }

        private static WallPart BaseRect()
        {
            var p = New("wall.base.rect", PartKind.Base, "Щебёночная подготовка",
                        "Слой щебня под фундаментом от выноса перед стеной до тыльной границы; за фундаментом поднимается до низа засыпки.");
            p.Body.Params.Add(D("BaseDepth", 0.3, "Толщина основания, м", 0.05, 3.0, "Основание"));
            p.Body.Params.Add(D("BaseFront", 0.5, "Вынос основания перед стеной, м", 0.0, 5.0, "Основание"));
            p.Body.Params.Add(FoundWidth());

            // За фундаментом щебень доходит до низа засыпки (FD − FS над подошвой); без фундамента ступени нет,
            // и миллиметровый уступ остаётся только затем, чтобы у фигуры не было связи нулевой длины.
            Pt(p, "B1", "-BW / 2 - BaseFront", "0");
            Pt(p, "B2", "FoundWidth / 2", "0");
            Pt(p, "B3", "B2.o", "max(FD - FS, 0.001)");
            Pt(p, "B4", "max(BX, B2.o + 0.01)", "B3.e");
            Pt(p, "B5", "B4.o", "-BaseDepth");
            Pt(p, "B6", "B1.o", "-BaseDepth", Pit);
            Shape(p, Names("B", 1, 6), new[] { Gravel }, new[] { Gravel });
            return p;
        }

        // ------------------------------------------------------------------
        //  СЛОЙ ЗАСЫПКИ
        // ------------------------------------------------------------------

        private static WallPart FillSimple()
        {
            var p = New("wall.fill.simple", PartKind.Fill, "Дренирующий грунт",
                        "Слой грунта от тыла облицовки до тыльной границы засыпки.");
            Pt(p, "S1", "0", "0");
            Pt(p, "S2", "fo", "LH");
            Pt(p, "S3", "BX", "LH");
            Pt(p, "S4", "BX", "0");
            Shape(p, Names("S", 1, 4), new[] { "Дренирующий грунт" }, new[] { "Дренирующий грунт" });
            return p;
        }

        /// <summary>
        /// Слой засыпки TW1: до DrainStartLayer — грунт в геотекстиле, выше — щебёночная призма пристеночного
        /// дренажа, грунт и геотекстиль; в первом дренажном слое труба «пилой» вдоль оси и геомембрана.
        /// </summary>
        private static WallPart FillDrain()
        {
            var p = New("wall.fill.drain", PartKind.Fill, "Засыпка с пристеночным дренажом TW1",
                        "Дренирующий грунт в геотекстиле, щебёночные призмы дренажа, дренажная труба и геомембрана.");
            p.Body.Params.Add(GeotextileOverlap());
            p.Body.Params.Add(I("DrainStartLayer", 1, "Слой, до которого засыпка без призмы", 0, 60, "Дренаж",
                                "Призмы дренажа начинаются со следующего слоя"));
            p.Body.Params.Add(D("DrainWidth", 0.3, "Ширина дренажных призм, м", 0.0, null, "Дренаж"));
            p.Body.Params.Add(D("DrainSlope", 1.5, "Заложение дренажных призм", 0.0, null, "Дренаж"));
            p.Body.Params.Add(D("PipeStep", 5.0, "Шаг дренажных выпусков, м", 0.5, null, "Дренаж"));
            p.Body.Params.Add(D("PipeSlope", 0.05, "Уклон дренажной трубы", 0.0, 1.0, "Дренаж"));
            p.Body.Params.Add(D("PipeDiameter", 0.16, "Диаметр дренажной трубы, м", 0.05, null, "Дренаж"));
            p.Body.Rules.Add(new PeriodicRule { Step = "PipeStep", Offset = "0", Description = "доп.сечения дренажной трубы" });

            IfStep plain = If("i <= DrainStartLayer", "слой без призмы");
            plain.Then.Add(P("S1", "0", "0"));
            plain.Then.Add(P("S2", "fo", "LH"));
            plain.Then.Add(P("S3", "BX", "LH"));
            plain.Then.Add(P("S4", "BX", "0"));
            plain.Then.Add(Path(Names("S", 1, 4), true, C(), C("Дренирующий грунт"),
                                E(0, "Дренирующий грунт"), E(2, "Дренирующий грунт")));
            IfStep wrap = If("i >= 1", "геотекстиль у лица; нижний слой — без него");
            wrap.Then.Add(Let("under", "i == DrainStartLayer && Layers > i", "над этим слоем есть призма"));
            wrap.Then.Add(P("T1", "GeotextileOverlap", "0"));
            wrap.Then.Add(P("T2", "0", "0"));
            wrap.Then.Add(P("T3", "fo", "LH"));
            wrap.Then.Add(P("T4", "fo + GeotextileOverlap + (under ? DrainWidth : 0)", "LH"));
            wrap.Then.Add(Path(Names("T", 1, 4), false, C("Геотекстиль"), null));
            plain.Then.Add(wrap);

            plain.Else.Add(Let("dO", "LH * DrainSlope", "уширение призмы на высоте слоя"));
            plain.Else.Add(P("D1", "0", "0"));
            plain.Else.Add(P("D2", "fo", "LH"));
            plain.Else.Add(P("D3", "DrainWidth + dO", "LH"));
            plain.Else.Add(P("D4", "DrainWidth", "0"));
            plain.Else.Add(Path(Names("D", 1, 4), true, C("Щебень дренажной призмы"), C("Щебень дренажной призмы")));
            plain.Else.Add(P("S1", "D4.o", "D4.e"));
            plain.Else.Add(P("S2", "D3.o", "D3.e"));
            plain.Else.Add(P("S3", "max(BX, D3.o + 0.01)", "D3.e"));
            plain.Else.Add(P("S4", "max(BX, D4.o + 0.01)", "D4.e"));
            plain.Else.Add(Path(Names("S", 1, 4), true, C(), C("Дренирующий грунт"), E(2, "Дренирующий грунт")));

            plain.Else.Add(Let("first", "i == DrainStartLayer + 1", "первый дренажный слой"));
            plain.Else.Add(P("T1", "first ? S1.o + GeotextileOverlap : S1.o + GeotextileOverlap + dO - fo", "S1.e"));
            plain.Else.Add(P("T2", "S1.o", "S1.e"));
            plain.Else.Add(P("T3", "S2.o", "S2.e"));
            plain.Else.Add(P("T4", "S2.o + GeotextileOverlap", "S2.e"));
            plain.Else.Add(Path(Names("T", 1, 4), false, C("Геотекстиль"), null));

            IfStep pipe = If("first", "труба и геомембрана в основании дренажа");
            pipe.Then.Add(Let("pr", "PipeDiameter / 2"));
            pipe.Then.Add(Let("t", "mod(distFromStart, 2 * PipeStep)", "положение по периоду выпусков"));
            pipe.Then.Add(Let("pe", "abs(PipeStep * PipeSlope - t * PipeSlope) + pr", "отметка оси трубы: пила вдоль оси"));
            pipe.Then.Add(P("PC", "pr + 0.05", "pe", "Ось дренажной трубы"));
            for (int k = 0; k < 12; k++)
            {
                string angle = k + " * pi / 6";
                pipe.Then.Add(k == 9
                    ? P("Q" + k, "PC.o + cos(" + angle + ") * pr", "PC.e + sin(" + angle + ") * pr", "Низ дренажной трубы")
                    : P("Q" + k, "PC.o + cos(" + angle + ") * pr", "PC.e + sin(" + angle + ") * pr"));
            }
            pipe.Then.Add(Path(Names("Q", 0, 11), true, null, C("Дренажная труба")));
            pipe.Then.Add(P("M1", "0.3 * TA", "0.3"));
            pipe.Then.Add(P("M2", "0", "0"));
            pipe.Then.Add(P("M3", "DrainWidth", "0"));
            pipe.Then.Add(P("M4", "M3.o + LH * DrainSlope", "LH"));
            pipe.Then.Add(Path(Names("M", 1, 4), false, C("Геомембрана"), null));
            plain.Else.Add(pipe);

            p.Body.Steps.Add(plain);
            return p;
        }

        // ------------------------------------------------------------------
        //  ГЕОРЕШЁТКА
        // ------------------------------------------------------------------

        private static WallPart GridStraight()
        {
            var p = New("wall.grid.straight", PartKind.Geogrid, "Георешётка прямая",
                        "Полотно длиной GridLength от точки крепления к облицовке в засыпку.");
            Pt(p, "G1", "0", "0", WallAssembler.GradePlaceholder + "_лицевая", "Коннектор");
            Pt(p, "G2", "GridLength", "0", WallAssembler.GradePlaceholder + "_тыльная");
            Ln(p, "G1", "G2", WallAssembler.GradePlaceholder);
            return p;
        }

        private static WallPart GridWrap()
        {
            var p = New("wall.grid.wrap", PartKind.Geogrid, "Георешётка с обратным заворотом",
                        "Полотно от тыла в засыпку и обратно: у лица заворачивается вверх на слой и уходит назад на длину заворота.");
            p.Body.Params.Add(D("GridWrap", 1.0, "Длина заворота георешётки, м", 0.1, 5.0, "Армирование"));
            Pt(p, "G1", "GridLength", "0", WallAssembler.GradePlaceholder + "_тыльная");
            Pt(p, "G2", "0", "0", WallAssembler.GradePlaceholder + "_лицевая", "Коннектор");
            Pt(p, "G3", "LH * TA", "max(0.05, LH - 0.03)");
            Pt(p, "G4", "G3.o + GridWrap", "G3.e");
            Ln(p, "G1", "G2", WallAssembler.GradePlaceholder);
            Ln(p, "G2", "G3", WallAssembler.GradePlaceholder);
            Ln(p, "G3", "G4", WallAssembler.GradePlaceholder);
            return p;
        }

        // ------------------------------------------------------------------

        private static WallPart New(string id, PartKind kind, string display, string description)
        {
            return new WallPart { Id = id, Kind = kind, Display = display, Description = description };
        }

        private static void Pt(WallPart p, string name, string o, string e, params string[] codes)
        {
            p.Points.Add(new PartPoint { Name = name, O = o, E = e, Codes = new List<string>(codes) });
        }

        private static void Ln(WallPart p, string from, string to, params string[] codes)
        {
            p.Links.Add(new PartLink { From = from, To = to, Codes = new List<string>(codes) });
        }

        private static void Shape(WallPart p, string[] points, string[] codes, string[] edgeCodes)
        {
            p.Shapes.Add(new PartShape { Points = new List<string>(points), Codes = new List<string>(codes), EdgeCodes = new List<string>(edgeCodes) });
        }
    }
}

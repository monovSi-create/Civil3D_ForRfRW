using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MseSa.Along;
using MseSa.Engine;
using MseSa.Expr;
using MseSa.Json;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.CoreTests
{
    /// <summary>
    /// Самопроверка ядра без Civil 3D и без тестовых пакетов: запуск — dotnet run.
    /// Код возврата 0 — всё прошло, 1 — есть падения.
    /// </summary>
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            Run("JSON", JsonTests);
            Run("Выражения", ExpressionTests);
            Run("Движок: фигуры и сторона", EngineBasics);
            Run("Движок: выключенные шаги", DisabledSteps);
            Run("Движок: циклы", EngineLoops);
            Run("Движок: условия и цели", EngineConditions);
            Run("Движок: ошибки", EngineErrors);
            Run("Модель: JSON", ModelRoundTrip);
            Run("Правила вдоль коридора", AlongTests);
            Run("Проверка модели", ValidationTests);
            Run("Образец: стена слоями", SampleTests);
            Run("Заготовки", () => TemplateTests.Run(Check, Near));
            Run("Запись станций в коридор", () => StationSyncTests.Run(Check, Near));
            Run("Конструктор стены", () => WallTests.Run(Check, Near));
            Run("Точки и цикл слоёв", () => LayerTests.Run(Check, Near));
            Run("Пример: слои насыпи", () => LayerTests.Example(Check, Near));
            Run("Эталон МБ1", () => Mb1Tests.Run(Check, Near));

            Console.WriteLine();
            Console.WriteLine("Прошло: " + _passed + ", упало: " + _failed);
            return _failed == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------

        private static void Run(string name, Action test)
        {
            Console.WriteLine("== " + name);
            try
            {
                test();
            }
            catch (Exception ex)
            {
                Fail("исключение в наборе: " + ex);
            }
        }

        private static void Ok(string what)
        {
            _passed++;
        }

        private static void Fail(string what)
        {
            _failed++;
            Console.WriteLine("   УПАЛО: " + what);
        }

        private static void Check(bool condition, string what)
        {
            if (condition) Ok(what); else Fail(what);
        }

        private static void Near(double actual, double expected, string what)
        {
            if (Math.Abs(actual - expected) < 1e-9) Ok(what);
            else Fail(what + ": ожидалось " + expected.ToString(CultureInfo.InvariantCulture) +
                      ", получено " + actual.ToString(CultureInfo.InvariantCulture));
        }

        private static void Throws<T>(Action a, string what) where T : Exception
        {
            try { a(); }
            catch (T) { Ok(what); return; }
            catch (Exception ex) { Fail(what + ": другое исключение " + ex.GetType().Name + ": " + ex.Message); return; }
            Fail(what + ": исключения не было");
        }

        // ------------------------------------------------------------------
        //  JSON
        // ------------------------------------------------------------------

        private static void JsonTests()
        {
            string text = "{\"a\": 1.5, \"b\": [true, null, \"x\\n\\\"y\\\"\"], \"ю\": {\"z\": -2e-3}}";
            var o = JsonText.AsObject(JsonText.Parse(text));

            Near(JsonText.GetDouble(o, "a", 0), 1.5, "число");
            var b = JsonText.GetList(o, "b");
            Check(b.Count == 3 && (bool)b[0] && b[1] == null, "список и литералы");
            Check((string)b[2] == "x\n\"y\"", "escape-последовательности");
            Near(JsonText.GetDouble(JsonText.GetObject(o, "ю"), "z", 0), -0.002, "кириллический ключ и экспонента");

            string back = JsonText.Write(o, true);
            string again = JsonText.Write(JsonText.Parse(back), true);
            Check(back == again, "запись и повторный разбор дают тот же текст");

            Throws<FormatException>(() => JsonText.Parse("{\"a\": }"), "ошибка в значении");
            Throws<FormatException>(() => JsonText.Parse("[1, 2"), "список не закрыт");
            Throws<FormatException>(() => JsonText.Parse("{} x"), "лишний текст");

            try { JsonText.Parse("{\n  \"a\": ?\n}"); }
            catch (FormatException ex) { Check(ex.Message.Contains("строка 2"), "ошибка называет строку: " + ex.Message); }
        }

        // ------------------------------------------------------------------
        //  Выражения
        // ------------------------------------------------------------------

        private static double E(string expr, params object[] vars)
        {
            var s = new Scope();
            for (int i = 0; i + 1 < vars.Length; i += 2) s.Set((string)vars[i], vars[i + 1]);
            return Expression.EvalDouble(expr, s);
        }

        private static void ExpressionTests()
        {
            Near(E("1 + 2 * 3"), 7, "приоритет * над +");
            Near(E("(1 + 2) * 3"), 9, "скобки");
            Near(E("-2 ^ 2"), -4, "степень сильнее унарного минуса");
            Near(E("2 ^ 3 ^ 2"), 512, "степень правоассоциативна");
            Near(E("10 % 3"), 1, "остаток");
            Near(E("-7 % 3"), 2, "остаток со знаком делителя");
            Near(E("1 / 4"), 0.25, "деление не целочисленное");
            Near(E("1e-3 * 2"), 0.002, "экспонента");

            Near(E("max(1, 5, 3) - min(4, 2)"), 3, "max и min");
            Near(E("round(2.5)"), 3, "round от половины вверх");
            Near(E("round(1.2345, 2)"), 1.23, "round с цифрами");
            Near(E("tand(45)"), 1, "тангенс в градусах");
            Near(E("atand(1)"), 45, "арктангенс в градусах");
            Near(E("clamp(5, 0, 3)"), 3, "clamp");
            Near(E("floor(2.9) + ceil(2.1)"), 5, "floor и ceil");

            Near(E("w > 1 ? w * 2 : 0", "w", 2.0), 4, "тернарный оператор");
            Near(E("if(w > 5, 1, 2)", "w", 2.0), 2, "if()");
            Near(E("(a > 1 && b > 1) ? 1 : 0", "a", 2.0, "b", 0.0), 0, "логика &&");
            Near(E("(a > 1 and not (b > 1)) ? 1 : 0", "a", 2.0, "b", 0.0), 1, "слова and и not");

            // Кириллица и точки в именах: Высота, P1.o
            Near(E("Высота * 2", "Высота", 1.5), 3, "кириллическое имя");
            Near(E("has.Top ? Top : 9", "has.Top", false, "Top", double.NaN), 9, "has.* и NaN");
            Near(E("isnan(Top) ? 1 : 0", "Top", double.NaN), 1, "isnan");

            var s = new Scope();
            s.Set("P1", new PointValue { O = 0.25, E = 1.75 });
            Near(Expression.EvalDouble("P1.o + P1.e", s), 2.0, "поля точки P1.o и P1.e");

            // Строки и сравнение.
            Check(Expression.EvalString("'А-' + 3", new Scope()) == "А-3", "склейка строки с числом");
            Check(Expression.EvalBool("side == 'Left'", MakeScope("side", "Left")), "сравнение строк");

            // Ленивость: правая часть не считается.
            Check(!Expression.EvalBool("false && (1 / 0 > 0)", new Scope()), "&& не считает правую часть");

            Throws<ExprException>(() => E("1 +"), "оборванное выражение");
            Throws<ExprException>(() => E("unknown + 1"), "неизвестное имя");
            Throws<ExprException>(() => E("1 / 0"), "деление на ноль");
            Throws<ExprException>(() => E("foo(1)"), "неизвестная функция");
            Throws<ExprException>(() => E("(1 + 2"), "скобка не закрыта");
            Throws<ExprException>(() => E("1 $ 2"), "лишний символ");

            string msg = Expression.Validate("3 +");
            Check(msg != null && msg.Contains("«3 +»"), "Validate называет выражение: " + msg);
            Check(Expression.Validate("a + b") == null, "Validate принимает верное выражение");

            var names = Expression.Names("a + max(b, c.o) * a");
            Check(names.Count == 3 && names.Contains("a") && names.Contains("b") && names.Contains("c.o"),
                  "Names собирает имена без повторов: " + string.Join(",", names));
        }

        private static Scope MakeScope(string name, object value)
        {
            var s = new Scope();
            s.Set(name, value);
            return s;
        }

        // ------------------------------------------------------------------
        //  Движок
        // ------------------------------------------------------------------

        // Прямоугольник (w × h) от точки (o0, e0) — шаги, как их собрал бы редактор.
        private static List<Step> Box(string name, string o0, string e0, string w, string h, string shape)
        {
            string a = name + "A", b = name + "B", c = name + "C", d = name + "D";
            return new List<Step>
            {
                new PointStep { Name = a, Offset = o0, Elevation = e0 },
                new PointStep { Name = b, Offset = o0 + " + " + w, Elevation = e0 },
                new PointStep { Name = c, Offset = o0 + " + " + w, Elevation = e0 + " + " + h },
                new PointStep { Name = d, Offset = o0, Elevation = e0 + " + " + h },
                new PathStep
                {
                    Points = new List<string> { a, b, c, d }, Closed = true,
                    LinkCodes = new List<string> { "L_" + name },
                    ShapeCodes = new List<string> { shape }
                }
            };
        }

        private static GeometryCollector RunModel(SectionModel m, RunOptions opt,
            IDictionary<string, object> pv = null, IDictionary<string, double> tv = null)
        {
            var sink = new GeometryCollector();
            Scope scope = SectionEngine.CreateScope(m, pv, tv, null, opt);
            SectionEngine.Run(m, scope, sink, opt);
            return sink;
        }

        private static SectionModel SimpleModel()
        {
            var m = new SectionModel { Name = "Box" };
            m.Params.Add(new ParamDef { Name = "Width", Kind = ParamKind.Double, Default = 2.0 });
            m.Params.Add(new ParamDef { Name = "Height", Kind = ParamKind.Double, Default = 0.5 });
            m.Steps.AddRange(Box("B", "0", "0", "Width", "Height", "Блок"));
            return m;
        }

        // Выключенный шаг: в построении, проверке и JSON ведёт себя как отсутствующий, но остаётся в модели.
        private static void DisabledSteps()
        {
            SectionModel m = SimpleModel();
            GeometryCollector all = RunModel(m, new RunOptions());
            int shapesBefore = all.Shapes.Count;
            Check(shapesBefore == 1, "до выключения есть фигура");

            foreach (Step s in m.Steps) s.Disabled = true;
            GeometryCollector none = RunModel(m, new RunOptions());
            Check(none.Points.Count == 0 && none.Shapes.Count == 0, "выключенные шаги не строят геометрию");
            Check(!ModelValidator.Validate(m).Any(i => i.Message.Contains("неизвестн")), "выключенные шаги не проверяются");

            SectionModel back = ModelJson.FromJson(ModelJson.ToJson(m));
            Check(back.Steps.All(s => s.Disabled), "признак «выключен» переживает JSON");

            // Включённый шаг с выключенным соседом: выключен только сосед.
            foreach (Step s in m.Steps) s.Disabled = false;
            m.Steps[m.Steps.Count - 1].Disabled = true;
            GeometryCollector part = RunModel(m, new RunOptions());
            Check(part.Shapes.Count < shapesBefore || part.Links.Count < all.Links.Count || part.Points.Count < all.Points.Count,
                  "выключен один шаг — результат изменился");
            Check(!ModelJson.ToJson(SimpleModel()).Contains("disabled"), "в JSON нет лишнего ключа, пока всё включено");
        }

        private static void EngineBasics()
        {
            GeometryCollector g = RunModel(SimpleModel(), new RunOptions());
            Check(g.Points.Count == 4 && g.Links.Count == 4 && g.Shapes.Count == 1, "блок: 4 точки, 4 связи, 1 фигура");
            Near(g.Points[2].Offset, 2.0, "правая сторона: смещение растёт");
            Near(g.Points[2].Elevation, 0.5, "высота верха");
            Check(g.Shapes[0].Codes[0] == "Блок" && g.Links[0].Codes[0] == "L_B", "коды фигуры и связей");
            Check(g.Shapes[0].Vertices().Count == 4, "вершины контура без повтора первой");

            // Левая сторона: смещение зеркалится. Координаты относительные — отметка начала
            // на них не влияет (она нужна только выражениям как originElevation).
            g = RunModel(SimpleModel(), new RunOptions { Flip = -1.0, OriginElevation = 100.0 });
            Near(g.Points[1].Offset, -2.0, "левая сторона: смещение отрицательное");
            Near(g.Points[3].Elevation, 0.5, "координаты относительны точки присоединения");

            var origin = new SectionModel();
            origin.Steps.Add(new PointStep { Name = "P", Offset = "0", Elevation = "originElevation" });
            Near(RunModel(origin, new RunOptions { OriginElevation = 12.5 }).Points[0].Elevation, 12.5,
                 "originElevation доступна выражениям");

            // Значения параметров поверх умолчаний.
            var pv = new Dictionary<string, object> { { "Width", 3.0 }, { "Height", 1.0 } };
            g = RunModel(SimpleModel(), new RunOptions(), pv);
            Near(g.Points[2].Offset, 3.0, "заданный параметр Width");
            Near(g.Points[2].Elevation, 1.0, "заданный параметр Height");

            // Связь между двумя точками отдельным шагом.
            var m = new SectionModel();
            m.Steps.Add(new PointStep { Name = "P1", Offset = "0", Elevation = "0" });
            m.Steps.Add(new PointStep { Name = "P2", Offset = "P1.o + 1", Elevation = "P1.e + 2", Codes = { "Верх" } });
            m.Steps.Add(new LinkStep { From = "P1", To = "P2", Codes = { "Линия" } });
            g = RunModel(m, new RunOptions());
            Check(g.Links.Count == 1 && g.Points[1].Codes[0] == "Верх", "LinkStep и коды точки");
            Near(g.Points[1].Elevation, 2.0, "выражение по полям предыдущей точки");
        }

        private static void EngineLoops(
        )
        {
            // Послойная засыпка: n слоёв толщиной t, каждый — прямоугольник на своём уровне.
            var m = new SectionModel();
            m.Params.Add(new ParamDef { Name = "Layers", Kind = ParamKind.Long, Default = 4.0 });
            m.Params.Add(new ParamDef { Name = "Thick", Kind = ParamKind.Double, Default = 0.3 });

            var rep = new RepeatStep { Var = "i", Count = "Layers" };
            rep.Body.AddRange(Box("L", "0", "i * Thick", "2", "Thick", "Слой"));
            m.Steps.Add(rep);

            GeometryCollector g = RunModel(m, new RunOptions());
            Check(g.Shapes.Count == 4 && g.Points.Count == 16, "цикл со счётчиком: 4 слоя");
            Near(g.Points[8].Elevation, 0.6, "третий слой стоит на 0.6");

            var pv = new Dictionary<string, object> { { "Layers", 7.0 } };
            Check(RunModel(m, new RunOptions(), pv).Shapes.Count == 7, "число повторений из параметра");

            // Цикл с условием и накоплением: слои, пока не набрана высота.
            var w = new SectionModel();
            w.Steps.Add(new LetStep { Name = "h", Value = "0" });
            var loop = new RepeatStep { Var = "k", While = "h < 1.0" };
            loop.Body.AddRange(Box("W", "0", "h", "1", "0.4", "Слой"));
            loop.Body.Add(new LetStep { Name = "h", Value = "h + 0.4" });
            w.Steps.Add(loop);

            g = RunModel(w, new RunOptions());
            Check(g.Shapes.Count == 3, "цикл с условием: 0, 0.4, 0.8 → 3 слоя, получено " + g.Shapes.Count);
            Near(g.Points[8].Elevation, 0.8, "накопитель h обновляется внутри цикла");

            // Вложенные циклы.
            var n = new SectionModel();
            var outer = new RepeatStep { Var = "r", Count = "2" };
            var inner = new RepeatStep { Var = "c", Count = "3" };
            inner.Body.Add(new PointStep { Name = "P", Offset = "c", Elevation = "r" });
            outer.Body.Add(inner);
            n.Steps.Add(outer);
            Check(RunModel(n, new RunOptions()).Points.Count == 6, "вложенные циклы: 2 × 3");

            // Шаг и начало.
            var s = new SectionModel();
            var step = new RepeatStep { Var = "i", From = "10", Count = "3", StepBy = "5" };
            step.Body.Add(new PointStep { Name = "P", Offset = "i", Elevation = "0" });
            s.Steps.Add(step);
            g = RunModel(s, new RunOptions());
            Check(g.Points.Select(p => p.Offset).SequenceEqual(new[] { 10.0, 15.0, 20.0 }), "From и StepBy");
        }

        private static void EngineConditions()
        {
            // Высота по цели, если она есть, иначе по параметру.
            var m = new SectionModel();
            m.Params.Add(new ParamDef { Name = "Height", Kind = ParamKind.Double, Default = 0.5 });
            m.Targets.Add(new TargetDef { Name = "Top", Kind = TargetKind.Elevation });
            m.Steps.Add(new LetStep { Name = "H", Value = "Height" });
            var iff = new IfStep { Cond = "has.Top" };
            iff.Then.Add(new LetStep { Name = "H", Value = "Top" });
            m.Steps.Add(iff);
            m.Steps.Add(new PointStep { Name = "P", Offset = "0", Elevation = "H" });

            Near(RunModel(m, new RunOptions()).Points[0].Elevation, 0.5, "цели нет → параметр");

            var tv = new Dictionary<string, double> { { "Top", 2.25 } };
            Near(RunModel(m, new RunOptions(), null, tv).Points[0].Elevation, 2.25, "цель задана → её значение");

            // Ветка else и переменная, объявленная в ветке, не утекает наружу.
            var e = new SectionModel();
            var branch = new IfStep { Cond = "1 > 2" };
            branch.Then.Add(new PointStep { Name = "A", Offset = "1", Elevation = "1" });
            branch.Else.Add(new PointStep { Name = "B", Offset = "2", Elevation = "2" });
            e.Steps.Add(branch);
            e.Steps.Add(new PointStep { Name = "C", Offset = "0", Elevation = "0" });
            GeometryCollector g = RunModel(e, new RunOptions());
            Check(g.Points.Count == 2 && g.Points[0].Offset == 2.0, "ветка else выполняется");

            // Контекст коридора: зоны по пикету относительно границы области (подушка у скачка).
            var z = new SectionModel();
            z.Steps.Add(new LetStep { Name = "H", Value = "0.3" });
            var zone = new IfStep { Cond = "hasStartStep && station < regionStart + 3" };
            zone.Then.Add(new LetStep { Name = "H", Value = "0.6" });
            z.Steps.Add(zone);
            z.Steps.Add(new PointStep { Name = "P", Offset = "0", Elevation = "H" });

            Func<double, bool, double> height = (st, step) =>
            {
                var sink = new GeometryCollector();
                var ctx = new Dictionary<string, object>
                {
                    { "station", st }, { "regionStart", 100.0 }, { "hasStartStep", step }
                };
                var o = new RunOptions();
                SectionEngine.Run(z, SectionEngine.CreateScope(z, null, null, ctx, o), sink, o);
                return sink.Points[0].Elevation;
            };

            Near(height(101, true), 0.6, "у границы со скачком — полная высота");
            Near(height(110, true), 0.3, "дальше от границы — обычная");
            Near(height(101, false), 0.3, "скачка нет — обычная");

            // Группа выполняется как обычные шаги.
            var grp = new GroupStep { Name = "Облицовка" };
            grp.Body.Add(new PointStep { Name = "P", Offset = "0", Elevation = "0" });
            var gm = new SectionModel();
            gm.Steps.Add(grp);
            Check(RunModel(gm, new RunOptions()).Points.Count == 1, "группа шагов");
        }

        private static void EngineErrors()
        {
            var m = new SectionModel();
            m.Steps.Add(new PointStep { Name = "Низ", Offset = "0", Elevation = "nope" });
            try { RunModel(m, new RunOptions()); Fail("неизвестное имя должно бросать"); }
            catch (EngineException ex)
            {
                Check(ex.Message.Contains("point") && ex.Message.Contains("Низ") && ex.Message.Contains("nope"),
                      "ошибка называет шаг и имя: " + ex.Message);
            }

            var bad = new SectionModel();
            bad.Steps.Add(new LinkStep { From = "A", To = "B" });
            Throws<EngineException>(() => RunModel(bad, new RunOptions()), "связь по несуществующим точкам");

            var nan = new SectionModel();
            nan.Steps.Add(new PointStep { Name = "P", Offset = "nan", Elevation = "0" });
            Throws<EngineException>(() => RunModel(nan, new RunOptions()), "NaN в координате отвергается");

            var forever = new SectionModel();
            var loop = new RepeatStep { Var = "i", While = "true", MaxIterations = 50 };
            loop.Body.Add(new LetStep { Name = "x", Value = "1" });
            forever.Steps.Add(loop);
            Throws<EngineException>(() => RunModel(forever, new RunOptions()), "бесконечный цикл останавливается");

            var huge = new SectionModel();
            huge.Steps.Add(new RepeatStep { Var = "i", Count = "100000" });
            Throws<EngineException>(() => RunModel(huge, new RunOptions()), "число повторений выше предела");

            var unnamed = new SectionModel();
            unnamed.Steps.Add(new PointStep { Offset = "0", Elevation = "0" });
            Throws<EngineException>(() => RunModel(unnamed, new RunOptions()), "точка без имени");
        }

        // ------------------------------------------------------------------
        //  Модель
        // ------------------------------------------------------------------

        private static SectionModel FullModel()
        {
            var m = new SectionModel
            {
                Name = "MseWall", Display = "Армогрунт: проверка", Description = "тест",
            };

            m.Params.Add(new ParamDef
            {
                Name = "Side", Kind = ParamKind.Enum, Default = 0.0, Display = "Сторона",
                Items =
                {
                    new EnumItem { Key = "Right", Display = "Справа", Value = 0 },
                    new EnumItem { Key = "Left", Display = "Слева", Value = 1 }
                }
            });
            m.Params.Add(new ParamDef { Name = "Layers", Kind = ParamKind.Long, Default = 3.0, Display = "Слоёв", Min = 1, Max = 40 });
            m.Params.Add(new ParamDef { Name = "Thick", Kind = ParamKind.Double, Default = 0.45, Display = "Шаг", Group = "Армирование" });
            m.Params.Add(new ParamDef { Name = "AssemblyName", Kind = ParamKind.String, Default = "Участок", Display = "Имя" });
            m.Params.Add(new ParamDef { Name = "Drain", Kind = ParamKind.Bool, Default = true, Display = "Дренаж" });

            m.Targets.Add(new TargetDef { Name = "Top", Kind = TargetKind.Elevation, Display = "Верхний профиль" });
            m.Targets.Add(new TargetDef { Name = "Back", Kind = TargetKind.Offset, Display = "Граница засыпки" });

            var group = new GroupStep { Name = "Засыпка", Comment = "слои" };
            var rep = new RepeatStep { Var = "i", Count = "Layers" };
            rep.Body.AddRange(Box("L", "0", "i * Thick", "2", "Thick", "Слой"));
            group.Body.Add(rep);
            m.Steps.Add(group);

            var cond = new IfStep { Cond = "Drain" };
            cond.Then.Add(new PointStep { Name = "D", Offset = "1", Elevation = "0", Codes = { "Дренаж", "Точка" } });
            m.Steps.Add(cond);

            m.Rules.Add(new LevelCrossingsRule { Target = "Top", BaseHeight = "0.15", StepHeight = "Thick", Count = "Layers", Description = "скачок засыпки" });
            m.Rules.Add(new PeriodicRule { Step = "5", Offset = "0", Description = "доп.сечения трубы" });
            m.Rules.Add(new ProfileBreaksRule { Target = "Top", Description = "доп.сечения профиля" });
            m.Rules.Add(new BoundaryTransitionRule { Offset = "0.5", Description = "переход подушки" });
            return m;
        }

        private static void ModelRoundTrip()
        {
            SectionModel m = FullModel();
            string json = ModelJson.ToJson(m);
            SectionModel back = ModelJson.FromJson(json);
            string json2 = ModelJson.ToJson(back);

            Check(json == json2, "JSON → модель → JSON даёт тот же текст");
            Check(back.Params.Count == 5 && back.Targets.Count == 2 && back.Rules.Count == 4, "параметры, цели, правила на месте");
            Check(back.FindParam("Side").Items.Count == 2 && back.FindParam("Side").Items[1].Display == "Слева", "элементы перечисления");
            Check((bool)back.FindParam("Drain").Default, "значение bool по умолчанию");
            Check(back.FindParam("Layers").Min == 1 && back.FindParam("Layers").Max == 40, "пределы параметра");
            Check(back.FindTarget("Back").Kind == TargetKind.Offset, "вид цели");

            GeometryCollector a = RunModel(m, new RunOptions());
            GeometryCollector b = RunModel(back, new RunOptions());
            Check(a.Points.Count == b.Points.Count && a.Shapes.Count == b.Shapes.Count && a.Points.Count == 13,
                  "модель до и после JSON строит одинаково (13 точек): " + a.Points.Count);

            Throws<FormatException>(() => ModelJson.FromJson("{\"steps\":[{\"type\":\"nope\"}]}"), "неизвестный тип шага");
            Throws<FormatException>(() => ModelJson.FromJson("{\"format\": 99}"), "формат новее редактора");

            // Пропущенные поля — значения по умолчанию, а не падение: файлы правят руками.
            SectionModel sparse = ModelJson.FromJson("{\"name\":\"X\",\"steps\":[{\"type\":\"point\",\"name\":\"P\"}]}");
            Check(sparse.Steps.Count == 1 && ((PointStep)sparse.Steps[0]).Offset == "0", "пустые поля — умолчания");
        }

        // ------------------------------------------------------------------
        //  Правила вдоль коридора
        // ------------------------------------------------------------------

        private static AlongContext Ctx(double start, double end, IProfileSource baseline, IProfileSource target = null)
        {
            return new AlongContext
            {
                RegionStart = start, RegionEnd = end, OriginElevation = 0.0,
                BaselineProfile = baseline,
                TargetProfile = name => target
            };
        }

        private static void AlongTests()
        {
            // Уровни: профиль 0 → 2 на 20 м, уровни 0.5, 1.0, 1.5 → пикеты 5, 10, 15, пары ±0.0005.
            var ramp = new PolylineProfile(0, 0, 20, 2);
            var levels = new LevelCrossingsRule { Target = "Top", BaseHeight = "0.5", StepHeight = "0.5", Count = "3", Description = "L" };
            List<double> st = AlongRules.ComputeRule(levels, Ctx(0, 20, ramp, ramp));
            Check(st.Count == 6, "уровни: 3 пересечения × пара = 6, получено " + st.Count);
            Check(st.SequenceEqual(new[] { 4.9995, 5.0005, 9.9995, 10.0005, 14.9995, 15.0005 }), "пикеты пар: " + string.Join(", ", st));

            // Уровень вне диапазона высот отрезка пропускается; цель не задана — правило молчит.
            var high = new LevelCrossingsRule { Target = "Top", BaseHeight = "5", StepHeight = "1", Count = "2" };
            Check(AlongRules.ComputeRule(high, Ctx(0, 20, ramp, ramp)).Count == 0, "уровни выше профиля не дают сечений");
            Check(AlongRules.ComputeRule(levels, Ctx(0, 20, ramp, null)).Count == 0, "цель не задана — сечений нет");

            // Область уже профиля: пересечения вне области отбрасываются.
            Check(AlongRules.ComputeRule(levels, Ctx(6, 12, ramp, ramp)).Count == 2, "уровни только внутри области (10 ± gap)");

            // Периодические: 5, 10, 15 в области 0..20 (границы не берутся).
            var periodic = new PeriodicRule { Step = "5", Offset = "0" };
            Check(AlongRules.ComputeRule(periodic, Ctx(0, 20, ramp)).SequenceEqual(new[] { 5.0, 10.0, 15.0 }), "периодические пикеты");
            Check(AlongRules.ComputeRule(new PeriodicRule { Step = "0" }, Ctx(0, 20, ramp)).Count == 0, "нулевой шаг не зацикливается");
            Near(AlongRules.ComputeRule(new PeriodicRule { Step = "4", Offset = "1" }, Ctx(10, 30, ramp))[0], 15.0, "смещение от начала области");

            // Изломы профиля: наклон, полка, наклон.
            var zig = new PolylineProfile(0, 0, 10, 1, 20, 1, 30, 0);
            List<double> br = AlongRules.ComputeRule(new ProfileBreaksRule { Target = "T" }, Ctx(0, 30, zig, zig));
            Check(br.SequenceEqual(new[] { 9.9995, 10.0005, 19.9995, 20.0005 }), "изломы профиля: " + string.Join(", ", br));

            // Переход у скачка в начале области.
            var stepProfile = new PolylineProfile(0, 0, 9.99, 0, 10, 1, 30, 1, 40, 1);
            var tr = new BoundaryTransitionRule { Offset = "0.5", Height = "0.3", Slope = "1.5", LevelHeight = "0.1", Levels = "2", Probe = "0.01" };
            List<double> tst = AlongRules.ComputeRule(tr, Ctx(10, 30, stepProfile));
            Check(tst.SequenceEqual(new[] { 10.5, 10.51, 10.5567, 10.68, 10.69 }), "переход в начале: " + string.Join(", ", tst));

            bool s, e;
            AlongRules.DetectSteps(stepProfile, 10, 30, 0.01, out s, out e);
            Check(s && !e, "DetectSteps: скачок в начале, в конце нет");

            // Скачок в конце: профиль падает сразу после границы 30.
            var endStep = new PolylineProfile(0, 1, 30, 1, 30.01, 0, 40, 0);
            AlongRules.DetectSteps(endStep, 10, 30, 0.01, out s, out e);
            Check(!s && e, "DetectSteps: скачок в конце");
            List<double> est = AlongRules.ComputeRule(tr, Ctx(10, 30, endStep));
            Check(est.Count == 5 && est.All(v => v > 10 && v < 30) && est.Max() < 29.6, "переход в конце — станции перед границей 30: " + string.Join(", ", est));

            // Без скачков переход ничего не добавляет.
            Check(AlongRules.ComputeRule(tr, Ctx(10, 30, new PolylineProfile(0, 1, 40, 1))).Count == 0, "нет скачка — нет сечений");

            // Защита от эха.
            Check(AlongRules.SameStations(new[] { 1.0, 2.0 }, new[] { 2.00005, 1.0 }, 1e-4), "SameStations: совпали с допуском");
            Check(!AlongRules.SameStations(new[] { 1.0 }, new[] { 1.0, 2.0 }, 1e-4), "SameStations: разное число");

            // Compute по всей модели: метки и порядок.
            SectionModel full = FullModel();
            AlongContext ctx = Ctx(0, 20, ramp, ramp);
            ctx.Scope.Set("Thick", 0.5);
            ctx.Scope.Set("Layers", 3.0);
            List<StationRequest> all = AlongRules.Compute(full, ctx);
            Check(all.Select(r => r.Station).SequenceEqual(all.Select(r => r.Station).OrderBy(v => v)), "запросы упорядочены по пикету");
            Check(all.Any(r => r.Description == "доп.сечения трубы") && all.Any(r => r.Description == "скачок засыпки"),
                  "у запросов есть метки правил");
        }

        // ------------------------------------------------------------------
        //  Проверка модели
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        //  Образцовая модель (та же, что собирает MseSa.Cli sample)
        // ------------------------------------------------------------------

        private static void SampleTests()
        {
            SectionModel wall = MseSa.Cli.SampleModels.LayerWall();
            Check(ModelValidator.Validate(wall).Count == 0, "образец проходит проверку без замечаний");
            Check(ModelJson.ToJson(ModelJson.FromJson(ModelJson.ToJson(wall))) == ModelJson.ToJson(wall), "образец переживает JSON");

            // Без целей: 4 слоя по параметру. Основание и облицовка по фигуре, четыре слоя засыпки.
            GeometryCollector g = RunModel(wall, new RunOptions());
            Check(g.Shapes.Count == 6, "без целей: 6 фигур (основание, облицовка, 4 слоя), получено " + g.Shapes.Count);
            Check(g.Links.Count(l => l.Codes.Contains("Георешётка")) == 4, "без целей: 4 георешётки");
            Near(g.Points.Max(p => p.Elevation), 1.8, "высота по параметрам: 4 × 0.45");
            Near(g.Points.Max(p => p.Offset), 3.3, "ширина по параметрам: облицовка + георешётки");

            // Верхний профиль задан: высота 1.0 — три слоя, верхний неполный, георешётки только на полных.
            var tv = new Dictionary<string, double> { { "TopProfile", 1.0 } };
            g = RunModel(wall, new RunOptions(), null, tv);
            Check(g.Shapes.Count == 5, "высота 1.0: 5 фигур (3 слоя), получено " + g.Shapes.Count);
            Check(g.Links.Count(l => l.Codes.Contains("Георешётка")) == 2, "высота 1.0: 2 георешётки (верхний слой неполный)");
            Near(g.Points.Max(p => p.Elevation), 1.0, "верх стены — по цели");
            Near(g.Shapes.Last().Vertices().Max(p => p.Elevation), 1.0, "верх последнего слоя упирается в профиль");

            // Граница засыпки задана: ширина берётся от цели.
            var bv = new Dictionary<string, double> { { "BackBoundary", 2.0 } };
            g = RunModel(wall, new RunOptions(), null, bv);
            Near(g.Points.Max(p => p.Offset), 2.0, "ширина — по границе засыпки");

            // Слева все смещения зеркалятся, высоты прежние.
            g = RunModel(wall, new RunOptions { Flip = -1.0 });
            Near(g.Points.Min(p => p.Offset), -3.3, "слева: смещения отрицательные");
            Near(g.Points.Max(p => p.Offset), 0.0, "слева: ничего правее оси");

            // Лицевая грань облицовки получила дополнительный код ребра.
            Check(g.Links.Any(l => l.Codes.Contains("Лицо")), "код «Лицо» на грани облицовки");

            // Правила вдоль коридора на образце: профиль растёт 0 → 2 на 20 м.
            var ramp = new PolylineProfile(0, 0, 20, 2);
            var ctx = Ctx(0, 20, ramp, ramp);
            ctx.Scope.Set("LayerStep", 0.45);
            ctx.Scope.Set("DrainStep", 5.0);
            List<StationRequest> st = AlongRules.Compute(wall, ctx);
            Check(st.Count(r => r.Description == "доп.сечения дренажа") == 3, "дренаж: сечения 5, 10, 15");
            Check(st.Count(r => r.Description == "скачок засыпки") == 8, "засыпка: 4 уровня (0.45…1.8) × пара = 8, получено " +
                  st.Count(r => r.Description == "скачок засыпки"));
        }

        private static List<Issue> Errors(SectionModel m)
        {
            return ModelValidator.Validate(m).Where(i => i.Severity == Severity.Error).ToList();
        }

        private static bool HasError(SectionModel m, string fragment)
        {
            return Errors(m).Any(i => i.Message.Contains(fragment) || i.Path.Contains(fragment));
        }

        private static void ValidationTests()
        {
            List<Issue> all = ModelValidator.Validate(FullModel());
            Check(all.Count == 0, "полная модель без замечаний: " + string.Join("; ", all));

            // Имена.
            var bad = FullModel();
            bad.Params[2].Name = "Шаг";
            Check(HasError(bad, "латиницы"), "русское имя параметра отвергается");

            bad = FullModel();
            bad.Params.Add(new ParamDef { Name = "Thick", Kind = ParamKind.Double, Default = 1.0 });
            Check(HasError(bad, "повторяется"), "повтор имени параметра");

            bad = FullModel();
            bad.Params.Add(new ParamDef { Name = "station", Kind = ParamKind.Double, Default = 1.0 });
            Check(HasError(bad, "зарезервировано"), "имя контекста занято");

            bad = FullModel();
            bad.Name = "1 Стена";
            Check(HasError(bad, "имя «1 Стена»"), "имя модели с цифры и с пробелом");

            bad = FullModel();
            bad.Targets.Add(new TargetDef { Name = "Layers", Kind = TargetKind.Offset });
            Check(HasError(bad, "совпадает с параметром"), "цель с именем параметра");

            // Выражения.
            bad = FullModel();
            ((PointStep)((IfStep)bad.Steps[1]).Then[0]).Elevation = "Heigth * 2";
            Check(HasError(bad, "Heigth"), "опечатка в имени называет это имя");

            bad = FullModel();
            ((PointStep)((IfStep)bad.Steps[1]).Then[0]).Offset = "1 +";
            Check(HasError(bad, "оборвано"), "синтаксическая ошибка выражения");

            bad = FullModel();
            bad.Steps.Add(new PointStep { Name = "Z", Offset = "i", Elevation = "0" });
            Check(HasError(bad, "«i»"), "счётчик цикла не виден за циклом");

            bad = FullModel();
            bad.Steps.Insert(0, new PointStep { Name = "Z", Offset = "Later.o", Elevation = "0" });
            Check(HasError(bad, "Later.o"), "точка используется до создания");

            bad = FullModel();
            bad.Steps.Add(new PointStep { Name = "Q", Offset = "0", Elevation = "0" });
            bad.Steps.Add(new PointStep { Name = "Z", Offset = "Q.x", Elevation = "0" });
            Check(HasError(bad, "поля «x»"), "неизвестное поле точки");

            bad = FullModel();
            bad.Steps.Add(new PointStep { Name = "Z", Offset = "D.o", Elevation = "0" });
            Check(HasError(bad, "D.o"), "точка из ветки if не видна снаружи");

            // Ссылки на точки.
            bad = FullModel();
            bad.Steps.Add(new LinkStep { From = "D", To = "Nope" });
            Check(HasError(bad, "Nope"), "связь на несуществующую точку");

            bad = FullModel();
            bad.Steps.Add(new PathStep { Points = { "D" } });
            Check(HasError(bad, "не меньше двух"), "цепочка из одной точки");

            // Переменные из let живут дальше своей строки.
            var lets = new SectionModel { Name = "L" };
            lets.Steps.Add(new LetStep { Name = "h", Value = "1" });
            lets.Steps.Add(new PointStep { Name = "P", Offset = "h", Elevation = "h + 1" });
            Check(Errors(lets).Count == 0, "переменная let доступна следующим шагам");

            var selfRef = new SectionModel { Name = "L" };
            selfRef.Steps.Add(new LetStep { Name = "h", Value = "h + 1" });
            Check(HasError(selfRef, "«h»"), "let не может ссылаться на себя до объявления");

            // Правила.
            bad = FullModel();
            ((LevelCrossingsRule)bad.Rules[0]).Target = "Missing";
            Check(HasError(bad, "Missing"), "правило на несуществующую цель");

            bad = FullModel();
            ((LevelCrossingsRule)bad.Rules[0]).Target = "Back";
            Check(HasError(bad, "не является целью-отметкой"), "правило на цель-смещение");

            bad = FullModel();
            bad.Rules[1].Description = "";
            Check(HasError(bad, "метка"), "правило без метки");

            bad = FullModel();
            bad.Rules[1].HalfGap = 0.0;
            Check(HasError(bad, "полузазор"), "нулевой полузазор");

            // Перечисления.
            bad = FullModel();
            bad.Params[0].Items.Add(new EnumItem { Key = "Right", Display = "Ещё", Value = 5 });
            Check(HasError(bad, "повторяется"), "повтор ключа элемента");

            // Предупреждения, не ошибки.
            var warn = FullModel();
            warn.Params.RemoveAt(0);
            List<Issue> w = ModelValidator.Validate(warn);
            Check(w.Any(i => i.Severity == Severity.Warning && i.Message.Contains("Side")) && !ModelValidator.HasErrors(w),
                  "нет параметра Side — предупреждение");

            var noShape = new SectionModel { Name = "N" };
            noShape.Params.Add(new ParamDef { Name = "Side", Kind = ParamKind.Enum, Items = { new EnumItem { Key = "R", Value = 0 } } });
            noShape.Steps.Add(new PointStep { Name = "P", Offset = "0", Elevation = "0" });
            Check(ModelValidator.Validate(noShape).Any(i => i.Message.Contains("фигуру")), "нет фигур — предупреждение");

            Check(ModelValidator.IsIdentifier("Width_2") && !ModelValidator.IsIdentifier("2W") && !ModelValidator.IsIdentifier("Ширина"),
                  "IsIdentifier");
        }
    }
}

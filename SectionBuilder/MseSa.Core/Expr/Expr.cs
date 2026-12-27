using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MseSa.Expr
{
    /// <summary>Ошибка разбора или вычисления выражения. Текст выражения и позиция — в сообщении.</summary>
    public sealed class ExprException : Exception
    {
        public ExprException(string message) : base(message) { }
    }

    /// <summary>Значение со своими полями: точка даёт P1.o и P1.e.</summary>
    public interface IMemberProvider
    {
        bool TryGetMember(string member, out object value);
    }

    /// <summary>
    /// Значение цели на другом пикете — <c>at(Имя, пикет)</c>. Кладётся в область видимости под именем
    /// <see cref="Name"/>; даёт его подсборка в коридоре. Нет поставщика (шаблон, предпросмотр) —
    /// берётся значение в текущем сечении.
    /// </summary>
    public sealed class TargetSampler
    {
        public const string Name = "@sample";
        private readonly Func<string, double, double> _read;

        public TargetSampler(Func<string, double, double> read) { _read = read; }

        public double Read(string target, double station) { return _read(target, station); }
    }

    /// <summary>
    /// Переменные выражений: цепочка областей видимости. Параметры, цели, контекст коридора
    /// (пикет, границы участка), переменные циклов и точки живут здесь.
    /// </summary>
    public sealed class Scope
    {
        private readonly Scope _parent;
        private readonly Dictionary<string, object> _vars = new Dictionary<string, object>(StringComparer.Ordinal);

        public Scope(Scope parent) { _parent = parent; }

        public Scope() : this(null) { }

        public Scope Parent { get { return _parent; } }

        /// <summary>Объявить (или перезаписать) переменную в ЭТОЙ области.</summary>
        public void Set(string name, object value)
        {
            _vars[name] = Normalize(value);
        }

        /// <summary>
        /// Присвоить: переменная, уже объявленная выше, обновляется там (так копятся суммы
        /// в циклах); нет такой — объявляется здесь.
        /// </summary>
        public void Assign(string name, object value)
        {
            for (Scope s = this; s != null; s = s._parent)
            {
                if (s._vars.ContainsKey(name))
                {
                    s._vars[name] = Normalize(value);
                    return;
                }
            }

            _vars[name] = Normalize(value);
        }

        public bool TryGet(string name, out object value)
        {
            for (Scope s = this; s != null; s = s._parent)
                if (s._vars.TryGetValue(name, out value)) return true;

            // P1.o — поле значения P1.
            int dot = name.LastIndexOf('.');
            if (dot > 0)
            {
                object owner;
                if (TryGet(name.Substring(0, dot), out owner))
                {
                    var provider = owner as IMemberProvider;
                    if (provider != null && provider.TryGetMember(name.Substring(dot + 1), out value)) return true;
                }
            }

            value = null;
            return false;
        }

        // Числа приводятся к double: в выражениях целых нет, иначе 1/2 дало бы 0.
        private static object Normalize(object v)
        {
            if (v is int) return (double)(int)v;
            if (v is long) return (double)(long)v;
            if (v is float) return (double)(float)v;
            return v;
        }
    }

    /// <summary>
    /// Выражения для параметров, координат и условий:
    /// числа, строки, true/false, + - * / % ^, сравнения, &amp;&amp; || !, ?:, функции.
    /// Имя может содержать точки и кириллицу (P1.o, Высота). Десятичный разделитель — точка.
    /// </summary>
    public static class Expression
    {
        private static readonly Dictionary<string, Node> Cache = new Dictionary<string, Node>(StringComparer.Ordinal);

        public static object Eval(string text, Scope scope)
        {
            Node node = Compile(text);
            try
            {
                return node.Eval(scope);
            }
            catch (ExprException ex)
            {
                throw new ExprException(ex.Message + " в выражении «" + text + "»");
            }
        }

        public static double EvalDouble(string text, Scope scope)
        {
            return ToDouble(Eval(text, scope), text);
        }

        public static bool EvalBool(string text, Scope scope)
        {
            return ToBool(Eval(text, scope), text);
        }

        public static string EvalString(string text, Scope scope)
        {
            object v = Eval(text, scope);
            if (v is string) return (string)v;
            if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
            if (v is bool) return (bool)v ? "true" : "false";
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>Проверить выражение без вычисления; null — всё в порядке, иначе текст ошибки.</summary>
        public static string Validate(string text)
        {
            try
            {
                Compile(text);
                return null;
            }
            catch (ExprException ex)
            {
                return ex.Message;
            }
        }

        /// <summary>Имена, которые выражение читает. Редактор по ним подсвечивает неизвестные.</summary>
        public static List<string> Names(string text)
        {
            var names = new List<string>();
            Compile(text).CollectNames(names);
            return names;
        }

        private static Node Compile(string text)
        {
            if (text == null) throw new ExprException("пустое выражение");

            lock (Cache)
            {
                Node cached;
                if (Cache.TryGetValue(text, out cached)) return cached;
            }

            Node node;
            try
            {
                node = new Parser(text).ParseAll();
            }
            catch (ExprException ex)
            {
                throw new ExprException(ex.Message + " в выражении «" + text + "»");
            }

            lock (Cache)
            {
                if (Cache.Count > 4096) Cache.Clear();
                Cache[text] = node;
            }

            return node;
        }

        internal static double ToDouble(object v, string text)
        {
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1.0 : 0.0;
            throw new ExprException("ожидалось число, получено «" + Convert.ToString(v, CultureInfo.InvariantCulture) +
                                    "» в выражении «" + text + "»");
        }

        internal static bool ToBool(object v, string text)
        {
            if (v is bool) return (bool)v;
            if (v is double) return Math.Abs((double)v) > 0.0;
            throw new ExprException("ожидалось условие, получено «" + Convert.ToString(v, CultureInfo.InvariantCulture) +
                                    "» в выражении «" + text + "»");
        }

        // ==================================================================
        //  УЗЛЫ
        // ==================================================================

        private abstract class Node
        {
            public abstract object Eval(Scope s);
            public virtual void CollectNames(List<string> names) { }
        }

        private sealed class Const : Node
        {
            private readonly object _v;
            public Const(object v) { _v = v; }
            public override object Eval(Scope s) { return _v; }
        }

        private sealed class Var : Node
        {
            private readonly string _name;
            public Var(string name) { _name = name; }

            public string Name { get { return _name; } }

            public override object Eval(Scope s)
            {
                object v;
                if (s != null && s.TryGet(_name, out v)) return v;
                throw new ExprException("неизвестное имя «" + _name + "»");
            }

            public override void CollectNames(List<string> names)
            {
                if (!names.Contains(_name)) names.Add(_name);
            }
        }

        private sealed class Unary : Node
        {
            private readonly string _op;
            private readonly Node _a;
            public Unary(string op, Node a) { _op = op; _a = a; }

            public override object Eval(Scope s)
            {
                object v = _a.Eval(s);
                if (_op == "!") return !ToBool(v, "!");
                double d = ToDouble(v, _op);
                return _op == "-" ? -d : d;
            }

            public override void CollectNames(List<string> names) { _a.CollectNames(names); }
        }

        private sealed class Binary : Node
        {
            private readonly string _op;
            private readonly Node _a, _b;
            public Binary(string op, Node a, Node b) { _op = op; _a = a; _b = b; }

            public override object Eval(Scope s)
            {
                // Логика вычисляется лениво: A && B не считает B, если A ложно.
                if (_op == "&&") return ToBool(_a.Eval(s), "&&") && ToBool(_b.Eval(s), "&&");
                if (_op == "||") return ToBool(_a.Eval(s), "||") || ToBool(_b.Eval(s), "||");

                object x = _a.Eval(s);
                object y = _b.Eval(s);

                if (_op == "==") return Equal(x, y);
                if (_op == "!=") return !Equal(x, y);

                if (_op == "+" && (x is string || y is string))
                    return Text(x) + Text(y);

                double a = ToDouble(x, _op);
                double b = ToDouble(y, _op);

                switch (_op)
                {
                    case "+": return a + b;
                    case "-": return a - b;
                    case "*": return a * b;
                    case "/":
                        if (b == 0.0) throw new ExprException("деление на ноль");
                        return a / b;
                    case "%":
                        if (b == 0.0) throw new ExprException("деление на ноль");
                        return a - b * Math.Floor(a / b);   // как mod: знак по делителю
                    case "^": return Math.Pow(a, b);
                    case "<": return a < b;
                    case "<=": return a <= b;
                    case ">": return a > b;
                    case ">=": return a >= b;
                }

                throw new ExprException("неизвестная операция " + _op);
            }

            public override void CollectNames(List<string> names) { _a.CollectNames(names); _b.CollectNames(names); }

            private static bool Equal(object x, object y)
            {
                if (x is double && y is double) return Math.Abs((double)x - (double)y) < 1e-12;
                if (x is bool && y is bool) return (bool)x == (bool)y;
                return string.Equals(Text(x), Text(y), StringComparison.Ordinal);
            }

            private static string Text(object v)
            {
                if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
                if (v is bool) return (bool)v ? "true" : "false";
                return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }

        private sealed class Cond : Node
        {
            private readonly Node _c, _a, _b;
            public Cond(Node c, Node a, Node b) { _c = c; _a = a; _b = b; }

            public override object Eval(Scope s)
            {
                return ToBool(_c.Eval(s), "?:") ? _a.Eval(s) : _b.Eval(s);
            }

            public override void CollectNames(List<string> names)
            {
                _c.CollectNames(names); _a.CollectNames(names); _b.CollectNames(names);
            }
        }

        private sealed class Call : Node
        {
            private readonly string _name;
            private readonly List<Node> _args;
            public Call(string name, List<Node> args) { _name = name; _args = args; }

            public override object Eval(Scope s)
            {
                // if(c, a, b) вычисляет только нужную ветку.
                if (_name == "if")
                {
                    if (_args.Count != 3) throw new ExprException("if(условие, да, нет) принимает три аргумента");
                    return ToBool(_args[0].Eval(s), "if") ? _args[1].Eval(s) : _args[2].Eval(s);
                }

                if (_name == "at")
                {
                    var target = _args.Count == 2 ? _args[0] as Var : null;
                    if (target == null) throw new ExprException("at(цель, пикет): первым идёт имя цели");

                    double station = ToDouble(_args[1].Eval(s), "at");
                    object sampler;
                    if (s.TryGet(TargetSampler.Name, out sampler))
                        return ((TargetSampler)sampler).Read(target.Name, station);
                    return ToDouble(target.Eval(s), "at");
                }

                var values = new double[_args.Count];
                for (int i = 0; i < values.Length; i++)
                    values[i] = ToDouble(_args[i].Eval(s), _name);

                return Functions.Invoke(_name, values);
            }

            public override void CollectNames(List<string> names)
            {
                foreach (Node a in _args) a.CollectNames(names);
            }
        }

        // ==================================================================
        //  ФУНКЦИИ
        // ==================================================================

        private static class Functions
        {
            private const double Deg = Math.PI / 180.0;

            public static object Invoke(string name, double[] a)
            {
                switch (name)
                {
                    case "abs": Need(name, a, 1); return Math.Abs(a[0]);
                    case "sqrt": Need(name, a, 1); return Math.Sqrt(a[0]);
                    case "sign": Need(name, a, 1); return (double)Math.Sign(a[0]);
                    case "floor": Need(name, a, 1); return Math.Floor(a[0]);
                    case "ceil": Need(name, a, 1); return Math.Ceiling(a[0]);
                    case "trunc": Need(name, a, 1); return Math.Truncate(a[0]);
                    case "exp": Need(name, a, 1); return Math.Exp(a[0]);
                    case "log": Need(name, a, 1); return Math.Log(a[0]);
                    case "isnan": Need(name, a, 1); return double.IsNaN(a[0]);

                    case "round":
                        if (a.Length == 1) return Math.Round(a[0], MidpointRounding.AwayFromZero);
                        Need(name, a, 2);
                        return Math.Round(a[0], (int)a[1], MidpointRounding.AwayFromZero);

                    case "min": AtLeast(name, a, 2); return Fold(a, Math.Min);
                    case "max": AtLeast(name, a, 2); return Fold(a, Math.Max);

                    case "pow": Need(name, a, 2); return Math.Pow(a[0], a[1]);
                    case "mod":
                        Need(name, a, 2);
                        if (a[1] == 0.0) throw new ExprException("деление на ноль в mod");
                        return a[0] - a[1] * Math.Floor(a[0] / a[1]);
                    case "clamp": Need(name, a, 3); return Math.Max(a[1], Math.Min(a[2], a[0]));

                    // Тригонометрия в радианах; суффикс d — в градусах (углы в чертежах чаще градусы).
                    case "sin": Need(name, a, 1); return Math.Sin(a[0]);
                    case "cos": Need(name, a, 1); return Math.Cos(a[0]);
                    case "tan": Need(name, a, 1); return Math.Tan(a[0]);
                    case "asin": Need(name, a, 1); return Math.Asin(a[0]);
                    case "acos": Need(name, a, 1); return Math.Acos(a[0]);
                    case "atan": Need(name, a, 1); return Math.Atan(a[0]);
                    case "atan2": Need(name, a, 2); return Math.Atan2(a[0], a[1]);

                    case "sind": Need(name, a, 1); return Math.Sin(a[0] * Deg);
                    case "cosd": Need(name, a, 1); return Math.Cos(a[0] * Deg);
                    case "tand": Need(name, a, 1); return Math.Tan(a[0] * Deg);
                    case "asind": Need(name, a, 1); return Math.Asin(a[0]) / Deg;
                    case "acosd": Need(name, a, 1); return Math.Acos(a[0]) / Deg;
                    case "atand": Need(name, a, 1); return Math.Atan(a[0]) / Deg;
                    case "rad": Need(name, a, 1); return a[0] * Deg;
                    case "deg": Need(name, a, 1); return a[0] / Deg;
                }

                throw new ExprException("неизвестная функция «" + name + "»");
            }

            private static double Fold(double[] a, Func<double, double, double> f)
            {
                double r = a[0];
                for (int i = 1; i < a.Length; i++) r = f(r, a[i]);
                return r;
            }

            private static void Need(string name, double[] a, int n)
            {
                if (a.Length != n)
                    throw new ExprException("функция " + name + " принимает " + n + " арг., передано " + a.Length);
            }

            private static void AtLeast(string name, double[] a, int n)
            {
                if (a.Length < n)
                    throw new ExprException("функция " + name + " принимает не меньше " + n + " арг.");
            }
        }

        // ==================================================================
        //  РАЗБОР
        // ==================================================================

        private enum T { Num, Str, Id, Op, End }

        private struct Token
        {
            public T Type;
            public string Text;
            public double Number;
            public int Pos;
        }

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;
            private Token _cur;

            public Parser(string s) { _s = s; Next(); }

            public Node ParseAll()
            {
                if (_cur.Type == T.End) throw new ExprException("пустое выражение");

                Node n = ParseCond();
                if (_cur.Type != T.End) throw Err("лишний текст «" + _cur.Text + "»");
                return n;
            }

            private ExprException Err(string message)
            {
                return new ExprException(message + " (позиция " + (_cur.Pos + 1) + ")");
            }

            // ---- лексер ----

            private static bool IsIdStart(char c) { return char.IsLetter(c) || c == '_'; }
            private static bool IsIdPart(char c) { return char.IsLetterOrDigit(c) || c == '_' || c == '.'; }

            private void Next()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;

                _cur = new Token { Pos = _i };
                if (_i >= _s.Length) { _cur.Type = T.End; _cur.Text = ""; return; }

                char c = _s[_i];

                if (char.IsDigit(c) || (c == '.' && _i + 1 < _s.Length && char.IsDigit(_s[_i + 1])))
                {
                    int start = _i;
                    while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;

                    // 1e-3, 2E5
                    if (_i < _s.Length && (_s[_i] == 'e' || _s[_i] == 'E'))
                    {
                        int save = _i;
                        _i++;
                        if (_i < _s.Length && (_s[_i] == '+' || _s[_i] == '-')) _i++;
                        if (_i < _s.Length && char.IsDigit(_s[_i]))
                            while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
                        else
                            _i = save;
                    }

                    string text = _s.Substring(start, _i - start);
                    double d;
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                        throw new ExprException("неверное число «" + text + "» (позиция " + (start + 1) + ")");

                    _cur.Type = T.Num; _cur.Number = d; _cur.Text = text;
                    return;
                }

                if (c == '"' || c == '\'')
                {
                    int start = ++_i;
                    while (_i < _s.Length && _s[_i] != c) _i++;
                    if (_i >= _s.Length) throw new ExprException("строка не закрыта (позиция " + start + ")");

                    _cur.Type = T.Str; _cur.Text = _s.Substring(start, _i - start);
                    _i++;
                    return;
                }

                if (IsIdStart(c))
                {
                    int start = _i;
                    while (_i < _s.Length && IsIdPart(_s[_i])) _i++;

                    // Точка в конце — не часть имени.
                    while (_i > start + 1 && _s[_i - 1] == '.') _i--;

                    _cur.Type = T.Id; _cur.Text = _s.Substring(start, _i - start);
                    return;
                }

                string two = _i + 1 < _s.Length ? _s.Substring(_i, 2) : null;
                if (two == "==" || two == "!=" || two == "<=" || two == ">=" || two == "&&" || two == "||")
                {
                    _cur.Type = T.Op; _cur.Text = two; _i += 2;
                    return;
                }

                if ("+-*/%^()<>!,?:".IndexOf(c) >= 0)
                {
                    _cur.Type = T.Op; _cur.Text = c.ToString(); _i++;
                    return;
                }

                throw new ExprException("неожиданный символ «" + c + "» (позиция " + (_i + 1) + ")");
            }

            private bool IsOp(string op) { return _cur.Type == T.Op && _cur.Text == op; }

            private bool IsWord(string w)
            {
                return _cur.Type == T.Id && string.Equals(_cur.Text, w, StringComparison.OrdinalIgnoreCase);
            }

            private void Expect(string op)
            {
                if (!IsOp(op)) throw Err("ожидалось «" + op + "»");
                Next();
            }

            // ---- грамматика ----

            private Node ParseCond()
            {
                Node c = ParseOr();
                if (!IsOp("?")) return c;

                Next();
                Node a = ParseCond();
                Expect(":");
                Node b = ParseCond();
                return new Cond(c, a, b);
            }

            private Node ParseOr()
            {
                Node n = ParseAnd();
                while (IsOp("||") || IsWord("or")) { Next(); n = new Binary("||", n, ParseAnd()); }
                return n;
            }

            private Node ParseAnd()
            {
                Node n = ParseEq();
                while (IsOp("&&") || IsWord("and")) { Next(); n = new Binary("&&", n, ParseEq()); }
                return n;
            }

            private Node ParseEq()
            {
                Node n = ParseRel();
                while (IsOp("==") || IsOp("!="))
                {
                    string op = _cur.Text; Next();
                    n = new Binary(op, n, ParseRel());
                }

                return n;
            }

            private Node ParseRel()
            {
                Node n = ParseAdd();
                while (IsOp("<") || IsOp("<=") || IsOp(">") || IsOp(">="))
                {
                    string op = _cur.Text; Next();
                    n = new Binary(op, n, ParseAdd());
                }

                return n;
            }

            private Node ParseAdd()
            {
                Node n = ParseMul();
                while (IsOp("+") || IsOp("-"))
                {
                    string op = _cur.Text; Next();
                    n = new Binary(op, n, ParseMul());
                }

                return n;
            }

            private Node ParseMul()
            {
                Node n = ParseUnary();
                while (IsOp("*") || IsOp("/") || IsOp("%"))
                {
                    string op = _cur.Text; Next();
                    n = new Binary(op, n, ParseUnary());
                }

                return n;
            }

            private Node ParseUnary()
            {
                if (IsOp("-") || IsOp("+") || IsOp("!") || IsWord("not"))
                {
                    string op = _cur.Text == "not" || _cur.Text == "NOT" ? "!" : _cur.Text;
                    Next();
                    return new Unary(op, ParseUnary());
                }

                return ParsePow();
            }

            // Степень правоассоциативна и сильнее унарного минуса: -2^2 = -4, 2^3^2 = 2^9.
            private Node ParsePow()
            {
                Node b = ParsePrimary();
                if (IsOp("^"))
                {
                    Next();
                    return new Binary("^", b, ParseUnary());
                }

                return b;
            }

            private Node ParsePrimary()
            {
                switch (_cur.Type)
                {
                    case T.Num:
                    {
                        var n = new Const(_cur.Number);
                        Next();
                        return n;
                    }
                    case T.Str:
                    {
                        var n = new Const(_cur.Text);
                        Next();
                        return n;
                    }
                    case T.Id:
                    {
                        string name = _cur.Text;
                        Next();

                        if (string.Equals(name, "true", StringComparison.OrdinalIgnoreCase)) return new Const(true);
                        if (string.Equals(name, "false", StringComparison.OrdinalIgnoreCase)) return new Const(false);
                        if (string.Equals(name, "pi", StringComparison.OrdinalIgnoreCase)) return new Const(Math.PI);
                        if (string.Equals(name, "nan", StringComparison.OrdinalIgnoreCase)) return new Const(double.NaN);

                        if (IsOp("("))
                        {
                            Next();
                            var args = new List<Node>();
                            if (!IsOp(")"))
                            {
                                args.Add(ParseCond());
                                while (IsOp(",")) { Next(); args.Add(ParseCond()); }
                            }

                            Expect(")");
                            return new Call(name, args);
                        }

                        return new Var(name);
                    }
                    case T.Op:
                        if (IsOp("("))
                        {
                            Next();
                            Node n = ParseCond();
                            Expect(")");
                            return n;
                        }

                        break;
                }

                throw Err(_cur.Type == T.End ? "выражение оборвано" : "неожиданное «" + _cur.Text + "»");
            }
        }
    }
}

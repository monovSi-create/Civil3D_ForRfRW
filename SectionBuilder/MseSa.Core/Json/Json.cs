using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MseSa.Json
{
    /// <summary>
    /// Минимальный JSON без внешних зависимостей. Ядро встраивается в DLL подсборки,
    /// которая живёт внутри Civil 3D, — тащить туда Newtonsoft.Json или System.Text.Json
    /// значит ловить конфликты версий с самим Civil.
    ///
    /// Значения: null, bool, double, string, List&lt;object&gt;, Dictionary&lt;string, object&gt;.
    /// Порядок ключей объекта сохраняется (Dictionary без удалений перечисляется в порядке вставки).
    /// </summary>
    public static class JsonText
    {
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException("text");

            var p = new Parser(text);
            p.SkipSpace();
            object v = p.ReadValue();
            p.SkipSpace();
            if (!p.End) throw p.Error("лишний текст после значения");
            return v;
        }

        public static string Write(object value, bool indent)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, indent, 0);
            return sb.ToString();
        }

        // -------- доступ к полям с умолчанием: файлы правят руками, падать на пропуске поля нельзя --------

        public static Dictionary<string, object> AsObject(object v)
        {
            return v as Dictionary<string, object>;
        }

        public static List<object> AsList(object v)
        {
            return v as List<object>;
        }

        public static string GetString(Dictionary<string, object> o, string key, string fallback)
        {
            object v;
            if (o != null && o.TryGetValue(key, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return fallback;
        }

        public static double GetDouble(Dictionary<string, object> o, string key, double fallback)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return fallback;
            if (v is double) return (double)v;
            double d;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture),
                                   NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : fallback;
        }

        public static int GetInt(Dictionary<string, object> o, string key, int fallback)
        {
            return (int)Math.Round(GetDouble(o, key, fallback));
        }

        public static bool GetBool(Dictionary<string, object> o, string key, bool fallback)
        {
            object v;
            if (o == null || !o.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            bool b;
            return bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out b) ? b : fallback;
        }

        public static List<object> GetList(Dictionary<string, object> o, string key)
        {
            object v;
            if (o != null && o.TryGetValue(key, out v)) return v as List<object>;
            return null;
        }

        public static Dictionary<string, object> GetObject(Dictionary<string, object> o, string key)
        {
            object v;
            if (o != null && o.TryGetValue(key, out v)) return v as Dictionary<string, object>;
            return null;
        }

        public static List<string> GetStrings(Dictionary<string, object> o, string key)
        {
            var result = new List<string>();
            List<object> list = GetList(o, key);
            if (list != null)
                foreach (object item in list)
                    result.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
            return result;
        }

        // ------------------------------------------------------------------
        //  ЗАПИСЬ
        // ------------------------------------------------------------------

        private static void WriteValue(StringBuilder sb, object v, bool indent, int level)
        {
            if (v == null) { sb.Append("null"); return; }

            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }

            if (v is string) { WriteString(sb, (string)v); return; }

            if (v is double || v is float || v is int || v is long || v is short || v is decimal)
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            var list = v as List<object>;
            if (list != null)
            {
                if (list.Count == 0) { sb.Append("[]"); return; }

                // Короткие списки из чисел и строк — в одну строку, чтобы файл читался.
                bool flat = indent && list.TrueForAll(x => x == null || x is string || x is double || x is bool || x is int);
                sb.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0) sb.Append(flat ? ", " : ",");
                    if (indent && !flat) { sb.AppendLine(); Indent(sb, level + 1); }
                    WriteValue(sb, list[i], indent, level + 1);
                }

                if (indent && !flat) { sb.AppendLine(); Indent(sb, level); }
                sb.Append(']');
                return;
            }

            var obj = v as Dictionary<string, object>;
            if (obj != null)
            {
                if (obj.Count == 0) { sb.Append("{}"); return; }

                sb.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in obj)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    if (indent) { sb.AppendLine(); Indent(sb, level + 1); }
                    WriteString(sb, kv.Key);
                    sb.Append(indent ? ": " : ":");
                    WriteValue(sb, kv.Value, indent, level + 1);
                }

                if (indent) { sb.AppendLine(); Indent(sb, level); }
                sb.Append('}');
                return;
            }

            throw new InvalidOperationException("JSON: неподдерживаемый тип " + v.GetType().Name);
        }

        private static void Indent(StringBuilder sb, int level)
        {
            sb.Append(' ', level * 2);
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }

            sb.Append('"');
        }

        // ------------------------------------------------------------------
        //  РАЗБОР
        // ------------------------------------------------------------------

        private sealed class Parser
        {
            private readonly string _s;
            private int _i;

            public Parser(string s) { _s = s; }

            public bool End { get { return _i >= _s.Length; } }

            public Exception Error(string message)
            {
                // Строка и столбец — чтобы найти место в файле, который правили руками.
                int line = 1, col = 1;
                for (int k = 0; k < _i && k < _s.Length; k++)
                {
                    if (_s[k] == '\n') { line++; col = 1; } else col++;
                }

                return new FormatException("JSON: " + message + " (строка " + line + ", столбец " + col + ")");
            }

            public void SkipSpace()
            {
                while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
            }

            public object ReadValue()
            {
                if (End) throw Error("неожиданный конец");

                char c = _s[_i];
                if (c == '{') return ReadObject();
                if (c == '[') return ReadList();
                if (c == '"') return ReadString();
                if (c == 't') { Expect("true"); return true; }
                if (c == 'f') { Expect("false"); return false; }
                if (c == 'n') { Expect("null"); return null; }
                if (c == '-' || char.IsDigit(c)) return ReadNumber();

                throw Error("неожиданный символ '" + c + "'");
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw Error("ожидалось " + word);
                _i += word.Length;
            }

            private object ReadNumber()
            {
                int start = _i;
                if (_s[_i] == '-') _i++;
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == 'e' ||
                                          _s[_i] == 'E' || _s[_i] == '+' || _s[_i] == '-')) _i++;

                double d;
                if (!double.TryParse(_s.Substring(start, _i - start), NumberStyles.Float,
                                     CultureInfo.InvariantCulture, out d))
                {
                    _i = start;
                    throw Error("неверное число");
                }

                return d;
            }

            private string ReadString()
            {
                _i++; // "
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw Error("строка не закрыта");

                    char c = _s[_i++];
                    if (c == '"') break;

                    if (c != '\\') { sb.Append(c); continue; }

                    if (End) throw Error("оборванная escape-последовательность");
                    char e = _s[_i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw Error("оборванная \\u-последовательность");
                            sb.Append((char)Convert.ToInt32(_s.Substring(_i, 4), 16));
                            _i += 4;
                            break;
                        default: throw Error("неизвестная escape-последовательность \\" + e);
                    }
                }

                return sb.ToString();
            }

            private List<object> ReadList()
            {
                _i++; // [
                var list = new List<object>();
                SkipSpace();
                if (!End && _s[_i] == ']') { _i++; return list; }

                while (true)
                {
                    SkipSpace();
                    list.Add(ReadValue());
                    SkipSpace();
                    if (End) throw Error("список не закрыт");

                    char c = _s[_i++];
                    if (c == ']') return list;
                    if (c != ',') { _i--; throw Error("ожидалась запятая или ]"); }
                }
            }

            private Dictionary<string, object> ReadObject()
            {
                _i++; // {
                var obj = new Dictionary<string, object>();
                SkipSpace();
                if (!End && _s[_i] == '}') { _i++; return obj; }

                while (true)
                {
                    SkipSpace();
                    if (End || _s[_i] != '"') throw Error("ожидался ключ в кавычках");

                    string key = ReadString();
                    SkipSpace();
                    if (End || _s[_i] != ':') throw Error("ожидалось двоеточие");
                    _i++;
                    SkipSpace();
                    obj[key] = ReadValue();
                    SkipSpace();
                    if (End) throw Error("объект не закрыт");

                    char c = _s[_i++];
                    if (c == '}') return obj;
                    if (c != ',') { _i--; throw Error("ожидалась запятая или }"); }
                }
            }
        }
    }
}

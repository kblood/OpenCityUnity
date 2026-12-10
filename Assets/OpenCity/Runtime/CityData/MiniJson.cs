using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenCity.CityData
{
    /// <summary>
    /// A small strict JSON reader for the city export (engine-free: no UnityEngine, no Newtonsoft). Objects become
    /// Dictionary&lt;string, object&gt; (insertion order kept by a side list is not needed), arrays List&lt;object&gt;, numbers
    /// double (parsed with the invariant culture, round-trip exact for what JSON.stringify writes), strings, bools, null.
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string text)
        {
            var p = new Parser(text);
            p.Ws();
            object value = p.Value();
            p.Ws();
            if (p.Pos != text.Length) throw p.Error("trailing characters");
            return value;
        }

        sealed class Parser
        {
            readonly string s;
            public int Pos;
            readonly StringBuilder sb = new StringBuilder();

            public Parser(string text) { s = text; }

            public FormatException Error(string what) => new FormatException($"JSON: {what} at {Pos}");

            public void Ws() { while (Pos < s.Length && (s[Pos] == ' ' || s[Pos] == '\n' || s[Pos] == '\r' || s[Pos] == '\t')) Pos++; }

            public object Value()
            {
                if (Pos >= s.Length) throw Error("unexpected end");
                char c = s[Pos];
                switch (c)
                {
                    case '{': return Obj();
                    case '[': return Arr();
                    case '"': return Str();
                    case 't': Word("true"); return true;
                    case 'f': Word("false"); return false;
                    case 'n': Word("null"); return null;
                    default: return Num();
                }
            }

            void Word(string w)
            {
                if (string.CompareOrdinal(s, Pos, w, 0, w.Length) != 0) throw Error($"expected {w}");
                Pos += w.Length;
            }

            Dictionary<string, object> Obj()
            {
                var d = new Dictionary<string, object>(StringComparer.Ordinal);
                Pos++;
                Ws();
                if (Pos < s.Length && s[Pos] == '}') { Pos++; return d; }
                for (;;)
                {
                    Ws();
                    if (Pos >= s.Length || s[Pos] != '"') throw Error("expected a key");
                    string k = Str();
                    Ws();
                    if (Pos >= s.Length || s[Pos] != ':') throw Error("expected :");
                    Pos++;
                    Ws();
                    d[k] = Value();
                    Ws();
                    if (Pos >= s.Length) throw Error("unexpected end in object");
                    if (s[Pos] == ',') { Pos++; continue; }
                    if (s[Pos] == '}') { Pos++; return d; }
                    throw Error("expected , or }");
                }
            }

            List<object> Arr()
            {
                var a = new List<object>();
                Pos++;
                Ws();
                if (Pos < s.Length && s[Pos] == ']') { Pos++; return a; }
                for (;;)
                {
                    Ws();
                    a.Add(Value());
                    Ws();
                    if (Pos >= s.Length) throw Error("unexpected end in array");
                    if (s[Pos] == ',') { Pos++; continue; }
                    if (s[Pos] == ']') { Pos++; return a; }
                    throw Error("expected , or ]");
                }
            }

            string Str()
            {
                Pos++;
                sb.Clear();
                while (Pos < s.Length)
                {
                    char c = s[Pos++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (Pos >= s.Length) break;
                    char e = s[Pos++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (Pos + 4 > s.Length) throw Error("bad \\u escape");
                            sb.Append((char)int.Parse(s.Substring(Pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            Pos += 4;
                            break;
                        default: throw Error($"bad escape \\{e}");
                    }
                }
                throw Error("unterminated string");
            }

            double Num()
            {
                int start = Pos;
                while (Pos < s.Length && "+-0123456789.eE".IndexOf(s[Pos]) >= 0) Pos++;
                if (start == Pos) throw Error($"unexpected '{s[Pos]}'");
                return double.Parse(s.Substring(start, Pos - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>Typed reads over MiniJson values, failing with the key name.</summary>
    public static class Jn
    {
        public static Dictionary<string, object> Obj(object o, string what = "value") =>
            o as Dictionary<string, object> ?? throw new FormatException($"{what} is not an object");

        public static List<object> Arr(object o, string what = "value") =>
            o as List<object> ?? throw new FormatException($"{what} is not an array");

        public static object Get(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out object v) ? v : throw new FormatException($"missing key {key}");

        public static object Opt(Dictionary<string, object> d, string key) => d.TryGetValue(key, out object v) ? v : null;

        public static double Num(Dictionary<string, object> d, string key) => Get(d, key) is double v ? v : throw new FormatException($"{key} is not a number");

        public static double Num(Dictionary<string, object> d, string key, double fallback) => Opt(d, key) is double v ? v : fallback;

        public static string Str(Dictionary<string, object> d, string key) => Get(d, key) as string ?? throw new FormatException($"{key} is not a string");

        public static string OptStr(Dictionary<string, object> d, string key) => Opt(d, key) as string;

        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key) => Obj(Get(d, key), key);

        public static List<object> Arr(Dictionary<string, object> d, string key) => Arr(Get(d, key), key);

        public static double[] Nums(object o, string what = "value")
        {
            var a = Arr(o, what);
            var r = new double[a.Count];
            for (int i = 0; i < r.Length; i++) r[i] = a[i] is double v ? v : throw new FormatException($"{what}[{i}] is not a number");
            return r;
        }
    }
}

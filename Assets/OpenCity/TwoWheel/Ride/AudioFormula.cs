using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// The small formula language of Resources/TwoWheelAudio/two-wheel-audio.json, evaluated as written so the numbers stay in
    /// the JSON: "cos(t * pi/2), t = clamp01((rpm - 4000) / 1000); stop the source below 1250". The text before the first ';'
    /// is the expression, then optional ", name = expression" bindings (evaluated first, in order); the rest is a note.
    /// Numbers, variables, + - * / ^, parentheses, a juxtaposed product ("2 pi r"), the constant pi and the functions
    /// clamp01, clamp, smoothstep (GLSL order: edge0, edge1, x), pow, sin, cos, sqrt, abs, min, max.
    /// </summary>
    public sealed class AudioFormula
    {
        public string Text { get; }
        readonly Node main;
        readonly List<(string name, Node value)> bindings = new List<(string, Node)>();

        public AudioFormula(string text)
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
            string body = text;
            int semi = body.IndexOf(';');
            if (semi >= 0) body = body.Substring(0, semi);
            string[] parts = SplitTopLevel(body);
            main = new Parser(parts[0]).ParseAll();
            for (int i = 1; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq < 0) throw new FormatException($"'{parts[i].Trim()}' in \"{text}\" is not a 'name = expression' binding");
                string name = parts[i].Substring(0, eq).Trim();
                bindings.Add((name, new Parser(parts[i].Substring(eq + 1)).ParseAll()));
            }
        }

        /// <summary>The value with <paramref name="vars"/> (the bindings are added to a copy).</summary>
        public double Evaluate(IReadOnlyDictionary<string, double> vars)
        {
            if (bindings.Count == 0) return main.Eval(vars);
            var scope = new Dictionary<string, double>();
            foreach (var kv in vars) scope[kv.Key] = kv.Value;
            foreach (var (name, value) in bindings) scope[name] = value.Eval(scope);
            return main.Eval(scope);
        }

        /// <summary>Every variable the formula reads that no binding of its own defines.</summary>
        public IEnumerable<string> FreeVariables()
        {
            var seen = new HashSet<string>();
            var bound = new HashSet<string>();
            foreach (var (name, value) in bindings) { value.Collect(seen, bound); bound.Add(name); }
            main.Collect(seen, bound);
            return seen;
        }

        static string[] SplitTopLevel(string s)
        {
            var parts = new List<string>();
            int depth = 0, start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0) { parts.Add(s.Substring(start, i - start)); start = i + 1; }
            }
            parts.Add(s.Substring(start));
            return parts.ToArray();
        }

        abstract class Node
        {
            public abstract double Eval(IReadOnlyDictionary<string, double> vars);
            public virtual void Collect(HashSet<string> free, HashSet<string> bound) { }
        }

        sealed class Num : Node
        {
            readonly double v;
            public Num(double v) => this.v = v;
            public override double Eval(IReadOnlyDictionary<string, double> vars) => v;
        }

        sealed class Var : Node
        {
            readonly string name;
            public Var(string name) => this.name = name;
            public override double Eval(IReadOnlyDictionary<string, double> vars)
            {
                if (vars != null && vars.TryGetValue(name, out double v)) return v;
                throw new KeyNotFoundException($"audio formula variable '{name}' has no value");
            }
            public override void Collect(HashSet<string> free, HashSet<string> bound) { if (!bound.Contains(name)) free.Add(name); }
        }

        sealed class Unary : Node
        {
            readonly Node a;
            public Unary(Node a) => this.a = a;
            public override double Eval(IReadOnlyDictionary<string, double> vars) => -a.Eval(vars);
            public override void Collect(HashSet<string> free, HashSet<string> bound) => a.Collect(free, bound);
        }

        sealed class Binary : Node
        {
            readonly char op;
            readonly Node a, b;
            public Binary(char op, Node a, Node b) { this.op = op; this.a = a; this.b = b; }
            public override double Eval(IReadOnlyDictionary<string, double> vars)
            {
                double x = a.Eval(vars), y = b.Eval(vars);
                switch (op)
                {
                    case '+': return x + y;
                    case '-': return x - y;
                    case '*': return x * y;
                    case '/': return x / y;
                    default: return Math.Pow(x, y);
                }
            }
            public override void Collect(HashSet<string> free, HashSet<string> bound) { a.Collect(free, bound); b.Collect(free, bound); }
        }

        sealed class Call : Node
        {
            readonly string name;
            readonly Node[] args;
            public Call(string name, Node[] args)
            {
                int want = name switch
                {
                    "clamp01" or "sin" or "cos" or "sqrt" or "abs" => 1,
                    "pow" or "min" or "max" => 2,
                    "clamp" or "smoothstep" => 3,
                    _ => throw new FormatException($"unknown audio formula function '{name}'"),
                };
                if (args.Length != want) throw new FormatException($"{name} takes {want} argument(s), not {args.Length}");
                this.name = name;
                this.args = args;
            }

            public override double Eval(IReadOnlyDictionary<string, double> vars)
            {
                double A(int i) => args[i].Eval(vars);
                switch (name)
                {
                    case "clamp01": return Math.Clamp(A(0), 0, 1);
                    case "sin": return Math.Sin(A(0));
                    case "cos": return Math.Cos(A(0));
                    case "sqrt": return Math.Sqrt(Math.Max(0, A(0)));
                    case "abs": return Math.Abs(A(0));
                    case "pow": return Math.Pow(Math.Max(0, A(0)), A(1));
                    case "min": return Math.Min(A(0), A(1));
                    case "max": return Math.Max(A(0), A(1));
                    case "clamp": return Math.Clamp(A(0), A(1), A(2));
                    default:
                    {
                        double e0 = A(0), e1 = A(1), x = A(2);
                        double t = e1 == e0 ? (x < e0 ? 0 : 1) : Math.Clamp((x - e0) / (e1 - e0), 0, 1);
                        return t * t * (3 - 2 * t);
                    }
                }
            }

            public override void Collect(HashSet<string> free, HashSet<string> bound) { foreach (var a in args) a.Collect(free, bound); }
        }

        sealed class Parser
        {
            readonly string s;
            int i;
            public Parser(string s) => this.s = s;

            public Node ParseAll()
            {
                Node n = Sum();
                Skip();
                if (i < s.Length) throw new FormatException($"unexpected '{s.Substring(i)}' in audio formula \"{s.Trim()}\"");
                return n;
            }

            void Skip() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
            char Peek() { Skip(); return i < s.Length ? s[i] : '\0'; }

            Node Sum()
            {
                Node n = Product();
                while (true)
                {
                    char c = Peek();
                    if (c != '+' && c != '-') return n;
                    i++;
                    n = new Binary(c, n, Product());
                }
            }

            Node Product()
            {
                Node n = Power();
                while (true)
                {
                    char c = Peek();
                    if (c == '*' || c == '/') { i++; n = new Binary(c, n, Power()); }
                    // juxtaposition: "2 pi r" is 2 * pi * r
                    else if (c == '(' || char.IsLetter(c) || char.IsDigit(c) || c == '.') n = new Binary('*', n, Power());
                    else return n;
                }
            }

            Node Power()
            {
                Node n = Unary();
                if (Peek() == '^') { i++; return new Binary('^', n, Power()); }
                return n;
            }

            Node Unary()
            {
                char c = Peek();
                if (c == '-') { i++; return new Unary(Unary()); }
                if (c == '+') { i++; return Unary(); }
                return Atom();
            }

            Node Atom()
            {
                char c = Peek();
                if (c == '(')
                {
                    i++;
                    Node n = Sum();
                    if (Peek() != ')') throw new FormatException($"missing ')' in audio formula \"{s.Trim()}\"");
                    i++;
                    return n;
                }
                if (char.IsDigit(c) || c == '.')
                {
                    int start = i;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                    if (i < s.Length && (s[i] == 'e' || s[i] == 'E') && i + 1 < s.Length && (char.IsDigit(s[i + 1]) || s[i + 1] == '-'))
                    {
                        i += 2;
                        while (i < s.Length && char.IsDigit(s[i])) i++;
                    }
                    return new Num(double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture));
                }
                if (char.IsLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    string name = s.Substring(start, i - start);
                    if (Peek() == '(')
                    {
                        i++;
                        var args = new List<Node>();
                        if (Peek() != ')')
                        {
                            while (true)
                            {
                                args.Add(Sum());
                                char d = Peek();
                                if (d == ',') { i++; continue; }
                                break;
                            }
                        }
                        if (Peek() != ')') throw new FormatException($"missing ')' after {name}( in audio formula \"{s.Trim()}\"");
                        i++;
                        return new Call(name, args.ToArray());
                    }
                    return name == "pi" ? new Num(Math.PI) : new Var(name);
                }
                throw new FormatException($"unexpected '{(i < s.Length ? s.Substring(i) : "end")}' in audio formula \"{s.Trim()}\"");
            }
        }
    }
}

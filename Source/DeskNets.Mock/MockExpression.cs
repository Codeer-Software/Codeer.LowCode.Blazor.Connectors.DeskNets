using System.Globalization;
using System.Text;

namespace DeskNets.Mock
{
    /// <summary>
    /// 自動計算の式 (モックが分かる範囲だけ。AppSuite の式の書き方を真似たものではない)。
    /// 数値・"文字"・[部品名か部品識別子]・+ - * /・&amp; (文字の連結)・括弧・SUM([表部品].[部品])。
    /// </summary>
    sealed class MockExpression
    {
        abstract class Node { }
        sealed class Literal : Node { public object? Value; }
        sealed class Ref : Node { public string Key = string.Empty; public MockField? Field; }
        sealed class Sum : Node { public string Table = string.Empty; public string Key = string.Empty; public MockField? TableField; public MockField? Field; }
        sealed class Binary : Node { public char Op; public Node Left = null!; public Node Right = null!; }
        sealed class Negate : Node { public Node Operand = null!; }

        readonly Node _root;
        readonly List<Ref> _refs = new();
        readonly List<Sum> _sums = new();

        MockExpression(Node root) => _root = root;

        /// <summary>式を読む。読めなければ FormatException。</summary>
        public static MockExpression Parse(string text)
        {
            var parser = new Parser(text);
            var expression = new MockExpression(null!);
            var root = parser.ParseConcat(expression);
            if (!parser.AtEnd) throw new FormatException($"式 '{text}' の {parser.Position + 1} 文字目が読めません。");
            var result = new MockExpression(root);
            result._refs.AddRange(expression._refs);
            result._sums.AddRange(expression._sums);
            return result;
        }

        /// <summary>参照する部品を結び付ける。scope は同じ階層の部品 (表部品の中の式なら同じ行の部品)、app の表部品は SUM 用。</summary>
        public void Bind(MockApp app, IReadOnlyList<MockField> scope, MockField self)
        {
            foreach (var r in _refs)
            {
                r.Field = app.FindByNameOrAlias(scope, r.Key) ?? throw new FormatException($"式の [{r.Key}] が同じ階層の部品にありません。");
                if (r.Field == self) throw new FormatException("式が自分自身を参照しています。");
                if (r.Field.Type is MockFieldTypes.InputList or MockFieldTypes.RelList or MockFieldTypes.Files) throw new FormatException($"式の [{r.Key}] は計算に使えない種類です。");
            }
            foreach (var s in _sums)
            {
                s.TableField = app.FindByNameOrAlias(app.Fields, s.Table);
                if (s.TableField?.Type != MockFieldTypes.InputList) throw new FormatException($"SUM の [{s.Table}] が表部品ではありません。");
                s.Field = app.FindByNameOrAlias(s.TableField.Children, s.Key) ?? throw new FormatException($"SUM の [{s.Table}].[{s.Key}] がありません。");
            }
        }

        /// <summary>評価する。value は部品の値 (decimal / string / null)、column は SUM の対象の列の値。0 で割ると DivideByZeroException、数値でなければ FormatException。</summary>
        public object? Evaluate(Func<MockField, object?> value, Func<MockField, MockField, IEnumerable<object?>> column) => Eval(_root, value, column);

        static object? Eval(Node node, Func<MockField, object?> value, Func<MockField, MockField, IEnumerable<object?>> column)
        {
            switch (node)
            {
                case Literal l:
                    return l.Value;
                case Ref r:
                    return value(r.Field!);
                case Sum s:
                    return column(s.TableField!, s.Field!).Aggregate(0m, (sum, v) => sum + ToNumber(v));
                case Negate n:
                    return -ToNumber(Eval(n.Operand, value, column));
                case Binary b:
                    var left = Eval(b.Left, value, column);
                    var right = Eval(b.Right, value, column);
                    if (b.Op == '&') return ToText(left) + ToText(right);
                    var x = ToNumber(left);
                    var y = ToNumber(right);
                    return b.Op switch
                    {
                        '+' => x + y,
                        '-' => x - y,
                        '*' => x * y,
                        '/' => y == 0 ? throw new DivideByZeroException() : x / y,
                        _ => throw new InvalidOperationException(),
                    };
                default:
                    throw new InvalidOperationException();
            }
        }

        public static decimal ToNumber(object? value) => value switch
        {
            null => 0m,
            decimal d => d,
            string s when s.Length == 0 => 0m,
            string s => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : throw new FormatException($"'{s}' は数値ではありません。"),
            _ => throw new FormatException("数値ではありません。"),
        };

        public static string ToText(object? value) => value switch
        {
            null => string.Empty,
            decimal d => FormatNumber(d),
            _ => value.ToString() ?? string.Empty,
        };

        public static string FormatNumber(decimal value)
        {
            var text = value.ToString("0.############################", CultureInfo.InvariantCulture);
            return text == "-0" ? "0" : text;
        }

        sealed class Parser
        {
            readonly string _text;
            int _pos;

            public Parser(string text) => _text = text;

            public int Position => _pos;

            public bool AtEnd
            {
                get
                {
                    SkipSpaces();
                    return _pos >= _text.Length;
                }
            }

            void SkipSpaces()
            {
                while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos])) _pos++;
            }

            bool Take(char c)
            {
                SkipSpaces();
                if (_pos < _text.Length && _text[_pos] == c)
                {
                    _pos++;
                    return true;
                }
                return false;
            }

            public Node ParseConcat(MockExpression owner)
            {
                var left = ParseAdd(owner);
                while (Take('&')) left = new Binary { Op = '&', Left = left, Right = ParseAdd(owner) };
                return left;
            }

            Node ParseAdd(MockExpression owner)
            {
                var left = ParseMul(owner);
                while (true)
                {
                    if (Take('+')) left = new Binary { Op = '+', Left = left, Right = ParseMul(owner) };
                    else if (Take('-')) left = new Binary { Op = '-', Left = left, Right = ParseMul(owner) };
                    else return left;
                }
            }

            Node ParseMul(MockExpression owner)
            {
                var left = ParseUnary(owner);
                while (true)
                {
                    if (Take('*')) left = new Binary { Op = '*', Left = left, Right = ParseUnary(owner) };
                    else if (Take('/')) left = new Binary { Op = '/', Left = left, Right = ParseUnary(owner) };
                    else return left;
                }
            }

            Node ParseUnary(MockExpression owner)
            {
                if (Take('-')) return new Negate { Operand = ParseUnary(owner) };
                return ParsePrimary(owner);
            }

            string ReadBracket()
            {
                if (!Take('[')) throw new FormatException($"{_pos + 1} 文字目に [ が要ります。");
                var end = _text.IndexOf(']', _pos);
                if (end < 0) throw new FormatException("] がありません。");
                var key = _text[_pos..end];
                _pos = end + 1;
                return key;
            }

            Node ParsePrimary(MockExpression owner)
            {
                SkipSpaces();
                if (_pos >= _text.Length) throw new FormatException("式が途中で終わっています。");
                var c = _text[_pos];
                if (c == '(')
                {
                    _pos++;
                    var inner = ParseConcat(owner);
                    if (!Take(')')) throw new FormatException(") がありません。");
                    return inner;
                }
                if (c == '[')
                {
                    var r = new Ref { Key = ReadBracket() };
                    owner._refs.Add(r);
                    return r;
                }
                if (c == '"')
                {
                    var sb = new StringBuilder();
                    _pos++;
                    while (_pos < _text.Length && _text[_pos] != '"') sb.Append(_text[_pos++]);
                    if (_pos >= _text.Length) throw new FormatException("\" が閉じていません。");
                    _pos++;
                    return new Literal { Value = sb.ToString() };
                }
                if (char.IsDigit(c) || c == '.')
                {
                    var start = _pos;
                    while (_pos < _text.Length && (char.IsDigit(_text[_pos]) || _text[_pos] == '.')) _pos++;
                    return new Literal { Value = decimal.Parse(_text[start.._pos], CultureInfo.InvariantCulture) };
                }
                if (_text.AsSpan(_pos).StartsWith("SUM", StringComparison.OrdinalIgnoreCase))
                {
                    _pos += 3;
                    if (!Take('(')) throw new FormatException("SUM の後ろに ( が要ります。");
                    var table = ReadBracket();
                    if (!Take('.')) throw new FormatException("SUM([表部品].[部品]) の形で書いてください。");
                    var key = ReadBracket();
                    if (!Take(')')) throw new FormatException("SUM の ) がありません。");
                    var s = new Sum { Table = table, Key = key };
                    owner._sums.Add(s);
                    return s;
                }
                throw new FormatException($"{_pos + 1} 文字目 '{c}' が読めません。");
            }
        }
    }
}

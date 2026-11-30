using System.Globalization;

namespace OpticalSystemDesign.Core.Optimization;

public sealed partial class ZplMeritProgram
{
    private sealed class ProgramParser(string[] lines)
    {
        private int _line, _nodes;
        private readonly HashSet<string> _counters = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<Statement> Parse()
        {
            var result = Block(0);
            if (_line != lines.Length) throw Error("Unmatched block terminator.");
            return result;
        }
        private IReadOnlyList<Statement> Block(int depth)
        {
            if (depth > 16) throw Error("ZPL blocks exceed the 16-level limit.");
            var result = new List<Statement>();
            while (_line < lines.Length)
            {
                var text = Clean(lines[_line]);
                if (text.Length == 0) { _line++; continue; }
                var keyword = text.Split([' ', '\t', '('], 2)[0].ToUpperInvariant();
                if (keyword is "NEXT" or "ELSE" or "ENDIF") return result;
                if (++_nodes > 4096) throw Error("Too many ZPL statements.");
                var number = ++_line;
                if (keyword == "FOR")
                {
                    var tail = text[3..].Trim(); var firstComma = tail.IndexOf(',');
                    if (firstComma < 0) throw Error("Invalid FOR syntax.");
                    var equal = tail.IndexOf('=');
                    if (equal >= 0 && equal < firstComma) tail = tail[..equal] + "," + tail[(equal + 1)..];
                    var parts = Parts(tail); if (parts.Count != 4) throw Error("FOR expects counter, start, stop, increment.");
                    var counter = parts[0].Trim(); Name(counter);
                    if (!_counters.Add(counter)) throw Error("Nested FOR counters must be distinct.");
                    var start = Expr(parts[1]); var stop = Expr(parts[2]); var increment = Expr(parts[3]);
                    var body = Block(depth + 1);
                    if (_line == lines.Length || !Clean(lines[_line]).Split([' ', '\t'], 2)[0].Equals("NEXT", StringComparison.OrdinalIgnoreCase))
                        throw Error("FOR is missing NEXT.");
                    var next = Clean(lines[_line])[4..].Trim();
                    if (next.Length > 0 && !next.Equals(counter, StringComparison.OrdinalIgnoreCase)) throw Error("NEXT counter does not match FOR.");
                    _line++; _counters.Remove(counter);
                    result.Add(new Loop(number, counter, start, stop, increment, body));
                }
                else if (keyword == "IF")
                {
                    var tail = text[2..].Trim(); var then = FindThen(tail);
                    if (then >= 0)
                        result.Add(new Conditional(number, Expr(tail[..then]), [Simple(number, tail[(then + 4)..].Trim())], []));
                    else
                    {
                        var condition = Expr(tail); var yes = Block(depth + 1); IReadOnlyList<Statement> no = [];
                        if (_line < lines.Length && Clean(lines[_line]).Equals("ELSE", StringComparison.OrdinalIgnoreCase))
                        { _line++; no = Block(depth + 1); }
                        if (_line == lines.Length || !Clean(lines[_line]).Equals("ENDIF", StringComparison.OrdinalIgnoreCase)) throw Error("IF is missing ENDIF.");
                        _line++; result.Add(new Conditional(number, condition, yes, no));
                    }
                }
                else result.Add(Simple(number, text));
            }
            return result;
        }
        private Statement Simple(int line, string text)
        {
            if (text.Equals("END", StringComparison.OrdinalIgnoreCase)) return new Terminate(line);
            if (text.StartsWith("OPTRETURN ", StringComparison.OrdinalIgnoreCase) || text.StartsWith("OPTRETURN\t", StringComparison.OrdinalIgnoreCase))
            {
                var parts = Parts(text[9..]); if (parts.Count != 2) throw Error("OPTRETURN expects slot, value.");
                return new ReturnValue(line, Expr(parts[0]), Expr(parts[1]));
            }
            var equal = text.IndexOf('=');
            if (equal <= 0) throw Error("Unsupported ZPL statement: " + text);
            var name = text[..equal].Trim(); Name(name);
            if (_counters.Contains(name)) throw Error("Changing an active FOR counter is not supported.");
            return new Assignment(line, name, Expr(text[(equal + 1)..]));
        }
        private static void Name(string name) { if (!Identifier().IsMatch(name)) throw new ArgumentException("Unsupported ZPL variable name: " + name); }
        private Expression Expr(string text)
        {
            try { return new ExpressionParser(text).Parse(); }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException) { throw Error(exception.Message); }
        }
        private ArgumentException Error(string message) => new($"ZPL line {Math.Min(_line + 1, lines.Length)}: {message}");
        private static string Clean(string line)
        {
            var quoted = false;
            for (var index = 0; index < line.Length; index++)
            {
                if (line[index] == '"') quoted = !quoted;
                if (!quoted && line[index] is '#' or '!') return line[..index].Trim();
            }
            return line.Trim();
        }
        private static List<string> Parts(string text)
        {
            var result = new List<string>(); var depth = 0; var quoted = false; var start = 0;
            for (var index = 0; index < text.Length; index++)
            {
                if (text[index] == '"') quoted = !quoted;
                if (quoted) continue;
                if (text[index] == '(') depth++;
                if (text[index] == ')') depth--;
                if (text[index] == ',' && depth == 0) { result.Add(text[start..index]); start = index + 1; }
            }
            result.Add(text[start..]); return result;
        }
        private static int FindThen(string text)
        {
            var depth = 0; var quoted = false;
            for (var index = 0; index <= text.Length - 4; index++)
            {
                if (text[index] == '"') quoted = !quoted;
                if (quoted) continue;
                if (text[index] == '(') depth++; if (text[index] == ')') depth--;
                if (depth == 0 && text.AsSpan(index, 4).Equals("THEN", StringComparison.OrdinalIgnoreCase)
                    && (index == 0 || !char.IsLetterOrDigit(text[index - 1]))
                    && (index + 4 == text.Length || !char.IsLetterOrDigit(text[index + 4]))) return index;
            }
            return -1;
        }
    }

    private sealed class ExpressionParser
    {
        private readonly string _source; private int _position, _depth, _nodes;
        private string _token = ""; private bool _number, _string;
        public ExpressionParser(string source) { _source = source; Next(); }
        public Expression Parse()
        { var value = Compare(); if (_token.Length != 0) throw new ArgumentException("Unexpected expression token: " + _token); return value; }
        private Expression Compare()
        {
            var value = Sum();
            while (_token is "=" or "<>" or "<" or ">" or "<=" or ">=") { var op = _token; Next(); value = new Binary(op, value, Sum()); Count(); }
            return value;
        }
        private Expression Sum()
        {
            var value = Product();
            while (_token is "+" or "-") { var op = _token; Next(); value = new Binary(op, value, Product()); Count(); }
            return value;
        }
        private Expression Product()
        {
            var value = Primary();
            while (_token is "*" or "/") { var op = _token; Next(); value = new Binary(op, value, Primary()); Count(); }
            return value;
        }
        private Expression Primary()
        {
            Count(); if (++_depth > 64) throw new ArgumentException("ZPL expression exceeds the 64-level limit.");
            try
            {
                if (_token is "+" or "-") { var sign = _token; Next(); return new Unary(sign, Primary()); }
                if (_token == "(") { Next(); var value = Compare(); Expect(")"); return value; }
                if (_number)
                {
                    if (!double.TryParse(_token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                        throw new ArgumentException("Invalid finite ZPL numeric literal.");
                    Next(); return new Constant(value);
                }
                if (_string) throw new NotSupportedException("String literals are currently supported only in OCOD.");
                var name = _token.ToUpperInvariant();
                if (!Identifier().IsMatch(name)) throw new ArgumentException("Expected a numeric expression.");
                Next(); if (_token != "(") return new Variable(name);
                Next();
                if (name == "OCOD")
                {
                    if (!_string) throw new NotSupportedException("OCOD currently requires a literal operand name.");
                    var code = ValidateOperand(_token); Next(); Expect(")"); return new OperandCode(code);
                }
                if (!Arities.TryGetValue(name, out var arity)) throw new NotSupportedException("Unsupported ZPL function: " + name);
                var arguments = new List<Expression>();
                if (_token != ")")
                    while (true) { arguments.Add(Compare()); if (_token != ",") break; Next(); }
                Expect(")"); if (arguments.Count != arity) throw new ArgumentException($"{name} requires {arity} arguments.");
                return new Function(name, arguments);
            }
            finally { _depth--; }
        }
        private void Count() { if (++_nodes > 256) throw new ArgumentException("ZPL expression exceeds the 256-node limit."); }
        private void Expect(string token) { if (_token != token) throw new ArgumentException("Expected '" + token + "'."); Next(); }
        private void Next()
        {
            while (_position < _source.Length && char.IsWhiteSpace(_source[_position])) _position++;
            _number = _string = false;
            if (_position == _source.Length) { _token = ""; return; }
            var start = _position; var first = _source[_position++];
            if (first == '"')
            {
                start = _position; while (_position < _source.Length && _source[_position] != '"') _position++;
                if (_position == _source.Length) throw new ArgumentException("Unterminated ZPL string.");
                _token = _source[start.._position++]; _string = true; return;
            }
            if (char.IsAsciiDigit(first) || first == '.')
            {
                while (_position < _source.Length && (char.IsAsciiDigit(_source[_position]) || _source[_position] == '.')) _position++;
                if (_position < _source.Length && _source[_position] is 'e' or 'E')
                { _position++; if (_position < _source.Length && _source[_position] is '+' or '-') _position++; while (_position < _source.Length && char.IsAsciiDigit(_source[_position])) _position++; }
                _token = _source[start.._position]; _number = true; return;
            }
            if (char.IsAsciiLetter(first))
            { while (_position < _source.Length && (char.IsAsciiLetterOrDigit(_source[_position]) || _source[_position] == '_')) _position++; }
            else if (_position < _source.Length && ((first is '<' or '>') && _source[_position] == '=' || first == '<' && _source[_position] == '>')) _position++;
            _token = _source[start.._position];
        }
    }
}

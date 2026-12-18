using System.Globalization;

namespace OpticalSystemDesign.Core.Optimization;

public sealed partial class ZplMeritProgram
{
    private sealed class ProgramParser(string[] lines)
    {
        private static readonly HashSet<string> ExpressionKeywords = new(StringComparer.OrdinalIgnoreCase)
        { "IF", "PRINT", "OPTRETURN", "RAYTRACE", "SURP", "SETSURFACEPROPERTY", "STOPSURF" };
        private int _line, _nodes;
        private readonly HashSet<string> _counters = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _arrays = new(StringComparer.OrdinalIgnoreCase);
        public bool Advanced { get; private set; }
        public bool MutatesOptic { get; private set; }
        public Dictionary<string, IReadOnlyList<Statement>> Subroutines { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<Statement> Parse()
        {
            foreach (var line in lines.Select(Clean).Where(line => Command(line, "DECLARE")))
                _arrays.Add(line[7..].Split(',')[0].Trim());
            var result = Block(0);
            while (_line < lines.Length)
            {
                var text = Clean(lines[_line]);
                if (!Command(text, "SUB")) throw Error("Unmatched block terminator.");
                Advanced = true; var name = text[3..].Trim(); NumericName(name); _line++;
                if (Subroutines.Count >= 100 || Subroutines.ContainsKey(name)) throw Error("Duplicate subroutine or more than 100 subroutines.");
                var body = Block(0);
                Subroutines.Add(name, body);
            }
            if (Subroutines.Count > 0 && !ContainsEnd(result)) throw Error("A macro with subroutines requires END in its main body.");
            return result;
        }
        private static bool ContainsEnd(IReadOnlyList<Statement> statements) => statements.Any(statement => statement is Terminate
            || statement is Conditional condition && (ContainsEnd(condition.True) || ContainsEnd(condition.False))
            || statement is Loop loop && ContainsEnd(loop.Body));
        private static bool Command(string text, string command) => text.Length > command.Length
            && text.StartsWith(command, StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(text[command.Length]);
        private IReadOnlyList<Statement> Block(int depth)
        {
            if (depth > 16) throw Error("ZPL blocks exceed the 16-level limit.");
            var result = new List<Statement>();
            while (_line < lines.Length)
            {
                var text = Clean(lines[_line]);
                if (text.Length == 0) { _line++; continue; }
                var keyword = text.Split([' ', '\t', '('], 2)[0].ToUpperInvariant();
                if (keyword is "NEXT" or "ELSE" or "ENDIF" or "SUB") return result;
                if (++_nodes > 4096) throw Error("Too many ZPL statements.");
                var number = ++_line;
                if (keyword == "FOR")
                {
                    var tail = text[3..].Trim(); var firstComma = tail.IndexOf(',');
                    if (firstComma < 0) throw Error("Invalid FOR syntax.");
                    var equal = tail.IndexOf('=');
                    if (equal >= 0 && equal < firstComma) tail = tail[..equal] + "," + tail[(equal + 1)..];
                    var parts = Parts(tail); if (parts.Count != 4) throw Error("FOR expects counter, start, stop, increment.");
                    var counter = parts[0].Trim(); NumericName(counter);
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
            if (text.Equals("PRINT", StringComparison.OrdinalIgnoreCase) || Command(text, "PRINT"))
            {
                Advanced = true; var tail = text[5..].Trim(); var newLine = !tail.EndsWith(',');
                if (!newLine) tail = tail[..^1];
                return new PrintValues(line, tail.Length == 0 ? [] : Parts(tail).Select(Expr).ToArray(), newLine);
            }
            if (Command(text, "FORMAT")) { Advanced = true; return new SetFormat(line, NumericFormat.Parse(text[6..].Trim())); }
            if (Command(text, "RAYTRACE"))
            {
                Advanced = true; var parts = Parts(text[8..]); if (parts.Count is not (4 or 5)) throw Error("RAYTRACE expects hx,hy,px,py[,wave].");
                return new TraceRay(line, parts.Select(Expr).ToArray());
            }
            if (text.Equals("UPDATE", StringComparison.OrdinalIgnoreCase)) { Advanced = true; MutatesOptic = true; return new UpdateOptic(line); }
            if (Command(text, "STOPSURF")) { Advanced = true; MutatesOptic = true; return new SetStop(line, Expr(text[8..])); }
            if (Command(text, "SURP") || Command(text, "SETSURFACEPROPERTY"))
            {
                Advanced = true; MutatesOptic = true; var tail = text[(Command(text, "SURP") ? 4 : 18)..].Trim(); var parts = Parts(tail);
                if (parts.Count != 3) throw Error("Supported SURP properties expect surface,code,value.");
                var propertyName = parts[1].Trim().ToUpperInvariant();
                var code = SurfacePropertyCodes.TryGetValue(propertyName, out var id) ? new Constant(id) : Expr(parts[1]);
                return new SetSurfaceProperty(line, Expr(parts[0]), code, Expr(parts[2]));
            }
            if (text.Equals("END", StringComparison.OrdinalIgnoreCase)) return new Terminate(line);
            if (text.Equals("RETURN", StringComparison.OrdinalIgnoreCase)) { Advanced = true; return new ReturnSubroutine(line); }
            foreach (var command in new[] { "GOTO", "LABEL", "GOSUB" })
                if (Command(text, command))
                {
                    Advanced = true; var destination = text[command.Length..].Trim();
                    if (command == "GOSUB") NumericName(destination);
                    else destination = LabelName(destination);
                    return command switch { "GOTO" => new Jump(line, destination), "LABEL" => new Label(line, destination), _ => new CallSubroutine(line, destination) };
                }
            if (Command(text, "DECLARE"))
            {
                Advanced = true;
                var parts = Parts(text[8..]);
                if (parts.Count < 4) throw Error("DECLARE expects name, DOUBLE/INTEGER, rank and dimensions.");
                var arrayName = parts[0].Trim(); Name(arrayName);
                if (arrayName.EndsWith('$') || Arities.ContainsKey(arrayName)) throw Error("DECLARE requires an available numeric array name.");
                var type = parts[1].Trim().ToUpperInvariant();
                if (type is not ("DOUBLE" or "INTEGER")) throw Error("DECLARE type must be DOUBLE or INTEGER.");
                if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rank)
                    || rank is < 1 or > 4 || parts.Count != rank + 3) throw Error("DECLARE requires 1..4 matching dimensions.");
                _arrays.Add(arrayName);
                return new DeclareArray(line, arrayName, type == "INTEGER", parts.Skip(3).Select(Expr).ToArray());
            }
            if (Command(text, "RELEASE"))
            { Advanced = true; var arrayName = text[8..].Trim(); Name(arrayName); return new ReleaseArray(line, arrayName); }
            if (text.StartsWith("OPTRETURN ", StringComparison.OrdinalIgnoreCase) || text.StartsWith("OPTRETURN\t", StringComparison.OrdinalIgnoreCase))
            {
                var parts = Parts(text[9..]); if (parts.Count != 2) throw Error("OPTRETURN expects slot, value.");
                return new ReturnValue(line, Expr(parts[0]), Expr(parts[1]));
            }
            var equal = text.IndexOf('=');
            if (equal <= 0) throw Error("Unsupported ZPL statement: " + text);
            var name = text[..equal].Trim();
            if (name.Contains('('))
            {
                Advanced = true;
                return new ArrayAssignment(line, Expr(name) as ArrayElement ?? throw Error("Invalid array assignment."), Expr(text[(equal + 1)..]));
            }
            Name(name); if (name.EndsWith('$')) Advanced = true;
            if (_counters.Contains(name)) throw Error("Changing an active FOR counter is not supported.");
            return new Assignment(line, name, Expr(text[(equal + 1)..]));
        }
        private static void Name(string name) { if (!Identifier().IsMatch(name)) throw new ArgumentException("Unsupported ZPL variable name: " + name); }
        private static void NumericName(string name) { Name(name); if (name.EndsWith('$')) throw new ArgumentException("A numeric name cannot end in '$'."); }
        private static string LabelName(string name)
        {
            if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                return number > 0 ? number.ToString(CultureInfo.InvariantCulture) : throw new ArgumentException("Numeric LABEL must be positive.");
            NumericName(name); return name;
        }
        private Expression Expr(string text)
        {
            try { var parser = new ExpressionParser(text, _arrays); var result = parser.Parse(); Advanced |= parser.Advanced; return result; }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException) { throw Error(exception.Message); }
        }
        private ArgumentException Error(string message) => new($"ZPL line {Math.Min(_line + 1, lines.Length)}: {message}");
        private static string Clean(string line)
        {
            var quoted = false;
            for (var index = 0; index < line.Length; index++)
            {
                if (line[index] == '"') quoted = !quoted;
                if (!quoted && line[index] == '#') return line[..index].Trim();
                if (!quoted && line[index] == '!' && (index + 1 == line.Length || line[index + 1] != '='))
                {
                    var prefix = line[..index].TrimEnd();
                    var lastWord = prefix[(prefix.LastIndexOfAny([' ', '\t']) + 1)..];
                    // A leading ! is a comment; within an expression it is logical NOT.
                    if (prefix.Length == 0 || !("=(,+-*/&|^<>!".Contains(prefix[^1])
                        || ExpressionKeywords.Contains(lastWord))) return line[..index].Trim();
                }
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
        private readonly string _source; private readonly IReadOnlySet<string> _arrays; private int _position, _depth, _nodes;
        private string _token = ""; private bool _number, _string;
        public bool Advanced { get; private set; }
        public ExpressionParser(string source, IReadOnlySet<string> arrays) { _source = source; _arrays = arrays; Next(); }
        public Expression Parse()
        { var value = LogicalOr(); if (_token.Length != 0) throw new ArgumentException("Unexpected expression token: " + _token); return value; }
        private Expression LogicalOr() => Logical(LogicalXor, "|");
        private Expression LogicalXor() => Logical(LogicalAnd, "^");
        private Expression LogicalAnd() => Logical(Compare, "&");
        private Expression Logical(Func<Expression> next, string operation)
        {
            var value = next();
            while (_token == operation) { Advanced = true; Next(); value = new Binary(operation, value, next()); Count(); }
            return value;
        }
        private Expression Compare()
        {
            var value = Sum();
            while (_token is "=" or "<>" or "<" or ">" or "<=" or ">=" or "==" or "!=" or "$==" or "$!=" or "$<" or "$>" or "$<=" or "$>=")
            { var op = _token; if (op is "==" or "!=" || op.StartsWith('$')) Advanced = true; Next(); value = new Binary(op, value, Sum()); Count(); }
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
                if (_token is "+" or "-" or "!") { var sign = _token; if (sign == "!") Advanced = true; Next(); return new Unary(sign, Primary()); }
                if (_token == "(") { Next(); var value = LogicalOr(); Expect(")"); return value; }
                if (_number)
                {
                    if (!double.TryParse(_token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                        throw new ArgumentException("Invalid finite ZPL numeric literal.");
                    Next(); return new Constant(value);
                }
                if (_string) { Advanced = true; var text = _token; Next(); return new StringLiteral(BoundedString(text)); }
                var name = _token.ToUpperInvariant();
                if (!Identifier().IsMatch(name) && !StringArities.ContainsKey(name)) throw new ArgumentException("Expected an expression.");
                if (name.EndsWith('$') || name.StartsWith('$')) Advanced = true;
                Next(); if (_token != "(") return new Variable(name);
                Next();
                if (name == "OCOD")
                {
                    if (_string) { var code = ValidateOperand(_token); Next(); Expect(")"); return new OperandCode(code); }
                    Advanced = true; var operand = LogicalOr(); Expect(")"); return new DynamicOperandCode(operand);
                }
                var known = Arities.TryGetValue(name, out var arity) || StringArities.TryGetValue(name, out arity);
                if (!known && !_arrays.Contains(name)) throw new NotSupportedException("Unsupported ZPL function or undeclared array: " + name);
                var arguments = new List<Expression>();
                if (_token != ")")
                    while (true) { arguments.Add(LogicalOr()); if (_token != ",") break; Next(); }
                Expect(")");
                if (!known) { Advanced = true; return new ArrayElement(name, arguments); }
                if (arguments.Count != arity) throw new ArgumentException($"{name} requires {arity} arguments.");
                if (StringArities.ContainsKey(name)) return new StringFunction(name, arguments);
                if (name is "SLEN" or "SVAL" || RayFunctionNames.Contains(name)) Advanced = true;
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
            if (char.IsAsciiLetter(first) || first == '$' && _position < _source.Length && char.IsAsciiLetter(_source[_position]))
            {
                while (_position < _source.Length && (char.IsAsciiLetterOrDigit(_source[_position]) || _source[_position] == '_')) _position++;
                if (first != '$' && _position < _source.Length && _source[_position] == '$') _position++;
            }
            else
            {
                if (first == '$' && _position < _source.Length && _source[_position] is '<' or '>' or '=' or '!') _position++;
                if (_position < _source.Length && ((_source[_position - 1] is '<' or '>' or '=' or '!') && _source[_position] == '=' || first == '<' && _source[_position] == '>')) _position++;
            }
            _token = _source[start.._position];
        }
    }
}

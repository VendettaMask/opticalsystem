using System.Globalization;
using System.Text.RegularExpressions;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Optimization;

/// <summary>A bounded subset of the documented ZPL merit-macro language, with isolated optical writes.
/// Parses the entire source before execution. Unknown statements/functions never become no-ops.</summary>
public sealed partial class ZplMeritProgram
{
    public const int MaximumSourceLength = 256_000;
    public const int MaximumOperations = 100_000;
    public const int MaximumOpticalQueries = 128;
    private readonly CompiledCode _code;
    private readonly bool _mutatesOptic;
    private ZplMeritProgram(IReadOnlyList<Statement> statements, IReadOnlyDictionary<string, IReadOnlyList<Statement>> subroutines, int languageVersion, bool mutatesOptic)
    { _code = CompiledCode.Create(statements, subroutines); LanguageVersion = languageVersion; _mutatesOptic = mutatesOptic; }
    public int LanguageVersion { get; }

    public static ZplMeritProgram Compile(string source)
    {
        if (source is null || source.Length > MaximumSourceLength) throw new ArgumentException("Invalid ZPL source length.");
        var lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length > 4096) throw new ArgumentException("ZPL source exceeds the 4096-line limit.");
        var parser = new ProgramParser(lines);
        var statements = parser.Parse();
        return new(statements, parser.Subroutines, parser.Advanced ? 2 : 1, parser.MutatesOptic);
    }

    /// <summary>Only explicitly written OPTRETURN slots are returned. Optical writes use a detached copy; no file/process/UI access.</summary>
    public IReadOnlyDictionary<int, double> Execute(Optic optic, IReadOnlyList<double> arguments) => ExecuteDetailed(optic, arguments).Results;

    public ZplMeritExecutionResult ExecuteDetailed(Optic optic, IReadOnlyList<double> arguments)
    {
        if (arguments.Count != 6 || arguments.Any(value => !double.IsFinite(value)))
            throw new ArgumentException("ZPL merit macros require six finite pass values.");
        var state = new Execution(_mutatesOptic ? optic.Clone() : optic, arguments);
        new Machine(_code, state).Run();
        return new(new System.Collections.ObjectModel.ReadOnlyDictionary<int, double>(state.Results), state.Output.ToString());
    }

    private readonly record struct Value(double Numeric = 0, string? Operand = null, string? Text = null)
    {
        public double Number => Operand is null && Text is null ? Numeric : throw new NotSupportedException("This ZPL value is not numeric.");
        public string String => Text ?? throw new ArgumentException("This ZPL value is not a string.");
    }
    private abstract record Expression { public abstract Value Read(Execution state); }
    private sealed record Constant(double Number) : Expression
    { public override Value Read(Execution state) { state.Tick(); return new(Number); } }
    private sealed record Variable(string Name) : Expression
    {
        public override Value Read(Execution state)
        { state.Tick(); return state.Variables.TryGetValue(Name, out var value) ? value : throw new ArgumentException($"Undefined ZPL variable '{Name}'."); }
    }
    private sealed record OperandCode(string Code) : Expression
    { public override Value Read(Execution state) { state.Tick(); return new(Operand: Code); } }
    private sealed record Unary(string Operator, Expression Child) : Expression
    { public override Value Read(Execution state) { state.Tick(); var value = Child.Read(state).Number; return new(Finite(Operator == "!" ? value == 0 ? 1 : 0 : Operator == "-" ? -value : value)); } }
    private sealed record Binary(string Operator, Expression Left, Expression Right) : Expression
    {
        public override Value Read(Execution state)
        {
            state.Tick(); var left = Left.Read(state); var right = Right.Read(state);
            if (Operator == "+" && (left.Text is not null || right.Text is not null))
                return new(Text: BoundedString(left.String + right.String));
            if (Operator.StartsWith('$'))
            {
                var comparison = string.CompareOrdinal(left.String, right.String);
                return new(Operator switch
                {
                    "$==" => comparison == 0 ? 1 : 0,
                    "$!=" => comparison != 0 ? 1 : 0,
                    "$<" => comparison < 0 ? 1 : 0,
                    "$>" => comparison > 0 ? 1 : 0,
                    "$<=" => comparison <= 0 ? 1 : 0,
                    "$>=" => comparison >= 0 ? 1 : 0,
                    _ => throw new NotSupportedException(Operator)
                });
            }
            var a = left.Number; var b = right.Number;
            return new(Finite(Operator switch
            {
                "+" => a + b,
                "-" => a - b,
                "*" => a * b,
                "/" => a / b,
                "=" or "==" => a == b ? 1 : 0,
                "<>" or "!=" => a != b ? 1 : 0,
                "<" => a < b ? 1 : 0,
                ">" => a > b ? 1 : 0,
                "&" => a != 0 && b != 0 ? 1 : 0,
                "|" => a != 0 || b != 0 ? 1 : 0,
                "^" => (a != 0) != (b != 0) ? 1 : 0,
                "<=" => a <= b ? 1 : 0,
                ">=" => a >= b ? 1 : 0,
                _ => throw new NotSupportedException(Operator)
            }));
        }
    }
    private sealed record Function(string Name, IReadOnlyList<Expression> Arguments) : Expression
    {
        public override Value Read(Execution state)
        {
            state.Tick(); var values = Arguments.Select(argument => argument.Read(state)).ToArray();
            if (Name is "OPEV" or "OPEW")
            {
                var code = values[0].Operand ?? throw new NotSupportedException("OPEV/OPEW requires an OCOD value, not an unverified numeric operand ID.");
                state.OpticalQuery();
                var parameters = values.Skip(1).Select(value => value.Number).ToArray();
                var row = new MeritOperandDefinition
                {
                    Type = code,
                    ZemaxIntegerParameters = [Integer(parameters[0]), Integer(parameters[1])],
                    ZemaxDataParameters = parameters.Skip(2).ToArray()
                };
                var result = MeritFunctionCatalog.Evaluate(state.Optic, row);
                if (!string.IsNullOrEmpty(result.Error)) throw new InvalidOperationException($"ZPL {Name}({code}): {result.Error}");
                return new(Finite(result.Value));
            }
            if (Name == "SLEN") return new(values[0].String.Length);
            if (Name == "SVAL") return new(double.TryParse(values[0].String, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                ? Finite(parsed) : throw new ArgumentException("SVAL requires a finite invariant numeric string."));
            if (RayFunctionNames.Contains(Name)) return new(state.ReadRay(Name, values.Select(value => value.Number).ToArray()));
            var numbers = values.Select(value => value.Number).ToArray();
            var optic = state.Optic; var unit = optic.LensLengthUnit.Millimeters();
            Domain.OpticalSurface Surface() => optic.SurfaceGroup.Items.FirstOrDefault(surface => surface.Number == Integer(numbers[0]))
                ?? throw new ArgumentOutOfRangeException(nameof(Arguments), "ZPL surface does not exist.");
            var value = Name switch
            {
                "ABSO" => Math.Abs(numbers[0]),
                "ACOS" => Math.Acos(numbers[0]),
                "ASIN" => Math.Asin(numbers[0]),
                "ATAN" => Math.Atan(numbers[0]),
                "SINE" => Math.Sin(numbers[0]),
                "COSI" => Math.Cos(numbers[0]),
                "TANG" => Math.Tan(numbers[0]),
                "SQRT" => Math.Sqrt(numbers[0]),
                "EXPE" => Math.Exp(numbers[0]),
                "LOGE" => Math.Log(numbers[0]),
                "LOGT" => Math.Log10(numbers[0]),
                "POWR" => Math.Pow(numbers[0], numbers[1]),
                "NSUR" => optic.SurfaceGroup.Items[^1].Number,
                "NWAV" => optic.Wavelengths.Count,
                "PWAV" => Math.Max(1, optic.Wavelengths.ToList().FindIndex(wave => wave.IsPrimary) + 1),
                "THIC" => Surface().Thickness / unit,
                "RADI" => double.IsInfinity(Surface().Radius) ? 0 : Surface().Radius / unit,
                "CONI" => Surface().Conic,
                "SDIA" => Surface().SemiDiameter / unit,
                "GLCX" => Surface().CoordinateSystem.Origin.X / unit,
                "GLCY" => Surface().CoordinateSystem.Origin.Y / unit,
                "GLCZ" => Surface().CoordinateSystem.Origin.Z / unit,
                "PVHX" => state.Arguments[0],
                "PVHY" => state.Arguments[1],
                "PVPX" => state.Arguments[2],
                "PVPY" => state.Arguments[3],
                "PVEX" => state.Arguments[4],
                "PVEY" => state.Arguments[5],
                _ => throw new NotSupportedException($"ZPL function '{Name}' is not implemented.")
            };
            return new(Finite(value));
        }
    }

    private abstract record Statement(int Line) { public abstract void Run(Execution state); }
    private sealed record Assignment(int Line, string Name, Expression Value) : Statement(Line)
    { public override void Run(Execution state) => state.Assign(Name, Value.Read(state)); }
    private sealed record ReturnValue(int Line, Expression Slot, Expression Value) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            var slot = Integer(Slot.Read(state).Number);
            if (slot is < 0 or > 50) throw new ArgumentOutOfRangeException(nameof(Slot), "OPTRETURN slots are 0..50.");
            state.Results[slot] = Finite(Value.Read(state).Number);
        }
    }
    private sealed record Conditional(int Line, Expression Condition, IReadOnlyList<Statement> True, IReadOnlyList<Statement> False) : Statement(Line)
    { public override void Run(Execution state) => state.Run(Condition.Read(state).Number != 0 ? True : False); }
    private sealed record Loop(int Line, string Counter, Expression Start, Expression Stop, Expression Increment, IReadOnlyList<Statement> Body) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            var start = Start.Read(state).Number; var stop = Stop.Read(state).Number; var increment = Increment.Read(state).Number;
            if (increment == 0 || start < stop && increment < 0 || start > stop && increment > 0)
                throw new ArgumentException("FOR requires a nonzero increment toward its stop value.");
            for (var value = start; increment > 0 ? value <= stop : value >= stop;)
            {
                state.Tick(); state.Variables[Counter] = new(value); state.Run(Body);
                var next = Finite(value + increment);
                if (next == value) throw new ArgumentException("FOR counter cannot advance at this floating-point scale.");
                state.Variables[Counter] = new(next); value = next;
            }
        }
    }
    private sealed record Terminate(int Line) : Statement(Line)
    { public override void Run(Execution state) => throw new EndProgram(); }
    private sealed class EndProgram : Exception;
    private sealed partial class Execution(Optic optic, IReadOnlyList<double> arguments)
    {
        private int _operations, _queries;
        public Optic Optic { get; } = optic;
        public IReadOnlyList<double> Arguments { get; } = arguments;
        public Dictionary<string, Value> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, double> Results { get; } = new();
        public void Tick()
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            if (++_operations > MaximumOperations) throw new InvalidOperationException("ZPL execution exceeded the bounded operation budget.");
        }
        public void OpticalQuery() { Tick(); if (++_queries > MaximumOpticalQueries) throw new InvalidOperationException("ZPL exceeded the optical-query budget."); }
        public void Run(IReadOnlyList<Statement> statements)
        {
            foreach (var statement in statements)
            {
                Tick();
                try { statement.Run(this); }
                catch (Exception exception) when (exception is ArgumentException or ArithmeticException or InvalidOperationException or NotSupportedException)
                { throw new InvalidOperationException($"ZPL line {statement.Line}: {exception.Message}", exception); }
            }
        }
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : throw new ArithmeticException("ZPL produced a nonfinite number.");
    private static int Integer(double value) => double.IsFinite(value) && value == Math.Truncate(value) && value is >= int.MinValue and <= int.MaxValue
        ? (int)value : throw new ArgumentException("ZPL requires an exact integer here.");

    private static readonly IReadOnlyDictionary<string, int> Arities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["ABSO"] = 1,
        ["ACOS"] = 1,
        ["ASIN"] = 1,
        ["ATAN"] = 1,
        ["SINE"] = 1,
        ["COSI"] = 1,
        ["TANG"] = 1,
        ["SQRT"] = 1,
        ["EXPE"] = 1,
        ["LOGE"] = 1,
        ["LOGT"] = 1,
        ["POWR"] = 2,
        ["NSUR"] = 0,
        ["NWAV"] = 0,
        ["PWAV"] = 0,
        ["THIC"] = 1,
        ["RADI"] = 1,
        ["CONI"] = 1,
        ["SDIA"] = 1,
        ["GLCX"] = 1,
        ["GLCY"] = 1,
        ["GLCZ"] = 1,
        ["PVHX"] = 0,
        ["PVHY"] = 0,
        ["PVPX"] = 0,
        ["PVPY"] = 0,
        ["PVEX"] = 0,
        ["PVEY"] = 0,
        ["OPEV"] = 7,
        ["OPEW"] = 9,
        ["SLEN"] = 1,
        ["SVAL"] = 1
        ,
        ["RAYX"] = 1,
        ["RAYY"] = 1,
        ["RAYZ"] = 1,
        ["RAYL"] = 1,
        ["RAYM"] = 1,
        ["RAYN"] = 1,
        ["RAGX"] = 1,
        ["RAGY"] = 1,
        ["RAGZ"] = 1,
        ["RAGL"] = 1,
        ["RAGM"] = 1,
        ["RAGN"] = 1,
        ["RANX"] = 1,
        ["RANY"] = 1,
        ["RANZ"] = 1,
        ["RAYE"] = 0,
        ["RAYV"] = 0
    };
    private static string ValidateOperand(string code)
    {
        code = MeritFunctionCatalog.CanonicalType(code);
        if (!ZemaxOperandRegistry.TryGet(code, out var descriptor) || descriptor.SupportLevel != ZemaxOperandSupportLevel.Executable
            || code is "ZPLM" or "UDOC" or "CMFV" || MeritFunctionCatalog.IsSystemStateOperand(code))
            throw new NotSupportedException($"ZPL OCOD('{code}') is not a supported read-only standalone query.");
        return code;
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*\\$?$")]
    private static partial Regex Identifier();
}

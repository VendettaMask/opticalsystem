using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.Optimization;

public sealed record ZplMeritExecutionResult(IReadOnlyDictionary<int, double> Results, string Output);

public sealed partial class ZplMeritProgram
{
    private static readonly IReadOnlyDictionary<string, int> SurfacePropertyCodes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    { ["COMM"] = 1, ["CURV"] = 2, ["THIC"] = 3, ["GLAS"] = 4, ["CONI"] = 5, ["SDIA"] = 6, ["TCE"] = 7 };
    private static readonly HashSet<string> RayFunctionNames = new(StringComparer.OrdinalIgnoreCase)
    { "RAYX","RAYY","RAYZ","RAYL","RAYM","RAYN","RAGX","RAGY","RAGZ","RAGL","RAGM","RAGN","RANX","RANY","RANZ","RAYE","RAYV" };
    private sealed record PrintValues(int Line, IReadOnlyList<Expression> Values, bool NewLine) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            foreach (var expression in Values)
            {
                var value = expression.Read(state); state.Write(value.Text ?? state.Format.Render(value.Number));
            }
            if (NewLine) state.Write("\n");
        }
    }
    private sealed record SetFormat(int Line, NumericFormat Format) : Statement(Line)
    { public override void Run(Execution state) => state.Format = Format; }
    private sealed record NumericFormat(int Width = 0, int Precision = 6, char Specifier = 'f', bool Left = false, bool Zero = false, bool Plus = false, string Prefix = "", string Suffix = "")
    {
        public static NumericFormat Parse(string source)
        {
            var match = Regex.Match(source, "^(?<m>[0-9]{0,3})(?:\\.(?<n>[0-9]{1,2}))?(?:\\s+(?<kind>EXP|INT))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            NumericFormat result;
            if (match.Success && match.Groups["m"].Length + match.Groups["n"].Length > 0)
            {
                var width = match.Groups["m"].Length == 0 ? 0 : int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
                var precision = match.Groups["n"].Length == 0 ? 0 : int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
                var kind = match.Groups["kind"].Value.ToUpperInvariant();
                result = new(width, precision, kind == "EXP" ? 'E' : kind == "INT" || !match.Groups["n"].Success ? 'd' : 'f');
            }
            else
            {
                var literal = Regex.Match(source, "^\"(?<prefix>[^%]*)%(?<flags>[-+0# ]*)(?<width>[0-9]{0,3})(?:\\.(?<precision>[0-9]{1,2}))?(?<specifier>[diufFeEgG])(?<suffix>[^%]*)\"(?:\\s+LIT)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!literal.Success) throw new ArgumentException("Unsupported or unsafe FORMAT specifier.");
                var flags = literal.Groups["flags"].Value;
                if (flags.Contains('#') && literal.Groups["specifier"].Value[0] is not ('d' or 'i' or 'u'))
                    throw new NotSupportedException("Alternate floating-point C formats are not connected.");
                result = new(literal.Groups["width"].Length == 0 ? 0 : int.Parse(literal.Groups["width"].Value, CultureInfo.InvariantCulture),
                    literal.Groups["precision"].Length == 0 ? 6 : int.Parse(literal.Groups["precision"].Value, CultureInfo.InvariantCulture),
                    literal.Groups["specifier"].Value[0], flags.Contains('-'), flags.Contains('0'), flags.Contains('+'), literal.Groups["prefix"].Value, literal.Groups["suffix"].Value);
            }
            if (result.Width > 360 || result.Precision > 17) throw new ArgumentException("FORMAT exceeds supported width/precision.");
            return result;
        }
        public string Render(double value)
        {
            value = Finite(value); var integer = Specifier is 'd' or 'i' or 'u';
            if (Specifier == 'u' && value < 0) throw new ArgumentException("Unsigned FORMAT requires a nonnegative number.");
            var number = integer ? Math.Truncate(value).ToString("F0", CultureInfo.InvariantCulture)
                : value.ToString($"{Specifier}{Precision}", CultureInfo.InvariantCulture);
            if (Plus && value >= 0) number = "+" + number;
            if (Width > number.Length)
            {
                var padding = new string(Zero && !Left ? '0' : ' ', Width - number.Length);
                number = Left ? number + padding : Zero && (number[0] == '-' || number[0] == '+') ? number[..1] + padding + number[1..] : padding + number;
            }
            return Prefix + number + Suffix;
        }
    }
    private sealed record SetSurfaceProperty(int Line, Expression Surface, Expression Code, Expression Value) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            var surface = state.Surface(Integer(Surface.Read(state).Number)); var code = Integer(Code.Read(state).Number); var value = Value.Read(state);
            var unit = state.Optic.LensLengthUnit.Millimeters();
            switch (code)
            {
                case 1: surface.Label = BoundedString(value.String); break;
                case 2: surface.Radius = value.Number == 0 ? double.PositiveInfinity : Finite(unit / value.Number); break;
                case 3: surface.Thickness = Finite(unit * value.Number); break;
                case 4:
                    var material = state.Optic.Materials.Resolve(value.String);
                    if (material is Materials.UnresolvedMaterial) throw new NotSupportedException("SURP GLAS requires a resolved material.");
                    surface.MaterialAfter = material; break;
                case 5: surface.Conic = value.Number; break;
                case 6:
                    if (value.Number < 0) throw new NotSupportedException("SURP SDIA automatic solve is not connected; use a nonnegative fixed semi-diameter.");
                    surface.SemiDiameter = Finite(unit * value.Number); surface.SemiDiameterFixed = true; break;
                case 7: surface.ThermalExpansionPpmPerC = value.Number; break;
                default: throw new NotSupportedException($"SURP property {code} is not connected.");
            }
            state.Changed();
        }
    }
    private sealed record UpdateOptic(int Line) : Statement(Line)
    { public override void Run(Execution state) { state.Optic.Pickups.ApplyAll(); state.Changed(); } }
    private sealed record SetStop(int Line, Expression Number) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            var surface = state.Surface(Integer(Number.Read(state).Number));
            if (surface.Number == 0 || ReferenceEquals(surface, state.Optic.SurfaceGroup.Items[^1])) throw new ArgumentException("STOPSURF requires an actual optical surface.");
            foreach (var item in state.Optic.SurfaceGroup.Items) item.IsStop = ReferenceEquals(item, surface);
            state.Changed();
        }
    }
    private sealed record TraceRay(int Line, IReadOnlyList<Expression> Arguments) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            state.OpticalQuery(); var values = Arguments.Select(argument => argument.Read(state).Number).ToArray();
            if (values.Take(4).Any(v => Math.Abs(v) > 1)) throw new ArgumentOutOfRangeException(nameof(Arguments), "RAYTRACE coordinates must be in [-1,1].");
            var number = values.Length == 5 ? Integer(values[4]) : Math.Max(1, state.Optic.Wavelengths.ToList().FindIndex(w => w.IsPrimary) + 1);
            if (number < 1 || number > state.Optic.Wavelengths.Count) throw new ArgumentOutOfRangeException(nameof(Arguments), "RAYTRACE wavelength does not exist.");
            var ray = state.Optic.SequentialRayTracer.RayGenerator.GenerateGeneric(values[0], values[1], values[2], values[3],
                state.Optic.Wavelengths[number - 1].Micrometers, aimAtStop: state.Optic.RayAimingEnabled).Rays.Single();
            var result = state.Optic.SequentialRayTracer.TraceApertureDiagnosticHistory(ray, ignoreScalarTransmission: true);
            if (result.Diagnostic.UnclippedImage is null)
                throw new NotSupportedException("ZPL RAYTRACE miss/TIR error-code transport is not connected; failed rays cannot be read as valid coordinates.");
            state.RayHistory = result.History; state.RayVignette = result.Diagnostic.FirstBlockedSurfaceIndex ?? 0;
        }
    }
    private sealed partial class Execution
    {
        public StringBuilder Output { get; } = new();
        public NumericFormat Format { get; set; } = new();
        public IReadOnlyList<RayTraceSample>? RayHistory { get; set; }
        public int RayVignette { get; set; }
        public void Write(string value)
        { Tick(); if ((long)Output.Length + value.Length > 262144) throw new InvalidOperationException("ZPL output exceeds the text budget."); Output.Append(value); }
        public OpticalSurface Surface(int number) => Optic.SurfaceGroup.Items.FirstOrDefault(s => s.Number == number)
            ?? throw new ArgumentOutOfRangeException(nameof(number), "ZPL surface does not exist.");
        public void Changed() { Optic.InvalidateRayTraceCache(); Optic.SurfaceGroup.Renumber(); RayHistory = null; }
        public double ReadRay(string function, double[] arguments)
        {
            if (RayHistory is null) throw new InvalidOperationException("Execute RAYTRACE before reading ray functions, and repeat it after changing the lens.");
            if (function == "RAYE") return 0; if (function == "RAYV") return RayVignette;
            var number = Integer(arguments[0]);
            if (number == 0 && ObjectConjugate.IsInfinite(Optic.SurfaceGroup.Items[0])) throw new InvalidOperationException("An infinite object has no finite ray intercept.");
            var sample = RayHistory.FirstOrDefault(s => s.SurfaceNumber == number)
                ?? throw new ArgumentOutOfRangeException(nameof(arguments), "No finite ray result at this surface.");
            var surface = Surface(number); var global = function.StartsWith("RAG", StringComparison.Ordinal);
            var axis = function[^1]; var position = axis is 'X' or 'Y' or 'Z';
            var vector = function.StartsWith("RAN", StringComparison.Ordinal)
                ? surface.Geometry.SurfaceNormal(surface.CoordinateSystem.ToLocalPoint(sample.Position))
                : position ? global ? sample.Position : surface.CoordinateSystem.ToLocalPoint(sample.Position)
                    : global ? sample.Direction : surface.CoordinateSystem.ToLocalDirection(sample.Direction);
            var value = axis is 'X' or 'L' ? vector.X : axis is 'Y' or 'M' ? vector.Y : vector.Z;
            return Finite(value / (position && !function.StartsWith("RAN", StringComparison.Ordinal) ? Optic.LensLengthUnit.Millimeters() : 1));
        }
    }
}

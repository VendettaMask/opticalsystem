using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Uniform emission along a zero-thickness helical wire, isotropic in direction.</summary>
public sealed record SourceFilamentParameters(
    double LengthMillimeters = 5,
    double RadiusMillimeters = 2,
    double Turns = 8,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    public Vector3D Position(double fraction)
    {
        if (!double.IsFinite(fraction) || fraction is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(fraction));
        var (sin, cos) = Math.SinCos(2 * Math.PI * Math.IEEERemainder(Turns * fraction, 1));
        return new(RadiusMillimeters * cos, RadiusMillimeters * sin, LengthMillimeters * fraction);
    }

    internal Vector3D[][] SymbolFaces()
    {
        if (LengthMillimeters == 0 && (RadiusMillimeters == 0 || Turns == 0))
        {
            var center = Position(0);
            return [new[] { new Vector3D(-.25, -.25, 0), new(.25, -.25, 0), new(.25, .25, 0), new(-.25, .25, 0) }
                .Select(p => p + center).ToArray()];
        }
        var count = (int)Math.Clamp(Math.Ceiling(Math.Abs(Turns) * 32), 32, 4096);
        // A narrow ribbon gives the mathematical wire a visible source symbol.
        // Its display width never participates in emission or intersection.
        var width = Math.Max(Math.Abs(LengthMillimeters), RadiusMillimeters) * .001;
        var faces = new Vector3D[count][];
        for (var i = 0; i < count; i++)
        {
            var a = (double)i / count;
            var b = (double)(i + 1) / count;
            var p = Position(a);
            var q = Position(b);
            var (sa, ca) = Math.SinCos(2 * Math.PI * Math.IEEERemainder(Turns * a, 1));
            var (sb, cb) = Math.SinCos(2 * Math.PI * Math.IEEERemainder(Turns * b, 1));
            var offsetA = new Vector3D(ca, sa, 0) * width;
            var offsetB = new Vector3D(cb, sb, 0) * width;
            faces[i] = [p - offsetA, p + offsetA, q + offsetB, q - offsetB];
        }
        return faces;
    }
}

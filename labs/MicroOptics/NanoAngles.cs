using System.Text.Json.Serialization;

namespace OpticalSystemDesign.MicroOptics;

// X and Y are global. Normal is positive into the selected air half-space
// (−Z for incidence and transmission, +Z for reflection).
public readonly record struct NanoDirection(double X, double Y, double Normal)
{
    public static NanoDirection FromAngles(double tilt, double azimuth)
    {
        var (sin, cos) = Math.SinCos(tilt * (Math.PI / 180));
        // Retain exact zeros on the lattice axes. The oblique time
        // matrix couples a whole row or column for each nonzero slope.
        var (sy, sx) = double.SinCosPi(azimuth / 180);
        return new(sin * sx, sin * sy, cos);
    }

    public double PolarDegrees => Math.Atan2(Math.Sqrt(X * X + Y * Y), Normal) * (180 / Math.PI);
    public double? AzimuthDegrees
    {
        get
        {
            if (X * X + Y * Y < 1e-28) return null;
            double phi = Math.Atan2(Y, X) * (180 / Math.PI);
            return (phi + 360) % 360;
        }
    }

    internal const double GrazingTolerance = 1e-13;
    internal static bool Propagates(double transverseSquared) => transverseSquared < 1 - GrazingTolerance;
}

public sealed record NanoDetector(double TiltDegrees = 0, double AzimuthDegrees = 0, double HalfAngleDegrees = 90)
{
    internal bool Valid => TiltDegrees is >= 0 and <= 90 && HalfAngleDegrees is >= 0 and <= 90 &&
        Math.Abs(AzimuthDegrees) <= 360;
    [JsonIgnore] public NanoDirection Axis => NanoDirection.FromAngles(TiltDegrees, AzimuthDegrees);

    public bool Accepts(NanoDirection ray)
    {
        // Chord distance avoids loss of precision for a zero-width cone.
        var axis = Axis;
        double dx = ray.X - axis.X, dy = ray.Y - axis.Y, dz = ray.Normal - axis.Normal;
        double limit = 2 * Math.Sin(HalfAngleDegrees * (Math.PI / 360)) + 1e-13;
        return dx * dx + dy * dy + dz * dz <= limit * limit;
    }
}

public readonly record struct NanoDiffractionOrder(int M, int N, NanoDirection Direction,
    double Transmission, double Reflection, bool InTransmissionCone, bool InReflectionCone)
{
    internal NanoDiffractionOrder WithDetectors(NanoScene scene) => this with
    {
        InTransmissionCone = scene.TransmittedDetector.Accepts(Direction),
        InReflectionCone = scene.ReflectedDetector.Accepts(Direction)
    };
}

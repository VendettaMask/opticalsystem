using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.LensDfm;

internal sealed class RadialFace(OpticalSurface surface, FaceOptions options, bool rear, double diameter, double processDiameter)
{
    internal OpticalSurface Surface => surface;
    internal FaceOptions Options => options;
    internal int Number => surface.Number;
    internal int Side => rear ? -1 : 1;
    internal double Edge => diameter / 2;
    internal double Process => processDiameter / 2;
    internal double Clear => options.ClearDiameter / 2 ??
        (surface.PhysicalAperture is CircularAperture circle ? circle.Radius : surface.SemiDiameter);
    internal double Flat => options.FlatFromRadius ?? (surface.ChipZone > 0 ? surface.SemiDiameter + surface.ChipZone
        : surface.MechanicalSemiDiameterOverride is double m && m < Edge ? m : double.PositiveInfinity);
    internal double OpticalEnd => Math.Min(Flat, Process);
    internal double? Radius => double.IsFinite(surface.Radius) && Math.Abs(surface.Radius) >= 1e-12 ? surface.Radius : null;
    internal bool Standard => surface.Geometry is StandardGeometry or PlaneGeometry or StandardGratingGeometry or PlaneGratingGeometry;
    internal bool Plane => Standard && Radius == null;
    internal bool Sphere => Standard && Radius.HasValue && surface.Conic == 0;
    internal bool Aspheric => !Plane && !Sphere;
    internal bool Numerical => surface.Geometry is ForbesQGeometry or ForbesNormalSlopeGeometry or NormalizedPolynomialGeometry;
    internal double? Zone => (surface.Geometry as ConcentricZoneGeometry)?.BoundaryRadius;
    internal bool Supported
    {
        get
        {
            var p = surface.CoordinateSystem;
            return !surface.IsReflective && p.Origin.X == 0 && p.Origin.Y == 0
                && p.RotationXDegrees == 0 && p.RotationYDegrees == 0
                && surface.PhysicalAperture is null or CircularAperture
                && (ManufacturingProfileGeometry.IsSupported(surface.Geometry)
                    || surface.Geometry is ForbesNormalSlopeGeometry or ConcentricZoneGeometry { BreakSag: false }
                        or NormalizedPolynomialGeometry { Basis: not SagPolynomialBasis.Cartesian });
        }
    }

    internal double Sag(double r) => surface.Geometry.Sag(Math.Min(r, Flat), 0);

    internal bool Covers(double r)
    {
        var end = Math.Min(r, Flat);
        if (!double.IsFinite(end) || end < 0 || !double.IsFinite(Sag(0)) || !double.IsFinite(Sag(end))) return false;
        if (surface.Geometry is ConcentricZoneGeometry zones)
            return Math.Min(end, zones.BoundaryRadius) <= ManufacturingProfileGeometry.MaximumRadius(zones.Inner)
                && (end <= zones.BoundaryRadius || end <= ManufacturingProfileGeometry.MaximumRadius(zones.Outer));
        if (Radius is not double radius || surface.Conic <= -1) return true;
        return end <= Math.Abs(radius) / Math.Sqrt(1 + surface.Conic);
    }

    internal (double Slope, double Second) Differential(double r)
    {
        if (r > Flat || Plane) return (0, 0);
        IGeometry g = surface.Geometry;
        if (g is ConcentricZoneGeometry zones) g = r <= zones.BoundaryRadius ? zones.Inner : zones.Outer;
        if (g is StandardGratingGeometry grating) g = grating.Base;
        if (Numerical) return Difference(r);
        var standard = g switch
        {
            EvenAsphereGeometry even => even.Base,
            OddAsphereGeometry odd => odd.Base,
            StandardGeometry s => s,
            _ => throw new NotSupportedException(g.Kind)
        };
        var radial = g switch
        {
            EvenAsphereGeometry even => even.Coefficients,
            OddAsphereGeometry odd => odd.Coefficients,
            _ => Array.Empty<double>()
        };
        if (r == 0 && g is OddAsphereGeometry && radial.Count > 0 && radial[0] != 0)
            return (radial[0], 2 * radial.ElementAtOrDefault(1) + (Radius is double radius ? 1 / radius : 0));
        var c = Math.Abs(standard.Radius) < 1e-12 ? 0 : 1 / standard.Radius;
        if (1 - (1 + standard.Conic) * c * c * r * r <= 0
            || standard.Conic > -1 && c != 0 && r == Math.Abs(standard.Radius) / Math.Sqrt(1 + standard.Conic))
            return (Math.CopySign(double.PositiveInfinity, c), double.NaN);
        var d = SurfaceDifferentialMetrics.Radial(standard, radial, g is OddAsphereGeometry, r, 0);
        return (d.Dx, d.Dxx);
    }

    private (double, double) Difference(double r)
    {
        var h = Math.Max(1e-10, Math.Min(Edge, Flat) * 1e-4);
        var a = Sag(r);
        if (r == 0)
        {
            var vertexSlope = surface.Geometry is NormalizedPolynomialGeometry
            { Basis: SagPolynomialBasis.Radial, TermCount: > 0 } poly ? poly.Coefficients[0] / poly.NormalizationRadius : 0;
            return (vertexSlope, 2 * (Sag(h) - a - vertexSlope * h) / (h * h));
        }
        var plus = r + h <= Flat ? Sag(r + h) : double.NaN;
        var minus = r >= h ? Sag(r - h) : double.NaN;
        if (double.IsFinite(plus) && double.IsFinite(minus))
            return ((plus - minus) / (2 * h), (plus - 2 * a + minus) / (h * h));
        if (!double.IsFinite(plus)) h = -h;
        var b = Sag(r + h);
        var c = Sag(r + 2 * h);
        return ((-3 * a + 4 * b - c) / (2 * h), (a - 2 * b + c) / (h * h));
    }

    internal RadialSample Sample(double r)
    {
        var (s, second) = Differential(r);
        var norm = double.Hypot(1, s);
        var meridian = Sphere && r <= Flat ? 1 / Radius!.Value : second / norm / norm / norm;
        var sagittal = r == 0 ? (s == 0 ? meridian : double.NaN) : Math.Sin(Math.Atan(s)) / r;
        return new(r, Sag(r), Math.Atan(s), DfmEvaluation.Finite(s),
            DfmEvaluation.Finite(meridian), DfmEvaluation.Finite(sagittal));
    }
}

internal static class RadialSearch
{
    internal static double[] Grid(double end, bool fast, Func<double, double> f, params double?[] knots)
    {
        var points = new SortedSet<double> { 0, end };
        foreach (var knot in knots)
            if (knot is > 0 && knot < end) points.Add(knot.Value);
        var n = fast ? 32 : 128;
        for (var i = 1; i < n; i++) points.Add(end * ((double)i / n));
        var grid = points.ToArray();
        var a = f(0);
        for (var i = 1; i < grid.Length; i++)
        {
            var b = f(grid[i]);
            Refine(grid[i - 1], grid[i], a, b, fast ? 2 : 5);
            a = b;
        }
        return points.ToArray();

        void Refine(double lo, double hi, double left, double right, int depth)
        {
            var mid = (lo + hi) / 2;
            if (depth == 0 || mid == lo || mid == hi) return;
            var y = f(mid);
            if (!double.IsFinite(y) || Math.Abs(2 * y - left - right) >
                0.05 * Math.Abs(left - right) + 1e-11 * Math.Max(1, Math.Abs(y)))
            {
                points.Add(mid);
                Refine(lo, mid, left, y, depth - 1);
                Refine(mid, hi, y, right, depth - 1);
            }
        }
    }

    internal static IEnumerable<double> Roots(double[] grid, Func<double, double> f)
    {
        var left = f(grid[0]);
        for (var i = 1; i < grid.Length; i++)
        {
            var right = f(grid[i]);
            if (right == 0 && left != 0 && i + 1 < grid.Length && Opposite(left, f(grid[i + 1])))
                yield return grid[i];
            else if (Opposite(left, right))
            {
                var a = grid[i - 1];
                var b = grid[i];
                for (var j = 0; j < 58; j++)
                {
                    var mid = (a + b) / 2;
                    if (a == mid || b == mid) break;
                    var y = f(mid);
                    if (y == 0) { a = b = mid; break; }
                    if (Opposite(left, y)) b = mid;
                    else a = mid;
                }
                yield return (a + b) / 2;
            }
            left = right;
        }
        static bool Opposite(double x, double y) => x < 0 && y > 0 || x > 0 && y < 0;
    }

    internal static double Minimize(double a, double b, Func<double, double> f)
    {
        const double phi = 0.6180339887498949;
        var x = b - phi * (b - a);
        var y = a + phi * (b - a);
        var fx = f(x);
        var fy = f(y);
        for (var i = 0; i < 64; i++)
        {
            if (fx <= fy)
            {
                b = y; y = x; fy = fx;
                x = b - phi * (b - a); fx = f(x);
            }
            else
            {
                a = x; x = y; fx = fy;
                y = a + phi * (b - a); fy = f(y);
            }
        }
        return (a + b) / 2;
    }
}

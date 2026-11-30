using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Services;

public sealed record BiocularVergence(double ConvergenceMilliradians, double DipvergenceMilliradians);

/// <summary>Matches the right-eye chief ray to the left-eye image coordinate using physical ray tracing.</summary>
public static class BiocularMetrics
{
    public static BiocularVergence Compute(Optic left, Optic right, int wavelengthNumber,
        bool directionCosines, double x, double y)
    {
        if (left.FieldDefinition != FieldDefinitionKind.Angle || right.FieldDefinition != FieldDefinitionKind.Angle)
            throw new NotSupportedException("Biocular vergence requires angular fields in both configurations.");
        if (!double.IsFinite(x) || !double.IsFinite(y) || wavelengthNumber < 1
            || wavelengthNumber > left.Wavelengths.Count || wavelengthNumber > right.Wavelengths.Count)
            throw new ArgumentOutOfRangeException(nameof(wavelengthNumber));
        if (directionCosines)
        {
            var square = x * x + y * y;
            if (!(square < 1)) throw new ArgumentOutOfRangeException(nameof(x), "Direction cosines must define a forward ray.");
            var z = Math.Sqrt(1 - square);
            x = Math.Atan2(x, z) * 180 / Math.PI; y = Math.Atan2(y, z) * 180 / Math.PI;
        }
        if (Math.Abs(x) >= 89 || Math.Abs(y) >= 89)
            throw new NotSupportedException("Biocular vergence currently supports forward angular fields below 89 degrees.");
        var target = Intercept(left, x, y);
        var rx = x; var ry = y;
        for (var iteration = 0; iteration < 30; iteration++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var current = Intercept(right, rx, ry);
            var ex = current.X - target.X; var ey = current.Y - target.Y;
            var norm = double.Hypot(ex, ey);
            if (norm <= 1e-10 * Math.Max(1, double.Hypot(target.X, target.Y)))
                return new((x - rx) * Math.PI / 180 * 1000, (ry - y) * Math.PI / 180 * 1000);
            const double h = 1e-4;
            var xp = Intercept(right, rx + h, ry); var xm = Intercept(right, rx - h, ry);
            var yp = Intercept(right, rx, ry + h); var ym = Intercept(right, rx, ry - h);
            var a = (xp.X - xm.X) / (2 * h); var b = (yp.X - ym.X) / (2 * h);
            var c = (xp.Y - xm.Y) / (2 * h); var d = (yp.Y - ym.Y) / (2 * h);
            var determinant = a * d - b * c;
            if (!double.IsFinite(determinant) || Math.Abs(determinant) <= 1e-13 * Math.Max(1, Math.Abs(a * d) + Math.Abs(b * c)))
                throw new InvalidOperationException("Right-eye image matching is singular.");
            var dx = (d * ex - b * ey) / determinant; var dy = (a * ey - c * ex) / determinant;
            var accepted = false;
            for (var damping = 1d; damping >= 1d / 1024; damping *= .5)
            {
                var nx = rx - damping * dx; var ny = ry - damping * dy;
                if (Math.Abs(nx) >= 89 || Math.Abs(ny) >= 89) continue;
                var candidate = Intercept(right, nx, ny);
                if (double.Hypot(candidate.X - target.X, candidate.Y - target.Y) >= norm) continue;
                rx = nx; ry = ny; accepted = true; break;
            }
            if (!accepted) throw new InvalidOperationException("Right-eye image matching could not reduce its residual.");
        }
        throw new InvalidOperationException("Right-eye image matching did not converge.");

        (double X, double Y) Intercept(Optic optic, double ax, double ay)
        {
            var wave = optic.Wavelengths[wavelengthNumber - 1].Micrometers;
            var rays = optic.SequentialRayTracer.RayGenerator.GenerateAtPhysicalField(ax, ay, 0, 0, wave,
                aimAtStop: optic.RayAimingEnabled);
            using var trace = optic.SequentialRayTracer.Trace(rays, TraceRequest.FinalOnly(false));
            var image = optic.SurfaceGroup.Items[^1];
            if (!trace.TryGetSample(0, optic.SurfaceGroup.Items.Count - 1, out var sample) || sample.Vignetted || sample.Intensity <= 0)
                throw new InvalidOperationException("A biocular chief ray did not reach the image without vignetting.");
            var point = image.CoordinateSystem.ToLocalPoint(sample.Position);
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) throw new InvalidOperationException("Invalid biocular image intercept.");
            return (point.X, point.Y);
        }
    }
}

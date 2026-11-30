using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Services;

public enum RayTransferAxes { PupilMarginals, TransportedObjectAxes }

public sealed record RayTransverseFrame(Vector3D Origin, Vector3D Z, Vector3D X, Vector3D Y);

/// <summary>Coordinates are (x,y,dx/dz,dy/dz) on actual reference-ray-normal planes.</summary>
public sealed class RealRayTransfer
{
    private readonly double[,] _matrix;
    internal RealRayTransfer(double[,] matrix, RayTransverseFrame input, RayTransverseFrame output)
    { _matrix = matrix; Input = input; Output = output; }
    public RayTransverseFrame Input { get; }
    public RayTransverseFrame Output { get; }
    public double this[int row, int column] => _matrix[row, column];
}

/// <summary>One shared converged 4D real-ray transport for Gaussian beams and directional power.</summary>
public static class RealRayDifferentialTransport
{
    public static RealRayTransfer Compute(Optic optic, int startSurface, int endSurface, int wavelengthNumber,
        double fieldX, double fieldY, double pupilX = 0, double pupilY = 0,
        RayTransferAxes axes = RayTransferAxes.TransportedObjectAxes)
    {
        var surfaces = optic.SurfaceGroup.Items;
        var start = surfaces.ToList().FindIndex(s => s.Number == startSurface);
        var end = surfaces.ToList().FindIndex(s => s.Number == endSurface);
        if (start < 1 || end < start || wavelengthNumber < 1 || wavelengthNumber > optic.Wavelengths.Count
            || !Enum.IsDefined(axes) || new[] { fieldX, fieldY, pupilX, pupilY }.Any(value => !double.IsFinite(value)))
            throw new ArgumentOutOfRangeException(nameof(startSurface), "Invalid real-ray differential references.");
        if (double.Hypot(pupilX, pupilY) > 1 - 1e-4)
            throw new NotSupportedException("Symmetric differential transport requires an interior pupil point.");
        var wavelength = optic.Wavelengths[wavelengthNumber - 1].Micrometers;
        var reference = Trace(fieldX, fieldY, pupilX, pupilY);
        RayTransverseFrame input, output;
        if (axes == RayTransferAxes.PupilMarginals)
        {
            var marginalX = Trace(fieldX, fieldY, 1, 0); var marginalY = Trace(fieldX, fieldY, 0, 1);
            input = MovingFrame(reference[0], marginalX[0], marginalY[0], incoming: true);
            output = MovingFrame(reference[1], marginalX[1], marginalY[1], incoming: false);
        }
        else
        {
            var z = Direction(reference[0], true);
            var objectX = surfaces[0].CoordinateSystem.ToGlobalDirection(new(1, 0, 0));
            var x = Unit(objectX - z * Dot(objectX, z));
            input = new(reference[0].Position, z, x, Unit(Cross(z, x)));
            var outZ = Direction(reference[1], false);
            output = new(reference[1].Position, outZ, Rotate(input.X, z, outZ), Rotate(input.Y, z, outZ));
        }
        var coarse = Transfer(1e-4); var fine = Transfer(5e-5);
        for (var row = 0; row < 4; row++) for (var column = 0; column < 4; column++)
            if (!double.IsFinite(fine[row, column])
                || Math.Abs(fine[row, column] - coarse[row, column]) > 2e-5 * Math.Max(1, Math.Abs(fine[row, column])))
                throw new InvalidOperationException("Real-ray differential transport did not converge.");
        return new(fine, input, output);

        RayTraceSampleValue[] Trace(double x, double y, double px, double py)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var rays = optic.SequentialRayTracer.RayGenerator.GenerateAtPhysicalField(x, y, px, py, wavelength,
                aimAtStop: optic.RayAimingEnabled);
            using var trace = optic.SequentialRayTracer.Trace(rays, TraceRequest.Selected([start, end]));
            return new[] { start, end }.Select(index =>
            {
                if (!trace.TryGetSample(0, index, out var hit) || hit.Vignetted || hit.Intensity <= 0)
                    throw new InvalidOperationException("A reference or differential ray does not reach the requested surface.");
                return hit;
            }).ToArray();
        }

        double[,] Transfer(double step)
        {
            var from = new double[4, 4]; var to = new double[4, 4];
            for (var column = 0; column < 4; column++)
            {
                var delta = step * (column < 2 ? Math.Max(1, Math.Abs(column == 0 ? fieldX : fieldY)) : 1);
                var plus = Trace(fieldX + (column == 0 ? delta : 0), fieldY + (column == 1 ? delta : 0),
                    pupilX + (column == 2 ? delta : 0), pupilY + (column == 3 ? delta : 0));
                var minus = Trace(fieldX - (column == 0 ? delta : 0), fieldY - (column == 1 ? delta : 0),
                    pupilX - (column == 2 ? delta : 0), pupilY - (column == 3 ? delta : 0));
                var a = Coordinates(plus[0], input, true); var b = Coordinates(minus[0], input, true);
                var c = Coordinates(plus[1], output, false); var d = Coordinates(minus[1], output, false);
                for (var row = 0; row < 4; row++)
                { from[row, column] = (a[row] - b[row]) / (2 * delta); to[row, column] = (c[row] - d[row]) / (2 * delta); }
            }
            var inverse = Inverse(from); var result = new double[4, 4];
            for (var row = 0; row < 4; row++) for (var column = 0; column < 4; column++)
                for (var k = 0; k < 4; k++) result[row, column] += to[row, k] * inverse[k, column];
            return result;
        }
    }

    private static RayTransverseFrame MovingFrame(RayTraceSampleValue chief, RayTraceSampleValue marginalX,
        RayTraceSampleValue marginalY, bool incoming)
    {
        var z = Direction(chief, incoming);
        Vector3D Project(RayTraceSampleValue ray)
        {
            var direction = Direction(ray, incoming); var cosine = Dot(direction, z);
            if (Math.Abs(cosine) < 1e-8) throw new InvalidOperationException("A marginal ray is parallel to its reference plane.");
            return ray.Position - chief.Position - direction * (Dot(ray.Position - chief.Position, z) / cosine);
        }
        var x = Unit(Project(marginalX)); var y = Unit(Project(marginalY));
        if (Math.Abs(Dot(x, y)) > 2e-6)
            throw new NotSupportedException("The marginal-ray transverse axes are not orthogonal.");
        return new(chief.Position, z, x, y);
    }

    private static double[] Coordinates(RayTraceSampleValue ray, RayTransverseFrame frame, bool incoming)
    {
        var direction = Direction(ray, incoming); var cosine = Dot(direction, frame.Z);
        if (Math.Abs(cosine) < 1e-8) throw new InvalidOperationException("A differential ray is parallel to its reference plane.");
        var position = ray.Position - frame.Origin;
        position -= direction * (Dot(position, frame.Z) / cosine);
        return [Dot(position, frame.X), Dot(position, frame.Y), Dot(direction, frame.X) / cosine, Dot(direction, frame.Y) / cosine];
    }

    private static Vector3D Rotate(Vector3D value, Vector3D from, Vector3D to)
    {
        var cosine = Math.Clamp(Dot(from, to), -1, 1); var axis = Cross(from, to);
        if (cosine < -1 + 1e-10) throw new NotSupportedException("Antiparallel reference axes require an explicit roll convention.");
        return Unit(value + Cross(axis, value) + Cross(axis, Cross(axis, value)) / (1 + cosine));
    }
    private static Vector3D Direction(RayTraceSampleValue ray, bool incoming) => Unit(incoming
        ? ray.IncidentDirection ?? throw new InvalidOperationException("Missing incident ray direction.") : ray.Direction);
    internal static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    internal static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    internal static Vector3D Unit(Vector3D value) => double.IsFinite(value.Length) && value.Length > 1e-15 ? value / value.Length
        : throw new InvalidOperationException("Degenerate transverse reference axis.");

    private static double[,] Inverse(double[,] input)
    {
        var a = new double[4, 8];
        for (var row = 0; row < 4; row++)
        { for (var column = 0; column < 4; column++) a[row, column] = input[row, column]; a[row, row + 4] = 1; }
        for (var column = 0; column < 4; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < 4; row++) if (Math.Abs(a[row, column]) > Math.Abs(a[pivot, column])) pivot = row;
            if (!double.IsFinite(a[pivot, column]) || Math.Abs(a[pivot, column]) < 1e-13)
                throw new InvalidOperationException("The input rays do not span transverse phase space.");
            if (pivot != column) for (var k = 0; k < 8; k++) (a[pivot, k], a[column, k]) = (a[column, k], a[pivot, k]);
            var divisor = a[column, column]; for (var k = 0; k < 8; k++) a[column, k] /= divisor;
            for (var row = 0; row < 4; row++)
            {
                if (row == column) continue;
                var scale = a[row, column]; for (var k = 0; k < 8; k++) a[row, k] -= scale * a[column, k];
            }
        }
        var inverse = new double[4, 4];
        for (var row = 0; row < 4; row++) for (var column = 0; column < 4; column++) inverse[row, column] = a[row, column + 4];
        return inverse;
    }
}

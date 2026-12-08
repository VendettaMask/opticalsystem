using System.Runtime.CompilerServices;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>A faceted spherical cap with an incoherent polar/azimuth flux grid.</summary>
public sealed record NonSequentialPolarDetector(double MaximumAngleDegrees, double RadiusMillimeters, bool Reflective = false)
{
    // This is the physical detector boundary, independent of the angular data grid.
    // The native cap has 24 meridional intervals and 48 azimuthal intervals.
    private static readonly ConditionalWeakTable<NonSequentialPolarDetector, NonSequentialMeshGeometry> GeometryCache = new();

    internal void Validate(DetectorRectangleParameters detector)
    {
        if (!double.IsFinite(MaximumAngleDegrees) || MaximumAngleDegrees is < 1 or > 180
            || !double.IsFinite(RadiusMillimeters) || RadiusMillimeters <= 0
            || detector.PixelsX is < 10 or > 721 || detector.PixelsY is < 12 or > 720 || detector.PixelsY % 4 != 0
            || detector.FrontOnly || detector.IncidentSurface is not null || detector.PsfWavelengthNumber != 0
            || detector.PolarizationComponent != 0 || Reflective && detector.Absorb
            || detector.WidthMillimeters != 2 * RadiusMillimeters || detector.HeightMillimeters != 2 * RadiusMillimeters)
            throw new InvalidDataException("极坐标探测器需要有效球冠、径向与方位像素；不能使用平面端口、PSF 或偏振分量筛选。");
    }

    internal NonSequentialMeshGeometry Geometry => GeometryCache.GetValue(this, static p => p.CreateGeometry());

    private NonSequentialMeshGeometry CreateGeometry()
    {
        const int radial = 24, azimuth = 48;
        var vertices = new List<Vector3D>(); var triangles = new List<NonSequentialMeshTriangle>();
        for (var y = 0; y <= radial; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var theta = MaximumAngleDegrees * Math.PI / 180 * y / radial;
            for (var x = 0; x < azimuth; x++)
            {
                var phi = 2 * Math.PI * x / azimuth;
                vertices.Add(new(RadiusMillimeters * Math.Sin(theta) * Math.Cos(phi),
                    RadiusMillimeters * Math.Sin(theta) * Math.Sin(phi), RadiusMillimeters * Math.Cos(theta)));
            }
        }
        for (var y = 0; y < radial; y++) for (var x = 0; x < azimuth; x++)
        {
            var a = y * azimuth + x; var b = a + azimuth;
            var d = y * azimuth + (x + 1) % azimuth; var c = d + azimuth;
            if (y > 0) triangles.Add(new(a, b, d));
            if (y < radial - 1 || MaximumAngleDegrees < 180) triangles.Add(new(b, c, d));
        }
        return new(vertices, triangles);
    }

    public Vector3D[][] Faces() => Geometry.Triangles.Select(t => new[]
        { Geometry.Vertices[t.A], Geometry.Vertices[t.B], Geometry.Vertices[t.C] }).ToArray();

    internal (int Radial, double Azimuth)? Index(Vector3D direction, int radialPixels, int angularPixels)
    {
        var radial = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
        var theta = Math.Atan2(radial, direction.Z);
        var maximum = MaximumAngleDegrees * Math.PI / 180;
        if (!double.IsFinite(theta) || theta > maximum) return null;
        // Bin the angular ratio directly in radians. An intermediate degree
        // conversion can move an exact half-bin to its neighbouring pixel.
        var index = Math.Clamp((int)Math.Ceiling(theta * (radialPixels - 1) / maximum - .5), 0, radialPixels - 1);
        var phi = Math.Atan2(direction.Y, direction.X) * 180 / Math.PI;
        if (phi < 0) phi += 360;
        return (index, phi * angularPixels / 360);
    }

    public double PixelSolidAngle(int radialIndex, int radialPixels, int angularPixels)
    {
        var step = MaximumAngleDegrees * Math.PI / 180 / (radialPixels - 1);
        var lo = Math.Max(0, radialIndex - .5) * step;
        var hi = Math.Min(radialPixels - 1, radialIndex + .5) * step;
        return 2 * Math.PI / angularPixels * 2 * Math.Sin((hi + lo) / 2) * Math.Sin((hi - lo) / 2);
    }
}

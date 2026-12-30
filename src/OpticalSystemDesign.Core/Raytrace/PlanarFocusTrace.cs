using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.Raytrace;

/// <summary>Reuse the last free-space segment during one single-axis focus search only.</summary>
internal sealed class PlanarFocusTrace : IDisposable
{
    [ThreadStatic] private static PlanarFocusTrace? _current;
    private readonly PlanarFocusTrace? _previous;
    private readonly Optic _optic;
    private readonly Dictionary<(RealRay First, RealRay Last, int Count, bool Gaussian), Entry> _batches = new();
    private sealed record Entry(double ReferenceZ, RealRay[] Source, IReadOnlyList<RayTraceSample?> Hits);
    private int _retained;

    private PlanarFocusTrace(Optic optic)
    {
        _optic = optic;
        _previous = _current;
        _current = this;
    }

    public static PlanarFocusTrace? Start(Optic optic)
    {
        var surfaces = optic.SurfaceGroup.Items;
        var image = surfaces[^1];
        var frame = image.CoordinateSystem;
        return surfaces.Count < 3 || image.Geometry is not PlaneGeometry || image.PhysicalAperture is not null
            || image.IsStop || image.IsReflective || image.ScatteringModel is not null
            || frame.RotationXDegrees != 0 || frame.RotationYDegrees != 0
            || !string.Equals(surfaces[^2].MaterialAfterName, "Air", StringComparison.OrdinalIgnoreCase)
            || optic.ImageSpaceAfocal ? null : new PlanarFocusTrace(optic);
    }

    public void Dispose() => _current = _previous;

    public static bool Active(Optic optic) => ReferenceEquals(_current?._optic, optic);

    public static IReadOnlyList<RayTraceSample?> Trace(Optic optic, RealRayBundle bundle,
        bool gaussian, Func<IReadOnlyList<RayTraceSample?>> fullTrace)
    {
        var cache = _current!;
        var rays = bundle.Rays;
        if (rays.Count < 8 || !ReferenceEquals(cache?._optic, optic)) return fullTrace();
        var key = (rays[0], rays[^1], rays.Count, gaussian);
        var z = optic.SurfaceGroup.Items[^1].CoordinateSystem.Origin.Z;
        if (!cache._batches.TryGetValue(key, out var entry))
        {
            var result = fullTrace();
            // A large OPD can activate a finer grid only after moving off focus.
            // Keep the actual reference plane for each distinct launch bundle.
            if (cache._retained + rays.Count <= 200_000
                && result.All(hit => hit is { Vignetted: false, SegmentLength: > 0, GradientPath: null }
                    && hit.Direction.Z > 1e-8 && hit.IncidentDirection is not { Z: <= 1e-8 }))
            {
                cache._retained += rays.Count;
                cache._batches.Add(key, new(z, rays.ToArray(), result));
            }
            return result;
        }
        if (!entry.Source.SequenceEqual(rays)) return fullTrace();
        var dz = z - entry.ReferenceZ;
        if (dz == 0) return entry.Hits;
        var moved = new RayTraceSample?[rays.Count];
        for (var i = 0; i < moved.Length; ++i)
        {
            var hit = entry.Hits[i]!;
            var direction = hit.IncidentDirection ?? hit.Direction;
            var distance = dz / direction.Z;
            if (hit.SegmentLength + distance <= 0) return fullTrace();
            var optical = distance * (hit.RefractiveIndexBefore ?? hit.SegmentOpticalPathLength / hit.SegmentLength);
            moved[i] = hit with
            {
                Position = hit.Position + direction * distance,
                SegmentLength = hit.SegmentLength + distance,
                SegmentOpticalPathLength = hit.SegmentOpticalPathLength + optical,
                CumulativePathLength = hit.CumulativePathLength + distance,
                CumulativeOpticalPathLength = hit.CumulativeOpticalPathLength + optical,
                PhaseInclusiveOpticalPathLength = hit.PhaseInclusiveOpticalPathLength + optical
            };
        }
        return moved;
    }
}

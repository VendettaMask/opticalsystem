using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Interactions;

namespace OpticalSystemDesign.Core.Rays;

public sealed record RealRay(
    Vector3D Origin,
    Vector3D Direction,
    double WavelengthNanometers,
    double Intensity = 1,
    double OpticalPathDifference = 0,
    Matrix3x3? PolarizationMatrix = null,
    bool IsNormalized = true)
{
    public RealRay Normalize()
    {
        var length = Direction.Length;
        return length <= 1e-12
            ? this with { Direction = new Vector3D(0, 0, 1), IsNormalized = true }
            : this with { Direction = Direction / length, IsNormalized = true };
    }

    public bool IsAlive => Intensity > 0;

    public bool CanTrace => Direction.Length > 1e-12
        && double.IsFinite(Origin.X)
        && double.IsFinite(Origin.Y)
        && double.IsFinite(Origin.Z)
        && double.IsFinite(Direction.X)
        && double.IsFinite(Direction.Y)
        && double.IsFinite(Direction.Z);
}

public sealed record ParaxialRay(
    double Height,
    double Angle,
    double Z,
    double WavelengthNanometers,
    double Intensity = 1);

public sealed record PolarizedRay(
    RealRay Ray,
    Matrix3x3 JonesMatrix);

public readonly record struct CompoundRayInteraction(int FaceIndex, Vector3D Position,
    Vector3D Direction, RayInteractionKind? InteractionKind);

public sealed record RayTraceSample(
    int SurfaceNumber,
    string SurfaceLabel,
    Vector3D Position,
    Vector3D Direction,
    double Intensity,
    bool Vignetted,
    double SegmentLength = 0,
    double SegmentOpticalPathLength = 0,
    double CumulativePathLength = 0,
    double CumulativeOpticalPathLength = 0,
    double OpticalPathDifference = 0,
    RayInteractionKind? InteractionKind = null,
    Vector3D? IncidentDirection = null,
    double? PhaseInclusiveOpticalPathLength = null,
    // Indices of the two interface media at this hit, even for reflection/TIR.
    // Both are absent on a miss; After is absent when stopping before interaction.
    // After is not the reflected path's medium.
    double? RefractiveIndexBefore = null,
    double? RefractiveIndexAfter = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Propagation.GradientIndexPathPoint>? GradientPath { get; init; }
    public IReadOnlyList<CompoundRayInteraction>? CompoundInteractions { get; init; }
}

public sealed class RealRayBundle
{
    private RealRayBundle(List<RealRay> normalizedRays) => Rays = normalizedRays;

    internal static RealRayBundle CopyNormalized(IReadOnlyList<RealRay> rays) => new(rays.ToList());

    public RealRayBundle(IEnumerable<RealRay> rays)
    {
        Rays = rays.Select(ray => ray.Normalize()).ToList();
    }

    public IReadOnlyList<RealRay> Rays { get; }

    // Slicing an existing bundle must retain the exact normalized launch rays.
    // Running the public constructor again would normalize their directions twice.
    internal RealRayBundle Slice(int start, int count)
    {
        if (start < 0 || count < 0 || start > Rays.Count - count)
            throw new ArgumentOutOfRangeException(nameof(start));
        return new RealRayBundle(Rays, start, count);
    }

    private RealRayBundle(IReadOnlyList<RealRay> normalizedRays, int start, int count)
    {
        var slice = new RealRay[count];
        for (var i = 0; i < count; i++) slice[i] = normalizedRays[start + i];
        Rays = slice;
    }
}

using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Interactions;

namespace OpticalSystemDesign.Core.Rays;

public readonly record struct RayTraceSampleValue(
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
    double? RefractiveIndexBefore = null,
    double? RefractiveIndexAfter = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Propagation.GradientIndexPathPoint>? GradientPath { get; init; }
    public IReadOnlyList<CompoundRayInteraction>? CompoundInteractions { get; init; }

    public RayTraceSample ToRayTraceSample() => new(
        SurfaceNumber,
        SurfaceLabel,
        Position,
        Direction,
        Intensity,
        Vignetted,
        SegmentLength,
        SegmentOpticalPathLength,
        CumulativePathLength,
        CumulativeOpticalPathLength,
        OpticalPathDifference,
        InteractionKind,
        IncidentDirection,
        PhaseInclusiveOpticalPathLength,
        RefractiveIndexBefore,
        RefractiveIndexAfter)
    { CompoundInteractions = CompoundInteractions, GradientPath = GradientPath };

    public static RayTraceSampleValue FromRayTraceSample(RayTraceSample sample) => new(
        sample.SurfaceNumber,
        sample.SurfaceLabel,
        sample.Position,
        sample.Direction,
        sample.Intensity,
        sample.Vignetted,
        sample.SegmentLength,
        sample.SegmentOpticalPathLength,
        sample.CumulativePathLength,
        sample.CumulativeOpticalPathLength,
        sample.OpticalPathDifference,
        sample.InteractionKind,
        sample.IncidentDirection,
        sample.PhaseInclusiveOpticalPathLength,
        sample.RefractiveIndexBefore,
        sample.RefractiveIndexAfter)
    { CompoundInteractions = sample.CompoundInteractions, GradientPath = sample.GradientPath };
}

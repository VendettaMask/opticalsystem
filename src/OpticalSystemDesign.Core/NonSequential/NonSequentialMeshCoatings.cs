using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>A lossless ideal coating on an explicit positive mesh face identity.</summary>
public sealed record NonSequentialIdealFaceCoating(int FaceNumber, double Transmittance);

public sealed class NonSequentialMeshCoatings
{
    public IReadOnlyList<NonSequentialIdealFaceCoating> Faces { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresPolarizedTracing { get; }

    [JsonConstructor]
    public NonSequentialMeshCoatings(IReadOnlyList<NonSequentialIdealFaceCoating> faces, bool requiresPolarizedTracing = false)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (faces.Count is < 1 or > 1024 || faces.Any(f => f is null || f.FaceNumber <= 0
            || !double.IsFinite(f.Transmittance) || f.Transmittance <= 0 || f.Transmittance >= 1)
            || faces.Select(f => f.FaceNumber).Distinct().Count() != faces.Count)
            throw new InvalidDataException("逐面理想膜需要唯一的正面号及 0 到 1 之间的透射率。");
        Faces = Array.AsReadOnly(faces.OrderBy(f => f.FaceNumber).ToArray());
        RequiresPolarizedTracing = requiresPolarizedTracing;
    }

    internal double? Transmission(int faceNumber) => Faces.FirstOrDefault(f => f.FaceNumber == faceNumber)?.Transmittance;
    internal double? Transmission(int faceNumber, bool polarizedTracing) =>
        RequiresPolarizedTracing && !polarizedTracing ? null : Transmission(faceNumber);

    internal void ValidateLens(StandardLensParameters lens)
    {
        if (lens.Fresnel is not null || lens.Toroid is not null || lens.Behavior != NonSequentialSurfaceBehavior.Refractive)
            throw new NotSupportedException("该逐面理想膜映射目前要求普通旋转透镜基底。");
        if (Faces.Any(f => f.FaceNumber is < 1 or > 5))
            throw new InvalidDataException("透镜理想膜需要前面、后面或实际边缘面号。");
    }

    internal void Validate(NonSequentialSurfaceBehavior behavior, NonSequentialMeshAsset asset)
    {
        if (behavior != NonSequentialSurfaceBehavior.Refractive)
            throw new InvalidDataException("逐面理想膜需要折射网格。");
        // STAROPT attaches canonical mesh data after the JSON metadata is read.
        if (!asset.HasGeometry) return;
        var faces = asset.GetGeometry().Triangles.GroupBy(t => t.FaceNumber)
            .ToDictionary(g => g.Key, g => g.All(t => t.Interaction == MeshFacetInteraction.Inherit));
        if (Faces.Any(f => !faces.GetValueOrDefault(f.FaceNumber)))
            throw new InvalidDataException("逐面理想膜需要实际存在且继承材料交互的面号。");
    }
}

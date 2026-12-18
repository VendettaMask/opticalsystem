using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialLambertianFace(int FaceNumber, double Fraction, int ScatterRayCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ForceReflection = false);

/// <summary>Saved face settings, including when surface scattering is switched off.</summary>
public sealed class NonSequentialLambertianSettings
{
    public IReadOnlyList<NonSequentialLambertianFace> Faces { get; }
    // Old projects stored unconverted source face numbers only while scattering was off.
    // They must not acquire executable semantics merely by reopening a newer version.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PhysicalFaceNumbers { get; }
    [JsonConstructor]
    public NonSequentialLambertianSettings(IReadOnlyList<NonSequentialLambertianFace> faces, bool physicalFaceNumbers = false)
    {
        if (faces is null || faces.Count is < 1 or > 1024 || faces.Any(f => f is null || f.FaceNumber is < 0 or > 1024
            || physicalFaceNumbers && f.FaceNumber == 0
            || f.ForceReflection && (!physicalFaceNumbers || f.FaceNumber != 1 || f.ScatterRayCount < 1)
            || !double.IsFinite(f.Fraction) || f.Fraction is < 0 or > 1 || f.ScatterRayCount < (physicalFaceNumbers ? 0 : 1) || f.ScatterRayCount > 1_000_000)
            || faces.Select(f => f.FaceNumber).Distinct().Count() != faces.Count)
            throw new InvalidDataException("逐面朗伯散射设置无效。");
        Faces = Array.AsReadOnly(faces.OrderBy(f => f.FaceNumber).ToArray());
        PhysicalFaceNumbers = physicalFaceNumbers;
    }
    internal NonSequentialLambertianFace? Face(int number) => PhysicalFaceNumbers
        ? Faces.FirstOrDefault(f => f.FaceNumber == number && f.Fraction > 0 && f.ScatterRayCount > 0) : null;
    // FaceIs is an optical boundary condition even when scattering is switched off.
    internal bool ReflectiveGrating => Faces[0].ForceReflection;
    internal static bool RequiresReflectiveGrating71(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters.LambertianSettings?.ReflectiveGrating == true) == true;
    internal static bool RequiresSurfaceTransport57(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters.LambertianSettings?.PhysicalFaceNumbers == true) == true;

    internal static bool RequiresPolarizedTransport65(NonSequentialDocument? document) => document?.TraceSettings.UsePolarization == true
        && document.TraceSettings.TraceSurfaceScattering && document.Objects.Any(o => o.Parameters.LambertianSettings is { PhysicalFaceNumbers: true } scatter
            && scatter.Faces.Any(f => f.Fraction > 0 && f.ScatterRayCount > 0));

    internal void Validate(NonSequentialObjectDefinition item, NonSequentialTraceSettings settings,
        IReadOnlyDictionary<Guid, NonSequentialMeshAsset> assets, bool hasPsf)
    {
        if (!PhysicalFaceNumbers)
        {
            if (settings.TraceSurfaceScattering && Faces.Any(f => f.Fraction > 0))
                throw new NotSupportedException("该对象的逐面朗伯散射尚未接入当前交互；关闭表面散射时可保留其设置并追迹。");
            return;
        }
        bool ValidFace(int face) => item.Parameters switch
        {
            PlaneRectangleParameters or ConicSurfaceParameters or CylindricalSurfaceParameters or SphereParameters => face == 1,
            CylinderParameters => face is >= 1 and <= 3,
            BoxParameters => face is >= 1 and <= 6,
            StandardLensParameters => face is >= 1 and <= 6,
            MeshObjectParameters mesh => !assets[mesh.MeshAssetId].HasGeometry
                || assets[mesh.MeshAssetId].GetGeometry().Triangles.Any(t => t.FaceNumber == face),
            _ => false
        };
        if (Faces.Any(f => !ValidFace(f.FaceNumber))) throw new InvalidDataException("朗伯散射引用的物理面不存在或尚未支持该对象。");
        if (ReflectiveGrating && (item.Parameters.Grating is null || item.Parameters.IdealCoatings is not null
            || item.Parameters.ImportanceSampling is not null || item.SurfaceBsdf is not null))
            throw new NotSupportedException("指定反射的朗伯面需要独立光栅前表面，不得叠加膜层、目标球或其他散射模型。");
        var active = settings.TraceSurfaceScattering && Faces.Any(f => f.Fraction > 0 && f.ScatterRayCount > 0);
        if (active && (item.SurfaceBsdf is not null || item.Parameters.GaussianScattering is not null
            || item.Parameters.Waveplate is not null || item.Parameters.BulkScatter is { Photoluminescence: null }
            || item.Parameters.Grating is not null && Face(1) is { ForceReflection: false }))
            throw new NotSupportedException("逐面朗伯散射与该对象的其他散射、波片、体传播或同面光栅组合尚未接通。");
        if (active && item.Parameters is MeshObjectParameters m && assets[m.MeshAssetId].HasGeometry
            && assets[m.MeshAssetId].GetGeometry().Triangles.Any(t => t.Interaction != MeshFacetInteraction.Inherit))
            throw new NotSupportedException("逐面朗伯散射需要继承对象交互的网格面。");
        ValidateTransport(settings, hasPsf, item.Enabled);
    }

    internal void ValidateTransport(NonSequentialTraceSettings settings, bool hasPsf, bool enabled,
        NonSequentialSplittingMode? splitting = null)
    {
        if (!enabled || !settings.TraceSurfaceScattering || !Faces.Any(f => f.Fraction > 0 && f.ScatterRayCount > 0)) return;
        if (!PhysicalFaceNumbers || settings.CoherentDetection || hasPsf)
            throw new NotSupportedException("逐面朗伯散射需要已转换的物理面号；当前不支持相干或 PSF 散射相位。");
        if ((splitting ?? (settings.SplitFresnelRays ? NonSequentialSplittingMode.FullFresnel : NonSequentialSplittingMode.None))
            == NonSequentialSplittingMode.FullFresnel && Faces.Any(f => f.Fraction > 0 && f.ScatterRayCount > 300))
            throw new NotSupportedException("分裂模式下每个面最多支持 300 条朗伯散射线。");
    }
}

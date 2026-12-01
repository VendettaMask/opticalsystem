using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialLambertianFace(int FaceNumber, double Fraction, int ScatterRayCount);

/// <summary>Saved face settings, including when surface scattering is switched off.</summary>
public sealed class NonSequentialLambertianSettings
{
    public IReadOnlyList<NonSequentialLambertianFace> Faces { get; }
    [JsonConstructor]
    public NonSequentialLambertianSettings(IReadOnlyList<NonSequentialLambertianFace> faces)
    {
        if (faces is null || faces.Count is < 1 or > 1024 || faces.Any(f => f is null || f.FaceNumber is < 0 or > 1024
            || !double.IsFinite(f.Fraction) || f.Fraction is < 0 or > 1 || f.ScatterRayCount is < 1 or > 1_000_000)
            || faces.Select(f => f.FaceNumber).Distinct().Count() != faces.Count)
            throw new InvalidDataException("逐面朗伯散射设置无效。");
        Faces = Array.AsReadOnly(faces.OrderBy(f => f.FaceNumber).ToArray());
    }
    internal void Validate(NonSequentialTraceSettings settings)
    {
        if (settings.TraceSurfaceScattering && Faces.Any(f => f.Fraction > 0))
            throw new NotSupportedException("该对象的逐面朗伯散射尚未接入当前交互；关闭表面散射时可保留其设置并追迹。");
    }
}

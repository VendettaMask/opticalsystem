using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Optically thick homogeneous reflective substrate, n + i k in the engine convention.</summary>
public sealed record NonSequentialMirrorSubstrate
{
    public double RefractiveIndex { get; }
    public double ExtinctionCoefficient { get; }

    [JsonConstructor]
    public NonSequentialMirrorSubstrate(double refractiveIndex, double extinctionCoefficient)
    {
        if (!double.IsFinite(refractiveIndex) || !double.IsFinite(extinctionCoefficient)
            || refractiveIndex <= 0 || extinctionCoefficient < 0)
            throw new InvalidDataException("镜面基底需要有限、非负且非零的复折射率。");
        RefractiveIndex = refractiveIndex;
        ExtinctionCoefficient = extinctionCoefficient;
    }
}

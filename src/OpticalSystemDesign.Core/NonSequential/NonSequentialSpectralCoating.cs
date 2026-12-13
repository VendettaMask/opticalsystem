using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialSpectralTransmission(double Nanometers, double Transmittance);

/// <summary>Angle-independent, lossless and zero-phase TABLE for identical s/p powers at tabulated wavelengths.</summary>
public sealed class NonSequentialSpectralCoating
{
    public string Name { get; }
    public int FaceNumber { get; }
    public IReadOnlyList<NonSequentialSpectralTransmission> Samples { get; }

    [JsonConstructor]
    public NonSequentialSpectralCoating(string name, int faceNumber, IReadOnlyList<NonSequentialSpectralTransmission> samples)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl)
            || faceNumber is not (1 or 2) || samples is null || samples.Count is < 1 or > 2048)
            throw new InvalidDataException("分光膜表的名称、面号或采样数量无效。");
        double last = 0;
        foreach (var point in samples)
        {
            if (point is null || !double.IsFinite(point.Nanometers) || !double.IsFinite(point.Transmittance)
                || point.Transmittance is < 0 or > 1 || point.Nanometers - last <= 2 * NonSequentialWavelengthIndex.ToleranceNanometers)
                throw new InvalidDataException("分光膜表要求递增波长和 0 到 1 之间的透射率。");
            last = point.Nanometers;
        }
        Name = name;
        FaceNumber = faceNumber;
        Samples = Array.AsReadOnly(samples.ToArray());
    }

    internal void Validate(BoxParameters block, IReadOnlyList<NonSequentialWavelength> wavelengths)
    {
        if (block.Behavior != NonSequentialSurfaceBehavior.Refractive || block.Gradient is not null
            || block.IdealCoatings is not null || block.Waveplate is not null || block.Grating is not null
            || block.AbgScattering is not null || block.GaussianScattering is not null || block.LambertianSettings is not null)
            throw new NotSupportedException("分光膜表只支持均匀折射矩形体的独立端面。");
        foreach (var wave in wavelengths) Transmission(wave.Nanometers);
    }

    internal double Transmission(double wavelength)
    {
        foreach (var sample in Samples)
            if (Math.Abs(wavelength - sample.Nanometers) <= NonSequentialWavelengthIndex.ToleranceNanometers)
                return sample.Transmittance;
        throw new NotSupportedException("分光膜表未覆盖当前波长。");
    }
}

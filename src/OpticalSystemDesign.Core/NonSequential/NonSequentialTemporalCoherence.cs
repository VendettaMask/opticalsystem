namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Uniform phase-only wavelength bandwidth, with lengths in mm and wavelengths in nm.</summary>
internal static class NonSequentialTemporalCoherence
{
    internal static void Validate(double length, double wavelength)
    {
        if (!double.IsFinite(length) || length < 0 || !double.IsFinite(wavelength) || wavelength <= 0
            || length > 0 && (length <= wavelength * .5e-6
                || !double.IsFinite(wavelength * (1 + wavelength * .5e-6 / length))))
            throw new InvalidDataException("相干长度必须是有限非负的 mm 值；非零时须大于半个中心波长，以保持随机相位波长为正。");
    }

    internal static double? PhaseWavelength(double length, double wavelength, Random random)
    {
        Validate(length, wavelength);
        return length == 0 ? null : wavelength * (1 + (random.NextDouble() - .5) * (wavelength * 1e-6 / length));
    }
}

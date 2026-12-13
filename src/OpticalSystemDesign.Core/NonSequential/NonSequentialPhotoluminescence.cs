using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record PhotoluminescencePoint(double Nanometers, double Value);

/// <summary>Standard photoluminescence without Mie scatter. The emission weights are photon counts per wavelength.</summary>
public sealed class NonSequentialPhotoluminescence
{
    public IReadOnlyList<PhotoluminescencePoint> Absorption { get; }
    public IReadOnlyList<PhotoluminescencePoint> Emission { get; }
    public IReadOnlyList<PhotoluminescencePoint> QuantumYield { get; }
    public double ExtinctionCoefficient { get; }
    public double ExtinctionNanometers { get; }
    public double DensityPerCubicCentimeter { get; }
    private readonly double[] _integral;
    private readonly double _normalization;

    [JsonConstructor]
    public NonSequentialPhotoluminescence(IReadOnlyList<PhotoluminescencePoint> absorption,
        IReadOnlyList<PhotoluminescencePoint> emission, IReadOnlyList<PhotoluminescencePoint> quantumYield,
        double extinctionCoefficient, double extinctionNanometers, double densityPerCubicCentimeter)
    {
        Absorption = Check(absorption, 5, false);
        Emission = Check(emission, 5, false);
        QuantumYield = Check(quantumYield, 1, true);
        ExtinctionCoefficient = extinctionCoefficient;
        ExtinctionNanometers = extinctionNanometers;
        DensityPerCubicCentimeter = densityPerCubicCentimeter;
        if (!(extinctionCoefficient > 0 && extinctionNanometers > 0 && densityPerCubicCentimeter > 0)
            || !double.IsFinite(extinctionNanometers) || !(Interpolate(Absorption, extinctionNanometers) > 0))
            throw new InvalidDataException("Invalid photoluminescence extinction point.");
        // Decimal molar extinction [L mol^-1 cm^-1], density [cm^-3], lengths [mm].
        var concentration = densityPerCubicCentimeter * 1000 / 6.02214076e23;
        _normalization = 10 * Interpolate(Absorption, extinctionNanometers) /
            (Math.Log(10) * extinctionCoefficient * concentration);
        _integral = new double[Emission.Count];
        for (int i = 1; i < Emission.Count; i++)
        {
            var left = Emission[i - 1];
            var right = Emission[i];
            _integral[i] = _integral[i - 1] + (right.Nanometers - left.Nanometers) * (left.Value + right.Value) / 2;
        }
        if (!double.IsFinite(_normalization) || _normalization <= 0 || !double.IsFinite(_integral[^1]) || _integral[^1] <= 0)
            throw new InvalidDataException("Invalid photoluminescence spectrum.");
    }

    public NonSequentialPhotoluminescence WithMedium(double extinctionCoefficient, double extinctionNanometers, double density) =>
        new(Absorption, Emission, QuantumYield, extinctionCoefficient, extinctionNanometers, density);

    public double MeanFreePath(double nanometers) => _normalization / Interpolate(Absorption, nanometers);
    public NonSequentialBulkScatter AsBulk() => new(MeanFreePath(ExtinctionNanometers), 180) { Photoluminescence = this };

    private static IReadOnlyList<PhotoluminescencePoint> Check(IReadOnlyList<PhotoluminescencePoint> table, int minimum, bool efficiency)
    {
        if (table == null || table.Count < minimum || table.Count > 100_000)
            throw new InvalidDataException("Invalid photoluminescence spectrum.");
        var copy = table.ToArray();
        for (int i = 0; i < copy.Length; i++)
            if (copy[i] is not { } p || !double.IsFinite(p.Nanometers) || p.Nanometers < 0
                || (p.Nanometers == 0 && !(efficiency && copy.Length == 1))
                || !double.IsFinite(p.Value) || p.Value < 0 || efficiency && p.Value > 1
                || i > 0 && p.Nanometers <= copy[i - 1].Nanometers)
                throw new InvalidDataException("Invalid photoluminescence spectrum.");
        return Array.AsReadOnly(copy);
    }

    private static int Interval(IReadOnlyList<PhotoluminescencePoint> table, double wavelength)
    {
        int lo = 0, hi = table.Count - 1;
        while (hi - lo > 1)
        {
            int mid = (hi + lo) / 2;
            if (table[mid].Nanometers > wavelength) hi = mid;
            else lo = mid;
        }
        return lo;
    }

    private static double Interpolate(IReadOnlyList<PhotoluminescencePoint> table, double wave)
    {
        if (table.Count == 1) return table[0].Value;
        if (wave < table[0].Nanometers || wave > table[^1].Nanometers) return 0;
        var i = Interval(table, wave);
        var a = table[i];
        var b = table[i + 1];
        return a.Value + (b.Value - a.Value) * ((wave - a.Nanometers) / (b.Nanometers - a.Nanometers));
    }

    // Invert the exact integral of the piecewise-linear spectrum above the incoming wavelength.
    public (double Nanometers, double Fraction) Emit(double incoming, Random random)
    {
        var yield = Interpolate(QuantumYield, incoming);
        if (yield <= 0 || incoming >= Emission[^1].Nanometers) return (incoming, 0);
        double lower = 0;
        if (incoming > Emission[0].Nanometers)
        {
            int first = Interval(Emission, incoming);
            var start = Emission[first];
            lower = _integral[first] + (incoming - start.Nanometers) * (start.Value + Interpolate(Emission, incoming)) / 2;
        }
        if (!(lower < _integral[^1])) return (incoming, 0);
        double target = _integral[^1] - random.NextDouble() * (_integral[^1] - lower);
        int lo = 0, hi = Emission.Count - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (_integral[mid] >= target) hi = mid;
            else lo = mid;
        }
        var a = Emission[lo];
        var b = Emission[hi];
        var slope = (b.Value - a.Value) / (b.Nanometers - a.Nanometers);
        var area = target - _integral[lo];
        var value = Math.Sqrt(Math.Max(0, a.Value * a.Value + 2 * slope * area));
        var output = Math.Clamp(a.Nanometers + 2 * area / (a.Value + value), Math.BitIncrement(incoming), b.Nanometers);
        return (output, yield * incoming / output);
    }
}

public sealed record NonSequentialSpectralRecording(int Bins, double MinimumNanometers, double MaximumNanometers)
{
    internal void Validate(DetectorRectangleParameters detector)
    {
        if (!detector.RecordColor || detector.Polar != null || Bins is < 1 or > 10000 || !double.IsFinite(MinimumNanometers)
            || !double.IsFinite(MaximumNanometers) || MinimumNanometers <= 0 || MaximumNanometers <= MinimumNanometers)
            throw new InvalidDataException("Invalid detector spectral recording range.");
    }

    internal int Bin(double wavelength) => wavelength < MinimumNanometers || wavelength > MaximumNanometers || !double.IsFinite(wavelength)
        ? -1 : Math.Min(Bins - 1, (int)((wavelength - MinimumNanometers) / (MaximumNanometers - MinimumNanometers) * Bins));
}

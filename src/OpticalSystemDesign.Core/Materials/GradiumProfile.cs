using System.Text.Json;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.Materials;

public sealed class GradiumProfile : ISpatialRefractiveIndex
{
    // Fit the wavelength-specific axial profile over the entire blank. The SVD
    // and all samples are computed from the material catalog, independent of the lens.
    private const int ProfileSamples = 60;
    private const int ProfileTerms = 12;
    private static readonly Lazy<JacobiSvd.Factorization> AxialBasis =
        new(BuildAxialBasis, LazyThreadSafetyMode.PublicationOnly);
    private readonly SpectralValueCache<double[]> _profiles = new();

    private static JacobiSvd.Factorization BuildAxialBasis()
    {
        var matrix = new double[ProfileSamples, ProfileTerms];
        for (int i = 0; i < ProfileSamples; i++)
        {
            double z = (double)i / (ProfileSamples - 1);
            matrix[i, 0] = 1;
            for (int j = 1; j < ProfileTerms; j++) matrix[i, j] = matrix[i, j - 1] * z;
        }
        return JacobiSvd.Factor(matrix, 1e-8);
    }

    private double[] CoefficientsAt(double wavelengthNanometers)
    {
        if (_profiles.TryGet(wavelengthNanometers, out var cached)) return cached;
        var indices = new double[ProfileSamples];
        for (int i = 0; i < indices.Length; i++)
        {
            double z = (double)i / (indices.Length - 1);
            double reference = Coefficients[^1];
            for (int j = Coefficients.Count - 2; j >= 0; j--) reference = reference * z + Coefficients[j];
            indices[i] = Dispersion.Evaluate(reference, wavelengthNanometers).Index;
        }
        var fitted = JacobiSvd.Solve(AxialBasis.Value, indices);
        _profiles.Store(wavelengthNanometers, fitted);
        return fitted;
    }

    internal GradiumProfile(double thickness, double offset, double cap, IReadOnlyList<double> coefficients, Gradient5Dispersion dispersion)
    {
        if (!(thickness > 0 && double.IsFinite(thickness) && double.IsFinite(offset) && cap is 0 or 1 or 2 or 3)
            || coefficients.Count != 12 || coefficients.Any(c => !double.IsFinite(c)))
            throw new InvalidDataException("GRADIUM 坯料厚度、偏移、端盖或系数无效。");
        Thickness = thickness; Offset = offset; Cap = (int)cap;
        Coefficients = Array.AsReadOnly(coefficients.ToArray());
        Dispersion = dispersion;
    }
    public double Thickness { get; }
    public double Offset { get; }
    public int Cap { get; }
    public IReadOnlyList<double> Coefficients { get; }
    public Gradient5Dispersion Dispersion { get; }

    public double RefractiveIndex(Vector3D localPosition, double wavelengthNanometers) => Evaluate(localPosition, wavelengthNanometers).Index;

    public SpatialIndexSample Evaluate(Vector3D localPosition, double wavelengthNanometers)
    {
        SpatialIndexValidation.Input(localPosition, wavelengthNanometers);
        double z = (localPosition.Z + Offset) / Thickness;
        if (z < 0 && (Cap & 2) == 0 || z > 1 && (Cap & 1) == 0)
            throw new SpatialIndexDomainException("光线超出 GRADIUM 坯料的轴向范围。");
        bool homogeneous = z < 0 || z > 1;
        z = Math.Clamp(z, 0, 1);
        var terms = CoefficientsAt(wavelengthNanometers);
        var n = terms[^1]; double derivative = 0;
        for (int i = terms.Length - 2; i >= 0; i--)
        {
            derivative = derivative * z + n;
            n = n * z + terms[i];
        }
        return SpatialIndexValidation.Sample(n, new(0, 0, homogeneous ? 0 : derivative / Thickness));
    }

    private sealed record Stock(string Family, double Thickness, double[] Coefficients);
    private sealed record Family(double Reference, double Minimum, double Maximum, double[][] K, double[][] L);
    private sealed record Catalog(Dictionary<string, Stock> Profiles, Dictionary<string, Family> Families);
    private static readonly Lazy<Catalog> Library = new(() =>
    {
        using var stream = typeof(GradiumProfile).Assembly.GetManifestResourceStream("OpticalSystemDesign.Core.Materials.Data.gradium-catalog.json")
            ?? throw new InvalidDataException("缺少 GRADIUM 坯料库。");
        return JsonSerializer.Deserialize<Catalog>(stream) ?? throw new InvalidDataException("GRADIUM 坯料库为空。");
    });
    // The embedded table retains the source PROFILE.GRD ordering used by NSOG.
    internal static string? StockAt(int number) => number > 0 && number <= Library.Value.Profiles.Count
        ? Library.Value.Profiles.Keys.ElementAt(number - 1) : null;
    internal static bool HasStock(string name) => Library.Value.Profiles.ContainsKey(name.ToUpperInvariant());
    internal static GradiumProfile FromStock(string name, double offset, double cap)
    {
        var stock = Library.Value.Profiles[name.ToUpperInvariant()];
        var family = Library.Value.Families[stock.Family];
        return new(stock.Thickness, offset, cap, stock.Coefficients, new(family.Reference, family.Minimum, family.Maximum, family.K, family.L));
    }
}

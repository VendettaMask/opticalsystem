using OpticalSystemDesign.Core.Propagation;

namespace OpticalSystemDesign.Core.Materials;

public sealed class CatalogGlassMaterial : IMaterial
{
    private SpectralValueCache _indexCache = new();
    private CatalogGlassMaterial? _referenceGlass;
    private IndexEnvironment _environment;
    private readonly ThermalIndexData? _catalogThermalData;
    internal ThermalIndexData? SupplementalThermalData { get; init; }
    internal double? SupplementalExpansion { get; init; }
    public double? ExpansionPpmPerK => ZemaxData?.ThermalExpansionLow ?? SupplementalExpansion;
    private ThermalIndexData? ThermalData => _catalogThermalData ?? SupplementalThermalData;
    public bool HasThermalIndexData => ThermalData is { } td &&
        (td.D0 != 0 || td.D1 != 0 || td.D2 != 0 || td.E0 != 0 || td.E1 != 0);
    private readonly SpectralValueCache _extinctionCache = new();
    public const string PchipTableFormula = "tabulated nk pchip-clamped/1";
    public const string PchipSellmeierFormula = "formula 2 pchip-k-clamped/1";
    // An analytic n fit keeps its declared validity range even when its k table holds endpoints.
    public bool HoldsTabulatedEndpoints => Formula == PchipTableFormula;
    private readonly PchipInterpolation? _pchipN, _pchipK;
    private readonly double[] _transmissionWavelengths = [], _absorptionPerMillimeter = [];
    private readonly OpticalGlassTransmission[] _transmissionSamples = [];
    internal bool HasInterpolatedTransmission => _transmissionSamples.Length > 1;
    public CatalogGlassMaterial(
        string name,
        string manufacturer,
        string formula,
        double minimumWavelengthNanometers,
        double maximumWavelengthNanometers,
        IReadOnlyList<double>? coefficients = null,
        IReadOnlyList<double>? refractiveIndexWavelengthsNanometers = null,
        IReadOnlyList<double>? refractiveIndices = null,
        IReadOnlyList<double>? extinctionWavelengthsNanometers = null,
        IReadOnlyList<double>? extinctionCoefficients = null,
        IPropagationModel? propagationModel = null,
        OpticalGlassDefinition? zemaxData = null)
    {
        Name = name;
        Manufacturer = manufacturer;
        Formula = formula;
        MinimumWavelengthNanometers = minimumWavelengthNanometers;
        MaximumWavelengthNanometers = maximumWavelengthNanometers;
        Coefficients = Array.AsReadOnly(coefficients?.ToArray() ?? Array.Empty<double>());
        RefractiveIndexWavelengthsNanometers =
            Array.AsReadOnly(refractiveIndexWavelengthsNanometers?.ToArray() ?? Array.Empty<double>());
        RefractiveIndices = Array.AsReadOnly(refractiveIndices?.ToArray() ?? Array.Empty<double>());
        ExtinctionWavelengthsNanometers =
            Array.AsReadOnly(extinctionWavelengthsNanometers?.ToArray() ?? Array.Empty<double>());
        ExtinctionCoefficients = Array.AsReadOnly(extinctionCoefficients?.ToArray() ?? Array.Empty<double>());
        PropagationModel = propagationModel?.Clone() ?? new HomogeneousPropagationModel();
        ZemaxData = zemaxData;
        _catalogThermalData = ThermalIndexData.Read(zemaxData);

        if (RefractiveIndexWavelengthsNanometers.Count != RefractiveIndices.Count)
        {
            throw new ArgumentException("Catalog refractive-index wavelength and value arrays must have equal length.");
        }

        if (ExtinctionWavelengthsNanometers.Count != ExtinctionCoefficients.Count)
        {
            throw new ArgumentException("Catalog extinction wavelength and value arrays must have equal length.");
        }
        if (formula == PchipTableFormula)
            _pchipN = new PchipInterpolation(RefractiveIndexWavelengthsNanometers, RefractiveIndices);
        if (formula is PchipTableFormula or PchipSellmeierFormula && ExtinctionCoefficients.Count > 0)
            _pchipK = new PchipInterpolation(ExtinctionWavelengthsNanometers, ExtinctionCoefficients);
        if (formula.StartsWith("zemax formula ", StringComparison.Ordinal) && zemaxData is not null)
        {
            var samples = zemaxData.InternalTransmissions.TakeWhile(s => s.WavelengthMicrometers != 0)
                .Where(s => double.IsFinite(s.WavelengthMicrometers) && s.WavelengthMicrometers > 0
                    && double.IsFinite(s.ThicknessMillimeters) && s.ThicknessMillimeters > 0)
                .OrderBy(s => s.WavelengthMicrometers).ToArray();
            _transmissionSamples = samples;
            _transmissionWavelengths = samples.Select(s => s.WavelengthMicrometers * 1000).ToArray();
            _absorptionPerMillimeter = samples.Select(s => -Math.Log(Math.Clamp(s.Transmission, 1e-300, 1)) / s.ThicknessMillimeters).ToArray();
        }
    }

    public string Name { get; }

    public string Manufacturer { get; }

    public string CatalogName => Name.Contains(':', StringComparison.Ordinal)
        ? Name[(Name.IndexOf(':') + 1)..]
        : Name;

    public string Formula { get; }

    public double MinimumWavelengthNanometers { get; }

    public double MaximumWavelengthNanometers { get; }

    public IReadOnlyList<double> Coefficients { get; }

    public IReadOnlyList<double> RefractiveIndexWavelengthsNanometers { get; }

    public IReadOnlyList<double> RefractiveIndices { get; }

    public IReadOnlyList<double> ExtinctionWavelengthsNanometers { get; }

    public IReadOnlyList<double> ExtinctionCoefficients { get; }

    public OpticalGlassDefinition? ZemaxData { get; }

    public IPropagationModel PropagationModel { get; }

    public double RefractiveIndex(double wavelengthNanometers)
    {
        if (_indexCache.TryGet(wavelengthNanometers, out var cached)) return cached;
        var value = _referenceGlass is null
            ? EvaluateRefractiveIndex(wavelengthNanometers)
            : EnvironmentalIndex(wavelengthNanometers);
        _indexCache.Store(wavelengthNanometers, value);
        return value;
    }

    internal CatalogGlassMaterial InEnvironment(IndexEnvironment environment)
    {
        var raw = _referenceGlass ?? this;
        if (!environment.Enabled || environment.Atmospheres == 1
            && environment.Celsius == (ThermalData?.ReferenceCelsius ?? 20)) return raw;
        if (_environment == environment) return this;
        // Never modify a registered glass or share its index cache between environments.
        var bound = (CatalogGlassMaterial)raw.MemberwiseClone();
        bound._referenceGlass = raw;
        bound._environment = environment;
        bound._indexCache = new();
        return bound;
    }

    private double EnvironmentalIndex(double nanometers)
    {
        var lambda = nanometers / 1000;
        var td = ThermalData;
        var referenceAir = IndexEnvironment.AirIndex(lambda, td?.ReferenceCelsius ?? 20, 1);
        var systemAir = IndexEnvironment.AirIndex(lambda, _environment.Celsius, _environment.Atmospheres);
        var referenceNm = nanometers * (systemAir / referenceAir);
        var n = _referenceGlass!.RefractiveIndex(referenceNm);
        var delta = td?.AbsoluteChange(n, referenceNm / 1000, _environment.Celsius) ?? 0;
        var relative = (n * referenceAir + delta) / systemAir;
        if (!double.IsFinite(relative) || relative <= 0)
            throw new InvalidOperationException($"Invalid environmental refractive index for {Name} at {nanometers:G8} nm.");
        return relative;
    }

    private double EvaluateRefractiveIndex(double wavelengthNanometers)
    {
        var wavelengthMicrometers = wavelengthNanometers / 1000.0;
        return Formula switch
        {
            "formula 1" => Sellmeier(wavelengthMicrometers, squareResonance: true),
            "formula 2" => Sellmeier(wavelengthMicrometers, squareResonance: false),
            PchipSellmeierFormula => Sellmeier(wavelengthMicrometers, squareResonance: false),
            PchipTableFormula => _pchipN!.Evaluate(wavelengthNanometers),
            "formula 3" => Polynomial(wavelengthMicrometers, squareRoot: true),
            "formula 5" => Polynomial(wavelengthMicrometers, squareRoot: false),
            "tabulated n" or "tabulated nk" => MaterialInterpolation.Linear(
                wavelengthNanometers,
                RefractiveIndexWavelengthsNanometers,
                RefractiveIndices),
            _ when Formula.StartsWith("zemax formula ", StringComparison.Ordinal) =>
                ZemaxRefractiveIndex(wavelengthMicrometers),
            _ => throw new NotSupportedException($"Glass dispersion formula '{Formula}' is not supported.")
        };
    }

    public double ExtinctionCoefficient(double wavelengthNanometers)
    {
        if (_extinctionCache.TryGet(wavelengthNanometers, out var cached)) return cached;
        var value = _transmissionWavelengths.Length > 0
            ? AbsorptionPerMillimeter(wavelengthNanometers)
                * (wavelengthNanometers * 1e-6) / (4 * Math.PI)
            : _pchipK is not null ? _pchipK.Evaluate(wavelengthNanometers) : MaterialInterpolation.Linear(
            wavelengthNanometers,
            ExtinctionWavelengthsNanometers,
            ExtinctionCoefficients);
        _extinctionCache.Store(wavelengthNanometers, value);
        return value;
    }

    private double AbsorptionPerMillimeter(double wavelength)
    {
        // Equal-thickness AGF IT samples describe the same observable. Interpolate
        // that transmission first, then convert once to a Beer coefficient. Mixed
        // thicknesses still require a common per-mm basis. Keep measured nodes exact.
        var upper = Array.BinarySearch(_transmissionWavelengths, wavelength);
        if (upper >= 0) return _absorptionPerMillimeter[upper];
        upper = ~upper;
        if (upper == 0) return _absorptionPerMillimeter[0];
        if (upper == _transmissionSamples.Length) return _absorptionPerMillimeter[^1];
        var lower = upper - 1;
        var a = _transmissionSamples[lower];
        var b = _transmissionSamples[upper];
        var left = wavelength - _transmissionWavelengths[lower];
        var right = _transmissionWavelengths[upper] - wavelength;
        var width = _transmissionWavelengths[upper] - _transmissionWavelengths[lower];
        double Interpolate(double first, double last) => left <= right
            ? first + (left / width) * (last - first)
            : last + (right / width) * (first - last);
        if (a.ThicknessMillimeters == b.ThicknessMillimeters
            && a.Transmission is > 0 and <= 1 && b.Transmission is > 0 and <= 1)
        {
            var transmission = Interpolate(a.Transmission, b.Transmission);
            if (transmission <= .5) return -Math.Log(transmission) / a.ThicknessMillimeters;
            var loss = Interpolate(1 - a.Transmission, 1 - b.Transmission);
            var opticalDepth = transmission == 1 ? loss : -Math.Log(transmission) * (loss / (1 - transmission));
            return opticalDepth / a.ThicknessMillimeters;
        }
        return Interpolate(_absorptionPerMillimeter[lower], _absorptionPerMillimeter[upper]);
    }

    public IMaterial Clone() => this;

    private double Sellmeier(double wavelengthMicrometers, bool squareResonance)
    {
        var wavelengthSquared = wavelengthMicrometers * wavelengthMicrometers;
        var indexSquared = 1.0 + Coefficients[0];
        for (var index = 1; index < Coefficients.Count; index += 2)
        {
            var resonance = squareResonance
                ? Coefficients[index + 1] * Coefficients[index + 1]
                : Coefficients[index + 1];
            indexSquared += Coefficients[index] * wavelengthSquared / (wavelengthSquared - resonance);
        }

        return Math.Sqrt(indexSquared);
    }

    private double Polynomial(double wavelengthMicrometers, bool squareRoot)
    {
        var value = Coefficients[0];
        for (var index = 1; index < Coefficients.Count; index += 2)
        {
            value += Coefficients[index] * Math.Pow(wavelengthMicrometers, Coefficients[index + 1]);
        }

        return squareRoot ? Math.Sqrt(value) : value;
    }

    private double ZemaxRefractiveIndex(double wavelengthMicrometers)
    {
        if (!int.TryParse(Formula.AsSpan("zemax formula ".Length), out var formulaNumber))
        {
            throw new InvalidDataException($"Invalid Zemax dispersion formula identifier '{Formula}'.");
        }

        var wavelengthSquared = wavelengthMicrometers * wavelengthMicrometers;
        return formulaNumber switch
        {
            1 => Math.Sqrt(
                Coefficient(0) +
                Coefficient(1) * wavelengthSquared +
                Coefficient(2) / wavelengthSquared +
                Coefficient(3) / Math.Pow(wavelengthMicrometers, 4) +
                Coefficient(4) / Math.Pow(wavelengthMicrometers, 6) +
                Coefficient(5) / Math.Pow(wavelengthMicrometers, 8)),
            // Sum the resonance contributions before adding the unit term.
            // Retaining that grouping also preserves the catalog's last bits.
            2 => Math.Sqrt(1 + (SellmeierTerm(0, 1, wavelengthSquared) +
                SellmeierTerm(2, 3, wavelengthSquared) +
                SellmeierTerm(4, 5, wavelengthSquared))),
            3 => Herzberger(wavelengthMicrometers, wavelengthSquared),
            4 => Math.Sqrt(1 + Coefficient(0) +
                Coefficient(1) * wavelengthSquared /
                    (wavelengthSquared - Coefficient(2) * Coefficient(2)) +
                Coefficient(3) /
                    (wavelengthSquared - Coefficient(4) * Coefficient(4))),
            5 => Coefficient(0) + Coefficient(1) / wavelengthMicrometers +
                Coefficient(2) / Math.Pow(wavelengthMicrometers, 3.5),
            6 => Math.Sqrt(1 + SellmeierTerm(0, 1, wavelengthSquared) +
                SellmeierTerm(2, 3, wavelengthSquared) +
                SellmeierTerm(4, 5, wavelengthSquared) +
                SellmeierTerm(6, 7, wavelengthSquared)),
            7 => Math.Sqrt(Coefficient(0) + Coefficient(1) /
                (wavelengthSquared - Coefficient(2)) - Coefficient(3) * wavelengthSquared),
            8 => Math.Sqrt(Coefficient(0) + Coefficient(1) * wavelengthSquared /
                (wavelengthSquared - Coefficient(2)) - Coefficient(3) * wavelengthSquared),
            9 => Math.Sqrt(Coefficient(0) +
                Coefficient(1) * wavelengthSquared / (wavelengthSquared - Coefficient(2)) +
                Coefficient(3) * wavelengthSquared / (wavelengthSquared - Coefficient(4))),
            10 => Math.Sqrt(Extended(wavelengthMicrometers, wavelengthSquared, extendedKind: 1)),
            11 => Math.Sqrt(1 + SellmeierTerm(0, 1, wavelengthSquared) +
                SellmeierTerm(2, 3, wavelengthSquared) +
                SellmeierTerm(4, 5, wavelengthSquared) +
                SellmeierTerm(6, 7, wavelengthSquared) +
                SellmeierTerm(8, 9, wavelengthSquared)),
            12 => Math.Sqrt(Extended(wavelengthMicrometers, wavelengthSquared, extendedKind: 2)),
            13 => Math.Sqrt(Extended(wavelengthMicrometers, wavelengthSquared, extendedKind: 3)),
            _ => throw new NotSupportedException($"Zemax dispersion formula {formulaNumber} is not supported.")
        };
    }

    private double Herzberger(double wavelengthMicrometers, double wavelengthSquared)
    {
        var reciprocal = 1.0 / (wavelengthSquared - 0.028);
        return Coefficient(0) + Coefficient(1) * reciprocal +
            Coefficient(2) * reciprocal * reciprocal +
            Coefficient(3) * wavelengthSquared +
            Coefficient(4) * Math.Pow(wavelengthMicrometers, 4) +
            Coefficient(5) * Math.Pow(wavelengthMicrometers, 6);
    }

    private double SellmeierTerm(int numeratorIndex, int denominatorIndex, double wavelengthSquared) =>
        Coefficient(numeratorIndex) * wavelengthSquared /
        (wavelengthSquared - Coefficient(denominatorIndex));

    private double Extended(double wavelengthMicrometers, double wavelengthSquared, int extendedKind)
    {
        return extendedKind switch
        {
            1 => Coefficient(0) + Coefficient(1) * wavelengthSquared +
                Coefficient(2) / wavelengthSquared +
                Coefficient(3) / Math.Pow(wavelengthMicrometers, 4) +
                Coefficient(4) / Math.Pow(wavelengthMicrometers, 6) +
                Coefficient(5) / Math.Pow(wavelengthMicrometers, 8) +
                Coefficient(6) / Math.Pow(wavelengthMicrometers, 10) +
                Coefficient(7) / Math.Pow(wavelengthMicrometers, 12),
            2 => Coefficient(0) + Coefficient(1) * wavelengthSquared +
                Coefficient(2) / wavelengthSquared +
                Coefficient(3) / Math.Pow(wavelengthMicrometers, 4) +
                Coefficient(4) / Math.Pow(wavelengthMicrometers, 6) +
                Coefficient(5) / Math.Pow(wavelengthMicrometers, 8) +
                Coefficient(6) * Math.Pow(wavelengthMicrometers, 4) +
                Coefficient(7) * Math.Pow(wavelengthMicrometers, 6),
            3 => Coefficient(0) + Coefficient(1) * wavelengthSquared +
                Coefficient(2) * Math.Pow(wavelengthMicrometers, 4) +
                Coefficient(3) / wavelengthSquared +
                Coefficient(4) / Math.Pow(wavelengthMicrometers, 4) +
                Coefficient(5) / Math.Pow(wavelengthMicrometers, 6) +
                Coefficient(6) / Math.Pow(wavelengthMicrometers, 8) +
                Coefficient(7) / Math.Pow(wavelengthMicrometers, 10) +
                Coefficient(8) / Math.Pow(wavelengthMicrometers, 12),
            _ => throw new ArgumentOutOfRangeException(nameof(extendedKind))
        };
    }

    private double Coefficient(int index)
    {
        return index < Coefficients.Count
            ? Coefficients[index]
            : throw new InvalidDataException(
                $"Glass '{Manufacturer}:{CatalogName}' does not provide coefficient {index} for {Formula}.");
    }
}

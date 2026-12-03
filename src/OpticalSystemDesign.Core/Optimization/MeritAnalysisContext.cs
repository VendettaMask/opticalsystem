using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Core.Optimization;

/// <summary>Portable saved analysis inputs consumed by merit evaluation copies.</summary>
public sealed record MeritAnalysisContext(ExtendedSourceEnergySettings? ExtendedSourceEnergy = null,
    FoucaultMeritSettings? Foucault = null, IReadOnlyList<SavedTolerancePlan>? TolerancePlans = null,
    GeometricImageMeritSettings? GeometricImage = null, PhysicalOpticsSettings? PhysicalOptics = null,
    IReadOnlyList<SavedMeritMacro>? ZplMacros = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RequiresExtendedZplLanguage => ZplMacros is { } macros && (macros.Count > 100 || macros.Any(RequiresExtendedLanguage));
    private static bool RequiresExtendedLanguage(SavedMeritMacro? macro)
    {
        if (macro is null) return true;
        try { return ZplMeritProgram.Compile(macro.Source).LanguageVersion > 1; }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        { return true; } // Invalid old data fails the version gate; current data still receives full source validation.
    }
    public bool Supports(string code) => (code is "XENC" or "XENF") && ExtendedSourceEnergy is not null
        || code == "FOUC" && Foucault?.Reference is not null || code == "TOLR" && TolerancePlans?.Count > 0
        || code == "IMAE" && GeometricImage is not null
        || (code is "POPD" or "POPI" or "FICP") && PhysicalOptics is not null
        || code == "ZPLM" && ZplMacros?.Count > 0;
    public void Validate()
    {
        ExtendedSourceEnergy?.Validate(); Foucault?.Validate(); GeometricImage?.Validate(); PhysicalOptics?.Validate();
        if (ZplMacros is { } macros)
        {
            if (macros.Count > 100 || macros.Any(macro => macro is null)
                || macros.Select(macro => macro.Number).Distinct().Count() != macros.Count
                || macros.Sum(macro => (long)(macro.Source?.Length ?? 0)) > 1_000_000)
                throw new ArgumentException("Invalid saved ZPL macro table.");
            foreach (var macro in macros) macro.Validate();
        }
        if (TolerancePlans is { } plans)
        {
            if (plans.Count > 100 || plans.Any(plan => plan is null)
                || plans.Select(plan => plan.FileNumber).Distinct().Count() != plans.Count)
                throw new ArgumentException("Invalid saved tolerance file table.");
            foreach (var plan in plans) plan.Validate();
        }
    }
    public MeritAnalysisContext Freeze() => this with
    {
        TolerancePlans = TolerancePlans is null ? null : Array.AsReadOnly(TolerancePlans.ToArray()),
        ZplMacros = ZplMacros is null ? null : Array.AsReadOnly(ZplMacros.ToArray())
    };
}

public sealed record GeometricImageMeritSettings(ExtendedSourceImage SourceImage, double FieldSize = 0,
    int RaysInThousands = 50, int FieldNumber = 1, int WavelengthNumber = 0, int SurfaceNumber = 0,
    GeometricImageTraceSettings? TraceSettings = null)
{
    public void Validate()
    {
        TraceSettings?.Validate();
        if (SourceImage is null || !SourceImage.Values.Any(value => value > 0) || !double.IsFinite(FieldSize) || FieldSize < 0
            || RaysInThousands is < 1 or > 5000 || FieldNumber < 1 || WavelengthNumber < 0 || SurfaceNumber < 0)
            throw new ArgumentException("Invalid saved geometric-image settings.");
    }
    public bool EquivalentTo(GeometricImageMeritSettings? other) => other is not null
        && FieldSize == other.FieldSize && RaysInThousands == other.RaysInThousands && FieldNumber == other.FieldNumber
        && WavelengthNumber == other.WavelengthNumber && SurfaceNumber == other.SurfaceNumber
        && TraceSettings == other.TraceSettings
        && SourceImage.Width == other.SourceImage.Width && SourceImage.Height == other.SourceImage.Height
        && SourceImage.Values.SequenceEqual(other.SourceImage.Values);
}

public sealed record SavedTolerancePlan(int FileNumber, int ConfigurationIndex, string RequestJson)
{
    public void Validate()
    {
        if (FileNumber is < 1 or > 999 || ConfigurationIndex < 0 || RequestJson is null || RequestJson.Length > 1_000_000)
            throw new ArgumentException("Invalid saved tolerance plan.");
        try { using var json = System.Text.Json.JsonDocument.Parse(RequestJson); if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) throw new ArgumentException("Tolerance plan must be an object."); }
        catch (System.Text.Json.JsonException exception) { throw new ArgumentException("Invalid saved tolerance JSON.", exception); }
    }
}

public sealed record MeritToleranceResult(double RssEstimatedChange, double Nominal, double Estimated);

public interface IMeritEvaluationServices
{
    MeritToleranceResult EvaluateTolerance(MeritConfigurationContext configurations, Optic current, int fileNumber, int configuration);
    IReadOnlyDictionary<int, double> EvaluateUserOperand(Optic current, int program, IReadOnlyList<double> arguments, int timeoutMilliseconds) =>
        throw new NotSupportedException("Native UDOC requires the application's external-program API host.");
}

public sealed record FoucaultMeritSettings(int Sampling = 32, int WavelengthNumber = 0, int FieldNumber = 1,
    FoucaultKnifeEdge Knife = FoucaultKnifeEdge.HorizontalAbove, double Position = 0, bool UsePolarization = false,
    FoucaultPropagationMode Propagation = FoucaultPropagationMode.FocalFourierReimage,
    double KnifeDistance = 0, double ObservationDistance = 0, double ObservationHalfWidth = 0,
    FoucaultReference? Reference = null)
{
    public void Validate()
    {
        if (Sampling is < 8 or > 512 || WavelengthNumber < 0 || FieldNumber < 1 || !Enum.IsDefined(Knife)
            || !Enum.IsDefined(Propagation) || !double.IsFinite(Position) || !double.IsFinite(KnifeDistance)
            || !double.IsFinite(ObservationDistance) || !double.IsFinite(ObservationHalfWidth)
            || KnifeDistance < 0 || ObservationDistance < 0 || ObservationHalfWidth < 0
            || Reference is { } reference && reference.Size != Sampling)
            throw new ArgumentException("Invalid saved Foucault settings or reference grid.");
    }
    public bool EquivalentTo(FoucaultMeritSettings? other) => other is not null
        && (this with { Reference = null }) == (other with { Reference = null })
        && (Reference is null ? other.Reference is null : other.Reference is { } reference
            && Reference.Size == reference.Size && Reference.Values.SequenceEqual(reference.Values));
}

public sealed record ExtendedSourceEnergySettings(double FieldSize = 0, int SourceSampling = 5,
    int RayCount = 5000, int FieldNumber = 1, string Reference = "centroid",
    double MaximumDistanceMicrometers = 0, ExtendedSourceImage? SourceImage = null, string SourceName = "uniform square")
{
    public bool EquivalentTo(ExtendedSourceEnergySettings? other) => other is not null
        && (this with { SourceImage = null }) == (other with { SourceImage = null })
        && (SourceImage is null ? other.SourceImage is null : other.SourceImage is { } image
            && SourceImage.Width == image.Width && SourceImage.Height == image.Height
            && SourceImage.Values.SequenceEqual(image.Values));

    public void Validate()
    {
        if (!double.IsFinite(FieldSize) || FieldSize < 0 || SourceSampling is < 1 or > 21
            || RayCount is < 100 or > 2_000_000 || FieldNumber < 1
            || Reference is not ("chief" or "centroid" or "vertex")
            || !double.IsFinite(MaximumDistanceMicrometers) || MaximumDistanceMicrometers < 0
            || SourceName is null || SourceName.Length > 1024)
            throw new ArgumentException("Invalid saved extended-source energy settings.");
        if (SourceImage is { } image && !image.Values.Any(value => value > 0))
            throw new ArgumentException("The saved source image must contain emitting pixels.");
    }
}

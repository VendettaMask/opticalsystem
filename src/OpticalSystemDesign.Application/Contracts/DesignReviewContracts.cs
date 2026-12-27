namespace OpticalSystemDesign.Application.Contracts;

public sealed record DesignGlassTargetDto(int Surface, string Material)
{
    public override string ToString() => $"S{Surface}   {Material}";
}

/// <summary>A null glass surface requests a comparison of possible asphere locations.</summary>
public sealed record DesignRequestDto(int? GlassSurface = null, int Candidates = 10, int Iterations = 12,
    double RefocusLimitMm = .5, double MaxDepartureMicrons = 80, double MaxFocalChangePercent = 2,
    bool StandardGlassOnly = true, double? MaximumRelativeCost = null, double? MinimumTransmissionPercent = null,
    bool RequireThermalData = false, bool AdjustCurvatures = true, string? SupplierList = null);

public sealed record DesignGlassDto(string Name, double IndexD, double Abbe, double? TransmissionPercent,
    int? Status, int? MeltFrequency, double? Cost, double? Alpha, double? DnDt, int? Stock, double? Quote);

public sealed record DesignOptionDto(int Surface, string Label, DesignGlassDto? Glass, double? BeforeOptimization,
    double Rms, double GainPercent, double FocusShift, double FocalChangePercent, double? Departure,
    double? Slope, double? Sensitivity, double? A4, double? A6, double? FrontRadius, double? BackRadius, double Score);

public sealed record DesignReviewDto(double OriginalRms, double ReferenceRms, int Configurations,
    int Eligible, int TrialCount, DesignGlassDto? OriginalGlass, IReadOnlyList<DesignOptionDto> Candidates,
    IReadOnlyList<string> Exclusions);

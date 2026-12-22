using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.LensDfm;

public enum DfmStatus { Pass, Warning, HighRisk, Critical, Invalid, Unknown, NotApplicable, Unsupported }
public enum DfmMode { Full, Fast }
public enum DfmCategory { Geometry, Allowance, Thickness, Curvature, Edge, Centering, Asphere, Tool, Material, Tolerance, Inspection, Coating }
public enum CapabilityClass { Commercial, Precision, HighPrecision, Custom }
public enum ToleranceKind
{
    FrontRadius, BackRadius, CenterThickness, EdgeThickness, Diameter, Allowance, Sag, Centration, Wedge,
    EdgeDifference, SurfacePV, SurfaceRms, MidSpatial, Roughness, Scratch, Dig, SubsurfaceDamage,
    Homogeneity, StressBirefringence, CoatedPV
}

public enum MaterialFamily { Unknown, Crown, Flint, HighIndex, Fluorophosphate, FusedSilica, CaF2, MgF2, Sapphire, OtherCrystal }
public sealed record MaterialManufacturingProperties(string Source, MaterialFamily Family = MaterialFamily.Unknown)
{
    public double? YoungModulusMPa { get; init; }
    public double? PoissonRatio { get; init; }
    public double? ExpansionPpmPerK { get; init; }
    public double? ThermalConductivity { get; init; }
    public double? KnoopHardness { get; init; }
    public double? FractureToughness { get; init; }
    public string? Grindability { get; init; }
    public string? Polishability { get; init; }
    public string? ChemicalResistance { get; init; }
    public string? WaterResistance { get; init; }
    public bool? Cleavage { get; init; }
    public bool? Anisotropic { get; init; }
    public bool? ScratchSensitive { get; init; }
    public bool? SubsurfaceDamageSensitive { get; init; }
    public bool? ThermalStressSensitive { get; init; }
    public bool? Soft { get; init; }

    internal bool Valid => !string.IsNullOrWhiteSpace(Source) && YoungModulusMPa is not <= 0
        && PoissonRatio is not (<= -1 or >= 0.5) && ThermalConductivity is not <= 0
        && KnoopHardness is not <= 0 && FractureToughness is not <= 0
        && new[] { YoungModulusMPa, PoissonRatio, ExpansionPpmPerK, ThermalConductivity, KnoopHardness, FractureToughness }
            .All(x => double.IsFinite(x ?? 0));
}

// Width is the radial inset from the OD. The cut runs from the true sag at that
// inset to the cylinder, at AngleRad relative to the radial direction.
public sealed record Bevel(double Width, double AngleRad);
public sealed record FaceOptions
{
    public double? ClearDiameter { get; init; }
    public double? ContactDiameter { get; init; }
    public double? TestDiameter { get; init; }
    public double? CoatingDiameter { get; init; }
    public double? CoatingGripWidth { get; init; }
    public double? FilmThickness { get; init; }
    public double? FilmStressMPa { get; init; }
    public string? CoatingRequirement { get; init; }
    public double? FitDiameter { get; init; }
    public double? FlatFromRadius { get; init; }
    public Bevel? Bevel { get; init; }
}

public sealed record LensManufacturabilityInput(OpticalSurface Front, OpticalSurface Back)
{
    public int LensNumber { get; init; } = 1;
    public string? ObjectId { get; init; }
    public double? Diameter { get; init; }
    public double? Allowance { get; init; }
    public FaceOptions First { get; init; } = new();
    public FaceOptions Second { get; init; } = new();
    public string? CrystalOrientation { get; init; }
    public MaterialManufacturingProperties? Properties { get; init; }
    public Dictionary<ToleranceKind, double> Requirements { get; init; } = [];
}

public sealed record TestObjective(string Id, double? NA, double? Diameter, double? WorkingDistance, double? Travel);
public sealed record ManufacturingCapabilityProfile
{
    public CapabilityClass Class { get; init; } = CapabilityClass.Custom;
    public string? Source { get; init; }
    public double? MinimumDiameter { get; init; }
    public double? MaximumDiameter { get; init; }
    public double? MinimumToolRadius { get; init; }
    public double ToolSafety { get; init; }
    public double? MaximumSlope { get; init; }
    public double? MaximumSag { get; init; }
    public double? RadialTravel { get; init; }
    public double? MaximumTestNA { get; init; }
    public double? MaximumConvexTestRadius { get; init; }
    public TestObjective[] Objectives { get; init; } = [];
    public Dictionary<ToleranceKind, double> Tolerances { get; init; } = [];
    public Dictionary<ToleranceKind, double> Uncertainties { get; init; } = [];
}

public sealed record DfmCheck(string RuleId, DfmCategory Category, DfmStatus Status, double? Value = null,
    string Unit = "", int? SurfaceNumber = null, double? Lower = null, double? Upper = null,
    double? Margin = null, double? Radius = null, bool Estimated = false, string? Source = null,
    string? Band = null, double NormalizedViolation = 0, double Penalty = 0, bool HardLimit = false,
    string? Suggestion = null)
{
    public string MessageKey => $"LensDfm.{RuleId}.{Status}";
    public string AdviceKey => Suggestion ?? $"LensDfm.{RuleId}.Advice";
}

public sealed record ThicknessPoint(double Radius, double Thickness);
public sealed record LensGeometryMetrics(double Diameter, double ProcessDiameter, double CenterThickness,
    double EdgeThickness, double? ProcessEdgeThickness, double FrontClearThickness, double BackClearThickness,
    ThicknessPoint Minimum, ThicknessPoint Maximum, double? MaximumGradient, double? ProcessMinimum,
    double[] Intersections, ThicknessPoint[] Distribution)
{
    public double Range => Maximum.Thickness - Minimum.Thickness;
    public double Variation => Range / CenterThickness;
    public double CenterAspect => Diameter / CenterThickness;
    public double? EdgeAspect => EdgeThickness > 0 ? Diameter / EdgeThickness : null;
    public double? MinimumAspect => Minimum.Thickness > 0 ? Diameter / Minimum.Thickness : null;
    public double? ThicknessRatio => Minimum.Thickness > 0 ? Maximum.Thickness / Minimum.Thickness : null;
}

public sealed record RadialSample(double Radius, double Sag, double AngleRad, double? Slope,
    double? MeridionalCurvature, double? SagittalCurvature)
{
    public double? MeridionalRadius => MeridionalCurvature is double k ? DfmEvaluation.Finite(1 / k) : null;
    public double? SagittalRadius => SagittalCurvature is double k ? DfmEvaluation.Finite(1 / k) : null;
}
public sealed record DeparturePoint(double Radius, double Departure, double? Slope, double? Second);
public sealed record SphereFit(double Diameter, bool AreaWeighted, bool FreeVertex, double? Radius,
    double VertexOffset, double MaximumAbsolute, double MaximumLocation, double PV, double Rms,
    double? MaximumSlope, double? MaximumSlopeLocation, double? RmsSlope, double? EdgeSlope, DeparturePoint[] Profile);
public sealed record SurfaceManufacturabilityMetrics(int Number, string Kind, double ClearDiameter,
    double Diameter, double ProcessDiameter, double? SignedRadius, double Conic, double ClearSag,
    double EdgeSag, double? ProcessSag, double MaxAngleRad, double MaxAngleLocation, double? MaxSlope,
    double ClearAngleRad, double EdgeAngleRad, double ArcLength, double Area, double? MinConcaveRadius,
    double? MinConvexRadius, double? MaxCurvature, double? CriticalRadius, double? MaxCurvatureRate,
    double[] Inflections, double[] TurningPoints, SphereFit? Fit, RadialSample[] Profile)
{
    public double MaxAngleDegrees => MaxAngleRad * 180 / Math.PI;
    public double? AbsoluteRadius => SignedRadius is { } r ? Math.Abs(r) : null;
    public double? RadiusDiameterRatio => AbsoluteRadius / Diameter;
    public double? RadiusClearRatio => AbsoluteRadius / ClearDiameter;
    public double? RadiusProcessRatio => AbsoluteRadius / ProcessDiameter;
    public double NormalizedSag => Math.Abs(EdgeSag) / Diameter;
    public double ClearRatio => ClearDiameter / Diameter;
    public double Margin => (Diameter - ClearDiameter) / 2;
    public double MaterialAngleRad => Math.PI - EdgeAngleRad;
    public double? VertexCurvature => Profile.FirstOrDefault()?.MeridionalCurvature;
    public double[] InflectionFractions => Inflections.Select(r => r * 2 / ProcessDiameter).ToArray();
}

public sealed record DfmAssessment(string? Grade, bool Preliminary, bool HardFailure, int Missing,
    int Unsupported, string? WorstRule, double Penalty, Dictionary<DfmCategory, DfmStatus> Categories)
{
    public int Evaluated { get; init; }
    public double? Coverage => Evaluated + Missing + Unsupported == 0 ? null
        : (double)Evaluated / (Evaluated + Missing + Unsupported);
}
public sealed record LensManufacturabilityResult(string ObjectId, int LensNumber, int FrontNumber, int BackNumber,
    string Material, string Profile, string Version, DfmMode Mode, LensGeometryMetrics? Geometry,
    SurfaceManufacturabilityMetrics[] Surfaces, DfmCheck[] Checks, DfmAssessment Assessment,
    MaterialManufacturingProperties? Properties);
public sealed record SurfaceDfmResult(SurfaceManufacturabilityMetrics? Geometry, DfmCheck[] Checks, DfmAssessment Assessment);

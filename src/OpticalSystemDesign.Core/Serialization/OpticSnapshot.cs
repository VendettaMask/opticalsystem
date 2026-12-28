using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Serialization;

public sealed record OpticSnapshot(
    int SchemaVersion,
    string Name,
    ApertureSnapshot? Aperture,
    string? BackendName,
    List<FieldPointSnapshot> Fields,
    List<WavelengthSnapshot> Wavelengths,
    List<SurfaceSnapshot> Surfaces,
    ComponentSnapshot? Apodization = null,
    string FieldDefinition = "Angle",
    bool ObjectSpaceTelecentric = false,
    bool FieldGroupTelecentric = false,
    List<RadiusPickupSnapshot>? RadiusPickups = null,
    SolveSettingsSnapshot? SolveSettings = null,
    List<MeritOperandSnapshot>? MeritOperands = null,
    EnvironmentSnapshot? Environment = null,
    List<string>? GlassCatalogs = null,
    bool RayAimingEnabled = false,
    bool ImageSpaceAfocal = false,
    List<SurfaceValuePickupSnapshot>? ThicknessPickups = null,
    List<SurfaceValuePickupSnapshot>? SemiDiameterPickups = null,
    int GlobalReferenceSurfaceNumber = 1,
    PolarizationSnapshot? Polarization = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    OpticalSystemDesign.Core.Domain.ReferenceOpdMode? ReferenceOpd = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool HasImportedSurfaceTiltDecenter = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool UseExitPupilFNumber = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? ImportVariableWarnings = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    OpticalSystemDesign.Core.Domain.LensLengthUnit LensLengthUnit = default,
    string? SystemNotes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    MeritAnalysisContext? MeritAnalysisContext = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<ImportedToleranceRow>? ImportedTolerances = null);

/// <summary>Original tolerance table in imported surface numbering and internal units.
/// Unmapped records retain the input text for review and are never executed.</summary>
public sealed record ImportedToleranceRow(string Code, int First, int Second, double Minimum, double Maximum,
    int Third, string? UnmappedSource = null, string Comment = "",
    Tolerancing.UserDefinedDistribution? DistributionTable = null);

public sealed record PolarizationSnapshot(bool Unpolarized, double Jx, double Jy,
    double XPhaseDegrees, double YPhaseDegrees, string ReferenceAxis);

public sealed record EnvironmentSnapshot(
    bool MatchRefractiveIndexData = true,
    double TemperatureCelsius = 20.0,
    double PressureAtmospheres = 1.0);

public sealed record MeritOperandSnapshot(
    bool Enabled,
    string Type,
    int Surface,
    int Field,
    int Wavelength,
    double Hx,
    double Hy,
    double Px,
    double Py,
    double Target,
    double Weight,
    string Comment,
    int PupilRings = 3,
    int PupilArms = 6,
    double PupilObscuration = 0,
    string PupilSampling = "hexapolar",
    double SpatialFrequency = 30,
    bool IgnoreLateralColor = false,
    bool PolychromaticReference = false,
    bool CompatibilityOnly = false,
    List<int>? ZemaxIntegerParameters = null,
    List<double>? ZemaxDataParameters = null)
{
    public static MeritOperandSnapshot FromDefinition(MeritOperandDefinition operand) => new(
        operand.Enabled, operand.Type, operand.Surface, operand.Field, operand.Wavelength,
        operand.Hx, operand.Hy, operand.Px, operand.Py, operand.Target, operand.Weight, operand.Comment,
        operand.PupilRings, operand.PupilArms, operand.PupilObscuration, operand.PupilSampling, operand.SpatialFrequency,
        operand.IgnoreLateralColor, operand.PolychromaticReference, operand.CompatibilityOnly,
        operand.ZemaxIntegerParameters?.ToList() ?? [], operand.ZemaxDataParameters?.ToList() ?? []);

    public MeritOperandDefinition ToDefinition() => new()
    {
        Enabled = Enabled,
        Type = MeritFunctionCatalog.CanonicalType(Type),
        Surface = Surface,
        Field = Field,
        Wavelength = Wavelength,
        Hx = Hx,
        Hy = Hy,
        Px = Px,
        Py = Py,
        Target = Target,
        Weight = Weight,
        Comment = Comment,
        PupilRings = PupilRings,
        PupilArms = PupilArms,
        PupilObscuration = PupilObscuration,
        PupilSampling = PupilSampling,
        SpatialFrequency = SpatialFrequency,
        IgnoreLateralColor = IgnoreLateralColor,
        PolychromaticReference = PolychromaticReference,
        CompatibilityOnly = CompatibilityOnly,
        ZemaxIntegerParameters = ZemaxIntegerParameters?.ToArray() ?? [],
        ZemaxDataParameters = ZemaxDataParameters?.ToArray() ?? []
    };
}

public sealed record ApertureSnapshot(
    string Kind,
    double Value,
    bool ObjectSpaceTelecentric = false);

public sealed record FieldPointSnapshot(
    string Label,
    double XAngleDegrees,
    double YAngleDegrees,
    double Weight,
    double VignetteFactorX = 0,
    double VignetteFactorY = 0,
    double VignetteDecenterX = 0,
    double VignetteDecenterY = 0,
    double VignetteAngleDegrees = 0);

public sealed record WavelengthSnapshot(
    string Label,
    double Nanometers,
    double Weight,
    bool IsPrimary);

public sealed record RadiusPickupSnapshot(
    int SourceSurface,
    int TargetSurface,
    double Scale,
    double Offset);

public sealed record SurfaceValuePickupSnapshot(
    int SourceSurface,
    int TargetSurface,
    double Scale,
    double Offset = 0);

public sealed record SolveSettingsSnapshot(
    double DesiredBackFocus,
    bool KeepImageAtBackFocus);

public sealed record SurfaceSnapshot(
    int Number,
    string Label,
    double Radius,
    double Thickness,
    string Material,
    string Coating,
    double SemiDiameter,
    double Conic,
    bool IsStop,
    bool IsReflective = false,
    SurfaceComponentSnapshot? Components = null,
    bool RadiusVariable = false,
    bool ThicknessVariable = false,
    bool SemiDiameterFixed = false,
    CoordinateSystemSnapshot? CoordinateSystem = null,
    double? MechanicalSemiDiameter = null,
    int MechanicalSemiDiameterSolveCode = 0,
    bool SemiDiameterDefinesPhysicalAperture = false,
    double? ThermalExpansionPpmPerC = null,
    double ChipZone = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool SemiDiameterMaximum = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? SurfaceColor = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Domain.SurfaceDrawingOptions? Drawing = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? ShapeVariables = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? BlockedVariableProperties = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Coordinates.SequentialSurfacePlacement? Placement = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ReferencedCoating = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Domain.SurfaceParaxialSolves? ParaxialSolves = null);

public sealed record CoordinateSystemSnapshot(
    double OriginX,
    double OriginY,
    double OriginZ,
    double RotationXDegrees,
    double RotationYDegrees,
    double RotationZDegrees);

public sealed record SurfaceComponentSnapshot(
    string GeometryKind,
    string MaterialBefore,
    string MaterialAfter,
    string CoatingKind,
    string InteractionKind,
    string? PhysicalApertureKind,
    string? ScatteringKind,
    ComponentSnapshot? Geometry = null,
    ComponentSnapshot? MaterialBeforeComponent = null,
    ComponentSnapshot? MaterialAfterComponent = null,
    ComponentSnapshot? Coating = null,
    ComponentSnapshot? Interaction = null,
    ComponentSnapshot? PhysicalAperture = null,
    ComponentSnapshot? Scattering = null);

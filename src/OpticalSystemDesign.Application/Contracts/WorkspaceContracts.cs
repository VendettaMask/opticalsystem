using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Tolerancing;
using LensLengthUnit = OpticalSystemDesign.Application.Contracts.LensLengthUnitDto;

namespace OpticalSystemDesign.Application.Contracts;

public sealed record DocumentRecoveryState(string Name, string? OriginalPath,
    long Revision, long DocumentGeneration, bool IsDirty);

public enum NonSequentialObjectKind
{
    SourceRay,
    SourcePoint,
    SourceRectangle,
    SourceGaussian,
    PlaneRectangle,
    Sphere,
    Cylinder,
    Box,
    StandardLens,
    Mesh,
    DetectorRectangle,
    SourceEllipse,
    SourceTwoAngle,
    SourceRadial,
    SourceVolumeRectangle,
    SourceVolumeEllipse,
    SourceVolumeCylinder,
    OpticalAssembly,
    Null,
    ConicSurface,
    ConeShell,
    TorusSurface,
    SourceDiode,
    SourceFilament,
    MemsMirror,
    LensArray,
    BooleanSolid,
    CylindricalSurface,
    RectangularLensletArray,
    SweptObject,
    FreeformZ = 30,
    DetectorVolume = 31,
    SourceFile = 32
}

public static class NonSequentialObjectKindExtensions
{
    public static bool IsSource(this NonSequentialObjectKind kind) => kind is
        NonSequentialObjectKind.SourceRay or NonSequentialObjectKind.SourcePoint or NonSequentialObjectKind.SourceFile
        or NonSequentialObjectKind.SourceRectangle or NonSequentialObjectKind.SourceGaussian
        or NonSequentialObjectKind.SourceDiode or NonSequentialObjectKind.SourceFilament or NonSequentialObjectKind.SourceEllipse
        or NonSequentialObjectKind.SourceTwoAngle or NonSequentialObjectKind.SourceRadial
        or NonSequentialObjectKind.SourceVolumeRectangle or NonSequentialObjectKind.SourceVolumeEllipse
        or NonSequentialObjectKind.SourceVolumeCylinder;
}

public enum NonSequentialSourceApertureShape
{
    Rectangle,
    Ellipse
}

public enum NonSequentialSurfaceSourceAngularDistribution
{
    LegacyUniformCone,
    VirtualPoint,
    Cosine,
    Gaussian
}

public enum NonSequentialVolumeSourceAngularDistribution
{
    LegacyForwardCone,
    UniformSphere
}

public enum NonSequentialSurfaceBehavior
{
    Refractive,
    Reflective,
    Absorbing
}

public sealed record NonSequentialVector3(double X, double Y, double Z);

public sealed record NonSequentialTraceSettings(
    int LayoutRaysPerSource,
    int AnalysisRaysPerSource,
    int MaximumTotalSourceRays,
    int MaximumSegmentsPerRay,
    int MaximumActiveBranches,
    double MinimumRelativeIntensity,
    int RandomSeed,
    bool SplitFresnelRays,
    bool UsePolarization = false,
    bool CoherentDetection = false,
    int? MaximumIntersectionsPerRay = null)
{
    public bool UseUnpolarizedFresnel { get; init; } = true;
    public bool ApplyBulkAbsorption { get; init; } = true;
    public bool TraceSurfaceScattering { get; init; } = true;
}

public abstract record NonSequentialObjectParameters
{
    public Core.NonSequential.NonSequentialMirrorSubstrate? MirrorSubstrate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Core.NonSequential.NonSequentialWaveplate? Waveplate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Core.NonSequential.NonSequentialGaussianScattering? GaussianScattering { get; init; }
    public Core.NonSequential.NonSequentialAbgScattering? AbgScattering { get; init; }
    public Core.NonSequential.NonSequentialImportanceSampling? ImportanceSampling { get; init; }
    public bool ExportAsTriangles { get; init; }
    public Core.NonSequential.NonSequentialRuledGrating? Grating { get; init; }
    public Core.NonSequential.NonSequentialMeshCoatings? IdealCoatings { get; init; }
    public Core.NonSequential.NonSequentialLambertianSettings? LambertianSettings { get; init; }
    public Core.NonSequential.NonSequentialBulkScatter? BulkScatter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Core.NonSequential.NonSequentialSlideTransmission? Slide { get; init; }
}
public sealed record NullObjectParameters : NonSequentialObjectParameters;

public sealed record OpticalAssemblyParameters(Core.NonSequential.OpticalAssemblyParameters Assembly) : NonSequentialObjectParameters;

public abstract record SourceParameters(
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount) : NonSequentialObjectParameters
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Core.NonSequential.NonSequentialSourcePhysics? Physics { get; init; }
}

public sealed record SourceRayParameters(
    double PowerWatts,
    int WavelengthNumber,
    NonSequentialVector3 Origin,
    NonSequentialVector3 Direction,
    int LayoutRayCount = 1,
    int AnalysisRayCount = 1) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourcePointParameters(
    double PowerWatts,
    int WavelengthNumber,
    double ConeHalfAngleDegrees,
    int LayoutRayCount,
    int AnalysisRayCount) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    public Core.NonSequential.PhotometricSourceDistribution? Photometry { get; init; }
}

public sealed record SourceRectangleParameters(
    double WidthMillimeters,
    double HeightMillimeters,
    double AngularHalfAngleDegrees,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount,
    NonSequentialSurfaceSourceAngularDistribution AngularDistribution = NonSequentialSurfaceSourceAngularDistribution.LegacyUniformCone,
    double SourceDistanceMillimeters = 0,
    double CosineExponent = 1,
    double GaussianX = 1,
    double GaussianY = 1,
    double SourceX = 0,
    double SourceY = 0,
    double MinimumXHalfWidthMillimeters = 0,
    double MinimumYHalfWidthMillimeters = 0) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceGaussianParameters(
    double WaistXMillimeters,
    double WaistYMillimeters,
    double DivergenceHalfAngleDegrees,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceEllipseParameters(
    double WidthMillimeters,
    double HeightMillimeters,
    double AngularHalfAngleDegrees,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount,
    NonSequentialSurfaceSourceAngularDistribution AngularDistribution = NonSequentialSurfaceSourceAngularDistribution.LegacyUniformCone,
    double SourceDistanceMillimeters = 0,
    double CosineExponent = 1,
    double GaussianX = 1,
    double GaussianY = 1,
    double SourceX = 0,
    double SourceY = 0,
    double MinimumXHalfWidthMillimeters = 0,
    double MinimumYHalfWidthMillimeters = 0) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    public Core.NonSequential.HexagonalSourceArray? HexagonalArray { get; init; }
}

public sealed record SourceDiodeParameters(Core.NonSequential.DiodeAxis X, Core.NonSequential.DiodeAxis Y,
    double Astigmatism, double PowerWatts, int WavelengthNumber, int LayoutRayCount, int AnalysisRayCount)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceFileParameters(Core.NonSequential.RayFileData Data, bool Randomize, double PowerWatts,
    int WavelengthNumber, int LayoutRayCount, int AnalysisRayCount, double PrePropagation,
    int Columns, int Rows, double PitchX, double PitchY)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceFilamentParameters(double LengthMillimeters, double RadiusMillimeters, double Turns,
    double PowerWatts, int WavelengthNumber, int LayoutRayCount, int AnalysisRayCount)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceTwoAngleParameters(
    double WidthMillimeters,
    double HeightMillimeters,
    NonSequentialSourceApertureShape Shape,
    double AngularHalfAngleXDegrees,
    double AngularHalfAngleYDegrees,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceRadialSample(double AngleDegrees, double RelativeIntensity);

public sealed record SourceRadialParameters(
    IReadOnlyList<SourceRadialSample> Samples,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount,
    double XHalfWidth = 0,
    double YHalfWidth = 0,
    bool CubicAngularProfile = false) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceVolumeRectangleParameters(
    double WidthMillimeters,
    double HeightMillimeters,
    double DepthMillimeters,
    double AngularHalfAngleDegrees,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount,
    NonSequentialVolumeSourceAngularDistribution AngularDistribution = NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceVolumeEllipseParameters(
    double SemiAxisXMillimeters,
    double SemiAxisYMillimeters,
    double SemiAxisZMillimeters,
    double AngularHalfAngleDegrees,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount,
    NonSequentialVolumeSourceAngularDistribution AngularDistribution = NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceVolumeCylinderParameters(
    double RadiusXMillimeters,
    double RadiusYMillimeters,
    double LengthMillimeters,
    double AngularHalfAngleDegrees,
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount,
    NonSequentialVolumeSourceAngularDistribution AngularDistribution = NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone,
    bool SurfaceOnly = false, bool FrontOrigin = false)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record TorusSurfaceParameters(Core.NonSequential.TorusSurfaceParameters Surface) : NonSequentialObjectParameters;
public sealed record FreeformZParameters(Core.NonSequential.FreeformZParameters Profile) : NonSequentialObjectParameters;
public sealed record SweptObjectParameters(Core.NonSequential.SweptObjectParameters Sweep) : NonSequentialObjectParameters;
public sealed record ConeShellParameters(Core.NonSequential.ConeShellParameters Shell) : NonSequentialObjectParameters;
public sealed record MemsMirrorParameters(Core.NonSequential.MemsMirrorParameters Mirrors) : NonSequentialObjectParameters;
public sealed record LensArrayParameters(Core.NonSequential.LensArrayParameters Array) : NonSequentialObjectParameters;
public sealed record BooleanSolidParameters(Core.NonSequential.BooleanSolidParameters Solid) : NonSequentialObjectParameters;
public sealed record CylindricalSurfaceParameters(Core.NonSequential.CylindricalSurfaceParameters Surface) : NonSequentialObjectParameters;
public sealed record DetectorVolumeParameters(Core.NonSequential.DetectorVolumeParameters Volume) : NonSequentialObjectParameters;
public sealed record RectangularLensletArrayParameters(Core.NonSequential.RectangularLensletArrayParameters Array) : NonSequentialObjectParameters;
public sealed record ConicSurfaceParameters(Core.NonSequential.ConicSurfaceParameters Surface) : NonSequentialObjectParameters;

public sealed record PlaneRectangleParameters(
    double WidthMillimeters,
    double HeightMillimeters,
    NonSequentialSurfaceBehavior Behavior,
    string MaterialBefore,
    string MaterialAfter) : NonSequentialObjectParameters;

public sealed record SphereParameters(
    double RadiusMillimeters,
    string Material,
    NonSequentialSurfaceBehavior Behavior) : NonSequentialObjectParameters;

public sealed record CylinderParameters(
    double RadiusMillimeters,
    double LengthMillimeters,
    string Material,
    NonSequentialSurfaceBehavior Behavior) : NonSequentialObjectParameters
{
    public Core.NonSequential.CylinderEndPlanes? EndPlanes { get; init; }
}

public sealed record BoxParameters(
    double WidthMillimeters,
    double HeightMillimeters,
    double LengthMillimeters,
    string Material,
    NonSequentialSurfaceBehavior Behavior) : NonSequentialObjectParameters
{
    public Core.NonSequential.NonSequentialRadialGradient? Gradient { get; init; }
    public Core.NonSequential.NonSequentialSpectralCoating? SpectralCoating { get; init; }
}

public sealed record StandardLensParameters(
    double FrontRadiusMillimeters,
    double BackRadiusMillimeters,
    double FrontConic,
    double BackConic,
    double CenterThicknessMillimeters,
    double SemiDiameterMillimeters,
    string Material,
    double? FrontClearRadius = null,
    double? BackClearRadius = null,
    Core.NonSequential.ToroidalLensFootprint? Toroid = null,
    Core.NonSequential.FresnelLensProfile? Fresnel = null) : NonSequentialObjectParameters
{
    public double? BackMechanicalRadius { get; init; }
    public double InnerRadiusMillimeters { get; init; }
    public Guid? MaterialSourceId { get; init; }
    public Core.NonSequential.NonSequentialRadialGradient? Gradient { get; init; }
    public Core.NonSequential.NonSequentialGradium? Gradium { get; init; }
    public bool CylinderBlockFaceNumbers { get; init; }
    public Core.NonSequential.NonSequentialLayeredCoating? LayeredCoating { get; init; }
    public NonSequentialSurfaceBehavior Behavior { get; init; }
}

public sealed record MeshObjectParameters(
    Guid MeshAssetId,
    NonSequentialSurfaceBehavior Behavior,
    string Material,
    bool TwoSided,
    string OriginalFileName,
    string Sha256,
    int VertexCount,
    int TriangleCount,
    bool IsClosed,
    IReadOnlyList<string> Warnings) : NonSequentialObjectParameters
{
    public Core.NonSequential.NonSequentialRadialGradient? Gradient { get; init; }
    public Core.NonSequential.NonSequentialStepDisplay? StepDisplay { get; init; }
    public Core.NonSequential.NonSequentialPrism? Prism { get; init; }
}

public sealed record DetectorRectangleParameters(
    double WidthMillimeters,
    double HeightMillimeters,
    int PixelsX,
    int PixelsY,
    bool FrontOnly,
    bool Absorb,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Core.NonSequential.NonSequentialOpticalInterface? IncidentSurface = null,
    bool NormalizeCoherentPower = false) : NonSequentialObjectParameters
{
    public Core.NonSequential.NonSequentialPolarDetector? Polar { get; init; }
    public bool UsePixelInterpolation { get; init; }
    public int PsfWavelengthNumber { get; init; }
    public Core.NonSequential.NonSequentialDetectorMirroring Mirroring { get; init; }
    public bool RecordColor { get; init; }
    public Core.NonSequential.NonSequentialSpectralRecording? SpectralRecording { get; init; }
    public int PolarizationComponent { get; init; }
    public bool NativeDetectorFaceZero { get; init; }
    public double AngularXMinDegrees { get; init; } = -90;
    public double AngularXMaxDegrees { get; init; } = 90;
    public double AngularYMinDegrees { get; init; } = -90;
    public double AngularYMaxDegrees { get; init; } = 90;
}

public enum OpticalWorkbenchMode
{
    Sequential,
    NonSequential
}

public sealed record WorkbenchModeChangedEventArgs(
    OpticalWorkbenchMode PreviousMode,
    OpticalWorkbenchMode CurrentMode);

public enum NonSequentialBsdfKind { LambertianReflection, Measured }
public sealed record MeasuredBsdfPointDto(int Side, double WavelengthNanometers, double IncidentThetaDegrees,
    double OutgoingThetaDegrees, double OutgoingPhiDegrees, double BrdfPerSteradian, double BtdfPerSteradian,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] double IncidentPhiDegrees = 0);
public sealed record MeasuredBsdfDataDto(string Name, string SourceFileName, string SourceSha256, string DataSha256,
    IReadOnlyList<MeasuredBsdfPointDto> Points,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Coordinates = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SourceFormat = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ImportNotes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ZemaxBsdfDefinitionDto? ZemaxDefinition = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int StoredQuantity = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Core.Scattering.SpeosPeakDefinition? SpeosPeak = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Core.Scattering.ZemaxXyzDefinition? ZemaxXyz = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Core.Scattering.SpeosSpectralDefinition? SpeosSpectral = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int AngularSupport = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Core.Scattering.MeasuredBsdfLogInterpolation? LogInterpolation = null);
public sealed record ZemaxBsdfTisDto(int Side, double SpecularThetaDegrees, double SampleRotationDegrees, double Fraction);
public sealed record ZemaxBsdfDefinitionDto(bool Transmission, double IncidentIndex, double TransmittedIndex, IReadOnlyList<ZemaxBsdfTisDto> Integrals);
public sealed record BsdfMaterialAxisDto(double X = 1, double Y = 0, double Z = 0);
public enum BsdfImportSides { FileDefined, Front, Back, BothDeclaredIdentical }
public sealed record BsdfImportOptions(BsdfImportSides Sides = BsdfImportSides.FileDefined,
    double? ZemaxWavelengthNanometers = null, bool ZemaxRadiometric = false, double IncidentIndex = 1, double TransmittedIndex = 1,
    string? ZemaxXyzCalibrationPath = null, Core.Scattering.SpeosPeakImportOptions? SpeosPeak = null, double? AstmWavelengthNanometers = null,
    double? AstmIncidentThetaDegrees = null, double? AstmLogInterpolationScalePerSteradian = null);
public sealed record NonSequentialSurfaceBsdf(NonSequentialBsdfKind Kind, double Reflectance,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] MeasuredBsdfDataDto? MeasuredData = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] BsdfMaterialAxisDto? MaterialAxis = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int MirrorScatterRays = 0);

public sealed record NonSequentialObjectRowDto(
    Guid Id,
    int ObjectNumber,
    bool Enabled,
    bool Visible,
    NonSequentialObjectKind Kind,
    string Name,
    string Role,
    Guid? ReferenceObjectId,
    Guid? ContainingObjectId,
    double X,
    double Y,
    double Z,
    double TiltXDegrees,
    double TiltYDegrees,
    double TiltZDegrees,
    string Material,
    NonSequentialObjectParameters Parameters,
    string ParameterSummary,
    NonSequentialSurfaceBsdf? SurfaceBsdf = null, double? DisplayOpacity = null, bool IntrinsicXyz = false, bool DrawLocalAxes = false);

public sealed record NonSequentialWavelengthDto(
    int Index,
    string Label,
    double Nanometers,
    double Weight,
    bool IsPrimary);

public sealed record NonSequentialSceneSettingsDto(
    string Name, string AmbientMaterial, IReadOnlyList<NonSequentialWavelengthDto> Wavelengths,
    NonSequentialTraceSettings TraceSettings);

public sealed record NonSequentialDocumentDto(
    string Name,
    string AmbientMaterial,
    IReadOnlyList<NonSequentialWavelengthDto> Wavelengths,
    IReadOnlyList<NonSequentialObjectRowDto> Objects,
    NonSequentialTraceSettings TraceSettings,
    Core.NonSequential.NonSequentialOrganization? Organization = null,
    Core.FileIO.ZemaxNscSource? ZemaxSource = null)
{
    public Core.FileIO.ZemaxNscOriginalDesign? OriginalDesign { get; init; }
    public int TextConfigurationCount { get; init; } = 1;
    public int ActiveTextConfigurationIndex { get; init; }
}

public sealed record NonSequentialObjectUpdateDto(
    Guid Id,
    bool Enabled,
    bool Visible,
    NonSequentialObjectKind Kind,
    string Name,
    Guid? ReferenceObjectId,
    Guid? ContainingObjectId,
    double X,
    double Y,
    double Z,
    double TiltXDegrees,
    double TiltYDegrees,
    double TiltZDegrees,
    NonSequentialObjectParameters Parameters,
    NonSequentialSurfaceBsdf? SurfaceBsdf = null, double? DisplayOpacity = null, bool IntrinsicXyz = false, bool DrawLocalAxes = false);

public sealed record NonSequentialConversionResultDto(
    int ObjectCount,
    IReadOnlyList<string> Warnings);

public enum NonSequentialMeshUnit
{
    Millimeter,
    Centimeter,
    Meter,
    Inch
}

public sealed record NonSequentialMeshImportOptionsDto(
    NonSequentialMeshUnit Unit = NonSequentialMeshUnit.Millimeter,
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Absorbing,
    string Material = "Air",
    bool TwoSided = true,
    int? InsertionIndex = null);

public sealed record NonSequentialMeshImportResultDto(
    Guid ObjectId,
    Guid AssetId,
    string Name,
    int VertexCount,
    int TriangleCount,
    bool IsClosed,
    bool IsManifold,
    double SignedVolumeCubicMillimeters,
    IReadOnlyList<string> Warnings);

public enum NonSequentialTraceOutputMode
{
    LayoutSample,
    InMemory,
    RayDatabase,
    SummaryOnly,
    DetectorOnly
}

public enum NonSequentialTraceCommand
{
    ClearAndTrace,
    TraceOnly,
    ClearOnly,
    Converge
}

public enum NonSequentialSplittingMode
{
    None,
    FullFresnel,
    SimpleStochastic
}

public enum NonSequentialTraceSessionState
{
    Empty,
    Running,
    Completed,
    Warning,
    Failed,
    Canceled
}

public sealed record NonSequentialTraceRunRequestDto(
    NonSequentialTraceOutputMode OutputMode = NonSequentialTraceOutputMode.RayDatabase,
    Guid? SourceObjectId = null,
    bool AnalysisRays = true,
    bool? SplitFresnelRays = null,
    int MaximumRetainedBranches = 2_000,
    string? PathFilterExpression = null,
    string? RayDatabasePath = null,
    NonSequentialTraceCommand Command = NonSequentialTraceCommand.ClearAndTrace,
    NonSequentialSplittingMode? SplittingMode = null,
    int? RandomSeed = null,
    int? MaximumSegmentsPerRay = null,
    int? MaximumActiveBranches = null,
    double? MinimumRelativeIntensity = null,
    int? RayCountOverride = null,
    IReadOnlyList<Guid>? SourceObjectIds = null,
    Core.NonSequential.ConvergenceOptions? Convergence = null);

public sealed record NonSequentialTraceProgressDto(
    long LaunchedRays,
    long TotalSourceRays,
    long CompletedBranches,
    long Segments,
    TimeSpan Elapsed,
    bool IsPaused,
    bool IsCompleted,
    Core.NonSequential.ConvergenceCheck? Check = null);

/// <summary>Whole-trace statistics before path selection. Repeated interactions are counted separately.</summary>
public sealed record NonSequentialBsdfStatistics(long SampleCount, double IncomingPowerWatts, double ReflectedPowerWatts,
    double AbsorbedPowerWatts, double CosineSum, double CosineSquaredSum, double MinimumPdf, double MaximumPdf,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] double TransmittedPowerWatts = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long ReflectionSampleCount = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long TransmissionSampleCount = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long MaterialAxisSampleCount = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] double MaterialDirectionXSum = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] double MaterialDirectionYSum = 0)
{
    public double MeanCosine => SampleCount > 0 ? CosineSum / SampleCount : 0;
    public double CosineSecondMoment => SampleCount > 0 ? CosineSquaredSum / SampleCount : 0;
}

public sealed record NonSequentialTraceRunResultDto(
    int TotalBranchCount,
    int MatchedBranchCount,
    int RetainedBranchCount,
    long SegmentCount,
    double SourcePowerWatts,
    double DetectorPowerWatts,
    double AbsorbedPowerWatts,
    double EscapedPowerWatts,
    double TruncatedPowerWatts,
    string? RayDatabasePath,
    long RayDatabaseBytes,
    Guid? SessionId = null,
    NonSequentialTraceSessionState SessionState = NonSequentialTraceSessionState.Completed,
    TimeSpan? Elapsed = null,
    int TracePassCount = 1,
    bool IsStale = false,
    IReadOnlyList<string>? Warnings = null,
    NonSequentialBsdfStatistics? BsdfStatistics = null)
{
    public double DeclaredPowerGainWatts { get; init; }
    public Core.NonSequential.ConvergenceReport? Convergence { get; init; }
}

public sealed record NonSequentialTraceSessionDto(
    Guid Id,
    NonSequentialTraceSessionState State,
    string SceneHash,
    long SourceRevision,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    int TracePassCount,
    int RandomSeed,
    NonSequentialSplittingMode SplittingMode,
    IReadOnlyList<Guid> SourceObjectIds,
    long BranchCount,
    long SegmentCount,
    double SourcePowerWatts,
    double DetectorPowerWatts,
    double AbsorbedPowerWatts,
    double EscapedPowerWatts,
    double TruncatedPowerWatts,
    double GeometryErrorPowerWatts,
    int GeometryErrorCount,
    TimeSpan Elapsed,
    string RayDatabasePath,
    bool IsTemporaryDatabase,
    bool IsStale,
    string? FilterExpression,
    IReadOnlyList<string> Warnings,
    string? TraceConfigurationFingerprint = null,
    NonSequentialBsdfStatistics? BsdfStatistics = null)
{
    public double DeclaredPowerGainWatts { get; init; }
    /// <summary>False for legacy databases without whole-trace counters and power totals.</summary>
    public Core.NonSequential.ConvergenceReport? Convergence => DatabaseSummary?.Convergence;
    public IReadOnlyList<Core.NonSequential.NscPowerRow>? PowerRows => DatabaseSummary?.PowerRows;
    public bool HasTraceSummary => DatabaseSummary is not null;
    public bool HasRayDatabase => !string.IsNullOrEmpty(RayDatabasePath);
    internal Core.NonSequential.NonSequentialRayDatabaseSummary? DatabaseSummary { get; init; }
    internal string? DatabaseIdentity { get; init; }
}

public enum NonSequentialDetectorSpace
{
    Position,
    Angle
}

public enum NonSequentialDetectorDataType
{
    PixelPower,
    IncoherentIrradiance,
    HitCount,
    RadiantIntensity,
    CoherentPower,
    RawCoherentPower,
    StokesI,
    StokesQ,
    StokesU,
    StokesV,
    LongitudinalPower,
    FieldReal,
    FieldImaginary,
    FieldMagnitude,
    FieldPhase,
    VolumeAbsorption
}

internal sealed record DetectorDatabaseStamp(long CreatedUtc, long ModifiedUtc, long Length, long BranchCount, string? SummaryIdentity);

public sealed record NonSequentialDetectorViewRequestDto(
    Guid DetectorId,
    NonSequentialDetectorSpace Space = NonSequentialDetectorSpace.Position,
    NonSequentialDetectorDataType DataType = NonSequentialDetectorDataType.IncoherentIrradiance,
    int WavelengthNumber = 0,
    string? PathFilterExpression = null,
    string? RayDatabasePath = null,
    string? CoherenceGroup = null,
    int CoherentMode = 0,
    Core.NonSequential.NonSequentialFieldComponent FieldComponent = Core.NonSequential.NonSequentialFieldComponent.X)
{
    public int VolumeSlice { get; init; }
    internal DetectorDatabaseStamp? DatabaseStamp { get; init; }
}

public sealed record NonSequentialDetectorStatisticsDto(
    double TotalPowerWatts,
    long TotalHits,
    double PeakValue,
    double CentroidX,
    double CentroidY,
    double RmsX,
    double RmsY,
    double Uniformity);

public sealed record NonSequentialDetectorViewDto(
    Guid DetectorId,
    string DetectorName,
    int PixelsX,
    int PixelsY,
    double XMinimum,
    double XMaximum,
    double YMinimum,
    double YMaximum,
    string XUnit,
    string YUnit,
    string ValueUnit,
    IReadOnlyList<double> Values,
    IReadOnlyList<double> XProfile,
    IReadOnlyList<double> YProfile,
    NonSequentialDetectorStatisticsDto Statistics,
    bool IsStale,
    string ResultSource)
{
    public NonSequentialDetectorViewRequestDto? RegionRequest { get; init; }
    public IReadOnlyList<double> RegionPower { get; init; } = [];
    public bool PolarGrid { get; init; }
    public double XCoordinate(int x) => PolarGrid ? XMinimum + x * (XMaximum - XMinimum) / (PixelsX - 1)
        : XMinimum + (x + .5) * (XMaximum - XMinimum) / PixelsX;
    public double YCoordinate(int y) => PolarGrid ? YMinimum + y * (YMaximum - YMinimum) / PixelsY
        : YMinimum + (y + .5) * (YMaximum - YMinimum) / PixelsY;
    public NonSequentialDetectorDataType DataType { get; init; }
    public NonSequentialDetectorSpace Space { get; init; }
    public Core.NonSequential.NonSequentialDetectorMirroring Mirroring { get; init; }
    public Core.NonSequential.NonSequentialFieldSelection? FieldSelection { get; init; }
    public IReadOnlyList<bool>? ValidPixels { get; init; }
    public IReadOnlyList<double>? Rgb { get; init; }
}

public sealed record NonSequentialBranchPowerDto(
    Core.NonSequential.NonSequentialBranchPowerComparison Readings,
    IReadOnlyDictionary<Guid, int> ObjectNumbers);

public sealed record NonSequentialRaySegmentDto(
    long BranchId,
    Guid? ObjectId,
    int ObjectNumber,
    string ObjectName,
    int FaceNumber,
    string Interaction,
    double X,
    double Y,
    double Z,
    double L,
    double M,
    double N,
    double PowerWatts,
    double WavelengthNanometers,
    double GeometricPathLength,
    double OpticalPathLength);

public sealed record NonSequentialRayBranchDto(
    long Id,
    long? ParentId,
    int Level,
    Guid? SourceObjectId,
    string TerminationReason,
    double FinalPowerWatts,
    double WavelengthNanometers,
    IReadOnlyList<NonSequentialRaySegmentDto> Segments);

public sealed record NonSequentialRayDatabasePageDto(
    string Path,
    long TotalBranchCount,
    int PageIndex,
    int PageSize,
    bool IsStale,
    IReadOnlyList<NonSequentialRayBranchDto> Branches);

public sealed record NonSequentialRayBranchDetailsDto(
    NonSequentialRayBranchDto Branch,
    NonSequentialRayBranchDto? Parent,
    IReadOnlyList<NonSequentialRayBranchDto> Children,
    long TotalChildren);

public sealed record NonSequentialPathSummaryDto(
    string Path,
    string FilterExpression,
    int RayCount,
    double TotalPowerWatts,
    double PowerFraction,
    double MinimumOpticalPathLength,
    double AverageOpticalPathLength,
    double MaximumOpticalPathLength,
    string TerminationReason);

public sealed record NonSequentialRayDatabaseDto(
    string Path,
    string SceneHash,
    long SourceRevision,
    DateTimeOffset CreatedUtc,
    long BranchCount,
    bool IsStale,
    string? StoredFilterExpression,
    IReadOnlyList<NonSequentialPathSummaryDto> Paths);

public enum WorkspaceChangeCategory
{
    Document,
    Prescription,
    Surface,
    Field,
    Wavelength,
    SystemSettings,
    Configuration,
    Optimization,
    Tolerancing,
    NonSequential
}

public sealed record WorkspaceChangedEventArgs(
    long Revision,
    WorkspaceChangeCategory Category,
    string Message,
    bool FileSwitched = false);

public readonly record struct NonSequentialSceneSummary(
    string Name, int ObjectCount, int WavelengthCount, bool HasImportSource)
{
    public bool HasScene => ObjectCount > 0 || HasImportSource;
}

public sealed record OpticalDocumentSnapshot(
    string Name,
    string? Path,
    long Revision,
    string Status,
    bool CanUndo,
    bool CanRedo,
    double EffectiveFocalLength,
    double FNumber,
    double ApertureValue,
    double TotalTrack,
    int SurfaceCount,
    int FieldCount,
    int WavelengthCount,
    double EntrancePupilDiameter = 0,
    bool IsDirty = false, LensLengthUnit LensLengthUnit = LensLengthUnit.Millimeter,
    bool ApertureIsLength = true)
{
    public NonSequentialSceneSummary NonSequential { get; init; }
}

public sealed record MaterialCatalogDto(
    string Manufacturer,
    int GlassCount);

public sealed record MaterialCatalogImportResultDto(
    string CatalogName,
    int GlassCount,
    string SavedPath);

public sealed record GlassMaterialDto(
    string Name,
    string Manufacturer,
    string Formula,
    double RefractiveIndexD,
    double AbbeNumber,
    double MinimumWavelengthMicrometers,
    double MaximumWavelengthMicrometers,
    IReadOnlyList<double> DispersionCoefficients,
    int RefractiveIndexSampleCount,
    int ExtinctionSampleCount,
    int? ZemaxFormulaNumber,
    string Status,
    string Comment,
    bool ExcludeSubstitution,
    int MeltFrequency,
    double? ThermalExpansionLow,
    double? ThermalExpansionHigh,
    double? Density,
    double? RelativePartialDispersionDeviation,
    IReadOnlyList<double> ThermalCoefficients,
    IReadOnlyList<double> MechanicalData,
    IReadOnlyList<double> OtherData,
    int InternalTransmissionCount,
    int StressDataCount,
    double? CatalogReferenceIndexD = null,
    double? CatalogReferenceAbbeNumber = null,
    GlassConstantsCalculationStatus? CalculatedConstantsStatus = null,
    bool RequiresThermalDataReview = false,
    double? ReferenceThermalIndexDerivative = null);

public enum GlassConstantsCalculationStatus { Available, WavelengthOutOfRange, UnsupportedModel, InvalidIndex, UndefinedAbbeNumber }

public sealed record GlassConstantsDto(
    double? RefractiveIndexF, double? RefractiveIndexD, double? RefractiveIndexC,
    double? AbbeNumber, GlassConstantsCalculationStatus Status);

public enum MaterialAnalysisKind
{
    DispersionDiagram,
    GlassMap,
    AthermalGlassMap,
    InternalTransmission,
    DispersionVsWavelength
}

public sealed record MaterialAnalysisRequestDto(
    MaterialAnalysisKind Kind,
    string? Manufacturer = null,
    string? GlassName = null,
    double ThicknessMillimeters = 10,
    int SampleCount = 161);

public sealed record LensLibraryEntryDto(
    string Id,
    string Name,
    string Category,
    string SourceName,
    string SourceUrl,
    string License,
    string SourceFormat,
    string ImportStatus,
    string? ImportMessage,
    double EffectiveFocalLength,
    double FNumber,
    string ApertureKind,
    double ApertureValue,
    double TotalTrack,
    int SurfaceCount,
    string FieldDefinition,
    double MaximumField,
    int FieldCount,
    int WavelengthCount,
    double MinimumWavelengthNanometers,
    double MaximumWavelengthNanometers,
    string NativePath,
    string SourcePath,
    double NumericalAperture,
    string NumericalApertureBasis,
    double WorkingDistance,
    string WorkingDistanceBasis,
    int LensElementCount,
    double MaximumClearAperture,
    string LensType,
    string Application,
    string DesignOrganization,
    DateTimeOffset? ImportedAt,
    string ImporterVersion);

public sealed record LensLibraryCatalogDocument(
    int Version,
    DateTimeOffset BuiltAt,
    IReadOnlyList<LensLibraryEntryDto> Entries);

public sealed record CommercialLensEntryDto(
    string Id,
    string Manufacturer,
    string PartNumber,
    string Name,
    string ProductStatus,
    string ProductUrl,
    string DataSheetUrl,
    string LensType,
    string ShapeCode,
    string SurfaceType,
    int ElementCount,
    double EffectiveFocalLength,
    double CatalogDiameter,
    double ClearAperture,
    double BackFocalLength,
    double NumericalAperture,
    double MinimumWavelengthNanometers,
    double MaximumWavelengthNanometers,
    double MinimumWorkingDistance,
    double MaximumWorkingDistance,
    string ModelStatus,
    string? NativePath,
    string SourceNote,
    DateTimeOffset VerifiedAt,
    double EntrancePupilDiameter,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LocalModelPath = null)
{
    [JsonIgnore]
    public bool HasPackedModel { get; init; }

    [JsonIgnore]
    public bool CanOpenModel => HasPackedModel || !string.IsNullOrWhiteSpace(NativePath) || !string.IsNullOrWhiteSpace(LocalModelPath);
}

public sealed record CommercialLensCatalogDocument(
    int Version,
    DateTimeOffset BuiltAt,
    IReadOnlyList<CommercialLensEntryDto> Entries);

public sealed record StockLensMatchRequestDto(
    double TargetEffectiveFocalLength,
    double TargetEntrancePupilDiameter,
    IReadOnlyList<string> Manufacturers,
    int MaximumResults,
    double EffectiveFocalLengthTolerancePercent,
    double EntrancePupilDiameterTolerancePercent,
    bool MatchShape,
    string TargetShapeCode,
    bool MatchPowerDirection);

public sealed record StockLensMatchResultDto(
    CommercialLensEntryDto Entry,
    double EffectiveFocalLengthDeviationPercent,
    double EntrancePupilDiameterDeviationPercent,
    double NormalizedScore,
    bool DirectionMatches,
    bool ShapeMatches);

public sealed record SurfaceRowDto(
    int Number,
    string Label,
    double Radius,
    double Thickness,
    string Material,
    string Coating,
    double SemiDiameter,
    double Conic,
    bool IsStop,
    string GeometryKind,
    string CoatingKind,
    string InteractionKind,
    string ApertureKind,
    int GratingOrder,
    double GratingPeriodMicrometers,
    double GrooveOrientationAngleDegrees,
    double ThinLensFocalLength,
    bool RadiusVariable,
    bool ThicknessVariable,
    bool SemiDiameterFixed = false,
    bool GeometryComputable = true,
    SurfaceInspectionDto? Inspection = null,
    RadiusSolveDto? RadiusSolve = null,
    double? MechanicalSemiDiameter = null,
    ThicknessSolveDto? ThicknessSolve = null,
    SemiDiameterSolveDto? SemiDiameterSolve = null,
    double? ThermalExpansionPpmPerC = null,
    double? ChipZone = null,
    SurfaceGeometryDefinitionDto? GeometryDefinition = null,
    SurfaceDrawingApertureDto? DrawingAperture = null,
    bool IsCoordinateReference = false,
    bool IsReflective = false,
    string? SurfaceColor = null,
    SurfaceDrawingOptionsDto? Drawing = null,
    IReadOnlyList<string>? ShapeVariables = null,
    LensLengthUnit LensLengthUnit = LensLengthUnit.Millimeter,
    ParaxialLensSurfaceDto? ParaxialLens = null,
    BirefringentSurfaceDto? Birefringent = null,
    string? DiffractiveSurfaceType = null,
    string? GradientIndexSurfaceType = null);

public sealed record BirefringentSurfaceDto(bool IsExit, double AxisDisplayLength,
    double? AxisX = null, double? AxisY = null, double? AxisZ = null,
    bool? TraceExtraordinary = null, bool? ParaxialIgnore = null);

/// <summary>Physical ideal-lens identity; a plane geometry alone does not describe this surface.</summary>
public sealed record ParaxialLensSurfaceDto(double PowerXPerMillimeter, double PowerYPerMillimeter, int OpdMode);

public sealed record LensScaleSurfaceDto(int Number, string Label);
public sealed record LensScaleSettingsDto(long Revision, LensLengthUnit Unit, IReadOnlyList<LensScaleSurfaceDto> Surfaces, int ConfigurationCount);
public sealed record LensScaleRequestDto(double Factor, int FirstSurface, int LastSurface, LensLengthUnit? TargetUnit = null);

/// <summary>Non-localized physical aperture identity; only centered circular dimensions
/// are projected here. Other shapes must never be inferred from a displayed name.</summary>
public sealed record SurfaceDrawingApertureDto(string Kind, double? CircularRadius = null);

public enum SurfaceEdgeModeDto { SquareToNext, DirectToNext, None, FlatToNext }
public enum SurfaceDrawingPrecisionDto { Standard, Medium, High, Presentation }
public sealed record SurfaceDrawingOptionsDto(
    double Opacity = 1, bool HideRays = false, bool SkipRayDrawing = false,
    bool HideSurface = false, bool HideEdges = false, bool DrawLocalAxes = false,
    bool DrawLocalOrigin = false, SurfaceEdgeModeDto EdgeMode = SurfaceEdgeModeDto.SquareToNext,
    SurfaceDrawingPrecisionDto Precision = SurfaceDrawingPrecisionDto.Standard, string? RowColor = null);

public enum RadiusSolveKind { Fixed, Variable, Pickup }

public sealed record RadiusSolveDto(
    RadiusSolveKind Kind,
    int SourceSurface = 0,
    double ScaleFactor = 1,
    bool PickupEditable = true);

public sealed record RadiusSolveUpdateDto(
    RadiusSolveKind Kind,
    int SourceSurface = 0,
    double ScaleFactor = 1);

public enum ThicknessSolveKind { Fixed, Variable, Pickup }

public sealed record ThicknessSolveDto(
    ThicknessSolveKind Kind,
    int SourceSurface = 0,
    double ScaleFactor = 1,
    double Offset = 0);

public sealed record ThicknessSolveUpdateDto(
    ThicknessSolveKind Kind,
    int SourceSurface = 0,
    double ScaleFactor = 1,
    double Offset = 0);

public enum SemiDiameterSolveKind { Automatic, Fixed, Pickup, Maximum }

public sealed record SemiDiameterSolveDto(
    SemiDiameterSolveKind Kind,
    int SourceSurface = 0,
    double ScaleFactor = 1);

public sealed record SemiDiameterSolveUpdateDto(
    SemiDiameterSolveKind Kind,
    int SourceSurface = 0,
    double ScaleFactor = 1);

public sealed record SurfaceInspectionDto(
    string ScatteringKind,
    double OriginX, double OriginY, double OriginZ,
    double TiltXDegrees, double TiltYDegrees, double TiltZDegrees);

public sealed record CoatingLayerEditDto(
    string Material, double ThicknessNanometers, double Multiplier = 1,
    double IndexOffset = 0, double ExtinctionOffset = 0,
    bool MultiplierVariable = false, bool IndexVariable = false, bool ExtinctionVariable = false,
    int? SourceLayer = null);

public sealed record NormalizedPolynomialUpdateDto(double NormalizationRadius, int TermCount, IReadOnlyList<double> Coefficients);

public sealed record SurfaceComponentUpdateDto(
    string GeometryKind,
    string ApertureKind,
    int GratingOrder,
    double GratingPeriodMicrometers,
    double GrooveOrientationAngleDegrees,
    double ThinLensFocalLength,
    bool? IsStop = null,
    string? Coating = null,
    bool? SemiDiameterFixed = null,
    double? SemiDiameter = null,
    NormalizedPolynomialUpdateDto? Polynomial = null,
    double? BiconicRadiusX = null,
    double? BiconicConicX = null,
    // Null preserves the current color; empty restores the viewer's default.
    string? SurfaceColor = null,
    SurfaceDrawingOptionsDto? Drawing = null);

public sealed record FieldRowDto(
    int Index,
    string Label,
    double X,
    double Y,
    double VignetteFactorX,
    double VignetteFactorY,
    double Weight,
    double VignetteDecenterX = 0,
    double VignetteDecenterY = 0,
    double VignetteAngleDegrees = 0);

public sealed record WavelengthRowDto(
    int Index,
    string Label,
    double Nanometers,
    double Weight,
    bool IsPrimary);

public sealed record SystemSettingsDto(
    string Backend,
    string ApertureKind,
    double ApertureValue,
    string FieldDefinition,
    bool ObjectSpaceTelecentric,
    string ApodizationKind,
    double FirstApodizationParameter,
    double SecondApodizationParameter,
    bool ImageSpaceAfocal = false,
    LensLengthUnit LensLengthUnit = LensLengthUnit.Millimeter);

public sealed record EnvironmentSettingsDto(
    bool MatchRefractiveIndexData,
    double TemperatureCelsius,
    double PressureAtmospheres)
{
    public string MaterialsWithoutThermalData { get; init; } = "";
}

public sealed record PolarizationSettingsDto(bool Unpolarized, double Jx, double Jy,
    double XPhaseDegrees, double YPhaseDegrees, string ReferenceAxis);

public sealed record PrescriptionOptionsDto(
    IReadOnlyList<string> Backends,
    IReadOnlyList<string> ApertureKinds,
    IReadOnlyList<string> FieldDefinitions,
    IReadOnlyList<string> ApodizationKinds,
    IReadOnlyList<string> GeometryKinds,
    IReadOnlyList<string> Materials,
    IReadOnlyList<string> CoatingKinds,
    IReadOnlyList<string> InteractionKinds,
    IReadOnlyList<string> PhysicalApertureKinds);

public enum AnalysisParameterKind
{
    Integer,
    Double,
    Choice,
    Boolean,
    File,
    Text
}

public sealed record AnalysisParameterDescriptor(
    string Key,
    string DisplayName,
    AnalysisParameterKind Kind,
    string DefaultValue,
    double Minimum,
    double Maximum,
    double Increment,
    IReadOnlyList<string>? Choices = null,
    IReadOnlyDictionary<string, string>? ChoiceLabels = null);

public enum AnalysisSeriesKind
{
    Line,
    Scatter,
    Bar,
    Heatmap,
    Raster,
    ColoredLine
}

public enum AnalysisLineStyle
{
    Solid,
    Dashed,
    Dotted
}

public enum AnalysisMarkerStyle
{
    Circle,
    Square,
    Triangle,
    Cross
}

public enum AnalysisColorMap
{
    Viridis,
    Inferno,
    Jet,
    Gray,
    InverseGray
}

public enum AnalysisAxisQuantity
{
    Unspecified,
    Coordinate,
    FieldAngle,
    FieldHeight,
    ImageHeight,
    ObjectHeight,
    PupilCoordinate,
    Wavelength,
    WavefrontError,
    Defocus,
    Radius,
    SpatialFrequency,
    Modulation,
    EnergyFraction,
    Irradiance,
    Distortion,
    RayHeight,
    IncidentAngle,
    Angle,
    ZernikeTerm,
    Coefficient,
    SurfaceNumber,
    RefractiveIndex,
    AbbeNumber,
    Dispersion,
    Intensity,
    Pixel,
    ChromaticPower,
    ThermalOpticalPower,
    Transmission,
    Power,
    Count,
    NormalizedField,
    Probability,
    IrradianceGradient,
    FieldAmplitude,
    MeritValue,
    FieldNumber,
    SurfaceSag = 100,
    SurfaceSlope,
    SurfaceCurvature,
    SurfacePhase,
    PhaseSlope,
    IrradianceRatio
}

public enum AnalysisAxisUnit
{
    Unspecified,
    Dimensionless,
    Millimeter,
    Micrometer,
    Nanometer,
    Degree,
    Wave,
    Percent,
    CyclesPerMillimeter,
    InverseMicrometer,
    Pixel,
    Radian,
    Milliradian,
    Decibel,
    WattsPerSteradian,
    WattsPerSquareMillimeter,
    PartsPerMillionPerKelvin,
    Watt,
    CyclesPerMilliradian,
    Diopter,
    WattsPerSquareMeterPerNanometer,
    CyclesPerPixel,
    WattsPerSquareMeter,
    WattsPerSquareMeterPerPixel,
    SquareRootWatt,
    PartsPerThousand,
    InverseMillimeter = 100,
    WavesPerMillimeter
}

public sealed record AnalysisPointDto(
    double X,
    double Y,
    string Label = "",
    double? Value = null,
    double? Red = null,
    double? Green = null,
    double? Blue = null);

public sealed record AnalysisSeriesDto(
    string XAxisLabel,
    string YAxisLabel,
    IReadOnlyList<AnalysisPointDto> Points,
    AnalysisSeriesKind Kind = AnalysisSeriesKind.Line,
    string Name = "",
    AnalysisLineStyle LineStyle = AnalysisLineStyle.Solid,
    int ColorIndex = 0,
    bool ShowMarkers = false,
    double LineWidth = 1.5,
    AnalysisMarkerStyle MarkerStyle = AnalysisMarkerStyle.Circle,
    double MarkerSize = 3.2,
    double Opacity = 1,
    string ValueLabel = "",
    AnalysisColorMap ColorMap = AnalysisColorMap.Viridis,
    double? ValueMinimum = null,
    double? ValueMaximum = null,
    string LegendKey = "",
    string LegendLabel = "",
    AnalysisAxisQuantity XQuantity = AnalysisAxisQuantity.Unspecified,
    AnalysisAxisUnit XUnit = AnalysisAxisUnit.Unspecified,
    AnalysisAxisQuantity YQuantity = AnalysisAxisQuantity.Unspecified,
    AnalysisAxisUnit YUnit = AnalysisAxisUnit.Unspecified,
    AnalysisAxisQuantity ValueQuantity = AnalysisAxisQuantity.Unspecified,
    AnalysisAxisUnit ValueUnit = AnalysisAxisUnit.Unspecified,
    int? ConfigurationNumber = null);

public sealed record AnalysisSpatialPointDto(double SourceX, double SourceY,
    double X, double Y, double Z, double PhysicalX, double PhysicalY, double PhysicalZ,
    double FitResidualMillimeters);

public sealed record AnalysisPlotOptionsDto(
    string Title = "",
    bool SymmetricX = false,
    bool EqualAspect = false,
    bool ShowVerticalZeroLine = false,
    bool ShowHorizontalZeroLine = false,
    AnalysisLineStyle VerticalZeroLineStyle = AnalysisLineStyle.Solid,
    double VerticalZeroLineWidth = 0.5,
    double? XMinimum = null,
    double? XMaximum = null,
    double? YMinimum = null,
    double? YMaximum = null,
    bool ShowLegend = false,
    bool HideTopAndRightAxes = false,
    bool DottedGrid = false,
    double GridOpacity = 1,
    bool HideAxes = false,
    bool ReverseX = false,
    bool ShowPointLabels = false,
    bool HideTickLabels = false,
    bool LegendBelow = false,
    bool DefaultSquareViewport = false,
    double SpatialDisplayScaleX = 1,
    double SpatialDisplayScaleY = 1,
    bool LogarithmicIntensity = false,
    IReadOnlyList<AnalysisSpatialPointDto>? SpatialGeometry = null,
    bool AvoidOverlappingPointLabels = false);

public sealed record AnalysisPlotPaneDto(
    string Title,
    IReadOnlyList<AnalysisSeriesDto> Series,
    AnalysisPlotOptionsDto PlotOptions,
    IReadOnlyList<AnalysisPlotMetricDto>? Metrics = null,
    string Footer = "",
    AnalysisMatrixCellDto? MatrixCell = null)
{
    public double? Defocus { get; init; }
    public AnalysisAxisUnit DefocusUnit { get; init; } = AnalysisAxisUnit.Unspecified;
}

public sealed record AnalysisMatrixCellDto(int ConfigurationNumber, int FieldNumber, string FieldLabel);

public sealed record AnalysisPlotMetricDto(
    string Label,
    double Value,
    string Unit = "");

public sealed record AnalysisRowDto(string Metric, string Value);

public sealed record AnalysisTableDto(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    IReadOnlyList<string>? RowGroups = null);

public sealed record AnalysisReportSectionDto(string Title, string Label, string Unit, AnalysisTableDto Table);

public enum AnalysisPresentationKind
{
    Standard,
    CardinalPoints,
    SeidelCoefficients,
    ZernikeFringe,
    ZernikeStandard,
    ZernikeAnnular,
    SeidelDiagram,
    FullFieldAberration,
    WavefrontMap,
    FftPsf,
    HuygensPsf,
    Foucault,
    SpotDiagram,
    ThroughFocusSpot,
    MatrixSpot,
    ConfigurationMatrixSpot,
    FullFieldSpot,
    RayFan,
    PupilAberration,
    OpticalPathDifference,
    FootprintDiagram,
    AxialAberration,
    LateralColor,
    ColorFocusShift,
    FieldCurvatureAndDistortion,
    FieldCurvature,
    AngleVsImageHeight,
    Interferogram,
    Mtf,
    YYbar,
    VignettingDiagram,
    TextReport,
    GridDistortion,
    ContrastLossMap,
    HuygensPsfCrossSection,
    MtfGrid,
    RmsFieldMap,
    SurfaceMap,
    SurfaceSagTable,
    PolarizationPupil,
    NonSequentialPst
}

public sealed record InterferogramSummaryDto(
    double? WavelengthMicrometers,
    double? FieldX,
    double? FieldY,
    AnalysisAxisUnit FieldUnit,
    double? PeakToValleyWaves,
    int? SurfaceNumber,
    bool IsImageSurface,
    double? ExitPupilDiameterMillimeters,
    double? ScaleFactor = null,
    double? XTilt = null,
    double? YTilt = null,
    string? ShowAs = null,
    IReadOnlyList<double>? ContourLevels = null);

public enum SpotReferenceKind { ChiefRay, Centroid }

public enum SpotColorGrouping { Wavelength, Field }

public sealed record FullFieldSpotSummaryDto(
    double RmsRadius,
    double GeometricRadius,
    double ScaleBar,
    AnalysisAxisUnit Unit,
    SpotReferenceKind Reference,
    SpotColorGrouping ColorGrouping,
    int SurfaceNumber,
    bool IsImageSurface,
    int? ReferenceFieldNumber = null);

public sealed record ColorFocusShiftSummaryDto(
    double MaximumChange,
    double? DiffractionLimitChange,
    double PupilZone,
    AnalysisAxisUnit Unit);

public sealed record FoucaultSummaryDto(double KnifePosition, AnalysisAxisUnit KnifeUnit);

public sealed record TelecentricitySummaryDto(double MaximumObjectAngleDegrees, double MaximumImageAngleDegrees);

public sealed record PsfImageSummaryDto(
    string WavelengthRange,
    double NormalizedFieldY,
    double Extent,
    double Strehl,
    double CentroidX,
    double CentroidY,
    AnalysisAxisUnit CoordinateUnit);

public sealed record DiffractionEnergySummaryDto(int RequestedPupilSampling, int ActualPupilSampling,
    int FieldCount, int WavelengthCount, double MinimumWavelengthMicrometers, double MaximumWavelengthMicrometers,
    string Reference, AnalysisAxisUnit DistanceUnit, double MaximumDistance, bool SamplingValidated,
    double? RelativeRmsChange, double? RelativeRmsTarget);

public enum AnalysisOutcome
{
    Success,
    Unavailable,
    NotApplicable
}

public sealed record AnalysisViewDto(
    string Name,
    IReadOnlyList<AnalysisRowDto> Rows,
    string ReportText,
    IReadOnlyList<AnalysisSeriesDto> Series,
    AnalysisPlotOptionsDto PlotOptions,
    IReadOnlyList<AnalysisPlotPaneDto> PlotPanes,
    int PlotPaneColumns,
    AnalysisTableDto? Table = null,
    AnalysisPresentationKind PresentationKind = AnalysisPresentationKind.Standard,
    InterferogramSummaryDto? InterferogramSummary = null,
    AnalysisOutcome Outcome = AnalysisOutcome.Success,
    string? OutcomeReason = null,
    AnalysisConfigurationScopeDto? ConfigurationScope = null,
    IReadOnlyList<AnalysisReportSectionDto>? ReportSections = null)
{
    public ScalarMapDisplay? SurfaceDisplay { get; init; }
    public SurfaceAnalysisSummaryDto? SurfaceSummary { get; init; }
    public PolarizationInputDiagramDto? PolarizationInput { get; init; }
    public FullFieldSpotSummaryDto? FullFieldSpotSummary { get; init; }
    public ColorFocusShiftSummaryDto? ColorFocusShiftSummary { get; init; }
    public FoucaultSummaryDto? FoucaultSummary { get; init; }
    public PsfImageSummaryDto? PsfImageSummary { get; init; }
    public DiffractionEnergySummaryDto? DiffractionEnergySummary { get; init; }
    public TelecentricitySummaryDto? TelecentricitySummary { get; init; }
}

public enum ScalarMapDisplay { FalseColor, Gray, Contour, Surface, InverseGray }
public sealed record SurfaceAnalysisSummaryDto(int SurfaceIndex, int Sampling, int ValidSamples,
    double Minimum, double Maximum, AnalysisAxisUnit Unit);
public sealed record PolarizationInputDiagramDto(double Jx, double Jy, double XPhaseDegrees, double YPhaseDegrees,
    string ReferenceAxis, IReadOnlyList<AnalysisPointDto> Points);

public enum AnalysisConfigurationDisplay
{
    Single,
    Overlay,
    Matrix
}

public sealed record AnalysisConfigurationScopeDto(
    string Selection,
    int TotalCount,
    IReadOnlyList<int> ConfigurationNumbers,
    AnalysisConfigurationDisplay Display);

public sealed record AnalysisRequestDto(
    Guid InstanceId,
    int Generation,
    string AnalysisKey,
    IReadOnlyDictionary<string, string> Settings)
{
    public bool UseGpuAcceleration { get; init; }
}

public enum AnalysisComputationStage { Preparing, Computing, RayTracing, Diffraction, Polarization, PreparingResults, Illumination, PointSpreadFunctions, Convolution, Distortion }

public sealed record AnalysisProgressDto(AnalysisComputationStage Stage, long Completed = 0, long Total = 0);

public sealed record AnalysisResultDto(
    Guid InstanceId,
    int Generation,
    long SourceRevision,
    AnalysisViewDto View,
    AnalysisExecutionProvenanceDto Provenance,
    OpticalDocumentSnapshot? SourceDocument = null,
    SceneDto? ReferenceScene = null)
{
    public string CanonicalAnalysisKey => Provenance.CanonicalAnalysisKey;

    public string RequestFingerprint => Provenance.RequestFingerprint;

    public string ExecutorId => Provenance.ExecutorId;
}

public sealed record AnalysisExecutionProvenanceDto(
    string CanonicalAnalysisKey,
    string RequestFingerprint,
    string ExecutorId)
{
    public string? GpuDeviceUsed { get; init; }
}

public enum SceneDimension
{
    TwoDimensional,
    ThreeDimensional
}

public sealed record VisualizationSelectorOptionDto(int Index, string Label);

public sealed record VisualizationOptionsDto(
    IReadOnlyList<int> SurfaceNumbers,
    IReadOnlyList<VisualizationSelectorOptionDto> Fields,
    IReadOnlyList<VisualizationSelectorOptionDto> Wavelengths,
    int ConfigurationCount = 1,
    int ActiveConfigurationIndex = 0,
    LensLengthUnit LensLengthUnit = LensLengthUnit.Millimeter);

public sealed record VisualizationRequestDto(
    SceneDimension Dimension,
    int? FirstSurface = null,
    int? LastSurface = null,
    int? FieldIndex = null,
    int? WavelengthIndex = null,
    bool IncludeAllWavelengths = false,
    int RayCount = 3,
    double LowerPupil = -0.85,
    double UpperPupil = 0.85,
    bool DeleteVignetted = true,
    bool MarginalAndChiefOnly = false,
    bool IncludeStaleNonSequentialRays = false,
    int? ConfigurationIndex = null,
    bool IncludeAllConfigurations = false,
    LayoutRayPatternDto RayPattern = LayoutRayPatternDto.PupilRing,
    bool TraceMixedSystem = false,
    int NonSequentialDisplayBranchLimit = 800);

public sealed record ScenePoint2Dto(double Z, double Y);

public sealed record ScenePoint3Dto(double X, double Y, double Z);

public sealed record SceneRayDirection2Dto(double Z, double Y);

public sealed record SceneRayDirection3Dto(double X, double Y, double Z);

public enum SceneRayInteractionType
{
    None,
    Refractive,
    Reflective,
    Diffractive,
    ThinLens,
    Phase,
    Scattered,
    ScatteredTransmission
}

public enum SceneRaySegmentType
{
    Unspecified,
    Incident,
    Transmitted,
    Reflected,
    TotalInternalReflection,
    Scattered,
    ScatteredTransmission
}

public sealed record SceneRaySegment2Dto(
    ScenePoint2Dto Start,
    ScenePoint2Dto End,
    SceneRayDirection2Dto Direction,
    SceneRaySegmentType SegmentType,
    SceneRayInteractionType InteractionType,
    int? SourceSurfaceNumber,
    int? TargetSurfaceNumber, int? SourceFaceIndex = null, int? TargetFaceIndex = null);

public sealed record SceneRaySegment3Dto(
    ScenePoint3Dto Start,
    ScenePoint3Dto End,
    SceneRayDirection3Dto Direction,
    SceneRaySegmentType SegmentType,
    SceneRayInteractionType InteractionType,
    int? SourceSurfaceNumber,
    int? TargetSurfaceNumber, int? SourceFaceIndex = null, int? TargetFaceIndex = null);

public sealed record SceneSurfaceFace3Dto(IReadOnlyList<ScenePoint3Dto> Points);

public sealed record SceneLocalFrame2Dto(ScenePoint2Dto Origin, ScenePoint2Dto XAxisEnd,
    ScenePoint2Dto YAxisEnd, ScenePoint2Dto ZAxisEnd, bool DrawAxes, bool DrawOrigin);
public sealed record SceneLocalFrame3Dto(ScenePoint3Dto Origin, ScenePoint3Dto XAxisEnd,
    ScenePoint3Dto YAxisEnd, ScenePoint3Dto ZAxisEnd, bool DrawAxes, bool DrawOrigin);

public enum SceneSurfaceRenderRole
{
    OpticalSurface,
    NonSequentialObject,
    Source,
    Detector
}

public sealed record SceneSurface2Dto(
    int SurfaceNumber,
    string Label,
    bool IsStop,
    bool IsReferencePlane,
    IReadOnlyList<ScenePoint2Dto> Points,
    bool IsStandaloneStop = false,
    int ConfigurationNumber = 1,
    string? SurfaceColor = null,
    double Opacity = 1, bool HideEdges = false, bool HideSurface = false,
    SceneLocalFrame2Dto? LocalFrame = null, IReadOnlyList<IReadOnlyList<ScenePoint2Dto>>? Contours = null);

public sealed record SceneLensEdge2Dto(
    int FrontSurfaceNumber,
    int BackSurfaceNumber,
    ScenePoint2Dto Start,
    ScenePoint2Dto End,
    int ConfigurationNumber = 1, double Opacity = 1);

public sealed record SceneLensElement2Dto(
    int FrontSurfaceNumber,
    int BackSurfaceNumber,
    string Material,
    IReadOnlyList<ScenePoint2Dto> Boundary,
    int ConfigurationNumber = 1, double Opacity = 1);

public sealed record SceneRay2Dto(
    int RayNumber,
    int FieldIndex,
    int PupilIndex,
    int WavelengthIndex,
    double WavelengthNanometers,
    bool Vignetted,
    double FinalIntensity,
    IReadOnlyList<ScenePoint2Dto> Points,
    IReadOnlyList<SceneRaySegment2Dto> Segments,
    int ConfigurationNumber = 1);

public sealed record Scene2Dto(
    IReadOnlyList<SceneSurface2Dto> Surfaces,
    IReadOnlyList<SceneLensElement2Dto> LensElements,
    IReadOnlyList<SceneLensEdge2Dto> LensEdges,
    IReadOnlyList<SceneRay2Dto> Rays,
    double ZMin,
    double ZMax,
    double YExtent);

public sealed record SceneSurface3Dto(
    int SurfaceNumber,
    string Label,
    bool IsStop,
    bool IsReferencePlane,
    string Material,
    IReadOnlyList<ScenePoint3Dto> Rim,
    IReadOnlyList<ScenePoint3Dto> MeridianY,
    IReadOnlyList<ScenePoint3Dto> MeridianX,
    IReadOnlyList<SceneSurfaceFace3Dto> Faces,
    bool IsStandaloneStop = false,
    SceneSurfaceRenderRole RenderRole = SceneSurfaceRenderRole.OpticalSurface,
    double? DisplayWavelengthNanometers = null,
    bool IsImageSurface = false,
    int ConfigurationNumber = 1,
    string? SurfaceColor = null,
    double Opacity = 1, bool HideEdges = false, bool HideSurface = false,
    SceneLocalFrame3Dto? LocalFrame = null, bool IsPolygonGroup = false);

public sealed record SceneLensElement3Dto(
    int FrontSurfaceNumber,
    int BackSurfaceNumber,
    string Material,
    double RefractiveIndex,
    IReadOnlyList<ScenePoint3Dto> FrontRim,
    IReadOnlyList<ScenePoint3Dto> BackRim,
    IReadOnlyList<SceneSurfaceFace3Dto> FrontFaces,
    IReadOnlyList<SceneSurfaceFace3Dto> BackFaces,
    IReadOnlyList<ScenePoint3Dto> MeridianBoundary,
    int ConfigurationNumber = 1, double Opacity = 1);

public sealed record SceneRay3Dto(
    int RayNumber,
    int FieldIndex,
    int PupilIndex,
    int WavelengthIndex,
    double WavelengthNanometers,
    bool Vignetted,
    double FinalIntensity,
    IReadOnlyList<ScenePoint3Dto> Points,
    IReadOnlyList<SceneRaySegment3Dto> Segments,
    int ConfigurationNumber = 1)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid? NonSequentialSourceObjectId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? NonSequentialBranchId { get; init; }
}

public sealed record SceneBounds3Dto(ScenePoint3Dto Minimum, ScenePoint3Dto Maximum);

public sealed record Scene3Dto(
    IReadOnlyList<SceneSurface3Dto> Surfaces,
    IReadOnlyList<SceneLensElement3Dto> LensElements,
    IReadOnlyList<SceneRay3Dto> Rays,
    double XExtent,
    double YExtent,
    double ZMin,
    double ZMax)
{
    public SceneBounds3Dto? FitBounds { get; init; }
}

public sealed record NonSequentialLayoutResultDto(
    bool HasResult,
    string CurrentSceneHash,
    string? ResultSceneHash,
    long? ResultRevision,
    bool IsStale,
    bool RaysLoaded,
    string? DatabasePath)
{
    public long MatchedBranchCount { get; init; }
    public int DisplayedBranchCount { get; init; }
    public int SourceCount { get; init; }
    public int DisplayedSourceCount { get; init; }
}

public sealed record SceneConfigurationDto(int Number, int Count, bool IncludesAll = false);

public sealed record SceneConfigurationSummaryDto(int Number, OpticalDocumentSnapshot Summary);

public sealed record SceneDto(
    long SourceRevision,
    SceneDimension Dimension,
    Scene2Dto? TwoDimensional,
    Scene3Dto? ThreeDimensional,
    OpticalDocumentSnapshot Summary,
    NonSequentialLayoutResultDto? NonSequentialLayoutResult = null,
    IReadOnlyList<string>? Warnings = null,
    SceneConfigurationDto? Configuration = null,
    IReadOnlyList<SceneConfigurationSummaryDto>? ConfigurationSummaries = null);

public enum CadExportFormat
{
    Step
}

public sealed record CadExportOptionsDto(
    CadExportFormat Format = CadExportFormat.Step,
    int SurfaceSamples = 33,
    int AngularSamples = 64,
    double MaximumChordErrorMillimeters = 0.005,
    int MaximumTrianglesPerPart = 500_000);

public sealed record CadExportResultDto(
    string Path,
    CadExportFormat Format,
    long ByteCount,
    int PartCount = 0,
    int VertexCount = 0,
    int TriangleCount = 0,
    IReadOnlyList<string>? Warnings = null);

public sealed record OptimizationResultDto(
    string Optimizer,
    string Message,
    double InitialRadius,
    double FinalRadius,
    double Merit,
    int Iterations,
    string AlgorithmVersion = "",
    string StopReason = "",
    double? GradientNorm = null,
    long FunctionEvaluations = 0,
    int? RandomSeed = null,
    IReadOnlyList<string>? Warnings = null);

public enum OptimizationVariableUpdateMode
{
    ClearAll,
    SetAllRadii,
    SetAllThicknesses
}

public sealed record OptimizationVariableUpdateResultDto(
    OptimizationVariableUpdateMode Mode,
    int RadiusVariableCount,
    int ThicknessVariableCount);

public enum QuickAdjustCriterion { Spot, SpotX, SpotY, Angular, AngularX, AngularY }

public sealed record QuickAdjustRequestDto(int SurfaceNumber, OptimizationVariableKind Parameter,
    int EvaluationSurface, QuickAdjustCriterion Criterion, double Minimum, double Maximum, long Revision);

// Radius and thickness in mm, curvature in 1/mm. RMS is expressed in µm or mrad.
public sealed record QuickAdjustResultDto(QuickAdjustRequestDto Request, double InitialValue, double FinalValue,
    double InitialRms, double FinalRms, bool AtLimit)
{
    public bool Improved => FinalRms < InitialRms;
}

public sealed record QuickFocusResultDto(
    int SurfaceNumber,
    double InitialThickness,
    double AppliedShift,
    double FinalThickness,
    double RmsSpotRadius);

public enum MeritFunctionPreset
{
    RmsSpot,
    RmsWavefront
}

public enum OptimizationImageQuality
{
    RmsWavefront,
    Contrast,
    RmsSpot,
    Angular
}

public enum OptimizationPupilSampling
{
    GaussianQuadrature,
    RectangularArray
}

public enum OptimizationSpotReference
{
    Centroid,
    ChiefRay,
    Unreferenced
}

public sealed record OptimizationWizardSettingsDto(
    OptimizationImageQuality ImageQuality,
    OptimizationPupilSampling PupilSampling,
    int PupilRings,
    int PupilArms,
    double PupilObscuration,
    int StartRow,
    double WeightScale,
    bool UseAllWavelengths,
    bool IncludeCommonOperands,
    bool ReplaceExisting,
    OptimizationSpotReference Reference = OptimizationSpotReference.Centroid,
    double SpatialFrequency = 30,
    double XWeight = 1,
    double YWeight = 1,
    bool IgnoreLateralColor = false);

public sealed record MeritMacroDto(int Number, string Source);

public sealed record MeritOperandTypeDto(
    string Code,
    string DisplayName,
    string Description,
    IReadOnlyList<MeritOperandParameterDto>? Parameters = null,
    bool CompatibilityOnly = false,
    string Category = "",
    string Calculation = "");

public sealed record MeritOperandParameterDto(
    string Slot,
    string DisplayName,
    string ValueKind,
    string Unit,
    bool IsEditable);

public sealed record MeritOperandRowDto(
    int Index,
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
    double Value,
    double Contribution,
    string Comment,
    string Error = "",
    int PupilRings = 3,
    int PupilArms = 6,
    double PupilObscuration = 0,
    string PupilSampling = "hexapolar",
    double SpatialFrequency = 30,
    bool IgnoreLateralColor = false,
    bool PolychromaticReference = false,
    bool CompatibilityOnly = false,
    int? ZemaxInt1 = null,
    int? ZemaxInt2 = null,
    double? ZemaxData1 = null,
    double? ZemaxData2 = null,
    double? ZemaxData3 = null,
    double? ZemaxData4 = null,
    double? ZemaxData5 = null,
    double? ZemaxData6 = null);

public enum OptimizationVariableKind
{
    Radius,
    Thickness,
    Curvature,
    Conic,
    SemiDiameter,
    CoatingMultiplier,
    CoatingIndexOffset,
    CoatingExtinctionOffset,
    GradientIndexCoefficient,
    AsphereCoefficient,
    PhaseCoefficient,
    SurfaceParameter,
    ObjectDistance,
    ModelGlassCoefficient,
    FieldX, FieldY, FieldWeight, Wavelength, WavelengthWeight, VignetteDecenterX, VignetteDecenterY, VignetteCompressionX, VignetteCompressionY, ApodizationFactor
}

public sealed record OptimizationVariableResultDto(
    int SurfaceNumber,
    OptimizationVariableKind Kind,
    string Name,
    double InitialValue,
    double FinalValue,
    int ConfigurationIndex = 0,
    int Layer = 0,
    string? Parameter = null);

public sealed record OptimizationRunResultDto(
    string Optimizer,
    string Message,
    double InitialMerit,
    double FinalMerit,
    int Iterations,
    IReadOnlyList<OptimizationVariableResultDto> Variables,
    string AlgorithmVersion = "",
    string StopReason = "",
    double? GradientNorm = null,
    long FunctionEvaluations = 0,
    int? RandomSeed = null,
    IReadOnlyList<string>? Warnings = null);

public enum ToleranceOperandKind
{
    Radius,
    Thickness,
    Conic,
    DecenterX,
    DecenterY,
    TiltX,
    TiltY,
    ElementDecenterX,
    ElementDecenterY,
    ElementTiltX,
    ElementTiltY,
    AsphereCoefficient,
    RefractiveIndex,
    AbbeNumber,
    Compensator,
    FringePower,
    FringeIrregularity,
    FringeZernikeIrregularity,
    StandardZernikeIrregularity,
    IsoPower,
    IsoIrregularityPv,
    IsoRotationalIrregularityPv,
    IsoIrregularityRms,
    TestWavelength,
    Unmapped,
    Statistics,
    Curvature,
    ClearSemiDiameter,
    SurfaceRadialDecenter,
    SurfaceRunoutX,
    SurfaceRunoutY,
    ElementRadialDecenter,
    ElementTiltZ,
    RollX,
    RollY,
    RollRadial,
    RollRunoutX,
    RollRunoutY,
    RollRunoutRadial,
    BreakDecenterX,
    BreakDecenterY,
    BreakTiltX,
    BreakTiltY,
    BreakTiltZ,
    MechanicalPivot,
    RandomSeed,
    ParameterCompensator,
    InverseParameter,
    CoatingMultiplier,
    CoatingIndexOffset,
    CoatingExtinctionOffset
}

public enum ToleranceDistribution
{
    Normal,
    Uniform,
    Parabolic,
    UserDefined
}

public enum ToleranceCriterion
{
    RmsSpotRadius,
    RmsWavefront,
    Mtf,
    SystemMerit,
    RmsSpotX,
    RmsSpotY,
    RmsAngularRadius,
    RmsAngularX,
    RmsAngularY,
    Boresight
}

public enum ToleranceFieldMode { UserDefined, YSymmetric, XYSymmetric }
public sealed record ToleranceEvaluationSettingsDto(
    int Sampling = 3, ToleranceFieldMode Fields = ToleranceFieldMode.UserDefined,
    bool SeparateFields = false, int CheckSampling = 0);
public sealed record ToleranceSamplingCheckDto(
    int Sampling, int ComparisonSampling, double Nominal, double ComparisonNominal,
    double MaximumDeltaDifference, string WorstOperand, string WorstSide, int ChangedRanks,
    IReadOnlyList<ToleranceSamplingEndpointDto> Rows);
public sealed record ToleranceSamplingEndpointDto(
    string Operand, double Minus, double Plus, double ComparisonMinus, double ComparisonPlus, int Rank, int ComparisonRank);

public static class ToleranceCriteria
{
    public static bool IsCompensator(this ToleranceOperandKind kind) =>
        kind is ToleranceOperandKind.Compensator or ToleranceOperandKind.ParameterCompensator;
    public static bool IsGapCompensator(this ToleranceOperandDto row) =>
        row.Kind == ToleranceOperandKind.Compensator && row.ParameterIndex == 0;
    public static Core.Coatings.CoatingLayerParameter? CoatingParameter(this ToleranceOperandKind kind) => kind switch
    {
        ToleranceOperandKind.CoatingMultiplier => Core.Coatings.CoatingLayerParameter.Multiplier,
        ToleranceOperandKind.CoatingIndexOffset => Core.Coatings.CoatingLayerParameter.IndexOffset,
        ToleranceOperandKind.CoatingExtinctionOffset => Core.Coatings.CoatingLayerParameter.ExtinctionOffset,
        _ => null
    };

    public static bool UsesParameter(this ToleranceOperandKind kind) => kind.CoatingParameter().HasValue || kind is ToleranceOperandKind.AsphereCoefficient
        or ToleranceOperandKind.ParameterCompensator or ToleranceOperandKind.InverseParameter;
    public static bool HasExtendedParameter(this ToleranceOperandDto row) => row.Kind.CoatingParameter().HasValue || row.Kind is
        ToleranceOperandKind.ParameterCompensator or ToleranceOperandKind.InverseParameter
            || row.Kind == ToleranceOperandKind.Compensator && row.ParameterIndex != 0;

    public static IReadOnlyList<FieldRowDto> EvaluationFields(ToleranceFieldMode mode, double radius)
    {
        var xy = mode == ToleranceFieldMode.XYSymmetric;
        var points = new List<FieldRowDto>();
        void Add(double x, double y, double weight = 1) => points.Add(
            new(points.Count, $"F{points.Count + 1}", x, y, 0, 0, weight));
        Add(0, 0, xy ? 4 : 2);
        double[] factors = [0.7, -0.7, 1, -1];
        foreach (var factor in factors) Add(0, factor * radius);
        if (xy) foreach (var factor in factors) Add(factor * radius, 0);
        return points;
    }

    public static bool IsRms(this ToleranceCriterion value) => value is
        ToleranceCriterion.RmsSpotRadius or ToleranceCriterion.RmsSpotX or ToleranceCriterion.RmsSpotY
        or ToleranceCriterion.RmsWavefront or ToleranceCriterion.RmsAngularRadius
        or ToleranceCriterion.RmsAngularX or ToleranceCriterion.RmsAngularY;
    public static bool IsAngular(this ToleranceCriterion value) => value is
        ToleranceCriterion.RmsAngularRadius or ToleranceCriterion.RmsAngularX or ToleranceCriterion.RmsAngularY;
    public static string DisplayName(this ToleranceCriterion value) => value switch
    {
        ToleranceCriterion.RmsSpotRadius => "RMS 点列半径",
        ToleranceCriterion.RmsSpotX => "RMS 点列 X",
        ToleranceCriterion.RmsSpotY => "RMS 点列 Y",
        ToleranceCriterion.RmsWavefront => "RMS 波前",
        ToleranceCriterion.Mtf => "指定频率 MTF",
        ToleranceCriterion.SystemMerit => "系统评价函数",
        ToleranceCriterion.RmsAngularRadius => "RMS 角半径",
        ToleranceCriterion.RmsAngularX => "RMS 角度 X",
        ToleranceCriterion.RmsAngularY => "RMS 角度 Y",
        ToleranceCriterion.Boresight => "视轴误差",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
    public static string Unit(this ToleranceCriterion value) => value switch
    {
        ToleranceCriterion.RmsWavefront => "waves",
        ToleranceCriterion.Mtf or ToleranceCriterion.SystemMerit => "",
        ToleranceCriterion.Boresight => "rad",
        _ when value.IsAngular() => "cos",
        _ => "mm"
    };
}

public enum ToleranceMtfMethod { Fourier, Geometric }
public enum ToleranceMtfDirection { Average, Tangential, Sagittal, Minimum }
public enum ToleranceCompensationAlgorithm { DampedLeastSquares, CoordinatePatternSearch, OrthogonalDescent, ParaxialFocus }
public enum ToleranceCompensatorKind
{
    Thickness, DecenterX, DecenterY, TiltX, TiltY,
    ElementDecenterX, ElementDecenterY, ElementTiltX, ElementTiltY,
    Curvature, Conic, Parameter
}

public sealed record ToleranceFieldLimitDto(int FieldNumber, double Minimum);
public sealed record ToleranceMtfSettingsDto(
    double Frequency = 50, int Sampling = 1, int Wave = 0,
    ToleranceMtfMethod Method = ToleranceMtfMethod.Fourier,
    ToleranceMtfDirection Direction = ToleranceMtfDirection.Minimum,
    bool SeparateFields = true,
    IReadOnlyList<ToleranceFieldLimitDto>? FieldLimits = null);
public sealed record TolerancePivotDto(double X, double Y, double Z);
public sealed record ToleranceCompensatorDto(int SurfaceNumber,
    ToleranceCompensatorKind Kind, double Minimum, double Maximum, int EndSurfaceNumber = -1,
    TolerancePivotDto? Pivot = null, int Stage = 1, int Configuration = 0, int ParameterIndex = 0);
public sealed record ToleranceFieldValueDto(int FieldNumber, double Value, string Error = "");
public sealed record ToleranceCompensatorValueDto(string Name, double Nominal, double Value,
    double Minimum, double Maximum, int Stage = 1);
public enum ToleranceScriptActionKind { Perturb, Report, Header, Save }
public sealed record ToleranceScriptZernikeDto(int Term, int Field = 0, int Wave = 0, int Sampling = 0, int Terms = 0);
public sealed record ToleranceScriptActionDto(ToleranceScriptActionKind Kind,
    bool Before = false, ToleranceOperandDto? Operand = null, double StandardDeviations = 0,
    string Text = "", int OperandNumber = 0, ToleranceMeritTableDto? Table = null,
    int Width = 12, int Decimals = 6, bool Exponential = false, bool NoBreak = false,
    string File = "", bool Binary = false, bool Quiet = false, ToleranceMceAdjustmentDto? Mce = null,
    ToleranceScriptZernikeDto? Zernike = null);
public sealed record ToleranceStageObjectiveDto(int Stage, ToleranceCriterion Criterion, ToleranceMtfSettingsDto? MtfSettings = null,
    ToleranceMeritTableDto? MeritTable = null, int? Cycles = null, ToleranceCompensationAlgorithm? Algorithm = null,
    IReadOnlyList<ToleranceScriptActionDto>? Actions = null);
public sealed record ToleranceStageValueDto(int Stage, double Criterion, IReadOnlyList<ToleranceCompensatorValueDto> Compensators,
    IReadOnlyList<ToleranceConfigurationResultDto>? Configurations = null,
    ToleranceStageObjectiveDto? Objective = null, IReadOnlyList<ToleranceFieldValueDto>? Fields = null, string Error = "",
    string? MeritTableName = null, IReadOnlyList<ToleranceScriptOutput>? ScriptOutput = null);
public sealed record ToleranceFieldStatisticsDto(int FieldNumber, double Nominal,
    double Mean, double Minimum, double Percentile05, double? Limit, double? Yield,
    double Maximum = double.NaN, double Percentile95 = double.NaN);

public enum ToleranceAnalysisMode
{
    Sensitivity,
    InverseLimit,
    InverseIncrement,
    SkipSensitivity
}

public enum ToleranceInverseEndpointStatus
{
    UnchangedWithinTarget,
    Tightened,
    ZeroRange,
    UnsupportedPerturbation
}

public enum RadiusToleranceMode
{
    Fixed,
    Percent,
    Fringes
}

public sealed record ToleranceOperandDto(
    int Index,
    bool Enabled,
    ToleranceOperandKind Kind,
    int SurfaceNumber,
    double Minimum,
    double Maximum,
    ToleranceDistribution Distribution = ToleranceDistribution.Normal,
    string Comment = "",
    int EndSurfaceNumber = -1,
    int ParameterIndex = 0,
    double? TestWavelengthMicrometers = null,
    int MinimumZernikeTerm = 2,
    int MaximumZernikeTerm = 11,
    IsoSurfaceFormUnit IsoUnit = IsoSurfaceFormUnit.Nanometers,
    IsoSurfaceFormStatistics IsoStatistics = IsoSurfaceFormStatistics.AtMaximum,
    int NormalSigmaSpan = 2,
    bool FreezeSolve = false,
    UserDefinedDistribution? DistributionTable = null,
    MechanicalPivot MechanicalPivot = MechanicalPivot.FrontVertex,
    int? SamplingSeed = null,
    int SeedBlock = 0);

public sealed record ToleranceWizardSettingsDto(
    int StartSurface,
    int EndSurface,
    bool IncludeRadius,
    RadiusToleranceMode RadiusMode,
    double RadiusTolerance,
    bool IncludeThickness,
    double ThicknessTolerance,
    bool IncludeDecenter,
    double DecenterTolerance,
    bool IncludeTilt,
    double TiltToleranceDegrees,
    bool IncludeRefractiveIndex,
    double RefractiveIndexTolerance,
    bool IncludeAbbeNumber,
    double AbbeNumberTolerance,
    bool IncludeImageCompensator,
    double CompensatorMinimum,
    double CompensatorMaximum,
    ToleranceDistribution Distribution = ToleranceDistribution.Normal,
    bool ReplaceExisting = true,
    bool IncludeConic = false,
    double ConicTolerance = 0,
    bool UseElementGroups = false,
    bool IncludeAsphereCoefficients = false,
    double AsphereCoefficientTolerance = 0,
    bool IncludeFringeIrregularity = false,
    double FringeIrregularity = 0,
    double TestWavelengthMicrometers = 0.6328,
    ToleranceOperandKind? ZernikeIrregularityKind = null,
    double ZernikeIrregularity = 0,
    int MinimumZernikeTerm = 2,
    int MaximumZernikeTerm = 11);

public sealed record ToleranceValidationResultDto(
    bool IsValid,
    IReadOnlyList<string> Messages)
{
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public enum ToleranceCacheMode { RecomputeAll, RecomputeChanged, UsePolynomial }
public sealed record ToleranceCacheStatisticsDto(int Computed, int Reused, int Estimated);

public sealed record TolerancingRequestDto(
    int SurfaceNumber,
    double RadiusSigma,
    double ThicknessSigma,
    int Trials,
    int Seed,
    int CompensationIterations,
    IReadOnlyList<ToleranceOperandDto>? Operands = null,
    ToleranceCriterion Criterion = ToleranceCriterion.RmsSpotRadius,
    double YieldLimit = 0,
    int MaxDegreeOfParallelism = -1,
    ToleranceAnalysisMode Mode = ToleranceAnalysisMode.Sensitivity,
    double InverseValue = 0,
    ToleranceMtfSettingsDto? MtfSettings = null,
    ToleranceCompensationAlgorithm CompensationAlgorithm = ToleranceCompensationAlgorithm.DampedLeastSquares,
    IReadOnlyList<ToleranceCompensatorDto>? AdditionalCompensators = null,
    ToleranceConfigurationSettingsDto? ConfigurationSettings = null,
    IReadOnlyList<ToleranceStageObjectiveDto>? StageObjectives = null,
    ToleranceMeritTableDto? MeritTable = null,
    int PolynomialTerms = 0,
    ToleranceEvaluationSettingsDto? Evaluation = null,
    ToleranceCacheMode Cache = ToleranceCacheMode.RecomputeAll);

public sealed record TolerancingSensitivityRowDto(
    string Perturbation,
    string DeltaMerit,
    string NegativeMerit = "",
    string PositiveMerit = "",
    string WorstMerit = "",
    IReadOnlyList<ToleranceFieldValueDto>? NegativeFields = null,
    IReadOnlyList<ToleranceFieldValueDto>? PositiveFields = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? NegativeCompensators = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? PositiveCompensators = null,
    IReadOnlyList<ToleranceConfigurationResultDto>? NegativeConfigurations = null,
    IReadOnlyList<ToleranceConfigurationResultDto>? PositiveConfigurations = null,
    IReadOnlyList<ToleranceStageValueDto>? NegativeStages = null,
    IReadOnlyList<ToleranceStageValueDto>? PositiveStages = null,
    SensitivityPolynomial? Polynomial = null,
    int EvaluationOrder = 0);

public sealed record TolerancingTrialRowDto(
    int Trial,
    string Merit,
    string CompensatedMerit,
    string Degradation = "",
    IReadOnlyList<ToleranceFieldValueDto>? Fields = null,
    IReadOnlyList<ToleranceFieldValueDto>? UncompensatedFields = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? Compensators = null,
    bool? Passed = null,
    double? AcceptanceMargin = null,
    double? CriterionValue = null,
    IReadOnlyList<ToleranceStageValueDto>? Stages = null,
    IReadOnlyList<ToleranceConfigurationResultDto>? Configurations = null,
    IReadOnlyList<ToleranceConfigurationResultDto>? UncompensatedConfigurations = null,
    string Error = "");

public sealed record TolerancingStatisticsDto(
    string Nominal,
    string Mean,
    string StandardDeviation,
    string Minimum,
    string Maximum,
    string Percentile50,
    string Percentile90,
    string Percentile95,
    string Yield,
    string Percentile05 = "");

public sealed record TolerancingSensitivityStatisticsDto(
    string Nominal,
    string RssEstimatedChange,
    string EstimatedCriterion);

public sealed record TolerancingInverseEndpointDto(
    string OriginalTolerance,
    string AdjustedTolerance,
    string Criterion,
    ToleranceInverseEndpointStatus Status,
    int Iterations, int? LimitingConfiguration = null, int? LimitingField = null,
    double? AcceptanceMargin = null);

public sealed record TolerancingInverseRowDto(
    string Perturbation,
    TolerancingInverseEndpointDto Minimum,
    TolerancingInverseEndpointDto Maximum);

public sealed record TolerancingResultDto(
    string Summary,
    IReadOnlyList<TolerancingSensitivityRowDto> SensitivityRows,
    IReadOnlyList<TolerancingTrialRowDto> TrialRows,
    string Details,
    TolerancingStatisticsDto? Statistics = null,
    TolerancingSensitivityStatisticsDto? SensitivityStatistics = null,
    long SourceRevision = 0,
    IReadOnlyList<TolerancingInverseRowDto>? InverseRows = null,
    IReadOnlyList<ToleranceOperandDto>? AdjustedOperands = null,
    string InverseTarget = "",
    ToleranceMtfSettingsDto? MtfSettings = null,
    IReadOnlyList<ToleranceFieldValueDto>? NominalFields = null,
    IReadOnlyList<ToleranceFieldStatisticsDto>? FieldStatistics = null,
    IReadOnlyList<ToleranceCompensatorValueDto>? NominalCompensators = null,
    IReadOnlyList<ToleranceStageValueDto>? NominalStages = null,
    ToleranceSampleDto? WorstSample = null,
    IReadOnlyList<ToleranceConfigurationResultDto>? NominalConfigurations = null,
    IReadOnlyList<ToleranceConfigurationYieldDto>? ConfigurationYields = null,
    IReadOnlyList<ToleranceMceAdjustmentDto>? AdjustedMceRows = null,
    ToleranceSamplingCheckDto? SamplingCheck = null,
    ToleranceCacheStatisticsDto? CacheStatistics = null);

public sealed record MultiConfigurationNavigationDto(int Count, int ActiveIndex);
public sealed record MultiConfigurationThicknessRowDto(int SurfaceNumber, IReadOnlyList<double> Values);

public sealed record MultiConfigurationRowDto(
    int Index,
    string Name,
    bool Active,
    int SurfaceCount,
    string TotalTrack,
    string EffectiveFocalLength)
{
    public int Number => Index + 1;
}

public enum MultiConfigurationParameterKind
{
    Thickness,
    Curvature,
    Conic,
    SemiDiameter,
    ShapeCoefficient,
    GradientIndexCoefficient,
    ModelGlassCoefficient,
    Material,
    FieldX,
    FieldY,
    FieldWeight,
    Wavelength,
    WavelengthWeight,
    VignetteDecenterX,
    VignetteDecenterY,
    VignetteCompressionX,
    VignetteCompressionY,
    PrimaryWavelength,
    StopSurface,
    FieldDefinition,
    AfocalImageSpace,
    ObjectSpaceTelecentric,
    ApodizationType,
    ApodizationFactor,
    ApertureType,
    HideSurface,
    SkipRayDrawing,
    Temperature,
    Pressure,
    ChipZone,
    MechanicalSemiDiameter
}
public sealed record MultiConfigurationOperandRowDto(int Number, MultiConfigurationParameterKind Kind, int SurfaceNumber, IReadOnlyList<double> Values, IReadOnlyList<bool> Variables, IReadOnlyList<MultiConfigurationPickupDto?> Pickups, string? Parameter = null)
{
    public IReadOnlyList<string>? TextValues { get; init; }
    public int? ParameterNumber { get; init; }
    public bool IsExtraData { get; init; }
    public IReadOnlyList<string>? Units { get; init; }

    public bool CanPasteValuesFrom(MultiConfigurationOperandRowDto source) =>
        source.Kind == Kind && source.Parameter == Parameter &&
        (source.Units ?? []).SequenceEqual(Units ?? []) &&
        Pickups.All(pickup => pickup is null) &&
        (Kind == MultiConfigurationParameterKind.Material
            ? source.TextValues?.Count == Variables.Count
            : source.Values.Count == Variables.Count);
}
public sealed record MultiConfigurationPickupDto(int SourceRow, int SourceConfigurationIndex, double Scale = 1, double Offset = 0, bool Thermal = false);
public sealed record MultiConfigurationOperandBindingDto(MultiConfigurationParameterKind Kind, int SurfaceNumber, string? Parameter = null);

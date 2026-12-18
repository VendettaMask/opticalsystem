using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Core.NonSequential;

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

public sealed record NonSequentialWavelength(string Label, double Nanometers, double Weight, bool IsPrimary);

public sealed record NonSequentialTraceSettings(
    int LayoutRaysPerSource = 20,
    int AnalysisRaysPerSource = 10_000,
    int MaximumTotalSourceRays = 1_000_000,
    int MaximumSegmentsPerRay = 1_000,
    int MaximumActiveBranches = 1_000_000,
    double MinimumRelativeIntensity = 1e-9,
    int RandomSeed = 1,
    bool SplitFresnelRays = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool UsePolarization = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CoherentDetection = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaximumIntersectionsPerRay = null)
{
    public bool UseUnpolarizedFresnel { get; init; } = true;
    public bool ApplyBulkAbsorption { get; init; } = true;
    public bool TraceSurfaceScattering { get; init; } = true;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(SourceRayParameters), "source-ray")]
[JsonDerivedType(typeof(SourcePointParameters), "source-point")]
[JsonDerivedType(typeof(SourceRectangleParameters), "source-rectangle")]
[JsonDerivedType(typeof(SourceGaussianParameters), "source-gaussian")]
[JsonDerivedType(typeof(SourceEllipseParameters), "source-ellipse")]
[JsonDerivedType(typeof(SourceDiodeParameters), "source-diode")]
[JsonDerivedType(typeof(SourceFilamentParameters), "source-filament")]
[JsonDerivedType(typeof(SourceFileParameters), "source-file")]
[JsonDerivedType(typeof(SourceTwoAngleParameters), "source-two-angle")]
[JsonDerivedType(typeof(SourceRadialParameters), "source-radial")]
[JsonDerivedType(typeof(SourceVolumeRectangleParameters), "source-volume-rectangle")]
[JsonDerivedType(typeof(SourceVolumeEllipseParameters), "source-volume-ellipse")]
[JsonDerivedType(typeof(SourceVolumeCylinderParameters), "source-volume-cylinder")]
[JsonDerivedType(typeof(TorusSurfaceParameters), "torus-surface")]
[JsonDerivedType(typeof(FreeformZParameters), "freeform-z")]
[JsonDerivedType(typeof(SweptObjectParameters), "swept-object")]
[JsonDerivedType(typeof(ConeShellParameters), "cone-shell")]
[JsonDerivedType(typeof(MemsMirrorParameters), "mems-mirror")]
[JsonDerivedType(typeof(LensArrayParameters), "lens-array")]
[JsonDerivedType(typeof(BooleanSolidParameters), "boolean-solid")]
[JsonDerivedType(typeof(CylindricalSurfaceParameters), "cylindrical-sheet")]
[JsonDerivedType(typeof(RectangularLensletArrayParameters), "rectangular-lenslet-array")]
[JsonDerivedType(typeof(ConicSurfaceParameters), "conic-sheet")]
[JsonDerivedType(typeof(PlaneRectangleParameters), "plane-rectangle")]
[JsonDerivedType(typeof(SphereParameters), "sphere")]
[JsonDerivedType(typeof(CylinderParameters), "cylinder")]
[JsonDerivedType(typeof(BoxParameters), "box")]
[JsonDerivedType(typeof(StandardLensParameters), "standard-lens")]
[JsonDerivedType(typeof(MeshObjectParameters), "mesh")]
[JsonDerivedType(typeof(DetectorRectangleParameters), "detector-rectangle")]
[JsonDerivedType(typeof(DetectorVolumeParameters), "detector-volume")]
[JsonDerivedType(typeof(OpticalAssemblyParameters), "optical-assembly")]
[JsonDerivedType(typeof(NullObjectParameters), "null")]
public abstract record NonSequentialObjectParameters
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialSlideTransmission? Slide { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialMirrorSubstrate? MirrorSubstrate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialWaveplate? Waveplate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialGaussianScattering? GaussianScattering { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialAbgScattering? AbgScattering { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialImportanceSampling? ImportanceSampling { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExportAsTriangles { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialRuledGrating? Grating { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public virtual NonSequentialMeshCoatings? IdealCoatings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialLambertianSettings? LambertianSettings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialBulkScatter? BulkScatter { get; init; }
}

public sealed record ConeShellParameters(double Z1 = 0, double R1 = 1, double Z2 = 5, double R2 = 2,
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Reflective) : NonSequentialObjectParameters;

public sealed record NullObjectParameters : NonSequentialObjectParameters;
public sealed record NonSequentialWaveplate(string ExtraordinaryMaterial, Vector3D LocalAxis)
{
    public bool TraceReflections { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SplitEigenmodes { get; init; }
}

public abstract record SourceParameters(
    double PowerWatts,
    int WavelengthNumber,
    int LayoutRayCount,
    int AnalysisRayCount) : NonSequentialObjectParameters
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialSourcePhysics? Physics { get; init; }
}

public sealed record SourceRayParameters(
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    Vector3D? LocalOrigin = null,
    Vector3D? LocalDirection = null,
    int LayoutRayCount = 1,
    int AnalysisRayCount = 1) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    public Vector3D Origin => LocalOrigin ?? Vector3D.Zero;
    public Vector3D Direction => LocalDirection ?? new Vector3D(0, 0, 1);
}

public sealed record SourcePointParameters(
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    double ConeHalfAngleDegrees = 20,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PhotometricSourceDistribution? Photometry { get; init; }
}

public sealed record SourceRectangleParameters(
    double WidthMillimeters = 10,
    double HeightMillimeters = 10,
    double AngularHalfAngleDegrees = 20,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000,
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
    double WaistXMillimeters = 1,
    double WaistYMillimeters = 1,
    double DivergenceHalfAngleDegrees = 5,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceEllipseParameters(
    double WidthMillimeters = 10,
    double HeightMillimeters = 10,
    double AngularHalfAngleDegrees = 20,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000,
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
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HexagonalSourceArray? HexagonalArray { get; init; }
}

public sealed record SourceTwoAngleParameters(
    double WidthMillimeters = 10,
    double HeightMillimeters = 10,
    NonSequentialSourceApertureShape Shape = NonSequentialSourceApertureShape.Rectangle,
    double AngularHalfAngleXDegrees = 20,
    double AngularHalfAngleYDegrees = 10,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceRadialSample(double AngleDegrees, double RelativeIntensity);

public sealed record SourceRadialParameters(
    IReadOnlyList<SourceRadialSample>? Samples = null,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double XHalfWidth = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double YHalfWidth = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CubicAngularProfile = false) : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    private static readonly IReadOnlyList<SourceRadialSample> DefaultDistribution =
        Array.AsReadOnly(new[] { new SourceRadialSample(0, 1), new SourceRadialSample(30, 0) });
    private readonly IReadOnlyList<SourceRadialSample>? _samples = CopySamples(Samples);

    public IReadOnlyList<SourceRadialSample>? Samples
    {
        get => _samples;
        init => _samples = CopySamples(value);
    }

    [JsonIgnore]
    public IReadOnlyList<SourceRadialSample> Distribution => Samples ?? DefaultDistribution;

    private static IReadOnlyList<SourceRadialSample>? CopySamples(
        IReadOnlyList<SourceRadialSample>? samples) =>
        samples is null ? null : Array.AsReadOnly(samples.ToArray());
}

public sealed record SourceVolumeRectangleParameters(
    double WidthMillimeters = 10,
    double HeightMillimeters = 10,
    double DepthMillimeters = 10,
    double AngularHalfAngleDegrees = 20,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000,
    NonSequentialVolumeSourceAngularDistribution AngularDistribution = NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceVolumeEllipseParameters(
    double SemiAxisXMillimeters = 5,
    double SemiAxisYMillimeters = 5,
    double SemiAxisZMillimeters = 5,
    double AngularHalfAngleDegrees = 20,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000,
    NonSequentialVolumeSourceAngularDistribution AngularDistribution = NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record SourceVolumeCylinderParameters(
    double RadiusXMillimeters = 5,
    double RadiusYMillimeters = 5,
    double LengthMillimeters = 10,
    double AngularHalfAngleDegrees = 20,
    double PowerWatts = 1,
    int WavelengthNumber = 1,
    int LayoutRayCount = 20,
    int AnalysisRayCount = 10_000,
    NonSequentialVolumeSourceAngularDistribution AngularDistribution = NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SurfaceOnly = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FrontOrigin = false)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount);

public sealed record PlaneRectangleParameters(
    double WidthMillimeters = 20,
    double HeightMillimeters = 20,
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Reflective,
    string MaterialBefore = "Air",
    string MaterialAfter = "Air") : NonSequentialObjectParameters;

public sealed record SphereParameters(
    double RadiusMillimeters = 10,
    string Material = "N-BK7",
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Refractive) : NonSequentialObjectParameters;

public sealed record CylinderParameters(
    double RadiusMillimeters = 10,
    double LengthMillimeters = 20,
    string Material = "N-BK7",
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Refractive) : NonSequentialObjectParameters
{
    public CylinderEndPlanes? EndPlanes { get; init; }
}

public sealed record BoxParameters(
    double WidthMillimeters = 20,
    double HeightMillimeters = 20,
    double LengthMillimeters = 20,
    string Material = "N-BK7",
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Refractive) : NonSequentialObjectParameters
{
    // Imported rectangular optical volumes reference their front face.
    [JsonIgnore]
    public bool FrontReferenced => Gradient is not null || SpectralCoating is not null || BulkScatter?.WavelengthShift is not null;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialSpectralCoating? SpectralCoating { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialRadialGradient? Gradient { get; init; }
}

public sealed record StandardLensParameters(
    double FrontRadiusMillimeters = 50,
    double BackRadiusMillimeters = -50,
    double FrontConic = 0,
    double BackConic = 0,
    double CenterThicknessMillimeters = 5,
    double SemiDiameterMillimeters = 10,
    string Material = "N-BK7",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? FrontClearRadius = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? BackClearRadius = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ToroidalLensFootprint? Toroid = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FresnelLensProfile? Fresnel = null) : NonSequentialObjectParameters
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BackMechanicalRadius { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double InnerRadiusMillimeters { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? MaterialSourceId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialRadialGradient? Gradient { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialGradium? Gradium { get; init; }
    // Imported cylindrical blocks share the flat lens geometry but report the rim
    // as face zero. Never infer this provenance from fitted radii or object names.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CylinderBlockFaceNumbers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialLayeredCoating? LayeredCoating { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public NonSequentialSurfaceBehavior Behavior { get; init; }
}

public sealed record ToroidalLensFootprint(double XHalfWidth, double FrontRotationRadius, double BackRotationRadius);

public sealed record MeshObjectParameters(
    Guid MeshAssetId,
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Absorbing,
    string Material = "Air",
    bool TwoSided = true) : NonSequentialObjectParameters
{
    // Preserve the original mesh JSON member order and therefore legacy scene hashes.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public override NonSequentialMeshCoatings? IdealCoatings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialRadialGradient? Gradient { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialStepDisplay? StepDisplay { get; init; }
}

public sealed record DetectorRectangleParameters(
    double WidthMillimeters = 20,
    double HeightMillimeters = 20,
    int PixelsX = 100,
    int PixelsY = 100,
    bool FrontOnly = true,
    bool Absorb = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NonSequentialOpticalInterface? IncidentSurface = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NormalizeCoherentPower = false) : NonSequentialObjectParameters
{
    // NSC_DETE has a single native face 0. The computational plane still uses face 1.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NativeDetectorFaceZero { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public NonSequentialPolarDetector? Polar { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool UsePixelInterpolation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int PsfWavelengthNumber { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public NonSequentialDetectorMirroring Mirroring { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RecordColor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public NonSequentialSpectralRecording? SpectralRecording { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int PolarizationComponent { get; init; }
    public double AngularXMinDegrees { get; init; } = -90;
    public double AngularXMaxDegrees { get; init; } = 90;
    public double AngularYMinDegrees { get; init; } = -90;
    public double AngularYMaxDegrees { get; init; } = 90;
}

public sealed record NonSequentialObjectDefinition(
    Guid Id,
    string Name,
    NonSequentialObjectKind Kind,
    bool Enabled,
    bool Visible,
    CoordinateSystem LocalCoordinateSystem,
    Guid? ReferenceObjectId,
    Guid? ContainingObjectId,
    NonSequentialObjectParameters Parameters,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NonSequentialSurfaceBsdf? SurfaceBsdf = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DisplayOpacity { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DrawLocalAxes { get; init; }

    public static NonSequentialObjectDefinition Create(NonSequentialObjectKind kind, string? name = null, Guid? id = null) => new(
        id ?? Guid.NewGuid(),
        string.IsNullOrWhiteSpace(name) ? DefaultName(kind) : name.Trim(),
        kind,
        true,
        true,
        CoordinateSystem.Global,
        null,
        null,
        DefaultParameters(kind));

    public static NonSequentialObjectParameters DefaultParameters(NonSequentialObjectKind kind) => kind switch
    {
        NonSequentialObjectKind.SourceRay => new SourceRayParameters(),
        NonSequentialObjectKind.SourcePoint => new SourcePointParameters(),
        NonSequentialObjectKind.SourceRectangle => new SourceRectangleParameters(
            AngularHalfAngleDegrees: 0,
            AngularDistribution: NonSequentialSurfaceSourceAngularDistribution.VirtualPoint),
        NonSequentialObjectKind.SourceGaussian => new SourceGaussianParameters(),
        NonSequentialObjectKind.SourceEllipse => new SourceEllipseParameters(
            AngularHalfAngleDegrees: 0,
            AngularDistribution: NonSequentialSurfaceSourceAngularDistribution.VirtualPoint),
        NonSequentialObjectKind.SourceDiode => new SourceDiodeParameters(new(), new()),
        NonSequentialObjectKind.SourceFilament => new SourceFilamentParameters(),
        NonSequentialObjectKind.SourceFile => SourceFileParameters.Default(),
        NonSequentialObjectKind.SourceTwoAngle => new SourceTwoAngleParameters(),
        NonSequentialObjectKind.SourceRadial => new SourceRadialParameters(),
        NonSequentialObjectKind.SourceVolumeRectangle => new SourceVolumeRectangleParameters(
            AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere),
        NonSequentialObjectKind.SourceVolumeEllipse => new SourceVolumeEllipseParameters(
            AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere),
        NonSequentialObjectKind.SourceVolumeCylinder => new SourceVolumeCylinderParameters(
            AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere),
        NonSequentialObjectKind.TorusSurface => new TorusSurfaceParameters(),
        NonSequentialObjectKind.ConeShell => new ConeShellParameters(),
        NonSequentialObjectKind.MemsMirror => new MemsMirrorParameters(),
        NonSequentialObjectKind.ConicSurface => new ConicSurfaceParameters(),
        NonSequentialObjectKind.FreeformZ => new FreeformZParameters([new(0, 3), new(1, 4), new(2, 4), new(3, 3), new(4, 3)]),
        NonSequentialObjectKind.CylindricalSurface => new CylindricalSurfaceParameters(),
        NonSequentialObjectKind.RectangularLensletArray => new RectangularLensletArrayParameters(),
        NonSequentialObjectKind.PlaneRectangle => new PlaneRectangleParameters(),
        NonSequentialObjectKind.Sphere => new SphereParameters(),
        NonSequentialObjectKind.Cylinder => new CylinderParameters(),
        NonSequentialObjectKind.Box => new BoxParameters(),
        NonSequentialObjectKind.Null => new NullObjectParameters(),
        NonSequentialObjectKind.StandardLens => new StandardLensParameters(),
        NonSequentialObjectKind.Mesh => throw new InvalidOperationException("网格对象需要几何资产，请使用棱镜设计或导入 STL。"),
        NonSequentialObjectKind.DetectorRectangle => new DetectorRectangleParameters(),
        NonSequentialObjectKind.DetectorVolume => new DetectorVolumeParameters(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static string DefaultName(NonSequentialObjectKind kind) => kind switch
    {
        NonSequentialObjectKind.SourceRay => "单射线光源",
        NonSequentialObjectKind.SourcePoint => "点光源",
        NonSequentialObjectKind.SourceRectangle => "矩形光源",
        NonSequentialObjectKind.SourceGaussian => "高斯光源",
        NonSequentialObjectKind.SourceEllipse => "椭圆面光源",
        NonSequentialObjectKind.SourceDiode => "二极管阵列光源",
        NonSequentialObjectKind.SourceFilament => "螺旋灯丝光源",
        NonSequentialObjectKind.SourceFile => "文件光源",
        NonSequentialObjectKind.SourceTwoAngle => "双角度面光源",
        NonSequentialObjectKind.SourceRadial => "径向分布光源",
        NonSequentialObjectKind.SourceVolumeRectangle => "矩形体光源",
        NonSequentialObjectKind.SourceVolumeEllipse => "椭球体光源",
        NonSequentialObjectKind.SourceVolumeCylinder => "圆柱体光源",
        NonSequentialObjectKind.TorusSurface => "圆环面",
        NonSequentialObjectKind.FreeformZ => "旋转自由曲面",
        NonSequentialObjectKind.SweptObject => "扫掠体",
        NonSequentialObjectKind.ConeShell => "锥形薄壳",
        NonSequentialObjectKind.ConicSurface => "圆锥曲面",
        NonSequentialObjectKind.RectangularLensletArray => "矩形微透镜阵列",
        NonSequentialObjectKind.CylindricalSurface => "柱面薄壳",
        NonSequentialObjectKind.PlaneRectangle => "矩形平面",
        NonSequentialObjectKind.Sphere => "球体",
        NonSequentialObjectKind.Cylinder => "圆柱体",
        NonSequentialObjectKind.Box => "长方体",
        NonSequentialObjectKind.StandardLens => "标准镜片",
        NonSequentialObjectKind.OpticalAssembly => "复合光学组件",
        NonSequentialObjectKind.Mesh => "STL 网格",
        NonSequentialObjectKind.DetectorRectangle => "矩形探测器",
        NonSequentialObjectKind.DetectorVolume => "体素探测器",
        NonSequentialObjectKind.Null => "空物体",
        _ => kind.ToString()
    };
}

public sealed class NonSequentialDocument
{
    public const int MaximumObjectCount = 100_000;
    public const int MaximumWavelengthCount = 1_024;
    public const int MaximumAnalysisRaysPerSource = 10_000_000;
    public const int MaximumSegmentsPerRay = 100_000;
    public const int MaximumMeshAssetCount = 4_096;
    public const long MaximumMeshAssetBytes = 512L * 1024 * 1024;
    public const int MaximumDetectorDimension = 4_096;
    public const long MaximumDetectorPixels = 1_048_576;
    public const long MaximumTotalDetectorPixels = 4_194_304;
    public const long MaximumDetectorPixelWavelengths = 8_388_608;
    private const double MinimumOpenSourceAreaFraction = 0.01;
    private readonly List<NonSequentialWavelength> _wavelengths;
    private readonly List<NonSequentialObjectDefinition> _objects;
    private readonly List<NonSequentialMeshAsset> _meshAssets;
    private readonly IReadOnlyList<NonSequentialWavelength> _wavelengthsView;
    private readonly IReadOnlyList<NonSequentialObjectDefinition> _objectsView;
    private readonly IReadOnlyList<NonSequentialMeshAsset> _meshAssetsView;
    private Dictionary<Guid, NonSequentialObjectDefinition>? _objectLookup;
    private Dictionary<Guid, NonSequentialMeshAsset>? _meshAssetLookup;

    public NonSequentialDocument(
        string name,
        IReadOnlyList<NonSequentialWavelength> wavelengths,
        IReadOnlyList<NonSequentialObjectDefinition>? objects = null,
        string ambientMaterial = "Air",
        NonSequentialTraceSettings? traceSettings = null,
        IReadOnlyList<NonSequentialMeshAsset>? meshAssets = null,
        NonSequentialOrganization? organization = null,
        ZemaxNscSource? zemaxSource = null,
        IReadOnlyDictionary<string, Serialization.ComponentSnapshot>? materialSnapshots = null,
        NonSequentialTextConfigurations? textConfigurations = null,
        IReadOnlyList<NonSequentialWavelength>? inactiveSystemWavelengths = null,
        ZemaxNscOriginalDesign? originalDesign = null)
    {
        ZemaxSource = zemaxSource;
        OriginalDesign = originalDesign;
        TextConfigurations = textConfigurations?.Freeze();
        if (inactiveSystemWavelengths is { Count: > 0 })
        {
            if (inactiveSystemWavelengths.Count > MaximumWavelengthCount || inactiveSystemWavelengths.Any(w =>
                w is null || w.IsPrimary || string.IsNullOrWhiteSpace(w.Label) || !double.IsFinite(w.Nanometers) || !double.IsFinite(w.Weight)))
                throw new InvalidDataException("备用波长槽数据无效。");
            InactiveSystemWavelengths = Array.AsReadOnly(inactiveSystemWavelengths.ToArray());
        }
        _materialSnapshots = (materialSnapshots ?? new Dictionary<string, Serialization.ComponentSnapshot>())
            .ToDictionary(p => p.Key, p => CopyMaterial(p.Value), StringComparer.OrdinalIgnoreCase);
        if (_materialSnapshots.Count > 4096 || _materialSnapshots.Keys.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid non-sequential material bindings.");
        Name = string.IsNullOrWhiteSpace(name) ? "Non-Sequential Scene" : name.Trim();
        AmbientMaterial = string.IsNullOrWhiteSpace(ambientMaterial) ? "Air" : ambientMaterial.Trim();
        TraceSettings = traceSettings ?? new NonSequentialTraceSettings();
        _wavelengths = wavelengths?.ToList() ?? throw new ArgumentNullException(nameof(wavelengths));
        _objects = objects?.ToList() ?? new List<NonSequentialObjectDefinition>();
        _meshAssets = meshAssets?.ToList() ?? new List<NonSequentialMeshAsset>();
        _wavelengthsView = _wavelengths.AsReadOnly();
        _objectsView = _objects.AsReadOnly();
        _meshAssetsView = _meshAssets.AsReadOnly();
        Organization = (organization ?? NonSequentialOrganization.Empty).Freeze();
        Organization.Validate(_objects.Select(o => o.Id).ToHashSet());
        Validate();
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZemaxNscSource? ZemaxSource { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NonSequentialTextConfigurations? TextConfigurations { get; private set; }
    // Import provenance only. Reserved WAVM rows never participate in emission or detector binning.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NonSequentialWavelength>? InactiveSystemWavelengths { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZemaxNscOriginalDesign? OriginalDesign { get; }

    public void SelectTextConfiguration(int index)
    {
        var table = TextConfigurations ?? throw new InvalidOperationException("当前非序列场景没有文本配置。");
        if (index < 0 || index >= table.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (index == table.ActiveIndex) return;
        var next = table.Rows.Select(row => row.Apply(FindObject(row.ObjectId), index)).ToArray();
        TextConfigurations = table with { ActiveIndex = index };
        try { ReplaceObjects(next); }
        catch { TextConfigurations = table; throw; }
    }
    private readonly IReadOnlyDictionary<string, Serialization.ComponentSnapshot> _materialSnapshots;
    public IReadOnlyDictionary<string, Serialization.ComponentSnapshot> MaterialSnapshots =>
        _materialSnapshots.ToDictionary(p => p.Key, p => CopyMaterial(p.Value), StringComparer.OrdinalIgnoreCase);
    private static Serialization.ComponentSnapshot CopyMaterial(Serialization.ComponentSnapshot value) => new(
        value.Kind, new(value.Numbers), new(value.Text), value.Children?.ToDictionary(p => p.Key, p => CopyMaterial(p.Value)));
    internal Materials.MaterialRegistry ResolveMaterials(Materials.MaterialRegistry materials)
    {
        if (_materialSnapshots.Count == 0) return materials;
        var resolved = materials.Clone();
        foreach (var entry in _materialSnapshots)
            resolved.Register(entry.Key, Serialization.ComponentSnapshotFactory.ToMaterial(entry.Value, entry.Key, resolved));
        return resolved;
    }
    public string Name { get; set; }
    public string AmbientMaterial { get; set; }
    public NonSequentialTraceSettings TraceSettings { get; set; }
    public IReadOnlyList<NonSequentialWavelength> Wavelengths => _wavelengthsView;
    public IReadOnlyList<NonSequentialObjectDefinition> Objects => _objectsView;
    public IReadOnlyList<NonSequentialMeshAsset> MeshAssets => _meshAssetsView;
    public NonSequentialOrganization Organization { get; private set; }

    public void ReplaceOrganization(NonSequentialOrganization organization)
    {
        ArgumentNullException.ThrowIfNull(organization);
        organization.Validate(_objects.Select(o => o.Id).ToHashSet());
        Organization = organization.Freeze();
    }

    public static NonSequentialDocument CreateDefault(string name, IEnumerable<NonSequentialWavelength> wavelengths) =>
        new(name, wavelengths.ToArray());

    public NonSequentialDocument Clone() => new(
        Name,
        _wavelengths.ToArray(),
        _objects.ToArray(),
        AmbientMaterial,
        TraceSettings,
        _meshAssets.ToArray(),
        Organization, ZemaxSource, _materialSnapshots, TextConfigurations, InactiveSystemWavelengths, OriginalDesign);

    public string ResolveLensMaterial(StandardLensParameters lens)
    {
        var steps = 0;
        while (lens.MaterialSourceId is { } id)
        {
            if ((steps & 31) == 0) Services.ComputationCancellation.ThrowIfCancellationRequested();
            if (++steps > MaximumObjectCount || FindObject(id).Parameters is not StandardLensParameters next)
                throw new InvalidDataException("透镜材料引用无效。");
            lens = next;
        }
        return lens.Material;
    }

    public NonSequentialMeshAsset FindMeshAsset(Guid id) =>
        MeshAssetLookup.TryGetValue(id, out var asset)
            ? asset
            : throw new KeyNotFoundException($"Non-sequential mesh asset '{id}' was not found.");

    public bool TryFindObject(Guid id, out NonSequentialObjectDefinition item) =>
        ObjectLookup.TryGetValue(id, out item!);

    public NonSequentialObjectDefinition FindObject(Guid id) =>
        ObjectLookup.TryGetValue(id, out var item)
            ? item
            : throw new KeyNotFoundException($"Non-sequential object '{id}' was not found.");

    public Guid AddMeshAsset(NonSequentialMeshAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var duplicate = _meshAssets.FirstOrDefault(item =>
            item.Sha256.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase));
        if (duplicate is not null)
        {
            return duplicate.Id;
        }

        _meshAssets.Add(asset);
        try
        {
            ValidateMeshAssets(requireGeometry: true);
            InvalidateMeshAssetLookup();
            return asset.Id;
        }
        catch
        {
            _meshAssets.Remove(asset);
            InvalidateMeshAssetLookup();
            throw;
        }
    }

    public void AttachMeshAssetData(Guid id, byte[] canonicalData)
    {
        ArgumentNullException.ThrowIfNull(canonicalData);
        var index = _meshAssets.FindIndex(item => item.Id == id);
        if (index < 0)
        {
            throw new InvalidDataException($"STAROPT 引用了不存在的网格资产“{id}”。");
        }

        _meshAssets[index] = _meshAssets[index].AttachCanonicalData(canonicalData);
        InvalidateMeshAssetLookup();
    }

    public void RemoveUnusedMeshAssets()
    {
        var used = _objects
            .Select(item => item.Parameters)
            .OfType<MeshObjectParameters>()
            .Select(item => item.MeshAssetId)
            .ToHashSet();
        _meshAssets.RemoveAll(asset => !used.Contains(asset.Id));
        InvalidateMeshAssetLookup();
    }

    public void ReplaceWavelengths(IEnumerable<NonSequentialWavelength> wavelengths)
    {
        var replacement = wavelengths?.ToList() ?? throw new ArgumentNullException(nameof(wavelengths));
        var previous = _wavelengths.ToArray();
        _wavelengths.Clear();
        _wavelengths.AddRange(replacement);
        try { Validate(); }
        catch
        {
            _wavelengths.Clear();
            _wavelengths.AddRange(previous);
            throw;
        }
    }

    public void Insert(int index, NonSequentialObjectDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var insertionIndex = Math.Clamp(index, 0, _objects.Count);
        _objects.Insert(insertionIndex, item);
        try { Validate(); }
        catch
        {
            _objects.RemoveAt(insertionIndex);
            InvalidateObjectLookup();
            throw;
        }
    }

    public IEnumerable<NonSequentialObjectDefinition> CoincidentSphericalSheets(Guid id)
    {
        var body = FindObject(id);
        if (body.Parameters is not SphereParameters sphere) yield break;
        var center = body.LocalCoordinateSystem.Origin;
        var tolerance = 64 * Math.ScaleB(1d, -52) * sphere.RadiusMillimeters;
        foreach (var item in _objects)
        {
            if (item.ReferenceObjectId != body.ReferenceObjectId ||
                item.Parameters is not ConicSurfaceParameters { Conic: 0 } sheet ||
                Math.Abs(sheet.Radius) != sphere.RadiusMillimeters) continue;
            var sheetCenter = item.LocalCoordinateSystem.ToGlobalPoint(new(0, 0, sheet.Radius));
            if ((sheetCenter - center).Length <= tolerance) yield return item;
        }
    }

    public void ReplaceWithCoincidentSheets(NonSequentialObjectDefinition replacement)
    {
        var original = FindObject(replacement.Id);
        if (original.Parameters is not SphereParameters sphere || replacement.Parameters is not SphereParameters updated ||
            sphere.RadiusMillimeters != updated.RadiusMillimeters || original.ReferenceObjectId != replacement.ReferenceObjectId)
            throw new InvalidDataException("联动平移时请保持球体半径和参考对象不变。");
        var offset = replacement.LocalCoordinateSystem.Origin - original.LocalCoordinateSystem.Origin;
        var changes = new List<NonSequentialObjectDefinition> { replacement };
        foreach (var sheet in CoincidentSphericalSheets(original.Id))
        {
            var frame = sheet.LocalCoordinateSystem;
            changes.Add(sheet with { LocalCoordinateSystem = frame with { Origin = frame.Origin + offset } });
        }
        if (changes.Count == 1) throw new InvalidDataException("没有可联动的重合球面。");
        ReplaceObjects(changes);
    }

    public void Replace(Guid id, NonSequentialObjectDefinition replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        var index = IndexOf(id);
        var previous = _objects[index];
        if (replacement.Id != id)
        {
            throw new ArgumentException("The replacement object must preserve its stable id.", nameof(replacement));
        }

        var table = TextConfigurations;
        TextConfigurations = table?.Update([replacement]);
        _objects[index] = replacement;
        try
        {
            Validate();
            RemoveUnusedMeshAssets();
        }
        catch
        {
            TextConfigurations = table;
            _objects[index] = previous;
            InvalidateObjectLookup();
            throw;
        }
    }

    public void Remove(Guid id)
    {
        var dependent = _objects.FirstOrDefault(item => item.ReferenceObjectId == id || item.ContainingObjectId == id
            || item.Parameters.ImportanceSampling?.Targets.Any(t => t.ObjectId == id) == true
            || item.Parameters is LensArrayParameters a && a.TemplateId == id
            || item.Parameters is SweptObjectParameters sweep && sweep.ParentId == id
            || item.Parameters is BooleanSolidParameters b && b.ParentIds.Contains(id)
            || item.Parameters is StandardLensParameters l && l.MaterialSourceId == id);
        if (dependent is not null)
        {
            throw new InvalidOperationException($"对象“{dependent.Name}”仍引用或包含于待删除对象，不能删除。");
        }

        _objects.RemoveAt(IndexOf(id));
        TextConfigurations = TextConfigurations?.Without(new HashSet<Guid> { id });
        Organization = Organization.Without(id).Freeze();
        RemoveUnusedMeshAssets();
        InvalidateObjectLookup();
    }

    public void ReplaceObjects(IReadOnlyList<NonSequentialObjectDefinition> replacements)
    {
        if (replacements.Select(o => o.Id).Distinct().Count() != replacements.Count)
            throw new ArgumentException("Duplicate object updates.", nameof(replacements));
        var byId = _objects.Select((o, index) => (o.Id, index)).ToDictionary(o => o.Id, o => o.index);
        var indices = replacements.Select(o => byId.TryGetValue(o.Id, out var index) ? index
            : throw new KeyNotFoundException($"Non-sequential object '{o.Id}' was not found.")).ToArray();
        var previous = indices.Select(i => _objects[i]).ToArray();
        var table = TextConfigurations;
        TextConfigurations = table?.Update(replacements);
        for (var i = 0; i < indices.Length; i++) _objects[indices[i]] = replacements[i];
        try { Validate(); RemoveUnusedMeshAssets(); }
        catch
        {
            TextConfigurations = table;
            for (var i = 0; i < indices.Length; i++) _objects[indices[i]] = previous[i];
            InvalidateObjectLookup();
            throw;
        }
    }

    public void RemoveObjects(IReadOnlySet<Guid> ids)
    {
        foreach (var id in ids) _ = IndexOf(id);
        var dependent = _objects.FirstOrDefault(o => !ids.Contains(o.Id)
            && (o.ReferenceObjectId is { } reference && ids.Contains(reference)
                || o.ContainingObjectId is { } container && ids.Contains(container)
                || o.Parameters.ImportanceSampling?.Targets.Any(t => ids.Contains(t.ObjectId)) == true
                || o.Parameters is LensArrayParameters array && ids.Contains(array.TemplateId)
                || o.Parameters is SweptObjectParameters sweep && ids.Contains(sweep.ParentId)
                || o.Parameters is BooleanSolidParameters solid && solid.ParentIds.Any(ids.Contains)
                || o.Parameters is StandardLensParameters l && l.MaterialSourceId is { } materialId && ids.Contains(materialId)));
        if (dependent is not null) throw new InvalidOperationException($"对象“{dependent.Name}”仍引用所选对象。");
        _objects.RemoveAll(o => ids.Contains(o.Id));
        TextConfigurations = TextConfigurations?.Without(ids);
        Organization = new NonSequentialOrganization(
            Organization.Folders.Select(f => f with { ObjectIds = f.ObjectIds.Where(id => !ids.Contains(id)).ToArray() }).ToArray(),
            Organization.SelectionSets.Select(s => s with { ObjectIds = s.ObjectIds.Where(id => !ids.Contains(id)).ToArray() }).ToArray()).Freeze();
        RemoveUnusedMeshAssets(); InvalidateObjectLookup();
    }

    public void Move(Guid id, int destinationIndex)
    {
        var sourceIndex = IndexOf(id);
        var item = _objects[sourceIndex];
        _objects.RemoveAt(sourceIndex);
        var targetIndex = Math.Clamp(destinationIndex, 0, _objects.Count);
        _objects.Insert(targetIndex, item);
        InvalidateObjectLookup();
        try { Validate(); }
        catch
        {
            _objects.RemoveAt(targetIndex); _objects.Insert(sourceIndex, item); InvalidateObjectLookup(); throw;
        }
    }

    public Vector3D ToWorldPoint(Guid objectId, Vector3D localPoint)
    {
        var item = Find(objectId);
        for (var depth = 0; depth < _objects.Count; depth++)
        {
            localPoint = item.LocalCoordinateSystem.ToGlobalPoint(localPoint);
            if (item.ReferenceObjectId is not Guid parent) return localPoint;
            item = Find(parent);
        }
        throw new InvalidDataException("非序列对象参考关系形成循环。");
    }

    public Vector3D ToWorldDirection(Guid objectId, Vector3D localDirection)
    {
        var item = Find(objectId);
        for (var depth = 0; depth < _objects.Count; depth++)
        {
            localDirection = item.LocalCoordinateSystem.ToGlobalDirection(localDirection);
            if (item.ReferenceObjectId is not Guid parent) return localDirection;
            item = Find(parent);
        }
        throw new InvalidDataException("非序列对象参考关系形成循环。");
    }

    public Vector3D ToLocalPoint(Guid objectId, Vector3D worldPoint)
    {
        var item = Find(objectId);
        if (item.ReferenceObjectId is not Guid reference) return item.LocalCoordinateSystem.ToLocalPoint(worldPoint);
        var parent = Find(reference);
        if (parent.ReferenceObjectId is null)
            return item.LocalCoordinateSystem.ToLocalPoint(parent.LocalCoordinateSystem.ToLocalPoint(worldPoint));
        var chain = ReferenceChain(item);
        var point = worldPoint;
        for (var index = chain.Count - 1; index >= 0; index--)
        {
            point = chain[index].LocalCoordinateSystem.ToLocalPoint(point);
        }

        return point;
    }

    public Vector3D ToLocalDirection(Guid objectId, Vector3D worldDirection)
    {
        var item = Find(objectId);
        if (item.ReferenceObjectId is not Guid reference) return item.LocalCoordinateSystem.ToLocalDirection(worldDirection);
        var parent = Find(reference);
        if (parent.ReferenceObjectId is null)
            return item.LocalCoordinateSystem.ToLocalDirection(parent.LocalCoordinateSystem.ToLocalDirection(worldDirection));
        var chain = ReferenceChain(item);
        var direction = worldDirection;
        for (var index = chain.Count - 1; index >= 0; index--)
        {
            direction = chain[index].LocalCoordinateSystem.ToLocalDirection(direction);
        }

        return direction;
    }

    public void RequireTraceableScene()
    {
        if (ZemaxSource is { } source)
            throw new NotSupportedException($"此文件暂不支持完整追迹。{source.Blockers[0].Message}");
    }

    public void Validate()
    {
        if (_objects.Sum(o => (long)(o.SurfaceBsdf?.MeasuredData?.PayloadPointCount ?? 0)) > Scattering.MeasuredBsdfData.MaximumDocumentPoints)
            throw new InvalidDataException("工程的实测 BSDF 节点总数超过 262144。");
        if (_wavelengths.Count == 0 || _wavelengths.Count > MaximumWavelengthCount)
        {
            throw new InvalidDataException("非序列波长表必须包含 1 到 1024 个波长。");
        }

        if (_wavelengths.Count(item => item.IsPrimary) != 1 || _wavelengths.Any(item =>
            string.IsNullOrWhiteSpace(item.Label) || !double.IsFinite(item.Nanometers) || item.Nanometers <= 0
            || !double.IsFinite(item.Weight) || item.Weight < 0))
        {
            throw new InvalidDataException("非序列波长表无效，必须有且仅有一个主波长且数值有限。");
        }

        if (_objects.Count > MaximumObjectCount)
        {
            throw new InvalidDataException("非序列对象数量超过 100000 个上限。");
        }
        if (_objects.Sum(o => o.Parameters switch
        {
            MemsMirrorParameters m => (long)m.Columns * m.Rows,
            LensArrayParameters a => (long)a.CountX * a.CountY * a.CountZ,
            _ => 1L
        }) > MaximumObjectCount)
            throw new InvalidDataException("参数化几何的总实例数超过 100000 个上限。");

        var byId = new Dictionary<Guid, NonSequentialObjectDefinition>(_objects.Count);
        foreach (var item in _objects)
        {
            if (item.Id == Guid.Empty || !byId.TryAdd(item.Id, item))
            {
                throw new InvalidDataException("非序列对象必须具有非空且唯一的稳定 ID。");
            }
        }

        if (byId.Count != _objects.Count)
        {
            throw new InvalidDataException("非序列对象必须具有非空且唯一的稳定 ID。");
        }

        if (ZemaxSource is not null && TextConfigurations is not null)
            throw new InvalidDataException("无法将未解算的源文件与可执行的非序列配置混用。");
        TextConfigurations?.Validate(byId);
        ValidateMeshAssets(requireGeometry: false);
        var meshAssetsById = _meshAssets.ToDictionary(item => item.Id);
        // Validation may resolve live template geometry. Never read the lookup from
        // before an Insert/Replace while checking the candidate object graph.
        _objectLookup = byId;
        _meshAssetLookup = meshAssetsById;
        var positions = _objects.Any(o => o.Parameters is BooleanSolidParameters or StandardLensParameters { MaterialSourceId: not null })
            ? _objects.Select((o, i) => (o.Id, i)).ToDictionary(o => o.Id, o => o.i) : null;
        foreach (var item in _objects)
        {
            ValidateObject(item, byId, meshAssetsById);
            if (item.Parameters is BooleanSolidParameters boolean) boolean.Validate(item, byId, positions!, meshAssetsById);
            if (item.Parameters is StandardLensParameters { MaterialSourceId: { } materialId } linked)
            {
                if (!positions!.TryGetValue(materialId, out var sourceIndex) || sourceIndex >= positions[item.Id]
                    || byId[materialId].Parameters is not StandardLensParameters { Behavior: NonSequentialSurfaceBehavior.Refractive, Gradient: null }
                    || linked.Behavior != NonSequentialSurfaceBehavior.Refractive)
                    throw new InvalidDataException("材料引用需要此前定义的折射透镜，引用对象与目标均须保留折射交互。");
            }
        }
        var assemblies = _objects.Select(o => o.Parameters).OfType<OpticalAssemblyParameters>().ToArray();
        if (assemblies.Any(g => !g.Ambient.Name.Equals(AmbientMaterial, StringComparison.OrdinalIgnoreCase))
            || assemblies.Skip(1).Any(g => NonSequentialOpticalInterface.Identity(g.Interfaces[0].MaterialBefore) != NonSequentialOpticalInterface.Identity(assemblies[0].Interfaces[0].MaterialBefore)))
            throw new InvalidDataException("复合光学组件的完整外部介质必须与场景一致。");
        var ports = _objects.Select(o => o.Parameters).OfType<DetectorRectangleParameters>().Where(d => d.IncidentSurface is not null).Select(d => d.IncidentSurface!).ToArray();
        if (assemblies.Sum(g => g.Interfaces.Sum(f => (long)f.PayloadEntries)) + ports.Sum(f => (long)f.PayloadEntries) > 524288
            || assemblies.Sum(g => g.Interfaces.Sum(f => f.PayloadCharacters)) + ports.Sum(f => f.PayloadCharacters) > 32 * 1024 * 1024)
            throw new InvalidDataException("非序列场景的光学组件载荷超出预算。");
        ValidateAcyclicLinks(byId, item => item.ReferenceObjectId, "参考");
        ValidateAcyclicLinks(byId, item => item.ContainingObjectId, "包含");

        var totalDetectorPixels = _objects
            .Where(item => item.Enabled)
            .Select(item => item.Parameters)
            .Sum(detector => detector switch
            {
                DetectorRectangleParameters p => checked((long)p.PixelsX * p.PixelsY),
                DetectorVolumeParameters p => p.Count,
                _ => 0L
            });
        if (totalDetectorPixels > MaximumTotalDetectorPixels)
        {
            throw new InvalidDataException(
                $"启用探测器的总像素数不能超过 {MaximumTotalDetectorPixels:N0}。");
        }
        var detectorPixelWavelengths = checked(totalDetectorPixels * _wavelengths.Count);
        if (detectorPixelWavelengths > MaximumDetectorPixelWavelengths)
        {
            throw new InvalidDataException(
                $"启用探测器的像素-波长总预算不能超过 {MaximumDetectorPixelWavelengths:N0}。");
        }

        ValidateTraceSettings(TraceSettings);
        OriginalDesign?.ValidateTransport(TraceSettings);
        NonSequentialDocumentTracer.ValidateGradientScene(this);
        NonSequentialFieldBudget.Validate(this);
        _objectLookup = byId;
        _meshAssetLookup = meshAssetsById;
    }

    private void ValidateObject(
        NonSequentialObjectDefinition item,
        IReadOnlyDictionary<Guid, NonSequentialObjectDefinition> objectsById,
        IReadOnlyDictionary<Guid, NonSequentialMeshAsset> meshAssetsById)
    {
        if (string.IsNullOrWhiteSpace(item.Name) || item.Parameters is null || !Enum.IsDefined(item.Kind)
            || item.ReferenceObjectId == item.Id || item.ContainingObjectId == item.Id
            || item.ReferenceObjectId is Guid reference && !objectsById.ContainsKey(reference)
            || item.ContainingObjectId is Guid container && !objectsById.ContainsKey(container))
        {
            throw new InvalidDataException($"非序列对象“{item.Name}”的公共数据或引用无效。");
        }

        if (item.DisplayOpacity is double opacity && (!double.IsFinite(opacity) || opacity is < 0 or > 1))
            throw new InvalidDataException("非序列对象的不透明度无效。");
        var coordinate = item.LocalCoordinateSystem;
        RequireFinite(coordinate.Origin.X, coordinate.Origin.Y, coordinate.Origin.Z,
            coordinate.RotationXDegrees, coordinate.RotationYDegrees, coordinate.RotationZDegrees);
        if (!ParametersMatch(item.Kind, item.Parameters))
        {
            throw new InvalidDataException($"非序列对象“{item.Name}”的类型与参数不匹配。");
        }

        ValidateParameters(item.Name, item.Parameters, meshAssetsById);
        if (item.Parameters is MeshObjectParameters { StepDisplay: { } cad } part)
        {
            if (item.SurfaceBsdf is not null || item.ContainingObjectId is not null)
                throw new InvalidDataException(NonSequentialStepDisplay.InvalidSource);
            if (item.Enabled) cad.RequireOpticalAsset(meshAssetsById[part.MeshAssetId]);
        }
        if (item.Parameters.MirrorSubstrate is not null
            && NonSequentialDocumentTracer.Behavior(item) != NonSequentialSurfaceBehavior.Reflective)
            throw new InvalidDataException("复折射率镜面基底只能用于反射对象。");
        if (item.Parameters is OpticalAssemblyParameters && (item.SurfaceBsdf is not null || item.ContainingObjectId is not null))
            throw new InvalidDataException("复合光学组件使用逐面光学属性，不接受对象级 BSDF 或包含介质覆盖。");
        item.SurfaceBsdf?.Validate(item.Parameters);
        if (item.Parameters is SweptObjectParameters sweep)
        {
            if (!objectsById.TryGetValue(sweep.ParentId, out var parent) || IndexOf(parent.Id) >= IndexOf(item.Id))
                throw new InvalidDataException("扫掠体需要在其前方的父对象。");
            sweep.Validate(parent);
        }
        item.Parameters.ImportanceSampling?.Validate(item, objectsById);
        if (item.Parameters is MemsMirrorParameters && (item.Parameters.Waveplate is not null || item.Parameters.Grating is not null
            || item.Parameters.GaussianScattering is not null || item.Parameters.BulkScatter is not null))
            throw new NotSupportedException("MEMS 微镜的相位、波片和散射组合尚未接通。");
        if (item.Parameters is LensArrayParameters array)
        {
            if (objectsById.TryGetValue(array.TemplateId, out var candidate) && candidate.Parameters is BooleanSolidParameters
                && IndexOf(candidate.Id) >= IndexOf(item.Id))
                throw new InvalidDataException("布尔阵列模板必须位于阵列之前。");
            array.Validate(this, objectsById);
            if (item.Id == array.TemplateId || item.ContainingObjectId is not null || item.SurfaceBsdf is not null
                || item.Parameters.Waveplate is not null || item.Parameters.Grating is not null || item.Parameters.BulkScatter is not null
                || item.Parameters.GaussianScattering is not null || item.Parameters.LambertianSettings is not null)
                throw new NotSupportedException("透镜阵列的对象级相位、散射或嵌套属性尚未接通。");
        }
        if (item.Parameters is StandardLensParameters { Gradium: { } axial } axialLens)
            axial.Validate(item, axialLens);
        if (item.Parameters is StandardLensParameters { Gradient: { } gradient } lensWithGradient)
            gradient.Validate(item, lensWithGradient);
        if (item.Parameters is BoxParameters { Gradient: { } radial } box)
            radial.Validate(item, box);
        if (item.Parameters is MeshObjectParameters { Gradient: { } polygonGradient } volume)
            polygonGradient.Validate(item, volume, meshAssetsById[volume.MeshAssetId]);
        if (item.Parameters is StandardLensParameters { LayeredCoating: { } film } coated)
            film.Validate(coated);
        item.Parameters.Slide?.Validate(item);
        item.Parameters.GaussianScattering?.Validate(item, TraceSettings, meshAssetsById);
        item.Parameters.AbgScattering?.Validate(item, TraceSettings, NonSequentialFieldBudget.HasPsf(this));
        item.Parameters.Grating?.Validate(item);
        item.Parameters.LambertianSettings?.Validate(item, TraceSettings, meshAssetsById, NonSequentialFieldBudget.HasPsf(this));
        if (item.Parameters is BooleanSolidParameters boolean)
            foreach (var id in boolean.ParentIds)
                if (objectsById.TryGetValue(id, out var parent))
                    parent.Parameters.LambertianSettings?.ValidateTransport(TraceSettings,
                        NonSequentialFieldBudget.HasPsf(this), item.Enabled);
        item.Parameters.BulkScatter?.Validate(item);
        item.Parameters.BulkScatter?.WavelengthShift?.Validate(Wavelengths);
        if (item.Parameters is DetectorRectangleParameters colorDetector) colorDetector.SpectralRecording?.Validate(colorDetector);
        if (item.Parameters is SourceParameters { Physics: { } sourcePhysics } && !Enum.IsDefined(sourcePhysics.BulkScatterMode))
            throw new InvalidDataException("光源的体散射次数设置无效。");
        if (item.Parameters is BoxParameters { SpectralCoating: { } table } block)
            table.Validate(block, Wavelengths);
        if (item.Parameters is StandardLensParameters lens) item.Parameters.IdealCoatings?.ValidateLens(lens);
        else if (item.Parameters is OpticalAssemblyParameters { IdealCoatings: { } coatings } assembly)
        {
            if (coatings.Faces.Any(f => f.FaceNumber > assembly.Interfaces.Count
                || assembly.Interfaces[f.FaceNumber - 1].Film is not Coatings.NoneCoatingModel))
                throw new InvalidDataException("复合镜组理想膜需要真实存在且未叠加其他膜层的界面。");
        }
        else if (item.Parameters.IdealCoatings is not null && item.Parameters is not (MeshObjectParameters or RectangularLensletArrayParameters or BoxParameters { Gradient: not null }))
            throw new NotSupportedException("逐面理想膜目前支持透镜与显式网格。");
    }

    private static void ValidateAcyclicLinks(
        IReadOnlyDictionary<Guid, NonSequentialObjectDefinition> objectsById,
        Func<NonSequentialObjectDefinition, Guid?> nextIdSelector,
        string relationshipName)
    {
        var states = new Dictionary<Guid, byte>(objectsById.Count);
        foreach (var start in objectsById.Values)
        {
            if (states.TryGetValue(start.Id, out var startState) && startState == 2)
            {
                continue;
            }

            var path = new List<Guid>();
            var current = start;
            while (true)
            {
                if (states.TryGetValue(current.Id, out var state))
                {
                    if (state == 1)
                    {
                        throw new InvalidDataException($"非序列对象{relationshipName}关系形成循环。");
                    }
                    break;
                }

                states[current.Id] = 1;
                path.Add(current.Id);
                if (nextIdSelector(current) is not Guid nextId)
                {
                    break;
                }

                current = objectsById[nextId];
            }

            foreach (var id in path)
            {
                states[id] = 2;
            }
        }
    }

    private static bool ParametersMatch(NonSequentialObjectKind kind, NonSequentialObjectParameters parameters) =>
        (kind, parameters) switch
        {
            (NonSequentialObjectKind.SourceRay, SourceRayParameters) => true,
            (NonSequentialObjectKind.SourcePoint, SourcePointParameters) => true,
            (NonSequentialObjectKind.SourceRectangle, SourceRectangleParameters) => true,
            (NonSequentialObjectKind.SourceGaussian, SourceGaussianParameters) => true,
            (NonSequentialObjectKind.SourceEllipse, SourceEllipseParameters) => true,
            (NonSequentialObjectKind.SourceDiode, SourceDiodeParameters) => true,
            (NonSequentialObjectKind.SourceFilament, SourceFilamentParameters) => true,
            (NonSequentialObjectKind.SourceFile, SourceFileParameters) => true,
            (NonSequentialObjectKind.SourceTwoAngle, SourceTwoAngleParameters) => true,
            (NonSequentialObjectKind.SourceRadial, SourceRadialParameters) => true,
            (NonSequentialObjectKind.SourceVolumeRectangle, SourceVolumeRectangleParameters) => true,
            (NonSequentialObjectKind.SourceVolumeEllipse, SourceVolumeEllipseParameters) => true,
            (NonSequentialObjectKind.SourceVolumeCylinder, SourceVolumeCylinderParameters) => true,
            (NonSequentialObjectKind.TorusSurface, TorusSurfaceParameters) => true,
            (NonSequentialObjectKind.FreeformZ, FreeformZParameters) => true,
            (NonSequentialObjectKind.SweptObject, SweptObjectParameters) => true,
            (NonSequentialObjectKind.ConeShell, ConeShellParameters) => true,
            (NonSequentialObjectKind.MemsMirror, MemsMirrorParameters) => true,
            (NonSequentialObjectKind.LensArray, LensArrayParameters) => true,
            (NonSequentialObjectKind.BooleanSolid, BooleanSolidParameters) => true,
            (NonSequentialObjectKind.ConicSurface, ConicSurfaceParameters) => true,
            (NonSequentialObjectKind.CylindricalSurface, CylindricalSurfaceParameters) => true,
            (NonSequentialObjectKind.RectangularLensletArray, RectangularLensletArrayParameters) => true,
            (NonSequentialObjectKind.PlaneRectangle, PlaneRectangleParameters) => true,
            (NonSequentialObjectKind.Sphere, SphereParameters) => true,
            (NonSequentialObjectKind.Cylinder, CylinderParameters) => true,
            (NonSequentialObjectKind.Box, BoxParameters) => true,
            (NonSequentialObjectKind.StandardLens, StandardLensParameters) => true,
            (NonSequentialObjectKind.OpticalAssembly, OpticalAssemblyParameters) => true,
            (NonSequentialObjectKind.Mesh, MeshObjectParameters) => true,
            (NonSequentialObjectKind.DetectorRectangle, DetectorRectangleParameters) => true,
            (NonSequentialObjectKind.DetectorVolume, DetectorVolumeParameters) => true,
            (NonSequentialObjectKind.Null, NullObjectParameters) => true,
            _ => false
        };

    private void ValidateParameters(
        string name,
        NonSequentialObjectParameters parameters,
        IReadOnlyDictionary<Guid, NonSequentialMeshAsset> meshAssetsById)
    {
        if (parameters.Waveplate is { } plate && (string.IsNullOrWhiteSpace(plate.ExtraordinaryMaterial)
            || !double.IsFinite(plate.LocalAxis.Length) || plate.LocalAxis.Length <= 0
            || parameters is not (MeshObjectParameters or BoxParameters or SphereParameters or CylinderParameters or StandardLensParameters)))
            throw new InvalidDataException("波片必须定义闭合折射实体、非寻常材料与有效晶轴。");
        switch (parameters)
        {
            case RectangularLensletArrayParameters lenslets:
                lenslets.Validate();
                break;
            case NullObjectParameters:
                break;
            case SourceRayParameters ray:
                ValidateSource(name, ray);
                RequireFinite(ray.Origin.X, ray.Origin.Y, ray.Origin.Z, ray.Direction.X, ray.Direction.Y, ray.Direction.Z);
                if (ray.Direction.Length <= 1e-15) throw new InvalidDataException($"光源“{name}”的方向不能为零向量。");
                break;
            case SourcePointParameters point:
                ValidateSource(name, point);
                point.Photometry?.Validate();
                RequireRange(point.ConeHalfAngleDegrees, 0, 180, name);
                break;
            case SourceRectangleParameters rectangle:
                ValidateSource(name, rectangle);
                RequireRange(rectangle.AngularHalfAngleDegrees, 0, 90, name);
                ValidateSurfaceSourceDistribution(
                    name,
                    rectangle.AngularDistribution,
                    rectangle.SourceDistanceMillimeters,
                    rectangle.CosineExponent,
                    rectangle.GaussianX,
                    rectangle.GaussianY,
                    rectangle.SourceX,
                    rectangle.SourceY,
                    rectangle.MinimumXHalfWidthMillimeters,
                    rectangle.MinimumYHalfWidthMillimeters,
                    rectangle.WidthMillimeters / 2,
                    rectangle.HeightMillimeters / 2);
                break;
            case SourceGaussianParameters gaussian:
                ValidateSource(name, gaussian);
                RequirePositive(gaussian.WaistXMillimeters, gaussian.WaistYMillimeters);
                RequireRange(gaussian.DivergenceHalfAngleDegrees, 0, 90, name);
                break;
            case SourceEllipseParameters ellipse:
                ellipse.HexagonalArray?.Validate();
                ValidateSource(name, ellipse);
                RequireRange(ellipse.AngularHalfAngleDegrees, 0, 90, name);
                ValidateSurfaceSourceDistribution(
                    name,
                    ellipse.AngularDistribution,
                    ellipse.SourceDistanceMillimeters,
                    ellipse.CosineExponent,
                    ellipse.GaussianX,
                    ellipse.GaussianY,
                    ellipse.SourceX,
                    ellipse.SourceY,
                    ellipse.MinimumXHalfWidthMillimeters,
                    ellipse.MinimumYHalfWidthMillimeters,
                    ellipse.WidthMillimeters / 2,
                    ellipse.HeightMillimeters / 2);
                break;
            case SourceDiodeParameters diode:
                ValidateSource(name, diode);
                diode.Validate();
                break;
            case SourceFileParameters file:
                ValidateSource(name, file);
                file.Validate();
                break;
            case SourceFilamentParameters filament:
                ValidateSource(name, filament);
                RequireFinite(filament.LengthMillimeters, filament.RadiusMillimeters, filament.Turns);
                if (filament.RadiusMillimeters < 0)
                    throw new InvalidDataException("灯丝半径必须大于等于零。");
                break;
            case SourceTwoAngleParameters twoAngle:
                ValidateSource(name, twoAngle);
                RequirePositive(twoAngle.WidthMillimeters, twoAngle.HeightMillimeters);
                if (!Enum.IsDefined(twoAngle.Shape))
                    throw new InvalidDataException($"光源“{name}”的发光面形状无效。");
                RequireRange(twoAngle.AngularHalfAngleXDegrees, 0, 90, name);
                RequireRange(twoAngle.AngularHalfAngleYDegrees, 0, 90, name);
                break;
            case SourceRadialParameters radial:
                ValidateSource(name, radial);
                if (!double.IsFinite(radial.XHalfWidth) || !double.IsFinite(radial.YHalfWidth))
                    throw new InvalidDataException($"径向光源“{name}”的发光面尺寸无效。");
                if (radial.CubicAngularProfile && (radial.Distribution.Count is < 5 or > 181
                    || radial.Distribution[^1].AngleDegrees > 90 || radial.Distribution[^1].AngleDegrees - radial.Distribution[0].AngleDegrees < 0.1))
                    throw new InvalidDataException($"径向光源“{name}”的样条样本或角度范围无效。");
                ValidateRadialDistribution(name, radial.Distribution, radial.CubicAngularProfile);
                break;
            case SourceVolumeRectangleParameters volumeRectangle:
                ValidateSource(name, volumeRectangle);
                RequirePositive(volumeRectangle.WidthMillimeters, volumeRectangle.HeightMillimeters, volumeRectangle.DepthMillimeters);
                RequireRange(volumeRectangle.AngularHalfAngleDegrees, 0, 90, name);
                ValidateVolumeSourceDistribution(name, volumeRectangle.AngularDistribution);
                break;
            case SourceVolumeEllipseParameters volumeEllipse:
                ValidateSource(name, volumeEllipse);
                RequirePositive(volumeEllipse.SemiAxisXMillimeters, volumeEllipse.SemiAxisYMillimeters, volumeEllipse.SemiAxisZMillimeters);
                RequireRange(volumeEllipse.AngularHalfAngleDegrees, 0, 90, name);
                ValidateVolumeSourceDistribution(name, volumeEllipse.AngularDistribution);
                break;
            case SourceVolumeCylinderParameters volumeCylinder:
                ValidateSource(name, volumeCylinder);
                RequirePositive(volumeCylinder.RadiusXMillimeters, volumeCylinder.RadiusYMillimeters, volumeCylinder.LengthMillimeters);
                RequireRange(volumeCylinder.AngularHalfAngleDegrees, 0, 90, name);
                ValidateVolumeSourceDistribution(name, volumeCylinder.AngularDistribution);
                break;
            case FreeformZParameters profile: profile.Validate(); break;
            case MemsMirrorParameters:
            case SweptObjectParameters:
            case LensArrayParameters:
            case BooleanSolidParameters:
                break;
            case TorusSurfaceParameters torus:
                torus.Validate();
                break;
            case ConeShellParameters shell:
                RequireFinite(shell.Z1, shell.R1, shell.Z2, shell.R2);
                if (Math.Min(shell.R1, shell.R2) < 0 || Math.Max(shell.R1, shell.R2) == 0 ||
                    shell.Z1 == shell.Z2 && shell.R1 == shell.R2 || !Enum.IsDefined(shell.Behavior))
                    throw new InvalidDataException("锥形薄壳的两端坐标或交互无效。");
                break;
            case CylindricalSurfaceParameters cylinderSheet: cylinderSheet.Validate(); break;
            case DetectorVolumeParameters volumeDetector: volumeDetector.Validate(); break;
            case ConicSurfaceParameters sheet:
                sheet.Validate();
                break;
            case PlaneRectangleParameters plane:
                RequirePositive(plane.WidthMillimeters, plane.HeightMillimeters);
                RequireMaterials(name, plane.MaterialBefore, plane.MaterialAfter);
                break;
            case SphereParameters sphere:
                RequirePositive(sphere.RadiusMillimeters);
                RequireMaterials(name, sphere.Material);
                break;
            case CylinderParameters cylinder:
                RequirePositive(cylinder.RadiusMillimeters, cylinder.LengthMillimeters);
                cylinder.EndPlanes?.Validate(cylinder.RadiusMillimeters, cylinder.LengthMillimeters);
                RequireMaterials(name, cylinder.Material);
                break;
            case BoxParameters box:
                RequirePositive(box.WidthMillimeters, box.HeightMillimeters, box.LengthMillimeters);
                RequireMaterials(name, box.Material);
                break;
            case StandardLensParameters lens:
                if (!Enum.IsDefined(lens.Behavior) || !double.IsFinite(lens.InnerRadiusMillimeters) || lens.InnerRadiusMillimeters < 0
                    || lens.InnerRadiusMillimeters >= Math.Min(lens.FrontClearRadius ?? lens.SemiDiameterMillimeters,
                        lens.BackClearRadius ?? lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters))
                    throw new InvalidDataException("透镜的内半径或交互类型无效。");
                if ((lens.InnerRadiusMillimeters > 0 || lens.Behavior != NonSequentialSurfaceBehavior.Refractive)
                    && (lens.Fresnel is not null || lens.Toroid is not null || lens.Waveplate is not null || lens.IdealCoatings is not null
                        || lens.Grating is not null && (lens.InnerRadiusMillimeters > 0 || lens.Behavior != NonSequentialSurfaceBehavior.Reflective)))
                    throw new NotSupportedException("环形或非折射透镜的复合剖面、相位与逐面膜尚未接通。");
                RequireFinite(lens.FrontRadiusMillimeters, lens.BackRadiusMillimeters, lens.FrontConic, lens.BackConic);
                RequirePositive(lens.CenterThicknessMillimeters, lens.SemiDiameterMillimeters);
                lens.Fresnel?.Validate(lens);
                if (lens.Toroid is { } shape)
                {
                    RequireFinite(shape.XHalfWidth, shape.FrontRotationRadius, shape.BackRotationRadius);
                    if (lens.FrontClearRadius.HasValue || lens.BackClearRadius.HasValue || lens.BackMechanicalRadius.HasValue)
                        throw new InvalidDataException("环面透镜的净口径由其外轮廓定义。");
                    _ = ToroidalLensBoundary.Bounds(lens);
                }
                if (lens.InnerRadiusMillimeters > 0) StandardLensBoundary.Validate(lens);
                if (lens.BackMechanicalRadius is { } rearEdge)
                {
                    RequirePositive(rearEdge);
                    if (lens.Fresnel is not null) throw new InvalidDataException("菲涅耳透镜的边缘由其剖面定义。");
                    StandardLensBoundary.Validate(lens);
                }
                foreach (var (clear, edge) in new[] { (lens.FrontClearRadius, lens.SemiDiameterMillimeters),
                    (lens.BackClearRadius, lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters) })
                    if (clear is { } radius && (!double.IsFinite(radius) || radius <= 0 || radius > edge))
                        throw new InvalidDataException("透镜净口径超出机械边缘。");
                RequireMaterials(name, lens.Material);
                break;
            case OpticalAssemblyParameters:
                break;
            case MeshObjectParameters mesh:
                if (!meshAssetsById.TryGetValue(mesh.MeshAssetId, out var asset))
                {
                    throw new InvalidDataException($"网格对象“{name}”引用不存在的网格资产。");
                }
                RequireMaterials(name, mesh.Material);
                if ((asset.SourceFormat == NonSequentialStepDisplay.Format) != (mesh.StepDisplay is not null) ||
                    mesh.StepDisplay is { } step && (step.MeshSha256 != asset.Sha256 ||
                    !double.IsFinite(step.Scale) || step.Scale <= 0 ||
                    !double.IsFinite(step.Scale * Math.Max(asset.BoundsMaximum.Length, asset.BoundsMinimum.Length)) ||
                    mesh.Gradient is not null || mesh.IdealCoatings is not null || !mesh.TwoSided ||
                    mesh.Slide is not null || mesh.Waveplate is not null ||
                    mesh.AbgScattering is not null || mesh.GaussianScattering is not null || mesh.ImportanceSampling is not null ||
                    mesh.LambertianSettings is not null || mesh.Grating is not null || mesh.BulkScatter is not null ||
                    mesh.Behavior is not (NonSequentialSurfaceBehavior.Absorbing or NonSequentialSurfaceBehavior.Reflective
                        or NonSequentialSurfaceBehavior.Refractive) ||
                    (mesh.Material != "Air" || mesh.Behavior != NonSequentialSurfaceBehavior.Absorbing) && !step.CanTrace))
                    throw new InvalidDataException(NonSequentialStepDisplay.InvalidSource);
                mesh.IdealCoatings?.Validate(mesh.Behavior, asset);
                // A source-backed preview can display the supplied facets of an unclosed volume.
                // RequireTraceableScene rejects tracing until all volume boundaries are supported.
                if (mesh.Gradient is null && ZemaxSource is null && mesh.Behavior == NonSequentialSurfaceBehavior.Refractive
                    && (!asset.IsClosed || !asset.IsManifold || !asset.IsConnected || !asset.IsOrientable
                        || asset.HasSelfIntersections || asset.SignedVolumeCubicMillimeters <= 0))
                {
                    throw new InvalidDataException($"折射网格对象“{name}”必须引用闭合、连通、可定向、无自相交的正体积流形网格。");
                }
                break;
            case DetectorRectangleParameters detector:
                detector.Polar?.Validate(detector);
                RequirePositive(detector.WidthMillimeters, detector.HeightMillimeters);
                if (!double.IsFinite(detector.AngularXMinDegrees) || !double.IsFinite(detector.AngularXMaxDegrees) ||
                    !double.IsFinite(detector.AngularYMinDegrees) || !double.IsFinite(detector.AngularYMaxDegrees) ||
                    detector.AngularXMinDegrees < -90 || detector.AngularXMaxDegrees > 90 ||
                    detector.AngularYMinDegrees < -90 || detector.AngularYMaxDegrees > 90 ||
                    detector.AngularXMinDegrees >= detector.AngularXMaxDegrees ||
                    detector.AngularYMinDegrees >= detector.AngularYMaxDegrees)
                    throw new InvalidDataException("探测器角域必须为 -90° 到 90° 内的非空区间。");
                if (detector.PolarizationComponent is < 0 or > 9) throw new InvalidDataException("探测器偏振分量必须在0到9之间。");
                if (!Enum.IsDefined(detector.Mirroring)) throw new InvalidDataException("探测器镜像模式必须在 0 到 6 之间。");
                if (detector.PsfWavelengthNumber < 0 || detector.PsfWavelengthNumber > Wavelengths.Count)
                    throw new InvalidDataException("PSF 波长编号须为 0 或有效的一基波长号。");
                if (detector.PsfWavelengthNumber > 0)
                {
                    if (detector.PolarizationComponent != 0)
                        throw new NotSupportedException("PSF 模式目前需要标量探测（偏振分量 0）。");
                    var target = Wavelengths[detector.PsfWavelengthNumber - 1].Nanometers;
                    if (Objects.Where(o => o.Enabled).Select(o => o.Parameters).OfType<SourceParameters>()
                        .Where(s => s.AnalysisRayCount > 0 || s.LayoutRayCount > 0)
                        .SelectMany(s => NonSequentialFieldBudget.SourceWavelengths(this, s)).Any(w => w != target))
                        throw new NotSupportedException("PSF 模式目前需要所有活动光源发射选定的同一中心波长。");
                }
                if (detector.IncidentSurface is { } port && (port.Frame is not null || port.SurfaceGeometry is not null || port.FlatLandStartMillimeters is not null || port.RadiusMillimeters != 0 || port.Film is not Coatings.NoneCoatingModel
                    || NonSequentialOpticalInterface.Identity(port.MaterialBefore) != NonSequentialOpticalInterface.Identity(port.MaterialAfter)))
                    throw new InvalidDataException("入射像面探测端口只接受无独立光学作用的平面；镀膜或介质界面须显式建模。");
                if (detector.PixelsX <= 0 || detector.PixelsX > MaximumDetectorDimension
                    || detector.PixelsY <= 0 || detector.PixelsY > MaximumDetectorDimension
                    || (long)detector.PixelsX * detector.PixelsY > MaximumDetectorPixels)
                {
                    throw new InvalidDataException($"探测器“{name}”的像素尺寸无效或过大。");
                }

                break;
            default:
                throw new InvalidDataException($"对象“{name}”使用未知参数类型。");
        }
    }

    private void ValidateMeshAssets(bool requireGeometry)
    {
        if (_meshAssets.Count > MaximumMeshAssetCount
            || _meshAssets.Any(item => item.Id == Guid.Empty)
            || _meshAssets.Select(item => item.Id).Distinct().Count() != _meshAssets.Count
            || _meshAssets.Select(item => item.Sha256).Distinct(StringComparer.OrdinalIgnoreCase).Count() != _meshAssets.Count)
        {
            throw new InvalidDataException("非序列网格资产数量、ID 或内容哈希无效。");
        }

        long totalBytes = 0;
        foreach (var asset in _meshAssets)
        {
            if (string.IsNullOrWhiteSpace(asset.OriginalFileName)
                || string.IsNullOrWhiteSpace(asset.SourceFormat)
                || asset.Sha256.Length != 64
                || !double.IsFinite(asset.UnitScaleToMillimeters) || asset.UnitScaleToMillimeters <= 0
                || asset.VertexCount <= 0 || asset.TriangleCount <= 0
                || asset.TriangleCount > NonSequentialStlImporter.MaximumTriangleCount
                || !Finite(asset.BoundsMinimum) || !Finite(asset.BoundsMaximum)
                || !double.IsFinite(asset.SignedVolumeCubicMillimeters)
                || requireGeometry && !asset.HasGeometry)
            {
                throw new InvalidDataException($"网格资产“{asset.OriginalFileName}”的元数据或几何数据无效。");
            }

            if (asset.HasGeometry)
            {
                var data = asset.CanonicalData;
                totalBytes = checked(totalBytes + data.Length);
                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data.Span));
                if (!hash.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"网格资产“{asset.OriginalFileName}”的内容哈希无效。");
                }
            }
        }

        if (totalBytes > MaximumMeshAssetBytes)
        {
            throw new InvalidDataException("非序列内嵌网格资产超过 512 MiB 解压大小上限。");
        }

        static bool Finite(OpticalSystemDesign.Core.Backend.Vector3D value) =>
            double.IsFinite(value.X) && double.IsFinite(value.Y) && double.IsFinite(value.Z);
    }

    private void ValidateSource(string name, SourceParameters source)
    {
        if (source.Physics?.Spectrum is { } spectrum && (spectrum.Count is < 1 or > 4096
            || spectrum.Any(s => !double.IsFinite(s.Nanometers) || s.Nanometers < 200 || s.Nanometers > 20_000
                || !double.IsFinite(s.RelativePower) || s.RelativePower < 0)
            || !spectrum.Any(s => s.RelativePower > 0) || spectrum.Any(s => !_wavelengths.Any(w => Math.Abs(w.Nanometers - s.Nanometers) < 1e-9))))
            throw new InvalidDataException("光源的离散光谱必须有非负功率，并由场景波长表覆盖。");
        if (!double.IsFinite(source.PowerWatts) || source.PowerWatts <= 0
            || source.WavelengthNumber < 0 || source.WavelengthNumber > _wavelengths.Count
            || source.WavelengthNumber == 0 && !_wavelengths.Any(w => w.Weight > 0)
            || source.LayoutRayCount <= 0 || source.LayoutRayCount > 10_000
            || source.AnalysisRayCount <= 0 || source.AnalysisRayCount > MaximumAnalysisRaysPerSource)
        {
            throw new InvalidDataException($"光源“{name}”的功率、波长或射线数量无效。");
        }
    }

    private static void ValidateSurfaceSourceDistribution(
        string name,
        NonSequentialSurfaceSourceAngularDistribution distribution,
        double sourceDistance,
        double cosineExponent,
        double gaussianX,
        double gaussianY,
        double sourceX,
        double sourceY,
        double minimumXHalfWidth,
        double minimumYHalfWidth,
        double outerXHalfWidth,
        double outerYHalfWidth)
    {
        if (!Enum.IsDefined(distribution))
        {
            throw new InvalidDataException($"光源“{name}”的方向分布无效。");
        }

        RequireFinite(
            sourceDistance,
            cosineExponent,
            gaussianX,
            gaussianY,
            sourceX,
            sourceY,
            minimumXHalfWidth, minimumYHalfWidth, outerXHalfWidth, outerYHalfWidth);
        if (outerXHalfWidth < 0 || outerYHalfWidth < 0 || cosineExponent is < 0 or > 100 || gaussianX < 0 || gaussianY < 0
            || minimumXHalfWidth < 0 || minimumYHalfWidth < 0
            || minimumXHalfWidth > 0 && minimumXHalfWidth >= outerXHalfWidth
            || minimumYHalfWidth > 0 && minimumYHalfWidth >= outerYHalfWidth
            || (minimumXHalfWidth == 0) != (minimumYHalfWidth == 0))
        {
            throw new InvalidDataException($"光源“{name}”的 Zemax 风格分布参数超出允许范围。");
        }

        if (minimumXHalfWidth > 0 && minimumYHalfWidth > 0)
        {
            var openFraction = 1
                - (minimumXHalfWidth * minimumYHalfWidth
                    / (outerXHalfWidth * outerYHalfWidth));
            if (!double.IsFinite(openFraction) || openFraction < MinimumOpenSourceAreaFraction)
            {
                throw new InvalidDataException(
                    $"光源“{name}”的发光区域小于外形面积的 {MinimumOpenSourceAreaFraction:P0}，无法可靠采样。");
            }
        }

        if (distribution == NonSequentialSurfaceSourceAngularDistribution.VirtualPoint
            && Math.Abs(sourceDistance) <= 1e-15
            && sourceX * sourceX + sourceY * sourceY > 1 + 1e-12)
        {
            throw new InvalidDataException($"光源“{name}”的平行光方向余弦无效。");
        }

        if (distribution == NonSequentialSurfaceSourceAngularDistribution.Gaussian
            && gaussianX <= 0 && gaussianY <= 0)
        {
            throw new InvalidDataException($"光源“{name}”的 Gaussian X/Y 系数不能同时为零。");
        }
    }

    private static void ValidateVolumeSourceDistribution(
        string name,
        NonSequentialVolumeSourceAngularDistribution distribution)
    {
        if (!Enum.IsDefined(distribution))
        {
            throw new InvalidDataException($"体光源“{name}”的方向分布无效。");
        }
    }

    private static void ValidateRadialDistribution(string name, IReadOnlyList<SourceRadialSample> samples, bool boundedRange)
    {
        if (samples.Count is < 2 or > 4_096
            || !boundedRange && Math.Abs(samples[0].AngleDegrees) > 1e-12
            || samples.Any(sample => !double.IsFinite(sample.AngleDegrees)
                || !double.IsFinite(sample.RelativeIntensity)
                || sample.AngleDegrees < 0 || sample.AngleDegrees > 180
                || sample.RelativeIntensity < 0)
            || samples.Zip(samples.Skip(1), (left, right) => right.AngleDegrees > left.AngleDegrees).Any(valid => !valid)
            || samples.All(sample => sample.RelativeIntensity <= 0))
        {
            throw new InvalidDataException(
                $"径向光源“{name}”需要 2 到 4096 个从 0° 开始、角度严格递增且强度非负的样本。");
        }
    }

    private static void ValidateTraceSettings(NonSequentialTraceSettings settings)
    {
        if (settings.MaximumIntersectionsPerRay is <= 0 or > MaximumSegmentsPerRay
            || settings.LayoutRaysPerSource <= 0 || settings.LayoutRaysPerSource > 10_000
            || settings.AnalysisRaysPerSource <= 0 || settings.AnalysisRaysPerSource > 1_000_000
            || settings.MaximumTotalSourceRays <= 0 || settings.MaximumTotalSourceRays > 100_000_000
            || settings.MaximumSegmentsPerRay <= 0 || settings.MaximumSegmentsPerRay > MaximumSegmentsPerRay
            || settings.MaximumActiveBranches <= 0 || settings.MaximumActiveBranches > 10_000_000
            || !double.IsFinite(settings.MinimumRelativeIntensity)
            || settings.MinimumRelativeIntensity < 0 || settings.MinimumRelativeIntensity >= 1)
        {
            throw new InvalidDataException("非序列追迹设置超出允许范围。");
        }
    }

    private NonSequentialObjectDefinition Find(Guid id) =>
        ObjectLookup.TryGetValue(id, out var item)
            ? item
            : throw new KeyNotFoundException($"Non-sequential object '{id}' was not found.");

    internal int IndexOf(Guid id)
    {
        var index = _objects.FindIndex(item => item.Id == id);
        return index >= 0 ? index : throw new KeyNotFoundException($"Non-sequential object '{id}' was not found.");
    }

    private Dictionary<Guid, NonSequentialObjectDefinition> ObjectLookup =>
        _objectLookup ??= _objects.ToDictionary(item => item.Id);

    internal object GeometryLookupIdentity => ObjectLookup;

    private Dictionary<Guid, NonSequentialMeshAsset> MeshAssetLookup =>
        _meshAssetLookup ??= _meshAssets.ToDictionary(item => item.Id);

    private void InvalidateObjectLookup()
    {
        _objectLookup = null;
    }

    private void InvalidateMeshAssetLookup()
    {
        _meshAssetLookup = null;
    }

    private List<NonSequentialObjectDefinition> ReferenceChain(NonSequentialObjectDefinition item)
    {
        var chain = new List<NonSequentialObjectDefinition> { item };
        var visited = new HashSet<Guid> { item.Id };
        while (item.ReferenceObjectId is Guid parentId)
        {
            if (!visited.Add(parentId)) throw new InvalidDataException("非序列对象参考关系形成循环。");
            item = Find(parentId);
            chain.Add(item);
        }

        return chain;
    }

    private List<NonSequentialObjectDefinition> ContainmentChain(NonSequentialObjectDefinition item)
    {
        var chain = new List<NonSequentialObjectDefinition> { item };
        var visited = new HashSet<Guid> { item.Id };
        while (item.ContainingObjectId is Guid parentId)
        {
            if (!visited.Add(parentId)) throw new InvalidDataException("非序列对象包含关系形成循环。");
            item = Find(parentId);
            chain.Add(item);
        }

        return chain;
    }

    private static void RequireFinite(params double[] values)
    {
        if (values.Any(value => !double.IsFinite(value))) throw new InvalidDataException("非序列对象参数必须是有限数值。");
    }

    private static void RequirePositive(params double[] values)
    {
        RequireFinite(values);
        if (values.Any(value => value <= 0)) throw new InvalidDataException("非序列对象尺寸必须大于零。");
    }

    private static void RequireRange(double value, double minimum, double maximum, string name)
    {
        if (!double.IsFinite(value) || value < minimum || value > maximum)
            throw new InvalidDataException($"对象“{name}”的角度参数超出允许范围。");
    }

    private static void RequireMaterials(string name, params string[] materials)
    {
        if (materials.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException($"对象“{name}”的材料名称不能为空。");
    }
}

using System.ComponentModel;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Core.Domain;

public sealed partial class OpticalSurface : NotifyObject
{
    private int _number;
    private string _label = "Surface";
    private double _radius;
    private double _thickness = 1.0;
    private string _material = "Air";
    private string _coating = "None";
    private string? _surfaceColor;
    private SurfaceDrawingOptions _drawing = SurfaceDrawingOptions.Default;
    private double _semiDiameter = 10.0;
    private double _chipZone;
    private double? _mechanicalSemiDiameter;
    private int _mechanicalSemiDiameterSolveCode;
    private bool _semiDiameterFixed;
    private bool _semiDiameterMaximum;
    private bool _semiDiameterDefinesPhysicalAperture;
    private double? _thermalExpansionPpmPerC = 0;
    private double _conic;
    private bool _isStop;
    private bool _radiusVariable;
    private bool _thicknessVariable;
    private IReadOnlyList<string> _shapeVariables = Array.Empty<string>();
    private IReadOnlyList<string> _blockedVariableProperties = Array.Empty<string>();
    private bool _synchronizingGeometry;
    private IGeometry _geometry = new PlaneGeometry();
    private IMaterial _materialBefore = new AirMaterial();
    private IMaterial _materialAfter = new AirMaterial();
    private ICoatingModel _coatingModel = new NoneCoatingModel();
    private IInteractionModel _interactionModel = new RefractiveReflectiveInteractionModel();
    private IPhysicalAperture? _physicalAperture;
    private IScatteringModel? _scatteringModel;
    private CoordinateSystem _coordinateSystem = CoordinateSystem.Global;
    private SequentialSurfacePlacement? _placement;

    public SequentialSurfacePlacement? Placement
    {
        get => _placement;
        set => SetProperty(ref _placement, value);
    }

    public int Number
    {
        get => _number;
        set => SetProperty(ref _number, value);
    }

    public string Label
    {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    public double Radius
    {
        get => _radius;
        set
        {
            NumericParameterGuard.RequireNotNaN(value, nameof(Radius));
            if (SetProperty(ref _radius, value))
            {
                SynchronizeGeometryFromLegacyParameters();
            }
        }
    }

    public double Thickness
    {
        get => _thickness;
        set => SetProperty(
            ref _thickness,
            NumericParameterGuard.RequireFiniteOrPositiveInfinity(value, nameof(Thickness)));
    }

    public string Material
    {
        get => _material;
        set => SetProperty(ref _material, string.IsNullOrWhiteSpace(value) ? "Air" : value.Trim());
    }

    public string Coating
    {
        get => _coating;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? "None" : value.Trim();
            if (!SetProperty(ref _coating, normalized))
            {
                return;
            }

            CoatingModel = normalized.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? new NoneCoatingModel()
                : new ApproximateTransmissionRippleCoating(new[] { new ThinFilmLayer(normalized, 120) });
        }
    }

    public string? ReferencedCoating { get; private set; }

    internal void RestoreCoatingReference(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        ReferencedCoating = name;
        SetProperty(ref _coating, name, nameof(Coating));
    }

    /// <summary>Optional #RRGGBB display color; does not affect optical properties.</summary>
    public string? SurfaceColor
    {
        get => _surfaceColor;
        set => SetProperty(ref _surfaceColor, SurfaceDisplayColor.Normalize(value));
    }

    public SurfaceDrawingOptions Drawing
    {
        get => _drawing;
        set => SetProperty(ref _drawing, (value ?? SurfaceDrawingOptions.Default).Validated());
    }

    public double SemiDiameter
    {
        get => _semiDiameter;
        set
        {
            var normalized = NumericParameterGuard.ClampNonNegativeFinite(value, nameof(SemiDiameter));
            if (!double.IsFinite(normalized + ChipZone)) throw new ArgumentOutOfRangeException(nameof(SemiDiameter));
            if (normalized == 0 && Geometry is IrregularGeometry)
                throw new ArgumentOutOfRangeException(nameof(SemiDiameter), "An irregular surface requires a positive normalization radius.");
            if (SetProperty(ref _semiDiameter, normalized))
            {
                if (SemiDiameterDefinesPhysicalAperture)
                    PhysicalAperture = normalized == 0 ? null : PhysicalAperture is OffsetRadialAperture offset
                        ? new OffsetRadialAperture(normalized, offset.InnerRadius, offset.OffsetX, offset.OffsetY)
                        : new CircularAperture(normalized);
                if (Geometry is IrregularGeometry irregular) Geometry = irregular.WithNormalizationRadius(normalized);
            }
        }
    }

    public bool SemiDiameterFixed
    {
        get => _semiDiameterFixed;
        set
        {
            if (value != _semiDiameterFixed) SemiDiameterMaximum = false;
            SetProperty(ref _semiDiameterFixed, value);
        }
    }

    /// <summary>Derived clear radius shared by the complete configuration set.</summary>
    public bool SemiDiameterMaximum
    {
        get => _semiDiameterMaximum;
        set => SetProperty(ref _semiDiameterMaximum, value);
    }

    public bool SemiDiameterDefinesPhysicalAperture
    {
        get => _semiDiameterDefinesPhysicalAperture;
        set => SetProperty(ref _semiDiameterDefinesPhysicalAperture, value);
    }

    /// <summary>Radial extension of the optical profile beyond the clear semi-diameter, in mm.</summary>
    public double ChipZone
    {
        get => _chipZone;
        set
        {
            NumericParameterGuard.RequireFinite(value, nameof(ChipZone));
            if (value < 0 || !double.IsFinite(SemiDiameter + value)) throw new ArgumentOutOfRangeException(nameof(ChipZone));
            if (SetProperty(ref _chipZone, value) && _mechanicalSemiDiameter is null)
                RaisePropertyChanged(nameof(MechanicalSemiDiameter));
        }
    }

    /// <summary>Mechanical semi-diameter; defaults to clear semi-diameter plus chip zone.</summary>
    public double MechanicalSemiDiameter
    {
        get => _mechanicalSemiDiameter ?? (SemiDiameter + ChipZone);
        set => SetProperty(
            ref _mechanicalSemiDiameter,
            NumericParameterGuard.ClampNonNegativeFinite(value, nameof(MechanicalSemiDiameter)),
            nameof(MechanicalSemiDiameter));
    }

    internal double? MechanicalSemiDiameterOverride => _mechanicalSemiDiameter;

    public int MechanicalSemiDiameterSolveCode
    {
        get => _mechanicalSemiDiameterSolveCode;
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(MechanicalSemiDiameterSolveCode));
            SetProperty(ref _mechanicalSemiDiameterSolveCode, value);
        }
    }

    /// <summary>Surface/spacer TCE in 10^-6 per degree C; null means not provided. Independent of catalog glass Alpha1.</summary>
    public double? ThermalExpansionPpmPerC
    {
        get => _thermalExpansionPpmPerC;
        set
        {
            if (value is { } coefficient) NumericParameterGuard.RequireFinite(coefficient, nameof(ThermalExpansionPpmPerC));
            SetProperty(ref _thermalExpansionPpmPerC, value);
        }
    }

    public double Conic
    {
        get => _conic;
        set
        {
            NumericParameterGuard.RequireFinite(value, nameof(Conic));
            if (SetProperty(ref _conic, value))
            {
                SynchronizeGeometryFromLegacyParameters();
            }
        }
    }

    public bool IsStop
    {
        get => _isStop;
        set => SetProperty(ref _isStop, value);
    }

    public bool IsReflective
    {
        get => InteractionIsReflective(_interactionModel);
        set
        {
            if (value == IsReflective)
            {
                return;
            }

            var next = WithReflectivity(_interactionModel, value);
            SetProperty(ref _interactionModel, next, nameof(InteractionModel));
            SetProperty(
                ref _material,
                value ? "MIRROR" : MaterialAfter.Name,
                nameof(Material));
            RaisePropertyChanged();
        }
    }

    public bool RadiusVariable
    {
        get => _radiusVariable;
        set => SetProperty(ref _radiusVariable, value);
    }

    public bool ThicknessVariable
    {
        get => _thicknessVariable;
        set => SetProperty(ref _thicknessVariable, value);
    }

    public IReadOnlyList<string> ShapeVariables
    {
        get => _shapeVariables;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            var names = value.ToArray();
            if (names.Length > 4096 || names.Distinct(StringComparer.Ordinal).Count() != names.Length
                || names.Any(name => !Services.SurfaceShapeParameters.IsVariableName(name)))
                throw new ArgumentException("Invalid or duplicate surface shape variable identity.", nameof(value));
            SetProperty(ref _shapeVariables, Array.AsReadOnly(names));
        }
    }

    public IReadOnlyList<string> BlockedVariableProperties
    {
        get => _blockedVariableProperties;
        set { ArgumentNullException.ThrowIfNull(value); SetProperty(ref _blockedVariableProperties, Array.AsReadOnly(value.Distinct(StringComparer.Ordinal).ToArray())); }
    }

    // Retain dependencies separately from the solved, editable prescription values.
    public SurfaceParaxialSolves? ParaxialSolves { get; internal set; }

    public bool IsPlane => Math.Abs(Radius) < 1e-9;

    public IGeometry Geometry
    {
        get => _geometry;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetGeometry(value))
            {
                SynchronizeLegacyParametersFromGeometry(value);
                if (_shapeVariables.Count > 0)
                {
                    var coefficients = Services.SurfaceShapeParameters.CoefficientNames(this);
                    var retained = _shapeVariables.Where(name => name == "conic" || coefficients.Contains(name)).ToArray();
                    if (retained.Length != _shapeVariables.Count) ShapeVariables = retained;
                }
            }
        }
    }

    private IndexEnvironment? _indexEnvironment;

    internal void SetIndexEnvironment(IndexEnvironment environment)
    {
        if (_indexEnvironment == environment) return;
        _indexEnvironment = environment;
        SetProperty(ref _materialBefore, environment.Bind(_materialBefore), nameof(MaterialBefore));
        SetProperty(ref _materialAfter, environment.Bind(_materialAfter), nameof(MaterialAfter));
    }

    public IMaterial MaterialBefore
    {
        get => _materialBefore;
        set => SetProperty(ref _materialBefore, _indexEnvironment?.Bind(value) ?? value);
    }

    public IMaterial MaterialAfter
    {
        get => _materialAfter;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetProperty(ref _materialAfter, _indexEnvironment?.Bind(value) ?? value))
            {
                SetProperty(
                    ref _material,
                    IsReflective ? "MIRROR" : value.Name,
                    nameof(Material));
            }
        }
    }

    public string MaterialAfterName => MaterialAfter.Name;

    public ICoatingModel CoatingModel
    {
        get => _coatingModel;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetProperty(ref _coatingModel, value))
            {
                ReferencedCoating = null;
                SetProperty(ref _coating, LegacyCoatingName(value), nameof(Coating));
            }
        }
    }

    public IInteractionModel InteractionModel
    {
        get => _interactionModel;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            var wasReflective = IsReflective;
            if (SetProperty(ref _interactionModel, value))
            {
                if (wasReflective != IsReflective)
                {
                    SetProperty(
                        ref _material,
                        IsReflective ? "MIRROR" : MaterialAfter.Name,
                        nameof(Material));
                    RaisePropertyChanged(nameof(IsReflective));
                }
            }
        }
    }

    public IPhysicalAperture? PhysicalAperture
    {
        get => _physicalAperture;
        set => SetProperty(ref _physicalAperture, value);
    }

    public IScatteringModel? ScatteringModel
    {
        get => _scatteringModel;
        set => SetProperty(ref _scatteringModel, value);
    }

    public CoordinateSystem CoordinateSystem
    {
        get => _coordinateSystem;
        set => SetProperty(ref _coordinateSystem, value);
    }

    public SurfaceRayTraceResult TraceRay(
        RealRay inputRay,
        IMaterial materialBefore,
        IMaterial materialAfter,
        double cumulativePathLength,
        double cumulativeOpticalPathLength,
        CoordinateSystem? materialBeforeCoordinates = null)
    {
        var result = TraceRayValue(
            inputRay,
            materialBefore,
            materialAfter,
            cumulativePathLength,
            cumulativeOpticalPathLength,
            materialBeforeCoordinates: materialBeforeCoordinates);
        return new SurfaceRayTraceResult(
            result.Ray,
            result.Sample.ToRayTraceSample(),
            result.OutgoingRefractiveIndex,
            result.OutgoingMaterial,
            result.InteractionKind,
            result.CumulativePathLength,
            result.CumulativeOpticalPathLength,
            result.StopTracing);
    }

    internal SurfaceRayTraceValueResult TraceRayValue(
        RealRay inputRay,
        IMaterial materialBefore,
        IMaterial materialAfter,
        double cumulativePathLength,
        double cumulativeOpticalPathLength,
        bool ignorePhysicalAperture = false,
        CoordinateSystem? materialBeforeCoordinates = null)
    {
        var result = TraceRayState(
            RayState.FromRealRay(inputRay),
            materialBefore,
            materialAfter,
            cumulativePathLength,
            cumulativeOpticalPathLength,
            ignorePhysicalAperture,
            materialBeforeCoordinates: materialBeforeCoordinates);
        return new SurfaceRayTraceValueResult(
            result.Ray.ToRealRay(),
            result.Sample,
            result.OutgoingRefractiveIndex,
            result.OutgoingMaterial,
            result.InteractionKind,
            result.CumulativePathLength,
            result.CumulativeOpticalPathLength,
            result.StopTracing);
    }

    internal void InitializeFromLegacyProperties(double zPosition, MaterialRegistry? materials = null)
    {
        SynchronizeGeometryFromLegacyParameters();
        MaterialAfter = (materials ?? new MaterialRegistry()).Resolve(Material);
        CoatingModel = Coating.Equals("None", StringComparison.OrdinalIgnoreCase)
            ? new NoneCoatingModel()
            : new ApproximateTransmissionRippleCoating(new[] { new ThinFilmLayer(Coating, 120) });
        InteractionModel = new RefractiveReflectiveInteractionModel(IsReflective);
        PhysicalAperture = null;
        CoordinateSystem = new CoordinateSystem(new Backend.Vector3D(0, 0, zPosition));
    }

    private static string LegacyCoatingName(ICoatingModel coating)
    {
        return coating switch
        {
            NoneCoatingModel => "None",
            ApproximateTransmissionRippleCoating { Layers.Count: 1 } stack => stack.Layers[0].MaterialName,
            ApproximateTransmissionRippleCoating => "Experimental Ripple Approximation",
            SimpleCoatingModel => "Simple",
            _ => coating.Kind
        };
    }

    private void SynchronizeGeometryFromLegacyParameters()
    {
        if (_synchronizingGeometry)
        {
            return;
        }

        _synchronizingGeometry = true;
        try
        {
            var next = Geometry switch
            {
                PlaneGratingGeometry grating when Math.Abs(Radius) < 1e-9 => grating,
                StandardGratingGeometry grating when Math.Abs(Radius) < 1e-9 =>
                    new PlaneGratingGeometry(
                        grating.GratingOrder,
                        grating.GratingPeriodMicrometers,
                        grating.GrooveOrientationAngleRadians),
                IGratingGeometry grating => new StandardGratingGeometry(
                    Radius,
                    Conic,
                    grating.GratingOrder,
                    grating.GratingPeriodMicrometers,
                    grating.GrooveOrientationAngleRadians),
                EvenAsphereGeometry even => new EvenAsphereGeometry(Radius, Conic, even.Coefficients),
                FringeSagGeometry fringe => new FringeSagGeometry(Radius, Conic, fringe.Base.Coefficients,
                    fringe.NormalizationRadius, fringe.FringeCoefficients, fringe.DecenterX, fringe.DecenterY, fringe.Extrapolate),
                ChebyshevSagGeometry chebyshev => new ChebyshevSagGeometry(Radius, chebyshev.MaximumXOrder, chebyshev.MaximumYOrder,
                    chebyshev.NormalizationX, chebyshev.NormalizationY, chebyshev.NormalizedCoefficients),
                ConcentricZoneGeometry zones => new ConcentricZoneGeometry(Radius, Conic, zones.Inner.Coefficients,
                    zones.Outer.Base.Radius, zones.Outer.Base.Conic, zones.Outer.Coefficients, zones.BoundaryRadius, zones.BreakSag),
                IrregularGeometry irregular => new IrregularGeometry(Radius, Conic, irregular.NormalizationRadius,
                    irregular.Coordinates.Origin.X, irregular.Coordinates.Origin.Y, irregular.TiltXDegrees,
                    irregular.TiltYDegrees, irregular.Spherical, irregular.Astigmatism, irregular.Coma, irregular.AngleDegrees),
                GridSagGeometry grid => new GridSagGeometry(Radius, Conic, grid.Base.Coefficients, grid.Columns, grid.Rows,
                    grid.SpacingX, grid.SpacingY, grid.DecenterX, grid.DecenterY, grid.Linear, grid.Points),
                OddAsphereGeometry odd => new OddAsphereGeometry(Radius, Conic, odd.Coefficients),
                NormalizedPolynomialGeometry polynomial => new NormalizedPolynomialGeometry(
                    Radius, Conic, polynomial.NormalizationRadius, polynomial.Basis, polynomial.TermCount, polynomial.Coefficients),
                ForbesQGeometry forbes => new ForbesQGeometry(
                    Radius,
                    Conic,
                    forbes.NormalizationRadius,
                    forbes.QCoefficients),
                ForbesNormalSlopeGeometry forbes => new ForbesNormalSlopeGeometry(Radius, Conic,
                    forbes.NormalizationRadius, forbes.Coefficients),
                BiconicGeometry biconic => new BiconicGeometry(
                    biconic.RadiusX,
                    Radius,
                    biconic.ConicX,
                    Conic),
                SeparableBiconicGeometry biconic => new SeparableBiconicGeometry(
                    Radius,
                    biconic.RadiusY,
                    Conic,
                    biconic.ConicY),
                ToroidalGeometry toroidal => new ToroidalGeometry(Radius, toroidal.SagittalRadius, Conic, toroidal.Coefficients),
                StandardGeometry when Math.Abs(Radius) < 1e-9 => new PlaneGeometry(),
                StandardGeometry => new StandardGeometry(Radius, Conic),
                PlaneGeometry when Math.Abs(Radius) >= 1e-9 => new StandardGeometry(Radius, Conic),
                _ => Geometry
            };
            SetGeometry(next);
        }
        finally
        {
            _synchronizingGeometry = false;
        }
    }

    private bool SetGeometry(IGeometry geometry)
    {
        if (ReferenceEquals(_geometry, geometry)) return false;
        if (MutableGeometryParameters(_geometry) is { } previous)
            previous.PropertyChanged -= OnGeometryParametersChanged;
        _geometry = geometry;
        if (MutableGeometryParameters(geometry) is { } current)
            current.PropertyChanged += OnGeometryParametersChanged;
        RaisePropertyChanged(nameof(Geometry));
        return true;
    }

    private static StandardGeometry? MutableGeometryParameters(IGeometry geometry) => geometry switch
    {
        StandardGeometry standard => standard,
        StandardGratingGeometry grating => grating.Base,
        EvenAsphereGeometry even => even.Base,
        ConcentricZoneGeometry zones => zones.Inner.Base,
        IrregularGeometry irregular => irregular.Base,
        GridSagGeometry grid => grid.Base.Base,
        OddAsphereGeometry odd => odd.Base,
        NormalizedPolynomialGeometry polynomial => polynomial.Base,
        ForbesQGeometry forbes => forbes.Base,
        _ => null
    };

    private void OnGeometryParametersChanged(object? sender, PropertyChangedEventArgs args)
    {
        SynchronizeLegacyParametersFromGeometry(Geometry);
        RaisePropertyChanged(nameof(Geometry));
    }

    private void SynchronizeLegacyParametersFromGeometry(IGeometry geometry)
    {
        if (_synchronizingGeometry)
        {
            return;
        }

        _synchronizingGeometry = true;
        try
        {
            var parameters = geometry switch
            {
                StandardGeometry standard => (standard.Radius, standard.Conic),
                StandardGratingGeometry grating => (grating.Base.Radius, grating.Base.Conic),
                PlaneGeometry or PlaneGratingGeometry => (0.0, 0.0),
                EvenAsphereGeometry even => (even.Base.Radius, even.Base.Conic),
                FringeSagGeometry fringe => (fringe.Base.Base.Radius, fringe.Base.Base.Conic),
                ChebyshevSagGeometry chebyshev => (chebyshev.Base.Radius, 0.0),
                ConcentricZoneGeometry zones => (zones.Inner.Base.Radius, zones.Inner.Base.Conic),
                IrregularGeometry irregular => (irregular.Base.Radius, irregular.Base.Conic),
                GridSagGeometry grid => (grid.Base.Base.Radius, grid.Base.Base.Conic),
                OddAsphereGeometry odd => (odd.Base.Radius, odd.Base.Conic),
                NormalizedPolynomialGeometry polynomial => (polynomial.Base.Radius, polynomial.Base.Conic),
                ForbesQGeometry forbes => (forbes.Base.Radius, forbes.Base.Conic),
                ForbesNormalSlopeGeometry forbes => (forbes.Base.Radius, forbes.Base.Conic),
                BiconicGeometry biconic => (biconic.RadiusY, biconic.ConicY),
                SeparableBiconicGeometry biconic => (biconic.RadiusX, biconic.ConicX),
                ToroidalGeometry toroidal => (toroidal.TangentialRadius, toroidal.Conic),
                _ => (_radius, _conic)
            };
            SetProperty(ref _radius, parameters.Item1, nameof(Radius));
            SetProperty(ref _conic, parameters.Item2, nameof(Conic));
        }
        finally
        {
            _synchronizingGeometry = false;
        }
    }

    private static bool InteractionIsReflective(IInteractionModel interaction)
    {
        return interaction switch
        {
            RefractiveReflectiveInteractionModel model => model.IsReflective,
            ThinLensInteractionModel model => model.IsReflective,
            RuledGratingInteractionModel model => model.IsReflective,
            DiffractivePhaseInteractionModel model => model.IsReflective,
            DiffractiveInteractionModel model => model.IsReflective,
            PhaseInteractionModel model => model.IsReflective,
            _ => false
        };
    }

    private static IInteractionModel WithReflectivity(IInteractionModel interaction, bool isReflective)
    {
        return interaction switch
        {
            RefractiveReflectiveInteractionModel => new RefractiveReflectiveInteractionModel(isReflective),
            ThinLensInteractionModel model => new ThinLensInteractionModel(model.FocalLength, isReflective),
            RuledGratingInteractionModel model => new RuledGratingInteractionModel(model.LinesPerMicrometer, model.Order, isReflective),
            DiffractivePhaseInteractionModel model => new DiffractivePhaseInteractionModel(model.Profile.Clone(), isReflective),
            DiffractiveInteractionModel { GrooveFrequencyLinesPerMillimeter: double frequency } model =>
                new DiffractiveInteractionModel(frequency, model.Order ?? 1, isReflective),
            DiffractiveInteractionModel => new DiffractiveInteractionModel(isReflective),
            PhaseInteractionModel model => new PhaseInteractionModel(model.Profile.Clone(), isReflective),
            _ when isReflective => throw new InvalidOperationException(
                $"Interaction model '{interaction.Kind}' does not support reflection."),
            _ => interaction.Clone()
        };
    }

    public OpticalSurface Clone()
    {
        var clone = new OpticalSurface
        {
            Number = Number,
            Label = Label,
            SurfaceColor = SurfaceColor,
            Drawing = Drawing,
            Radius = Radius,
            Thickness = Thickness,
            Material = Material,
            Coating = Coating,
            SemiDiameter = SemiDiameter,
            ChipZone = ChipZone,
            MechanicalSemiDiameterSolveCode = MechanicalSemiDiameterSolveCode,
            SemiDiameterFixed = SemiDiameterFixed,
            SemiDiameterMaximum = SemiDiameterMaximum,
            SemiDiameterDefinesPhysicalAperture = SemiDiameterDefinesPhysicalAperture,
            Conic = Conic,
            ThermalExpansionPpmPerC = ThermalExpansionPpmPerC,
            IsStop = IsStop,
            IsReflective = IsReflective,
            RadiusVariable = RadiusVariable,
            ThicknessVariable = ThicknessVariable,
            Geometry = Geometry.Clone(),
            ShapeVariables = ShapeVariables,
            BlockedVariableProperties = BlockedVariableProperties,
            ParaxialSolves = ParaxialSolves,
            Placement = Placement,
            MaterialBefore = MaterialBefore.Clone(),
            MaterialAfter = MaterialAfter.Clone(),
            CoatingModel = CoatingModel.Clone(),
            InteractionModel = InteractionModel.Clone(),
            PhysicalAperture = PhysicalAperture?.Clone(),
            ScatteringModel = ScatteringModel?.Clone(),
            CoordinateSystem = CoordinateSystem
        };
        if (_mechanicalSemiDiameter is { } mechanicalSemiDiameter)
            clone.MechanicalSemiDiameter = mechanicalSemiDiameter;
        clone.RestoreCoatingReference(ReferencedCoating);
        return clone;
    }

    public override string ToString()
    {
        return $"{Number}: {Label}";
    }
}

public sealed record SurfaceParaxialSolves(
    double? FNumber = null, double? MarginalSlope = null,
    double? MarginalHeight = null, double PupilZone = 0);

public sealed record SurfaceRayTraceResult(
    RealRay Ray,
    RayTraceSample Sample,
    double OutgoingRefractiveIndex,
    IMaterial OutgoingMaterial,
    RayInteractionKind? InteractionKind,
    double CumulativePathLength,
    double CumulativeOpticalPathLength,
    bool StopTracing)
{
    public double RefractiveIndexAfter => OutgoingRefractiveIndex;
}

internal readonly record struct SurfaceRayTraceValueResult(
    RealRay Ray,
    RayTraceSampleValue Sample,
    double OutgoingRefractiveIndex,
    IMaterial OutgoingMaterial,
    RayInteractionKind? InteractionKind,
    double CumulativePathLength,
    double CumulativeOpticalPathLength,
    bool StopTracing);

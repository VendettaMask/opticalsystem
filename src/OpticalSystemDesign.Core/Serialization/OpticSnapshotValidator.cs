using System.Diagnostics.CodeAnalysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.Serialization;

public static class OpticSnapshotValidator
{
    public const int MinimumSupportedSchemaVersion = 1;
    public const int CurrentSchemaVersion = 18;
    public const int DefaultSchemaVersion = 15;

    internal static bool HasParaxialWorkingAperture(OpticSnapshot snapshot) =>
        Enum.TryParse<ApertureKind>(snapshot.Aperture?.Kind, out var kind)
        && kind == ApertureKind.ParaxialWorkingFNumber;

    internal static bool HasDynamicVariables(OpticSnapshot snapshot)
    {
        bool Model(ComponentSnapshot? component) => component is not null && (component.Kind == "model_glass" || component.Children?.Values.Any(Model) == true);
        return snapshot.Surfaces?.Any(surface => surface is not null && (surface.Placement?.Break is { } operation
                && (operation.ChiefRaySolves.Count > 0 || operation.Pickups.Count > 0)
            || Model(surface.Components?.MaterialBeforeComponent) || Model(surface.Components?.MaterialAfterComponent) || Model(surface.Components?.Coating))) == true;
    }

    private const int MaximumTopLevelItemCount = 100_000;
    private const int MaximumComponentNumberCount = 1_000_000;
    private const int MaximumComponentTextCount = 100_000;
    private const int MaximumComponentDepth = 32;
    private const int MaximumEncodedCollectionCount = 1_000_000;

    private static readonly IReadOnlySet<string> ApodizationKinds = Kinds(
        "zemax_pupil",
        "uniform",
        "gaussian",
        "cosine_squared",
        "hann",
        "polynomial",
        "super_gaussian",
        "tukey");

    private static readonly IReadOnlySet<string> GeometryKinds = Kinds(
        "plane",
        "tilted_plane",
        "irregular_sag",
        "grid_sag",
        "concentric_zones",
        "fringe_sag",
        "chebyshev_sag",
        "ternary_mirror_array_v1",
        "plane_grating",
        "standard_grating",
        "standard",
        "even_asphere",
        "odd_asphere",
        "extended_asphere",
        "extended_odd_asphere",
        "extended_polynomial",
        "biconic",
        "separable_biconic",
        "toroidal",
        "polynomial",
        "chebyshev",
        "zernike",
        "forbes_q");

    private static readonly IReadOnlySet<string> MaterialKinds = Kinds(
        "model_glass",
        "uniaxial",
        "gradient_index",
        "unresolved",
        "air",
        "pressure_air",
        "constant",
        "cauchy",
        "sellmeier",
        "polynomial_dispersion",
        "abbe",
        "catalog_glass",
        "tabulated_index",
        "catalog");

    private static readonly IReadOnlySet<string> CoatingKinds = Kinds(
        "none",
        "simple",
        "coherent_multilayer",
        "thin_film_stack",
        "approximate_transmission_ripple");

    private static readonly IReadOnlySet<string> InteractionKinds = Kinds(
        "birefringent_interface",
        "coordinate_reference",
        "reflective",
        "refractive",
        "thin_lens",
        "paraxial_lens",
        "ruled_grating",
        "diffractive_phase",
        "diffractive",
        "phase");

    private static readonly IReadOnlySet<string> ApertureKinds = Kinds(
        "circular",
        "annular",
        "circular_obscuration",
        "spider_obscuration",
        "offset_radial",
        "rectangular",
        "elliptical",
        "polygon",
        "file",
        "union",
        "intersection",
        "difference");

    private static readonly IReadOnlySet<string> ScatteringKinds = Kinds(
        "lambertian",
        "measured_bsdf",
        "main_ray_scatter_loss_approximation",
        "mean_measured_scatter_loss");

    private static readonly IReadOnlySet<string> PhaseProfileKinds = Kinds(
        "constant",
        "linear_grating",
        "radial",
        "normalized_radial",
        "dual_zone_radial",
        "two_point_hologram",
        "constructed_hologram",
        "grid",
        "polynomial_phase");

    private static readonly IReadOnlySet<string> PupilSamplingKinds = Kinds(
        "hexapolar",
        "gaussian_quad",
        "uniform");

    internal static bool CanUpgradeMeritOperand(MeritOperandSnapshot operand, IReadOnlySet<int> surfaces, int fieldCount, int wavelengthCount, IEnumerable<OpticalSystemDesign.Core.Domain.OpticalSurface> surfaceData)
    {
        // Native column mappings of these newly connected families are not verified.
        // Preserve imported compatibility rows; locally authored executable rows remain executable.
        if (ExtendedMeritFeatures.IsNativeOperand(operand.Type)) return false;
        if (ZemaxOperandRegistry.IsCoatingLayerConstraint(operand.Type.ToUpperInvariant())) return false;
        if (ZemaxOperandRegistry.IsGradientIndexControl(operand.Type.ToUpperInvariant())) return false;
        if (operand.Type.ToUpperInvariant() is "GBSD" or "GBSP" or "GBSR" or "GBSS" or "GBSW") return false;
        if (operand.Type.ToUpperInvariant() is "BIOC" or "BIOD") return false;
        if (operand.Type.ToUpperInvariant() is "RGLA" or "DISC") return false;
        if (operand.Type.ToUpperInvariant() is "POWF" or "POWP" or "POPD" or "POPI" or "FICP" or "ZPLM") return false;
        if (operand.Type.ToUpperInvariant() is "GPRT" or "GPRX" or "GPRY" or "GAOI" or "GPSX" or "GPSY" or "GPIM") return false;
        if (operand.Type.ToUpperInvariant() is "MCOV" or "MCOG" or "MCOL" or "CONF" or "ZTHI" or "SVIG" or "CODA" or "RRET" or "HYLD" or "BFSD" or "TSAG") return false;
        if (operand.Type.ToUpperInvariant() is "RELI" or "EFNO" or "DIST" or "DISA" or "MECA" or "ZERN" or "FDMO" or "FDRE" or "SPHS" or "PSLP" or "DPHS" or "QSLP" or "DENC" or "DENF" or "SSAG" or "SSLP" or "SCRV" or "GENC" or "GENF" or "ERFP" or "PRIM" or "IMSF" or "VOLU" or "TMAS" or "DSAG" or "DSLP" or "DCRV") return false;
        if (operand.Type.ToUpperInvariant() is "TCVA" or "TCGT" or "TCLT")
        {
            var number = operand.ZemaxIntegerParameters is { Count: > 0 } ? operand.ZemaxIntegerParameters[0] : operand.Surface;
            if (!surfaceData.Any(surface => surface.Number == number && surface.ThermalExpansionPpmPerC.HasValue))
                return false;
        }
        try
        {
            ValidateMeritOperands([operand with { CompatibilityOnly = false }], surfaces, fieldCount, wavelengthCount);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public static void Validate(OpticSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.SchemaVersion is < MinimumSupportedSchemaVersion or > CurrentSchemaVersion)
        {
            Invalid(
                "$.schemaVersion",
                $"schema version {snapshot.SchemaVersion} is not supported; expected "
                + $"{MinimumSupportedSchemaVersion} through {CurrentSchemaVersion}");
        }

        RequireText(snapshot.Name, "$.name");
        if (snapshot.SchemaVersion < 18 && snapshot.Surfaces?.Any(s => s?.ParaxialSolves is not null) == true)
            Invalid("$.schemaVersion", "paraxial solves require schema 18");
        if (snapshot.ImportedTolerances is { Count: > 0 } tolerances)
        {
            if (snapshot.SchemaVersion < 18) Invalid("$.schemaVersion", "imported tolerances require schema 18");
            if (tolerances.Count > 1000 || tolerances.Any(t => t is null || string.IsNullOrWhiteSpace(t.Code)
                || t.Code.Length > 32 || t.UnmappedSource?.Length > 4096
                || t.Comment is null || t.Comment.Length > 4096 || t.Comment.IndexOfAny(['\r', '\n', '\0']) >= 0
                || !double.IsFinite(t.Minimum) || !double.IsFinite(t.Maximum)))
                Invalid("$.importedTolerances", "invalid imported tolerance table");
        }
        if (snapshot.SchemaVersion < 17 && HasParaxialWorkingAperture(snapshot))
            Invalid("$.schemaVersion", "paraxial working F-number aperture requires schema 17");
        if (snapshot.SchemaVersion < 16 && snapshot.MeritAnalysisContext?.GeometricImage?.TraceSettings is not null)
            Invalid("$.schemaVersion", "geometric-image physical settings require schema 16");
        if (snapshot.SchemaVersion < 15 && ExtendedMeritFeatures.RequiresSchema15(snapshot))
            Invalid("$.schemaVersion", "extended native merit features require schema 15");
        if (snapshot.SchemaVersion < 15 && snapshot.MeritAnalysisContext?.RequiresExtendedZplLanguage == true)
            Invalid("$.schemaVersion", "extended ZPL language requires schema 15");
        if (snapshot.SchemaVersion < 14 && snapshot.MeritAnalysisContext?.ZplMacros is not null)
            Invalid("$.schemaVersion", "saved ZPL macros require schema 14");
        if (snapshot.SchemaVersion < 13 && snapshot.MeritAnalysisContext?.PhysicalOptics is not null)
            Invalid("$.schemaVersion", "physical-optics settings require schema 13");
        if (snapshot.SchemaVersion < 12 && snapshot.MeritAnalysisContext is not null)
            Invalid("$.schemaVersion", "saved merit analysis inputs require schema 12");
        try { snapshot.MeritAnalysisContext?.Validate(); }
        catch (ArgumentException exception) { Invalid("$.meritAnalysisContext", exception.Message); }
        if (snapshot.SchemaVersion < 11 && HasDynamicVariables(snapshot)) Invalid("$.schemaVersion", "model glasses and dynamic coordinate solves require schema 11");
        if (!Enum.IsDefined(snapshot.LensLengthUnit)) Invalid("$.lensLengthUnit", "unknown prescription length unit");
        if (snapshot.SchemaVersion < 9 && snapshot.LensLengthUnit != LensLengthUnit.Millimeter)
            Invalid("$.lensLengthUnit", "prescription units require schema 9");
        if (snapshot.ImportVariableWarnings is { } importWarnings)
        {
            if (snapshot.SchemaVersion < 8 && importWarnings.Count > 0) Invalid("$.importVariableWarnings", "variable import diagnostics require schema 8");
            if (importWarnings.Count > MaximumTopLevelItemCount || importWarnings.Any(warning => string.IsNullOrWhiteSpace(warning) || warning.Length > 4096))
                Invalid("$.importVariableWarnings", "invalid variable import diagnostic");
        }
        ValidateSystemAperture(snapshot.Aperture);
        ValidateGlassCatalogs(snapshot.GlassCatalogs);

        if (!Enum.TryParse<FieldDefinitionKind>(
                snapshot.FieldDefinition,
                ignoreCase: false,
                out _))
        {
            Invalid("$.fieldDefinition", $"'{snapshot.FieldDefinition}' is not a supported field definition");
        }

        ValidateEnvironment(snapshot.Environment);
        if (snapshot.Polarization is { } polarization)
        {
            if (polarization.ReferenceAxis is not ("X" or "Y" or "Z"))
                Invalid("$.polarization.referenceAxis", "expected X, Y or Z");
            try
            {
                new SystemPolarization(polarization.Unpolarized, polarization.Jx, polarization.Jy,
                    polarization.XPhaseDegrees, polarization.YPhaseDegrees,
                    Enum.Parse<PolarizationReferenceAxis>(polarization.ReferenceAxis)).Validate();
            }
            catch (ArgumentException error) { Invalid("$.polarization", error.Message); }
        }
        ValidateComponent(snapshot.Apodization, ComponentRole.Apodization, "$.apodization", 0);

        if (snapshot.Fields is not { Count: > 0 })
        {
            Invalid("$.fields", "at least one field is required");
        }

        if (snapshot.Fields.Count > MaximumTopLevelItemCount)
        {
            Invalid("$.fields", "the field table is too large");
        }

        for (var index = 0; index < snapshot.Fields.Count; index++)
        {
            ValidateField(snapshot.Fields[index], index);
        }

        if (snapshot.Wavelengths is not { Count: > 0 })
        {
            Invalid("$.wavelengths", "at least one wavelength is required");
        }

        if (snapshot.Wavelengths.Count > MaximumTopLevelItemCount)
        {
            Invalid("$.wavelengths", "the wavelength table is too large");
        }

        var primaryCount = 0;
        for (var index = 0; index < snapshot.Wavelengths.Count; index++)
        {
            var wavelength = snapshot.Wavelengths[index];
            ValidateWavelength(wavelength, index);
            if (wavelength.IsPrimary)
            {
                primaryCount++;
            }
        }

        if (primaryCount != 1)
        {
            Invalid("$.wavelengths", "exactly one primary wavelength is required");
        }

        if (snapshot.Surfaces is not { Count: > 0 })
        {
            Invalid("$.surfaces", "at least one surface is required");
        }

        if (snapshot.Surfaces.Count > MaximumTopLevelItemCount)
        {
            Invalid("$.surfaces", "the surface table is too large");
        }

        var surfaceNumbers = new HashSet<int>();
        if (snapshot.Surfaces.Any(surface => surface is null)) Invalid("$.surfaces", "null surface");
        if (snapshot.Surfaces.Any(surface => surface.Placement is not null)
            && (snapshot.SchemaVersion < 10 || snapshot.Surfaces.Any(surface => surface.Placement is null)
                || snapshot.Surfaces[0].Placement!.Break is not null))
            Invalid("$.surfaces.placement", "coordinate dependencies require a complete schema 10 chain");
        for (var index = 0; index < snapshot.Surfaces.Count; index++)
        {
            var surface = snapshot.Surfaces[index];
            ValidateSurface(surface, index);
            if (surface.Placement is { } placement)
            {
                var values = new[] { placement.X, placement.Y, placement.Z, placement.RotationX, placement.RotationY, placement.RotationZ, placement.ObjectDistanceAtImport };
                if (values.Any(value => !double.IsFinite(value))) Invalid($"$.surfaces[{index}].placement", "non-finite coordinate dependency");
                if (placement.Break is { } operation && (surface.Components?.InteractionKind != "coordinate_reference"
                    || new[] { operation.X, operation.Y, operation.TiltX, operation.TiltY, operation.TiltZ }.Any(value => !double.IsFinite(value))))
                    Invalid($"$.surfaces[{index}].placement.break", "invalid coordinate operation");
                if (placement.Break?.Return is { } frameReturn && (snapshot.SchemaVersion < 11 || frameReturn.SurfaceNumber < 0
                    || frameReturn.SurfaceNumber >= index || !Enum.IsDefined(frameReturn.Mode)))
                    Invalid($"$.surfaces[{index}].placement.break.return", "coordinate return requires an earlier surface and schema 11");
                if (placement.Break is { } dependency)
                {
                    if (dependency.Pickups.Any(p => p.Parameter is < 0 or > 4 || p.SourceParameter is < 0 or > 4
                        || p.SourceSurface < 0 || p.SourceSurface >= index || snapshot.Surfaces[p.SourceSurface].Placement?.Break is null
                        || !double.IsFinite(p.Scale) || !double.IsFinite(p.Offset))
                        || dependency.Pickups.Select(p => p.Parameter).Distinct().Count() != dependency.Pickups.Count
                        || dependency.ChiefRaySolves.Any(s => s.Parameter is < 0 or > 3 || s.FieldNumber < 1 || s.FieldNumber > snapshot.Fields.Count
                            || s.WavelengthNumber < 0 || s.WavelengthNumber > snapshot.Wavelengths.Count)
                        || dependency.ChiefRaySolves.Select(s => s.Parameter).Distinct().Count() != dependency.ChiefRaySolves.Count
                        || dependency.ChiefRaySolves.Any(s => dependency.Pickups.Any(p => p.Parameter == s.Parameter)))
                        Invalid($"$.surfaces[{index}].placement.break", "invalid coordinate parameter dependency");
                }
            }
            if (snapshot.SchemaVersion < 10 && surface.ShapeVariables?.Any(Services.SurfaceShapeParameters.IsAdditionalVariableName) == true)
                Invalid($"$.surfaces[{index}]", "extended surface variables require schema 10");
            if (surface.BlockedVariableProperties is { Count: > 0 } blocked)
            {
                if (snapshot.SchemaVersion < 8 || blocked.Count > 8192 || blocked.Distinct(StringComparer.Ordinal).Count() != blocked.Count
                    || blocked.Any(property => property is not ("radius" or "thickness" or "conic" or "semiDiameter")
                        && !Services.SurfaceShapeParameters.IsShapeProperty(property) && !Services.GradientIndexParameters.IsGradientProperty(property) && !Services.ModelGlassParameters.IsProperty(property)))
                    Invalid($"$.surfaces[{index}].blockedVariableProperties", "invalid unsupported variable dependency");
            }
            if (surface.ShapeVariables is { Count: > 0 } shapeVariables)
            {
                if (snapshot.SchemaVersion < 7) Invalid($"$.surfaces[{index}].shapeVariables", "shape variables require schema version 7");
                try
                {
                    var model = new OpticalSurface
                    {
                        Radius = surface.Radius,
                        Conic = surface.Conic,
                        Geometry = surface.Components?.Geometry is { } geometry
                            ? ComponentSnapshotFactory.ToGeometry(geometry, surface.Radius, surface.Conic)
                            : new Geometries.StandardGeometry(surface.Radius, surface.Conic),
                        InteractionModel = ComponentSnapshotFactory.ToInteraction(surface.Components?.Interaction, surface.IsReflective),
                        Placement = surface.Placement,
                        ShapeVariables = shapeVariables
                    };
                    foreach (var parameter in shapeVariables) _ = Services.SurfaceShapeParameters.Read(model, parameter);
                }
                catch (ArgumentException) { Invalid($"$.surfaces[{index}].shapeVariables", "invalid, duplicate or unavailable shape coefficient"); }
            }
            if (!surfaceNumbers.Add(surface.Number))
            {
                Invalid($"$.surfaces[{index}].number", $"surface number {surface.Number} is duplicated");
            }

            if (surface.Number != index)
            {
                Invalid(
                    $"$.surfaces[{index}].number",
                    $"surface numbers must be contiguous and ordered from 0; expected {index}");
            }
        }

        ValidatePickups(snapshot.RadiusPickups, surfaceNumbers, "$.radiusPickups");
        ValidatePickups(snapshot.ThicknessPickups, surfaceNumbers, "$.thicknessPickups", allowOffset: true);
        ValidatePickups(snapshot.SemiDiameterPickups, surfaceNumbers, "$.semiDiameterPickups", allowOffset: false);
        ValidateSolveSettings(snapshot.SolveSettings);
        ValidateMeritOperands(
            snapshot.MeritOperands,
            surfaceNumbers,
            snapshot.Fields.Count,
            snapshot.Wavelengths.Count);
    }

    private static void ValidateSystemAperture(ApertureSnapshot? aperture)
    {
        if (aperture is null)
        {
            return;
        }

        if (!Enum.TryParse<ApertureKind>(aperture.Kind, ignoreCase: false, out var kind) || !Enum.IsDefined(kind))
        {
            Invalid("$.aperture.kind", $"'{aperture.Kind}' is not a supported aperture kind");
        }

        RequireFinitePositive(aperture.Value, "$.aperture.value");
        if (kind == ApertureKind.ObjectConeAngle && aperture.Value > 180)
            Invalid("$.aperture.value", "object cone half-angle must not exceed 180 degrees");
    }

    private static void ValidateGlassCatalogs(IReadOnlyList<string>? catalogs)
    {
        if (catalogs is null)
        {
            return;
        }

        if (catalogs.Count > MaximumTopLevelItemCount)
        {
            Invalid("$.glassCatalogs", "the glass-catalog list is too large");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < catalogs.Count; index++)
        {
            RequireText(catalogs[index], $"$.glassCatalogs[{index}]");
            if (!names.Add(catalogs[index]))
            {
                Invalid(
                    $"$.glassCatalogs[{index}]",
                    $"glass catalog '{catalogs[index]}' is duplicated");
            }
        }
    }

    private static void ValidateEnvironment(EnvironmentSnapshot? environment)
    {
        if (environment is null)
        {
            return;
        }

        RequireFinite(environment.TemperatureCelsius, "$.environment.temperatureCelsius");
        if (!Domain.OpticalEnvironment.IsValidTemperature(environment.TemperatureCelsius))
            Invalid("$.environment.temperatureCelsius", "temperature outside the air dispersion model");
        RequireFiniteNonNegative(
            environment.PressureAtmospheres,
            "$.environment.pressureAtmospheres");
    }

    private static void ValidateField(FieldPointSnapshot? field, int index)
    {
        var path = $"$.fields[{index}]";
        if (field is null)
        {
            Invalid(path, "field entries cannot be null");
        }

        RequireText(field.Label, $"{path}.label");
        RequireFinite(field.XAngleDegrees, $"{path}.xAngleDegrees");
        RequireFinite(field.YAngleDegrees, $"{path}.yAngleDegrees");
        RequireFiniteNonNegative(field.Weight, $"{path}.weight");
        RequireFinite(field.VignetteFactorX, $"{path}.vignetteFactorX");
        RequireFinite(field.VignetteFactorY, $"{path}.vignetteFactorY");
        RequireFinite(field.VignetteDecenterX, $"{path}.vignetteDecenterX");
        RequireFinite(field.VignetteDecenterY, $"{path}.vignetteDecenterY");
        RequireFinite(field.VignetteAngleDegrees, $"{path}.vignetteAngleDegrees");
    }

    private static void ValidateWavelength(WavelengthSnapshot? wavelength, int index)
    {
        var path = $"$.wavelengths[{index}]";
        if (wavelength is null)
        {
            Invalid(path, "wavelength entries cannot be null");
        }

        RequireText(wavelength.Label, $"{path}.label");
        RequireFinitePositive(wavelength.Nanometers, $"{path}.nanometers");
        RequireFiniteNonNegative(wavelength.Weight, $"{path}.weight");
    }

    private static void ValidateSurface(SurfaceSnapshot? surface, int index)
    {
        var path = $"$.surfaces[{index}]";
        if (surface is null)
        {
            Invalid(path, "surface entries cannot be null");
        }

        RequireText(surface.Label, $"{path}.label");
        if (double.IsNaN(surface.Radius))
        {
            Invalid($"{path}.radius", "radius cannot be NaN");
        }

        if (index != 0 || !double.IsPositiveInfinity(surface.Thickness))
        {
            RequireFinite(surface.Thickness, $"{path}.thickness");
        }
        RequireText(surface.Material, $"{path}.material");
        RequireText(surface.Coating, $"{path}.coating");
        try { SurfaceDisplayColor.Normalize(surface.SurfaceColor); }
        catch (ArgumentException) { Invalid($"{path}.surfaceColor", "color must be #RRGGBB"); }
        try { surface.Drawing?.Validated(); }
        catch (ArgumentException) { Invalid($"{path}.drawing", "invalid surface drawing settings"); }
        RequireFiniteNonNegative(surface.SemiDiameter, $"{path}.semiDiameter");
        RequireFiniteNonNegative(surface.ChipZone, $"{path}.chipZone");
        RequireFinite(surface.SemiDiameter + surface.ChipZone, $"{path}.chipZone");
        if (surface.MechanicalSemiDiameter is { } mechanicalSemiDiameter)
            RequireFiniteNonNegative(mechanicalSemiDiameter, $"{path}.mechanicalSemiDiameter");
        if (surface.MechanicalSemiDiameterSolveCode < 0)
            Invalid($"{path}.mechanicalSemiDiameterSolveCode", "solve code cannot be negative");
        if (surface.ParaxialSolves is { } solves)
        {
            if (solves.FNumber is { } fNumber && (!double.IsFinite(fNumber) || fNumber == 0 || solves.MarginalSlope.HasValue))
                Invalid($"{path}.paraxialSolves", "invalid or conflicting curvature solve");
            if (solves.MarginalSlope is { } slope) RequireFinite(slope, $"{path}.paraxialSolves.marginalSlope");
            if (solves.MarginalHeight is { } height) RequireFinite(height, $"{path}.paraxialSolves.marginalHeight");
            RequireFinite(solves.PupilZone, $"{path}.paraxialSolves.pupilZone");
        }
        RequireFinite(surface.Conic, $"{path}.conic");
        if (surface.ThermalExpansionPpmPerC is { } thermalExpansion)
            RequireFinite(thermalExpansion, $"{path}.thermalExpansionPpmPerC");

        if (surface.CoordinateSystem is { } coordinate)
        {
            RequireFinite(coordinate.OriginX, $"{path}.coordinateSystem.originX");
            RequireFinite(coordinate.OriginY, $"{path}.coordinateSystem.originY");
            RequireFinite(coordinate.OriginZ, $"{path}.coordinateSystem.originZ");
            RequireFinite(
                coordinate.RotationXDegrees,
                $"{path}.coordinateSystem.rotationXDegrees");
            RequireFinite(
                coordinate.RotationYDegrees,
                $"{path}.coordinateSystem.rotationYDegrees");
            RequireFinite(
                coordinate.RotationZDegrees,
                $"{path}.coordinateSystem.rotationZDegrees");
        }

        if (surface.Components is { } components)
        {
            ValidateSurfaceComponents(components, $"{path}.components");
            ValidateSurfaceComponentConsistency(surface, path);
            if (ExtendedMeritFeatures.HasConstruction(surface) && (components.InteractionKind != "diffractive_phase"
                || components.GeometryKind != "plane" && !(components.GeometryKind == "standard" && (surface.Radius == 0 || double.IsInfinity(surface.Radius)))))
                Invalid(path, "construction holograms currently require a planar diffractive surface");
        }
    }

    private static void ValidateSurfaceComponents(
        SurfaceComponentSnapshot components,
        string path)
    {
        RequireText(components.GeometryKind, $"{path}.geometryKind");
        if (!GeometryKinds.Contains(components.GeometryKind)
            && components.Geometry is null)
        {
            Invalid(
                $"{path}.geometry",
                "unknown geometry kinds must include an opaque component payload");
        }
        RequireText(components.MaterialBefore, $"{path}.materialBefore");
        RequireText(components.MaterialAfter, $"{path}.materialAfter");
        RequireKnownKind(components.CoatingKind, CoatingKinds, $"{path}.coatingKind");
        RequireKnownKind(
            components.InteractionKind,
            InteractionKinds,
            $"{path}.interactionKind");
        RequireOptionalKnownKind(
            components.PhysicalApertureKind,
            ApertureKinds,
            $"{path}.physicalApertureKind");
        RequireOptionalKnownKind(
            components.ScatteringKind,
            ScatteringKinds,
            $"{path}.scatteringKind");

        ValidateComponent(components.Geometry, ComponentRole.Geometry, $"{path}.geometry", 0);
        ValidateComponent(
            components.MaterialBeforeComponent,
            ComponentRole.Material,
            $"{path}.materialBeforeComponent",
            0);
        ValidateComponent(
            components.MaterialAfterComponent,
            ComponentRole.Material,
            $"{path}.materialAfterComponent",
            0);
        ValidateComponent(components.Coating, ComponentRole.Coating, $"{path}.coating", 0);
        ValidateComponent(
            components.Interaction,
            ComponentRole.Interaction,
            $"{path}.interaction",
            0);
        ValidateComponent(
            components.PhysicalAperture,
            ComponentRole.Aperture,
            $"{path}.physicalAperture",
            0);
        ValidateComponent(
            components.Scattering,
            ComponentRole.Scattering,
            $"{path}.scattering",
            0);

        if (components.PhysicalAperture is null
            && components.PhysicalApertureKind is "union" or "intersection" or "difference")
        {
            Invalid(
                $"{path}.physicalAperture",
                "boolean apertures must include their left and right components");
        }
    }

    private static void ValidateSurfaceComponentConsistency(
        SurfaceSnapshot surface,
        string path)
    {
        var components = surface.Components!;
        var normalized = SurfaceSnapshotCompatibility.NormalizeLegacyFromComponents(surface);
        var normalizedComponents = normalized.Components!;

        RequireSameKind(
            components.GeometryKind,
            components.Geometry?.Kind,
            $"{path}.components.geometryKind");
        RequireSameKind(
            components.CoatingKind,
            components.Coating?.Kind,
            $"{path}.components.coatingKind");
        RequireSameKind(
            components.InteractionKind,
            components.Interaction?.Kind,
            $"{path}.components.interactionKind");
        RequireSameKind(
            components.PhysicalApertureKind,
            components.PhysicalAperture?.Kind,
            $"{path}.components.physicalApertureKind");
        RequireSameKind(
            components.ScatteringKind,
            components.Scattering?.Kind,
            $"{path}.components.scatteringKind");
        RequireSameText(
            components.MaterialBefore,
            normalizedComponents.MaterialBefore,
            $"{path}.components.materialBefore");
        RequireSameText(
            components.MaterialAfter,
            normalizedComponents.MaterialAfter,
            $"{path}.components.materialAfter");

        if (SurfaceSnapshotCompatibility.LegacyRadiusConic(
                components.Geometry,
                out _,
                out _))
        {
            RequireSameNumber(surface.Radius, normalized.Radius, $"{path}.radius");
            RequireSameNumber(surface.Conic, normalized.Conic, $"{path}.conic");
        }

        if (surface.IsReflective != normalized.IsReflective)
        {
            Invalid(
                $"{path}.isReflective",
                "the legacy reflective flag contradicts the interaction component");
        }

        RequireSameText(surface.Material, normalized.Material, $"{path}.material");
        RequireSameText(surface.Coating, normalized.Coating, $"{path}.coating");
    }

    private static void ValidatePickups(
        IReadOnlyList<RadiusPickupSnapshot>? pickups,
        IReadOnlySet<int> surfaceNumbers,
        string collectionPath)
    {
        if (pickups is null)
        {
            return;
        }

        if (pickups.Count > MaximumTopLevelItemCount)
        {
            Invalid(collectionPath, "the pickup table is too large");
        }

        for (var index = 0; index < pickups.Count; index++)
        {
            var pickup = pickups[index];
            var path = $"{collectionPath}[{index}]";
            if (pickup is null)
            {
                Invalid(path, "pickup entries cannot be null");
            }

            RequireSurfaceReference(
                pickup.SourceSurface,
                surfaceNumbers,
                $"{path}.sourceSurface");
            RequireSurfaceReference(
                pickup.TargetSurface,
                surfaceNumbers,
                $"{path}.targetSurface");
            RequireFinite(pickup.Scale, $"{path}.scale");
            RequireFinite(pickup.Offset, $"{path}.offset");
        }
    }

    private static void ValidatePickups(
        IReadOnlyList<SurfaceValuePickupSnapshot>? pickups,
        IReadOnlySet<int> surfaceNumbers,
        string collectionPath,
        bool allowOffset)
    {
        if (pickups is null) return;
        if (pickups.Count > MaximumTopLevelItemCount)
            Invalid(collectionPath, "the pickup table is too large");

        for (var index = 0; index < pickups.Count; index++)
        {
            var pickup = pickups[index];
            var path = $"{collectionPath}[{index}]";
            if (pickup is null) Invalid(path, "pickup entries cannot be null");
            RequireSurfaceReference(pickup.SourceSurface, surfaceNumbers, $"{path}.sourceSurface");
            RequireSurfaceReference(pickup.TargetSurface, surfaceNumbers, $"{path}.targetSurface");
            if (pickup.SourceSurface >= pickup.TargetSurface)
                Invalid($"{path}.sourceSurface", "pickup sources must precede their targets");
            RequireFinite(pickup.Scale, $"{path}.scale");
            RequireFinite(pickup.Offset, $"{path}.offset");
            if (!allowOffset && pickup.Offset != 0)
                Invalid($"{path}.offset", "semi-diameter pickups do not support offsets");
        }
    }

    private static void ValidateSolveSettings(SolveSettingsSnapshot? solveSettings)
    {
        if (solveSettings is not null)
        {
            RequireFinite(
                solveSettings.DesiredBackFocus,
                "$.solveSettings.desiredBackFocus");
        }
    }

    private static void ValidateMeritOperands(
        IReadOnlyList<MeritOperandSnapshot>? operands,
        IReadOnlySet<int> surfaceNumbers,
        int fieldCount,
        int wavelengthCount)
    {
        if (operands is null)
        {
            return;
        }

        if (operands.Count > MaximumTopLevelItemCount)
        {
            Invalid("$.meritOperands", "the merit operand table is too large");
        }

        for (var index = 0; index < operands.Count; index++)
        {
            var operand = operands[index];
            var path = $"$.meritOperands[{index}]";
            if (operand is null)
            {
                Invalid(path, "merit operand entries cannot be null");
            }

            var canonicalType = (operand.Type ?? string.Empty).Trim().ToUpperInvariant();
            if (canonicalType.Length == 0
                || !MeritFunctionCatalog.Types.Any(type => type.Code == canonicalType))
            {
                Invalid($"{path}.type", $"'{operand.Type}' is not a supported merit operand type");
            }

            if (!operand.CompatibilityOnly
                && !MeritFunctionCatalog.HasOpaqueZemaxParameters(canonicalType))
            {
                var descriptor = ZemaxOperandRegistry.TryGet(canonicalType, out var zemaxDescriptor)
                    ? zemaxDescriptor
                    : null;
                var surfaceSlotIsReference = descriptor is null
                    || descriptor.UsesSlotAs("Int1", ZemaxOperandParameterValueKind.Surface);
                var fieldSlotIsReference = descriptor is null
                    || descriptor.Parameters.Any(p => p.Slot.StartsWith("Data", StringComparison.Ordinal) && p.ValueKind == ZemaxOperandParameterValueKind.Field);
                var signedWave = descriptor?.UsesSlotAs("Int2", ZemaxOperandParameterValueKind.SignedWavelength) == true;
                int WaveReference(int value)
                {
                    if (!signedWave) return value;
                    // Zero remains a storable editing placeholder. DISG evaluation
                    // reports it as unsupported until the user selects a wavelength.
                    if (value == int.MinValue)
                        Invalid($"{path}.wavelength", "signed wavelength magnitude is outside the valid range");
                    return Math.Abs(value);
                }
                if (descriptor?.UsesSlotAs("Int1", ZemaxOperandParameterValueKind.Field) == true)
                {
                    var rawField = operand.ZemaxIntegerParameters is { Count: > 0 }
                        ? operand.ZemaxIntegerParameters[0] : operand.Field;
                    RequireOneBasedReferenceOrDefault(rawField, fieldCount, $"{path}.zemaxIntegerParameters[0]");
                }
                if (descriptor?.UsesSlotAs("Int1", ZemaxOperandParameterValueKind.Wavelength) == true)
                {
                    var rawWave = operand.ZemaxIntegerParameters is { Count: > 0 }
                        ? operand.ZemaxIntegerParameters[0] : operand.Wavelength;
                    RequireOneBasedReferenceOrDefault(rawWave, wavelengthCount, $"{path}.zemaxIntegerParameters[0]");
                }
                if (descriptor?.UsesSlotAs("Int2", ZemaxOperandParameterValueKind.Field) == true)
                {
                    var rawField = operand.ZemaxIntegerParameters is { Count: > 1 }
                        ? operand.ZemaxIntegerParameters[1] : operand.Field;
                    RequireOneBasedReferenceOrDefault(rawField, fieldCount, $"{path}.zemaxIntegerParameters[1]");
                }
                var wavelengthSlotIsReference = signedWave || descriptor is null
                    || descriptor.UsesSlotAs("Int2", ZemaxOperandParameterValueKind.Wavelength);
                var secondSlotIsEndSurface = descriptor?.UsesSlotAs(
                    "Int2",
                    ZemaxOperandParameterValueKind.EndSurface) == true;

                var rawSurface = operand.ZemaxIntegerParameters is { Count: > 0 }
                    ? operand.ZemaxIntegerParameters[0] : operand.Surface;
                if (surfaceSlotIsReference
                    && (rawSurface < 0
                        || (rawSurface > 0 && !surfaceNumbers.Contains(rawSurface))))
                {
                    Invalid(
                        $"{path}.surface",
                        $"surface reference {rawSurface} does not exist");
                }

                if (canonicalType is "RADI" or "THIC"
                    && !surfaceNumbers.Contains(operand.Surface))
                {
                    Invalid(
                        $"{path}.surface",
                        $"operand {canonicalType} requires an existing surface");
                }

                var rawEndSurface = operand.ZemaxIntegerParameters is { Count: > 1 }
                    ? operand.ZemaxIntegerParameters[1] : operand.Wavelength;
                if (secondSlotIsEndSurface
                    && (rawEndSurface < 0
                        || (rawEndSurface > 0 && !surfaceNumbers.Contains(rawEndSurface))))
                {
                    Invalid(
                        $"{path}.wavelength",
                        $"end-surface reference {rawEndSurface} does not exist");
                }

                if (descriptor?.Parameters.Count > 6 && (operand.ZemaxDataParameters?.Count ?? 0) < descriptor.Parameters.Count - 2)
                    Invalid($"{path}.zemaxDataParameters", $"all {descriptor.Parameters.Count} parameters are required; unverified ZMX extended rows remain read-only");

                if (canonicalType is "MNRE" or "MNRI" or "MXRE" or "MXRI")
                {
                    var rawWave = operand.ZemaxDataParameters![0];
                    if (!double.IsFinite(rawWave) || rawWave != Math.Truncate(rawWave) || rawWave < 0 || rawWave > wavelengthCount)
                        Invalid($"{path}.zemaxDataParameters[0]", "wavelength must be an existing integer index or zero");
                }

                if (fieldSlotIsReference)
                {
                    foreach (var parameter in descriptor?.Parameters.Where(p => p.Slot.StartsWith("Data", StringComparison.Ordinal)
                                 && p.ValueKind == ZemaxOperandParameterValueKind.Field) ?? [])
                    {
                        var slot = int.Parse(parameter.Slot.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture) - 1;
                        if (operand.ZemaxDataParameters is null || operand.ZemaxDataParameters.Count <= slot) continue;
                        var rawField = operand.ZemaxDataParameters[slot];
                        RequireFinite(rawField, $"{path}.zemaxDataParameters[{slot}]");
                        if (rawField != Math.Truncate(rawField) || rawField < 0 || rawField > fieldCount)
                            Invalid($"{path}.zemaxDataParameters[{slot}]", "field reference must be an existing integer index or zero");
                    }
                    RequireOneBasedReferenceOrDefault(operand.Field, fieldCount, $"{path}.field");
                }

                if (wavelengthSlotIsReference)
                {
                    if (operand.ZemaxIntegerParameters is { Count: > 1 })
                    {
                        // Evaluation uses the raw Int2 when present. A stale legacy
                        // Wavelength alias must not make an invalid row upgradeable.
                        RequireOneBasedReferenceOrDefault(
                            WaveReference(operand.ZemaxIntegerParameters[1]),
                            wavelengthCount,
                            $"{path}.zemaxIntegerParameters[1]");
                    }
                    RequireOneBasedReferenceOrDefault(
                        WaveReference(operand.Wavelength),
                        wavelengthCount,
                        $"{path}.wavelength");
                }
            }
            RequireFinite(operand.Hx, $"{path}.hx");
            RequireFinite(operand.Hy, $"{path}.hy");
            RequireFinite(operand.Px, $"{path}.px");
            RequireFinite(operand.Py, $"{path}.py");
            RequireFinite(operand.Target, $"{path}.target");
            RequireFinite(operand.Weight, $"{path}.weight");
            RequireText(operand.Comment, $"{path}.comment");
            if (operand.ZemaxIntegerParameters is { Count: > 16 })
            {
                Invalid(
                    $"{path}.zemaxIntegerParameters",
                    "no more than 16 raw integer parameters are allowed");
            }
            if (operand.ZemaxDataParameters is { Count: > 16 })
            {
                Invalid(
                    $"{path}.zemaxDataParameters",
                    "no more than 16 raw data parameters are allowed");
            }
            for (var parameterIndex = 0;
                 parameterIndex < (operand.ZemaxDataParameters?.Count ?? 0);
                 parameterIndex++)
            {
                RequireFinite(
                    operand.ZemaxDataParameters![parameterIndex],
                    $"{path}.zemaxDataParameters[{parameterIndex}]");
            }

            if (operand.PupilRings is < 1 or > 20)
            {
                Invalid($"{path}.pupilRings", "pupil ring count must be in [1, 20]");
            }

            if (operand.PupilArms is < 3 or > 36)
            {
                Invalid($"{path}.pupilArms", "pupil arm count must be in [3, 36]");
            }

            RequireFinite(operand.PupilObscuration, $"{path}.pupilObscuration");
            if (operand.PupilObscuration is < 0 or > 0.95)
            {
                Invalid(
                    $"{path}.pupilObscuration",
                    "pupil obscuration must be in [0, 0.95]");
            }

            RequireKnownKind(
                operand.PupilSampling,
                PupilSamplingKinds,
                $"{path}.pupilSampling",
                ignoreCase: true);
            RequireFiniteNonNegative(operand.SpatialFrequency, $"{path}.spatialFrequency");
        }
    }

    private static void ValidateComponent(
        ComponentSnapshot? component,
        ComponentRole role,
        string path,
        int depth)
    {
        if (component is null)
        {
            return;
        }

        if (depth > MaximumComponentDepth)
        {
            Invalid(path, "component nesting is too deep");
        }

        var opaqueGeometry = role == ComponentRole.Geometry
            && !GeometryKinds.Contains(component.Kind);
        if (opaqueGeometry)
        {
            RequireText(component.Kind, $"{path}.kind");
        }
        else
        {
            RequireKnownKind(component.Kind, AllowedKinds(role), $"{path}.kind");
        }
        if (component.Numbers is null)
        {
            Invalid($"{path}.numbers", "the numeric component table cannot be null");
        }

        if (component.Text is null)
        {
            Invalid($"{path}.text", "the text component table cannot be null");
        }

        if (component.Numbers.Count > MaximumComponentNumberCount)
        {
            Invalid($"{path}.numbers", "the numeric component table is too large");
        }

        if (component.Text.Count > MaximumComponentTextCount)
        {
            Invalid($"{path}.text", "the text component table is too large");
        }

        foreach (var item in component.Numbers)
        {
            if (double.IsNaN(item.Value)
                || (double.IsInfinity(item.Value)
                    && !AllowsInfinity(role, component.Kind, item.Key, item.Value)))
            {
                Invalid(
                    $"{path}.numbers['{item.Key}']",
                    "the component value is not finite");
            }
        }

        foreach (var item in component.Text)
        {
            if (item.Value is null)
            {
                Invalid($"{path}.text['{item.Key}']", "component text values cannot be null");
            }
        }

        if (opaqueGeometry)
        {
            ValidateOpaqueChildren(component.Children, path, depth);
            return;
        }

        ValidateEncodedCollectionSizes(component, role, path);
        if (role == ComponentRole.Material && component.Kind == "pressure_air")
        {
            RequireNumberKey(component, "pressureAtmospheres", path);
            if (component.Numbers["pressureAtmospheres"] < 0)
                Invalid(path, "air pressure must be non-negative");
        }
        if (role == ComponentRole.Material && component.Kind == "tabulated_index")
        {
            try { _ = ComponentSnapshotFactory.ToMaterial(component, "", new Materials.MaterialRegistry()); }
            catch (Exception exception) when (exception is ArgumentException or KeyNotFoundException or InvalidOperationException)
            { Invalid(path, exception.Message); }
        }
        if (role == ComponentRole.Material && component.Kind == "gradient_index")
        {
            try { _ = ComponentSnapshotFactory.ToGradientIndex(component); }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or InvalidDataException)
            { Invalid(path, exception.Message); }
            return; // Strict GRIN decoder validates the optional dispersion child in full.
        }
        if (role == ComponentRole.Material && component.Kind == "model_glass")
        {
            try { _ = ComponentSnapshotFactory.ToModelGlass(component); }
            catch (Exception exception) when (exception is ArgumentException or InvalidDataException or KeyNotFoundException)
            { Invalid(path, exception.Message); }
            return;
        }
        if (role == ComponentRole.Apodization && component.Kind == "zemax_pupil")
        {
            RequireNumberKey(component, "type", path);
            RequireNumberKey(component, "factor", path);
            if (component.Numbers["type"] is not (0 or 1 or 2) || component.Numbers["factor"] < 0)
            {
                Invalid(path, "Zemax apodization requires type 0, 1 or 2 and a non-negative factor");
            }
        }
        ValidateComponentChildren(component, role, path, depth);
    }

    private static void ValidateOpaqueChildren(
        Dictionary<string, ComponentSnapshot>? children,
        string path,
        int depth)
    {
        if (children is null)
        {
            return;
        }

        if (children.Count > MaximumComponentTextCount)
        {
            Invalid($"{path}.children", "the opaque child component table is too large");
        }

        foreach (var item in children)
        {
            RequireText(item.Key, $"{path}.children key");
            if (item.Value is null)
            {
                Invalid($"{path}.children['{item.Key}']", "opaque child components cannot be null");
            }

            ValidateOpaqueComponent(item.Value, $"{path}.children['{item.Key}']", depth + 1);
        }
    }

    private static void ValidateOpaqueComponent(
        ComponentSnapshot component,
        string path,
        int depth)
    {
        if (depth > MaximumComponentDepth)
        {
            Invalid(path, "component nesting is too deep");
        }

        RequireText(component.Kind, $"{path}.kind");
        if (component.Numbers is null || component.Numbers.Count > MaximumComponentNumberCount)
        {
            Invalid($"{path}.numbers", "the opaque numeric component table is null or too large");
        }

        if (component.Text is null || component.Text.Count > MaximumComponentTextCount)
        {
            Invalid($"{path}.text", "the opaque text component table is null or too large");
        }

        foreach (var item in component.Numbers)
        {
            if (!double.IsFinite(item.Value))
            {
                Invalid($"{path}.numbers['{item.Key}']", "opaque numeric values must be finite");
            }
        }

        foreach (var item in component.Text)
        {
            if (item.Value is null)
            {
                Invalid($"{path}.text['{item.Key}']", "opaque text values cannot be null");
            }
        }

        ValidateOpaqueChildren(component.Children, path, depth);
    }

    private static void ValidateComponentChildren(
        ComponentSnapshot component,
        ComponentRole role,
        string path,
        int depth)
    {
        if (role == ComponentRole.Aperture && component.Kind == "circular_obscuration")
        {
            foreach (var key in new[] { "outerRadius", "innerRadius", "offsetX", "offsetY" }) RequireNumberKey(component, key, path);
            if (component.Numbers["innerRadius"] < 0 || component.Numbers["outerRadius"] < component.Numbers["innerRadius"])
                Invalid(path, "circular obscuration radii must be nonnegative and ordered");
        }
        if (role == ComponentRole.Aperture && component.Kind == "spider_obscuration")
        {
            foreach (var key in new[] { "armWidth", "armCount", "offsetX", "offsetY" }) RequireNumberKey(component, key, path);
            var count = component.Numbers["armCount"];
            if (component.Numbers["armWidth"] <= 0 || count is < 1 or > SpiderObscurationAperture.MaximumArmCount
                || count != Math.Truncate(count)) Invalid(path, "spider arm width and count must be positive");
        }
        var children = component.Children;
        if (role == ComponentRole.Material && component.Kind == "uniaxial")
        {
            foreach (var key in new[] { "axisX", "axisY", "axisZ", "extraordinary", "paraxialIgnore" }) RequireNumberKey(component, key, path);
            RequireTextKey(component, "name", path);
            if (component.Numbers["extraordinary"] is not (0 or 1) || component.Numbers["paraxialIgnore"] is not (0 or 1))
                Invalid(path, "invalid crystal mode");
            if (children is null || children.Count != 2 || !children.ContainsKey("ordinary") || !children.ContainsKey("extraordinary"))
                Invalid(path, "two complete crystal dispersion curves are required");
            foreach (var name in new[] { "ordinary", "extraordinary" })
            {
                if (children![name].Kind is "uniaxial" or "gradient_index" or "unresolved") Invalid(path, "invalid crystal dispersion type");
                ValidateComponent(children[name], ComponentRole.Material, $"{path}.children.{name}", depth + 1);
            }
            try { _ = ComponentSnapshotFactory.ToMaterial(component, "", new Materials.MaterialRegistry()); }
            catch (ArgumentException exception) { Invalid(path, exception.Message); }
            return;
        }
        if (role == ComponentRole.Geometry && component.Kind == "concentric_zones"
            || role == ComponentRole.PhaseProfile && component.Kind == "dual_zone_radial")
        {
            var geometry = role == ComponentRole.Geometry;
            var expectedKind = geometry ? "even_asphere" : "normalized_radial";
            if (children is null || children.Count != 2 || !children.TryGetValue("inner", out var inner)
                || !children.TryGetValue("outer", out var outer) || inner.Kind != expectedKind || outer.Kind != expectedKind)
                Invalid(path, "two exact radial zone children are required");
            foreach (var name in new[] { "inner", "outer" })
            {
                ValidateComponent(children![name], role, $"{path}.children.{name}", depth + 1);
                if (RequireEncodedCount(children[name], "count", 0, 60, path) > 60) Invalid(path, "too many zone terms");
            }
            if (!geometry && children!["outer"].Numbers["normalizationRadius"] <= children["inner"].Numbers["normalizationRadius"])
                Invalid(path, "dual zone phase requires A2 > A1");
            return;
        }
        if (role == ComponentRole.Coating && component.Kind == "coherent_multilayer")
        {
            var count = RequireEncodedCount(component, "count", 0,
                Coatings.CoherentThinFilmSolver.MaximumLayers, path);
            if (children is null || children.Count != count)
                Invalid($"{path}.children", "coherent coatings require exactly one material per layer");
            for (var index = 0; index < count; index++)
            {
                RequireNumberKey(component, $"thickness_{index}", path);
                if (component.Numbers[$"thickness_{index}"] < 0)
                    Invalid(path, "coherent layer thickness must be nonnegative");
                if (!children.TryGetValue($"material_{index}", out var material) || material is null)
                    Invalid(path, "coherent layer material is missing");
                ValidateComponent(material, ComponentRole.Material, $"{path}.children.material_{index}", depth + 1);
            }
            try { _ = ComponentSnapshotFactory.ToCoating(component); }
            catch (ArgumentException exception) { Invalid(path, exception.Message); }
            return;
        }
        if (role == ComponentRole.Interaction && component.Kind is "phase" or "diffractive_phase")
        {
            if (component.Kind == "diffractive_phase")
            {
                RequireNumberKey(component, "isReflective", path);
                if (component.Numbers["isReflective"] is not (0 or 1)) Invalid(path, "reflection flag must be 0 or 1");
            }
            if (children is null || children.Count != 1)
            {
                Invalid($"{path}.children", "phase interactions require one profile component");
            }

            if (!children.TryGetValue("profile", out var profile) || profile is null)
            {
                Invalid($"{path}.children", "phase interactions require one profile component");
            }

            ValidateComponent(
                profile,
                ComponentRole.PhaseProfile,
                $"{path}.children.profile",
                depth + 1);
            return;
        }

        if (role == ComponentRole.Aperture
            && component.Kind is "union" or "intersection" or "difference")
        {
            if (children is null || children.Count != 2)
            {
                Invalid(
                    $"{path}.children",
                    "boolean apertures require exactly left and right components");
            }

            if (!children.TryGetValue("left", out var left) || left is null)
            {
                Invalid(
                    $"{path}.children",
                    "boolean apertures require exactly left and right components");
            }

            if (!children.TryGetValue("right", out var right) || right is null)
            {
                Invalid(
                    $"{path}.children",
                    "boolean apertures require exactly left and right components");
            }

            ValidateComponent(left, ComponentRole.Aperture, $"{path}.children.left", depth + 1);
            ValidateComponent(right, ComponentRole.Aperture, $"{path}.children.right", depth + 1);
            return;
        }

        if (children is { Count: > 0 })
        {
            Invalid($"{path}.children", "this component kind does not accept child components");
        }
    }

    private static void ValidateEncodedCollectionSizes(
        ComponentSnapshot component,
        ComponentRole role,
        string path)
    {
        if (role == ComponentRole.Coating
            && component.Kind is "thin_film_stack" or "approximate_transmission_ripple")
        {
            var count = RequireEncodedCount(
                component,
                "count",
                0,
                MaximumEncodedCollectionCount,
                path);
            for (var index = 0; index < count; index++)
            {
                RequireNumberKey(component, $"thickness_{index}", path);
                RequireTextKey(component, $"material_{index}", path);
            }
        }

        if (role == ComponentRole.Aperture && component.Kind is "polygon" or "file")
        {
            var count = RequireEncodedCount(
                component,
                "vertexCount",
                0,
                MaximumEncodedCollectionCount,
                path);
            for (var index = 0; index < count; index++)
            {
                RequireNumberKey(component, $"x{index}", path);
                RequireNumberKey(component, $"y{index}", path);
            }
        }

        if (role == ComponentRole.Aperture && component.Kind == "file")
        {
            RequireEncodedCount(
                component,
                "skipHeader",
                0,
                MaximumEncodedCollectionCount,
                path);
        }

        if (role == ComponentRole.Scattering
            && component.Kind is "measured_bsdf" or "mean_measured_scatter_loss")
        {
            var count = RequireEncodedCount(
                component,
                "sampleCount",
                0,
                MaximumEncodedCollectionCount,
                path);
            for (var index = 0; index < count; index++)
            {
                RequireNumberKey(component, $"angle{index}", path);
                RequireNumberKey(component, $"value{index}", path);
            }
        }

        if (role == ComponentRole.PhaseProfile && component.Kind == "grid")
        {
            var xCount = RequireEncodedCount(
                component,
                "xCount",
                4,
                PhaseProfileLimits.MaximumGridAxisCount,
                path);
            var yCount = RequireEncodedCount(
                component,
                "yCount",
                4,
                PhaseProfileLimits.MaximumGridAxisCount,
                path);
            if ((long)xCount * yCount > PhaseProfileLimits.MaximumGridCellCount)
            {
                Invalid($"{path}.numbers", "the encoded phase grid is too large");
            }

            for (var x = 0; x < xCount; x++)
            {
                RequireNumberKey(component, $"x{x}", path);
            }

            for (var y = 0; y < yCount; y++)
            {
                RequireNumberKey(component, $"y{y}", path);
                for (var x = 0; x < xCount; x++)
                {
                    RequireNumberKey(component, $"g{y}_{x}", path);
                }
            }
        }

        if (role == ComponentRole.Geometry && component.Kind == "tilted_plane")
        {
            RequireNumberKey(component, "tangentX", path);
            RequireNumberKey(component, "tangentY", path);
        }
        if (role == ComponentRole.Geometry && component.Kind == "irregular_sag")
        {
            foreach (var key in new[] { "radius", "conic", "normalizationRadius", "decenterX", "decenterY", "tiltX", "tiltY",
                "spherical", "astigmatism", "coma", "angle" }) RequireNumberKey(component, key, path);
            if (component.Numbers["normalizationRadius"] <= 0) Invalid(path, "irregular normalization radius must be positive");
        }
        if (role == ComponentRole.Geometry && component.Kind == "grid_sag")
        {
            foreach (var key in new[] { "radius", "conic", "columns", "rows", "spacingX", "spacingY", "decenterX", "decenterY", "linear" })
                RequireNumberKey(component, key, path);
            var columns = RequireEncodedCount(component, "columns", 0, 4096, path);
            var rows = RequireEncodedCount(component, "rows", 0, 4096, path);
            if (columns < 5 || rows < 5 || (long)columns * rows > 100_000 || component.Numbers["spacingX"] <= 0
                || component.Numbers["spacingY"] <= 0 || component.Numbers["linear"] is not (0 or 1)) Invalid(path, "invalid bounded grid sag definition");
            for (var i = 0; i < 8; i++) RequireNumberKey(component, $"a{i}", path);
            for (var i = 0; i < columns * rows; i++)
            {
                foreach (var key in new[] { $"z{i}", $"dx{i}", $"dy{i}", $"dxy{i}", $"noData{i}" }) RequireNumberKey(component, key, path);
                if (component.Numbers[$"noData{i}"] is not (0 or 1)) Invalid(path, "invalid grid nodata flag");
            }
        }
        if (role == ComponentRole.Geometry && component.Kind == "concentric_zones")
        {
            RequireNumberKey(component, "boundaryRadius", path); RequireNumberKey(component, "breakSag", path);
            if (component.Numbers["boundaryRadius"] <= 0 || component.Numbers["breakSag"] is not (0 or 1))
                Invalid(path, "invalid concentric geometry boundary");
        }
        if (role == ComponentRole.Geometry && component.Kind is "extended_asphere" or "extended_odd_asphere" or "extended_polynomial")
        {
            foreach (var key in new[] { "radius", "conic", "normalizationRadius" })
                RequireNumberKey(component, key, path);
            var maximum = component.Kind == "extended_polynomial" ? 230 : 240;
            var activeCount = RequireEncodedCount(component, "termCount", 0, maximum, path);
            var storedCount = RequireEncodedCount(component, "coefficientCount", activeCount, maximum, path);
            if (component.Numbers["normalizationRadius"] <= 0)
                Invalid(path, "Normalized polynomials require a positive normalization radius.");
            for (var index = 0; index < storedCount; index++)
                RequireNumberKey(component, $"c{index}", path);
        }
        if (role == ComponentRole.Geometry && component.Kind == "fringe_sag")
        {
            foreach (var key in new[] { "radius", "conic", "normalizationRadius", "decenterX", "decenterY", "extrapolate", "asphereCount", "fringeCount" })
                RequireNumberKey(component, key, path);
            if (component.Numbers["normalizationRadius"] <= 0 || component.Numbers["extrapolate"] is not (0 or 1))
                Invalid(path, "Fringe sag requires a positive normalization radius and an extrapolation flag of 0 or 1");
            var aCount = RequireEncodedCount(component, "asphereCount", 0, 8, path);
            var zCount = RequireEncodedCount(component, "fringeCount", 0, 37, path);
            for (var i = 0; i < aCount; i++) RequireNumberKey(component, $"a{i}", path);
            for (var i = 0; i < zCount; i++) RequireNumberKey(component, $"z{i}", path);
        }
        if (role == ComponentRole.Geometry && component.Kind == "chebyshev_sag")
        {
            foreach (var key in new[] { "radius", "maximumXOrder", "maximumYOrder", "normalizationX", "normalizationY" })
                RequireNumberKey(component, key, path);
            var x = RequireEncodedCount(component, "maximumXOrder", 0, 14, path);
            var y = RequireEncodedCount(component, "maximumYOrder", 0, 14, path);
            if (component.Numbers["normalizationX"] <= 0 || component.Numbers["normalizationY"] <= 0)
                Invalid(path, "Chebyshev normalization lengths must be positive");
            for (var i = 0; i < (x + 1) * (y + 1) - 1; i++) RequireNumberKey(component, $"c{i}", path);
        }
        if (role == ComponentRole.Geometry && component.Kind == "ternary_mirror_array_v1")
        {
            foreach (var key in new[] { "pixelsX", "pixelsY", "widthX", "widthY", "tilt0", "tilt1", "tilt2", "azimuth", "addressingMode", "stateCount" })
                RequireNumberKey(component, key, path);
            var x = RequireEncodedCount(component, "pixelsX", 0, int.MaxValue, path);
            var y = RequireEncodedCount(component, "pixelsY", 0, int.MaxValue, path);
            RequireEncodedCount(component, "addressingMode", 0, 2, path);
            if ((long)x * y > int.MaxValue || component.Numbers["widthX"] <= 0 || component.Numbers["widthY"] <= 0)
                Invalid(path, "Mirror array requires positive widths and an addressable pixel count");
            var count = RequireEncodedCount(component, "stateCount", 0, 199, path);
            for (var i = 0; i < count; i++)
            {
                RequireNumberKey(component, $"state{i}", path);
                RequireEncodedCount(component, $"state{i}", 0, int.MaxValue, path);
            }
        }

        if (role == ComponentRole.Geometry
            && component.Kind is "plane_grating" or "standard_grating")
        {
            RequireOptionalInteger(component, "order", path);
        }

        if (role == ComponentRole.Interaction && component.Kind == "diffractive")
        {
            RequireOptionalInteger(component, "order", path);
        }

        if (role == ComponentRole.Interaction && component.Kind == "paraxial_lens")
        {
            foreach (var key in new[] { "powerX", "powerY", "opdMode" }) RequireNumberKey(component, key, path);
            if (component.Numbers["opdMode"] is not (0 or 1 or 2 or 3)) Invalid(path, "unsupported paraxial OPD mode");
        }
        if (role == ComponentRole.Interaction && component.Kind == "birefringent_interface")
        {
            RequireNumberKey(component, "isExit", path); RequireNumberKey(component, "axisDisplayLength", path);
            if (component.Numbers["isExit"] is not (0 or 1) || component.Numbers["axisDisplayLength"] < 0)
                Invalid(path, "invalid crystal interface definition");
        }
        if (role == ComponentRole.Interaction && component.Kind == "ruled_grating")
        {
            foreach (var key in new[] { "linesPerMicrometer", "order", "isReflective" }) RequireNumberKey(component, key, path);
            RequireOptionalInteger(component, "order", path);
            if (Math.Abs(component.Numbers["order"]) > 1_000_000 || component.Numbers["isReflective"] is not (0 or 1))
                Invalid(path, "invalid grating order or reflection flag");
        }
        if (role == ComponentRole.PhaseProfile && component.Kind == "normalized_radial")
        {
            RequireNumberKey(component, "normalizationRadius", path); RequireNumberKey(component, "order", path);
            RequireOptionalInteger(component, "order", path);
            if (component.Numbers["normalizationRadius"] <= 0 || Math.Abs(component.Numbers["order"]) > 1_000_000)
                Invalid(path, "invalid normalized radial phase scale or order");
            var count = RequireEncodedCount(component, "count", 0, 240, path);
            for (var i = 0; i < count; i++) RequireNumberKey(component, $"c{i}", path);
        }
        if (role == ComponentRole.PhaseProfile && component.Kind == "two_point_hologram")
        {
            foreach (var key in new[] { "x1", "y1", "z1", "x2", "y2", "z2", "constructionWavelength", "order" }) RequireNumberKey(component, key, path);
            RequireOptionalInteger(component, "order", path);
            if (component.Numbers["constructionWavelength"] <= 0 || Math.Abs(component.Numbers["order"]) > 1_000_000)
                Invalid(path, "invalid hologram construction wavelength or order");
        }
        if (role == ComponentRole.PhaseProfile && component.Kind == "constructed_hologram")
        {
            if (component.Numbers.Count != 1 || !component.Numbers.ContainsKey("order")
                || component.Text.Count != 2 || !component.Text.ContainsKey("first") || !component.Text.ContainsKey("second")
                || component.Children is { Count: > 0 }) Invalid(path, "construction hologram payload must contain exactly two systems and one order");
            RequireOptionalInteger(component, "order", path);
            try { _ = new ConstructedHologramPhaseProfile(component.Text["first"], component.Text["second"], (int)component.Numbers["order"]); }
            catch (Exception exception) when (exception is ArgumentException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
            { Invalid(path, exception.Message); }
        }

        if (role == ComponentRole.PhaseProfile && component.Kind == "linear_grating")
        {
            RequireOptionalInteger(component, "order", path);
        }
    }

    private static int RequireEncodedCount(
        ComponentSnapshot component,
        string key,
        int fallback,
        int maximum,
        string path)
    {
        var value = component.Numbers.TryGetValue(key, out var stored) ? stored : fallback;
        if (!double.IsFinite(value)
            || value < 0
            || value > maximum
            || value != Math.Truncate(value))
        {
            Invalid(
                $"{path}.numbers['{key}']",
                $"encoded collection counts must be integers in [0, {maximum}]");
        }

        return (int)value;
    }

    private static void RequireOptionalInteger(
        ComponentSnapshot component,
        string key,
        string path)
    {
        if (!component.Numbers.TryGetValue(key, out var value))
        {
            return;
        }

        if (!double.IsFinite(value)
            || value < int.MinValue
            || value > int.MaxValue
            || value != Math.Truncate(value))
        {
            Invalid($"{path}.numbers['{key}']", "the component value must be a 32-bit integer");
        }
    }

    private static void RequireNumberKey(
        ComponentSnapshot component,
        string key,
        string path)
    {
        if (!component.Numbers.ContainsKey(key))
        {
            Invalid(
                $"{path}.numbers['{key}']",
                "the encoded collection entry is missing");
        }
    }

    private static void RequireTextKey(
        ComponentSnapshot component,
        string key,
        string path)
    {
        if (!component.Text.ContainsKey(key))
        {
            Invalid(
                $"{path}.text['{key}']",
                "the encoded collection entry is missing");
        }
    }

    private static bool AllowsInfinity(
        ComponentRole role,
        string kind,
        string key,
        double value)
    {
        if (role == ComponentRole.Interaction
            && kind == "thin_lens"
            && key == "focalLength")
        {
            return true;
        }

        if (role != ComponentRole.Geometry)
        {
            return false;
        }

        if (key is "radius" or "radiusX" or "radiusY"
            or "tangentialRadius" or "sagittalRadius")
        {
            return true;
        }

        return kind is "plane_grating" or "standard_grating"
            && key == "periodMicrometers"
            && double.IsPositiveInfinity(value);
    }

    private static IReadOnlySet<string> AllowedKinds(ComponentRole role)
    {
        return role switch
        {
            ComponentRole.Apodization => ApodizationKinds,
            ComponentRole.Geometry => GeometryKinds,
            ComponentRole.Material => MaterialKinds,
            ComponentRole.Coating => CoatingKinds,
            ComponentRole.Interaction => InteractionKinds,
            ComponentRole.Aperture => ApertureKinds,
            ComponentRole.Scattering => ScatteringKinds,
            ComponentRole.PhaseProfile => PhaseProfileKinds,
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
    }

    private static void RequireSurfaceReference(
        int surfaceNumber,
        IReadOnlySet<int> surfaceNumbers,
        string path)
    {
        if (!surfaceNumbers.Contains(surfaceNumber))
        {
            Invalid(path, $"surface reference {surfaceNumber} does not exist");
        }
    }

    private static void RequireOneBasedReferenceOrDefault(
        int value,
        int count,
        string path)
    {
        if (value < 0 || value > count)
        {
            Invalid(path, $"reference {value} is outside the valid range 0 through {count}");
        }
    }

    private static void RequireFinite(double value, string path)
    {
        if (!double.IsFinite(value))
        {
            Invalid(path, "the value must be finite");
        }
    }

    private static void RequireFinitePositive(double value, string path)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            Invalid(path, "the value must be finite and greater than zero");
        }
    }

    private static void RequireFiniteNonNegative(double value, string path)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            Invalid(path, "the value must be finite and non-negative");
        }
    }

    private static void RequireSameKind(string? stored, string? authoritative, string path)
    {
        if (authoritative is not null && stored != authoritative)
        {
            Invalid(path, "the summary kind contradicts the nested component kind");
        }
    }

    private static void RequireSameText(string stored, string authoritative, string path)
    {
        if (!string.Equals(stored, authoritative, StringComparison.OrdinalIgnoreCase))
        {
            Invalid(path, "the legacy value contradicts the component value");
        }
    }

    private static void RequireSameNumber(double stored, double authoritative, string path)
    {
        if (double.IsNaN(stored) || double.IsNaN(authoritative))
        {
            Invalid(path, "the legacy value contradicts the component value");
        }

        if (double.IsInfinity(stored) || double.IsInfinity(authoritative))
        {
            if (stored.Equals(authoritative))
            {
                return;
            }

            Invalid(path, "the legacy value contradicts the component value");
        }

        var tolerance = 1e-9 * Math.Max(1, Math.Max(Math.Abs(stored), Math.Abs(authoritative)));
        if (Math.Abs(stored - authoritative) > tolerance)
        {
            Invalid(path, "the legacy value contradicts the component value");
        }
    }

    private static void RequireText(string? value, string path)
    {
        if (value is null)
        {
            Invalid(path, "the value cannot be null");
        }
    }

    private static void RequireKnownKind(
        string? value,
        IReadOnlySet<string> allowed,
        string path,
        bool ignoreCase = false)
    {
        if (value is null)
        {
            Invalid(path, "the component kind cannot be null");
        }

        var isKnown = ignoreCase
            ? allowed.Any(kind => string.Equals(kind, value, StringComparison.OrdinalIgnoreCase))
            : allowed.Contains(value);
        if (!isKnown)
        {
            Invalid(path, $"'{value}' is not a supported component kind");
        }
    }

    private static void RequireOptionalKnownKind(
        string? value,
        IReadOnlySet<string> allowed,
        string path)
    {
        if (value is not null)
        {
            RequireKnownKind(value, allowed, path);
        }
    }

    private static IReadOnlySet<string> Kinds(params string[] values)
    {
        return new HashSet<string>(values, StringComparer.Ordinal);
    }

    [DoesNotReturn]
    private static void Invalid(string path, string message)
    {
        throw new InvalidDataException($"Invalid optic snapshot at {path}: {message}.");
    }

    private enum ComponentRole
    {
        Apodization,
        Geometry,
        Material,
        Coating,
        Interaction,
        Aperture,
        Scattering,
        PhaseProfile
    }
}

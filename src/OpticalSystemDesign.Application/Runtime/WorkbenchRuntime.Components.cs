using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;
using ContractMeritFunctionPreset = OpticalSystemDesign.Application.Contracts.MeritFunctionPreset;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    private OpticalSurface GetSurfaceByNumber(int surfaceNumber)
    {
        return Surfaces.First(surface => surface.Number == surfaceNumber);
    }

    private void SyncActiveConfigurationFromCurrent()
    {
        if (_activeConfigurationIndex >= 0 && _activeConfigurationIndex < _multiConfiguration.Configurations.Count
            && !ReferenceEquals(_multiConfiguration.Configurations[_activeConfigurationIndex], CurrentOptic))
        {
            _multiConfiguration.Configurations[_activeConfigurationIndex] = CurrentOptic.Clone();
        }
    }

    private void SynchronizeMultiConfigurationProperty(
        OpticalSurface surface,
        string property)
    {
        SyncActiveConfigurationFromCurrent();
        if (_multiConfiguration.OperandPickups.Count > 0)
        {
            if (_activeConfigurationIndex > 0) _multiConfiguration.UpdateLinkState(_activeConfigurationIndex, surface.Number, property);
            else if (property == "material") _multiConfiguration.PropagateBaseProperty(surface.Number, property);
            SynchronizeConfigurationPickups();
            return;
        }
        if (_activeConfigurationIndex == 0)
        {
            _multiConfiguration.PropagateBaseProperty(surface.Number, property);
            var pickupTargets = property switch
            {
                "radius" => CurrentOptic.Pickups.RadiusPickups.Select(pickup => pickup.TargetSurface),
                "thickness" => CurrentOptic.Pickups.ThicknessPickups.Select(pickup => pickup.TargetSurface),
                "semiDiameter" => CurrentOptic.Pickups.SemiDiameterPickups.Select(pickup => pickup.TargetSurface),
                _ => Enumerable.Empty<int>()
            };
            foreach (var target in pickupTargets.Distinct())
                _multiConfiguration.PropagateBaseProperty(target, property);
            foreach (var configuration in _multiConfiguration.Configurations)
                configuration.Pickups.ApplyAll();
            return;
        }

        _multiConfiguration.UpdateLinkState(
            _activeConfigurationIndex,
            surface.Number,
            property);
    }

    private static void SetSurfaceRadius(OpticalSurface surface, double radius)
    {
        surface.Radius = Math.Abs(radius) < 1e-9
            ? Math.CopySign(1e-9, radius == 0 ? 1 : radius)
            : radius;
    }

    private bool IsValidBackend(string? backendName) =>
        !string.IsNullOrWhiteSpace(backendName) && CurrentOptic.Backend.Names.Contains(backendName);

    private void ApplyBackendValue(string? backendName)
    {
        if (IsValidBackend(backendName))
        {
            CurrentOptic.Backend.SetBackend(backendName!);
        }
    }

    private void ApplySystemApertureValue(string apertureKindName, double value)
    {
        if (TryNormalizeApertureKind(apertureKindName, out var kind))
        {
            ApplySystemApertureValue(kind, value);
        }
    }

    private void ApplySystemApertureValue(ApertureKind kind, double value)
    {
        EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.ApertureType, 0, kind == ApertureKind.ObjectConeAngle ? 5 : (int)kind);
        CurrentOptic.Aperture.Kind = kind;
        CurrentOptic.Aperture.Value = kind switch
        {
            ApertureKind.FloatByStopSize => CurrentOptic.SurfaceGroup.ApertureRadius(),
            ApertureKind.ObjectConeAngle => Math.Clamp(value, 0.001, 180),
            _ => Math.Max(0.001, value)
        };
    }

    private void ApplyFieldDefinitionValue(string fieldDefinitionName, bool objectSpaceTelecentric)
    {
        var fieldDefinition = fieldDefinitionName switch
        {
            "物高" => FieldDefinitionKind.ObjectHeight,
            "近轴像高" => FieldDefinitionKind.ParaxialImageHeight,
            "实际像高" => FieldDefinitionKind.RealImageHeight,
            _ => FieldDefinitionKind.Angle
        };
        var telecentric = objectSpaceTelecentric && fieldDefinition != FieldDefinitionKind.Angle;

        EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.FieldDefinition, 0, (int)fieldDefinition);
        EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.ObjectSpaceTelecentric, 0, telecentric ? 1 : 0);
        if (telecentric)
            EnsureSystemOperandEditAllowed(MultiConfigurationOperandKind.ApertureType, 0, 2);
        CurrentOptic.FieldDefinition = fieldDefinition;
        CurrentOptic.ObjectSpaceTelecentric = telecentric;
        CurrentOptic.Aperture.ObjectSpaceTelecentric = telecentric;
        if (telecentric)
        {
            CurrentOptic.Aperture.Kind = ApertureKind.NumericalAperture;
            CurrentOptic.Aperture.Value = Math.Clamp(CurrentOptic.Aperture.Value, 0.001, 1);
        }
    }

    private void ApplyApodizationValue(string apodizationKind, double firstParameter, double secondParameter)
    {
        IApodizationModel? apodization = CanonicalApodizationKind(apodizationKind) switch
        {
            "均匀（Zemax）" => new ZemaxApodization(ZemaxApodizationType.Uniform, firstParameter),
            "高斯（Zemax）" => new ZemaxApodization(ZemaxApodizationType.Gaussian, firstParameter),
            "余弦立方（Zemax）" => new ZemaxApodization(ZemaxApodizationType.CosineCubed, firstParameter),
            "None" => null,
            "Uniform" => new UniformApodization(),
            "Gaussian" => new GaussianApodization(Math.Max(0.001, firstParameter)),
            "CosineSquared" => new CosineSquaredApodization(Math.Max(0.001, firstParameter)),
            "Hann" => new HannApodization(Math.Max(0.001, firstParameter)),
            "Polynomial" => new PolynomialApodization(
                Math.Max(0.001, firstParameter),
                Math.Max(0, secondParameter)),
            "SuperGaussian" => new SuperGaussianApodization(
                Math.Max(0.001, firstParameter),
                Math.Max(2, secondParameter)),
            "Tukey" => new TukeyApodization(
                Math.Max(0.001, firstParameter),
                Math.Clamp(secondParameter, 0, 1)),
            _ => null
        };
        var bindings = _multiConfiguration.OperandRows.Where(row => row.Kind is MultiConfigurationOperandKind.ApodizationType
            or MultiConfigurationOperandKind.ApodizationFactor).ToArray();
        if (bindings.Length > 0)
        {
            var candidate = CurrentOptic.Clone();
            candidate.Apodization = apodization;
            foreach (var row in bindings) EnsureSystemOperandEditAllowed(row.Kind, 0, row.Read(candidate));
        }
        CurrentOptic.Apodization = apodization;
    }

    private static void ApplyGeometry(OpticalSurface surface, string geometryKind)
    {
        if (geometryKind == WorkbenchMapper.GeometryKind(surface)) return;
        var specializedType = WorkbenchMapper.DiffractiveSurfaceType(surface) ?? WorkbenchMapper.GradientIndexSurfaceType(surface);
        if (specializedType is not null || surface.InteractionModel is CoordinateReferenceInteractionModel or BirefringentInteractionModel)
        {
            var identity = specializedType ?? WorkbenchMapper.InteractionKind(surface);
            if (geometryKind == identity) return;
            if (CanonicalGeometryKind(geometryKind) != GeometryKind(surface.Geometry)
                && !(CanonicalGeometryKind(geometryKind) == "Standard" && surface.Geometry is PlaneGeometry))
                throw new NotSupportedException("特殊面型使用独立交互模型，不能通过几何类型切换替换。");
            return;
        }
        geometryKind = CanonicalGeometryKind(geometryKind);
        if (surface.InteractionModel is ParaxialLensInteractionModel)
        {
            if (geometryKind is "Plane" or "Standard" or "近轴面" or "近轴 XY 面") return;
            throw new NotSupportedException("近轴面使用平面几何及独立透镜模型，不能通过几何类型切换替换。");
        }
        if (surface.Geometry is INonComputableGeometry opaque
            && geometryKind.StartsWith("不支持：", StringComparison.Ordinal)
            && string.Equals(
                geometryKind["不支持：".Length..],
                opaque.OriginalType,
                StringComparison.Ordinal))
        {
            return;
        }

        // A plane is the infinite-radius case of the standard surface in the editor.
        // Preserve legacy plane components when applying that shared type.
        if (GeometryKind(surface.Geometry) == geometryKind
            || (geometryKind == "Standard" && surface.Geometry is PlaneGeometry))
        {
            return;
        }

        var radius = Math.Abs(surface.Radius) < 1e-9 ? 40 : surface.Radius;
        switch (geometryKind)
        {
            case "Plane":
                surface.Radius = 0;
                surface.Geometry = new PlaneGeometry();
                break;
            case "Standard":
                surface.Geometry = new StandardGeometry(surface.Radius, surface.Conic);
                break;
            case "Plane Grating":
                surface.Radius = 0;
                surface.Geometry = new PlaneGratingGeometry(1, 1, 0);
                break;
            case "Standard Grating":
                surface.Radius = radius;
                surface.Geometry = new StandardGratingGeometry(radius, surface.Conic, 1, 1, 0);
                break;
            case "Even Asphere":
                surface.Radius = radius;
                surface.Geometry = new EvenAsphereGeometry(radius, surface.Conic, new[] { 0.0, 0.0 });
                break;
            case "Odd Asphere":
                surface.Radius = radius;
                surface.Geometry = new OddAsphereGeometry(radius, surface.Conic, new[] { 0.0, 0.0 });
                break;
            case "Biconic":
                surface.Radius = radius;
                surface.Geometry = new BiconicGeometry(radius, radius, surface.Conic, surface.Conic);
                break;
            case "Extended Asphere":
            case "Extended Odd Asphere":
            case "Extended Polynomial":
                var basis = geometryKind switch
                {
                    "Extended Asphere" => SagPolynomialBasis.EvenRadial,
                    "Extended Odd Asphere" => SagPolynomialBasis.Radial,
                    _ => SagPolynomialBasis.Cartesian
                };
                surface.Geometry = new NormalizedPolynomialGeometry(
                    surface.Radius, surface.Conic, Math.Max(1, surface.SemiDiameter), basis, 0, []);
                break;
            case "Toroidal":
                surface.Radius = radius;
                surface.Geometry = new ToroidalGeometry(radius, radius);
                break;
            case "Polynomial":
                surface.Radius = radius;
                surface.Geometry = new PolynomialGeometry(new Dictionary<(int X, int Y), double>
                {
                    [(2, 0)] = Math.Abs(radius) < 1e-9 ? 0 : 1.0 / (2.0 * radius)
                });
                break;
            case "Chebyshev":
                surface.Radius = radius;
                surface.Geometry = new ChebyshevGeometry(new Dictionary<(int XOrder, int YOrder), double>
                {
                    [(2, 0)] = Math.Abs(radius) < 1e-9 ? 0 : 0.01 / Math.Abs(radius),
                    [(0, 2)] = Math.Abs(radius) < 1e-9 ? 0 : 0.01 / Math.Abs(radius)
                }, Math.Max(1, surface.SemiDiameter), Math.Max(1, surface.SemiDiameter));
                break;
            case "Zernike":
                surface.Radius = radius;
                surface.Geometry = new ZernikeGeometry(new Dictionary<(int RadialOrder, int AzimuthalFrequency), double>
                {
                    [(2, 0)] = Math.Abs(radius) < 1e-9 ? 0 : 0.01 / Math.Abs(radius)
                }, Math.Max(1, surface.SemiDiameter));
                break;
            case "Forbes Q":
                surface.Radius = radius;
                surface.Geometry = new ForbesQGeometry(radius, surface.Conic, Math.Max(1, surface.SemiDiameter), new[] { 0.0, 0.0 });
                break;
            default:
                throw new NotSupportedException(
                    $"不支持几何类型“{geometryKind}”；不会将其静默替换为标准面。");
        }
    }

    private static string GeometryKind(IGeometry geometry) => geometry switch
    {
        PlaneGeometry => "Plane",
        StandardGeometry => "Standard",
        PlaneGratingGeometry => "Plane Grating",
        StandardGratingGeometry => "Standard Grating",
        EvenAsphereGeometry => "Even Asphere",
        OddAsphereGeometry => "Odd Asphere",
        NormalizedPolynomialGeometry polynomial => polynomial.Basis switch
        {
            SagPolynomialBasis.EvenRadial => "Extended Asphere",
            SagPolynomialBasis.Radial => "Extended Odd Asphere",
            _ => "Extended Polynomial"
        },
        BiconicGeometry => "Biconic",
        ToroidalGeometry => "Toroidal",
        PolynomialGeometry => "Polynomial",
        ChebyshevGeometry => "Chebyshev",
        ZernikeGeometry => "Zernike",
        ForbesQGeometry => "Forbes Q",
        _ => geometry.Kind
    };

    private void ApplyMaterial(OpticalSurface surface, string materialName)
    {
        var selectedMaterial = string.IsNullOrWhiteSpace(materialName) ? "Air" : materialName;
        var isMirror = selectedMaterial.Equals("MIRROR", StringComparison.OrdinalIgnoreCase);
        if (isMirror && surface.InteractionModel is ParaxialLensInteractionModel)
            throw new NotSupportedException("反射近轴面的方向和 OPD 约定尚未支持，原近轴参数保持不变。");
        var material = ResolveEditedMaterial(surface, selectedMaterial, isMirror);
        SyncInteractionReflectivity(surface, isMirror);
        surface.MaterialAfter = material;
        surface.Material = isMirror ? "MIRROR" : material.Name;
        CurrentOptic.SurfaceGroup.SynchronizeFollowingMedia(surface.Number);
    }

    private IMaterial ResolveEditedMaterial(OpticalSurface surface, string selectedMaterial, bool isMirror)
    {
        if (surface.InteractionModel is CoordinateReferenceInteractionModel)
            return selectedMaterial.Equals(surface.MaterialBefore.Name, StringComparison.OrdinalIgnoreCase)
                ? surface.MaterialBefore.Clone()
                : throw new NotSupportedException("坐标间断沿用入射介质。请在前一个光学表面修改材料。");
        if (isMirror) return surface.MaterialBefore.Clone();
        if (surface.MaterialAfter is GradientIndexMaterial or UniaxialMaterial or ModelGlassMaterial or AirMaterial { PressureAtmospheres: not 1 }
            && selectedMaterial.Equals(surface.MaterialAfter.Name, StringComparison.OrdinalIgnoreCase))
            return surface.MaterialAfter;
        if (surface.InteractionModel is BirefringentInteractionModel { IsExit: false }
            && surface.MaterialAfter is UniaxialMaterial crystal)
        {
            if (!CurrentOptic.Materials.TryResolve(selectedMaterial, CurrentOptic.GlassCatalogs, out var ordinary)
                || !CurrentOptic.Materials.TryResolve(selectedMaterial + "-E", CurrentOptic.GlassCatalogs, out var extraordinary))
                throw new NotSupportedException("双折射输入面需要具有寻常光和非寻常光色散数据的晶体材料。");
            return new UniaxialMaterial(ordinary, extraordinary, crystal.Axis, crystal.TraceExtraordinary, crystal.ParaxialIgnore);
        }
        if (CurrentOptic.Materials.TryResolve(selectedMaterial, CurrentOptic.GlassCatalogs, out var resolved)) return resolved;
        if (surface.MaterialAfter is UnresolvedMaterial missing && missing.Name.Equals(selectedMaterial, StringComparison.OrdinalIgnoreCase)) return missing;
        return CurrentOptic.Materials.Resolve(selectedMaterial);
    }

    private static void SyncInteractionForEditedGeometry(
        OpticalSurface surface,
        double thinLensFocalLength)
    {
        var isMirror = surface.Material.Equals("MIRROR", StringComparison.OrdinalIgnoreCase);
        if (surface.Geometry is IGratingGeometry)
        {
            surface.InteractionModel = new DiffractiveInteractionModel(isMirror);
            surface.IsReflective = isMirror;
            return;
        }

        if (surface.InteractionModel is DiffractiveInteractionModel { GrooveFrequencyLinesPerMillimeter: null })
        {
            surface.InteractionModel = new RefractiveReflectiveInteractionModel(isMirror);
            surface.IsReflective = isMirror;
            return;
        }

        if (surface.InteractionModel is ThinLensInteractionModel)
        {
            surface.InteractionModel = new ThinLensInteractionModel(thinLensFocalLength, isMirror);
            surface.IsReflective = isMirror;
            return;
        }

        SyncInteractionReflectivity(surface, isMirror);
    }

    private static void SyncInteractionReflectivity(OpticalSurface surface, bool isMirror)
    {
        if (isMirror && surface.InteractionModel is ParaxialLensInteractionModel)
            throw new NotSupportedException("反射近轴面的方向和 OPD 约定尚未支持，原近轴参数保持不变。");
        surface.IsReflective = isMirror;
    }

    private static void ApplyCoating(OpticalSurface surface, string coatingKind)
    {
        switch (CanonicalCoatingKind(coatingKind))
        {
            case "MgF2":
            case "Approximate Single Layer":
                surface.Coating = "Experimental Ripple Approximation";
                surface.CoatingModel = new ApproximateTransmissionRippleCoating(
                    new[] { new ThinFilmLayer("MgF2", 120) });
                break;
            case "Quarter-wave Stack":
            case "Approximate Alternating Layers":
                surface.Coating = "Experimental Ripple Approximation";
                surface.CoatingModel = new ApproximateTransmissionRippleDesigner().DesignAlternatingLayers(
                    new[] { "MgF2", "TiO2" }, 587.6, 4);
                break;
            default:
                surface.Coating = "None";
                surface.CoatingModel = new NoneCoatingModel();
                break;
        }
    }

    private static void ApplyInteraction(
        OpticalSurface surface,
        string interactionKind,
        double thinLensFocalLength)
    {
        interactionKind = CanonicalInteractionKind(interactionKind);
        if (interactionKind is "Diffractive" or "Reflective Diffractive")
        {
            if (surface.InteractionModel is DiffractivePhaseInteractionModel or RuledGratingInteractionModel)
            {
                SyncInteractionReflectivity(surface, interactionKind == "Reflective Diffractive");
                return;
            }
            surface.Geometry = surface.Geometry switch
            {
                IGratingGeometry grating => grating,
                PlaneGeometry => new PlaneGratingGeometry(1, 1, 0),
                StandardGeometry standard => new StandardGratingGeometry(
                    standard.Radius,
                    standard.Conic,
                    1,
                    1,
                    0),
                _ when Math.Abs(surface.Radius) < 1e-9 => new PlaneGratingGeometry(1, 1, 0),
                _ => new StandardGratingGeometry(surface.Radius, surface.Conic, 1, 1, 0)
            };
        }
        else if (surface.InteractionModel is CoordinateReferenceInteractionModel or BirefringentInteractionModel or ParaxialLensInteractionModel
            && interactionKind == WorkbenchMapper.InteractionKind(surface))
        {
            return;
        }
        else
        {
            surface.Geometry = surface.Geometry switch
            {
                PlaneGratingGeometry => new PlaneGeometry(),
                StandardGratingGeometry grating => new StandardGeometry(grating.Base.Radius, grating.Base.Conic),
                _ => surface.Geometry
            };
        }

        surface.IsReflective = interactionKind is "Reflective" or "Reflective Thin Lens" or "Reflective Diffractive";
        surface.InteractionModel = interactionKind switch
        {
            "Reflective" => new RefractiveReflectiveInteractionModel(true),
            "Thin Lens" => new ThinLensInteractionModel(thinLensFocalLength),
            "Reflective Thin Lens" => new ThinLensInteractionModel(thinLensFocalLength, true),
            "Diffractive" => new DiffractiveInteractionModel(),
            "Reflective Diffractive" => new DiffractiveInteractionModel(true),
            "Phase" => new PhaseInteractionModel(new ConstantPhaseProfile()),
            _ => new RefractiveReflectiveInteractionModel(false)
        };
    }

    private static void ApplyGratingParameters(
        OpticalSurface surface,
        int order,
        double periodMicrometers,
        double angleDegrees)
    {
        if (surface.Geometry is not IGratingGeometry grating)
        {
            return;
        }

        periodMicrometers = Math.Max(1e-6, periodMicrometers);
        var angleRadians = angleDegrees * Math.PI / 180.0;
        surface.Geometry = grating switch
        {
            PlaneGratingGeometry => new PlaneGratingGeometry(order, periodMicrometers, angleRadians),
            StandardGratingGeometry standard => new StandardGratingGeometry(
                standard.Base.Radius,
                standard.Base.Conic,
                order,
                periodMicrometers,
                angleRadians),
            _ => surface.Geometry
        };
    }

    private static void ApplyPhysicalAperture(OpticalSurface surface, string physicalApertureKind)
    {
        physicalApertureKind = CanonicalPhysicalApertureKind(physicalApertureKind);
        if (PhysicalApertureKind(surface.PhysicalAperture) == physicalApertureKind)
        {
            return;
        }

        surface.PhysicalAperture = physicalApertureKind switch
        {
            "Annular" => new AnnularAperture(surface.SemiDiameter, surface.SemiDiameter * 0.5),
            "Offset Radial" => new OffsetRadialAperture(
                surface.SemiDiameter * 0.8,
                offsetX: surface.SemiDiameter * 0.2),
            "Rectangular" => new RectangularAperture(surface.SemiDiameter, surface.SemiDiameter),
            "Elliptical" => new EllipticalAperture(surface.SemiDiameter, surface.SemiDiameter * 0.75),
            "Polygon" => new PolygonAperture(new[]
            {
                (-surface.SemiDiameter, -surface.SemiDiameter),
                (surface.SemiDiameter, -surface.SemiDiameter),
                (surface.SemiDiameter, surface.SemiDiameter),
                (-surface.SemiDiameter, surface.SemiDiameter)
            }),
            "Boolean" => new DifferenceAperture(
                new CircularAperture(surface.SemiDiameter),
                new CircularAperture(surface.SemiDiameter * 0.5)),
            "None" => null,
            _ => new CircularAperture(surface.SemiDiameter)
        };
        surface.SemiDiameterDefinesPhysicalAperture = false;
    }

    private static string PhysicalApertureKind(IPhysicalAperture? aperture) => aperture switch
    {
        null => "None",
        AnnularAperture => "Annular",
        OffsetRadialAperture => "Offset Radial",
        RectangularAperture => "Rectangular",
        EllipticalAperture => "Elliptical",
        FileAperture => "Polygon",
        PolygonAperture => "Polygon",
        BooleanAperture => "Boolean",
        _ => "Circular"
    };

    private void SetPrimaryWavelengthGuard(Wavelength? preferred = null)
    {
        if (Wavelengths.Count == 0)
        {
            return;
        }

        var primary = preferred is { IsPrimary: true } && Wavelengths.Contains(preferred)
            ? preferred
            : Wavelengths.FirstOrDefault(item => item.IsPrimary) ?? Wavelengths[0];
        foreach (var wavelength in Wavelengths)
        {
            wavelength.IsPrimary = ReferenceEquals(wavelength, primary);
        }
    }
}

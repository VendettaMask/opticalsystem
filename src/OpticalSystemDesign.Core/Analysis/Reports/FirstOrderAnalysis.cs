using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed class FirstOrderAnalysis : BaseAnalysis
{
    /// <summary>Vertex powers and ordinary scalar indices; excludes affine chief-ray walk-off.</summary>
    public const string ReferenceConvention = "CenteredVertexOrdinaryIndexV1";
    public FirstOrderAnalysis(Optic optic) : base(optic)
    {
    }

    public override string Name => "First Order";

    public override AnalysisData GenerateData()
    {
        if (Optic.SurfaceGroup.Items.Any(surface => surface.Geometry is MixedGroupGeometry))
        {
            const string reason = "A mixed sequential/non-sequential polygon group has no general paraxial equivalent. EFL and F-number are not applicable; use the physical ray and angular image-space analyses.";
            var values = new Dictionary<string, object>
            {
                ["CardinalParametersApplicable"] = false,
                ["ApplicabilityReason"] = reason,
                ["ImageSpaceAfocal"] = Optic.ImageSpaceAfocal,
                ["TotalTrack"] = Optic.SurfaceGroup.TotalTrack
            };
            if (Optic.Aperture.Kind == ApertureKind.EntrancePupilDiameter)
                values["EntrancePupilDiameter"] = Optic.Aperture.Value;
            return new AnalysisData(Name, values, ReportText: reason);
        }
        if (AxialMirrorDirectionJump() is { } jump)
        {
            const string reason = "The axial pupil crosses a mirror-state boundary with distinct limiting ray directions. A two-sided first-order derivative is not defined.";
            return new AnalysisData(Name, new Dictionary<string, object>
            {
                ["CardinalParametersApplicable"] = false,
                ["ApplicabilityReason"] = reason,
                ["AxialDirectionJumpDegrees"] = jump,
                ["ImageSpaceAfocal"] = Optic.ImageSpaceAfocal,
                ["TotalTrack"] = Optic.SurfaceGroup.TotalTrack
            }, ReportText: reason, Outcome: AnalysisOutcome.NotApplicable, OutcomeReason: reason);
        }
        var (effective, imageSpace, power) = Optic.Paraxial.EstimateFirstOrderFocalLengths();
        var zeroPower = power == 0;
        var diameter = zeroPower ? 0 : Optic.Paraxial.EstimateEntrancePupilDiameter();
        var result = new Dictionary<string, object>
        {
            ["EffectiveFocalLength"] = effective,
            ["ImageSpaceEffectiveFocalLength"] = imageSpace,
            ["FNumber"] = zeroPower ? double.PositiveInfinity : diameter > 0 ? Math.Abs(effective) / diameter : 0,
            ["OpticalPowerInverseMillimeters"] = power,
            ["EffectiveFocalLengthStatus"] = zeroPower ? "Infinite" : "Finite",
            ["CardinalParametersApplicable"] = true,
            ["FirstOrderReferenceConvention"] = ReferenceConvention,
            ["IncludesChiefRayWalkOff"] = false,
            ["DirectionalMediumUsesOrdinaryIndex"] = Optic.SurfaceGroup.Items.Any(s =>
                s.MaterialAfter is UniaxialMaterial { TraceExtraordinary: true, ParaxialIgnore: false }),
            ["ImageSpaceAfocal"] = Optic.ImageSpaceAfocal,
            ["TotalTrack"] = Optic.SurfaceGroup.TotalTrack
        };
        AppendWalkOffProbe(result, diameter);
        return new AnalysisData(Name, result);
    }

    // A plate can translate an axial pencil without changing its differential power.
    // Report the finite +Y ray ratio separately: its slope includes the chief offset.
    // This is neither the centered EFL above nor a working F-number.
    private void AppendWalkOffProbe(Dictionary<string, object> result, double diameter)
    {
        var surfaces = Optic.SurfaceGroup.Items;
        if (!(diameter > 0 && double.IsFinite(diameter)) || Optic.ImageSpaceAfocal || Optic.RayAimingEnabled
            || Optic.Aperture.Kind != ApertureKind.EntrancePupilDiameter || Optic.FieldDefinition != FieldDefinitionKind.Angle
            || !surfaces.Any(s => s.MaterialAfter is UniaxialMaterial)
            || !ObjectConjugate.IsInfinite(surfaces.FirstOrDefault()) || !IsAxialPlateTrain(surfaces)) return;
        var wavelength = Optic.Wavelengths.FirstOrDefault(wave => wave.IsPrimary) ?? Optic.Wavelengths.FirstOrDefault();
        var tracer = Optic.SequentialRayTracer;
        if (wavelength is null || tracer.RayGenerator.GetPupilVignetting(0, 0) != PupilVignetting.Identity) return;

        // One ten-thousandth of the entrance diameter, in units of pupil radius.
        const double diameterFraction = 1e-4;
        var height = diameter * diameterFraction;
        if (SlopeY(0) is not { } chief || SlopeY(2 * diameterFraction) is not { } probe || probe == 0) return;
        var focal = -height / probe;
        var ratio = Math.Abs(focal) / diameter;
        if (!double.IsFinite(focal) || !double.IsFinite(ratio)) return;
        result["WalkOffProbeHeightMillimeters"] = height;
        result["WalkOffProbeChiefSlopeY"] = chief;
        result["WalkOffProbeSlopeY"] = probe;
        result["WalkOffProbeFocalLengthMillimeters"] = focal;
        result["WalkOffProbeFNumber"] = ratio;

        double? SlopeY(double py)
        {
            var bundle = tracer.RayGenerator.GenerateGeneric(0, 0, 0, py, wavelength.Micrometers, false);
            if (tracer.TraceFinalSamples(bundle).Single() is not { Vignetted: false, Intensity: > 0 } ray) return null;
            var direction = surfaces[^1].CoordinateSystem.ToLocalDirection(ray.Direction);
            return direction.Z > 0 && double.IsFinite(direction.Y / direction.Z) ? direction.Y / direction.Z : null;
        }
    }

    // Restrict this convention to plane-parallel crystal plates followed by one
    // centered ideal lens in air. A prism's angular deviation is not plate walk-off.
    private static bool IsAxialPlateTrain(IReadOnlyList<OpticalSurface> surfaces)
    {
        bool inCrystal = false, hasPlate = false, hasLens = false;
        for (var i = 0; i < surfaces.Count; ++i)
        {
            var surface = surfaces[i];
            var frame = surface.CoordinateSystem;
            if (surface.Geometry is not PlaneGeometry { ReferenceIncidenceNormal: null }
                || frame.Origin.X != 0 || frame.Origin.Y != 0 || frame.RotationXDegrees != 0
                || frame.RotationYDegrees != 0 || frame.RotationZDegrees != 0
                || surface.IsReflective || surface.ScatteringModel is not null
                || i > 0 && (!double.IsFinite(surface.Thickness) || surface.Thickness < 0)) return false;
            switch (surface.InteractionModel, surface.MaterialAfter)
            {
                case (RefractiveReflectiveInteractionModel, AirMaterial) when !inCrystal:
                    break;
                case (BirefringentInteractionModel { IsExit: false }, UniaxialMaterial { ParaxialIgnore: false })
                    when !inCrystal && !hasLens && i > 0 && surface.Thickness > 0:
                    inCrystal = true;
                    break;
                case (BirefringentInteractionModel { IsExit: true }, AirMaterial) when inCrystal:
                    inCrystal = false;
                    hasPlate = true;
                    break;
                case (ParaxialLensInteractionModel lens, AirMaterial)
                    when hasPlate && !inCrystal && !hasLens && i < surfaces.Count - 1 && lens.PowerY != 0 && lens.PowerX == lens.PowerY:
                    hasLens = true;
                    break;
                default:
                    return false;
            }
        }
        return hasLens;
    }

    private double? AxialMirrorDirectionJump()
    {
        var surfaces = Optic.SurfaceGroup.Items;
        if (!surfaces.Any(surface => surface.Geometry is TernaryMirrorArrayGeometry)
            || Optic.RayAimingEnabled || !FocalImageDomain.IsCollimatedPlaneTrain(Optic, allowSegmentedMirrors: true))
            return null;
        var wavelength = Optic.Wavelengths.FirstOrDefault(wave => wave.IsPrimary) ?? Optic.Wavelengths.FirstOrDefault();
        if (wavelength is null) return null;

        var tracer = Optic.SequentialRayTracer;
        RealRayBundle Launch(double x, double y) => tracer.RayGenerator.GenerateGeneric(0, 0, x, y, wavelength.Micrometers, false);
        var chief = Launch(0, 0);
        if (Direction(chief) is null) return null;

        var atBoundary = false;
        for (var index = 1; index < surfaces.Count; index++)
        {
            var surface = surfaces[index];
            if (surface is not { IsReflective: true, Geometry: TernaryMirrorArrayGeometry array }
                || tracer.TraceToSurface(chief.Rays.Single(), index) is not { Vignetted: false } sample)
                continue;
            var local = surface.CoordinateSystem.ToLocalPoint(sample.Position);
            if (Math.Abs(local.X) >= array.WidthX / 2 || Math.Abs(local.Y) >= array.WidthY / 2) continue;
            if ((array.AddressingMode != 0 && AtInteriorGridLine(local.X, array.WidthX, array.PixelsX))
                || (array.AddressingMode != 1 && AtInteriorGridLine(local.Y, array.WidthY, array.PixelsY)))
            {
                atBoundary = true;
                break;
            }
        }
        if (!atBoundary) return null;

        foreach (var horizontal in new[] { false, true })
        {
            (Vector3D Negative, Vector3D Positive)? limits = null;
            foreach (var step in new[] { .01, .001, .0001 })
            {
                var minus = Direction(Launch(horizontal ? -step : 0, horizontal ? 0 : -step));
                var plus = Direction(Launch(horizontal ? step : 0, horizontal ? 0 : step));
                if (minus is not { } negative || plus is not { } positive || (positive - negative).Length < 1e-6
                    || limits is { } previous && ((negative - previous.Negative).Length > 1e-9
                        || (positive - previous.Positive).Length > 1e-9))
                {
                    limits = null;
                    break;
                }
                limits = (negative, positive);
            }
            if (limits is { } pair)
                return 2 * Math.Asin(Math.Min(1, (pair.Positive - pair.Negative).Length / 2)) * 180 / Math.PI;
        }
        return null;

        Vector3D? Direction(RealRayBundle bundle) => tracer.TraceFinalSamples(bundle).Single() is { Vignetted: false, Intensity: > 0 } ray
            && double.IsFinite(ray.Direction.Length) && ray.Direction.Length > 0 ? ray.Direction / ray.Direction.Length : null;

        static bool AtInteriorGridLine(double coordinate, double width, int cells)
        {
            if (cells < 2) return false;
            var pitch = width / cells;
            var line = Math.Round((coordinate + width / 2) / pitch);
            // Finite probes can straddle a nearby boundary even when the axial
            // ray remains in a smooth cell. Require the axial hit itself on the line.
            return line > 0 && line < cells && coordinate == line * pitch - width / 2;
        }
    }
}

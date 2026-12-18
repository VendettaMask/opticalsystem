using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Services;

public sealed record GhostRayResult(Vector3D ImageLocalPosition, double UnpolarizedTransmission, double IncidenceDegrees);
public sealed record GhostPath(Optic Optic, IReadOnlyList<int> SourceSurfaces);

/// <summary>A physical double-reflection path evaluated by the ordinary sequential and Jones engines.</summary>
public static class GhostRayMetrics
{
    public static GhostPath Build(Optic optic, int firstBounce, int secondBounce)
    {
        ValidateSystem(optic);
        var source = optic.SurfaceGroup.Items;
        if (firstBounce <= secondBounce || secondBounce < 1 || firstBounce >= source.Count - 1
            || source.Where(s => s.IsStop).Single().Number >= firstBounce)
            throw new ArgumentOutOfRangeException(nameof(firstBounce), "Ghost bounces require image > first > second >= 1 and a preceding stop.");
        var path = Enumerable.Range(0, firstBounce + 1).Select(index => (Index: index, Backward: false, Bounce: index == firstBounce))
            .Concat(Enumerable.Range(secondBounce, firstBounce - secondBounce).Reverse()
                .Select(index => (Index: index, Backward: true, Bounce: index == secondBounce)))
            .Concat(Enumerable.Range(secondBounce + 1, source.Count - secondBounce - 1)
                .Select(index => (Index: index, Backward: false, Bounce: false))).ToArray();
        var copies = new OpticalSurface[path.Length];
        var stopSeen = false;
        for (var index = 0; index < path.Length; index++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var step = path[index]; var original = source[step.Index]; var surface = original.Clone();
            surface.Placement = null;
            surface.Number = index;
            surface.IsStop = original.IsStop && !stopSeen; stopSeen |= surface.IsStop;
            surface.MaterialBefore = (step.Backward ? original.MaterialAfter : original.MaterialBefore).Clone();
            surface.MaterialAfter = (step.Backward ? original.MaterialBefore : original.MaterialAfter).Clone();
            if (step.Backward && surface.CoatingModel is CoherentMultilayerCoating films)
                surface.CoatingModel = new CoherentMultilayerCoating(films.Layers.Reverse());
            if (step.Bounce)
            {
                surface.IsReflective = true;
                if (surface.CoatingModel is NoneCoatingModel)
                {
                    if (surface.ReferencedCoating is not null)
                        throw new NotSupportedException("The ghost coating needs a resolved physical model.");
                    // A commanded bare mirror is ideal in the general engine.
                    // The empty physical film stack supplies actual dielectric Fresnel reflection instead.
                    surface.CoatingModel = new CoherentMultilayerCoating([]);
                }
            }
            surface.Thickness = index == 0 && ObjectConjugate.IsInfinite(original) ? double.PositiveInfinity
                : index + 1 < path.Length ? source[path[index + 1].Index].CoordinateSystem.Origin.Z - original.CoordinateSystem.Origin.Z : 0;
            copies[index] = surface;
        }
        var ghost = new Optic("Double-reflection path")
        {
            FieldDefinition = optic.FieldDefinition,
            RayAimingEnabled = optic.RayAimingEnabled,
            ObjectSpaceTelecentric = optic.ObjectSpaceTelecentric,
            Apodization = optic.Apodization?.Clone()
        };
        ghost.Aperture.Value = optic.Aperture.Value;
        foreach (var field in optic.Fields) ghost.Fields.Add(new FieldPoint
        {
            X = field.X,
            Y = field.Y,
            Weight = field.Weight,
            VignetteDecenterX = field.VignetteDecenterX,
            VignetteDecenterY = field.VignetteDecenterY,
            VignetteFactorX = field.VignetteFactorX,
            VignetteFactorY = field.VignetteFactorY,
            VignetteAngleDegrees = field.VignetteAngleDegrees
        });
        foreach (var wave in optic.Wavelengths) ghost.Wavelengths.Add(new Wavelength
        { Nanometers = wave.Nanometers, Weight = wave.Weight, IsPrimary = wave.IsPrimary });
        ghost.SurfaceGroup.Replace(copies);
        // Repeated surfaces retain their original global poses. Path order changes propagation;
        // no unfolding, fitted radius or second intersection engine is introduced.
        for (var index = 0; index < path.Length; index++) copies[index].CoordinateSystem = source[path[index].Index].CoordinateSystem;
        return new(ghost, Array.AsReadOnly(path.Select(step => step.Index).ToArray()));
    }

    public static GhostRayResult Trace(Optic optic, int firstBounce, int secondBounce, double hx, double hy, double px, double py,
        int incidenceSurface = 0, bool setVignetting = false)
    {
        if (new[] { hx, hy, px, py }.Any(value => !double.IsFinite(value) || Math.Abs(value) > 1))
            throw new ArgumentOutOfRangeException(nameof(hx), "Ghost ray field and pupil coordinates must be in [-1,1].");
        var path = Build(optic, firstBounce, secondBounce);
        var ghost = path.Optic; var copies = ghost.SurfaceGroup.Items;
        var primary = optic.Wavelengths.FirstOrDefault(w => w.IsPrimary) ?? optic.Wavelengths.First();
        if (setVignetting) VignettingSolver.Apply(ghost, VignettingSolver.Calculate(ghost, 0));
        var ray = ghost.SequentialRayTracer.RayGenerator.GenerateGeneric(hx, hy, px, py, primary.Micrometers,
            aimAtStop: ghost.RayAimingEnabled).Rays.Single();
        var target = incidenceSurface < 0 ? -incidenceSurface : incidenceSurface == 0 ? copies.Count - 1
            : path.SourceSurfaces.ToList().FindLastIndex(index => index == incidenceSurface);
        if (target < 1 || target >= copies.Count || incidenceSurface > 0 && incidenceSurface <= secondBounce)
            throw new ArgumentOutOfRangeException(nameof(incidenceSurface), "Invalid ghost-system incidence surface.");
        var trace = ghost.SequentialRayTracer.TracePolarized(ray, new JonesInputState(1, 0), target,
            inputCoordinates: ghost.SurfaceGroup.Items[0].CoordinateSystem, includePropagationPhase: false,
            cancellationToken: ComputationCancellation.Current, useRealInterfaceIndicesForBulkAbsorption: true);
        var surfaceAtTarget = copies[target];
        var point = surfaceAtTarget.CoordinateSystem.ToLocalPoint(trace.Sample.Position);
        var incoming = surfaceAtTarget.CoordinateSystem.ToLocalDirection(trace.Sample.IncidentDirection
            ?? throw new InvalidOperationException("Missing ghost incidence direction."));
        var normal = surfaceAtTarget.Geometry.SurfaceNormal(point);
        var cosine = Math.Clamp(Math.Abs((incoming.X * normal.X + incoming.Y * normal.Y + incoming.Z * normal.Z)
            / (incoming.Length * normal.Length)), 0, 1);
        return new(point, trace.UnpolarizedIntensity, Math.Acos(cosine) * 180 / Math.PI);
    }

    internal static void ValidateSystem(Optic optic)
    {
        if (optic.Aperture.Kind != ApertureKind.EntrancePupilDiameter || !(optic.Aperture.Value > 0)
            || !double.IsFinite(optic.Aperture.Value)
            || optic.FieldDefinition is not (FieldDefinitionKind.Angle or FieldDefinitionKind.ObjectHeight))
            throw new NotSupportedException("Ghost rays currently require positive entrance pupil diameter and angle/object-height fields.");
        if (optic.SurfaceGroup.Items.Any(s => s.IsReflective || s.InteractionModel is not RefractiveReflectiveInteractionModel
            || s.MaterialBefore.PropagationModel is not HomogeneousPropagationModel
            || s.MaterialAfter.PropagationModel is not HomogeneousPropagationModel))
            throw new NotSupportedException("Ghost paths currently require deterministic homogeneous refractive interfaces.");
    }
}

using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Domain;

public sealed partial class OpticalSurface
{
    private static readonly PlaneGeometry GridReferencePlane = new();

    internal Vector3D LocalTraceOrigin(Vector3D origin, Vector3D localDirection)
    {
        var point = CoordinateSystem.ToLocalPoint(origin);
        if (Number != 0 || Geometry is not PlaneGeometry || point.Z == 0 ||
            (CoordinateSystem.RotationXDegrees == 0 && CoordinateSystem.RotationYDegrees == 0))
            return point;

        // A point launched on a rotated object plane may round to either side
        // when converted back to local coordinates. Bound the actual travel
        // along the unit ray, so a grazing ray cannot skip a real segment.
        var vertex = CoordinateSystem.Origin;
        var scale = Math.Max(1, Math.Max(Math.Max(Math.Abs(point.X), Math.Abs(point.Y)),
            Math.Max(Math.Abs(vertex.X), Math.Max(Math.Abs(vertex.Y), Math.Abs(vertex.Z)))));
        var roundoff = 16 * 2.2204460492503131e-16 * scale;
        return Math.Abs(point.Z) <= roundoff * Math.Abs(localDirection.Z)
            ? new Vector3D(point.X, point.Y, 0) : point;
    }

    // A coplanar Grid Sag display surface in unchanged air can report a
    // vertex-plane sample outside its measured patch. The sag geometry itself
    // stays bounded, including when used for a refracting or reflecting face.
    private bool IsNeutralGridReference(GridSagGeometry grid, IMaterial incoming, IMaterial outgoing) =>
        !IsStop && !IsReflective && Thickness == 0 && PhysicalAperture is null && ScatteringModel is null
        && CoatingModel is OpticalSystemDesign.Core.Coatings.NoneCoatingModel
        && InteractionModel is RefractiveReflectiveInteractionModel { IsReflective: false }
        && (grid.Base.Base.Radius == 0 || double.IsInfinity(grid.Base.Base.Radius))
        && grid.Base.Coefficients.All(c => c == 0)
        && incoming is AirMaterial before && outgoing is AirMaterial after
        && before.PressureAtmospheres == after.PressureAtmospheres;

    internal Vector3D SequentialTraceNormal(Vector3D localPoint) =>
        Geometry is GridSagGeometry grid && !grid.ContainsGridPoint(localPoint)
            && IsNeutralGridReference(grid, MaterialBefore, MaterialAfter)
        ? GridReferencePlane.SurfaceNormal(localPoint)
        : Geometry.SurfaceNormal(localPoint);

    internal bool IsNeutralVirtualReference(IMaterial incoming, double wavelengthNanometers) =>
        Geometry is StandardGeometry or PlaneGeometry or TiltedPlaneGeometry
        && !IsReflective && InteractionModel is RefractiveReflectiveInteractionModel { IsReflective: false }
        && CoatingModel is OpticalSystemDesign.Core.Coatings.NoneCoatingModel && ScatteringModel is null
        && incoming.PropagationModel is HomogeneousPropagationModel
        && MaterialAfter.PropagationModel is HomogeneousPropagationModel
        && incoming.Name == MaterialAfter.Name
        && incoming.RefractiveIndex(wavelengthNanometers) == MaterialAfter.RefractiveIndex(wavelengthNanometers)
        && incoming.ExtinctionCoefficient(wavelengthNanometers) == MaterialAfter.ExtinctionCoefficient(wavelengthNanometers);

    internal SurfaceRayTraceStateResult TraceRayState(
        RayState inputRay,
        IMaterial materialBefore,
        IMaterial materialAfter,
        double cumulativePathLength,
        double cumulativeOpticalPathLength,
        bool ignorePhysicalAperture = false,
        bool stopBeforeInteraction = false,
        bool bypassCoating = false,
        CoordinateSystem? materialBeforeCoordinates = null,
        bool allowVirtualIntersection = false,
        bool ignoreMaterialAbsorption = false,
        Func<RealRay, SurfaceInteractionContext, double>? surfacePhaseOpticalPath = null,
        bool useObjectConeIntersection = false,
        FloatingConicEdge? floatingConicEdge = null, bool recordCompoundInteractions = false,
        bool capabilityPreflightCompleted = false, bool geometryOnly = false, double exitPortSemiDiameter = double.PositiveInfinity,
        bool interiorReferenceCandidate = false)
    {
        if (!capabilityPreflightCompleted) OpticCapabilityPreflight.EnsureSurfaceSupported(this, OpticCapabilityOperation.RayTrace);
        var ray = inputRay.Normalize();
        var continuesMedium = InteractionModel is CoordinateReferenceInteractionModel;
        if (Geometry is OpticalSystemDesign.Core.Geometries.MixedGroupGeometry group)
            return group.Trace(this, ray, materialBefore, cumulativePathLength, cumulativeOpticalPathLength, ignoreMaterialAbsorption, recordCompoundInteractions, exitPortSemiDiameter);
        if (materialBefore is GradientIndexMaterial unlocated)
        {
            if (materialBeforeCoordinates is null)
                throw new NotSupportedException("入射 GRIN 介质需要明确的体坐标系；不能把出口面坐标当作入口坐标。");
            materialBefore = unlocated.At(materialBeforeCoordinates);
        }
        if (materialBefore is UniaxialMaterial unlocatedCrystal)
        {
            if (materialBeforeCoordinates is null) throw new NotSupportedException("Incoming crystal requires its entrance coordinate frame.");
            materialBefore = unlocatedCrystal.At(materialBeforeCoordinates, ray.Direction);
        }
        if (!stopBeforeInteraction && (materialBefore is LocatedUniaxialMaterial || materialAfter is UniaxialMaterial)
            && !continuesMedium && (InteractionModel is not BirefringentInteractionModel || IsReflective))
            throw new NotSupportedException("A crystal medium requires an explicit birefringent entry/exit interface.");
        if (!stopBeforeInteraction && InteractionModel is BirefringentInteractionModel crystalInterface
            && (crystalInterface.IsExit ? materialBefore is not LocatedUniaxialMaterial : materialAfter is not UniaxialMaterial))
            throw new NotSupportedException("Crystal entry/exit is missing its declared crystal medium.");
        if (!stopBeforeInteraction && (materialBefore is LocatedUniaxialMaterial || materialAfter is UniaxialMaterial)
            && !bypassCoating && CoatingModel is not OpticalSystemDesign.Core.Coatings.NoneCoatingModel)
            throw new NotSupportedException("Anisotropic interface coatings require crystal polarization amplitudes.");
        if (ray.PolarizationMatrix is not null && (materialBefore is LocatedUniaxialMaterial || materialAfter is UniaxialMaterial))
            throw new NotSupportedException("Crystal polarization transport is not implemented.");
        if (ray.PolarizationMatrix is not null
            && (materialBefore is LocatedGradientIndexMaterial || materialAfter is GradientIndexMaterial))
            throw new NotSupportedException("GRIN 连续偏振基矢运输尚未接入，不能保留未旋转的偏振矩阵冒充结果。");
        double segmentLength;
        double segmentOpticalPathLength;
        double refractiveIndexBefore;
        Vector3D localHit;
        IReadOnlyList<GradientIndexPathPoint>? gradientPath = null;
        Vector3D? profileHit = null;
        double? incidenceCosineSquared = null;
        RayState propagated;
        if (materialBefore is LocatedGradientIndexMaterial located)
        {
            var material = located.Material;
            var options = recordCompoundInteractions ? material.IntegrationOptions with { RetainPath = true } : material.IntegrationOptions;
            var result = located.LocalPosition is { } localStart
                ? GradientIndexRayIntegrator.TraceToSurfaceFromLocal(material.Profile, located.Coordinates,
                    localStart, ray.Direction, ray.WavelengthNanometers, Geometry, CoordinateSystem,
                    material.MaximumPathLength, options, ComputationCancellation.Current)
                : GradientIndexRayIntegrator.TraceToSurface(material.Profile, located.Coordinates,
                    ray.Origin, ray.Direction, ray.WavelengthNanometers, Geometry, CoordinateSystem,
                    material.MaximumPathLength, options, ComputationCancellation.Current);
            if (result.Termination != GradientIndexTermination.SurfaceReached)
                return Miss(result.End.RefractiveIndex);
            if (recordCompoundInteractions) gradientPath = result.Path;
            segmentLength = result.End.PathLength;
            segmentOpticalPathLength = result.End.OpticalPathLength;
            refractiveIndexBefore = result.End.RefractiveIndex;
            profileHit = result.ProfileLocalPosition;
            localHit = CoordinateSystem.ToLocalDirection((located.Coordinates.Origin - CoordinateSystem.Origin)
                + located.Coordinates.ToGlobalDirection(result.ProfileLocalPosition));
            propagated = ray with { Origin = result.End.Position, Direction = result.End.Direction, IsNormalized = true };
        }
        else
        {
            refractiveIndexBefore = materialBefore.RefractiveIndex(ray.WavelengthNanometers);
            var localDirection = CoordinateSystem.ToLocalDirection(ray.Direction);
            var localOrigin = LocalTraceOrigin(ray.Origin, localDirection);
            var intersection = Intersect(localDirection);
            var signedDistance = intersection.Distance;
            if (!intersection.IsHit && allowVirtualIntersection)
            {
                if (materialBefore.PropagationModel is not HomogeneousPropagationModel)
                    throw new NotSupportedException("Virtual pupil intersections require homogeneous propagation.");
                intersection = Intersect(-localDirection);
                signedDistance = -intersection.Distance;
            }
            if (!intersection.IsHit) return Miss(refractiveIndexBefore, intersection.Status);
            segmentLength = allowVirtualIntersection ? signedDistance : Math.Max(0, intersection.Distance);
            segmentOpticalPathLength = allowVirtualIntersection
                ? segmentLength * refractiveIndexBefore : Math.Abs(segmentLength * refractiveIndexBefore);
            propagated = Propagate(ray, materialBefore.PropagationModel, segmentLength);
            localHit = intersection.Point;
            incidenceCosineSquared = intersection.IncidenceCosineSquared;

            IntersectionResult Intersect(Vector3D direction)
            {
                if (Geometry is TiltedPlaneGeometry tilted)
                {
                    // Subtracting the surface vertex can lose precision at the
                    // world coordinate scale even for a small local launch point.
                    var vertex = CoordinateSystem.Origin;
                    var coordinateScale = Math.Max(Math.Abs(vertex.X), Math.Max(Math.Abs(vertex.Y), Math.Abs(vertex.Z)));
                    return tilted.DistanceToIntersection(localOrigin, direction, coordinateScale);
                }
                var hit = useObjectConeIntersection && Geometry is StandardGeometry standard
                    ? standard.IntersectFromObjectCone(localOrigin, direction)
                    : Geometry.DistanceToIntersection(localOrigin, direction);
                if (hit.IsHit || Geometry is not GridSagGeometry grid
                    || !IsNeutralGridReference(grid, materialBefore, materialAfter))
                    return hit;
                var plane = GridReferencePlane.DistanceToIntersection(localOrigin, direction);
                return plane.IsHit && !grid.ContainsGridPoint(plane.Point) ? plane : hit;
            }
        }
        if (continuesMedium)
            materialAfter = materialBefore is LocatedGradientIndexMaterial gradientBefore
                ? new LocatedGradientIndexMaterial(gradientBefore.Material, gradientBefore.Coordinates, profileHit)
                : materialBefore;
        var refractiveIndexAfter = continuesMedium ? refractiveIndexBefore
            : materialAfter is GradientIndexMaterial afterGradient
            ? afterGradient.InterfaceRefractiveIndex(localHit, ray.WavelengthNanometers)
            : materialAfter.RefractiveIndex(ray.WavelengthNanometers);
        var nextCumulativePathLength = cumulativePathLength + segmentLength;
        var nextCumulativeOpticalPathLength = cumulativeOpticalPathLength + segmentOpticalPathLength;
        var extinctionCoefficient = materialBefore.ExtinctionCoefficient(ray.WavelengthNanometers);
        var attenuation = ignoreMaterialAbsorption || extinctionCoefficient <= 0
            ? 1.0
            : HomogeneousPowerAttenuation.EvaluateSegment(extinctionCoefficient, ray.WavelengthNanometers, segmentLength,
                segmentLength < 0 && interiorReferenceCandidate && IsNeutralVirtualReference(materialBefore, ray.WavelengthNanometers));
        propagated = propagated with
        {
            OpticalPathDifference = ray.OpticalPathDifference + segmentOpticalPathLength,
            Intensity = ray.Intensity * attenuation
        };

        SurfaceRayTraceStateResult Miss(double index, IntersectionStatus? status = null) => new(ray with { Intensity = 0 },
            new RayTraceSampleValue(Number, Label, ray.Origin, ray.Direction, 0, true,
                CumulativePathLength: cumulativePathLength, CumulativeOpticalPathLength: cumulativeOpticalPathLength),
            index, materialBefore, null, cumulativePathLength, cumulativeOpticalPathLength, true)
        {
            Failure = status is IntersectionStatus.DomainError or IntersectionStatus.InvalidInput or IntersectionStatus.InvalidNormal
                ? SurfaceTraceFailure.DomainError : SurfaceTraceFailure.IntersectionMiss,
            IntersectionStatus = status
        };
        var vignetted = !ignorePhysicalAperture
            && PhysicalAperture is not null
            && !(floatingConicEdge?.Contains(localHit) ?? PhysicalAperture.Contains(localHit));
        if (vignetted)
        {
            var stopped = propagated with { Intensity = 0 };
            return new SurfaceRayTraceStateResult(
                stopped,
                new RayTraceSampleValue(
                    Number,
                    Label,
                    propagated.Origin,
                    propagated.Direction,
                    0,
                    true,
                    segmentLength,
                    segmentOpticalPathLength,
                    nextCumulativePathLength,
                    nextCumulativeOpticalPathLength,
                    RefractiveIndexBefore: refractiveIndexBefore,
                    RefractiveIndexAfter: refractiveIndexAfter)
                { GradientPath = gradientPath },
                refractiveIndexBefore,
                materialBefore,
                null,
                nextCumulativePathLength,
                nextCumulativeOpticalPathLength,
                true)
            { Failure = SurfaceTraceFailure.ApertureClipping };
        }

        if (stopBeforeInteraction)
        {
            // Detector irradiance is incident power: propagate and check the
            // physical aperture, but do not apply the detector's own interaction.
            return new SurfaceRayTraceStateResult(
                propagated,
                new RayTraceSampleValue(Number, Label, propagated.Origin, propagated.Direction,
                    propagated.Intensity, false, segmentLength, segmentOpticalPathLength,
                    nextCumulativePathLength, nextCumulativeOpticalPathLength,
                    IncidentDirection: propagated.Direction,
                    PhaseInclusiveOpticalPathLength: propagated.OpticalPathDifference,
                    RefractiveIndexBefore: refractiveIndexBefore)
                { GradientPath = gradientPath },
                refractiveIndexBefore, materialBefore, null,
                nextCumulativePathLength, nextCumulativeOpticalPathLength, !propagated.CanTrace);
        }

        var localNormal = SequentialTraceNormal(localHit);
        var globalNormal = CoordinateSystem.ToGlobalDirection(localNormal);
        var reflective = IsReflective;
        var context = new SurfaceInteractionStateContext(
            localNormal,
            refractiveIndexBefore,
            refractiveIndexAfter,
            ray.WavelengthNanometers,
            reflective,
            Geometry,
            CoordinateSystem.ToLocalDirection(propagated.Direction),
            extinctionCoefficient,
            materialAfter.ExtinctionCoefficient(ray.WavelengthNanometers),
            incidenceCosineSquared,
            surfacePhaseOpticalPath,
            InteractionModel is BirefringentInteractionModel ? new BirefringentInterfaceData(
                materialBefore is LocatedUniaxialMaterial crystalBefore
                    ? crystalBefore.Material.Ellipsoid(ray.WavelengthNanometers, CoordinateSystem.ToLocalDirection(crystalBefore.GlobalAxis))
                    : new(new(0, 0, 1), refractiveIndexBefore, refractiveIndexBefore, false),
                materialAfter is UniaxialMaterial crystalAfter
                    ? crystalAfter.Ellipsoid(ray.WavelengthNanometers, crystalAfter.Axis)
                    : new(new(0, 0, 1), refractiveIndexAfter, refractiveIndexAfter, false)) : null);
        var localRay = propagated with
        {
            Origin = localHit,
            Direction = CoordinateSystem.ToLocalDirection(propagated.Direction)
        };
        var interaction = Interact(localRay, context, geometryOnly);
        var coated = bypassCoating ? interaction.Ray : ApplyCoating(interaction.Ray,
            context with { IsReflective = interaction.Kind is RayInteractionKind.Reflected or RayInteractionKind.TotalInternalReflection });
        var outgoingMaterial = interaction.Kind == RayInteractionKind.Transmitted
            ? materialAfter is GradientIndexMaterial gradient ? gradient.At(CoordinateSystem, coated.Origin) : materialAfter
            : materialBefore is LocatedGradientIndexMaterial reflected
                ? new LocatedGradientIndexMaterial(reflected.Material, reflected.Coordinates,
                    coated.Origin == localHit ? profileHit : reflected.Coordinates.ToLocalDirection(
                        (CoordinateSystem.Origin - reflected.Coordinates.Origin) + CoordinateSystem.ToGlobalDirection(coated.Origin)))
                : materialBefore;
        var traced = coated with
        {
            Origin = CoordinateSystem.ToGlobalPoint(coated.Origin),
            Direction = CoordinateSystem.ToGlobalDirection(coated.Direction)
        };
        var hitOrigin = traced.Origin;
        traced = ApplyScattering(traced, globalNormal);
        if (interaction.Kind == RayInteractionKind.Transmitted && materialAfter is UniaxialMaterial transmittedCrystal)
        {
            outgoingMaterial = transmittedCrystal.At(CoordinateSystem, traced.Direction);
            refractiveIndexAfter = outgoingMaterial.RefractiveIndex(ray.WavelengthNanometers);
        }
        else if (outgoingMaterial is LocatedUniaxialMaterial reflectedCrystal)
            outgoingMaterial = new LocatedUniaxialMaterial(reflectedCrystal.Material, reflectedCrystal.GlobalAxis, traced.Direction);
        if (traced.Origin != hitOrigin && outgoingMaterial is LocatedGradientIndexMaterial moved)
            outgoingMaterial = new LocatedGradientIndexMaterial(moved.Material, moved.Coordinates);

        return new SurfaceRayTraceStateResult(
            traced,
            new RayTraceSampleValue(
                Number,
                Label,
                traced.Origin,
                traced.Direction,
                traced.Intensity,
                false,
                segmentLength,
                segmentOpticalPathLength,
                nextCumulativePathLength,
                nextCumulativeOpticalPathLength,
                InteractionKind: interaction.Kind,
                IncidentDirection: propagated.Direction,
                PhaseInclusiveOpticalPathLength: traced.OpticalPathDifference,
                RefractiveIndexBefore: refractiveIndexBefore,
                RefractiveIndexAfter: refractiveIndexAfter)
            { GradientPath = gradientPath },
            interaction.Kind == RayInteractionKind.Transmitted ? refractiveIndexAfter : refractiveIndexBefore,
            outgoingMaterial,
            interaction.Kind,
            nextCumulativePathLength,
            nextCumulativeOpticalPathLength,
            !traced.CanTrace);
    }

    private static RayState Propagate(RayState ray, IPropagationModel propagation, double distance)
    {
        return propagation is HomogeneousPropagationModel homogeneous
            ? homogeneous.Propagate(ray, distance)
            : RayState.FromRealRay(propagation.Propagate(ray.ToRealRay(), distance));
    }

    private RayStateInteractionResult Interact(RayState ray, SurfaceInteractionStateContext context, bool geometryOnly)
    {
        if (InteractionModel is RefractiveReflectiveInteractionModel refractive)
        {
            var value = refractive.InteractDirection(ray.Direction, context.SurfaceNormal,
                context.RefractiveIndexBefore, context.RefractiveIndexAfter, context.Geometry,
                context.IsReflective, context.IncidenceCosineSquared);
            return new(ray with { Direction = value.Direction }, value.Kind);
        }
        if (geometryOnly && InteractionModel is ParaxialLensInteractionModel paraxial)
            return new(paraxial.InteractGeometry(ray, context.RefractiveIndexBefore, context.RefractiveIndexAfter,
                context.Geometry, context.IsReflective), RayInteractionKind.Transmitted);
        var result = InteractionModel.Interact(ray.ToRealRay(), context.ToPublic());
        return new RayStateInteractionResult(RayState.FromRealRay(result.Ray), result.Kind);
    }

    private RayState ApplyCoating(RayState ray, SurfaceInteractionStateContext context)
    {
        if (CoatingModel is OpticalSystemDesign.Core.Coatings.NoneCoatingModel) return ray;
        if (CoatingModel is OpticalSystemDesign.Core.Coatings.SimpleCoatingModel simple)
            return ray with { Intensity = simple.ApplyIntensity(ray.Intensity, context.IsReflective) };
        return RayState.FromRealRay(CoatingModel.Apply(ray.ToRealRay(), context.ToPublic()));
    }

    private RayState ApplyScattering(RayState ray, Vector3D normal)
    {
        return ScatteringModel is null
            ? ray
            : RayState.FromRealRay(ScatteringModel.Scatter(ray.ToRealRay(), normal));
    }


    internal readonly record struct SurfaceInteractionStateContext(
        Vector3D SurfaceNormal,
        double RefractiveIndexBefore,
        double RefractiveIndexAfter,
        double WavelengthNanometers,
        bool IsReflective,
        Geometries.IGeometry? Geometry,
        Vector3D IncidentDirection,
        double ExtinctionCoefficientBefore,
        double ExtinctionCoefficientAfter,
        double? IncidenceCosineSquared,
        Func<RealRay, SurfaceInteractionContext, double>? SurfacePhaseOpticalPath,
        BirefringentInterfaceData? Birefringent)
    {
        public SurfaceInteractionContext ToPublic() => new(
            SurfaceNormal,
            RefractiveIndexBefore,
            RefractiveIndexAfter,
            WavelengthNanometers,
            IsReflective,
            Geometry,
            IncidentDirection,
            ExtinctionCoefficientBefore,
            ExtinctionCoefficientAfter,
            IncidenceCosineSquared,
            SurfacePhaseOpticalPath,
            Birefringent);
    }

}

internal readonly record struct RayStateInteractionResult(RayState Ray, RayInteractionKind Kind);

internal readonly record struct SurfaceRayTraceStateResult(
    RayState Ray,
    RayTraceSampleValue Sample,
    double OutgoingRefractiveIndex,
    IMaterial OutgoingMaterial,
    RayInteractionKind? InteractionKind,
    double CumulativePathLength,
    double CumulativeOpticalPathLength,
    bool StopTracing)
{
    internal SurfaceTraceFailure Failure { get; init; }
    internal IntersectionStatus? IntersectionStatus { get; init; }
}

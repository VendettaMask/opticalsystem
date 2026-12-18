using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

namespace OpticalSystemDesign.Core.Interactions;

internal static class ParaxialPhaseRules
{
    // For a finite point in the front focal plane, the entire bundle
    // emerges parallel, even for off-axis points and a downstream stop.
    internal static bool IsFrontFocalPlane(OpticalSurface obj, CoordinateSystem lens, double power)
    {
        if (power <= 0 || ObjectConjugate.IsInfinite(obj)
            || obj is not
            {
                Geometry: PlaneGeometry, InteractionModel: RefractiveReflectiveInteractionModel,
                IsReflective: false, MaterialAfter: AirMaterial { PressureAtmospheres: 1 }
            })
            return false;
        var axis = new Vector3D(0, 0, 1);
        var distance = -lens.ToLocalPoint(obj.CoordinateSystem.Origin).Z;
        return distance > 0 && 1 / distance == power
            && lens.ToLocalDirection(obj.CoordinateSystem.ToGlobalDirection(axis)) == axis;
    }

    // Refraction, reflection and a constant ruled-grating momentum shift at
    // planes preserve a plane wave. No aberrated/finite beam is approximated here.
    internal static bool IsPlaneWavePrefix(IReadOnlyList<OpticalSurface> prefix) => prefix.Count > 0
        && ObjectConjugate.IsInfinite(prefix[0])
        && prefix.Skip(1).All(s => (s.Geometry is PlaneGeometry or TiltedPlaneGeometry or NonSequentialGroupGeometry { HasUniformPlaneInterfaces: true })
            && s.InteractionModel is RefractiveReflectiveInteractionModel or RuledGratingInteractionModel or BirefringentInteractionModel or CoordinateReferenceInteractionModel
            && s.MaterialBefore.PropagationModel is HomogeneousPropagationModel
            && s.MaterialAfter.PropagationModel is HomogeneousPropagationModel);
}

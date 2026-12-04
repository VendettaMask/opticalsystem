using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

namespace OpticalSystemDesign.Core.Services;

public static partial class IlluminationMetrics
{
    // Reflection maps an axial scalar system's pupil, detector tangent frame,
    // apertures and power to the same solid-angle integral. Only exact sign
    // partners share work; no nearby fields, radii or wavelengths are merged.
    // Re-evaluate eligibility on every immutable analysis request.
    internal static bool CanReuseReflectedFields(Optic optic, bool usePolarization,
        IlluminationSamplingKind sampling, bool includeScalarTransmission)
    {
        if (usePolarization || sampling != IlluminationSamplingKind.AdaptivePupil
            || optic.FieldDefinition is not (FieldDefinitionKind.Angle or FieldDefinitionKind.ObjectHeight or FieldDefinitionKind.ParaxialImageHeight)
            || optic.Aperture.Kind == ApertureKind.ObjectConeAngle
            || optic.Apodization is not (null or UniformApodization or GaussianApodization or ZemaxApodization)) return false;
        foreach (var field in optic.Fields)
            if (field.VignetteFactorX != 0 || field.VignetteFactorY != 0
                || field.VignetteDecenterX != 0 || field.VignetteDecenterY != 0 || field.VignetteAngleDegrees != 0) return false;
        foreach (var surface in optic.SurfaceGroup.Items)
        {
            var pose = surface.CoordinateSystem;
            if (pose.Origin.X != 0 || pose.Origin.Y != 0 || pose.RotationXDegrees != 0
                || pose.RotationYDegrees != 0 || pose.RotationZDegrees != 0
                || surface.Geometry is not (PlaneGeometry { ReferenceIncidenceNormal: null } or StandardGeometry or EvenAsphereGeometry or OddAsphereGeometry)
                || surface.PhysicalAperture is not (null or CircularAperture or AnnularAperture or CircularObscurationAperture { OffsetX: 0, OffsetY: 0 })
                || surface.InteractionModel is not (RefractiveReflectiveInteractionModel or CoordinateReferenceInteractionModel or ParaxialLensInteractionModel)
                || surface.InteractionModel is ParaxialLensInteractionModel lens && lens.PowerX != lens.PowerY
                || includeScalarTransmission && surface.CoatingModel is not (NoneCoatingModel or SimpleCoatingModel)
                || surface.ScatteringModel is not null
                || !IsScalarMedium(surface.MaterialBefore) || !IsScalarMedium(surface.MaterialAfter)) return false;
        }
        return true;
    }

    private static bool IsScalarMedium(IMaterial material) =>
        material.PropagationModel is HomogeneousPropagationModel
        && material is AirMaterial or ConstantIndexMaterial or CauchyMaterial or SellmeierMaterial
            or PolynomialDispersionMaterial or AbbeMaterial or CatalogGlassMaterial or ModelGlassMaterial or TabulatedMaterial;

    // Scalar geometric power is wavelength-independent only when every value
    // consumed by transport is identical. Phase/PSF propagation is never reused.
    // No cross-request cache: callers re-check the current immutable snapshot.
    internal static bool HasIdenticalScalarTransport(Optic optic, double firstWave, double secondWave)
    {
        if (optic.Apodization is not (null or UniformApodization or GaussianApodization or ZemaxApodization)) return false;
        foreach (var surface in optic.SurfaceGroup.Items)
        {
            if (surface.InteractionModel is not (RefractiveReflectiveInteractionModel or CoordinateReferenceInteractionModel or ParaxialLensInteractionModel or ThinLensInteractionModel)
                || surface.CoatingModel is not NoneCoatingModel || surface.ScatteringModel is not null) return false;
            foreach (var material in new[] { surface.MaterialBefore, surface.MaterialAfter })
            {
                if (!IsScalarMedium(material)
                    || material.ExtinctionCoefficient(firstWave * 1000) != 0 || material.ExtinctionCoefficient(secondWave * 1000) != 0
                    || material.RefractiveIndex(firstWave * 1000) != material.RefractiveIndex(secondWave * 1000)) return false;
            }
        }
        return true;
    }
}

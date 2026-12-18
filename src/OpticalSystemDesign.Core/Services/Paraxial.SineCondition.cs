using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.Services;

public sealed partial class Paraxial
{
    /// <summary>Conrady/Welford OSC', including longitudinal spherical aberration relative
    /// to the paraxial exit pupil (Welford, Aberrations of Optical Systems, 1986, eq. 9.40).
    /// Positive/negative signs follow the signed meridional ray slopes. Not merely a sine ratio.</summary>
    public double SineConditionOffense(double wavelengthMicrometers)
    {
        ComputationCancellation.ThrowIfCancellationRequested(); EnsureCenteredOperandSystem();
        var surfaces = _optic.SurfaceGroup.Items;
        if (_optic.ImageSpaceAfocal || surfaces.Count < 3 || surfaces.Any(s => s.IsReflective))
            throw new NotSupportedException("Welford OSC currently requires a centered transmissive focal system.");
        var image = surfaces[^1];
        if (image.Geometry is not PlaneGeometry && !(image.Geometry is StandardGeometry g && (g.Radius == 0 || double.IsInfinity(g.Radius))))
            throw new NotSupportedException("Welford OSC requires a planar image reference.");
        if (image.MaterialBefore.RefractiveIndex(wavelengthMicrometers * 1000) != image.MaterialAfter.RefractiveIndex(wavelengthMicrometers * 1000))
            throw new NotSupportedException("Welford OSC currently requires identical incident/assigned image media.");
        var source = _optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, 0, 0, 1, wavelengthMicrometers, aimAtStop: true).Rays.Single();
        var diagnostic = _optic.SequentialRayTracer.DiagnoseApertures(source, stopAtIncidentImage: true, ignoreScalarTransmission: true);
        var real = diagnostic.UnclippedImage;
        if (real is null || !diagnostic.InsideAllApertures)
            throw new InvalidOperationException("OSC marginal ray did not physically reach the image plane.");
        var marginal = MarginalRay(wavelengthMicrometers);
        var paraSlope = marginal.Slopes[^1][0]; var sinImage = real.Direction.Y;
        if (paraSlope == 0 || sinImage == 0 || real.Direction.Z == 0)
            throw new InvalidOperationException("OSC requires finite nonzero marginal-ray image angles.");
        var paraFocus = -marginal.Heights[^1][0] / paraSlope;
        var local = image.CoordinateSystem.ToLocalPoint(real.Position);
        var realFocus = -local.Y * real.Direction.Z / sinImage;
        var pupil = EstimateExitPupilLocation(wavelengthMicrometers, out var atInfinity);
        double objectRatio;
        if (ObjectConjugate.IsInfinite(surfaces[0]))
            objectRatio = source.Origin.Y / marginal.Heights[0][0];
        else
        {
            var slope = marginal.Slopes[0][0];
            if (slope == 0) throw new InvalidOperationException("OSC object marginal angle is zero.");
            objectRatio = source.Direction.Y / slope;
        }
        // With a telecentric pupil at infinity the two axial-distance ratios tend to one.
        var sphericalCorrection = atInfinity ? 1 : (paraFocus - pupil) / (realFocus - pupil);
        var result = objectRatio * paraSlope / sinImage * sphericalCorrection - 1;
        return double.IsFinite(result) ? result : throw new InvalidOperationException("OSC has a singular pupil/focus normalization.");
    }
}

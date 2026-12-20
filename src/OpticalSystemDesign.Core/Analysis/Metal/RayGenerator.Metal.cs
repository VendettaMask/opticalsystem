using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Raytrace;

public sealed partial class RayGenerator
{
    internal (double X, double Y)[]? MetalStopTargets(double hx, double hy, IReadOnlyList<PupilSample> points) =>
        ParaxialStopTargets(points, ResolveVignetting(hx, hy));

    // At a centered, untilted object, AimedPupilDirection and PupilLaunchDirection
    // use the same displacement. Preserve that seed before bundle normalization.
    internal Func<PupilSample, (Vector3D Origin, Vector3D Direction, double Power)> PrepareUnaimedGrid(
        double hx, double hy, double wavelength, bool aimingSeed = false)
    {
        OpticCapabilityPreflight.EnsureSupported(_optic, OpticCapabilityOperation.RayTrace);
        ValidateNormalized(hx, nameof(hx));
        ValidateNormalized(hy, nameof(hy));
        var field = NormalizedFieldToValues(hx, hy);
        var launch = ResolveRealImageLaunch(field.X, field.Y, aimingSeed);
        var radius = EntrancePupilRadius();
        var context = new FieldRayContext(hx, hy, ResolveVignetting(hx, hy), EntrancePupilGlobalCenter(),
            FieldOrigin(field.X, field.Y, 0, 0, radius, launch), ObjectConjugate.IsInfinite(_optic.SurfaceGroup.Items[0]));
        return point =>
        {
            ValidateNormalized(point.X, nameof(point.X));
            ValidateNormalized(point.Y, nameof(point.Y));
            if (point.X * point.X + point.Y * point.Y > 1 + NormalizedCoordinateTolerance)
                throw new ArgumentOutOfRangeException(nameof(point));
            var ray = CreateFieldRay(field.X, field.Y, point.X, point.Y, radius, true, launch, wavelength,
                aimAtStop: false, fieldRayContext: context);
            return (ray.Origin, aimingSeed ? ray.Direction : Normalize(ray.Direction), point.Weight * ApodizationIntensity(point.X, point.Y, radius));
        };
    }
}

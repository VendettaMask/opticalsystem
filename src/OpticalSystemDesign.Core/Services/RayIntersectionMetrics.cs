using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Services;

public static class RayIntersectionMetrics
{
    /// <summary>Tests the physical intercept against the single-valued local sag branch.</summary>
    public static bool IsHyperhemisphere(OpticalSurface surface, Vector3D globalIntercept)
    {
        var point = surface.CoordinateSystem.ToLocalPoint(globalIntercept);
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
            throw new ArgumentException("Ray intercept must be finite.", nameof(globalIntercept));
        var sag = surface.Geometry.Sag(point.X, point.Y);
        if (!double.IsFinite(sag)) return true;
        // A trace intersection is iterative for general surfaces. Its residual
        // must not turn ordinary roundoff into a different geometric branch.
        var scale = Math.Max(1, Math.Max(Math.Abs(sag), Math.Abs(point.Z)));
        return Math.Abs(point.Z - sag) > 1e-9 * scale;
    }
}

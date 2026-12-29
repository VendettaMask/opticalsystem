using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

/// <summary>Field-weighted, polychromatic centroid RMS in µm (position) or mrad (outgoing angle).</summary>
public sealed record QuickAdjustMetric(double Radial, double X, double Y, IReadOnlyList<int> RayCounts)
{
    public static QuickAdjustMetric Evaluate(Optic optic, int surfaceNumber, bool angular)
    {
        var pupil = ApertureSampler.GenerateHexapolarRings(6);
        var counts = new List<int>();
        double fieldWeight = 0, sumX = 0, sumY = 0;
        foreach (var field in optic.Fields)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            if (!double.IsFinite(field.Weight) || field.Weight < 0)
                throw new InvalidOperationException("视场权重必须为有限非负值。");
            if (field.Weight == 0) continue;
            var (hx, hy) = FieldCoordinates.Normalize(optic.Fields, field.X, field.Y);
            var rays = new List<WeightedLocalRay>();
            for (var w = 0; w < optic.Wavelengths.Count; w++)
            {
                var weight = optic.Wavelengths[w].Weight;
                if (!double.IsFinite(weight) || weight < 0)
                    throw new InvalidOperationException("多波长权重必须为有限非负值。");
                if (weight == 0) continue;
                // A single-wavelength trace has unit spectral weight. Keep the separate
                // counts to reject apparent gains caused by clipping a field or colour.
                var mono = RayBundleMetrics.Trace(optic, surfaceNumber, w + 1, hx, hy, pupil,
                    includeSurfaceTransmission: false);
                if (mono.Length < 2) throw new InvalidOperationException("评价面上的有效光线不足。");
                counts.Add(mono.Length);
                foreach (var ray in mono) rays.Add(ray with { Weight = ray.Weight * weight });
            }
            if (rays.Count == 0) throw new InvalidOperationException("请设置正权重的视场和波长。");

            var center = RayBundleMetrics.Centroid(rays);
            var referenceX = angular ? RayBundleMetrics.AngularCentroid(rays, true) : center.X;
            var referenceY = angular ? RayBundleMetrics.AngularCentroid(rays, false) : center.Y;
            double xx = 0, yy = 0, x = 0, y = 0, total = 0;
            foreach (var ray in rays)
            {
                var dx = angular ? Angle(ray.Direction.X, ray.Direction.Z, referenceX) : ray.Position.X - referenceX;
                var dy = angular ? Angle(ray.Direction.Y, ray.Direction.Z, referenceY) : ray.Position.Y - referenceY;
                total += ray.Weight;
                x += ray.Weight * dx;
                y += ray.Weight * dy;
                xx += ray.Weight * dx * dx;
                yy += ray.Weight * dy * dy;
            }
            // Use the mean of unwrapped local angles, including for reflected beams at ±π.
            var mx = x / total;
            var my = y / total;
            sumX += field.Weight * Math.Max(0, xx / total - mx * mx);
            sumY += field.Weight * Math.Max(0, yy / total - my * my);
            fieldWeight += field.Weight;
        }
        if (!(fieldWeight > 0)) throw new InvalidOperationException("请设置正权重的视场和波长。");
        if (!double.IsFinite(sumX + sumY) || !double.IsFinite(fieldWeight))
            throw new InvalidOperationException("评价面上的有效光线不足。");
        return new(1000 * Math.Sqrt((sumX + sumY) / fieldWeight),
            1000 * Math.Sqrt(sumX / fieldWeight), 1000 * Math.Sqrt(sumY / fieldWeight), counts);
    }

    private static double Angle(double transverse, double z, double reference) =>
        Math.IEEERemainder(Math.Atan2(transverse, z) - reference, Math.Tau);
}

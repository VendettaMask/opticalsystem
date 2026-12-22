using OpticalSystemDesign.Core.Geometries;
using static OpticalSystemDesign.Core.LensDfm.DfmCategory;
using static OpticalSystemDesign.Core.LensDfm.DfmStatus;

namespace OpticalSystemDesign.Core.LensDfm;

internal static class SurfaceGeometry
{
    internal static SurfaceManufacturabilityMetrics? Compute(RadialFace f, DfmEvaluation e)
    {
        var n = f.Number;
        if (!f.Supported)
        {
            e.Add("SurfaceType", Geometry, Unsupported, face: n, source: f.Surface.Geometry.Kind);
            return null;
        }
        if (!(f.Clear > 0 && f.Clear <= f.Edge && f.Clear <= f.Flat) || double.IsNaN(f.Flat))
        {
            e.Add("ClearDiameter", Geometry, f.Clear == 0 ? Unknown : Invalid, f.Clear * 2, "mm", n);
            return null;
        }
        if (!f.Covers(f.Edge))
        {
            e.Add("FinishedDomain", Geometry, Invalid, face: n, radius: f.Edge);
            return null;
        }
        var covers = f.Covers(f.Process);
        if (!covers) e.Add("ProcessDomain", Allowance, Invalid, face: n, radius: f.Process, estimated: e.AssumedAllowance);
        var end = covers ? f.Process : f.Edge;
        var grid = RadialSearch.Grid(end, e.Fast, f.Sag, f.Clear, f.Edge, f.Flat, f.Zone, f.Options.CoatingDiameter / 2);
        if (f.Numerical) e.Add("NumericalDerivatives", Curvature, Pass, face: n, estimated: true);
        if (f.Flat < end) e.Add("FlatRim", Geometry, Pass, f.Flat, "mm", n);
        var inflections = f.Aspheric ? RadialSearch.Roots(grid, r => f.Differential(r).Second).ToArray() : [];
        var turning = f.Aspheric ? RadialSearch.Roots(grid, r => f.Differential(r).Slope).ToArray() : [];
        var knots = grid.Concat(inflections).Concat(turning).Distinct().Order().ToArray();
        var samples = knots.Select(f.Sample).ToArray();
        if (samples.Any(p => !double.IsFinite(p.Sag) || !double.IsFinite(p.AngleRad)))
        {
            e.Add("ProfileDomain", Geometry, Invalid, face: n);
            return null;
        }
        static double Peak(RadialSample s) => Math.Max(Math.Abs(s.MeridionalCurvature ?? 0), Math.Abs(s.SagittalCurvature ?? 0));
        if (f.Aspheric && !e.Fast)
        {
            var extra = new List<RadialSample>();
            for (var i = 1; i + 1 < samples.Length; i++)
                if (Peak(samples[i]) > Peak(samples[i - 1]) && Peak(samples[i]) > Peak(samples[i + 1]))
                    extra.Add(f.Sample(RadialSearch.Minimize(knots[i - 1], knots[i + 1], r => -Peak(f.Sample(r)))));
            samples = samples.Concat(extra).DistinctBy(s => s.Radius).OrderBy(s => s.Radius).ToArray();
        }
        var maxAngle = samples.MaxBy(p => Math.Abs(p.AngleRad))!;
        var critical = samples.MaxBy(Peak)!;
        var clear = samples.Where(p => p.Radius <= f.Clear).Max(p => Math.Abs(p.AngleRad));
        double? concave = null, convex = null;
        double area = 0, arc = 0, rate = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var s = samples[i];
            Include(s.MeridionalCurvature);
            Include(s.SagittalCurvature);
            if (i == 0) continue;
            var p = samples[i - 1];
            var dr = s.Radius - p.Radius;
            var length = double.Hypot(dr, s.Sag - p.Sag);
            arc += length;
            area += Math.PI * (p.Radius + s.Radius) * length;
            if (dr > 1e-10 * end && s.Radius <= f.Flat &&
                s.MeridionalCurvature is double m && p.MeridionalCurvature is double previous)
                rate = Math.Max(rate, Math.Abs(m - previous) / dr);
        }
        void Include(double? curvature)
        {
            if (curvature is not double k || k == 0 || !double.IsFinite(1 / k)) return;
            if (f.Side * k < 0) concave = Math.Min(concave ?? double.MaxValue, Math.Abs(1 / k));
            else convex = Math.Min(convex ?? double.MaxValue, Math.Abs(1 / k));
        }

        if (f.Sphere && f.Flat >= end)
        {
            var radius = Math.Abs(f.Radius!.Value);
            arc = radius * Math.Asin(end / radius);
            area = 2 * Math.PI * (radius * Math.Abs(f.Sag(end)));
        }
        var fitEnd = f.Options.FitDiameter / 2 ?? f.Clear;
        SphereFit? fit = null;
        if (f.Aspheric)
        {
            if (!(fitEnd > 0 && fitEnd <= Math.Min(end, f.Flat)))
                e.Add("FitDiameter", Asphere, Unknown, face: n);
            else
            {
                fit = FitSphere(f, fitEnd, e.Config);
                e.Metric("AsphericDeparture", Asphere, fit.MaximumAbsolute, "mm", n, fit.MaximumLocation);
                e.Metric("DepartureSlope", Asphere, fit.MaximumSlope, "1", n, fit.MaximumSlopeLocation);
            }
            e.Metric("Inflections", Asphere, inflections.Length, "1", n);
            if (turning.Any(r => r > f.Clear)) e.Add("OuterReversal", Asphere, Warning, face: n, radius: turning.First(r => r > f.Clear));
            if (inflections.Any(r => r > f.Clear)) e.Add("OuterInflection", Asphere, Warning, face: n, radius: inflections.First(r => r > f.Clear));
            if (samples.Any(s => s.SagittalCurvature == null || s.MeridionalCurvature == null))
                e.Add("SingularCurvature", Asphere, Unknown, face: n);
        }
        var metrics = new SurfaceManufacturabilityMetrics(n, f.Surface.Geometry.Kind, 2 * f.Clear, 2 * f.Edge,
            2 * f.Process, f.Radius, f.Surface.Conic, f.Sag(f.Clear), f.Sag(f.Edge), covers ? f.Sag(f.Process) : null,
            Math.Abs(maxAngle.AngleRad), maxAngle.Radius, Math.Abs(maxAngle.Slope ?? 0), clear,
            Math.PI / 2 - f.Side * Math.Atan(f.Differential(f.Edge).Slope), arc, area, concave, convex,
            Peak(critical), critical.Radius, DfmEvaluation.Finite(rate), inflections, turning, fit, e.Fast ? [] : samples);
        if (maxAngle.Slope == null) metrics = metrics with { MaxSlope = null };
        e.Metric("ClearRatio", Edge, metrics.ClearRatio, "1", n);
        e.Metric("AngleDegrees", Curvature, metrics.MaxAngleDegrees, "deg", n, maxAngle.Radius,
            estimated: maxAngle.Radius > f.Edge && e.AssumedAllowance);
        e.Metric("ClearAngle", Curvature, clear, "rad", n);
        e.Metric("FinishedAngle", Curvature, samples.Where(p => p.Radius <= f.Edge).Max(p => Math.Abs(p.AngleRad)), "rad", n);
        e.Metric("ClearSag", Curvature, metrics.ClearSag, "mm", n);
        e.Metric("EdgeSag", Curvature, metrics.EdgeSag, "mm", n);
        if (covers) e.Metric("ProcessSag", Curvature, metrics.ProcessSag, "mm", n, estimated: e.AssumedAllowance);
        if (f.Sphere) e.Metric("RadiusDiameter", Curvature, metrics.RadiusDiameterRatio, "1", n);
        if (!f.Plane && samples.Where(s => s.Radius <= f.Edge).Max(s => Math.Abs(s.Sag)) <= e.Config.WeakSag)
            e.Add("WeakCurvature", Curvature, Warning, Math.Abs(metrics.EdgeSag), "mm", n);
        if (Peak(critical) > 0)
            e.Metric("LocalCurvatureRadius", Curvature, 1 / Peak(critical), "mm", n, critical.Radius);
        if (!e.Fast && covers) ProcessChecks.Face(f, metrics, samples, e);
        ProcessChecks.InspectionRequirements(f, metrics, e);
        return metrics;
    }

    // Minimize axial residual over signed curvature. The best piston for each
    // curvature is the weighted mean residual, eliminating a second search axis.
    private static SphereFit FitSphere(RadialFace face, double end, DfmConfig cfg)
    {
        var count = cfg.Mode == DfmMode.Fast ? 48 : 256;
        var radii = Enumerable.Range(0, count + 1).Select(i => end * ((double)i / count)).ToArray();
        var sag = radii.Select(face.Sag).ToArray();
        var weights = radii.Select((r, i) => (i == 0 || i == count ? 0.5 : 1) * (cfg.AreaWeighted ? r : 1)).ToArray();
        var total = weights.Sum();
        static double Reference(double c, double r) => c == 0 ? 0 : RotationalSurfaceEquation.StandardSag(1 / c, 0, r, 0);
        double Cost(double c, out double offset)
        {
            var sum = 0d;
            if (cfg.FreeVertex)
                for (var i = 0; i <= count; i++) sum += weights[i] * (sag[i] - Reference(c, radii[i]));
            offset = sum / total;
            var error = 0d;
            for (var i = 0; i <= count; i++)
            {
                var d = sag[i] - Reference(c, radii[i]) - offset;
                error += weights[i] * d * d;
            }
            return error / total;
        }
        var bound = 1 / end;
        var c = RadialSearch.Minimize(-bound, bound, x => Cost(x, out _));
        c = new[] { c, 0, -bound, bound }.MinBy(x => Cost(x, out _));
        var rms = Math.Sqrt(Cost(c, out var piston));
        DeparturePoint Point(double r)
        {
            var q = Math.Max(0, 1 - c * c * r * r);
            var (s, second) = face.Differential(r);
            return new(r, face.Sag(r) - Reference(c, r) - piston, DfmEvaluation.Finite(s - c * r / Math.Sqrt(q)),
                DfmEvaluation.Finite(second - c / Math.Pow(q, 1.5)));
        }
        var points = radii.Concat(RadialSearch.Roots(radii, r => Point(r).Slope ?? double.NaN))
            .Concat(RadialSearch.Roots(radii, r => Point(r).Second ?? double.NaN)).Distinct().Order().Select(Point).ToArray();
        var peak = points.MaxBy(p => Math.Abs(p.Departure))!;
        var maxSlope = points.MaxBy(p => Math.Abs(p.Slope ?? 0))!;
        var validSlope = points.All(p => p.Slope.HasValue);
        var slopeRms = validSlope ? Math.Sqrt(radii.Select((r, i) => weights[i] * Math.Pow(Point(r).Slope!.Value, 2)).Sum() / total) : (double?)null;
        return new(2 * end, cfg.AreaWeighted, cfg.FreeVertex, c == 0 ? null : 1 / c, piston,
            Math.Abs(peak.Departure), peak.Radius, points.Max(p => p.Departure) - points.Min(p => p.Departure), rms,
            validSlope ? Math.Abs(maxSlope.Slope!.Value) : null, validSlope ? maxSlope.Radius : null, slopeRms,
            points[^1].Slope, cfg.Mode == DfmMode.Fast ? [] : points);
    }
}

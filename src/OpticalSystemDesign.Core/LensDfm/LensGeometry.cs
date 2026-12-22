using static OpticalSystemDesign.Core.LensDfm.DfmCategory;
using static OpticalSystemDesign.Core.LensDfm.DfmStatus;

namespace OpticalSystemDesign.Core.LensDfm;

internal static class LensGeometry
{
    internal static LensGeometryMetrics? Compute(RadialFace a, RadialFace b, DfmEvaluation e)
    {
        var ct = a.Surface.Thickness;
        var edge = a.Edge;
        var process = a.Process;
        double T(double r) => ct + b.Sag(r) - a.Sag(r);
        double Gradient(double r) => b.Differential(r).Slope - a.Differential(r).Slope;
        var validProcess = a.Covers(process) && b.Covers(process);
        var end = validProcess ? process : edge;
        var grid = RadialSearch.Grid(end, e.Fast, T, a.Clear, b.Clear, a.Zone, b.Zone, edge, a.Flat, b.Flat);
        var gradientExtrema = RadialSearch.Roots(grid,
            r => b.Differential(r).Second - a.Differential(r).Second);
        var partition = grid.Concat(gradientExtrema).Distinct().Order().ToArray();
        var radii = partition.Concat(RadialSearch.Roots(partition, Gradient)).Distinct().Order().ToArray();
        var points = radii.Select(r => new ThicknessPoint(r, T(r))).ToArray();
        if (points.Any(p => !double.IsFinite(p.Thickness)))
        {
            e.Add("ThicknessDomain", Geometry, Invalid);
            return null;
        }
        var finished = points.Where(p => p.Radius <= edge).ToArray();
        var min = finished.MinBy(x => x.Thickness)!;
        var max = finished.MaxBy(x => x.Thickness)!;
        var processMin = validProcess ? points.Where(p => p.Radius >= edge).MinBy(x => x.Thickness) : null;
        var et = T(edge);
        // Include tangencies at stationary points, even when thickness never changes sign.
        var contacts = RadialSearch.Roots(radii, T)
            .Concat(points.Where(p => p.Thickness == 0).Select(p => p.Radius)).Distinct().Order().ToArray();
        var g = new LensGeometryMetrics(edge * 2, process * 2, ct, et, validProcess ? T(process) : null,
            T(a.Clear), T(b.Clear), min, max, DfmEvaluation.Finite(finished.Max(p => Math.Abs(Gradient(p.Radius)))),
            processMin?.Thickness, contacts, e.Fast ? [] : points);
        e.Metric("CenterThickness", Thickness, ct, "mm");
        e.Metric("CenterAspect", Thickness, g.CenterAspect, "1");
        e.Metric("MaximumThickness", Thickness, max.Thickness, "mm", radius: max.Radius);
        e.Metric("MinimumThickness", Thickness, min.Thickness, "mm", radius: min.Radius);
        e.Metric("EdgeThickness", Thickness, et, "mm", radius: edge);
        if (min.Thickness <= 0 || contacts.Any(r => r <= edge))
            e.Add("FinishedIntersection", Geometry, Invalid, min.Thickness, "mm", radius: min.Radius);
        else
        {
            e.Add("FinishedGeometry", Geometry, Pass);
            e.Metric("MinimumAspect", Thickness, g.MinimumAspect, "1", radius: min.Radius);
            e.Metric("EdgeAspect", Thickness, g.EdgeAspect, "1");
            e.Metric("ThicknessRatio", Thickness, g.ThicknessRatio, "1");
            e.Metric("ThicknessVariation", Thickness, g.Variation, "1");
            if (!e.Config.Rules.ContainsKey("EdgeAspect")) e.Add("EdgeAspectLimit", Thickness, Unknown);
            if (!e.Config.Rules.ContainsKey("MinimumAspect")) e.Add("MinimumAspectLimit", Thickness, Unknown);
        }
        if (validProcess && min.Thickness > 0)
        {
            if (points.Any(p => p.Radius > edge && p.Thickness <= 0) || contacts.Any(r => r > edge))
                e.Add("AllowanceIntersection", Allowance, Invalid, processMin!.Thickness, "mm",
                    radius: processMin.Radius, estimated: e.AssumedAllowance);
            else
            {
                e.Metric("ProcessEdge", Allowance, g.ProcessEdgeThickness, "mm", radius: process, estimated: e.AssumedAllowance);
                e.Metric("ProcessMinimum", Allowance, processMin!.Thickness, "mm", radius: processMin.Radius, estimated: e.AssumedAllowance);
                if (e.Config.Rules.GetValueOrDefault("ProcessEdge") is { Enabled: true, Lower: double limit }
                    && g.ProcessEdgeThickness < limit && et >= limit && processMin.Thickness > 0)
                {
                    var first = RadialSearch.Roots(radii, r => T(r) - limit).FirstOrDefault(r => r >= edge, edge);
                    e.Add("AllowanceAtLimit", Allowance, Warning, (first - edge) * 2, "mm", estimated: true,
                        advice: "LensDfm.ReduceAllowance");
                    e.Add("RequiredCenterIncrease", Allowance, Warning, limit - processMin.Thickness, "mm",
                        estimated: true, advice: "LensDfm.IncreaseCenter");
                }
            }
        }
        return g;
    }

    internal static void Centering(RadialFace a, RadialFace b, DfmEvaluation e)
    {
        if (a.Aspheric || b.Aspheric || a.Plane && b.Plane)
        {
            e.Add("Karow", CenteringCategory, NotApplicable);
            e.Add("CenterDistance", CenteringCategory, NotApplicable);
            return;
        }
        var estimated = a.Sphere && !a.Options.ContactDiameter.HasValue || b.Sphere && !b.Options.ContactDiameter.HasValue;
        var da = a.Options.ContactDiameter ?? 2 * a.Clear;
        var db = b.Options.ContactDiameter ?? 2 * b.Clear;
        if (da <= 0 || db <= 0 || da > 2 * Math.Min(a.Edge, a.Flat) || db > 2 * Math.Min(b.Edge, b.Flat)
            || !double.IsFinite(da + db))
            e.Add("KarowContact", CenteringCategory, Unknown);
        else
            e.Metric("Karow", CenteringCategory, Math.Abs((da / a.Radius ?? 0) - (db / b.Radius ?? 0)), "1",
                estimated: estimated, source: estimated ? "ClearDiameterEstimate" : "BellChuckContact");
        if (a.Radius is not double front || b.Radius is not double back)
        {
            e.Add("CenterDistance", CenteringCategory, NotApplicable);
            return;
        }
        var distance = Math.Abs(front - back - a.Surface.Thickness);
        e.Metric("CenterDistance", CenteringCategory, distance, "mm");
        if (distance == 0)
        {
            e.Add("Concentric", CenteringCategory, HighRisk, 0, "mm");
            e.Add("AxisSensitivity", CenteringCategory, NotApplicable);
            return;
        }
        var angle = Math.Atan2(e.Config.CenterOffset, distance);
        e.Add("CenterOffset", CenteringCategory, Pass, e.Config.CenterOffset, "mm", estimated: true);
        foreach (var (unit, factor) in new[] { ("rad", 1d), ("deg", 180 / Math.PI), ("arcmin", 10800 / Math.PI), ("arcsec", 648000 / Math.PI) })
            e.Add("AxisSensitivity", CenteringCategory, Pass, angle * factor, unit, estimated: true);
    }

    private const DfmCategory CenteringCategory = DfmCategory.Centering;

    internal static double? Chamfer(RadialFace f, DfmEvaluation e)
    {
        var rim = f.Edge;
        var angle = Math.Atan(f.Differential(rim).Slope) * f.Side;
        e.Metric("MaterialAngle", Edge, Math.PI / 2 + angle, "rad", f.Number);
        e.Metric("EdgeAngle", Edge, Math.PI / 2 - angle, "rad", f.Number);
        e.Metric("RadialMargin", Edge, rim - f.Clear, "mm", f.Number);
        e.Metric("PolishingMargin", Edge, f.OpticalEnd - f.Clear, "mm", f.Number);
        e.Metric("ProfileMargin", Edge, Math.Min(f.Flat, rim) - f.Clear, "mm", f.Number);
        e.Metric("CenteringStock", Edge, f.Process - rim, "mm", f.Number, estimated: e.AssumedAllowance);
        if (f.Options.Bevel is not { } bevel)
        {
            e.Add("Bevel", Edge, Unknown, face: f.Number);
            return null;
        }
        var start = rim - bevel.Width;
        if (!(bevel.Width >= 0 && start >= 0 && bevel.AngleRad >= 0 && bevel.AngleRad < Math.PI / 2))
        {
            e.Add("BevelDefinition", Edge, Invalid, face: f.Number);
            return null;
        }
        var slope = Math.Tan(bevel.AngleRad);
        double Depth(double r) => f.Side * (f.Sag(start) - f.Sag(r)) + (r - start) * slope;
        var grid = RadialSearch.Grid(rim, e.Fast, Depth, start, f.Flat, f.Zone);
        var min = grid.Concat(RadialSearch.Roots(grid, r => slope - f.Side * f.Differential(r).Slope))
            .Where(r => r >= start).Min(Depth);
        var h = Depth(rim);
        if (min < -1e-12 || !double.IsFinite(h))
        {
            e.Add("BevelCut", Edge, Invalid, min, "mm", f.Number);
            return null;
        }
        e.Add("BevelWidth", Edge, Pass, bevel.Width, "mm", f.Number);
        e.Add("BevelHeight", Edge, Pass, h, "mm", f.Number);
        if (start < f.Clear) e.Add("BevelIntrusion", Edge, Invalid, start - f.Clear, "mm", f.Number);
        else e.Metric("ProtectedMargin", Edge, start - f.Clear, "mm", f.Number);
        return h;
    }
}

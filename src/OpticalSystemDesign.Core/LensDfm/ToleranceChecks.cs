using OpticalSystemDesign.Core.Geometries;
using static OpticalSystemDesign.Core.LensDfm.DfmCategory;
using static OpticalSystemDesign.Core.LensDfm.DfmStatus;
using static OpticalSystemDesign.Core.LensDfm.ToleranceKind;

namespace OpticalSystemDesign.Core.LensDfm;

internal static class ToleranceChecks
{
    internal static void Evaluate(LensManufacturabilityInput input, RadialFace a, RadialFace b,
        LensGeometryMetrics g, MaterialManufacturingProperties? material, DfmEvaluation e)
    {
        var t = input.Requirements;
        var cap = e.Config.Capability;
        if (t.Count == 0)
        {
            e.Add("Requirements", Tolerance, Unknown);
            return;
        }
        foreach (var (kind, requested) in t)
        {
            var unit = kind switch
            {
                Wedge or Centration => "rad",
                Scratch or Dig => "grade",
                Homogeneity => "1",
                StressBirefringence => "nm/cm",
                _ => "mm"
            };
            var id = $"Tolerance.{kind}";
            e.Capability(id, Tolerance, requested, unit, lower: cap.Tolerances.TryGetValue(kind, out var limit) ? limit : null);
            if (cap.Uncertainties.TryGetValue(kind, out var u) && requested > 0 && kind is not (Scratch or Dig))
                e.Metric($"MeasurementRatio.{kind}", Inspection, u / requested, "1", source: cap.Source);
            else e.Add($"MeasurementRatio.{kind}", Inspection, kind is Scratch or Dig ? NotApplicable : Unknown);
        }
        bool Strict(ToleranceKind kind) => t.TryGetValue(kind, out var value)
            && e.Config.Tight.TryGetValue(kind, out var tight) && value <= tight;
        bool Risk(string rule) => e.Checks.Any(c => c.RuleId == rule && c.Status is Warning or HighRisk or Critical);
        void Combination(string id, bool condition)
        {
            if (condition) e.Add(id, Tolerance, HighRisk);
        }
        var figure = Strict(SurfacePV) || Strict(SurfaceRms);
        Combination("CenterAndFigure", Strict(CenterThickness) && figure);
        Combination("EdgeAndDiameter", Risk("EdgeThickness") && Strict(Diameter));
        Combination("AspectAndFigure", Risk("CenterAspect") && figure);
        Combination("CurveAndClear", Risk("RadiusDiameter") && Risk("ClearRatio"));
        Combination("ConcentricAndCentration", (Risk("CenterDistance") || Risk("Concentric")) && Strict(Centration));
        Combination("SoftAndRoughness", material?.Soft == true && Strict(Roughness));
        Combination("ThinAndCoating", (Risk("CenterAspect") || Risk("EdgeThickness")) && Strict(CoatedPV));
        Combination("DepartureAndMSF", Risk("AsphericDeparture") && Strict(MidSpatial));
        if (e.Config.Tight.Count == 0) e.Add("CombinationLimits", Tolerance, Unknown);

        var ct = t.GetValueOrDefault(CenterThickness);
        var od = t.GetValueOrDefault(Diameter);
        var stock = t.GetValueOrDefault(ToleranceKind.Allowance);
        if (ct >= g.CenterThickness || od >= g.Diameter || stock > g.ProcessDiameter - g.Diameter + 1e-12)
        {
            e.Add("ToleranceRange", Tolerance, Critical);
            return;
        }
        var margin = (g.Diameter - od) / 2 - Math.Max(a.Clear, b.Clear);
        e.Add("WorstMargin", Tolerance, margin < 0 ? Critical : Pass, margin, "mm");
        var first = Variants(a, t.GetValueOrDefault(FrontRadius), e);
        var second = Variants(b, t.GetValueOrDefault(BackRadius), e);
        if (first.Length == 0 || second.Length == 0) return;
        var minEdge = double.PositiveInfinity;
        var maxEdge = double.NegativeInfinity;
        var minThickness = double.PositiveInfinity;
        var minProcess = double.PositiveInfinity;
        var finishedDomain = true;
        var processDomain = true;
        var start = a.Edge - od / 2;
        var end = a.Edge + od / 2;
        var lowStock = a.Process - (od + stock) / 2;
        var highStock = a.Process + (od + stock) / 2;
        foreach (var front in first)
            foreach (var back in second)
            {
                double T(double r) => g.CenterThickness + back.Sag(r) - front.Sag(r);
                if (!front.Covers(end) || !back.Covers(end)) { finishedDomain = false; continue; }
                var hasStock = front.Covers(highStock) && back.Covers(highStock);
                processDomain &= hasStock;
                var grid = RadialSearch.Grid(hasStock ? highStock : end, false, T,
                    start, end, lowStock, front.Flat, back.Flat, front.Zone, back.Zone);
                var candidates = RadialSearch.Roots(grid, r => back.Differential(r).Slope - front.Differential(r).Slope);
                foreach (var r in grid.Concat(candidates))
                {
                    var nominal = T(r);
                    if (r <= end) minThickness = Math.Min(minThickness, nominal - ct);
                    if (r >= start && r <= end)
                    {
                        minEdge = Math.Min(minEdge, nominal - ct);
                        maxEdge = Math.Max(maxEdge, nominal + ct);
                    }
                    if (hasStock && r >= lowStock) minProcess = Math.Min(minProcess, nominal - ct);
                }
            }
        if (!finishedDomain)
        {
            e.Add("FinishedToleranceDomain", Tolerance, Critical);
            return;
        }
        e.Metric("WorstEdge", Tolerance, minEdge, "mm");
        e.Metric("WorstMinimum", Tolerance, minThickness, "mm");
        if (minThickness <= 0) e.Add("ToleranceIntersection", Tolerance, Critical, minThickness, "mm");
        if (processDomain)
            e.Add("WorstProcessEdge", Tolerance, minProcess <= 0 ? Critical : Pass, minProcess, "mm", estimated: e.AssumedAllowance);
        else e.Add("ProcessToleranceDomain", Tolerance, Critical);
        if (t.TryGetValue(EdgeThickness, out var allowed))
        {
            var delta = Math.Max(g.EdgeThickness - minEdge, maxEdge - g.EdgeThickness);
            e.Add("EdgeOverconstraint", Tolerance, delta > allowed ? HighRisk : Pass, allowed - delta, "mm");
        }
    }

    // For fixed conic and additive sag terms the sag is monotonic in base
    // curvature within a single real branch. Never vary the live prescription.
    private static RadialFace[] Variants(RadialFace f, double dr, DfmEvaluation e)
    {
        if (dr == 0) return [f];
        if (f.Radius is not double r || dr >= Math.Abs(r) || f.Surface.Geometry is not
            (StandardGeometry or EvenAsphereGeometry or OddAsphereGeometry or ForbesQGeometry or NormalizedPolynomialGeometry))
        {
            e.Add("RadiusToleranceDomain", Tolerance, f.Plane ? NotApplicable : dr >= Math.Abs(f.Radius ?? 0) ? Critical : Unsupported,
                face: f.Number);
            return f.Plane ? [f] : [];
        }
        RadialFace Change(double radius)
        {
            var copy = f.Surface.Clone();
            copy.Radius = radius;
            return new(copy, f.Options, f.Side == -1, 2 * f.Edge, 2 * f.Process);
        }
        var variants = new[] { Change(r - dr), Change(r + dr) };
        e.Metric("RelativeRadiusTolerance", Tolerance, dr / Math.Abs(r), "1", f.Number);
        foreach (var (id, at) in new[] { ("ClearSagChange", f.Clear), ("ProcessSagChange", f.Process) })
            if (f.Covers(at) && variants.All(v => v.Covers(at)))
                e.Metric(id, Tolerance, variants.Max(v => Math.Abs(v.Sag(at) - f.Sag(at))), "mm", f.Number, at);
            else e.Add(id, Tolerance, Critical, face: f.Number, radius: at);
        return variants;
    }
}

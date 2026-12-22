using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.LensDfm.DfmCategory;
using static OpticalSystemDesign.Core.LensDfm.DfmStatus;

namespace OpticalSystemDesign.Core.LensDfm;

/// <summary>Analyzes a stable prescription in native mm. No geometry, solve or trace state is written.</summary>
public static class LensManufacturabilityAnalyzer
{
    private static readonly Lazy<DfmConfig> Default = new(() => DfmConfig.Load());

    public static IReadOnlyList<LensManufacturabilityResult> AnalyzeAllLenses(Optic opticalSystem,
        DfmConfig? config = null, Func<LensManufacturabilityInput, LensManufacturabilityInput>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(opticalSystem);
        config ??= Default.Value;
        var results = new List<LensManufacturabilityResult>();
        var rows = opticalSystem.SurfaceGroup.Items;
        for (var i = 1; i + 1 < rows.Count; i++)
        {
            var front = rows[i];
            var material = front.Material.Trim();
            if (material.Length == 0 || material.Equals("Air", StringComparison.OrdinalIgnoreCase)
                || material.Equals("Vacuum", StringComparison.OrdinalIgnoreCase)
                || material.Equals("Mirror", StringComparison.OrdinalIgnoreCase)) continue;
            var input = new LensManufacturabilityInput(front, rows[i + 1])
            {
                ObjectId = $"{opticalSystem.Name}/S{front.Number}-S{rows[i + 1].Number}",
                LensNumber = results.Count + 1
            };
            results.Add(AnalyzeLens(configure?.Invoke(input) ?? input, config));
        }
        return results;
    }

    public static SurfaceDfmResult AnalyzeSurface(OpticalSurface surface, DfmConfig? config = null,
        FaceOptions? options = null, bool rear = false, double? diameter = null, double? allowance = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ComputationCancellation.ThrowIfCancellationRequested();
        config ??= Default.Value;
        config.Validate();
        var e = new DfmEvaluation(config);
        SurfaceManufacturabilityMetrics? metrics = null;
        if (Dimensions(e, diameter, allowance, surface, null) is { } size)
        {
            var face = new RadialFace(surface, options ?? new(), rear, size.D, size.Dp);
            metrics = SurfaceGeometry.Compute(face, e);
            if (metrics != null) LensGeometry.Chamfer(face, e);
        }
        else if (!new RadialFace(surface, options ?? new(), rear, 0, 0).Supported)
            e.Add("SurfaceType", Geometry, Unsupported, face: surface.Number, source: surface.Geometry.Kind);
        return new(metrics, [.. e.Checks], e.Summarize());
    }

    public static LensManufacturabilityResult AnalyzeLens(LensManufacturabilityInput lens, DfmConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(lens);
        ComputationCancellation.ThrowIfCancellationRequested();
        config ??= Default.Value;
        config.Validate();
        var e = new DfmEvaluation(config);
        var properties = ProcessChecks.Resolve(lens, config);
        var surfaces = new List<SurfaceManufacturabilityMetrics>(2);
        var first = lens.Front;
        var last = lens.Back;
        LensManufacturabilityResult Result(LensGeometryMetrics? g = null) =>
            new(lens.ObjectId ?? $"S{first.Number}-S{last.Number}", lens.LensNumber, first.Number, last.Number,
                first.Material, config.Id, config.Version, config.Mode, g, [.. surfaces], [.. e.Checks], e.Summarize(), properties);
        if (!double.IsFinite(first.Thickness) || first.Thickness <= 0)
            e.Add("CenterThickness", Geometry, Invalid, first.Thickness, "mm");
        if (lens.Requirements.Values.Any(v => !double.IsFinite(v) || v < 0))
            e.Add("RequirementInput", Tolerance, Unknown);

        if (Dimensions(e, lens.Diameter, lens.Allowance, first, last) is not { } size)
        {
            foreach (var s in new[] { first, last })
                if (!new RadialFace(s, new(), false, 0, 0).Supported)
                    e.Add("SurfaceType", Geometry, Unsupported, face: s.Number, source: s.Geometry.Kind);
            return Result();
        }
        var a = new RadialFace(first, lens.First, false, size.D, size.Dp);
        var b = new RadialFace(last, lens.Second, true, size.D, size.Dp);
        foreach (var face in new[] { a, b })
            if (SurfaceGeometry.Compute(face, e) is { } m) surfaces.Add(m);
        if (surfaces.Count < 2 || !(first.Thickness > 0 && double.IsFinite(first.Thickness))) return Result();
        var g = LensGeometry.Compute(a, b, e);
        if (g == null) return Result();
        LensGeometry.Centering(a, b, e);
        var firstCut = LensGeometry.Chamfer(a, e);
        var secondCut = LensGeometry.Chamfer(b, e);
        e.Metric("MinimumEdgeAngle", Edge, surfaces.Min(s => s.EdgeAngleRad), "rad");
        e.Metric("MinimumMaterialAngle", Edge, surfaces.Min(s => Math.PI - s.EdgeAngleRad), "rad");
        if (g.EdgeThickness - firstCut - secondCut is double land)
        {
            if (land <= 0) e.Add("BevelOverlap", Edge, Invalid, land, "mm");
            else e.Metric("RemainingLand", Edge, land, "mm");
        }
        if (!e.Fast)
        {
            ProcessChecks.MaterialChecks(lens, g, properties, e);
            if (lens.Requirements.Values.All(v => double.IsFinite(v) && v >= 0))
                ToleranceChecks.Evaluate(lens, a, b, g, properties, e);
        }
        return Result(g);
    }

    private static (double D, double Dp)? Dimensions(DfmEvaluation e, double? diameter, double? allowance,
        OpticalSurface first, OpticalSurface? last)
    {
        var source = "ExplicitDiameter";
        if (!diameter.HasValue)
        {
            double? Mechanical(OpticalSurface s) => s.MechanicalSemiDiameterOverride ??
                (s.ChipZone > 0 ? s.SemiDiameter + s.ChipZone : null);
            var a = Mechanical(first);
            var b = last == null ? a : Mechanical(last);
            if (a == null && b == null)
            {
                e.Add("MechanicalDiameter", Geometry, Unknown);
                return null;
            }
            diameter = 2 * Math.Max(a ?? 0, b ?? 0);
            e.EstimatedDiameter = first.MechanicalSemiDiameterOverride == null ||
                last != null && last.MechanicalSemiDiameterOverride == null;
            source = e.EstimatedDiameter ? "PartialMechanicalOrChipZone" : "MechanicalSemiDiameter";
        }
        var d = diameter.Value;
        var stock = allowance ?? e.Config.Allowance;
        if (!double.IsFinite(d) || d <= 0)
        {
            e.Add("MechanicalDiameter", Geometry, Invalid, d, "mm");
            return null;
        }
        e.Add("MechanicalDiameter", Geometry, Pass, d, "mm", estimated: e.EstimatedDiameter, source: source);
        if (!double.IsFinite(d + stock) || stock < 0)
        {
            e.Add("DiameterAllowance", Allowance, Invalid, stock, "mm");
            return null;
        }
        e.AssumedAllowance = allowance == null;
        e.Add("DiameterAllowance", Allowance, Pass, stock, "mm", estimated: e.AssumedAllowance,
            source: e.AssumedAllowance ? e.Config.Source : "ExplicitAllowance");
        return (d, d + stock);
    }
}

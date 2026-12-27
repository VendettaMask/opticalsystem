using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Services;
using Kind = OpticalSystemDesign.Core.Multiconfig.MultiConfigurationOperandKind;

namespace OpticalSystemDesign.Core.Optimization;

public sealed record DesignSearch(int? GlassSurface = null, int Candidates = 10, int Iterations = 12,
    double RefocusLimitMm = .5, double MaxDepartureMicrons = 80, double MaxFocalChangePercent = 2,
    bool StandardGlassOnly = true, double? MaximumRelativeCost = null, double? MinimumTransmissionPercent = null,
    bool RequireThermalData = false, bool AdjustCurvatures = true, string? SupplierList = null);

public sealed record GlassEvidence(string Name, double IndexD, double Abbe, double? TransmissionPercent,
    int? Status, int? MeltFrequency, double? Cost, double? Alpha, double? DnDt,
    int? Stock, double? Quote, double? QuotePenalty);

public sealed record DesignCandidate(int Surface, string Original, GlassEvidence? Glass, double? BeforeOptimization,
    double Rms, double GainPercent, double FocusShift, double FocalChangePercent, double? Departure,
    double? Slope, double? Sensitivity, double? A4, double? A6, double? FrontRadius, double? BackRadius,
    double Score, MultiConfiguration Prescription);

public sealed record DesignComparison(double OriginalRms, double ReferenceRms, int Configurations,
    int Eligible, int TrialCount, GlassEvidence? OriginalGlass, IReadOnlyList<DesignCandidate> Candidates,
    IReadOnlyList<string> Exclusions);

/// <summary>Independent, bounded trials on the nominal prescription and its linked configurations.
/// All reported spot radii use a common polychromatic centroid per field, in micrometres.</summary>
public static partial class DesignAdvisor
{
    public static int[] GlassSurfaces(Optic optic) => optic.SurfaceGroup.Items.Skip(1).SkipLast(1)
        .Where(s => s.MaterialAfter is CatalogGlassMaterial && Physical(s) && s.Thickness > 0)
        .Select(s => s.Number).ToArray();

    private static bool Physical(OpticalSurface s) => !s.IsReflective && s.Placement?.Break is null
        && s.InteractionModel is RefractiveReflectiveInteractionModel;

    private static bool Aspherizable(Optic optic, int n)
    {
        var s = optic.SurfaceGroup.Items[n];
        // The preceding interval defines the incident medium, including legacy prescriptions
        // which only store the material following each surface.
        var incident = optic.SurfaceGroup.Items[n - 1].MaterialAfter;
        return Physical(s) && s.Conic == 0 && s.Geometry is StandardGeometry or PlaneGeometry
            && s.SemiDiameter > 0 && !optic.Pickups.RadiusPickups.Any(p => p.TargetSurface == n)
            && ((incident is AirMaterial && s.MaterialAfter is CatalogGlassMaterial)
                || (s.MaterialAfter is AirMaterial && incident is CatalogGlassMaterial));
    }

    private sealed record Trial(int Surface, GlassEvidence? Evidence = null, CatalogGlassMaterial? Glass = null);
    private sealed record Metric(double Rms, double[] Focal, int[] Valid, double MaxFocalChange);

    public static DesignComparison Compare(MultiConfiguration input, DesignSearch options,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken token = default)
    {
        using var scope = ComputationCancellation.Push(token);
        token.ThrowIfCancellationRequested();
        if (options.Iterations is < 1 or > 30 || options.Candidates is < 1 or > 50
            || !(options.RefocusLimitMm is >= 0 and <= 20) || !(options.MaxDepartureMicrons is > 0 and <= 2000)
            || !(options.MaxFocalChangePercent is > 0 and <= 25)
            || options.MaximumRelativeCost is double cost && (!double.IsFinite(cost) || cost < 0)
            || options.MinimumTransmissionPercent is double trans && !(trans is >= 0 and <= 100))
            throw new ArgumentException("请检查候选数、迭代次数和筛选范围。");
        if (input.Configurations.Any(o => o.ImageSpaceAfocal || o.SurfaceGroup.Items.Count < 4))
            throw new NotSupportedException("请选择有实际像面的顺序成像系统。");
        var nominal = input.Configurations[0];
        var notes = new List<string>();
        GlassEvidence? original = null;
        var trials = new List<Trial>();
        int eligible;
        if (options.GlassSurface is int n)
        {
            if (!GlassSurfaces(nominal).Contains(n) || !Shared(input, n, Kind.Material, "material")
                || input.Configurations.Any(o => !GlassSurfaces(o).Contains(n)))
                throw new NotSupportedException("请选取各结构共用的目录玻璃镜片。");
            (original, eligible, trials) = GlassTrials(input, options, n, token);
        }
        else
        {
            foreach (var s in nominal.SurfaceGroup.Items.Skip(1).SkipLast(1))
            {
                if (input.Configurations.All(o => Aspherizable(o, s.Number))
                    && Shared(input, s.Number, Kind.Curvature, "radius")) trials.Add(new(s.Number));
                else notes.Add($"S{s.Number} · 需要无圆锥项、无独立曲率拾取的标准空气玻璃界面。");
            }
            eligible = trials.Count;
        }
        progress?.Report((0, trials.Count));
        var baseline = Measure(input, null, token);
        int last = nominal.SurfaceGroup.Items.Count - 2;
        bool focus = options.RefocusLimitMm > 0 && Shared(input, last, Kind.Thickness, "thickness")
            && input.Configurations.All(o => !o.Pickups.ThicknessPickups.Any(p => p.TargetSurface == last)
                && o.SurfaceGroup.Items[last].Thickness > 0 && o.SurfaceGroup.Items[last].MaterialAfter is AirMaterial);
        if (options.RefocusLimitMm > 0 && !focus) notes.Add("像距受约束，保持固定。");
        var reference = baseline;
        if ((focus || options.GlassSurface.HasValue && options.AdjustCurvatures) && trials.Count > 0)
        {
            var unchanged = Copy(input, null);
            Trial? referenceGlass = options.GlassSurface is int number
                ? new(number, original, (CatalogGlassMaterial)nominal.SurfaceGroup.Items[number].MaterialAfter) : null;
            reference = Optimize(unchanged, referenceGlass, options, baseline, focus, token).After;
            if (reference.Rms > baseline.Rms) reference = baseline;
        }

        var candidates = new List<DesignCandidate>();
        int completed = 0;
        foreach (var trial in trials)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var table = Copy(input, trial);
                var result = Optimize(table, trial, options, baseline, focus, token);
                var surface = table.Configurations[0].SurfaceGroup.Items[trial.Surface];
                SurfaceBestFitSphereResult? fit = null;
                if (trial.Glass is null)
                {
                    // The fit uses the incident medium to choose the direction of material removal.
                    // Supply it explicitly on a copy for legacy surfaces with no stored incident medium.
                    var workpiece = surface.Clone();
                    workpiece.MaterialBefore = table.Configurations[0].SurfaceGroup.Items[trial.Surface - 1].MaterialAfter.Clone();
                    fit = SurfaceBestFitSphere.MinimumVolume(workpiece);
                }
                if (fit is not null && fit.MaximumRemoval * 1000 > options.MaxDepartureMicrons)
                    throw new InvalidOperationException("超过最大非球面去除量。");
                double? sensitivity = null;
                var shape = surface.Geometry as EvenAsphereGeometry;
                if (trial.Glass is null)
                {
                    sensitivity = Sensitivity(table, trial.Surface, result.After, token);
                    if (result.After.Rms >= reference.Rms - 1e-9)
                        throw new InvalidOperationException("与同条件基准相比没有像质收益。");
                }
                double relative = result.After.Rms / Math.Max(reference.Rms, 1e-9);
                double loss = trial.Evidence is { } glass
                    ? .65 * relative + .35 * GlassPenalty(glass, original!)
                    : .75 * relative + .10 * fit!.MaximumRemoval * 1000 / options.MaxDepartureMicrons
                        + .05 * Fraction(fit.MaximumSlopeDifference, .01)
                        + .10 * Fraction(sensitivity!.Value, Math.Max(1, reference.Rms * .05));
                var src = nominal.SurfaceGroup.Items[trial.Surface];
                candidates.Add(new(trial.Surface, src.Label, trial.Evidence, result.Before, result.After.Rms,
                    100 * (1 - relative), table.Configurations[0].SurfaceGroup.Items[last].Thickness
                    - nominal.SurfaceGroup.Items[last].Thickness, result.After.MaxFocalChange,
                    fit?.MaximumRemoval * 1000, fit?.MaximumSlopeDifference * 1000, sensitivity,
                    trial.Glass is null ? shape!.Coefficients[1] : null, trial.Glass is null ? shape!.Coefficients[2] : null,
                    trial.Glass is null ? null : surface.Radius, trial.Glass is null ? null :
                        table.Configurations[0].SurfaceGroup.Items[trial.Surface + 1].Radius,
                    100 / (1 + loss), table));
            }
            catch (Exception ex) when (CandidateFailure(ex))
            {
                var name = trial.Evidence is { } evidence ? $" {evidence.Name}" : "";
                notes.Add($"S{trial.Surface}{name} · {ex.Message}");
            }
            progress?.Report((++completed, trials.Count));
        }
        token.ThrowIfCancellationRequested();
        return new(baseline.Rms, reference.Rms, input.Configurations.Count, eligible, trials.Count, original,
            candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Surface).ThenBy(c => c.Glass?.Name, StringComparer.Ordinal).ToArray(), notes);
    }

    private static double Fraction(double value, double scale) => value / (value + scale);
    private static bool CandidateFailure(Exception e) => e is InvalidOperationException or NotSupportedException
        or ArgumentException or ArithmeticException or InvalidDataException;

    private static bool Shared(MultiConfiguration table, int n, Kind kind, string property)
    {
        var row = new MultiConfigurationOperand(kind, n);
        return table.Configurations.All(o => !o.SurfaceGroup.Items[n].BlockedVariableProperties.Contains(property))
            && !table.OperandVariables.Any(v => v.Operand == row && v.ConfigurationIndex != 0)
            && !table.OperandPickups.Any(p => p.Operand == row && !p.Thermal)
            && table.BrokenLinks.Where(l => l.SurfaceNumber == n && l.Property == property)
                .All(l => table.OperandPickups.Any(p => p.ConfigurationIndex == l.ConfigurationIndex && p.Thermal && p.Operand == row));
    }

    private static MultiConfiguration Copy(MultiConfiguration input, Trial? trial)
    {
        var table = new MultiConfiguration(input.Configurations, input.BrokenLinks, input.OperandRows,
            input.OperandVariables, input.OperandPickups);
        if (trial is null) return table;
        int n = trial.Surface;
        if (trial.Glass is { } glass)
        {
            var optic = table.Configurations[0];
            optic.SurfaceGroup.Items[n].MaterialAfter = glass;
            optic.SurfaceGroup.SynchronizeFollowingMedia(n);
            table.PropagateBaseProperty(n, "material");
        }
        else
        {
            foreach (var optic in table.Configurations)
            {
                var surface = optic.SurfaceGroup.Items[n];
                surface.Geometry = new EvenAsphereGeometry(surface.Radius, 0, new double[8]);
            }
            // New dimensional coefficients must also track each derived temperature.
            var thermal = table.OperandPickups.Where(p => p.Thermal && p.Operand == new MultiConfigurationOperand(Kind.Curvature, n)).ToArray();
            if (thermal.Length > 0)
            {
                var extra = Enumerable.Range(0, 8).Select(i => new MultiConfigurationOperand(Kind.ShapeCoefficient, n, $"c{i}")).ToArray();
                var links = thermal.SelectMany(p => extra.Select(r => new MultiConfigurationPickup(
                    p.ConfigurationIndex, r, p.SourceConfigurationIndex, r, Thermal: true)));
                table = new MultiConfiguration(table.Configurations, table.BrokenLinks, table.OperandRows.Concat(extra).ToArray(),
                    table.OperandVariables, table.OperandPickups.Concat(links).ToArray());
            }
        }
        Resolve(table);
        return table;
    }
}

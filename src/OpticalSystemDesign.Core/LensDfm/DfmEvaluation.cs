using System.Globalization;
using System.Text.Json;

namespace OpticalSystemDesign.Core.LensDfm;

internal sealed class DfmEvaluation(DfmConfig config)
{
    internal DfmConfig Config { get; } = config;
    internal List<DfmCheck> Checks { get; } = [];
    internal bool Fast => Config.Mode == DfmMode.Fast;
    internal bool AssumedAllowance { get; set; }
    internal bool EstimatedDiameter { get; set; }

    internal void Add(string id, DfmCategory category, DfmStatus status, double? value = null, string unit = "",
        int? face = null, double? radius = null, bool estimated = false, string? source = null,
        bool hard = false, string? advice = null)
    {
        Checks.Add(new(id, category, status, Finite(value), unit, face, Radius: Finite(radius),
            Estimated: estimated, Source: source, HardLimit: hard, Suggestion: advice));
    }

    internal static double? Finite(double? v) => v.HasValue && double.IsFinite(v.Value) ? v : null;

    internal void Metric(string id, DfmCategory category, double? value, string unit, int? face = null,
        double? radius = null, bool estimated = false, string? source = null)
    {
        if (!Config.Rules.TryGetValue(id, out var rule))
        {
            Add(id, category, Finite(value) == null ? DfmStatus.Unknown : DfmStatus.Pass,
                value, unit, face, radius, estimated, source);
            return;
        }
        if (!rule.Enabled) return;
        if (Finite(value) is not double x)
        {
            Add(id, category, DfmStatus.Unknown, face: face);
            return;
        }
        var rating = rule.Rate(x);
        var status = rating switch
        {
            Rating.Critical => DfmStatus.Critical,
            Rating.HighRisk => DfmStatus.HighRisk,
            Rating.Warning or Rating.Attention => DfmStatus.Warning,
            _ => DfmStatus.Pass
        };
        var violation = Math.Min(rule.Violation(x), 1e100);
        if (violation > 0 && status == DfmStatus.Pass) status = DfmStatus.Warning;
        var margin = Math.Min(x - (rule.Lower ?? double.NegativeInfinity), (rule.Upper ?? double.PositiveInfinity) - x);
        Checks.Add(new(id, category, status, x, unit, face, rule.Lower, rule.Upper, Finite(margin), radius,
            estimated, source ?? Config.Source, rating.ToString(), violation, Math.Min(1e250, rule.Weight * violation * violation)));
    }

    internal void Capability(string id, DfmCategory category, double? x, string unit, int? face = null,
        double? lower = null, double? upper = null, bool preliminary = false)
    {
        var known = Finite(x) != null && (lower != null || upper != null);
        var fail = known && (x < lower || x > upper);
        var margin = Math.Min((x ?? 0) - (lower ?? double.NegativeInfinity), (upper ?? double.PositiveInfinity) - (x ?? 0));
        Checks.Add(new(id, category, !known ? DfmStatus.Unknown : fail ? DfmStatus.Critical : DfmStatus.Pass,
            Finite(x), unit, face, lower, upper, known ? Finite(margin) : null, Estimated: preliminary,
            Source: Config.Capability.Source ?? Config.Source, HardLimit: fail && !preliminary));
    }

    internal DfmAssessment Summarize()
    {
        static int Rank(DfmCheck c) => c.HardLimit ? 7 : c.Status switch
        {
            DfmStatus.Invalid => 6,
            DfmStatus.Critical => 5,
            DfmStatus.HighRisk => 4,
            DfmStatus.Warning => 3,
            DfmStatus.Unsupported => 2,
            DfmStatus.Unknown => 1,
            DfmStatus.NotApplicable => -1,
            _ => 0
        };
        var worst = Checks.MaxBy(Rank);
        var hard = Checks.Any(x => x.HardLimit || x.Status == DfmStatus.Invalid);
        var missing = Checks.Count(x => x.Status == DfmStatus.Unknown);
        var unsupported = Checks.Count(x => x.Status == DfmStatus.Unsupported);
        var preliminary = Fast || missing + unsupported != 0 || EstimatedDiameter || AssumedAllowance
            || Checks.Any(x => x.Estimated) || string.IsNullOrWhiteSpace(Config.Capability.Source);
        var completeShape = Checks.Any(c => c.RuleId == "FinishedGeometry" && c.Status == DfmStatus.Pass);
        var grade = hard ? "D" : worst?.Status switch
        {
            DfmStatus.Critical or DfmStatus.HighRisk => "C",
            DfmStatus.Warning => "B",
            _ => completeShape || !preliminary ? "A" : null
        };
        var penalty = Checks.GroupBy(x => (x.SurfaceNumber, Config.Rules.GetValueOrDefault(x.RuleId)?.Group ?? x.RuleId))
            .Sum(group => group.Max(x => x.Penalty));
        return new(grade, preliminary, hard, missing, unsupported, worst?.RuleId,
            Math.Min(double.MaxValue, penalty + (hard ? Config.HardPenalty : 0)),
            Checks.GroupBy(c => c.Category).ToDictionary(g => g.Key, g => g.MaxBy(Rank)!.Status))
        {
            Evaluated = Checks.Count(c => c.Status is not (DfmStatus.Unknown or DfmStatus.Unsupported or DfmStatus.NotApplicable))
        };
    }
}

public static class DfmExport
{
    public static string ToJson(IEnumerable<LensManufacturabilityResult> results) => JsonSerializer.Serialize(results, DfmConfig.Json);
    public static string ToJson(LensManufacturabilityResult result) => JsonSerializer.Serialize(result, DfmConfig.Json);

    public static string ToCsv(IEnumerable<LensManufacturabilityResult> results)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        writer.WriteLine("Object,Lens,Front,Back,Material,Profile,Version,Mode,Grade,Preliminary,Surface,Rule,Category,Status,Value,Unit,Lower,Upper,Margin,Radius,Estimated,Source,Band,Violation,Penalty,HardLimit,Message,Advice");
        foreach (var r in results)
            foreach (var c in r.Checks)
                writer.WriteLine(string.Join(",", new object?[] { r.ObjectId, r.LensNumber, r.FrontNumber, r.BackNumber,
                    r.Material, r.Profile, r.Version, r.Mode, r.Assessment.Grade, r.Assessment.Preliminary, c.SurfaceNumber,
                    c.RuleId, c.Category, c.Status, c.Value, c.Unit, c.Lower, c.Upper, c.Margin, c.Radius, c.Estimated,
                    c.Source, c.Band, c.NormalizedViolation, c.Penalty, c.HardLimit, c.MessageKey, c.AdviceKey }.Select(Cell)));
        return writer.ToString();

        static string Cell(object? value)
        {
            var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            if (value is string && text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
    }
}

using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;

namespace OpticalSystemDesign.Application.Services;

public sealed record ToleranceCostRule(int Row, double CostWeight, double MinimumFraction);

public sealed record ToleranceAllocationRow(int Row, string Name, double RssContribution, double Fraction,
    double AddedCost, double Minimum, double Maximum);

public sealed record ToleranceAllocationResult(double OriginalRss, double LinearRss, double VerifiedRss,
    IReadOnlyList<ToleranceAllocationRow> Rows, IReadOnlyList<ToleranceOperandDto> Operands, long SourceRevision);

/// <summary>Relative-cost allocation with a hard floor on every range and independent optical re-evaluation.</summary>
public static class ToleranceAllocation
{
    private sealed record Entry(ToleranceOperandDto Operand, string Name, double Contribution, ToleranceCostRule Rule);
    private sealed record Group(Entry[] Items, double Power, double Price, double Floor);

    private static double Number(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && double.IsFinite(result)
            ? result : throw new InvalidOperationException("灵敏度含有无效端点，不能分配公差。");

    public static async Task<ToleranceAllocationResult> VerifyAsync(ITolerancingService service,
        TolerancingRequestDto request, double budget, double defaultFloor,
        IReadOnlyList<ToleranceCostRule> rules, CancellationToken token = default)
    {
        if (!double.IsFinite(budget) || budget <= 0 || !ValidFraction(defaultFloor))
            throw new ArgumentException("RSS 预算须为正数，最小保留比例应大于 0 且不超过 100%。");
        if (request.Operands is not { Count: > 0 } source ||
            request.ConfigurationSettings is { Scope: not ToleranceConfigurationScope.Current })
            throw new ArgumentException("请使用当前配置和明确的公差表进行成本分配。");
        if (rules.Any(r => r is null || !ValidFraction(r.MinimumFraction)
            || !double.IsFinite(r.CostWeight) || r.CostWeight <= 0 || r.CostWeight > 1e12)
            || rules.Select(r => r.Row).Distinct().Count() != rules.Count)
            throw new ArgumentException("成本权重须为正数，行号不可重复，请检查保留比例。");
        var byRow = rules.ToDictionary(r => r.Row);
        var original = source.ToArray();
        var active = TolerancingService.ResolveControlRows(original).Where(o => o.Enabled && !o.Kind.IsCompensator()).ToArray();
        if (active.Length == 0 || byRow.Keys.Except(active.Select(r => r.Index)).Any())
            throw new ArgumentException("成本规则只能引用已启用的制造公差行。");
        var exact = request with
        {
            Mode = ToleranceAnalysisMode.Sensitivity, Trials = 0, Operands = original,
            Cache = ToleranceCacheMode.RecomputeChanged, PolynomialTerms = 0, InverseValue = 0,
            Evaluation = request.Evaluation is { } settings ? settings with { CheckSampling = 0 } : null
        };
        var reference = await service.RunAsync(exact, token).ConfigureAwait(false);
        var nominal = Number(reference.SensitivityStatistics?.Nominal);
        var baseline = Number(reference.SensitivityStatistics?.RssEstimatedChange);
        var results = reference.SensitivityRows.OrderBy(item => item.EvaluationOrder).ToArray();
        var entries = active.Select((row, index) =>
        {
            var name = WorkbenchRuntime.ToleranceOperandName(row);
            if (index >= results.Length || results[index].EvaluationOrder != index + 1 || results[index].Perturbation != name)
                throw new ArgumentException($"无法唯一匹配第 {row.Index} 行的灵敏度结果。");
            var minus = Number(results[index].NegativeMerit) - nominal;
            var plus = Number(results[index].PositiveMerit) - nominal;
            return new Entry(row, name, double.Hypot(minus, plus) / Math.Sqrt(2),
                byRow.GetValueOrDefault(row.Index, new(row.Index, 1, defaultFloor)));
        }).ToArray();
        // Keep B and C of one surface at the same scale so the physical P-V order cannot reverse.
        var groups = entries.GroupBy(e => e.Operand.Kind is ToleranceOperandKind.IsoIrregularityPv
            or ToleranceOperandKind.IsoRotationalIrregularityPv ? -e.Operand.SurfaceNumber : e.Operand.Index)
            .Select(g => new Group(g.ToArray(), g.Sum(e => e.Contribution * e.Contribution),
                g.Sum(e => e.Rule.CostWeight), g.Max(e => e.Rule.MinimumFraction))).ToArray();
        // Minimize sum price*(1/scale - 1) with sum power*scale^2 <= budget^2.
        // The KKT stationary scale is proportional to the cube root of price/power.
        var slopes = groups.Select(g => g.Power > 0 ? Math.Cbrt(g.Price / g.Power) : 0).ToArray();
        double Scale(int index, double t) => slopes[index] == 0 ? 1 : Math.Clamp(t * slopes[index], groups[index].Floor, 1);
        double Estimate(double t) => Math.Sqrt(groups.Select((g, i) => g.Power * Math.Pow(Scale(i, t), 2)).Sum());
        var high = slopes.Where(v => v > 0).Select(v => 1 / v).DefaultIfEmpty(1).Max();
        var low = 0d;
        if (Estimate(high) <= budget) low = high;
        else for (var i = 0; i < 64; i++)
        {
            var mid = low + (high - low) / 2;
            if (Estimate(mid) > budget) high = mid;
            else low = mid;
        }

        async Task<ToleranceAllocationResult> Trace(double t)
        {
            token.ThrowIfCancellationRequested();
            var rows = groups.SelectMany((g, index) => g.Items.Select(e =>
            {
                var scale = Scale(index, t);
                return new ToleranceAllocationRow(e.Operand.Index, e.Name, e.Contribution, scale,
                    e.Rule.CostWeight * (1 / scale - 1), e.Operand.Minimum * scale, e.Operand.Maximum * scale);
            })).OrderBy(r => r.Row).ToArray();
            var ranges = rows.ToDictionary(r => r.Row);
            var adjusted = original.Select(row => ranges.TryGetValue(row.Index, out var next)
                ? row with { Minimum = next.Minimum, Maximum = next.Maximum } : row).ToArray();
            var check = await service.RunAsync(exact with { Operands = adjusted }, token).ConfigureAwait(false);
            if (check.SourceRevision != reference.SourceRevision) throw new InvalidOperationException("处方已改变，请重新分配。");
            var verified = Number(check.SensitivityStatistics?.RssEstimatedChange);
            return new(baseline, Estimate(t), verified, rows, adjusted, reference.SourceRevision);
        }

        // For nonlinear rows fall back to a verified feasible point. Never apply an extrapolation.
        var candidate = await Trace(low).ConfigureAwait(false);
        if (candidate.VerifiedRss <= budget) return candidate;
        var best = low == 0 ? candidate : await Trace(0).ConfigureAwait(false);
        if (best.VerifiedRss > budget)
            throw new InvalidOperationException($"最低允许范围复算的 RSS 为 {best.VerifiedRss:G8}，超过预算。原表保持不变。");
        high = low;
        low = 0;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var mid = (low + high) / 2;
            var check = await Trace(mid).ConfigureAwait(false);
            if (check.VerifiedRss > budget) high = mid;
            else { low = mid; best = check; }
        }
        return best;
    }

    private static bool ValidFraction(double value) => value is > 0 and <= 1 && double.IsFinite(1 / value);
}

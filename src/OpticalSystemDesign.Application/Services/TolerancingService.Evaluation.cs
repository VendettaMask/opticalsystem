using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class TolerancingService
{
    private static Optic ValidateEvaluationSettings(Optic original, TolerancingRequestDto request)
    {
        var settings = request.Evaluation ?? new();
        if (!Enum.IsDefined(settings.Fields) || settings.Sampling is < 1 or > 20)
            throw new ArgumentException("公差视场模式无效或 RMS 采样超出 1–20 环。");
        if (settings.SeparateFields && !request.Criterion.IsRms())
            throw new ArgumentException("仅 RMS 评价使用此逐视场设置。MTF 请使用 MTF 的逐视场设置。");
        if (settings.CheckSampling != 0 && (settings.CheckSampling <= settings.Sampling || settings.CheckSampling > 20
            || !request.Criterion.IsRms() || request.Mode == ToleranceAnalysisMode.SkipSensitivity))
            throw new ArgumentException("采样复核需要 RMS 灵敏度分析，复核环数应大于主采样且不超过 20。");
        if (original.ImageSpaceAfocal && (request.Criterion == ToleranceCriterion.Boresight ||
            request.StageObjectives?.Any(row => row.Criterion == ToleranceCriterion.Boresight) == true))
            throw new ArgumentException("视轴误差需要有焦像空间。");
        if (settings.Fields == ToleranceFieldMode.UserDefined) return original;
        if (UsesSystemMerit(request) || original.Fields.Any(field => field.VignetteFactorX != 0 || field.VignetteFactorY != 0
            || field.VignetteDecenterX != 0 || field.VignetteDecenterY != 0 || field.VignetteAngleDegrees != 0))
            throw new ArgumentException("存在渐晕系数或自定义评价函数时请使用原始视场，避免改变视场索引和瞳映射。");
        var copy = original.Clone();
        PrepareEvaluationFields(copy, request);
        return copy;
    }

    internal static void PrepareEvaluationFields(Optic snapshot, TolerancingRequestDto request)
    {
        var mode = request.Evaluation?.Fields ?? ToleranceFieldMode.UserDefined;
        if (mode == ToleranceFieldMode.UserDefined) return;
        var radius = snapshot.Fields.Select(f => double.Hypot(f.X, f.Y)).DefaultIfEmpty().Max();
        snapshot.Fields.Clear();
        foreach (var field in ToleranceCriteria.EvaluationFields(mode, radius))
            snapshot.Fields.Add(new FieldPoint { Label = field.Label, X = field.X, Y = field.Y, Weight = field.Weight });
    }

    private static TolerancingResultDto EvaluateWithSamplingCheck(TolerancingRequestDto request,
        Func<TolerancingRequestDto, TolerancingResultDto> run)
    {
        var result = run(request);
        if (request.Evaluation is not { CheckSampling: > 0 } settings || result.SensitivityRows.Count == 0)
            return result;

        // Re-evaluate the SAME endpoints after inverse adjustment. Never draw a second trial set.
        var comparison = run(request with
        {
            Evaluation = settings with { Sampling = settings.CheckSampling, CheckSampling = 0 },
            Trials = 0, PolynomialTerms = 0, Mode = ToleranceAnalysisMode.Sensitivity, InverseValue = 0,
            Operands = result.AdjustedOperands ?? request.Operands,
            ConfigurationSettings = request.ConfigurationSettings is { } configs
                ? configs with { MceRows = result.AdjustedMceRows ?? configs.MceRows } : null
        });
        static double Value(string? text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value : double.PositiveInfinity;
        var nominal = Value(result.SensitivityStatistics?.Nominal);
        var other = Value(comparison.SensitivityStatistics?.Nominal);
        var indexed = comparison.SensitivityRows.Select((row, i) => (Row: row, Rank: i + 1))
            .ToLookup(item => item.Row.Perturbation);
        var seen = new Dictionary<string, int>();
        var rows = new List<ToleranceSamplingEndpointDto>();
        var worst = -1.0;
        var operand = "";
        var side = "";
        void Check(string name, string end, double delta, double second)
        {
            var error = double.IsFinite(delta) && double.IsFinite(second)
                ? Math.Abs(delta - second) : double.PositiveInfinity;
            if (error <= worst) return;
            worst = error;
            operand = name;
            side = end;
        }
        foreach (var row in result.SensitivityRows)
        {
            var key = row.Perturbation;
            var occurrence = seen.GetValueOrDefault(key);
            seen[key] = occurrence + 1;
            var match = indexed[key].ElementAtOrDefault(occurrence);
            var values = new ToleranceSamplingEndpointDto(key,
                Value(row.NegativeMerit) - nominal, Value(row.PositiveMerit) - nominal,
                Value(match.Row?.NegativeMerit) - other, Value(match.Row?.PositiveMerit) - other,
                rows.Count + 1, match.Rank);
            rows.Add(values);
            Check(key, "−", values.Minus, values.ComparisonMinus);
            Check(key, "+", values.Plus, values.ComparisonPlus);
        }
        return result with { SamplingCheck = new(settings.Sampling, settings.CheckSampling, nominal, other,
            worst, operand, side, rows.Count(row => row.Rank != row.ComparisonRank), rows) };
    }
}

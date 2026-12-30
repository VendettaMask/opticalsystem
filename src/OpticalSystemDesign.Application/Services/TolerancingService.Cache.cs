using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class TolerancingService
{
    // Owned by this document service. A run publishes its rows together, never during cancellation.
    private readonly SensitivityCache _sensitivityCache = new();

    private sealed class SensitivityCache
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, Dictionary<string, Entry>> _studies = new(StringComparer.Ordinal);
        private static readonly JsonSerializerOptions Json = new()
        {
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };
        internal sealed record Entry(double Lower, double Upper, int Terms, SensitivityResult Result);

        public Session? Begin(long revision, TolerancingRequestDto request)
        {
            if (request.Mode != ToleranceAnalysisMode.Sensitivity || request.Operands is not { Count: > 0 }
                || request.StageObjectives is { Count: > 0 }) return null;
            var enabled = request.Operands.Where(r => r.Enabled).ToArray();
            var rows = enabled.Where(r => !r.Kind.IsCompensator()).ToArray();
            if (rows.Length is 0 or > 4096) return null;
            // Changes in a solve, control, compensation or evaluation setting affect all endpoints.
            // A new random seed, yield limit or number of trials never affects deterministic endpoints.
            var key = JsonSerializer.Serialize(new
            {
                revision, request.Criterion, request.CompensationIterations, request.CompensationAlgorithm,
                request.MtfSettings, request.Evaluation, request.MeritTable, request.AdditionalCompensators,
                isoPairs = rows.Where(r => r.Kind is ToleranceOperandKind.IsoIrregularityPv
                    or ToleranceOperandKind.IsoRotationalIrregularityPv).GroupBy(r => r.SurfaceNumber)
                    .Where(group => group.Count() > 1).Select(group => new { group.Key, group.First().Kind }),
                fixedRows = enabled.Where(r => r.Kind.IsCompensator() || r.FreezeSolve)
            }, Json);
            lock (_gate)
            {
                var previous = request.Cache == ToleranceCacheMode.RecomputeAll ? null : _studies.GetValueOrDefault(key);
                return new Session(this, key, request, rows, previous);
            }
        }

        private void Publish(string key, Dictionary<string, Entry> rows)
        {
            lock (_gate)
            {
                if (_studies.Count >= 4 && !_studies.ContainsKey(key)) _studies.Remove(_studies.Keys.First());
                _studies[key] = rows;
            }
        }

        internal sealed class Session(SensitivityCache owner, string key, TolerancingRequestDto settings,
            ToleranceOperandDto[] rows, Dictionary<string, Entry>? previous) : ISensitivityCache
        {
            private readonly Dictionary<string, Entry> _next = new(StringComparer.Ordinal);
            private readonly string[] _keys = rows.Select(row =>
                JsonSerializer.Serialize(row with { Minimum = 0, Maximum = 0 }, Json)).ToArray();
            private int _reused, _estimated, _computed;

            public SensitivityResult? Find(int position, IRangePerturbation row, ToleranceEvaluation baseline, bool higherIsBetter)
            {
                if (previous is null || position >= _keys.Length || !previous.TryGetValue(_keys[position], out var entry)
                    || entry.Result.Perturbation != row.Name) return null;
                if (row.Minimum == entry.Lower && row.Maximum == entry.Upper
                    && (settings.PolynomialTerms == entry.Terms || settings.PolynomialTerms == 0))
                {
                    _next[_keys[position]] = entry;
                    _reused++;
                    return Copy(entry.Result) with { Polynomial = settings.PolynomialTerms == 0 ? null : CopyFit(entry.Result.Polynomial) };
                }
                // Never extrapolate, invent field results or display old adjustment values at new limits.
                if (settings.Cache != ToleranceCacheMode.UsePolynomial || settings.Evaluation?.SeparateFields == true
                    || settings.Criterion == ToleranceCriterion.Mtf && settings.MtfSettings?.SeparateFields != false
                    || entry.Result.Polynomial is not { Coefficients.Count: > 0 } fit
                    || settings.PolynomialTerms != 0 && fit.Terms != settings.PolynomialTerms
                    || row.Minimum < fit.Minimum || row.Maximum > fit.Maximum) return null;
                double Evaluate(double delta)
                {
                    var y = 0d;
                    for (var i = fit.Coefficients.Count - 1; i >= 0; --i) y = y * delta + fit.Coefficients[i];
                    return y;
                }
                var lower = Evaluate(row.Minimum);
                var upper = Evaluate(row.Maximum);
                if (!double.IsFinite(lower) || !double.IsFinite(upper) || Math.Min(lower, upper) < 0
                    || higherIsBetter && Math.Max(lower, upper) > 1) return null;
                var worst = higherIsBetter ? Math.Min(lower, upper) : Math.Max(lower, upper);
                _next[_keys[position]] = entry;
                _estimated++;
                return new(row.Name, double.NaN, DeltaCriterion: worst - baseline.Criterion, NegativeCriterion: lower,
                    PositiveCriterion: upper, WorstCriterion: worst, Polynomial: CopyFit(fit));
            }

            public void Save(int position, IRangePerturbation row, SensitivityResult result)
            {
                _computed++;
                if (position >= _keys.Length || !double.IsFinite(result.NegativeCriterion)
                    || !double.IsFinite(result.PositiveCriterion)) return;
                _next[_keys[position]] = new(row.Minimum, row.Maximum, settings.PolynomialTerms, Copy(result));
            }

            public ToleranceCacheStatisticsDto Complete()
            {
                owner.Publish(key, _next);
                return new(_computed, _reused, _estimated);
            }

            private static SensitivityResult Copy(SensitivityResult result) => result with
            {
                NegativeEvaluation = Snapshot(result.NegativeEvaluation),
                PositiveEvaluation = Snapshot(result.PositiveEvaluation),
                Polynomial = CopyFit(result.Polynomial)
            };

            private static ToleranceEvaluation? Snapshot(ToleranceEvaluation? source) =>
                source is { } value ? value with
                {
                    Fields = value.Fields?.ToArray(), Compensators = value.Compensators?.ToArray(), Stages = null
                } : null;

            private static SensitivityPolynomial? CopyFit(SensitivityPolynomial? value) => value is null ? null :
                value with { Coefficients = value.Coefficients.ToArray(), Samples = value.Samples.ToArray() };
        }
    }
}

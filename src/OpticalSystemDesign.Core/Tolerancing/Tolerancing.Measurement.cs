using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Tolerancing;

public sealed partial class Tolerancing
{
    private Func<IReadOnlyList<ToleranceFieldValue>>? _fieldEvaluator;
    private readonly Dictionary<string, double> _compensatorNominals = new();
    private readonly Dictionary<int, Tolerancing> _stageObjectives = new();
    private Action<bool>? _updateSolves;
    public bool RadialImageCompensation { get; set; }
    internal (int Cycles, double Shift)? NominalFocus { get; set; }
    internal bool UseRadialFocus => RadialImageCompensation && _compensators.Count == 1
        && _stageObjectives.Count == 0 && !StrictMerit && CompensationOptimizer == "Damped Least Squares";

    // A controlled gap is free during compensation. Otherwise the marginal-ray
    // solve continues to determine it at each evaluation.
    public static string? ActivePrescriptionSolve(Optic optic, int number, bool radius) =>
        FileIO.ZemaxZmxReader.ToleranceSolveName(optic, number, radius);

    public void BindPrescriptionSolves(Optic optic, IEnumerable<int> compensatedGaps,
        IReadOnlySet<int>? frozenRadii = null, IReadOnlySet<int>? frozenGaps = null)
    {
        if (!optic.SurfaceGroup.Items.Any(s => s.ParaxialSolves is not null)) return;
        var controlled = compensatedGaps.ToHashSet();
        _updateSolves += compensate =>
        {
            try
            {
                FileIO.ZemaxZmxReader.ApplyToleranceSolves(optic,
                    compensate ? controlled : null, frozenRadii, frozenGaps);
            }
            catch (InvalidDataException error)
            {
                // A perturbed marginal ray may no longer reach the solved surface.
                // Use the same optical failure path as a missed ray in the criterion.
                throw new OptimizationEvaluationException("处方求解", error.Message);
            }
        };
    }

    public void IncludePrescriptionSolves(Tolerancing member) => _updateSolves += member._updateSolves;
    public bool HigherIsBetter { get; set; }
    public string CompensationOptimizer { get; set; } = "Damped Least Squares";
    private double InvalidCriterion => HigherIsBetter ? double.NegativeInfinity : double.PositiveInfinity;

    public void SetFieldEvaluator(Func<IReadOnlyList<ToleranceFieldValue>> evaluator) =>
        _fieldEvaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));

    public void SetStageObjective(int stage, Tolerancing objective)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stage);
        ArgumentNullException.ThrowIfNull(objective);
        _stageObjectives.Add(stage, objective);
    }

    public ToleranceEvaluation Evaluate() => Measure(_compensators.Count > 0);

    private ToleranceEvaluation Measure(bool compensating)
    {
        _updateSolves?.Invoke(compensating);
        var fields = _fieldEvaluator?.Invoke();
        var criterion = Criterion();
        return new ToleranceEvaluation(Merit(), criterion, fields, ReadCompensators());
    }

    private ToleranceCompensatorValue[] ReadCompensators() =>
        _compensators.Select(variable => new ToleranceCompensatorValue(
            variable.Name,
            _compensatorNominals.TryGetValue(variable.Name, out var nominal) ? nominal : variable.Value,
            variable.Value, variable.LowerBound, variable.UpperBound, _compensatorStages[variable])).ToArray();

    public bool MeetsTargets(ToleranceEvaluation evaluation, double target,
        IReadOnlyDictionary<int, double>? fieldTargets = null)
    {
        if (!double.IsFinite(evaluation.Criterion)) return false;
        if (fieldTargets is null)
            return HigherIsBetter ? evaluation.Criterion >= target : evaluation.Criterion <= target;
        return evaluation.Fields is { Count: > 0 } fields
            && fieldTargets.All(pair => fields.Any(field => field.FieldNumber == pair.Key
                && double.IsFinite(field.Value) && string.IsNullOrEmpty(field.Error)
                && (HigherIsBetter ? field.Value >= pair.Value : field.Value <= pair.Value)));
    }

    public ToleranceEvaluation EvaluateCompensated(int iterations, CancellationToken cancellationToken, Action<int>? afterStage = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var variable in _compensators)
            _compensatorNominals.TryAdd(variable.Name, variable.Value);
        if (iterations <= 0 || _compensators.Count == 0) return Measure(false);
        if (CompensationOptimizer is not ("Damped Least Squares" or "Coordinate Pattern Search"))
            throw new NotSupportedException("Unsupported tolerance compensation optimizer.");

        var stages = _compensators.GroupBy(variable => _compensatorStages[variable]).OrderBy(group => group.Key).ToArray();
        if (iterations > MonteCarlo.MaximumCompensationIterations / stages.Length)
            throw new ArgumentOutOfRangeException(nameof(iterations), "The total compensation iteration budget was exceeded.");
        if (stages.Length == 1 && stages[0].Key == 1 && afterStage is null && _stageObjectives.Count == 0 && !StrictMerit)
        {
            var problem = CreateCompensationProblem();
            var shift = NominalFocus is { } focus && focus.Cycles == iterations ? focus.Shift : 0;
            if (!UseRadialFocus || !RadialImageFocus.TryOptimize(problem, shift, iterations, cancellationToken))
                OptimizeCompensators(problem, iterations, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return Evaluate();
        }

        var history = new List<ToleranceStageValue>(stages.Length);
        var evaluation = default(ToleranceEvaluation);
        foreach (var stage in stages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var objective = _stageObjectives.GetValueOrDefault(stage.Key);
            var measure = objective ?? this;
            try
            {
                OptimizeCompensators(CreateCompensationProblem(stage, objective?.Operands), iterations, cancellationToken);
            }
            catch (OptimizationEvaluationException error) when (measure.StrictMerit)
            {
                var failed = ReadCompensators();
                afterStage?.Invoke(stage.Key);
                history.Add(new(stage.Key, measure.InvalidCriterion,
                    failed.Where(variable => variable.Stage == stage.Key).ToArray(), Error: error.Message));
                return new(double.PositiveInfinity, InvalidCriterion, null, failed, history);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (objective is null) evaluation = Evaluate();
            else _updateSolves?.Invoke(true);
            var criterion = objective?.Criterion() ?? evaluation.Criterion;
            var fields = objective?._fieldEvaluator?.Invoke();
            var adjustments = objective is null ? evaluation.Compensators! : ReadCompensators();
            afterStage?.Invoke(stage.Key);
            history.Add(new(stage.Key, criterion, adjustments.Where(variable => variable.Stage == stage.Key).ToArray(), fields));
            if ((objective is not null || measure.StrictMerit) && !double.IsFinite(criterion))
                return new(double.PositiveInfinity, InvalidCriterion, null, adjustments, history);
        }
        if (_stageObjectives.ContainsKey(stages[^1].Key)) evaluation = Evaluate();
        return evaluation with { Stages = history };
    }

    private void OptimizeCompensators(OptimizationProblem problem, int iterations, CancellationToken token)
    {
        // OpticStudio tolerancing, Optimize All (DLS): one orthogonal descent
        // cycle precedes the requested DLS cycles. Keep this out of normal lens optimization.
        if (CompensationOptimizer == "Damped Least Squares")
            OrthogonalCompensationPass(problem, token);
        token.ThrowIfCancellationRequested();
        OptimizerCatalog.Create(CompensationOptimizer).Optimize(problem, iterations);
    }

    internal static void OrthogonalCompensationPass(OptimizationProblem problem, CancellationToken token)
    {
        // Vary one coordinate at a time. On a planar image the centroid-relative
        // ray intercepts are affine in defocus, so squared RMS is quadratic.
        // For nonlinear stages only commit a measured improvement. Leave hard
        // constraints to the constrained solver.
        if (problem.Operands.Any(operand => operand.Weight < 0)) return;
        var point = problem.ScaledVariableVector();
        token.ThrowIfCancellationRequested();
        var merit = problem.EvaluateAtScaled(point).Merit;
        for (var i = 0; i < point.Length; i++)
        {
            var variable = problem.Variables[i];
            var origin = point[i];
            var value = Math.Clamp(variable.Value, variable.LowerBound, variable.UpperBound);
            var left = variable.Scaler.ToScaled(Math.Max(variable.LowerBound, value - variable.StepHint));
            var right = variable.Scaler.ToScaled(Math.Min(variable.UpperBound, value + variable.StepHint));
            var best = origin;
            var bestMerit = merit;

            double Probe(double position)
            {
                token.ThrowIfCancellationRequested();
                if (position == origin) return merit;
                point[i] = position;
                try
                {
                    var trial = problem.EvaluateAtScaled(point).Merit;
                    if (trial < bestMerit) (best, bestMerit) = (position, trial);
                    return trial;
                }
                catch (OptimizationEvaluationException) { return double.PositiveInfinity; }
                finally { point[i] = origin; }
            }

            var low = Probe(left);
            var high = Probe(right);
            if (left < origin && origin < right && double.IsFinite(low) && double.IsFinite(high))
            {
                var slopeLeft = (merit - low) / (origin - left);
                var slopeRight = (high - merit) / (right - origin);
                var quadratic = (slopeRight - slopeLeft) / (right - left);
                if (quadratic > 0 && double.IsFinite(quadratic))
                {
                    var minimum = origin + ((right - origin) - slopeRight / quadratic) / 2;
                    var lower = variable.Scaler.ToScaled(variable.LowerBound);
                    var upper = variable.Scaler.ToScaled(variable.UpperBound);
                    if (double.IsFinite(minimum))
                        Probe(Math.Clamp(minimum, Math.Min(lower, upper), Math.Max(lower, upper)));
                }
            }
            point[i] = best;
            merit = bestMerit;
        }
        token.ThrowIfCancellationRequested();
        problem.SetScaledVariableVector(point);
    }
}

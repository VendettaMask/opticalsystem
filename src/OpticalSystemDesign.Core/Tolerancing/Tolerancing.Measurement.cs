using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Tolerancing;

public sealed partial class Tolerancing
{
    private Func<IReadOnlyList<ToleranceFieldValue>>? _fieldEvaluator;
    private Func<(double Merit, double Criterion, IReadOnlyList<ToleranceFieldValue> Fields)>? _combined;
    internal void SetCombinedMeasurement(Func<(double, double, IReadOnlyList<ToleranceFieldValue>)> evaluator) =>
        _combined = evaluator;
    private readonly Dictionary<string, double> _compensatorNominals = new();
    private readonly Dictionary<int, Tolerancing> _stageObjectives = new();
    private Action<bool>? _updateSolves;
    private Action? _paraxialFocus;
    public bool RadialImageCompensation { get; set; }
    internal Optic? MtfOptic { get; set; }
    internal bool DiffractionFocus { get; set; }
    private const int TransferFocusRings = 4;
    internal (int Cycles, double Shift)? NominalFocus { get; set; }
    internal bool UseRadialFocus => RadialImageCompensation && _compensators.Count == 1
        && _stageObjectives.Count == 0 && !StrictMerit && CompensationOptimizer is "Damped Least Squares" or "Orthogonal Descent";

    // A controlled gap is free during compensation. Otherwise the marginal-ray
    // solve continues to determine it at each evaluation.
    public static string? ActivePrescriptionSolve(Optic optic, int number, bool radius) =>
        FileIO.ZemaxZmxReader.ToleranceSolveName(optic, number, radius);

    // MCE writes have precedence over a local solve on the same cell. Call on
    // the configuration copy only, including the destinations of MCE pickups.
    public static void OverrideLocalSolve(Optic optic, int number, bool radius)
    {
        var surface = optic.SurfaceGroup.Items.First(s => s.Number == number);
        if (surface.ParaxialSolves is not { } solves) return;
        surface.ParaxialSolves = radius ? solves with { FNumber = null, MarginalSlope = null }
            : solves with { MarginalHeight = null };
    }

    public void BindPrescriptionSolves(Optic optic, IEnumerable<int> compensatedGaps,
        IReadOnlySet<int>? frozenRadii = null, IReadOnlySet<int>? frozenGaps = null, IReadOnlySet<int>? compensatedRadii = null)
    {
        if (!optic.SurfaceGroup.Items.Any(s => s.ParaxialSolves is not null)) return;
        var controlled = compensatedGaps.ToHashSet();
        var controlledRadii = compensatedRadii is { Count: > 0 }
            ? compensatedRadii.Concat(frozenRadii ?? new HashSet<int>()).ToHashSet() : frozenRadii;
        _updateSolves += compensate =>
        {
            try
            {
                FileIO.ZemaxZmxReader.ApplyToleranceSolves(optic,
                    compensate ? controlled : null, compensate ? controlledRadii : frozenRadii, frozenGaps);
            }
            catch (InvalidDataException error)
            {
                // A perturbed marginal ray may no longer reach the solved surface.
                // Use the same optical failure path as a missed ray in the criterion.
                throw new OptimizationEvaluationException("处方求解", error.Message);
            }
        };
    }

    public void IncludePrescriptionSolves(Tolerancing member)
    {
        _updateSolves += member._updateSolves;
        _paraxialFocus += member._paraxialFocus;
    }

    public void BindParaxialFocus(Optic optic)
    {
        var last = optic.SurfaceGroup.Items[^2];
        var number = last.Number;
        var offset = last.Thickness - FileIO.ZemaxZmxReader.ParaxialImageGap(optic);
        var variable = new DelegateVariable($"Paraxial focus S{number}",
            () => optic.SurfaceGroup.Items[^2].Thickness, gap => optic.SurfaceGroup.SetAxialGap(number, gap),
            -1e12, 1e12, .001);
        AddCompensator(variable);
        _paraxialFocus = () =>
        {
            try
            {
                // Follow the change in primary paraxial back focus, preserving nominal defocus.
                variable.Value = FileIO.ZemaxZmxReader.ParaxialImageGap(optic) + offset;
            }
            catch (InvalidDataException failure)
            {
                throw new OptimizationEvaluationException("Paraxial focus", failure.Message);
            }
        };
    }
    public bool HigherIsBetter { get; set; }
    public string CompensationOptimizer { get; set; } = "Damped Least Squares";
    private double InvalidCriterion => HigherIsBetter ? double.NegativeInfinity : double.PositiveInfinity;

    public void SetFieldEvaluator(Func<IReadOnlyList<ToleranceFieldValue>> evaluator) =>
        _fieldEvaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));

    private readonly Dictionary<int, (int? Cycles, string? Optimizer)> _stageOptions = new();
    public const int AutomaticCycleLimit = 50;
    private readonly Dictionary<int, Func<bool, Random?, IReadOnlyList<ToleranceScriptOutput>>> _stageActions = new();
    public void SetStageActions(int stage, Func<bool, Random?, IReadOnlyList<ToleranceScriptOutput>> execute)
    {
        ArgumentNullException.ThrowIfNull(execute);
        if (!_stageObjectives.ContainsKey(stage)) throw new ArgumentException("Missing script stage.", nameof(stage));
        _stageActions.Add(stage, execute);
    }
    internal bool HasStageActions => _stageActions.Count > 0;

    public void SetStageObjective(int stage, Tolerancing objective, int? cycles = null, string? optimizer = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stage);
        ArgumentNullException.ThrowIfNull(objective);
        if (cycles is < 0 or > MonteCarlo.MaximumCompensationIterations)
            throw new ArgumentOutOfRangeException(nameof(cycles));
        if (optimizer is not (null or "Damped Least Squares" or "Coordinate Pattern Search" or "Orthogonal Descent"))
            throw new ArgumentOutOfRangeException(nameof(optimizer));
        _stageObjectives.Add(stage, objective);
        _stageOptions.Add(stage, (cycles, optimizer));
    }

    public ToleranceEvaluation Evaluate() => Measure(_compensators.Count > 0);

    private ToleranceEvaluation Measure(bool compensating)
    {
        _updateSolves?.Invoke(compensating);
        if (_combined is not null)
        {
            var result = _combined();
            return new ToleranceEvaluation(result.Merit, result.Criterion, result.Fields, ReadCompensators());
        }
        var fields = _fieldEvaluator?.Invoke();
        var merit = Merit();
        var criterion = _criterionEvaluator is null
            ? double.IsFinite(merit) ? Math.Sqrt(Math.Max(0, merit)) : InvalidCriterion
            : Criterion();
        return new ToleranceEvaluation(merit, criterion, fields, ReadCompensators());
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

    public ToleranceEvaluation EvaluateCompensated(int iterations, CancellationToken cancellationToken, Action<int>? afterStage = null,
        Random? scriptRandom = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var variable in _compensators)
            _compensatorNominals.TryAdd(variable.Name, variable.Value);
        if (iterations <= 0) return Measure(false);
        if (_compensators.Count == 0)
        {
            if (!_stageActions.TryGetValue(1, out var run)) return Measure(false);
            var output = run(true, scriptRandom);
            var measured = Measure(false);
            output = output.Concat(run(false, scriptRandom)).ToArray();
            afterStage?.Invoke(1);
            return measured with { Stages = [new(1, measured.Criterion, [], measured.Fields, ScriptOutput: output)] };
        }
        if (_paraxialFocus is not null)
        {
            _updateSolves?.Invoke(true);
            _paraxialFocus();
            return Evaluate();
        }
        if (CompensationOptimizer is not ("Damped Least Squares" or "Coordinate Pattern Search" or "Orthogonal Descent"))
            throw new NotSupportedException("Unsupported tolerance compensation optimizer.");

        var stages = _compensators.GroupBy(variable => _compensatorStages[variable]).OrderBy(group => group.Key).ToArray();
        if (stages.Sum(group => (long)(_stageOptions.GetValueOrDefault(group.Key).Cycles switch
            {
                null => iterations,
                0 => AutomaticCycleLimit,
                int cycles => cycles
            })) > MonteCarlo.MaximumCompensationIterations)
            throw new ArgumentOutOfRangeException(nameof(iterations), "The total compensation iteration budget was exceeded.");
        if (stages.Length == 1 && stages[0].Key == 1 && afterStage is null && _stageObjectives.Count == 0 && !StrictMerit)
        {
            var problem = CreateCompensationProblem();
            var shift = NominalFocus is { } focus && focus.Cycles == iterations ? focus.Shift : 0;
            var orthogonal = CompensationOptimizer == "Orthogonal Descent";
            var optimized = false;
            if (UseRadialFocus && MtfOptic is not null)
            {
                // The two transfer criteria use different chief-ray pre-focus
                // estimates. The actual search below always evaluates MTF.
                if (DiffractionFocus)
                {
                    var wave = new Tolerancing();
                    MeritFunctionCatalog.ConfigureToleranceWavefront(MtfOptic, wave, TransferFocusRings,
                        separateFields: false, removeTilt: false);
                    var phase = CreateCompensationProblem(_compensators, wave.Operands);
                    if (RadialImageFocus.TryWavefrontFocus(phase, cancellationToken)) shift = 0;
                }
                else
                {
                    var rms = MeritFunctionCatalog.CreateToleranceRms(MtfOptic, MeritImageQuality.RmsSpot,
                            TransferFocusRings, true, true, reference: MeritSpotReference.ChiefRay)
                        .Where(row => row.Enabled && row.Weight > 0).Select(row => MeritFunctionCatalog.CreateOperand(MtfOptic, row)).ToArray();
                    var spot = CreateCompensationProblem(_compensators, rms);
                    if (RadialImageFocus.TryOptimize(spot, shift, 1, cancellationToken, true)) shift = 0;
                }
                using var propagation = Raytrace.PlanarFocusTrace.Start(MtfOptic);
                optimized = RadialImageFocus.TryOptimizeTransfer(problem, shift, iterations, cancellationToken, orthogonal);
            }
            else if (UseRadialFocus)
                optimized = RadialImageFocus.TryOptimize(problem, shift, iterations, cancellationToken, orthogonal);
            if (!optimized) OptimizeCompensators(problem, iterations, cancellationToken);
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
            var execute = _stageActions.GetValueOrDefault(stage.Key);
            IReadOnlyList<ToleranceScriptOutput>? output = null;
            try
            {
                output = execute?.Invoke(true, scriptRandom);
                var settings = _stageOptions.GetValueOrDefault(stage.Key);
                OptimizeCompensators(CreateCompensationProblem(stage, objective?.Operands), settings.Cycles ?? iterations,
                    cancellationToken, settings.Optimizer);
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
            if (execute is not null) output = (output ?? []).Concat(execute(false, scriptRandom)).ToArray();
            afterStage?.Invoke(stage.Key);
            history.Add(new(stage.Key, criterion, adjustments.Where(variable => variable.Stage == stage.Key).ToArray(), fields,
                ScriptOutput: output));
            if ((objective is not null || measure.StrictMerit) && !double.IsFinite(criterion))
                return new(double.PositiveInfinity, InvalidCriterion, null, adjustments, history);
        }
        if (_stageObjectives.ContainsKey(stages[^1].Key)) evaluation = Evaluate();
        return evaluation with { Stages = history };
    }

    private void OptimizeCompensators(OptimizationProblem problem, int iterations, CancellationToken token, string? optimizer = null)
    {
        optimizer ??= CompensationOptimizer;
        var automatic = iterations == 0;
        if (automatic) iterations = AutomaticCycleLimit;
        // OpticStudio tolerancing, Optimize All (DLS): one orthogonal descent
        // cycle precedes the requested DLS cycles. Keep this out of normal lens optimization.
        if (optimizer == "Orthogonal Descent")
        {
            var prior = automatic ? problem.EvaluateAtScaled(problem.ScaledVariableVector()).Merit : 0;
            for (var i = 0; i < iterations; ++i)
            {
                OrthogonalCompensationPass(problem, token);
                if (!automatic) continue;
                var next = problem.EvaluateAtScaled(problem.ScaledVariableVector()).Merit;
                if (prior - next <= 1e-10 * Math.Max(1e-10, Math.Abs(prior))) break;
                prior = next;
            }
            return;
        }
        if (optimizer == "Damped Least Squares")
            OrthogonalCompensationPass(problem, token);
        token.ThrowIfCancellationRequested();
        OptimizerCatalog.Create(optimizer).Optimize(problem, iterations);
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

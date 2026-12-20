using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Services;
using SvdFactor = OpticalSystemDesign.Core.Analysis.JacobiSvd.Factorization;

namespace OpticalSystemDesign.Core.Optimization;

internal static class OptimizationProgress
{
    // Relative to the initial local search scale, not a length in lens units.
    internal const double RelativeStepTolerance = 1e-7;
    // Use the whole window so a string of small but sustained improvements
    // is not mistaken for a plateau. Merit is already a squared residual.
    internal static bool Stalled(List<double> history, int window)
    {
        if (history.Count <= window) return false;
        var low = history[^1];
        var high = low;
        for (var i = history.Count - 1 - window; i < history.Count - 1; i++)
        {
            low = Math.Min(low, history[i]);
            high = Math.Max(high, history[i]);
        }
        return high - low <= Tolerance(high);
    }

    internal static double Tolerance(double merit) => 1e-16 + 1e-9 * Math.Abs(merit);
}

public sealed class DampedLeastSquaresOptimizer : IOptimizer
{
    public string Name => "Damped Least Squares";

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100)
    {
        return DampedLeastSquaresSearch.Run(problem, Name, maxIterations);
    }
}

[Obsolete("Use DampedLeastSquaresOptimizer. This type is retained only for source compatibility.")]
public sealed class LeastSquaresOptimizer : IOptimizer
{
    private readonly DampedLeastSquaresOptimizer _inner = new();

    public string Name => _inner.Name;

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100) =>
        OptimizationResults.WithWarning(
            _inner.Optimize(problem, maxIterations),
            OptimizerCatalog.CompatibilityWarning("Least Squares", Name));
}

internal static partial class DampedLeastSquaresSearch
{
    public static OptimizerResult Run(OptimizationProblem problem, string name, int maxIterations)
    {
        ArgumentNullException.ThrowIfNull(problem);
        OptimizationLimits.RequireIterationCount(maxIterations);
        var evaluationStart = problem.FunctionEvaluationCount;
        var current = problem.ScaledVariableVector();
        var evaluation = problem.EvaluateAtScaled(current);
        var initial = ReportedMerit(evaluation);
        problem.MeritProgress?.Invoke(initial);
        var best = initial;
        var bestScaled = current.ToArray();
        var history = new List<double> { initial };
        var damping = new Damping();
        var scales = new double[current.Length];
        Jacobian? secant = null;
        var canReuse = !problem.HasValueJacobianEvaluator && !problem.BoundActiveSetEnabled
            && evaluation.ConstraintResiduals.Length == 0 && current.Length > 1;
        var slowSteps = 0;
        CurvatureModel? curvature = null;
        var updates = 0;
        var iterations = 0;
        var stagnantIterations = 0;
        var stopReason = "MaximumIterations";
        double? finalGradientNorm = null;
        var invalidTrials = 0;

        while (iterations < maxIterations)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var approximate = secant is not null;
            var jacobian = secant ?? EstimateJacobian(problem, current, evaluation);
            secant = null;
            if (!approximate)
            {
                updates = 0;
                UpdateScales(jacobian.Objective, scales);
            }
            if (problem.BoundActiveSetEnabled && evaluation.ConstraintResiduals.Length == 0)
            {
                var actual = problem.VariableVectorFromScaled(current);
                for (var column = 0; column < actual.Length; column++)
                {
                    var gradient = 0.0;
                    for (var row = 0; row < evaluation.ObjectiveResiduals.Length; row++) gradient += jacobian.Objective[row, column] * evaluation.ObjectiveResiduals[row];
                    var variable = problem.Variables[column];
                    if (actual[column] <= variable.LowerBound && gradient > 0 || actual[column] >= variable.UpperBound && gradient < 0)
                        for (var row = 0; row < evaluation.ObjectiveResiduals.Length; row++) jacobian.Objective[row, column] = 0;
                }
            }
            var gradientNorm = GradientNorm(jacobian.Objective, evaluation.ObjectiveResiduals);
            finalGradientNorm = gradientNorm;
            OptimizationGuards.RequireFiniteState(gradientNorm, "Optimization gradient norm");
            if (gradientNorm <= 1e-10 && evaluation.ConstraintError <= 1e-16)
            {
                if (approximate) continue; // Confirm convergence with fresh derivatives.
                stopReason = "GradientTolerance";
                break;
            }

            var accepted = false;
            var smallStep = false;
            var iterationStart = best;
            if (curvature is not null && curvature.TryAccelerate(problem, current, evaluation,
                jacobian.Objective, ref invalidTrials, out var position, out var trial))
            {
                current = position;
                evaluation = trial;
                best = ReportedMerit(trial);
                bestScaled = current.ToArray();
                accepted = true;
            }
            else if (curvature is { Exhausted: true })
            {
                curvature = null;
                slowSteps = 0;
            }
            for (var attempt = 0; !accepted && attempt < 6; attempt++)
            {
                var step = SolveConstrainedStep(jacobian, evaluation, scales, damping.Value);

                var stepNorm = Math.Sqrt(step.Sum(value => value * value));
                if (stepNorm <= 1e-9 * (1 + Math.Sqrt(current.Sum(value => value * value))))
                {
                    smallStep = true;
                    break;
                }

                var candidate = current
                    .Select((value, index) => value + step[index])
                    .ToArray();
                var actualCandidate = ToActualScaledVector(problem, candidate);
                // Use the displacement after projecting onto bounds for both the
                // predicted decrease and the secant equation.
                for (var i = 0; i < step.Length; i++) step[i] = actualCandidate[i] - current[i];
                OptimizationEvaluation candidateEvaluation;
                try
                {
                    candidateEvaluation = problem.EvaluateAtScaled(actualCandidate);
                }
                catch (OptimizationEvaluationException)
                {
                    invalidTrials++;
                    if (approximate) break;
                    damping.Reject();
                    continue;
                }
                var candidateMerit = ReportedMerit(candidateEvaluation);
                if (double.IsFinite(candidateMerit)
                    && Accept(evaluation, candidateEvaluation))
                {
                    var gain = GainRatio(jacobian, evaluation, candidateEvaluation, step);
                    damping.Accept(gain);
                    if (canReuse && curvature is null)
                    {
                        // The relative improvement trigger does not change any stopping tolerance.
                        slowSteps = candidateMerit > .98 * best ? slowSteps + 1 : 0;
                        if (slowSteps >= 3) curvature = new CurvatureModel(scales);
                    }
                    if (canReuse && curvature is null && updates < 2 * step.Length - 1 && gain is >= 0.75 and <= 1.25
                        && TrySecant(jacobian.Objective, evaluation.ObjectiveResiduals,
                            candidateEvaluation.ObjectiveResiduals, step))
                    {
                        secant = jacobian;
                        updates++;
                    }
                    current = actualCandidate;
                    evaluation = candidateEvaluation;
                    best = candidateMerit;
                    bestScaled = current.ToArray();
                    accepted = true;
                    break;
                }

                if (approximate) break;
                damping.Reject();
            }

            // A rejected approximate direction is not evidence of stagnation.
            // Rebuild at this same point and retry without changing damping.
            if (approximate && !accepted) continue;
            if (!accepted) slowSteps = 0;
            iterations++;
            history.Add(best);
            problem.MeritProgress?.Invoke(best);
            var meaningful = iterationStart - best > 1e-10 * Math.Max(1, Math.Abs(iterationStart));
            stagnantIterations = accepted && meaningful ? 0 : stagnantIterations + 1;
            if (smallStep || (problem.AutoIterations ? OptimizationProgress.Stalled(history, 6) : stagnantIterations >= 4))
            {
                stopReason = "StepOrMeritStagnation";
                break;
            }
        }

        problem.SetScaledVariableVector(bestScaled);
        return OptimizationResults.Create(
            name,
            "damped-least-squares/3",
            stopReason,
            initial,
            best,
            iterations,
            problem.VariableVector(),
            history,
            problem.FunctionEvaluationCount - evaluationStart,
            finalGradientNorm,
            warnings: invalidTrials == 0 ? null : new[] { $"Rejected {invalidTrials} invalid trial evaluation(s)." });
    }

    private static Jacobian EstimateJacobian(
        OptimizationProblem problem,
        IReadOnlyList<double> origin,
        OptimizationEvaluation baseline)
    {
        if (problem.AnalyticJacobianAtScaled(origin) is { } analytic)
            return new Jacobian(analytic.Objective, analytic.Constraints);
        var objectiveColumns = new double[origin.Count][];
        var constraintColumns = new double[origin.Count][];
        void EvaluateColumn(int column)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var scaledStep = AdaptiveScaledStep(problem, origin, column);
            var variable = problem.Variables[column];
            if (variable.LowerBound == variable.UpperBound)
            {
                objectiveColumns[column] = new double[baseline.ObjectiveResiduals.Length];
                constraintColumns[column] = new double[baseline.ConstraintResiduals.Length];
                return;
            }
            OptimizationEvaluation? perturbedEvaluation = null;
            var actualStep = 0.0;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (TryCentralProbe(problem, origin, scaledStep, out var minus, out var plus, out actualStep))
                {
                    ValidateLengths(baseline, minus);
                    ValidateLengths(baseline, plus);
                    if (HasDerivativeSignal(minus, plus) || attempt == 2)
                    {
                        objectiveColumns[column] = Derivative(minus.ObjectiveResiduals, plus.ObjectiveResiduals, actualStep);
                        constraintColumns[column] = Derivative(minus.ConstraintResiduals, plus.ConstraintResiduals, actualStep);
                        return;
                    }
                    scaledStep *= 10;
                    continue;
                }
                (perturbedEvaluation, actualStep) = FindValidProbe(problem, origin, column, scaledStep);
                ValidateLengths(baseline, perturbedEvaluation);
                if (HasDerivativeSignal(baseline, perturbedEvaluation) || attempt == 2)
                {
                    break;
                }

                scaledStep *= 10;
            }

            objectiveColumns[column] = Derivative(
                baseline.ObjectiveResiduals,
                perturbedEvaluation!.ObjectiveResiduals,
                actualStep);
            constraintColumns[column] = Derivative(
                baseline.ConstraintResiduals,
                perturbedEvaluation.ConstraintResiduals,
                actualStep);
        }

        problem.EvaluateBatch(origin.Count, EvaluateColumn);

        var objective = new double[baseline.ObjectiveResiduals.Length, origin.Count];
        var constraints = new double[baseline.ConstraintResiduals.Length, origin.Count];
        for (var column = 0; column < origin.Count; column++)
        {
            for (var row = 0; row < baseline.ObjectiveResiduals.Length; row++)
            {
                objective[row, column] = objectiveColumns[column][row];
            }

            for (var row = 0; row < baseline.ConstraintResiduals.Length; row++)
            {
                constraints[row, column] = constraintColumns[column][row];
            }
        }

        return new Jacobian(objective, constraints);
    }

    // A single variable has no other columns to evaluate alongside it. Use both
    // sides of the derivative when feasible, regardless of the worker limit.
    internal static bool TryCentralProbe(OptimizationProblem problem, IReadOnlyList<double> origin,
        double step, out OptimizationEvaluation minus, out OptimizationEvaluation plus, out double width)
    {
        minus = plus = default!;
        width = 0;
        if (origin.Count != 1 || !problem.SupportsParallelResidualEvaluation) return false;
        var left = ToActualScaledVector(problem, [origin[0] - Math.Abs(step)]);
        var right = ToActualScaledVector(problem, [origin[0] + Math.Abs(step)]);
        var distance = Math.Min(origin[0] - left[0], right[0] - origin[0]);
        if (distance <= 1e-12) return false;
        var samples = new OptimizationEvaluation?[2];
        problem.EvaluateBatch(2, i =>
        {
            try { samples[i] = problem.EvaluateAtScaled([origin[0] + (i == 0 ? -distance : distance)]); }
            catch (OptimizationEvaluationException) { /* Retry with a one-sided probe. */ }
        });
        if (samples[0] is not { } lower || samples[1] is not { } upper) return false;
        minus = lower;
        plus = upper;
        width = 2 * distance;
        return true;
    }

    private static (OptimizationEvaluation Evaluation, double Step) FindValidProbe(
        OptimizationProblem problem, IReadOnlyList<double> origin, int column, double step)
    {
        string reason = "No representable perturbation within the variable bounds.";
        for (var attempt = 0; attempt < 6; attempt++, step *= 0.25)
        {
            foreach (var direction in new[] { 1, -1 })
            {
                var perturbed = origin.ToArray();
                perturbed[column] += direction * step;
                var actual = ToActualScaledVector(problem, perturbed);
                var displacement = actual[column] - origin[column];
                if (displacement == 0) continue;
                try
                {
                    return (problem.EvaluateAtScaled(actual), displacement);
                }
                catch (OptimizationEvaluationException exception)
                {
                    reason = exception.Message;
                }
            }
        }

        throw new OptimizationEvaluationException(problem.Variables[column].Name,
            $"No valid finite-difference probe. {reason}");
    }

    private static double[] ToActualScaledVector(OptimizationProblem problem, IReadOnlyList<double> scaled)
    {
        var values = problem.VariableVectorFromScaled(scaled);
        var result = new double[values.Length];
        for (var index = 0; index < values.Length; index++)
        {
            result[index] = problem.Variables[index].Scaler.ToScaled(values[index]);
        }

        return result;
    }

    private static double AdaptiveScaledStep(
        OptimizationProblem problem,
        IReadOnlyList<double> origin,
        int column)
    {
        var variable = problem.Variables[column];
        if (variable.LowerBound == variable.UpperBound) return 0;
        const double epsilon = 2.2204460492503131e-16;
        var lower = variable.Scaler.ToScaled(variable.LowerBound);
        var upper = variable.Scaler.ToScaled(variable.UpperBound);
        var center = origin[column];
        var central = origin.Count == 1 && problem.SupportsParallelResidualEvaluation;
        var relative = central ? Math.Cbrt(epsilon) : Math.Sqrt(epsilon);
        var step = Math.Min(relative * Math.Max(1, Math.Abs(center)), .01 * Math.Abs(upper - lower));
        return center + step <= Math.Max(lower, upper) ? step : -step;
    }

    private static double[] SolveConstrainedStep(
        Jacobian jacobian,
        OptimizationEvaluation evaluation,
        double[] scales,
        double lambda)
    {
        var variableCount = jacobian.Objective.GetLength(1);
        var objectiveRows = jacobian.Objective.GetLength(0);
        var augmented = new double[objectiveRows + variableCount, variableCount];
        var rightHandSide = new double[objectiveRows + variableCount];
        for (var row = 0; row < objectiveRows; row++)
        {
            rightHandSide[row] = -evaluation.ObjectiveResiduals[row];
            for (var column = 0; column < variableCount; column++)
            {
                augmented[row, column] = jacobian.Objective[row, column];
            }
        }

        for (var column = 0; column < variableCount; column++)
        {
            augmented[objectiveRows + column, column] = Math.Sqrt(lambda) * scales[column];
        }

        if (evaluation.ConstraintResiduals.Length == 0)
        {
            return SvdLeastSquares(augmented, rightHandSide);
        }

        return ConstrainedLeastSquares(
            augmented,
            rightHandSide,
            jacobian.Constraints,
            evaluation.ConstraintResiduals.Select(value => -value).ToArray());
    }

    private static double[] ConstrainedLeastSquares(
        double[,] objective,
        double[] objectiveTarget,
        double[,] constraints,
        double[] constraintTarget)
    {
        var constraintSvd = FactorSvd(constraints);
        var particular = Solve(constraintSvd, constraintTarget);
        var nullColumns = Enumerable.Range(0, constraintSvd.SingularSquared.Length)
            .Where(index => constraintSvd.SingularSquared[index] <= constraintSvd.Threshold)
            .ToArray();
        if (nullColumns.Length == 0)
        {
            return particular;
        }

        var nullSpace = new double[constraints.GetLength(1), nullColumns.Length];
        for (var column = 0; column < nullColumns.Length; column++)
        {
            for (var row = 0; row < constraints.GetLength(1); row++)
            {
                nullSpace[row, column] = constraintSvd.RightVectors[row, nullColumns[column]];
            }
        }

        var reduced = Multiply(objective, nullSpace);
        var reducedTarget = objectiveTarget.ToArray();
        var objectiveAtParticular = Multiply(objective, particular);
        for (var row = 0; row < reducedTarget.Length; row++)
        {
            reducedTarget[row] -= objectiveAtParticular[row];
        }

        var reducedStep = SvdLeastSquares(reduced, reducedTarget);
        var correction = Multiply(nullSpace, reducedStep);
        return particular.Select((value, index) => value + correction[index]).ToArray();
    }

    private static double[] SvdLeastSquares(double[,] matrix, double[] rightHandSide)
    {
        return Solve(FactorSvd(matrix), rightHandSide);
    }

    private static SvdFactor FactorSvd(double[,] matrix) => JacobiSvd.Factor(matrix);

    private static double[] Solve(SvdFactor factor, IReadOnlyList<double> rightHandSide) =>
        JacobiSvd.Solve(factor, rightHandSide);

    private static double[,] Multiply(double[,] left, double[,] right)
    {
        var result = new double[left.GetLength(0), right.GetLength(1)];
        for (var row = 0; row < result.GetLength(0); row++)
        {
            for (var column = 0; column < result.GetLength(1); column++)
            {
                for (var inner = 0; inner < left.GetLength(1); inner++)
                {
                    result[row, column] += left[row, inner] * right[inner, column];
                }
            }
        }

        return result;
    }

    private static double[] Multiply(double[,] matrix, IReadOnlyList<double> vector)
    {
        var result = new double[matrix.GetLength(0)];
        for (var row = 0; row < result.Length; row++)
        {
            for (var column = 0; column < matrix.GetLength(1); column++)
            {
                result[row] += matrix[row, column] * vector[column];
            }
        }

        return result;
    }

    private static double GradientNorm(double[,] jacobian, IReadOnlyList<double> residuals)
    {
        var maximum = 0.0;
        for (var column = 0; column < jacobian.GetLength(1); column++)
        {
            var value = 0.0;
            for (var row = 0; row < jacobian.GetLength(0); row++)
            {
                value += jacobian[row, column] * residuals[row];
            }

            maximum = Math.Max(maximum, Math.Abs(value));
        }

        return maximum;
    }

    private static bool Accept(OptimizationEvaluation current, OptimizationEvaluation candidate)
    {
        if (current.ConstraintResiduals.Length == 0)
        {
            return candidate.Merit < current.Merit;
        }

        var constraintTolerance = 1e-16;
        return candidate.ConstraintError < current.ConstraintError * (1 - 1e-6)
            || (candidate.ConstraintError <= Math.Max(constraintTolerance, current.ConstraintError * 1.001)
                && candidate.Merit < current.Merit);
    }

    private static double ReportedMerit(OptimizationEvaluation evaluation)
    {
        return evaluation.Merit + evaluation.ConstraintError;
    }

    private static double[] Derivative(
        IReadOnlyList<double> baseline,
        IReadOnlyList<double> perturbed,
        double step)
    {
        var result = new double[baseline.Count];
        if (Math.Abs(step) <= 1e-15)
        {
            return result;
        }

        for (var index = 0; index < result.Length; index++)
        {
            result[index] = (perturbed[index] - baseline[index]) / step;
        }

        return result;
    }

    private static bool HasDerivativeSignal(
        OptimizationEvaluation baseline,
        OptimizationEvaluation perturbed)
    {
        return baseline.ObjectiveResiduals.Where((value, index) => value != perturbed.ObjectiveResiduals[index]).Any()
            || baseline.ConstraintResiduals.Where((value, index) => value != perturbed.ConstraintResiduals[index]).Any();
    }

    private static void ValidateLengths(
        OptimizationEvaluation baseline,
        OptimizationEvaluation perturbed)
    {
        if (baseline.ObjectiveResiduals.Length != perturbed.ObjectiveResiduals.Length
            || baseline.ConstraintResiduals.Length != perturbed.ConstraintResiduals.Length)
        {
            throw new InvalidOperationException("并行评价返回了不同长度的目标或约束向量。");
        }
    }

    private sealed record Jacobian(double[,] Objective, double[,] Constraints);

}

public sealed class MomentumGradientDescentOptimizer : IOptimizer
{
    public string Name => "Momentum Gradient Descent";

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100)
    {
        return GradientSearch.Run(problem, Name, maxIterations, useMomentum: true);
    }
}

[Obsolete("Use MomentumGradientDescentOptimizer. This type is retained only for source compatibility.")]
public sealed class GradientOptimizer : IOptimizer
{
    private readonly string _legacyName;
    private readonly bool _useMomentum;

    public GradientOptimizer(string name, bool useMomentum)
    {
        _legacyName = name;
        _useMomentum = useMomentum;
    }

    public string Name => _useMomentum ? "Momentum Gradient Descent" : "Gradient Descent";

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100) =>
        OptimizationResults.WithWarning(
            GradientSearch.Run(problem, Name, maxIterations, _useMomentum),
            OptimizerCatalog.CompatibilityWarning(_legacyName, Name));
}

public sealed class CoordinatePatternSearchOptimizer : IOptimizer
{
    public string Name => "Coordinate Pattern Search";

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100)
    {
        ArgumentNullException.ThrowIfNull(problem);
        OptimizationLimits.RequireIterationCount(maxIterations);
        var evaluationStart = problem.FunctionEvaluationCount;
        var initial = problem.StartingMerit();
        problem.MeritProgress?.Invoke(initial);
        var best = initial;
        var bestVector = problem.VariableVector();
        var stepScale = 1.0;
        var history = new List<double> { initial };

        var iterations = 0;
        var stagnantIterations = 0;
        var stopReason = "MaximumIterations";
        for (; iterations < maxIterations; iterations++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var iterationStart = best;
            var improved = false;
            for (var variableIndex = 0; variableIndex < problem.Variables.Count; variableIndex++)
            {
                var step = Math.Max(1e-9, problem.Variables[variableIndex].StepHint) * stepScale;
                improved |= TryOffsets(problem, variableIndex, [-step, step, -2 * step, 2 * step],
                    ref bestVector, ref best);
            }

            history.Add(best);
            problem.MeritProgress?.Invoke(best);
            var meaningful = iterationStart - best > 1e-9 * Math.Max(1, Math.Abs(iterationStart));
            stagnantIterations = meaningful ? 0 : stagnantIterations + 1;
            if (!improved || (problem.AutoIterations && OptimizationProgress.Stalled(history, 1)))
                stepScale *= 0.5;
            if (problem.AutoIterations
                ? best == 0 || (stepScale <= OptimizationProgress.RelativeStepTolerance && OptimizationProgress.Stalled(history, 4))
                : stagnantIterations >= 6)
            {
                stopReason = best == 0 && problem.AutoIterations ? "MeritTolerance" : "StepOrMeritStagnation";
                iterations++;
                break;
            }
        }

        problem.SetVariableVector(bestVector);
        return OptimizationResults.Create(
            Name,
            "coordinate-pattern-search/1",
            stopReason,
            initial,
            best,
            iterations,
            bestVector,
            history,
            problem.FunctionEvaluationCount - evaluationStart);
    }

    // A coordinate depends on the previous winner. Only its alternatives are
    // independent. Reduce in generation order, including when merits are tied.
    internal static bool TryOffsets(OptimizationProblem problem, int axis, double[] offsets,
        ref double[] bestVector, ref double best)
    {
        var variable = problem.Variables[axis];
        var trials = new List<double[]>(offsets.Length);
        foreach (var offset in offsets)
        {
            var coordinate = Math.Clamp(bestVector[axis] + offset, variable.LowerBound, variable.UpperBound);
            if (coordinate == bestVector[axis] || trials.Any(point => point[axis] == coordinate)) continue;
            var point = bestVector.ToArray();
            point[axis] = coordinate;
            trials.Add(point);
        }
        if (trials.Count == 0) return false;
        var merits = problem.EvaluateCandidates(trials);
        var winner = -1;
        for (var i = 0; i < trials.Count; i++)
        {
            if (merits[i] >= best) continue;
            best = merits[i];
            winner = i;
        }
        if (winner >= 0) bestVector = trials[winner];
        if (!problem.SupportsParallelResidualEvaluation) problem.SetVariableVector(bestVector);
        return winner >= 0;
    }
}

[Obsolete("Use CoordinatePatternSearchOptimizer. This type is retained only for source compatibility.")]
public sealed class PowellOptimizer : IOptimizer
{
    private readonly string _legacyName;
    private readonly CoordinatePatternSearchOptimizer _inner = new();

    public PowellOptimizer(string name = "Powell")
    {
        _legacyName = name;
    }

    public string Name => _inner.Name;

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100) =>
        OptimizationResults.WithWarning(
            _inner.Optimize(problem, maxIterations),
            OptimizerCatalog.CompatibilityWarning(_legacyName, Name));
}

public sealed class NelderMeadOptimizer : IOptimizer
{
    public string Name => "Nelder-Mead";

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100)
    {
        ArgumentNullException.ThrowIfNull(problem);
        OptimizationLimits.RequireIterationCount(maxIterations);
        var evaluationStart = problem.FunctionEvaluationCount;
        var coordinateCount = problem.Variables.Count;
        var activeAxes = Enumerable.Range(0, coordinateCount)
            .Where(axis => problem.Variables[axis].LowerBound < problem.Variables[axis].UpperBound).ToArray();
        var dimension = activeAxes.Length;
        problem.SetVariableVector(problem.VariableVector());
        if (dimension == 0)
        {
            var unchanged = problem.StartingMerit();
            problem.MeritProgress?.Invoke(unchanged);
            return OptimizationResults.Create(
                Name,
                "nelder-mead/2",
                "NoVariables",
                unchanged,
                unchanged,
                0,
                problem.VariableVector(),
                new[] { unchanged },
                problem.FunctionEvaluationCount - evaluationStart);
        }

        var simplex = new List<double[]> { problem.VariableVector() };
        foreach (var axis in activeAxes)
        {
            var vertex = problem.VariableVector();
            var variable = problem.Variables[axis];
            var original = vertex[axis];
            vertex[axis] = Math.Min(variable.UpperBound, original + variable.StepHint);
            if (vertex[axis] == original)
                vertex[axis] = Math.Max(variable.LowerBound, original - variable.StepHint);
            if (vertex[axis] == original)
                vertex[axis] = original < variable.UpperBound ? variable.UpperBound : variable.LowerBound;
            simplex.Add(vertex);
        }

        var values = problem.EvaluateCandidates(simplex).ToList();
        var initial = values[0];
        problem.MeritProgress?.Invoke(initial);
        var history = new List<double> { values.Min() };
        var iterations = 0;
        var stagnantIterations = 0;
        var previousBest = values.Min();
        var stopReason = "MaximumIterations";

        for (; iterations < maxIterations; iterations++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var order = values
                .Select((value, index) => (value, index))
                .OrderBy(item => item.value)
                .Select(item => item.index)
                .ToArray();
            simplex = order.Select(index => simplex[index]).ToList();
            values = order.Select(index => values[index]).ToList();

            var best = simplex[0];
            var worst = simplex[^1];
            var centroid = new double[coordinateCount];
            for (var vertexIndex = 0; vertexIndex < dimension; vertexIndex++)
            {
                for (var axis = 0; axis < coordinateCount; axis++)
                {
                    centroid[axis] += simplex[vertexIndex][axis] / dimension;
                }
            }

            var reflected = Combine(centroid, worst, 1.0);
            var reflectedValue = problem.EvaluateCandidate(reflected);
            if (reflectedValue < values[0])
            {
                var expanded = Combine(centroid, worst, 2.0);
                var expandedValue = problem.EvaluateCandidate(expanded);
                simplex[^1] = expandedValue < reflectedValue ? expanded : reflected;
                values[^1] = Math.Min(expandedValue, reflectedValue);
            }
            else if (reflectedValue < values[^2])
            {
                simplex[^1] = reflected;
                values[^1] = reflectedValue;
            }
            else
            {
                var outside = reflectedValue < values[^1];
                var contracted = Combine(centroid, worst, outside ? 0.5 : -0.5);
                var contractedValue = problem.EvaluateCandidate(contracted);
                if (outside ? contractedValue <= reflectedValue : contractedValue < values[^1])
                {
                    simplex[^1] = contracted;
                    values[^1] = contractedValue;
                }
                else
                {
                    var shrunk = simplex.Skip(1).Select(vertex => Shrink(best, vertex)).ToArray();
                    var scores = problem.EvaluateCandidates(shrunk);
                    for (var i = 0; i < shrunk.Length; i++)
                    {
                        simplex[i + 1] = shrunk[i];
                        values[i + 1] = scores[i];
                    }
                }
            }

            history.Add(values.Min());
            problem.MeritProgress?.Invoke(history[^1]);
            var currentBest = history[^1];
            if (problem.AutoIterations)
            {
                // The best vertex can stay put while the rest of the simplex moves.
                if (currentBest == 0 || (OptimizationProgress.Stalled(history, 4)
                    && values.Max() - currentBest <= OptimizationProgress.Tolerance(currentBest)
                    && activeAxes.All(axis => simplex.Max(v => v[axis]) - simplex.Min(v => v[axis])
                        <= OptimizationProgress.RelativeStepTolerance * problem.Variables[axis].StepHint)))
                {
                    stopReason = currentBest == 0 ? "MeritTolerance" : "MeritStagnation";
                    iterations++;
                    break;
                }
                continue;
            }
            var tolerance = 1e-10 * Math.Max(1, Math.Abs(previousBest));
            if (previousBest - currentBest <= tolerance)
            {
                stagnantIterations++;
                if (stagnantIterations >= 8)
                {
                    stopReason = "MeritStagnation";
                    iterations++;
                    break;
                }
            }
            else
            {
                stagnantIterations = 0;
            }

            previousBest = currentBest;
        }

        var bestIndex = values.IndexOf(values.Min());
        var bestVector = simplex[bestIndex];
        var final = values[bestIndex];
        problem.SetVariableVector(bestVector);
        return OptimizationResults.Create(
            Name,
            "nelder-mead/2",
            stopReason,
            initial,
            final,
            iterations,
            problem.VariableVector(),
            history,
            problem.FunctionEvaluationCount - evaluationStart);
    }

    private static double[] Combine(IReadOnlyList<double> centroid, IReadOnlyList<double> worst, double factor)
    {
        var result = new double[centroid.Count];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = centroid[index] + (factor * (centroid[index] - worst[index]));
        }

        return result;
    }

    private static double[] Shrink(IReadOnlyList<double> best, IReadOnlyList<double> vertex)
    {
        var result = new double[best.Count];
        for (var index = 0; index < result.Length; index++)
        {
            result[index] = best[index] + (0.5 * (vertex[index] - best[index]));
        }

        return result;
    }
}

public sealed class GreedyRandomPerturbationOptimizer : IOptimizer
{
    private readonly int? _randomSeed;

    public GreedyRandomPerturbationOptimizer() { }

    public GreedyRandomPerturbationOptimizer(int randomSeed)
    {
        _randomSeed = randomSeed;
    }

    public string Name => "Greedy Random Perturbation";

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100)
    {
        ArgumentNullException.ThrowIfNull(problem);
        OptimizationLimits.RequireIterationCount(maxIterations);
        var evaluationStart = problem.FunctionEvaluationCount;
        var seed = _randomSeed ?? Random.Shared.Next();
        var random = new Random(seed);
        var initial = problem.StartingMerit();
        problem.MeritProgress?.Invoke(initial);
        var best = initial;
        var bestVector = problem.VariableVector();
        var history = new List<double> { initial };

        var iterations = 0;
        var stopReason = "MaximumIterations";
        var radius = 1.0;
        for (; iterations < maxIterations; iterations++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var previous = best;
            if (!problem.AutoIterations)
                radius = Math.Max(0.02, 1.0 - (double)iterations / maxIterations);
            for (var index = 0; index < problem.Variables.Count; index++)
            {
                var variable = problem.Variables[index];
                var span = variable.UpperBound - variable.LowerBound;
                if (span == 0) continue;
                // Generate the same batch for a given seed on any worker count.
                // Include local trials when the physical bounds are very wide.
                var wide = 0.5 * span * radius;
                var local = Math.Min(variable.StepHint * radius, wide);
                CoordinatePatternSearchOptimizer.TryOffsets(problem, index,
                    [-random.NextDouble() * wide, random.NextDouble() * wide,
                     -random.NextDouble() * local, random.NextDouble() * local],
                    ref bestVector, ref best);
            }

            history.Add(best);
            problem.MeritProgress?.Invoke(best);
            if (!problem.AutoIterations) continue;
            if (previous - best <= OptimizationProgress.Tolerance(previous)) radius *= 0.5;
            if (best == 0 || (radius <= OptimizationProgress.RelativeStepTolerance && OptimizationProgress.Stalled(history, 4)))
            {
                stopReason = best == 0 ? "MeritTolerance" : "StepOrMeritStagnation";
                iterations++;
                break;
            }
        }

        problem.SetVariableVector(bestVector);
        return OptimizationResults.Create(
            Name,
            "greedy-random-perturbation/2",
            stopReason,
            initial,
            best,
            iterations,
            bestVector,
            history,
            problem.FunctionEvaluationCount - evaluationStart,
            randomSeed: seed);
    }
}

[Obsolete("Use GreedyRandomPerturbationOptimizer. This type is retained only for source compatibility.")]
public sealed class PopulationSearchOptimizer : IOptimizer
{
    private readonly string _legacyName;
    private readonly GreedyRandomPerturbationOptimizer _inner = new();

    public PopulationSearchOptimizer(string name)
    {
        _legacyName = name;
    }

    public string Name => _inner.Name;

    public OptimizerResult Optimize(OptimizationProblem problem, int maxIterations = 100) =>
        OptimizationResults.WithWarning(
            _inner.Optimize(problem, maxIterations),
            OptimizerCatalog.CompatibilityWarning(_legacyName, Name));
}

internal static class GradientSearch
{
    public static OptimizerResult Run(OptimizationProblem problem, string name, int maxIterations, bool useMomentum)
    {
        ArgumentNullException.ThrowIfNull(problem);
        OptimizationLimits.RequireIterationCount(maxIterations);
        var evaluationStart = problem.FunctionEvaluationCount;
        var initial = problem.StartingMerit();
        problem.MeritProgress?.Invoke(initial);
        var best = initial;
        var bestVector = problem.ScaledVariableVector();
        var history = new List<double> { initial };
        var velocity = new double[problem.Variables.Count];
        var learningRate = 0.2;
        var iterations = 0;
        var stagnantIterations = 0;
        var stopReason = "MaximumIterations";
        double? finalGradientNorm = null;

        for (; iterations < maxIterations; iterations++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var current = bestVector;
            var gradient = EstimateGradient(problem, current, best);
            var gradientNorm = Math.Sqrt(gradient.Sum(component => component * component));
            finalGradientNorm = gradientNorm;
            OptimizationGuards.RequireFiniteState(gradientNorm, "Optimization gradient norm");
            if (gradientNorm <= 1e-10)
            {
                stopReason = "GradientTolerance";
                break;
            }

            var direction = new double[current.Length];
            for (var index = 0; index < current.Length; index++)
            {
                var descent = -gradient[index] / gradientNorm;
                velocity[index] = useMomentum ? (0.8 * velocity[index]) + (0.2 * descent) : descent;
                direction[index] = velocity[index];
            }

            var accepted = false;
            var localRate = learningRate;

            for (var attempt = 0; attempt < 6; attempt++)
            {
                var candidate = new double[current.Length];
                for (var index = 0; index < current.Length; index++)
                {
                    candidate[index] = current[index] + (localRate * direction[index]);
                }

                var actual = problem.VariableVectorFromScaled(candidate);
                var merit = problem.EvaluateCandidate(actual);
                if (merit < best)
                {
                    var improvement = best - merit;
                    best = merit;
                    bestVector = actual.Select((value, i) => problem.Variables[i].Scaler.ToScaled(value)).ToArray();
                    accepted = true;
                    stagnantIterations = improvement <= 1e-10 * Math.Max(1, Math.Abs(best))
                        ? stagnantIterations + 1
                        : 0;
                    break;
                }

                localRate *= 0.5;
            }

            if (!accepted)
            {
                if (!problem.SupportsParallelResidualEvaluation) problem.SetScaledVariableVector(bestVector);
                learningRate *= 0.5;
                stagnantIterations++;
            }

            history.Add(best);
            problem.MeritProgress?.Invoke(best);
            if ((problem.AutoIterations ? OptimizationProgress.Stalled(history, 12) : stagnantIterations >= 4)
                || learningRate <= 1e-6)
            {
                stopReason = "StepOrMeritStagnation";
                iterations++;
                break;
            }
        }

        problem.SetScaledVariableVector(bestVector);
        return OptimizationResults.Create(
            name,
            useMomentum ? "momentum-gradient-descent/2" : "gradient-descent/2",
            stopReason,
            initial,
            best,
            iterations,
            problem.VariableVector(),
            history,
            problem.FunctionEvaluationCount - evaluationStart,
            finalGradientNorm);
    }

    private static double[] EstimateGradient(
        OptimizationProblem problem,
        IReadOnlyList<double> origin,
        double originMerit)
    {
        var gradient = new double[origin.Count];
        const double step = 1e-4;
        if (DampedLeastSquaresSearch.TryCentralProbe(problem, origin, step, out var minus, out var plus, out var width))
        {
            gradient[0] = ((plus.Merit + plus.ConstraintError) - (minus.Merit + minus.ConstraintError)) / width;
            return gradient;
        }
        problem.EvaluateBatch(origin.Count, index =>
        {
            var candidate = origin.ToArray();
            var direction = origin[index] >= 1 ? -1 : 1;
            candidate[index] += direction * step;
            var vector = problem.VariableVectorFromScaled(candidate);
            if (Math.Abs(problem.Variables[index].Scaler.ToScaled(vector[index]) - origin[index]) <= 1e-12) return;
            var merit = problem.EvaluateCandidate(vector);
            var displacement = problem.Variables[index].Scaler.ToScaled(vector[index]) - origin[index];
            gradient[index] = Math.Abs(displacement) <= 1e-12 ? 0 : (merit - originMerit) / displacement;
        });

        if (!problem.SupportsParallelResidualEvaluation) problem.SetScaledVariableVector(origin);
        return gradient;
    }
}

internal static class OptimizationResults
{
    public static OptimizerResult Create(
        string name,
        string algorithmVersion,
        string stopReason,
        double initial,
        double final,
        int iterations,
        IReadOnlyList<double> bestVector,
        IReadOnlyList<double> history,
        long functionEvaluations,
        double? gradientNorm = null,
        int? randomSeed = null,
        IReadOnlyList<string>? warnings = null)
    {
        var success = double.IsFinite(initial) && double.IsFinite(final) && final <= initial
            && (final < initial || final == 0 || stopReason == "GradientTolerance");
        return new OptimizerResult
        {
            Success = success,
            InitialMerit = initial,
            FinalMerit = final,
            Iterations = iterations,
            BestVariables = bestVector.ToArray(),
            MeritHistory = history.ToArray(),
            Message = success ? $"Optimized with {name}" : $"No improvement or convergence with {name} ({stopReason})",
            Algorithm = name,
            AlgorithmVersion = algorithmVersion,
            StopReason = stopReason,
            GradientNorm = gradientNorm,
            FunctionEvaluations = functionEvaluations,
            RandomSeed = randomSeed,
            Warnings = warnings?.ToArray() ?? Array.Empty<string>()
        };
    }

    public static OptimizerResult WithWarning(OptimizerResult source, string warning)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(warning);
        return new OptimizerResult
        {
            Success = source.Success,
            Message = source.Message,
            InitialMerit = source.InitialMerit,
            FinalMerit = source.FinalMerit,
            Iterations = source.Iterations,
            BestVariables = source.BestVariables,
            MeritHistory = source.MeritHistory,
            Algorithm = source.Algorithm,
            AlgorithmVersion = source.AlgorithmVersion,
            StopReason = source.StopReason,
            GradientNorm = source.GradientNorm,
            FunctionEvaluations = source.FunctionEvaluations,
            RandomSeed = source.RandomSeed,
            Warnings = source.Warnings.Append(warning).ToArray()
        };
    }
}

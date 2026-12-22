using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Optimization.DampedLeastSquaresSearch;

namespace OpticalSystemDesign.Tests;

public sealed class DlsModelTests
{
    [Fact]
    public void GainUsesActualDisplacementAndDampingResetsAfterRecovery()
    {
        // Residual 2, slope -3, step clipped from 1 to 0.25.
        double gain = ReductionRatio(new double[,] { { -3 } }, [2], [1.25], [.25]);
        Assert.Equal(1, gain, 12);
        Assert.Equal(0, ReductionRatio(new double[,] { { -3 } }, [2], [1.25], [0]));
        Assert.Equal(0, ReductionRatio(new double[,] { { 3 } }, [2], [1.25], [.25]));
        var rule = new Damping();
        var start = rule.Value;
        rule.Reject();
        Assert.Equal(2 * start, rule.Value, 12);
        rule.Reject();
        Assert.Equal(8 * start, rule.Value, 12);
        rule.Accept(gain);
        Assert.Equal(8 * start / 3, rule.Value, 12);
        var prior = rule.Value;
        rule.Reject();
        Assert.Equal(2 * prior, rule.Value, 12);
        rule.Accept(.5);
        Assert.Equal(2 * prior, rule.Value, 12);
        rule.Accept(.1);
        Assert.True(rule.Value > 2 * prior);
    }

    [Fact]
    public void ColumnScalesDoNotCollapseWhenSensitivitiesFall()
    {
        var scale = new double[3];
        UpdateScales(new double[,] { { 3, 0, 0 }, { 4, 1, 0 } }, scale);
        UpdateScales(new double[,] { { .01, 0, 0 }, { .02, 4, 0 } }, scale);
        Assert.Equal(5, scale[0], 12);
        Assert.Equal(4, scale[1], 12);
        Assert.True(scale[2] > 0);
    }

    [Fact]
    public void SecantMatchesTheObservedResidualChangeAndPreservesOrthogonalDirections()
    {
        double[,] a = { { 1, 3 }, { -2, 5 } };
        var original = (double[,])a.Clone();
        double[] before = [2, 3], after = [4, -1];
        Assert.True(TrySecant(a, before, after, [.5, -.25]));
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(after[i] - before[i], .5 * a[i, 0] - .25 * a[i, 1], 12);
            Assert.Equal(original[i, 0] + 2 * original[i, 1], a[i, 0] + 2 * a[i, 1], 12);
        }
        Assert.False(TrySecant(a, before, after, [0, 0]));
    }

    [Fact]
    public void LinearResidualsReuseDifferenceColumnsAndConfirmTheFinalGradient()
    {
        var problem = Coupled();
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 2);
        Assert.Equal("damped-least-squares/3", result.AlgorithmVersion);
        // Initial, two independent differences, then two accepted steps.
        Assert.Equal(5, result.FunctionEvaluations);
        Assert.True(result.FinalMerit < 1e-10);
        var confirm = Coupled();
        using var serial = ComputationParallelism.LimitWorkers(1);
        var probes = new List<double[]>();
        confirm.SetIndependentValueEvaluator(v =>
        {
            probes.Add(v.ToArray());
            return [v[0] + v[1], 2 * v[0] - v[1]];
        });
        var full = new DampedLeastSquaresOptimizer().Optimize(confirm, 60);
        Assert.Equal(1, full.BestVariables[0], 7);
        Assert.Equal(2, full.BestVariables[1], 7);
        Assert.True(full.FinalMerit < 1e-15);
        // A small-step exit need not evaluate another candidate. Check the
        // two fresh difference columns at the retained point directly.
        Assert.Equal(probes.Count, full.FunctionEvaluations);
        Assert.NotEqual(full.BestVariables[0], probes[^2][0]);
        Assert.Equal(full.BestVariables[1], probes[^2][1]);
        Assert.Equal(full.BestVariables[0], probes[^1][0]);
        Assert.NotEqual(full.BestVariables[1], probes[^1][1]);
    }

    [Fact]
    public void WeakInitialSlopeDoesNotHideBehindACoarseStepHint()
    {
        double x = 0;
        var problem = new OptimizationProblem();
        problem.AddVariable(new DelegateVariable("x", () => x, v => x = v, -1, 1, .1));
        problem.AddOperand(new Operand("steep curvature", 1, 1, () => x + 2000 * x * x));
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 1);
        // At x = 0 the true derivative is 1 regardless of the hint.
        Assert.InRange(result.GradientNorm!.Value, .9999, 1.0001);
    }

    [Fact]
    public void AnalyticProviderCanResumeAfterANumericFallback()
    {
        var problem = Coupled();
        var calls = 0;
        problem.SetValueJacobianEvaluator(_ => ++calls == 1 ? null : new double[,] { { 1, 1 }, { 2, -1 } });
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 2);
        Assert.Equal(2, calls);
        Assert.Equal(1, problem.AnalyticJacobianEvaluations);
        Assert.True(result.FinalMerit < 1e-10);
    }

    [Fact]
    public void HardConstraintsAlwaysRebuildTheirLinearization()
    {
        var problem = Coupled();
        problem.AddOperand(new Operand("equality", 1, -1, () => problem.Variables[0].Value));
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 2);
        Assert.Equal(7, result.FunctionEvaluations);
        Assert.Equal(1, result.BestVariables[0], 8);
        Assert.True(result.FinalMerit < 1e-10);
    }

    [Fact]
    public void CurvatureStepNeedsFreshPositiveCurvatureAndARealDecrease()
    {
        var problem = Coupled();
        var model = new CurvatureModel([1, 1]);
        var invalid = 0;
        double a = Math.Sqrt(.5);
        double[,] jac = { { a, a }, { 2 * a, -a } };
        double[] first = [0, 0], second = [.5, 1];
        Assert.False(model.TryAccelerate(problem, first, problem.EvaluateAtScaled(first), jac,
            ref invalid, out _, out _));
        var baseline = problem.EvaluateAtScaled(second);
        Assert.True(model.TryAccelerate(problem, second, baseline, jac,
            ref invalid, out var point, out var trial));
        Assert.True(trial.Merit < baseline.Merit);
        Assert.Equal(trial.Merit, problem.EvaluateAtScaled(point).Merit, 12);
        Assert.Equal(0, invalid);
        Assert.Equal(new double[] { 0, 0 }, problem.VariableVector());
    }

    [Fact]
    public void InvalidAccelerationReturnsOriginalPointAndLeavesDlsInControl()
    {
        var problem = Coupled();
        var model = new CurvatureModel([1, 1]);
        var invalid = 0;
        double[,] jac = { { 1, 0 }, { 0, 1 } };
        problem.SetIndependentValueEvaluator(_ => throw new OptimizationEvaluationException("probe", "invalid ray"));
        for (int i = 0; i <= 3; i++)
        {
            double[] x = [4 - i, 0];
            var evaluation = new OptimizationEvaluation(x, []);
            Assert.False(model.TryAccelerate(problem, x, evaluation, jac,
                ref invalid, out var position, out var trial));
            Assert.Same(x, position);
            Assert.Same(evaluation, trial);
            Assert.Equal(i == 3, model.Exhausted);
        }
        Assert.Equal(12, invalid);
    }

    [Fact]
    public void NonzeroResidualMinimumConvergesWithoutRelaxingTolerance()
    {
        double x = .6, y = .9;
        var problem = new OptimizationProblem { AutoIterations = true };
        problem.AddVariable(new DelegateVariable("x", () => x, v => x = v, -2, 2));
        problem.AddVariable(new DelegateVariable("y", () => y, v => y = v, -2, 2));
        problem.AddOperand(new Operand("radius", 0, 1, () => Math.Sqrt(1 + x * x + .01 * y * y)));
        var result = new DampedLeastSquaresOptimizer().Optimize(problem, 200);
        Assert.NotEqual("MaximumIterations", result.StopReason);
        Assert.InRange(result.FinalMerit, 1, 1 + 1e-10);
        Assert.InRange(Math.Abs(x), 0, 1e-5);
        Assert.InRange(Math.Abs(y), 0, 1e-4);
    }

    private static OptimizationProblem Coupled()
    {
        double x = 0, y = 0;
        var problem = new OptimizationProblem { AutoIterations = true };
        problem.AddVariable(new DelegateVariable("x", () => x, v => x = v, -10, 10));
        problem.AddVariable(new DelegateVariable("y", () => y, v => y = v, -10, 10));
        problem.AddOperand(new Operand("sum", 3, 1, () => x + y));
        problem.AddOperand(new Operand("difference", 0, 1, () => 2 * x - y));
        return problem;
    }
}

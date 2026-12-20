using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class ParallelOptimizerTests
{
    public static IEnumerable<object[]> Solvers => OptimizerCatalog.Names.Select(name => new object[] { name });

    private static IOptimizer Solver(string name) => name == "Greedy Random Perturbation"
        ? new GreedyRandomPerturbationOptimizer(79) : OptimizerCatalog.Create(name);

    private static OptimizationProblem Problem(int dimension, bool flat = false)
    {
        var x = new double[dimension];
        var problem = new OptimizationProblem { AutoIterations = true };
        for (int i = 0; i < dimension; i++)
        {
            var axis = i;
            problem.AddVariable(new DelegateVariable($"x{i}", () => x[axis], v => x[axis] = v, -2, 2, .1));
            problem.AddOperand(new Operand($"target{i}", .375 + .1 * i, 1, () => flat ? 0 : x[axis]));
        }
        return problem;
    }

    [Theory, MemberData(nameof(Solvers))]
    public void IndependentTrialsRespectLimitAndMatchSerialResults(string name)
    {
        foreach (var dimension in new[] { 1, 4 })
        {
            OptimizerResult Run(int cores)
            {
                using var limit = ComputationParallelism.LimitWorkers(cores);
                var problem = Problem(dimension);
                int active = 0;
                using var overlapped = new ManualResetEventSlim();
                var observe = cores > 1 && Environment.ProcessorCount > 1;
                problem.SetIndependentValueEvaluator(vector =>
                {
                    int busy = Interlocked.Increment(ref active);
                    try
                    {
                        Assert.InRange(busy, 1, cores);
                        if (busy > 1) overlapped.Set();
                        // Nelder-Mead includes the initial point in its vertex batch.
                        // The other solvers evaluate the baseline on its own.
                        if (observe && !overlapped.IsSet && (name == "Nelder-Mead" || vector.Any(v => v != 0)))
                            overlapped.Wait(TimeSpan.FromSeconds(2));
                        return vector.ToArray();
                    }
                    finally { Interlocked.Decrement(ref active); }
                });
                var progress = new List<double>();
                problem.MeritProgress = merit =>
                {
                    Assert.Equal(0, Volatile.Read(ref active));
                    progress.Add(merit);
                };
                var result = Solver(name).Optimize(problem, 5);
                if (observe) Assert.True(overlapped.IsSet, $"{name} / {dimension}");
                Assert.True(result.FinalMerit < result.InitialMerit);
                Assert.Equal(result.Iterations + 1, progress.Count);
                Assert.Equal(result.FinalMerit, progress[^1]);
                Assert.Equal(result.BestVariables.ToArray(), problem.VariableVector());
                return result;
            }
            var one = Run(1);
            var two = Run(2);
            Assert.Equal(one.BestVariables.ToArray(), two.BestVariables.ToArray());
            Assert.Equal(one.MeritHistory.ToArray(), two.MeritHistory.ToArray());
            Assert.Equal(one.FunctionEvaluations, two.FunctionEvaluations);
            Assert.Equal(one.StopReason, two.StopReason);
        }
    }

    [Theory, MemberData(nameof(Solvers))]
    public void AutomaticPlateauExitsEarlyAndManualBudgetStillApplies(string name)
    {
        var flat = Problem(2, flat: true);
        var result = Solver(name).Optimize(flat, OptimizationLimits.MaximumIterations);
        Assert.NotEqual("MaximumIterations", result.StopReason);
        Assert.InRange(result.Iterations, 0, 79);
        Assert.Equal(result.InitialMerit, result.FinalMerit);
        var manual = Problem(2);
        manual.AutoIterations = false;
        var capped = Solver(name).Optimize(manual, 1);
        Assert.Equal(1, capped.Iterations);
        Assert.Equal("MaximumIterations", capped.StopReason);
    }

    [Fact]
    public void BoundsSkipRepeatedCandidatesWithoutChangingTheWinner()
    {
        double x = 1;
        var problem = new OptimizationProblem();
        problem.AddVariable(new DelegateVariable("x", () => x, v => x = v, 0, 1, 1));
        problem.AddOperand(new Operand("target", 0, 1, () => x));
        problem.SetIndependentValueEvaluator(v => v.ToArray());
        var result = new CoordinatePatternSearchOptimizer().Optimize(problem, 1);
        Assert.Equal(0, x);
        Assert.Equal(2, result.FunctionEvaluations);
    }

    [Fact]
    public void InvalidSimplexReportsOriginalEvaluationErrorInVertexOrder()
    {
        var problem = Problem(3);
        problem.SetIndependentValueEvaluator(vector => throw new OptimizationEvaluationException(
            vector.All(v => v == 0) ? "initial" : "trial", "invalid ray"));
        var failure = Assert.Throws<OptimizationEvaluationException>(() => new NelderMeadOptimizer().Optimize(problem));
        Assert.Contains("initial", failure.Message);
        Assert.Equal(new double[3], problem.VariableVector());
    }

    [Fact]
    public void CancellationInParallelTrialsLeavesTheLiveVariablesAlone()
    {
        var problem = Problem(4);
        var before = problem.VariableVector();
        using var cancel = new CancellationTokenSource();
        using var scope = ComputationCancellation.Push(cancel.Token);
        problem.SetIndependentValueEvaluator(v =>
        {
            if (v.Any(value => value != 0)) cancel.Cancel();
            cancel.Token.ThrowIfCancellationRequested();
            return v.ToArray();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => new CoordinatePatternSearchOptimizer().Optimize(problem));
        Assert.Equal(before, problem.VariableVector());
    }

    [Fact]
    public void AutoKeepsGoingPastEightyWhenMeritIsStillImproving()
    {
        double x = 0;
        var problem = new OptimizationProblem { AutoIterations = true };
        problem.AddVariable(new DelegateVariable("x", () => x, v => x = v, 0, 300, 1));
        problem.AddOperand(new Operand("target", 210, 1, () => x));
        var result = new CoordinatePatternSearchOptimizer().Optimize(problem, OptimizationLimits.MaximumIterations);
        Assert.Equal(105, result.Iterations);
        Assert.Equal(0, result.FinalMerit);
        Assert.Equal("MeritTolerance", result.StopReason);
    }

    [Fact]
    public void FreshSeedsOnReusedOptimizerAreRecordedAndReplayable()
    {
        var solver = new GreedyRandomPerturbationOptimizer();
        var first = solver.Optimize(Problem(2), 8);
        var seeds = Enumerable.Range(0, 4).Select(_ => solver.Optimize(Problem(2), 8).RandomSeed).ToArray();
        Assert.NotNull(first.RandomSeed);
        Assert.Contains(seeds, seed => seed.HasValue && seed != first.RandomSeed);
        var replay = new GreedyRandomPerturbationOptimizer(first.RandomSeed.Value).Optimize(Problem(2), 8);
        Assert.Equal(first.MeritHistory.ToArray(), replay.MeritHistory.ToArray());
    }

    [Theory, MemberData(nameof(Solvers))]
    public async Task LocalServiceAutoRunsOnCookeAndCancelDoesNotCommit(string name)
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { RadiusVariable = true });
        app.Optimization.SetMeritFunction([new(1, true, "EFFL", 1, 1, 1, 0, 0, 0, 0, 80, 1, 0, 0, "")]);
        var revision = app.Events.Revision;
        var original = app.Prescription.GetSurfaces()[1].Radius;
        var cores = Math.Min(20, Environment.ProcessorCount);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            app.Optimization.RunLocalOptimizationAsync(name, null, cores, _ => cancel.Cancel(), cancel.Token));
        Assert.Equal(revision, app.Events.Revision);
        Assert.Equal(original, app.Prescription.GetSurfaces()[1].Radius);
        var log = new List<double>();
        var result = await app.Optimization.RunLocalOptimizationAsync(name, null, cores, log.Add);
        Assert.True(result.FinalMerit < result.InitialMerit);
        Assert.Equal(result.InitialMerit, log[0]);
        Assert.Equal(result.FinalMerit, log[^1]);
        Assert.Equal(result.Iterations + 1, log.Count);
        Assert.NotEqual("MaximumIterations", result.StopReason);
        Assert.Equal(name == "Greedy Random Perturbation", result.RandomSeed.HasValue);
        Assert.Equal(result.FinalMerit, (await app.Optimization.PreviewLocalOptimizationAsync()).Merit, 8);
    }
}

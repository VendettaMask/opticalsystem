using System.Diagnostics;
using System.Globalization;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

// Shared fixed-accuracy benchmark. Run after warming up and alternate CPU limits.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var repeats = args.Length == 0 ? 3 : int.Parse(args[0]);
var cores = Math.Min(Environment.ProcessorCount, 20);
Console.WriteLine("sample,pattern,run,cores,algorithm,seed,initial,half_evals,half_ms,hit_evals,hit_ms,last_evals,last_ms,last_merit,status");
foreach (var pattern in new[] { "+-+-", "-+-+", "++--" })
foreach (var sample in new[] { "cooke", "tessar" })
{
    for (int run = 0; run <= repeats; run++)
    foreach (var name in OptimizerCatalog.Names)
    foreach (var degree in run % 2 == 1 ? new[] { 1, cores } : new[] { cores, 1 })
    {
        using var scope = ComputationParallelism.LimitWorkers(degree);
        var lens = sample == "cooke" ? Optic.CreateCookeTriplet() : Optic.CreateTessarLens();
        var problem = new OptimizationProblem { AutoIterations = true };
        // Signed 5% change from nominal in each of the first four curvatures.
        for (int i = 1; i <= 4; i++)
        {
            var surface = lens.SurfaceGroup.Items[i];
            var nominal = SurfaceCurvatureParameter.Read(surface);
            var extent = Math.Abs(nominal) * .1;
            SurfaceCurvatureParameter.Write(surface, nominal * (pattern[i - 1] == '+' ? 1.05 : .95));
            problem.AddVariable(new DelegateVariable($"C{i}", () => SurfaceCurvatureParameter.Read(surface),
                v => SurfaceCurvatureParameter.Write(surface, v), nominal - extent, nominal + extent,
                .2 * extent, new UnitRangeScaler(nominal - extent, nominal + extent)));
        }
        var rows = Enumerable.Range(1, 3).Select(f => new MeritOperandDefinition
        {
            Type = "RSCE", Field = f, Wavelength = 0, PupilRings = 3, PupilArms = 6,
            PupilSampling = "hexapolar", Target = 0, Weight = 1, Enabled = true
        }).ToArray();
        foreach (var op in MeritFunctionCatalog.CreateOperands(lens, rows)) problem.AddOperand(op);
        var snapshot = lens.ToSnapshot();
        using var copies = new ThreadLocal<Optic>(() => Optic.FromSnapshot(snapshot));
        problem.SetIndependentValueEvaluator(vector =>
        {
            var copy = copies.Value!;
            for (int j = 0; j < vector.Count; j++)
                SurfaceCurvatureParameter.Write(copy.SurfaceGroup.Items[j + 1], vector[j]);
            return MeritFunctionCatalog.EvaluateOptimizationValues(copy, rows);
        });
        var seed = name == "Greedy Random Perturbation" ? 100 + run : (int?)null;
        IOptimizer solver = seed.HasValue ? new GreedyRandomPerturbationOptimizer(seed.Value) : OptimizerCatalog.Create(name);
        double? initial = null;
        double last = double.NaN;
        long? hit = null;
        double? elapsed = null;
        long? half = null;
        double? halfMs = null;
        var clock = new Stopwatch();
        problem.MeritProgress = merit =>
        {
            initial ??= merit;
            last = merit;
            if (problem.FunctionEvaluationCount <= 96 && merit <= initial * .5 && half == null)
            {
                half = problem.FunctionEvaluationCount;
                halfMs = clock.Elapsed.TotalMilliseconds;
            }
            if (problem.FunctionEvaluationCount <= 96 && merit <= initial * .01 && hit == null)
            {
                hit = problem.FunctionEvaluationCount;
                elapsed = clock.Elapsed.TotalMilliseconds;
            }
            if (problem.FunctionEvaluationCount >= (run == 0 ? 16 : 96)) throw new BudgetReached();
        };
        var status = "budget";
        clock.Start();
        try { status = solver.Optimize(problem, 1000).StopReason; }
        catch (BudgetReached) { }
        catch (Exception e) { status = e.GetBaseException().GetType().Name; Console.Error.WriteLine(e.GetBaseException().Message); }
        clock.Stop();
        if (run > 0)
            Console.WriteLine($"{sample},{pattern},{run},{degree},{name},{seed},{initial:G17},{half},{halfMs:F3},{hit},{elapsed:F3},{problem.FunctionEvaluationCount},{clock.Elapsed.TotalMilliseconds:F3},{last:G17},{status}");
    }
}
sealed class BudgetReached : Exception { }

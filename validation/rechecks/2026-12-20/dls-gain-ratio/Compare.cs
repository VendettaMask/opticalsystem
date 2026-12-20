using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Services;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var run = int.Parse(args[0]);
var budget = args.Length > 1 ? int.Parse(args[1]) : 96;
var parallel = Math.Min(Environment.ProcessorCount, 20);
Console.WriteLine("version,run,sample,pattern,cores,initial,half_evals,half_ms,hit_evals,hit_ms,evals,elapsed_ms,accepted_at,merit,dense_merit,reason,c1,c2,c3,c4");
var patterns = args.Length > 3 && args[3] == "holdout"
    ? new[] { "+--+", "--++" }
    : new[] { "+-+-", "-+-+", "++--" };
foreach (var pattern in patterns)
foreach (var sample in new[] { "cooke", "tessar" })
foreach (var degree in run % 2 == 1 ? new[] { 1, parallel } : new[] { parallel, 1 })
{
    // Warm both degrees before the first timed run in each process.
    if (pattern == patterns[0] && sample == "cooke") Measure(16, false);
    Measure(budget, true);

    void Measure(int limit, bool report)
    {
        using var workers = ComputationParallelism.LimitWorkers(degree);
        var lens = sample == "cooke" ? Optic.CreateCookeTriplet() : Optic.CreateTessarLens();
        var problem = new OptimizationProblem { AutoIterations = true };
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
        static void Apply(Optic target, IReadOnlyList<double> vector)
        {
            for (int j = 0; j < vector.Count; j++)
                SurfaceCurvatureParameter.Write(target.SurfaceGroup.Items[j+1], vector[j]);
        }
        static double Merit(double[] values) => values.Sum(v => { double r = Math.Sqrt(1.0 / 3) * v; return r * r; });
        var evaluated = new ConcurrentDictionary<double, double[]>();
        int calls = 0;
        problem.SetIndependentValueEvaluator(vector =>
        {
            if (Interlocked.Increment(ref calls) > limit) throw new BudgetReached();
            var copy = copies.Value!;
            Apply(copy, vector);
            var values = MeritFunctionCatalog.EvaluateOptimizationValues(copy, rows);
            evaluated.TryAdd(Merit(values), vector.ToArray());
            return values;
        });
        double initial = double.NaN, last = double.PositiveInfinity;
        int? hit = null, half = null;
        int accepted = 0;
        double? elapsed = null, halfMs = null;
        double[] winner = [];
        var clock = new Stopwatch();
        problem.MeritProgress = merit =>
        {
            if (double.IsNaN(initial)) initial = merit;
            if (merit < last) { last = merit; accepted = calls; winner = evaluated[merit]; }
            if (merit <= initial * .5 && half == null) { half = calls; halfMs = clock.Elapsed.TotalMilliseconds; }
            if (merit <= initial * .01 && hit == null) { hit = calls; elapsed = clock.Elapsed.TotalMilliseconds; }
            if (calls >= limit) throw new BudgetReached();
        };
        string reason = "budget";
        var solver = new DampedLeastSquaresOptimizer();
        clock.Start();
        try { reason = solver.Optimize(problem, 1000).StopReason; }
        catch (BudgetReached) { }
        clock.Stop();
        if (!report) return;
        var check = Optic.FromSnapshot(snapshot);
        Apply(check, winner);
        var verify = Merit(MeritFunctionCatalog.EvaluateOptimizationValues(check, rows));
        if (Math.Abs(last - verify) > 1e-12 * (1 + last)) throw new Exception("Retained prescription mismatch.");
        foreach (var row in rows) row.PupilRings = 6;
        var dense = Merit(MeritFunctionCatalog.EvaluateOptimizationValues(check, rows));
        Console.WriteLine($"{args[2]},{run},{sample},{pattern},{degree},{initial:G17},{half},{halfMs:F3},{hit},{elapsed:F3},{Math.Min(calls,limit)},{clock.Elapsed.TotalMilliseconds:F3},{accepted},{last:G17},{dense:G17},{reason},{string.Join(',',winner.Select(v => v.ToString("G17")))}");
    }
}
sealed class BudgetReached : Exception { }

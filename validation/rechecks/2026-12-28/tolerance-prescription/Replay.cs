using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var (repo, inputs, output, workers) = (args[0], args[1], args[2], int.Parse(args[3]));
var bin = repo + "/src/OpticalSystemDesign.App/bin/Release/net10.0";
AssemblyLoadContext.Default.Resolving += (c, a) => File.Exists(bin + "/" + a.Name + ".dll")
    ? c.LoadFromAssemblyPath(Path.GetFullPath(bin + "/" + a.Name + ".dll")) : null;
var original = File.ReadAllText(repo + "/src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx");
var build = typeof(WorkbenchRuntime).GetMethod("BuildConfiguredTolerancingWorker", BindingFlags.Instance | BindingFlags.NonPublic)!;
var replay = typeof(MonteCarlo).GetMethod("EvaluateSampledTrial", BindingFlags.Static | BindingFlags.NonPublic)!;
if (args.Length > 5 && bool.Parse(args[5]))
{
    var lens = original[..original.IndexOf("TOL COMP", StringComparison.Ordinal)] +
        "TOL COMP 5 0 -0.5 0.5 0 0 0 0 0\nTOL TTHI 5 5 -0.2 0.2 0 0 0 0 0\n";
    var file = $"{output}/focus.zmx";
    File.WriteAllText(file, lens);
    using var session = WorkbenchApplication.Create("blank", bin + "/NoUserCatalogs", bin + "/LensLibrary");
    await session.Documents.OpenAsync(file);
    var table = session.Tolerancing.GetImportedOperands();
    var rt = new WorkbenchRuntime(new ZemaxZmxImporter().Import(lens), null, null);
    var snap = rt.CurrentOptic.ToSnapshot();
    var measurements = File.ReadLines($"{inputs}/axial.csv").Select(s => s.Split(',').Select(double.Parse).ToArray()).ToArray();
    if (measurements.Length != 2000 || table.Count != 2) throw new InvalidDataException();
    var rows = new string[measurements.Length];
    var error = new double[rows.Length];
    var rms = new double[rows.Length];
    Parallel.For(0, rows.Length, new ParallelOptions { MaxDegreeOfParallelism = workers }, i =>
    {
        using var scope = ComputationParallelism.SuppressNestedParallelism();
        var optic = Optic.FromSnapshot(snap);
        var study = (Tolerancing)build.Invoke(rt, [optic, table, ToleranceCriterion.RmsSpotRadius, null,
            ToleranceCompensationAlgorithm.DampedLeastSquares, null, null])!;
        var input = measurements[i][2] * 10;
        var shift = input - optic.SurfaceGroup.Items[5].Thickness;
        var random = new Inputs(shift / table[1].Maximum, table[1]);
        var sample = (TolerancingTrialResult)replay.Invoke(null, [optic, study, i, random, 1, CancellationToken.None])!;
        if (!sample.IsValid || random.Remaining != 0) throw new InvalidDataException($"Invalid sample {i + 1}");
        var gap = sample.Compensators!.Single().Value;
        error[i] = Math.Abs(gap - measurements[i][1] * 10) * 1000;
        rms[i] = Math.Abs(sample.CompensatedCriterion * 1000 - measurements[i][0] * 10000);
        rows[i] = $"{i+1},{input:R},{measurements[i][1]*10:R},{gap:R},{error[i]:R},{rms[i]:R}";
    });
    File.WriteAllLines($"{output}/axial-comparison.csv",
        new[] { "trial,Start_mm,Zemax_mm,Local_mm,GapAbsDiff_um,RmsAbsDiff_um" }.Concat(rows));
    Console.WriteLine($"Axial n={rows.Length}, MAE_um={error.Average():G8}, max_um={error.Max():G8}, RMS max_um={rms.Max():G8}");
    if (error.Any(e => !double.IsFinite(e) || e >= .01) || rms.Any(e => !double.IsFinite(e) || e >= .0001))
        throw new InvalidDataException("Axial compensation regression. Check axial-comparison.csv.");
    return;
}
foreach (var (name, stat) in new[] { ("uniform", "1 0"), ("normal3", "0 3"), ("parabolic", "2 0"), ("skewed", "3 0") })
{
    bool custom = name == "skewed";
    if (!custom && args.Length > 4 && bool.Parse(args[4])) continue;
    int count = custom ? 2000 : 1000;
    if (custom) File.WriteAllText($"{output}/skewed.udd", "0 0\n0.5 1\n0.75 2\n1 4\n");
    var lens = original[..original.IndexOf("TOL COMP", StringComparison.Ordinal)] +
        $"TOL STAT {stat} 0 0 0 0 0 0 0\n" + (custom ? "TCMM skewed.udd\n" : "") +
        "TOL TETY 5 5 -1.04248402 1.04248402 0 0 0 0 0\n";
    var file = $"{output}/{name}.zmx";
    File.WriteAllText(file, lens);
    using var app = WorkbenchApplication.Create("blank", bin + "/NoUserCatalogs", bin + "/LensLibrary");
    await app.Documents.OpenAsync(file, CancellationToken.None);
    var table = app.Tolerancing.GetImportedOperands();
    var resolve = app.Tolerancing.GetType().GetMethod("ResolveControlRows", BindingFlags.Static | BindingFlags.NonPublic)!;
    var resolved = (IReadOnlyList<ToleranceOperandDto>)resolve.Invoke(null, [table])!;
    var row = resolved.Single();
    if ((int)row.Distribution != stat[0] - '0' || (name == "normal3" && row.NormalSigmaSpan != 3))
        throw new InvalidDataException("STAT did not resolve.");
    var native = File.ReadLines($"{inputs}/{name}.csv").Select(s => s.Split(',').Select(double.Parse).ToArray()).ToArray();
    if (native.Length != count || native.Any(r => r.Length != 2)) throw new InvalidDataException();
    var runtime = new WorkbenchRuntime(new ZemaxZmxImporter().Import(lens), null, null);
    var snapshot = runtime.CurrentOptic.ToSnapshot();
    var local = new double[native.Length];
    Parallel.For(0, local.Length, new ParallelOptions { MaxDegreeOfParallelism = workers }, i =>
    {
        using var scope = ComputationParallelism.SuppressNestedParallelism();
        var optic = Optic.FromSnapshot(snapshot);
        var study = (Tolerancing)build.Invoke(runtime, [optic, resolved, ToleranceCriterion.RmsSpotRadius, null,
            ToleranceCompensationAlgorithm.DampedLeastSquares, null, null])!;
        var stream = new Inputs(native[i][1] / row.Maximum, row);
        var trial = (TolerancingTrialResult)replay.Invoke(null, [optic, study, i, stream, 0, CancellationToken.None])!;
        if (!trial.IsValid || stream.Remaining != 0) throw new InvalidDataException($"Invalid sample {i + 1}");
        local[i] = trial.CompensatedCriterion * 1000;
    });
    var reference = native.Select(r => r[0] * 10000).ToArray();
    var errors = reference.Zip(local, (z, y) => Math.Abs(z - y)).ToArray();
    var different = reference.Zip(local, (z, y) => (z <= 16) != (y <= 16)).Count(v => v);
    var independent = await app.Tolerancing.RunAsync(new(1, 0, 0, count, 20261227, 0, table,
        YieldLimit: .016, MaxDegreeOfParallelism: workers, Mode: ToleranceAnalysisMode.SkipSensitivity));
    var free = independent.TrialRows.Select(r => r.CriterionValue!.Value * 1000).ToArray();
    if (free.Length != count || free.Any(x => !double.IsFinite(x))) throw new InvalidDataException();
    File.WriteAllLines($"{output}/{name}.csv", new[] { "trial,TETY_deg,Zemax_um,Replay_um,AbsDiff_um,Independent_um" }
        .Concat(local.Select((y, i) => $"{i + 1},{native[i][1]:R},{reference[i]:R},{y:R},{errors[i]:R},{free[i]:R}")));
    Console.WriteLine($"{name}  n={local.Length}  pass16={reference.Count(x => x <= 16)}/{local.Count(x => x <= 16)}  disagreements={different}  MAE_um={errors.Average():G8}  max_um={errors.Max():G8}  independentPass16={free.Count(x => x <= 16)}  mean_um={reference.Average():G9}/{free.Average():G9}");
    if (different != 0 || errors.Max() > .001) throw new InvalidDataException(name);
}

// Only the recorded input enters the random stream. Consume all draws for one TETY or TTHI.
sealed class Inputs : Random
{
    private readonly Queue<double> _values = new();
    public int Remaining => _values.Count;
    public override double NextDouble() => _values.Dequeue();
    public Inputs(double x, ToleranceOperandDto row)
    {
        if (!double.IsFinite(x) || Math.Abs(x) >= 1) throw new InvalidDataException("Angle out of bounds");
        if (row.Distribution == ToleranceDistribution.Normal)
        {
            _values.Enqueue(Math.Exp(-.5 * row.NormalSigmaSpan * row.NormalSigmaSpan));
            _values.Enqueue(Math.Acos(x) / (2 * Math.PI));
        }
        else if (row.Distribution == ToleranceDistribution.UserDefined)
        {
            // Trapezoid areas for skewed.udd have ratio 2:3:6.
            double p = (1 + x) / 2;
            _values.Enqueue((p < .5 ? 4 * p : p < .75 ? 2 + 12 * (p - .5) : 5 + 24 * (p - .75)) / 11);
        }
        else _values.Enqueue(.5 + .5 * (row.Distribution == ToleranceDistribution.Parabolic ? x * x * x : x));
    }
}

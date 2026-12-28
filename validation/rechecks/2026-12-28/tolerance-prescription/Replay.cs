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
foreach (var (name, stat) in new[] { ("uniform", "1 0"), ("normal3", "0 3"), ("parabolic", "2 0") })
{
    var lens = original[..original.IndexOf("TOL COMP", StringComparison.Ordinal)] +
        $"TOL STAT {stat} 0 0 0 0 0 0 0\nTOL TETY 5 5 -1.04248402 1.04248402 0 0 0 0 0\n";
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
    if (native.Length != 1000 || native.Any(r => r.Length != 2)) throw new InvalidDataException();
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
    var independent = await app.Tolerancing.RunAsync(new(1, 0, 0, 1000, 20261227, 0, table,
        YieldLimit: .016, MaxDegreeOfParallelism: workers, Mode: ToleranceAnalysisMode.SkipSensitivity));
    var free = independent.TrialRows.Select(r => r.CriterionValue!.Value * 1000).ToArray();
    if (free.Length != 1000 || free.Any(x => !double.IsFinite(x))) throw new InvalidDataException();
    File.WriteAllLines($"{output}/{name}.csv", new[] { "trial,TETY_deg,Zemax_um,Replay_um,AbsDiff_um,Independent_um" }
        .Concat(local.Select((y, i) => $"{i + 1},{native[i][1]:R},{reference[i]:R},{y:R},{errors[i]:R},{free[i]:R}")));
    Console.WriteLine($"{name}  n={local.Length}  pass16={reference.Count(x => x <= 16)}/{local.Count(x => x <= 16)}  disagreements={different}  MAE_um={errors.Average():G8}  max_um={errors.Max():G8}  independentPass16={free.Count(x => x <= 16)}  mean_um={reference.Average():G9}/{free.Average():G9}");
    if (different != 0 || errors.Max() > .001) throw new InvalidDataException(name);
}

// Only the recorded input angle enters the random stream. Consume all draws for one TETY.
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
        else _values.Enqueue(.5 + .5 * (row.Distribution == ToleranceDistribution.Parabolic ? x * x * x : x));
    }
}

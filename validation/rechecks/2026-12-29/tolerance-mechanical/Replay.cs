using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var (repo, data, output) = (args[0], args[1], args[2]);
var bin = repo + "/src/OpticalSystemDesign.App/bin/Release/net10.0";
AssemblyLoadContext.Default.Resolving += (c, a) => File.Exists(bin + "/" + a.Name + ".dll")
    ? c.LoadFromAssemblyPath(Path.GetFullPath(bin + "/" + a.Name + ".dll")) : null;
var source = File.ReadAllText(repo + "/src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx");
var prefix = source[..source.IndexOf("TOL COMP", StringComparison.Ordinal)];
var build = typeof(WorkbenchRuntime).GetMethod("BuildConfiguredTolerancingWorker", BindingFlags.Instance | BindingFlags.NonPublic)!;
var replay = typeof(MonteCarlo).GetMethod("EvaluateSampledTrial", BindingFlags.Static | BindingFlags.NonPublic)!;
var checks = new List<string> { "Case,Code,NominalDiff_um,ZemaxMinus_um,ReleaseMinus_um,MinusDiff_um,ZemaxPlus_um,ReleasePlus_um,PlusDiff_um" };
var stress = new List<string> { checks[0] };
var front = new List<string> { checks[0] };
var profiles = new List<string> { "Case,NativeValid,ReleaseValid,NonzeroDrawsOf12,BreakCountIn2Files,ReleaseMessage" };
var samples = new List<string> { "Case,Trial,Zemax_um,Release_um,AbsDiff_um" };
double maxEndpoint = 0, maxSample = 0, maxFront = 0;
int matched = 0, passed = 0;
foreach (var mode in new[] { "profiles", "front", "stress", "endpoints", "samples" })
{
    var inputs = File.ReadLines($"{data}/native-{mode}.csv").Skip(1).Select(l => l.Split(',')).ToArray();
    foreach (var group in inputs.GroupBy(r => r[0]))
    {
        var head = group.First();
        var lens = prefix;
        if (head[1] == "X") lens = lens.Replace("XFLN 0 0 0 0", "XFLN 0 1 2 3").Replace("YFLN 0 1 2 3", "YFLN 0 0 0 0");
        if (mode == "profiles") lens = PivotPrescription(prefix, group.Key.Split('-')[0]);
        else if (mode == "stress") lens = StressPrescription(prefix, head);
        else if (head[2] == "1")
        {
            lens = Regex.Replace(lens, @"(?m)^(SURF |  SSID )([56])(?=\r?$)", m => m.Groups[1].Value + (int.Parse(m.Groups[2].Value) + 1));
            lens = lens.Insert(lens.IndexOf("SURF 6", StringComparison.Ordinal),
                "SURF 5\n  SSID 5\n  TYPE COORDBRK\n  CURV 0\n  DISZ 0\n" +
                string.Concat(Enumerable.Range(1, 6).Select(i => $"  PARM {i} 0\n")));
        }
        lens += head[3].Replace('|', '\n') + "\n";
        if (mode is "stress" or "profiles") lens = lens.ReplaceLineEndings("\r\n");
        var file = $"{output}/{mode}-{group.Key}.zmx";
        File.WriteAllText(file, lens, Encoding.Unicode);
        if ((mode is "stress" or "profiles") && Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))) != head[10])
            throw new InvalidDataException(group.Key + " differs from the native prescription.");
        using var app = WorkbenchApplication.Create("blank", bin + "/NoUserCatalogs", bin + "/LensLibrary");
        await app.Documents.OpenAsync(file);
        var rows = app.Tolerancing.GetImportedOperands();
        var val = app.Tolerancing.ValidateOperands(rows);
        if (mode == "profiles")
        {
            // Never use binary endpoint values when the corresponding text report
            // explicitly marks the roll surface as invalid.
            bool valid = head[7] == "1";
            if (rows.Count != 1 || !rows[0].Enabled || val.IsValid != valid ||
                head[8] != (valid ? "12" : "0") || head[9] != (valid ? "4" : "0") ||
                (!valid && (!head[11].StartsWith("无效 ") || !val.Messages.Any(m => m.Contains("滚转支点")))))
                throw new InvalidDataException(group.Key + " pivot validation disagrees with the native report.");
            profiles.Add($"{group.Key},{valid},{val.IsValid},{head[8]},{head[9]},{string.Join(" / ",val.Messages)}");
            continue;
        }
        if (!val.IsValid || rows.Any(r => !r.Enabled) || rows.Count != head[3].Split('|').Length)
            throw new InvalidDataException(group.Key + " " + string.Join("/", val.Messages));
        var resolve = app.Tolerancing.GetType().GetMethod("ResolveControlRows", BindingFlags.Static | BindingFlags.NonPublic)!;
        var active = (IReadOnlyList<ToleranceOperandDto>)resolve.Invoke(null, [rows])!;
        var rt = new WorkbenchRuntime(new ZemaxZmxImporter().Import(lens), null, null);
        Tolerancing Study(Optic optic) => (Tolerancing)build.Invoke(rt, [optic, active, ToleranceCriterion.RmsSpotRadius,
            null, ToleranceCompensationAlgorithm.DampedLeastSquares, null, null])!;
        if (mode != "samples")
        {
            var sa = new SensitivityAnalysis(rt.CurrentOptic, Study(rt.CurrentOptic));
            var nom = sa.EvaluateNominal(0, default).Criterion;
            var result = sa.Run(0).Single();
            double low = (result.NegativeCriterion - nom) * 1000, high = (result.PositiveCriterion - nom) * 1000;
            double nominalDiff = nom * 1000 - double.Parse(head[4]) * 10000;
            double zl = double.Parse(head[5]) * 10000, zh = double.Parse(head[6]) * 10000;
            var outputRows = mode switch { "front" => front, "stress" => stress, _ => checks };
            outputRows.Add($"{group.Key},{result.Perturbation.Split(' ')[0]},{nominalDiff:R},{zl:R},{low:R},{low-zl:R},{zh:R},{high:R},{high-zh:R}");
            var error = Math.Max(Math.Abs(low - zl), Math.Max(Math.Abs(high - zh), Math.Abs(nominalDiff)));
            if (mode == "front") maxFront = Math.Max(maxFront, error);
            else maxEndpoint = Math.Max(maxEndpoint, error);
            continue;
        }
        var snapshot = rt.CurrentOptic.ToSnapshot();
        foreach (var row in group)
        {
            var input = new Draws();
            for (var k = 0; k < active.Count; k++)
            {
                var op = active[k];
                var scale = op.Kind is ToleranceOperandKind.Radius or ToleranceOperandKind.SurfaceRadialDecenter
                    or ToleranceOperandKind.ElementRadialDecenter or ToleranceOperandKind.RollRunoutRadial ? 10 : 1;
                input.Normal(double.Parse(row[5+k]) * scale / op.Maximum);
                if (op.Kind.IsRadial()) input.Angle(double.Parse(row[7]));
            }
            var optic = Optic.FromSnapshot(snapshot);
            var trial = (TolerancingTrialResult)replay.Invoke(null, [optic, Study(optic), int.Parse(row[4]) - 1, input, 0, CancellationToken.None])!;
            if (!trial.IsValid || !input.Empty) throw new InvalidDataException(group.Key);
            var value = trial.CompensatedCriterion * 1000;
            var reference = double.Parse(row[8]) * 10000;
            var diff = Math.Abs(reference - value);
            samples.Add($"{group.Key},{row[4]},{reference:R},{value:R},{diff:R}");
            maxSample = Math.Max(maxSample, diff);
            if (group.Key == "mixed")
            {
                if ((value <= 13.6) == (reference <= 13.6)) matched++;
                if (value <= 13.6) passed++;
            }
        }
    }
    if (mode == "profiles") File.WriteAllLines(output + "/profiles.csv", profiles);
    else if (mode == "front") File.WriteAllLines(output + "/front.csv", front);
    else if (mode == "stress") File.WriteAllLines(output + "/stress.csv", stress);
    else if (mode == "endpoints") File.WriteAllLines(output + "/endpoints.csv", checks);
    else File.WriteAllLines(output + "/samples.csv", samples);
}
Console.WriteLine($"Cases={checks.Count-1} plus {stress.Count-1} stress. Max endpoint/nominal error={maxEndpoint:G8} um. Samples={samples.Count-1} max error={maxSample:G8} um. Mixed pass={passed}, matched={matched}.");
Console.WriteLine($"Independent coordinate-break models={front.Count-1}, max difference {maxFront:G8} um.");
Console.WriteLine($"Pivot validation matched {profiles.Count - 1} native reports.");
if (profiles.Count != 25 || checks.Count != 44 || stress.Count != 16 || front.Count != 13 || samples.Count != 269 || matched != 200 || passed != 151
    || !(maxEndpoint < .0001 && maxSample < .0001 && maxFront < .0001))
    throw new InvalidDataException("Review individual comparisons.");

static string PivotPrescription(string source, string variant)
{
    var lens = source.ReplaceLineEndings("\n");
    int start = lens.IndexOf("SURF 2\n", StringComparison.Ordinal);
    int end = lens.IndexOf("SURF 3\n", StringComparison.Ordinal);
    var face = lens[start..end];
    var replacement = variant switch
    {
        "sphere" => face,
        "cone" => face.Replace("  HIDE", "  CONI -0.05\n  HIDE"),
        "asph" => face.Replace("TYPE STANDARD", "TYPE EVENASPH\n  PARM 2 0.0002"),
        "toric" => face.Replace("TYPE STANDARD", "TYPE TOROIDAL\n  PARM 1 -3.2"),
        "cylY" => face.Replace("TYPE STANDARD", "TYPE TOROIDAL\n  PARM 1 0"),
        "cylX" => Regex.Replace(face.Replace("TYPE STANDARD", "TYPE TOROIDAL\n  PARM 1 -3.2"), "CURV [^ ]+", "CURV 0"),
        _ => throw new InvalidDataException(variant)
    };
    return lens[..start] + replacement + lens[end..];
}

static string StressPrescription(string source, string[] row)
{
    var lens = source.ReplaceLineEndings("\n");
    if (row[1] == "XY") lens = lens.Replace("XFLN 0 0 0 0", "XFLN 0 0.5 1 1.5");
    if (row[9] != "0")
    {
        lens = lens.Replace("ENPD 1.25", "FLOA");
        lens = new Regex("DIAM 0[.]69999999999999996").Replace(lens, $"DIAM {row[9]}", 1);
    }
    if (row[7] != "0")
    {
        int at = lens.IndexOf($"SURF {row[7]}\n", StringComparison.Ordinal);
        lens = lens[..at] + new Regex("TYPE STANDARD").Replace(lens[at..], $"TYPE TOROIDAL\n  PARM 1 {row[8]}", 1);
    }
    if (int.Parse(row[2]) is > 0 and var position)
    {
        lens = Regex.Replace(lens, @"(?m)^(SURF |  SSID )(\d+)$", match =>
        {
            int n = int.Parse(match.Groups[2].Value);
            return match.Groups[1].Value + (n >= position ? n + 1 : n);
        });
        var parameters = row[7] == "0" ? "0.012 0.005 0.2 0.3 0.1 0" : "0 0 0 0 0 0";
        lens = lens.Insert(lens.IndexOf($"SURF {position + 1}\n", StringComparison.Ordinal),
            $"SURF {position}\n  SSID {position}\n  TYPE COORDBRK\n  CURV 0\n  DISZ 0\n" +
            string.Concat(parameters.Split(' ').Select((p,i) => $"  PARM {i+1} {p}\n")));
    }
    return lens;
}

sealed class Draws : Random
{
    private readonly Queue<double> draws = new();
    public bool Empty => draws.Count == 0;
    public void Normal(double normalized)
    {
        if (!double.IsFinite(normalized) || Math.Abs(normalized) >= 1) throw new ArgumentOutOfRangeException(nameof(normalized));
        draws.Enqueue(Math.Exp(-2));
        draws.Enqueue(Math.Acos(normalized) / Math.Tau);
    }
    public void Angle(double radians) => draws.Enqueue(radians / Math.Tau);
    public override double NextDouble() => draws.Dequeue();
}

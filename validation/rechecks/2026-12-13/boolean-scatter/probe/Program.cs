using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;

string root = Path.GetFullPath("../../../../");
var assets= Path.Combine(root, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
var native=JsonDocument.Parse(File.ReadAllBytes("sobol-native.json"));
var names=args.Skip(1).ToArray();
TestVariant.Enabled = args[0]!="baseline";
TestVariant.Stratified = args[0]=="stratified";
foreach (var name in names)
{
    var file=native.RootElement.GetProperty("cases").GetProperty(name).GetProperty("name").GetString()!;
    var read=ZemaxNonSequentialReader.Read(Path.Combine(assets,file));
    if (!read.CanApply) { Console.WriteLine("unsupported "+file); continue; }
    var doc=read.Document!;
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly));
    var detectors = result.Detectors.Select(d=>new {
        d.DetectorName,d.PixelsX,d.PixelsY,d.TotalPowerWatts,grid=Enumerable.Range(0,d.PixelsX*d.PixelsY)
        .Select(i=>d.PowerByWavelength.Values.Sum(arr=>arr[i])).ToArray()
    });
    File.WriteAllBytes($"probe/{name}-{args[0]}.json", JsonSerializer.SerializeToUtf8Bytes(new {file,
        rays=NonSequentialDocumentTracer.SourceRayCount(doc),result.TotalBranchCount,result.EnergyBalance,detectors}));
    Console.WriteLine($"{file} {watch.Elapsed.TotalSeconds:F3}s {result.TotalBranchCount} {result.EnergyBalance.DetectorPowerWatts}");
}

internal static class TestVariant
{
    internal static bool Enabled;
    internal static bool Stratified;
}

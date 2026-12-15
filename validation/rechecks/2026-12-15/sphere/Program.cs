using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

var input = "../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Integrating Sphere.zmx";
var scene = ZemaxNonSequentialReader.Read(input).OpenDocument();
var sphere = scene.Objects[1];
var frame = sphere.LocalCoordinateSystem;
var replacement = sphere with { LocalCoordinateSystem = frame with { Origin = frame.Origin + new Vector3D(.01,0,0) } };
var save = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".staropt");
var data = new Dictionary<string, object>();
string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
data["input"] = Digest(File.ReadAllBytes(input));
data["core"] = Digest(File.ReadAllBytes(typeof(NonSequentialDocument).Assembly.Location));
string Trace(string key, NonSequentialDocument doc)
{
    var capture = new Capture();
    var request = new NonSequentialDocumentTraceRequest(OutputMode:NonSequentialTraceOutputMode.SummaryOnly) { Progress = capture };
    var count = NonSequentialDocumentTracer.SourceRayCount(doc, request);
    var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, request, capture);
    if (capture.Progress is not { IsCompleted: true } p || p.LaunchedRays != count || count != 1_000_000 ||
        p.Segments != result.TotalSegmentCount || result.TotalBranchCount != capture.Totals.Values.Sum())
        throw new InvalidDataException("Incomplete trace");
    var detectors = result.Detectors.Select(d => new { d.PixelsX, d.PixelsY, d.TotalPowerWatts,
        hits = d.HitCountByWavelength?.Values.Sum(bin => bin.Sum()),
        gridSha256 = Digest(JsonSerializer.SerializeToUtf8Bytes(d.PowerByWavelength.OrderBy(b => b.Key))),
        hitSha256 = Digest(JsonSerializer.SerializeToUtf8Bytes(d.HitCountByWavelength?.OrderBy(b => b.Key))) }).ToArray();
    var report = new { x = doc.Objects.Select(o => o.LocalCoordinateSystem.Origin.X).ToArray(), p.LaunchedRays,
        result.TotalSegmentCount, result.TotalBranchCount, capture.Totals, result.EnergyBalance, detectors };
    Console.WriteLine(key + " " + JsonSerializer.Serialize(report));
    data[key] = report;
    return Digest(JsonSerializer.SerializeToUtf8Bytes(report));
}
Trace("original", scene);
var separate = scene.Clone();
scene.ReplaceWithCoincidentSheets(replacement);
var edited = Trace("translated", scene);
try
{
    await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), save);
    var reopened = (await StarOptProjectStore.LoadAsync(save)).NonSequentialDocument!;
    if (Trace("reopened", reopened) != edited) throw new InvalidDataException("Reopened trace differs");
}
finally { File.Delete(save); }
separate.Replace(sphere.Id, replacement);
Trace("separate", separate);
File.WriteAllText(args.FirstOrDefault() ?? "replay.json", JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));

sealed class Capture : INonSequentialTraceSink, IProgress<NonSequentialTraceProgress>
{
    public NonSequentialTraceProgress? Progress;
    public Dictionary<NonSequentialTerminationReason, long> Totals = new();
    public void Report(NonSequentialTraceProgress value) => Progress = value;
    public void OnBranch(NonSequentialRayBranch branch) =>
        Totals[branch.TerminationReason] = Totals.GetValueOrDefault(branch.TerminationReason) + 1;
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

var root = Path.GetFullPath("../../../..");
var materials = Optic.CreateBlank().Materials;
var tracer = new NonSequentialDocumentTracer();
var request = new NonSequentialDocumentTraceRequest(OutputMode: NonSequentialTraceOutputMode.SummaryOnly);
var report = new Dictionary<string, object> { ["coreSha256"] = Hash(typeof(Optic).Assembly.Location) };
static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
static NonSequentialObjectDefinition Source(double power, int rays) =>
    NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
    {
        Parameters = new SourceRayParameters(PowerWatts: power, AnalysisRayCount: rays)
    };
object HitTest(int rays, bool unequal)
{
    var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
    {
        LocalCoordinateSystem = new(new(0, 0, 2)),
        Parameters = new DetectorRectangleParameters(2, 2, 1, 1)
    };
    double faint = Math.ScaleB(1.0, -55) * rays;
    var scene = new NonSequentialDocument("control", [new("green", 550, 1, true)],
        unequal ? [Source(1, 1), Source(faint, rays), detector] : [Source(1, rays), detector],
        traceSettings: new(MaximumTotalSourceRays: rays + 1));
    var collector = new NonSequentialDetectorCollector(scene);
    var trace = tracer.Trace(scene, materials, request, collector);
    var frame = trace.Detectors.Single();
    var replay = collector.Snapshot().Single();
    var expected = unequal ? 1 + faint : 1;
    if (frame.TotalPowerWatts != replay.TotalPowerWatts || trace.EnergyBalance.DetectorPowerWatts != expected)
        throw new InvalidOperationException("Energy mismatch");
    return new { rays, unequal, expected, trace.EnergyBalance.DetectorPowerWatts, frame.TotalPowerWatts,
        spatial = frame.PowerByWavelength[1][0], angular = frame.AngularPowerByWavelength![1][0],
        moments = replay.MomentsByWavelength![1].PowerWatts, delta = frame.TotalPowerWatts - expected };
}
report["controls"] = new[] { HitTest(100000, false), HitTest(100000, true) };
object ConeControl(double angle, bool sobol)
{
    var point = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourcePoint) with
    {
        Parameters = new SourcePointParameters(1, 1, angle, 8, 8) { Physics = new() { UseSobolSampling = sobol } }
    };
    var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
    {
        LocalCoordinateSystem = new(new(0, 0, 5)),
        Parameters = new DetectorRectangleParameters(10, 10, 10, 10)
    };
    var scene = new NonSequentialDocument("angle", [new("green", 550, 1, true)], [point, detector]);
    var trace = tracer.Trace(scene, materials);
    var sample = trace.Branches.Select(branch => branch.Segments.Single().End).ToArray();
    var random = new Random(1);
    double[] coordinates = [.5, .25, .75, .375, .875, .125, .625, .3125];
    var residuals = new List<double>();
    for (var index = 0; index < sample.Length; index++)
    {
        var position = sample[index];
        var radial = Math.Sqrt(position.X * position.X + position.Y * position.Y);
        var uniform = sobol ? coordinates[index] : random.NextDouble();
        if (!sobol) random.NextDouble();
        var measured = Math.Atan2(radial, 5);
        var ratio = angle == 0 ? 0 : Math.Sin(measured / 2) / Math.Sin(angle * Math.PI / 360);
        residuals.Add(Math.Abs(angle == 0 ? measured : ratio * ratio - uniform));
    }
    return new { angle, sobol, onAxis = sample.Count(point => point.X == 0 && point.Y == 0),
        maximumCdfError = residuals.Max(), hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            sample.Select(point => new[] { point.X, point.Y, point.Z })))) };
}
report["cones"] = new[] { 0, 1e-7, .0001, .1, 10.0, 30.0 }
    .SelectMany(angle => new[] { ConeControl(angle, true), ConeControl(angle, false) }).ToArray();
var footprints = new List<object>();
var runs = new List<object>();
foreach (var number in args.Skip(1).Select(int.Parse))
{
    var audit = Path.GetFullPath("../../2026-12-13/nsc-audit");
    using var stream = File.OpenRead(Path.Combine(audit, $"native-{number}.json.gz"));
    using var compressed = new GZipStream(stream, CompressionMode.Decompress);
    using var capture = JsonDocument.Parse(compressed);
    var native = capture.RootElement;
    var path = Path.Combine(root, "src/OpticalSystemDesign.App/Assets/NonSequentialExamples", native.GetProperty("file").GetString()!);
    var sourceHash = Hash(path);
    if (!sourceHash.Equals(native.GetProperty("sha").GetString(), StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("Source hash");
    var doc = ZemaxNonSequentialReader.Read(path).OpenDocument();
    var original = native.GetProperty("original");
    var expected = original.GetProperty("analysis").GetInt64();
    if (!original.GetProperty("success").GetBoolean() || original.GetProperty("dead").GetDouble() != 0 ||
        original.GetProperty("ignoreErrors").GetBoolean() || NonSequentialDocumentTracer.SourceRayCount(doc, request) != expected)
        throw new InvalidDataException("Incomplete input");
    void Run(NonSequentialDocument document, string kind)
    {
        var trace = tracer.Trace(document, materials, request);
        foreach (var frame in trace.Detectors)
        {
            var id = document.Objects.ToList().FindIndex(item => item.Id == frame.DetectorId) + 1;
            var reference = original.GetProperty("detectors").GetProperty(id.ToString());
            var pixels = reference.GetProperty("pixels").EnumerateArray().Select(cell => cell.GetDouble()).ToArray();
            var repeat = native.GetProperty("repeat").GetProperty("detectors").GetProperty(id.ToString())
                .GetProperty("pixels").EnumerateArray().Select(cell => cell.GetDouble()).ToArray();
            if (pixels.Length != frame.PixelsX * frame.PixelsY || pixels.Length != repeat.Length)
                throw new InvalidDataException("Grid dimensions");
            var actual = Enumerable.Range(0, pixels.Length).Select(index => frame.PowerByWavelength.Values.Sum(p => p[index])).ToArray();
            var errors = pixels.Zip(actual, (reference, local) => Math.Abs(local - reference)).ToArray();
            var repeated = pixels.Zip(repeat, (reference, other) => Math.Abs(other - reference)).ToArray();
            var nativeWatts = reference.GetProperty("power").GetDouble();
            if (number == 106)
            {
                var source = (SourcePointParameters)document.Objects[id - 2].Parameters;
                var surface = (DetectorRectangleParameters)document.Objects[id - 1].Parameters;
                var samples = source.AnalysisRayCount;
                var quantum = source.PowerWatts / samples;
                var counts = frame.HitCountByWavelength!.Values.Single();
                if (surface.UsePixelInterpolation || surface.PixelsX != 100 || surface.PixelsY != 100 ||
                    surface.WidthMillimeters != 6 || surface.HeightMillimeters != 6 || samples != 100000 ||
                    source.ConeHalfAngleDegrees != 30 || source.PowerWatts != 1 || counts.Sum() != samples)
                    throw new InvalidDataException("Point-source control geometry");
                var cone = 2 * Math.PI * (1 - Math.Cos(Math.PI / 6));
                foreach (var extent in new[] { 10, 20, 30 })
                {
                    var halfWidth = extent * surface.WidthMillimeters / surface.PixelsX;
                    var probability = 4 * Math.Atan(halfWidth * halfWidth /
                        (5 * Math.Sqrt(25 + 2 * halfWidth * halfWidth))) / cone;
                    var cells = Enumerable.Range(0, pixels.Length).Where(index =>
                        Math.Abs(index % 100 - 49.5) < extent && Math.Abs(index / 100 - 49.5) < extent).ToArray();
                    var uncertainty = Math.Sqrt(samples * probability * (1 - probability));
                    footprints.Add(new { id, halfWidth, expected = probability * samples, randomStandardDeviation = uncertainty,
                        local = cells.Sum(index => counts[index]),
                        native = cells.Sum(index => (long)Math.Round(pixels[index] / quantum)),
                        repeat = cells.Sum(index => (long)Math.Round(repeat[index] / quantum)) });
                }
                footprints.Add(new { id, changedHitCells = counts.Where((count, index) => count != Math.Round(pixels[index] / quantum)).Count(),
                    nativeRepeatChangedHitCells = pixels.Where((power, index) => Math.Round(power / quantum) != Math.Round(repeat[index] / quantum)).Count(),
                    nativeRepeatHalfPeak = repeated.Max() / 2 });
            }
            var row = new { number, kind, id, sourceHash, expected, trace.TotalBranchCount,
                hits = frame.HitCountByWavelength!.Values.Sum(band => band.Sum()), nativeWatts, frame.TotalPowerWatts,
                deltaWatts = frame.TotalPowerWatts - nativeWatts, cells = pixels.Length, mae = errors.Average(),
                peak = errors.Max(), aboveGate = errors.Count(error => error > 1e-12),
                repeatMae = repeated.Average(), repeatPeak = repeated.Max() };
            runs.Add(row);
            Console.WriteLine(JsonSerializer.Serialize(row));
        }
    }
    Run(doc, "physical");
    if (doc.MaterialSnapshots.Count == 0) continue;
    var copies = doc.MaterialSnapshots;
    var changed = false;
    foreach (var pair in copies)
    {
        if (ComponentSnapshotFactory.ToMaterial(pair.Value, pair.Key, materials) is not CatalogGlassMaterial { ZemaxData: { } data } ||
            data.InternalTransmissions.Count == 0) continue;
        data.InternalTransmissions = data.InternalTransmissions.Select(entry => new OpticalGlassTransmission(
            (float)entry.WavelengthMicrometers, (float)entry.Transmission, (float)entry.ThicknessMillimeters)).ToList();
        pair.Value.Text["zemaxData"] = JsonSerializer.Serialize(data, new JsonSerializerOptions
            { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals });
        changed = true;
    }
    if (!changed) continue;
    var diagnostic = new NonSequentialDocument(doc.Name, doc.Wavelengths, doc.Objects, doc.AmbientMaterial,
        doc.TraceSettings, doc.MeshAssets, doc.Organization, doc.ZemaxSource, copies, doc.TextConfigurations,
        doc.InactiveSystemWavelengths, doc.OriginalDesign);
    Run(diagnostic, "binary32 IT nodes, offline sensitivity only");
}
report["runs"] = runs;
report["footprints"] = footprints;
File.WriteAllText(args[0], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);

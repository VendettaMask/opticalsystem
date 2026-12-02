using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core;

if(args is ["--mesh-report",var meshInput,var meshOutput])
{
    var import=ZemaxNonSequentialReader.Read(meshInput);var doc=import.OpenDocument();
    await File.WriteAllTextAsync(meshOutput,JsonSerializer.Serialize(new{import.CanApply,Meshes=doc.MeshAssets.Select(m=>new
        {m.OriginalFileName,m.VertexCount,m.TriangleCount,m.IsClosed,m.IsManifold,m.IsConnected,m.IsOrientable,m.HasSelfIntersections,m.SignedVolumeCubicMillimeters,m.Warnings})},new JsonSerializerOptions{WriteIndented=true}));
    return;
}

if (args is ["--trace-sample", var sampleInput, var sampleOutput])
{
    var import = ZemaxNonSequentialReader.Read(sampleInput);
    if (!import.CanApply) throw new InvalidDataException(string.Join("\n",import.Diagnostics));
    var scene = import.Document!;
    var trace = new NonSequentialDocumentTracer().Trace(scene,Optic.CreateBlank().Materials,new(RayCountOverride:25));
    await File.WriteAllTextAsync(sampleOutput,JsonSerializer.Serialize(new {scene.Name,Objects=scene.Objects.Select(o=>new {o.Name,o.Kind,o.LocalCoordinateSystem,o.Parameters}),
        trace.EnergyBalance,trace.TotalBranchCount,trace.TotalSegmentCount,Detectors=trace.Detectors.Select(d=>new {d.DetectorName,d.TotalPowerWatts}),
        trace.Branches},new JsonSerializerOptions {WriteIndented=true}));
    return;
}

if (args is [var mixedMode, var rootMixed, var referenceMixed, var outputMixed] && mixedMode is "--mixed-systems" or "--mixed-stages")
{
    await MixedSystemCheck.Run(rootMixed, referenceMixed, outputMixed, captureStages: mixedMode == "--mixed-stages");
    return;
}
if (args is ["--catalog-roundtrip", var catalog, var reference, var editedReference, var editedDirectory, var output])
{
    await NscWorkspaceCheck.Catalog(catalog, reference, editedReference, editedDirectory, output);
    return;
}
if (args is ["--pure-reference", var pureCatalog, var pureReference, var pureOutput])
{
    await NscWorkspaceCheck.Pure(pureCatalog, pureReference, pureOutput);
    return;
}
if (args is ["--angular-reference", var angularReference, var angularOutput])
{
    await NscWorkspaceCheck.Angular(angularReference, angularOutput);
    return;
}
if (args is [var detectorMode, var lens, var detectorReference, var detectorOutput] && detectorMode is "--detector-reference" or "--detector-edited-reference")
{
    await NscWorkspaceCheck.Detector(lens, detectorReference, detectorOutput, edited: detectorMode == "--detector-edited-reference");
    return;
}

if (args.Length == 3 && args[0] == "--audit")
{
    var root = Path.GetFullPath(args[1]);
    var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Where(p => Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
    var rows = files.Select(path =>
    {
        var result = ZemaxNonSequentialReader.Read(path);
        if (!File.ReadAllBytes(path).SequenceEqual(result.OriginalBytes())) throw new InvalidDataException("Source preservation failed.");
        return new
        {
            File = Path.GetRelativePath(root, path).Replace('\\', '/'), result.SourceSha256, result.Mode, result.CanApply,
            Records = result.Records.Count, Objects = result.Objects.Count, MappedObjects = result.Objects.Count(o => o.MappedObject is not null),
            result.Assets,
            Diagnostics = result.Diagnostics.GroupBy(d => new { d.Code, d.Blocking }).Select(g => new
            {
                g.Key.Code, g.Key.Blocking, Count = g.Count(),
                Details = g.Select(d => new { d.Line, d.ObjectNumber, d.Message }).ToArray()
            }).ToArray()
        };
    }).ToArray();
    var report = new { Scope = "NSC text import and source preservation", Files = rows.Length,
        Applicable = rows.Count(r => r.CanApply), MappedObjects = rows.Sum(r => r.MappedObjects), Results = rows };
    await BoundedFile.WriteAllTextAtomicAsync(args[2], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }),
        BoundedFile.MaximumExportBytes, "NSC import audit");
    Console.WriteLine($"{report.Applicable}/{report.Files} files applicable; {report.MappedObjects} objects mapped; all original bytes preserved.");
    return;
}

if (args.Length != 2) throw new ArgumentException("Expected existing source ZMX and output receipt path.");
var result = ZemaxNonSequentialReader.Read(args[0]);
if (!File.ReadAllBytes(args[0]).SequenceEqual(result.OriginalBytes())) throw new InvalidDataException("Source preservation failed.");
var receipt = new
{
    Scope = "Real original ZMX intake; not native numerical parity or complete executable NSC import",
    result.FileName, result.SourceSha256, OriginalBytes = result.OriginalBytes().Length, result.Mode, Records = result.Records.Count,
    Objects = result.Objects.Select(o => new { o.Number, o.Surface, o.Type, o.ReferenceObject, o.InsideObject, Records = o.Records.Count, BasicGeometryMapped = o.MappedObject is not null }),
    result.Assets, result.CanApply, Diagnostics = result.Diagnostics.GroupBy(d => d.Code).Select(g => new { Code = g.Key, Count = g.Count() }),
    NativeOpticStudioComparison = "Not performed by the intake tool"
};
await File.WriteAllTextAsync(args[1], JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{result.Objects.Count} objects; {result.Records.Count} records; executable={result.CanApply}; original bytes preserved.");

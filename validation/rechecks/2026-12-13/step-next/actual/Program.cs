using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using System.Text.Json;
using System.IO.Compression;
var root="../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/";
foreach(var name in new[]{"Miscellaneous/Freeform optimization.zmx","Phosphors and Fluorescence/White LED Phosphor.zmx"})
{
    var parsed=ZemaxNonSequentialReader.Read(root+name);
    Console.WriteLine(name);
    foreach(var err in parsed.Diagnostics)Console.WriteLine($"{err.Code} [{err.Blocking}] {err.Message}");
    Console.WriteLine($"CanApply={parsed.CanApply}, mapped={parsed.Objects.Count(o=>o.MappedObject is not null)}");
    if (parsed.Document is not {} doc)continue;
    var o=doc.Objects.Single(x=>x.Parameters is MeshObjectParameters {StepDisplay:not null});
    var original=doc.Clone();
    if (args.Contains("attribute"))
    {
        // Only used after the ordinary replay. No native detector values enter the calculation.
        var emitter=(SourceFileParameters)doc.Objects[1].Parameters;
        double Parameter(string index)=>double.Parse(parsed.Objects[1].Records.Single(r=>r.Keyword=="NSOD" && r.Values[0]==index).Values[1],
            System.Globalization.CultureInfo.InvariantCulture);
        double fileLumens=Parameter("7");
        var diag=new Attribution(doc,emitter,fileLumens,Parameter("3"));
        var replay=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials,
            new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly),diag);
        using var output=new BinaryWriter(new GZipStream(File.Create("diagnostic.gz"),CompressionMode.Compress));
        foreach (var x in diag.Grid.Snapshot().Single().PowerByWavelength.Single().Value) output.Write(x);
        Console.WriteLine($"Post-hoc flux attribution, P7={fileLumens:R}, {diag.Branches} branches, actual detector {replay.Detectors.Single().TotalPowerWatts:R}");
        break;
    }
    var mesh=(MeshObjectParameters)o.Parameters;
    var step=mesh.StepDisplay!;
    var asset=doc.FindMeshAsset(mesh.MeshAssetId);
    Console.WriteLine($"{o.Enabled}, {o.Visible}, {step.Sha256}, {step.Surfaces} surfaces {asset.TriangleCount} triangles");
    using(var compressed=new GZipStream(File.Create("display.gz"),CompressionMode.Compress))
        compressed.Write(asset.CanonicalData.Span);
    if (!name.StartsWith("Miscellaneous/")) continue;
    doc.Replace(o.Id,o with {Parameters=mesh with {StepDisplay=step with { Scale=1.05 }}});
    var optic=Optic.CreateBlank();
    var save=Path.GetFileNameWithoutExtension(name)+".staropt";
    await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),save);
    var reopened=(await StarOptProjectStore.LoadAsync(save)).NonSequentialDocument!;
    var again=((MeshObjectParameters)reopened.FindObject(o.Id).Parameters).StepDisplay!;
    if (again != (step with {Scale=1.05}) || !reopened.FindMeshAsset(mesh.MeshAssetId).HasGeometry) throw new InvalidDataException();
    Console.WriteLine($"Reopened {again.Scale} Original MFE = {reopened.OriginalDesign?.MeritFunction.Count}");
    foreach (var (key,scene) in new[]{("original",original),("edited",doc),("reopened",reopened)})
    {
        var geo=scene.Objects.Select(x=>new{x.Kind,x.Enabled,x.Visible,faces=NonSequentialDisplayGeometry.LocalFaces(scene,x).Length}).ToArray();
        var count=new Counter();
        var trace=new NonSequentialDocumentTracer().Trace(scene,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly){Progress=count});
        if (count.LaunchedRays!=100000)throw new InvalidOperationException("launched count");
        var f=trace.Detectors.Single();
        var result=new{parsed.SourceSha256,geo,count.LaunchedRays,trace.TotalBranchCount,trace.TotalSegmentCount,trace.EnergyBalance,f.PixelsX,f.PixelsY,f.TotalPowerWatts,
            meshSha256=asset.Sha256,step.Sha256,step.SurfaceMapSha256,step.BoundaryDeviation,step.Surfaces,
            scale=((MeshObjectParameters)scene.FindObject(o.Id).Parameters).StepDisplay!.Scale,
            merit=scene.OriginalDesign?.MeritFunction.Select(r=>r.Keyword),originalSha256=scene.OriginalDesign?.Sha256};
        File.WriteAllText("core-"+key+".json",JsonSerializer.Serialize(result));
        Console.WriteLine($"{key} {count.LaunchedRays} {f.TotalPowerWatts:R}");
        using var writer = new BinaryWriter(new GZipStream(File.Create("core-"+key+".gz"),CompressionMode.Compress));
        foreach(var x in f.PowerByWavelength.Single().Value)writer.Write(x);
    }
}
sealed class Counter:IProgress<NonSequentialTraceProgress>
{
    public long LaunchedRays;
    public void Report(NonSequentialTraceProgress p)=>LaunchedRays=p.LaunchedRays;
}
sealed class Attribution(NonSequentialDocument doc,SourceFileParameters file,double p7,double sourceLumens):INonSequentialTraceSink
{
    public readonly NonSequentialDetectorCollector Grid=new(doc);
    public int Branches;
    public void OnBranch(NonSequentialRayBranch branch)
    {
        Branches++;
        if (branch.ParentId!=null)throw new InvalidDataException("expected unsplit rays");
        double unit=file.PowerWatts/file.AnalysisRayCount;
        double Flux(double power)
        {
            var raw=power/unit*file.Data.MeanFlux;
            return sourceLumens/file.AnalysisRayCount*(float)(raw*file.AnalysisRayCount/p7);
        }
        Grid.OnBranch(branch with { Segments=branch.Segments.Select(s=>s with { Intensity=Flux(s.Intensity) }).ToArray() });
    }
}

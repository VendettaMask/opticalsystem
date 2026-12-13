using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Serialization;
using System.Text.Json;
using System.Text;
using System.IO.Compression;
if (args.Contains("packaged"))
{
    const string design="../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Freeform optimization.zmx";
    var imported=ZemaxNonSequentialReader.Read(design);
    var original=imported.Document!;
    var o=original.Objects[0];
    var mesh=(MeshObjectParameters)o.Parameters;
    if (!imported.CanApply || o.Enabled || mesh.StepDisplay!.CanTrace) throw new InvalidDataException();
    var edited=original.Clone();
    edited.Replace(o.Id,o with {Parameters=mesh with {StepDisplay=mesh.StepDisplay with {Scale=1.05}}});
    var optic=Optic.CreateBlank();
    var save=Path.GetFullPath("temp/Freeform.staropt");
    await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:edited),save);
    var restored=(await StarOptProjectStore.LoadAsync(save)).NonSequentialDocument!;
    var rows=new Dictionary<string,object>();
    foreach (var (name,scene) in new[]{("original",original),("edited",edited),("reopened",restored)})
    {
        if(scene.Objects[0].Enabled || !scene.Objects[0].Visible)throw new InvalidDataException();
        var trace=new NonSequentialDocumentTracer().Trace(scene,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly));
        var grid=trace.Detectors.Single().PowerByWavelength.Single().Value;
        using var previous=new BinaryReader(new GZipStream(File.OpenRead($"../step-next/core-{name}.gz"),CompressionMode.Decompress));
        var deviation=grid.Max(v=>Math.Abs(v-previous.ReadDouble()));
        if(grid.Count!=10201 || trace.TotalBranchCount!=100000 || deviation!=0)throw new InvalidDataException();
        rows[name]=new{imported.SourceSha256,trace.TotalBranchCount,trace.TotalSegmentCount,pixels=grid.Count,
            changeWatts=deviation,totalW=grid.Sum(),stepEnabled=scene.Objects[0].Enabled,stepVisible=scene.Objects[0].Visible};
    }
    File.WriteAllText("packaged.json",JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true}));
    return;
}
var data=JsonDocument.Parse(File.ReadAllBytes("native.json")).RootElement;
var results=new Dictionary<string,object>();
foreach (var sample in data.EnumerateObject())
{
    string name=sample.Name, path="temp/"+name+".zmx";
    var example=sample.Value;
    string file=example.GetProperty("shape").GetString()+".step";
    var source=Path.Combine("../../../../tests/OpticalSystemDesign.Tests/Fixtures/StepOptics",file);
    var destination=Path.Combine("temp",name);
    Directory.CreateDirectory(destination);
    var fixture=Path.Combine(destination,file);
    File.Copy(source,fixture,true);
    var map=example.GetProperty("result").GetProperty("zmn").GetString();
    if (map!=null)File.WriteAllText(fixture+".ZMN",map,Encoding.Unicode);
    var imported=ZemaxNonSequentialReader.Parse(File.ReadAllText(path),assetDirectory:destination);
    if (!imported.CanApply) throw new InvalidDataException($"{name}: {string.Join("; ",imported.Diagnostics)}");
    var doc=imported.Document!;
    var solid=doc.Objects[1];
    var p=(MeshObjectParameters)solid.Parameters;
    var step=p.StepDisplay!;
    if (!step.CanTrace || !step.Sha256.Equals(example.GetProperty("sha").GetString(),StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException(name+" source mismatch");
    var optic=Optic.CreateBlank();
    var mesh=doc.FindMeshAsset(p.MeshAssetId);
    object Replay(NonSequentialDocument current)
    {
        var trace=new NonSequentialDocumentTracer().Trace(current,optic.Materials);
        var branch=trace.Branches.Single();
        var geo=NonSequentialDisplayGeometry.LocalFaces(current,current.Objects[1]);
        var shape=((MeshObjectParameters)current.Objects[1].Parameters).StepDisplay!;
        return new{shape.Scale,shape.Surfaces,shape.Sha256,shape.SurfaceMapSha256,triangles=geo.Length,
           segments=branch.Segments.Select(s=>new{
             hitObj=Array.FindIndex(current.Objects.ToArray(),item=>item.Id==s.ObjectId)+1,hitFace=s.FaceNumber,
             end=new[]{s.End.X,s.End.Y,s.End.Z},direction=new[]{s.OutgoingDirection.X,s.OutgoingDirection.Y,s.OutgoingDirection.Z},
             normal=new[]{s.SurfaceNormal.X,s.SurfaceNormal.Y,s.SurfaceNormal.Z},s.Intensity,s.CumulativePathLength,s.CumulativeOpticalPathLength}).ToArray(),
           detectors=trace.Detectors.Select(d=>d.TotalPowerWatts).ToArray(),trace.EnergyBalance};
    }
    var before=Replay(doc);
    if(name=="rescale")
    {
        doc.Replace(solid.Id,solid with{Parameters=p with {StepDisplay=step with{Scale=1}}});
        var prior=Replay(doc);
        if(JsonSerializer.Serialize(prior)!=JsonSerializer.Serialize(results["forward"]))throw new InvalidDataException("pre-scale mismatch");
        doc.Replace(solid.Id,solid);
    }
    var edited=Replay(doc);
    var save=Path.Combine(destination,"solid.staropt");
    await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),save);
    var restored=(await StarOptProjectStore.LoadAsync(save)).NonSequentialDocument!;
    var after=Replay(restored);
    if(JsonSerializer.Serialize(edited)!=JsonSerializer.Serialize(before) || JsonSerializer.Serialize(after)!=JsonSerializer.Serialize(before))
        throw new InvalidDataException(name+" roundtrip");
    results[name]=after;
    Console.WriteLine($"{name}: {mesh.TriangleCount} triangles; saved and reopened exactly.");
}
File.WriteAllText("core.json",JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));

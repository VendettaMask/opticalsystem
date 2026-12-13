using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Backend;
using System.Text.Json;
using System.Security.Cryptography;
var result=ZemaxNonSequentialReader.Read(args[0]);
Console.WriteLine(JsonSerializer.Serialize(new{result.CanApply,result.SourceSha256,result.Diagnostics}));
if (!result.CanApply){Console.WriteLine(JsonSerializer.Serialize(result.Objects[5].MappedObject));return 1;}
var doc=result.OpenDocument();
var mat=Optic.CreateBlank().Materials;
var scratch=Path.Combine(args[1],"build","fiber.staropt");
foreach(var name in new[]{"original","edited"})
{
    if(name=="edited")
    {
        var o=doc.Objects[5];
        var p=(BoxParameters)o.Parameters;
        doc.Replace(o.Id,o with{Parameters=p with{Gradient=p.Gradient! with{Quadratic=-.0008}}});
    }
    var first=Trace(doc);
    File.WriteAllText(Path.Combine(args[1],name+".json"),first);
    await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),scratch);
    doc=(await StarOptProjectStore.LoadAsync(scratch)).NonSequentialDocument!;
    if (first!=Trace(doc))throw new Exception("Roundtrip mismatch");
    var matched=new List<object>();
    var paths=new Dictionary<string,JsonElement>();
    var control=doc.Clone();
    using var raw=File.OpenRead(Path.Combine(args[1],"native.json.gz"));
    using var zip=new System.IO.Compression.GZipStream(raw,System.IO.Compression.CompressionMode.Decompress);
    using var native=JsonDocument.Parse(zip);
    var sample=native.RootElement.GetProperty("sets").EnumerateArray().Single(s=>s.GetProperty("name").GetString()==name);
    foreach(var r in sample.GetProperty("rays").EnumerateArray())
    {
        var h=r.GetProperty("hits")[0];
        double D(string prop)=>h.GetProperty(prop).GetDouble();
        var id=(int)D("hitObj");
        var item=control.Objects[id-1];
        var point=(SourcePointParameters)item.Parameters;
        var polarization=new OpticalSystemDesign.Core.Rays.SystemPolarization(false,
            double.Hypot(D("exr"),D("exi")),double.Hypot(D("eyr"),D("eyi")),
            Math.Atan2(D("exi"),D("exr"))*180/Math.PI,Math.Atan2(D("eyi"),D("eyr"))*180/Math.PI);
        control.Replace(item.Id,item with{Parameters=point with {PowerWatts=D("intensity"),AnalysisRayCount=1,
            Physics=new NonSequentialSourcePhysics(polarization)}});
        var traced=new NonSequentialDocumentTracer().Trace(control,mat,new(SourceObjectId:item.Id));
        matched.Add(new{source=id,detectors=traced.Branches.Where(b=>b.TerminationReason.ToString()=="DetectorHit")
            .Select(b=>{
                var path=JsonSerializer.SerializeToUtf8Bytes(b.Segments.Select(h=>new{
                    obj=control.Objects.ToList().FindIndex(o=>o.Id==h.ObjectId)+1,face=h.FaceNumber,
                    p=V(h.End),k=V(h.OutgoingDirection),opl=h.CumulativeOpticalPathLength}));
                var hash=Convert.ToHexString(SHA256.HashData(path));
                if (!paths.ContainsKey(hash)) paths.Add(hash,JsonSerializer.Deserialize<JsonElement>(path));
                return new {obj=control.Objects.ToList().FindIndex(o=>o.Id==b.Segments.Last().ObjectId)+1,
                    power=b.Segments.Last().Intensity,p=V(b.Segments.Last().End),hash};
            }).ToArray()});
    }
    File.WriteAllText(Path.Combine(args[1],name+"-matched.json"),JsonSerializer.Serialize(matched));
    File.WriteAllText(Path.Combine(args[1],name+"-paths.json"),JsonSerializer.Serialize(paths));
}
return 0;
string Trace(NonSequentialDocument d)
{
    var trace=new NonSequentialDocumentTracer().Trace(d,mat,new(MaximumRetainedBranches: 100000));
    var meshes=d.Objects.Select(o=>{
        var faces=NonSequentialDisplayGeometry.LocalFaces(d,o);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var v in faces.SelectMany(f=>f)){
            var world=d.ToWorldPoint(o.Id,v);
            foreach(var val in V(world))hash.AppendData(BitConverter.GetBytes(val));
        }
        return new {count=faces.Length,hash=Convert.ToHexString(hash.GetHashAndReset())};});
    var branches=trace.Branches.GroupBy(b=>b.SourceObjectId).Select(group=>new{
        source=d.Objects.ToList().FindIndex(o=>o.Id==group.Key)+1, count=group.Count(),
        cases=group.Select(b=>JsonSerializer.Serialize(new {termination=b.TerminationReason.ToString(),
            hits=b.Segments.Select(h=>new{obj=d.Objects.ToList().FindIndex(o=>o.Id==h.ObjectId)+1,face=h.FaceNumber,
                p=V(h.End),k=V(h.OutgoingDirection),power=h.Intensity,opl=h.CumulativeOpticalPathLength})}))
        .GroupBy(x=>x).Select(x=>new{count=x.Count(),ray=JsonSerializer.Deserialize<JsonElement>(x.Key)})});
    Console.WriteLine(JsonSerializer.Serialize(new{trace.TotalBranchCount, trace.EnergyBalance,trace.TotalSegmentCount}));
    return JsonSerializer.Serialize(new{branches,meshes,trace.EnergyBalance});
}
static double[] V(Vector3D v)=>[v.X,v.Y,v.Z];

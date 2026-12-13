using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Backend;
using System.Text.Json;
using System.Security.Cryptography;
var result = ZemaxNonSequentialReader.Read(args[0]);
Console.WriteLine(JsonSerializer.Serialize(new{result.SourceSha256, result.CanApply, result.Diagnostics}));
if (!result.CanApply) return 1;
var boundary=args.Contains("--boundary");
using var input = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[1],boundary?"boundary-native.json":"native.json")));
if (!input.RootElement.GetProperty("closed").GetBoolean() || input.RootElement.GetProperty("sha").GetString()!=result.SourceSha256)
    throw new Exception("Native capture incomplete or sample digest differs.");
var mat = Optic.CreateBlank().Materials;
var scratch = Path.Combine(args[1], "build", "probe.staropt");
var outgoing = new List<JsonElement>();
foreach (var state in input.RootElement.GetProperty("sets").EnumerateArray())
{
    var doc = result.OpenDocument();
    var name = state.GetProperty("name").GetString();
    if (boundary)
    {
        var first=doc.Objects[0];var last=doc.Objects[3];
        doc.Replace(first.Id,first with {LocalCoordinateSystem=new(new(-2,1,2),0,90,0)});
        doc.Replace(last.Id,last with {LocalCoordinateSystem=new(new(0,10,6),170,0,0)});
    }
    if (name != "original")
    {
        var item = doc.Objects[1];
        var lens = (StandardLensParameters)item.Parameters;
        doc.Replace(item.Id,item with {Parameters=lens with { Gradient=lens.Gradient! with {
            MaximumStep=state.GetProperty("step").GetDouble(),Quadratic=state.GetProperty("a").GetDouble() } }});
    }
    var saved=Check(doc);
    await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),scratch);
    doc=(await StarOptProjectStore.LoadAsync(scratch)).NonSequentialDocument!;
    if(saved!=Check(doc)) throw new Exception("Roundtrip mismatch");
    using var set = JsonDocument.Parse(saved);
    outgoing.Add(set.RootElement.Clone());
    Console.WriteLine($"{name} reopened, exact equality");
    string Check(NonSequentialDocument d)
    {
        var lensCount=NonSequentialDisplayGeometry.LocalFaces(d,d.Objects[1]).Length;
        var meshes=d.Objects.Select(item=>
        {
            var local=NonSequentialDisplayGeometry.LocalFaces(d,item);
            if ((item.Parameters is NullObjectParameters) != (local.Length==0)) throw new Exception("No geometry");
            using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach(var polygon in local)
            {
                digest.AppendData(BitConverter.GetBytes(polygon.Length));
                foreach(var vertex in polygon)
                {
                    var world=d.ToWorldPoint(item.Id,vertex);
                    if(!double.IsFinite(world.Length)) throw new Exception("Nonfinite mesh");
                    foreach(var v in new[]{world.X,world.Y,world.Z})digest.AppendData(BitConverter.GetBytes(v));
                }
            }
            var bounds=local.Chunk(lensCount).Select(chunk=>{
                var p=chunk.SelectMany(poly=>poly).Select(v=>d.ToWorldPoint(item.Id,v)).ToList();
                return new[]{p.Min(q=>q.X),p.Min(q=>q.Y),p.Min(q=>q.Z),p.Max(q=>q.X),p.Max(q=>q.Y),p.Max(q=>q.Z)};
            });
            return new {kind=item.Kind.ToString(),faces=local.Length,sha=Convert.ToHexString(digest.GetHashAndReset()),bounds};
        }).ToArray();
        var trace=new NonSequentialDocumentTracer().Trace(d,mat,new());
        var traces=trace.Branches.Select(b=> new {reason=b.TerminationReason.ToString(),
            segments=b.Segments.Select(s=>new {
                obj=d.Objects.ToList().FindIndex(o=>o.Id==s.ObjectId)+1,face=s.FaceNumber,p=V(s.End),k=V(s.OutgoingDirection),
                normal=V(s.SurfaceNormal),opl=s.CumulativeOpticalPathLength,path=s.CumulativePathLength,power=s.Intensity})});
        return JsonSerializer.Serialize(new{name,meshes,traces,trace.EnergyBalance});
    }
}
File.WriteAllText(Path.Combine(args[1],boundary?"boundary-local.json":"local.json"),JsonSerializer.Serialize(outgoing));
return 0;
static double[] V(Vector3D v)=>[v.X,v.Y,v.Z];

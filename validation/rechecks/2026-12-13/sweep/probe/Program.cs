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
using var input = JsonDocument.Parse(File.ReadAllText(Path.Combine(args[1],"native.json")));
if (!input.RootElement.GetProperty("closed").GetBoolean() || input.RootElement.GetProperty("sha").GetString()!=result.SourceSha256)
    throw new Exception("Native capture incomplete or sample digest differs.");
var mat = Optic.CreateBlank().Materials;
var scratch = Path.Combine(args[1], "build", "probe.staropt");
var outgoing = new List<JsonElement>();
foreach (var state in input.RootElement.GetProperty("sets").EnumerateArray())
{
    var doc = result.OpenDocument();
    var name = state.GetProperty("name").GetString();
    if (name != "original")
    {
        var lens = doc.Objects[0];
        var sweep = doc.Objects[1];
        var material = state.GetProperty("material").GetString();
        doc.Replace(lens.Id,lens with { Parameters = ((StandardLensParameters)lens.Parameters) with {
            FrontRadiusMillimeters=state.GetProperty("front").GetDouble() } });
        doc.Replace(sweep.Id,sweep with { Parameters = ((SweptObjectParameters)sweep.Parameters) with {
            AngleDegrees=state.GetProperty("angle").GetDouble(),
            Center=new(state.GetProperty("offset").GetDouble(),state.GetProperty("radius").GetDouble(),0),
            Material=string.IsNullOrEmpty(material)?"Air":material } });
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
            return new {kind=item.Kind.ToString(),faces=local.Length,sha=Convert.ToHexString(digest.GetHashAndReset())};
        }).ToArray();
        var traces=new List<object>();
        foreach(var source in state.GetProperty("rays").EnumerateArray())
        {
            var ray=new RealRay(Vec(source.GetProperty("origin")),Vec(source.GetProperty("d")),550);
            var branch=new NonSequentialDocumentTracer().Trace(d,mat,new(DirectRay:ray)).Branches.Single();
            traces.Add(branch.Segments.Where(s=>s.ObjectId!=null).Select(s=>new{
                obj=d.Objects.ToList().FindIndex(o=>o.Id==s.ObjectId)+1,face=s.FaceNumber,p=V(s.End),k=V(s.OutgoingDirection),
                normal=V(s.SurfaceNormal),opl=s.CumulativeOpticalPathLength,path=s.CumulativePathLength,power=s.Intensity}));
        }
        return JsonSerializer.Serialize(new{name,meshes,traces});
    }
}
File.WriteAllText(Path.Combine(args[1],"local.json"),JsonSerializer.Serialize(outgoing));
return 0;
static Vector3D Vec(JsonElement e)=>new(e[0].GetDouble(),e[1].GetDouble(),e[2].GetDouble());
static double[] V(Vector3D v)=>[v.X,v.Y,v.Z];

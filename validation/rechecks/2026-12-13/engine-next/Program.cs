using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

var folder = Path.GetFullPath(args[0]);
var dict = new Dictionary<string, object>();
var mat = Optic.CreateBlank().Materials;
var result = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native.json")));
var dll=typeof(NonSequentialDocumentTracer).Assembly.Location;
Console.WriteLine(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll))));
foreach(var scene in result.RootElement.EnumerateObject())
{
    var key=scene.Name;
    var file=Path.Combine(folder,"bin",key+".zmx");
    if(!string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))),
        scene.Value.GetProperty("sha").GetString(),StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
    var read=ZemaxNonSequentialReader.Read(file);
    if(!read.CanApply)throw new Exception(JsonSerializer.Serialize(read.Diagnostics));
    var doc=read.OpenDocument();
    var archive=Path.ChangeExtension(file,"staropt");
    await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),archive);
    var copy=(await StarOptProjectStore.LoadAsync(archive)).NonSequentialDocument!;
    string Capture(NonSequentialDocument d)
    {
        var run=new NonSequentialDocumentTracer().Trace(d,mat,new(SplitFresnelRays:false));
        var branch=run.Branches.Single();
        var segments=branch.Segments.Select(s=>new {
            id=d.Objects.ToList().FindIndex(o=>o.Id==s.ObjectId)+1,
            face=s.FaceNumber,
            end=new[]{s.End.X,s.End.Y,s.End.Z},
            outgoing=new[]{s.OutgoingDirection.X,s.OutgoingDirection.Y,s.OutgoingDirection.Z},
            opl=s.CumulativeOpticalPathLength,
            watts=s.Intensity
        });
        return JsonSerializer.Serialize(new{termination=branch.TerminationReason.ToString(),segments});
    }
    var data=Capture(doc);
    if(data!=Capture(copy))throw new InvalidDataException("save "+key);
    dict[key]=JsonDocument.Parse(data).RootElement;
    Console.WriteLine(key+" "+string.Join(" ",JsonDocument.Parse(data).RootElement.GetProperty("segments").EnumerateArray().Select(s=>s.GetProperty("id"))));
}
File.WriteAllText(Path.Combine(folder,args[1]+".json"),JsonSerializer.Serialize(dict,new JsonSerializerOptions{WriteIndented=true}));

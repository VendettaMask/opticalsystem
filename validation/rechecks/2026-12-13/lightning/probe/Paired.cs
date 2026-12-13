using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

internal static class Paired {
 public static void Run(string[] paths) {
    var result = new List<object>(); var tracer = new NonSequentialDocumentTracer();
    var materials = Optic.CreateBlank().Materials;
    foreach(var path in Directory.GetFiles("controls","*-base-rays.json").Order()){
        var key = Path.GetFileName(path).Split("-base")[0];
        var doc = ZemaxNonSequentialReader.Read(paths[key.StartsWith("demo")?1:2]).Document!;
        var objects = doc.Objects.Select((o,i)=>(o.Id,i:i+1)).ToDictionary(o=>o.Id,o=>o.i);
        var rays = new List<object>();
        var file = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach(var ray in file.RootElement.GetProperty("rays").EnumerateArray()){
            var number=ray.GetProperty("ray").GetProperty("rayNumber").GetInt32();
            var wave=ray.GetProperty("ray").GetProperty("wlUM").GetDouble()*1e3;
            var segments=ray.GetProperty("segments").EnumerateArray().ToArray();
            var launch=segments[0];
            Vector3D V(JsonElement e,string x,string y,string z)=>new(e.GetProperty(x).GetDouble(),e.GetProperty(y).GetDouble(),e.GetProperty(z).GetDouble());
            var trace=tracer.Trace(doc,materials,new(DirectRay:new(V(launch,"x","y","z"),V(launch,"l","m","n"),wave)));
            var hits=trace.Branches.Single().Segments.Where(s=>s.ObjectId.HasValue).ToArray();
            var expected=segments.Skip(1).Where(s=>s.GetProperty("hitObj").GetInt32()>0).ToArray();
            var what=hits.Select(s=>objects[s.ObjectId!.Value]).ToArray();
            var zemax=expected.Select(s=>s.GetProperty("hitObj").GetInt32()).ToArray();
            var sensor=doc.Objects.Count;
            var lastHit=Array.IndexOf(what,sensor);var nativeHit=Array.IndexOf(zemax,sensor);
            var actual=lastHit<0?(Vector3D?)null:hits[lastHit].End;
            var target=nativeHit<0?(Vector3D?)null:V(expected[nativeHit],"x","y","z");
            var max=0d;var dir=0d;var opl=0d;var maxOpl=0d;var maxLength=0d;
            for(int i=0;i<Math.Min(what.Length,zemax.Length)&&what[i]==zemax[i];i++){
                max=Math.Max(max,(hits[i].End - V(expected[i],"x","y","z")).Length);
                var length=expected[i].GetProperty("pathLength").GetDouble();
                opl+=length*expected[i].GetProperty("index").GetDouble();
                maxOpl=Math.Max(maxOpl,Math.Abs(hits[i].CumulativeOpticalPathLength-opl));
                maxLength=Math.Max(maxLength,Math.Abs(hits[i].SegmentLength-length));
                // ZRD stores the direction and index of the incident segment, not the outgoing one.
                if(i+1<expected.Length)dir=Math.Max(dir,(hits[i].OutgoingDirection - V(expected[i+1],"l","m","n")).Length);
            }
            rays.Add(new{number,what,zemax,max,dir,maxLength,maxOpl,hit=actual.HasValue,detected=target.HasValue,sensorDelta=(actual-target)?.Length});
        }
        result.Add(new{key,rays});
    }
    File.WriteAllText("paired.json",JsonSerializer.Serialize(result));
 }
}

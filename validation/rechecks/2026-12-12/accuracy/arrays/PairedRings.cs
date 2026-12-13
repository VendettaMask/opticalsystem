using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
var bin=Path.Combine(args[0],"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
Probe.Run(args[0],args[1],args.Skip(2).SingleOrDefault() ?? "paired");
static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(string root,string folder,string variant)
    {
        if(variant is not ("paired" or "rotated" or "both-rotated"))throw new ArgumentOutOfRangeException(nameof(variant));
        string referenceType=variant=="both-rotated"?"rotated":variant;
        using var reference=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,$"native-{referenceType}.json")));
        var reports=new List<object>();
        foreach(var row in reference.RootElement.EnumerateArray())
        {
            var file=row.GetProperty("original").GetString()!;
            var import=ZemaxNonSequentialReader.Read(Path.Combine(root,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation",file));
            if(!import.CanApply)throw new InvalidOperationException(string.Join("\n",import.Diagnostics));
            var doc=import.Document!;var emitter=doc.Objects.Single(o=>o.Parameters is SourceParameters);
            if(variant=="both-rotated")
            {
                var target=doc.Objects[3];
                var array=(LensArrayParameters)target.Parameters;
                var ring=array.Ring!;
                if(ring.Delta!=360 || ring.Mode!=1 || ring.Epsilon!=0)throw new InvalidDataException("Expected a full spherical ring.");
                var rotated=new LensArrayParameters(array.TemplateId,array.CountX,1,1,default,array.AxisX,array.AxisY,array.AxisZ,default,
                    ring:ring with{Gamma=ring.Gamma+ring.Delta/array.CountX});
                doc.Replace(target.Id,target with{Parameters=rotated});
            }
            var old=(SourceParameters)emitter.Parameters;
            var source=row.GetProperty("source").EnumerateArray().Select(t=>t.GetDouble()).ToArray();
            doc.Replace(emitter.Id,emitter with
            {
                Kind=NonSequentialObjectKind.SourceRay, LocalCoordinateSystem=new(new(source[0],source[1],source[2])),
                Parameters=new SourceRayParameters(){Physics=(old.Physics??new()) with{Polarization=new(false,0,1,0,0),ZeroJonesDefaultsToY=false}}
            });
            var native=row.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            var trace=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);var actual=trace.Branches.Single().Segments;
            var physical=native.Length-(native[^1].GetProperty("hitObj").GetInt32()==0?1:0);
            double position=0,direction=0,path=0,power=0,cumulative=0;
            var segments=new List<object>();
            for(var i=0;i<Math.Min(physical,actual.Count);i++)
            {
                var n=native[i];var next=native[Math.Min(i+1,native.Length-1)];
                position=Math.Max(position,(actual[i].End-new Vector3D(n.GetProperty("x").GetDouble(),n.GetProperty("y").GetDouble(),n.GetProperty("z").GetDouble())).Length);
                if(i+1<native.Length) direction=Math.Max(direction,(actual[i].OutgoingDirection-new Vector3D(next.GetProperty("l").GetDouble(),next.GetProperty("m").GetDouble(),next.GetProperty("n").GetDouble())).Length);
                cumulative+=n.GetProperty("pathLength").GetDouble()*n.GetProperty("index").GetDouble();
                path=Math.Max(path,Math.Abs(actual[i].CumulativeOpticalPathLength-cumulative));power=Math.Max(power,Math.Abs(actual[i].Intensity-n.GetProperty("intensity").GetDouble()));
                segments.Add(new{actual[i].End,actual[i].OutgoingDirection,actual[i].Intensity,actual[i].CumulativeOpticalPathLength});
            }
            var passed=physical==actual.Count&&position<=1e-10&&direction<=1e-12&&path<=1e-10&&power<=1e-12;
            var report=new{file,source,position,direction,path,power,physical,actual.Count,passed};reports.Add(new{report,segments});Console.WriteLine(JsonSerializer.Serialize(report));
        }
        File.WriteAllText(Path.Combine(folder,$"core-{variant}.json"),JsonSerializer.Serialize(reports,new JsonSerializerOptions{WriteIndented=true}));
    }
}

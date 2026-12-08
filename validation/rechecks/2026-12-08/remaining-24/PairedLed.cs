using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
var bin=Path.Combine(args[0],"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
Probe.Run(args[0],args[1]);
static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(string root,string folder)
    {
        using var reference=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-led-paired.json")));var reports=new List<object>();
        foreach(var row in reference.RootElement.EnumerateArray())
        {
            var file=row.GetProperty("file").GetString()!;
            var import=ZemaxNonSequentialReader.Read(Path.Combine(root,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX"));
            if(!import.CanApply)throw new InvalidOperationException(string.Join("\n",import.Diagnostics));
            var doc=import.Document!;var emitter=doc.Objects.Single(o=>o.Parameters is SourceParameters);var old=(SourceParameters)emitter.Parameters;
            var theta=row.GetProperty("angle").GetDouble()*Math.PI/180;var phi=row.GetProperty("phi").GetDouble()*Math.PI/180;
            doc.Replace(emitter.Id,emitter with{Kind=NonSequentialObjectKind.SourceRay,Parameters=new SourceRayParameters(
                LocalDirection:new(Math.Sin(theta)*Math.Cos(phi),Math.Sin(theta)*Math.Sin(phi),Math.Cos(theta)),PowerWatts:1,WavelengthNumber:1,LayoutRayCount:1,AnalysisRayCount:1)
                {Physics=(old.Physics??new()) with{Polarization=new(false,.6,.8,0,45)}}});
            doc.TraceSettings=doc.TraceSettings with{UsePolarization=true,SplitFresnelRays=false,TraceSurfaceScattering=false,ApplyBulkAbsorption=true};
            var native=row.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            var trace=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);var actual=trace.Branches.Single().Segments;
            if(actual.Count!=native.Length)throw new InvalidOperationException($"{file}: segment counts {actual.Count}/{native.Length}");
            double position=0,direction=0,path=0,power=0,cumulative=0;
            for(var i=0;i<native.Length;i++)
            {
                var n=native[i];var next=native[Math.Min(i+1,native.Length-1)];
                position=Math.Max(position,(actual[i].End-new Vector3D(n.GetProperty("x").GetDouble(),n.GetProperty("y").GetDouble(),n.GetProperty("z").GetDouble())).Length);
                direction=Math.Max(direction,(actual[i].OutgoingDirection-new Vector3D(next.GetProperty("l").GetDouble(),next.GetProperty("m").GetDouble(),next.GetProperty("n").GetDouble())).Length);
                cumulative+=n.GetProperty("pathLength").GetDouble()*n.GetProperty("index").GetDouble();
                path=Math.Max(path,Math.Abs(actual[i].CumulativeOpticalPathLength-cumulative));power=Math.Max(power,Math.Abs(actual[i].Intensity-n.GetProperty("intensity").GetDouble()));
            }
            var report=new{file,position,direction,path,power};reports.Add(report);Console.WriteLine(JsonSerializer.Serialize(report));
        }
        File.WriteAllText(Path.Combine(folder,"core-paired-first.json"),JsonSerializer.Serialize(reports,new JsonSerializerOptions{WriteIndented=true}));
    }
}

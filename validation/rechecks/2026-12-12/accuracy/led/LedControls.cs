using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
var bin=Path.Combine(args[0],"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
Probe.Run(args[0],args[1],args[2]);
static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(string root,string folder,string target)
    {
        using var reference=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-sweep.json")));var reports=new List<object>();
        foreach(var row in reference.RootElement.GetProperty("captures").EnumerateArray())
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
            void Move(int index,string name)
            {
                var item=doc.Objects[index];
                var origin=row.GetProperty(name).EnumerateArray().Select(x=>x.GetDouble()).ToArray();
                doc.Replace(item.Id,item with { LocalCoordinateSystem=item.LocalCoordinateSystem with { Origin=new(origin[0],origin[1],origin[2]) } });
            }
            Move(2,"emitter"); Move(1,"mirror");
            var trace=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);
            var segments=trace.Branches.Single().Segments.Select(s=>new{
                point=new[]{s.End.X,s.End.Y,s.End.Z},outgoing=new[]{s.OutgoingDirection.X,s.OutgoingDirection.Y,s.OutgoingDirection.Z},
                flux=s.Intensity,opl=s.CumulativeOpticalPathLength,unitPower=s.IncidentField?.State.Power
            }).ToArray();
            reports.Add(new {file,step=row.GetProperty("step").GetInt32(),power=trace.Detectors.Single().TotalPowerWatts,segments});
        }
        File.WriteAllText(Path.Combine(folder,target),JsonSerializer.Serialize(reports,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"Evaluated {reports.Count} probes. Core {typeof(NonSequentialDocumentTracer).Assembly.Location}");
    }
}

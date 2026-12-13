using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;

var bin=Path.Combine(args[0],"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
await Probe.Run(args[0]);

static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static async Task Run(string root)
    {
        var folder=Path.Combine(root,"validation/rechecks/2026-12-13/led");
        var scratch=Path.Combine(folder,"obj","replay.staropt");
        using var reference=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-sweep.json")));
        using var controls=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"validation/rechecks/2026-12-06/continuation/detector-controls/native-detector-components.json")));
        var reports=new List<object>();
        async Task Check(NonSequentialDocument doc,object key,bool includePixels)
        {
            var optic=Optic.CreateBlank();
            var tracer=new NonSequentialDocumentTracer();
            var trace=tracer.Trace(doc,optic.Materials);
            var frame=trace.Detectors.Single();
            var pixels=frame.PowerByWavelength[1];
            var reconstruction=NonSequentialDetectorReconstruction.Reconstruct(doc,trace.Branches).Single();
            await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),scratch);
            var project=await StarOptProjectStore.LoadAsync(scratch);
            var reopened=project.NonSequentialDocument!;
            var replay=tracer.Trace(reopened,Optic.CreateBlank().Materials);
            reports.Add(new {key,frame.TotalPowerWatts,pixelSum=pixels.Sum(),pixels=includePixels?pixels:null,
                samePower=frame.TotalPowerWatts==replay.Detectors.Single().TotalPowerWatts,
                sameDetector=JsonSerializer.Serialize(trace.Detectors)==JsonSerializer.Serialize(replay.Detectors),
                sameBranches=JsonSerializer.Serialize(trace.Branches)==JsonSerializer.Serialize(replay.Branches),
                sameReconstruction=pixels.SequenceEqual(reconstruction.PowerByWavelength[1]),
                sameParameters=doc.Objects.Select(x=>JsonSerializer.Serialize((object)x.Parameters))
                    .SequenceEqual(reopened.Objects.Select(x=>JsonSerializer.Serialize((object)x.Parameters))),
                sameSettings=JsonSerializer.Serialize(doc.TraceSettings)==JsonSerializer.Serialize(reopened.TraceSettings)});
        }
        foreach(var row in reference.RootElement.GetProperty("captures").EnumerateArray())
        {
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
            Move(2,"emitter");Move(1,"mirror");
            await Check(doc,new {file=row.GetProperty("file").GetString(),step=row.GetProperty("step").GetInt32()},false);
        }
        foreach(var row in controls.RootElement.EnumerateArray())
        {
            var flag=row.GetProperty("flag").GetInt32();var mirror=row.GetProperty("mirroring").GetInt32();
            var polarized=row.GetProperty("polarized").GetBoolean();
            var k=new Vector3D(.12,.06,1);k/=k.Length;
            var source=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {LocalCoordinateSystem=new(new Vector3D(1.2,.8,0)-10*k),Parameters=new SourceRayParameters(LocalDirection:k)
                {Physics=new(new SystemPolarization(false,.6,.8,0,45)){PositiveTimePhaseConvention=true}}};
            var detector=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            {Parameters=new DetectorRectangleParameters(8,6,8,6){PolarizationComponent=flag,Mirroring=(NonSequentialDetectorMirroring)mirror}};
            var document=new NonSequentialDocument("inactive field control",[new("green",550,1,true)],[source,detector],
                traceSettings:new(){UsePolarization=polarized,CoherentDetection=false});
            await Check(document,new {polarized,flag,mirror},true);
        }
        File.WriteAllText(Path.Combine(folder,"power-replay.json"),JsonSerializer.Serialize(reports));
        Console.WriteLine($"Replayed {reports.Count} project round trips. Core {typeof(NonSequentialDocumentTracer).Assembly.Location}");
    }
}

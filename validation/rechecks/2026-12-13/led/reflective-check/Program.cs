using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;

var bin=Path.Combine(args[0],"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(
    args.Length>1 && n.Name=="OpticalSystemDesign.Core"?Path.GetFullPath(args[1]):bin,n.Name+".dll"));
Probe.Run();

static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run()
    {
        foreach(bool polarize in new[]{false,true})
        foreach(string mode in new[]{"absorb","reflect","transmit"})
        {
            var reflect=mode=="reflect";
            var k=new Vector3D(.4,.1,1); k/=k.Length;
            var src=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {Parameters=new SourceRayParameters(LocalDirection:k,PowerWatts:2.5)
                 {Physics=new(new SystemPolarization(false,.6,.8,0,45))}};
            var detector=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            {Parameters=new DetectorRectangleParameters(20,20,61,72,FrontOnly:false,Absorb:mode=="absorb")
                {Polar=new(60,10,reflect)}};
            var doc=new NonSequentialDocument("cap",[new("green",550,1,true)],[src,detector],
                traceSettings:new(){UsePolarization=polarize});
            var trace=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);
            var frame=trace.Detectors.Single();
            var replay=NonSequentialDetectorReconstruction.Reconstruct(doc,trace.Branches).Single();
            var first=trace.Branches.First().Segments.First();
            Console.WriteLine(JsonSerializer.Serialize(new{polarize,mode,first.InteractionKind,
                outgoingZ=first.OutgoingDirection.Z,incidentZ=k.Z,flux=first.Intensity,direct=frame.TotalPowerWatts,reconstructed=replay.TotalPowerWatts}));
        }
    }
}

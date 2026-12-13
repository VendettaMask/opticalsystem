using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;

var bin=Path.Combine(args[0],"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
Probe.Run(args[0]);

static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(string root)
    {
        var folder=Path.Combine(root,"validation/rechecks/2026-12-13/led");
        var materials=Optic.CreateBlank().Materials;
        var records=new List<object>();
        void Record(string kind,int key,int step,NonSequentialDocument doc)
        {
            var physical=new NonSequentialDocumentTracer().Trace(doc,materials);
            var both=NonSequentialPowerComparison.Replay(doc,physical);
            var detector=both.Detectors.Single();
            records.Add(new {kind,key,step,
                physical=both.Segments.Select(s=>s.PhysicalPowerWatts).Append(detector.PhysicalPowerWatts).ToArray(),
                comparison=both.Segments.Select(s=>s.ComparisonPowerWatts).Append(detector.ComparisonPowerWatts).ToArray()});
        }
        var k=new Vector3D(.12,.06,1);k/=k.Length;
        for(int step=0;step<16;step++)
        for(int flag=0;flag<5;flag++)
        {
            var source=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {LocalCoordinateSystem=new(new Vector3D(1.2,.8,0)-(10-.00055*step/16)*k),
                Parameters=new SourceRayParameters(LocalDirection:k)
                {Physics=new(new SystemPolarization(false,.6,.8,0,45)){PositiveTimePhaseConvention=true}}};
            var detector=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            {Parameters=new DetectorRectangleParameters(8,6,8,6){PolarizationComponent=flag}};
            Record("detector",flag,step,new NonSequentialDocument("component",[new("green",550,1,true)],[source,detector],
                traceSettings:new(){UsePolarization=true,CoherentDetection=false}));
        }
        foreach(var (angle,azimuth) in new[]{(60,123),(120,17),(150,72)})
        {
            var import=ZemaxNonSequentialReader.Read(Path.Combine(root,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX"));
            if(!import.CanApply)throw new InvalidDataException(string.Join("\n",import.Diagnostics));
            var doc=import.Document!;
            var source=doc.Objects.Single(o=>o.Parameters is SourceParameters);
            var physics=((SourceParameters)source.Parameters).Physics??new();
            var t=angle*Math.PI/180;var p=azimuth*Math.PI/180;
            var direction=new Vector3D(Math.Sin(t)*Math.Cos(p),Math.Sin(t)*Math.Sin(p),Math.Cos(t));
            var single=source with{Kind=NonSequentialObjectKind.SourceRay,Parameters=new SourceRayParameters(LocalDirection:direction)
                {Physics=physics with {Polarization=new(false,.6,.8,0,45)}}};
            doc.Replace(source.Id,single);
            doc.TraceSettings=doc.TraceSettings with{UsePolarization=true,SplitFresnelRays=false,TraceSurfaceScattering=false,ApplyBulkAbsorption=true};
            var first=new NonSequentialDocumentTracer().Trace(doc,materials).Branches.Single().Segments[0];
            var period=first.WavelengthNanometers*1e-6/first.IncidentField!.RefractiveIndex;
            for(int step=0;step<16;step++)
            {
                doc.Replace(source.Id,single with {LocalCoordinateSystem=single.LocalCoordinateSystem with
                    {Origin=source.LocalCoordinateSystem.Origin+direction*(period*step/16)}});
                Record("led",angle,step,doc);
            }
        }
        File.WriteAllText(Path.Combine(folder,"csharp-predictions.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"Computed {records.Count} local controls");
    }
}

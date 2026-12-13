using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;

var bin=Path.Combine(args[0],"src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving+=(c,n)=>c.LoadFromAssemblyPath(Path.Combine(bin,n.Name+".dll"));
Probe.Run(args[0],args[1],args[2]);
static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Run(string root,string folder,string mode)
    {
        void Write(string name,object reports) => File.WriteAllText(Path.Combine(folder,name+".json"),JsonSerializer.Serialize(reports,new JsonSerializerOptions{WriteIndented=true}));
        var monitors=new List<object>();
        if(mode=="components")
        {
            using var reference=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"native-components.json")));
            foreach(var row in reference.RootElement.EnumerateArray())
            {
                var step=row.GetProperty("step").GetInt32();var distance=row.GetProperty("distance").GetDouble();
                var mirror=row.GetProperty("mirroring").GetInt32();var flag=row.GetProperty("flag").GetInt32();
                var k=new Vector3D(.12,.06,1);k/=k.Length;
                var source=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
                    {LocalCoordinateSystem=new(new Vector3D(1.2,.8,0)-distance*k),Parameters=new SourceRayParameters(LocalDirection:k)
                    {Physics=new(new SystemPolarization(false,.6,.8,0,45)){PositiveTimePhaseConvention=true}}};
                var detector=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
                    {Parameters=new DetectorRectangleParameters(8,6,8,6){PolarizationComponent=flag,Mirroring=(NonSequentialDetectorMirroring)mirror}};
                var doc=new NonSequentialDocument("component control",[new("green",row.GetProperty("wavelength").GetDouble()*1e6,1,true)],[source,detector],
                    traceSettings:new(){UsePolarization=true,CoherentDetection=false});
                var result=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);
                var frame=result.Detectors.Single();
                var referencePixels=row.GetProperty("pixels").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
                var pixels=frame.PowerByWavelength[1];if(referencePixels.Length!=pixels.Count)throw new InvalidDataException();
                var total=Math.Abs(row.GetProperty("power").GetDouble()-frame.TotalPowerWatts);
                var pixel=pixels.Zip(referencePixels,(x,y)=>Math.Abs(x-y)).Max();
                monitors.Add(new{flag,step,mirror,distance,total,pixel,pixels,frame.TotalPowerWatts,pass=Math.Max(total,pixel)<=1e-12});
            }
            Write("component-errors",monitors);
            return;
        }
        using var rays=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,mode,"native-projector-rays.json")));
        foreach(var row in rays.RootElement.EnumerateArray())
        {
            var imported=ZemaxNonSequentialReader.Read(Path.Combine(root,"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx"));
            if(!imported.CanApply)throw new InvalidOperationException(string.Join("\n",imported.Diagnostics));
            var doc=imported.Document!;var emitter=doc.Objects[0];
            Vector3D V(JsonElement a)=>new(a[0].GetDouble(),a[1].GetDouble(),a[2].GetDouble());
            var pos=V(row.GetProperty("position"));var k=V(row.GetProperty("direction"));
            doc.Replace(emitter.Id,emitter with{Kind=NonSequentialObjectKind.SourceRay,LocalCoordinateSystem=new(pos),
                Parameters=new SourceRayParameters(LocalDirection:k,PowerWatts:1,WavelengthNumber:1,LayoutRayCount:1,AnalysisRayCount:1)
                {Physics=new(new SystemPolarization(false,.6,.8,0,45)){PositiveTimePhaseConvention=true}}});
            var trace=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);
            var actual=trace.Branches.Single().Segments;
            var native=row.GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            if(actual.Count!=native.Length)throw new InvalidDataException("Different ray topology");
            double position=0,direction=0,path=0,power=0,opl=0;
            var flights=new List<object>();
            for(var i=0;i<actual.Count;i++)
            {
                var a=actual[i];var n=native[i];var next=native[Math.Min(i+1,native.Length-1)];
                var obj=n.GetProperty("hitObj").GetInt32();
                if(a.ObjectId!=doc.Objects[obj-1].Id)throw new InvalidDataException("Different hit");
                var here=(a.End-new Vector3D(n.GetProperty("x").GetDouble(),n.GetProperty("y").GetDouble(),n.GetProperty("z").GetDouble())).Length;
                var angle=(a.OutgoingDirection-new Vector3D(next.GetProperty("l").GetDouble(),next.GetProperty("m").GetDouble(),next.GetProperty("n").GetDouble())).Length;
                opl+=n.GetProperty("pathLength").GetDouble()*n.GetProperty("index").GetDouble();
                var flux=Math.Abs(a.Intensity-n.GetProperty("intensity").GetDouble());
                position=Math.Max(position,here);direction=Math.Max(direction,angle);power=Math.Max(power,flux);
                path=Math.Max(path,Math.Abs(opl-a.CumulativeOpticalPathLength));
                flights.Add(new{obj,here,angle,flux,a.Intensity,opl,a.CumulativeOpticalPathLength});
            }
            var detectors=new List<object>();
            foreach(var d in row.GetProperty("detectors").EnumerateArray())
            {
                var number=d.GetProperty("number").GetInt32();var frame=trace.Detectors.Single(x=>x.DetectorId==doc.Objects[number-1].Id);
                var expected=new double[d.GetProperty("pixelCount").GetInt32()];
                foreach(var pair in d.GetProperty("pixels").EnumerateObject())expected[int.Parse(pair.Name)]=pair.Value.GetDouble();
                var pixels=frame.PowerByWavelength[1];
                if(expected.Length!=pixels.Count)throw new InvalidDataException("Different grid");
                var pixel=pixels.Zip(expected,(x,y)=>Math.Abs(x-y)).Max();
                var total=Math.Abs(frame.TotalPowerWatts-d.GetProperty("total").GetDouble());
                detectors.Add(new{number,pixel,total,frame.TotalPowerWatts,actual=pixels.Select((v,i)=>(v,i)).Where(q=>q.v!=0).ToDictionary(q=>q.i,q=>q.v)});
            }
            var report=new{control=row.GetProperty("control").GetInt32(),position,direction,path,power,detectors,flights};
            monitors.Add(report);
            Console.WriteLine(JsonSerializer.Serialize(new{report.control,position,direction,path,power}));
        }
        Write(mode+"/paired-comparison",monitors);
    }
}

using System.Text.Json;
using System.Security.Cryptography;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;

// Read a fixed diagnostic prefix, exactly as the million-ray analysis generates it.
// Neither RayCountOverride nor any model, seed or power parameter is changed.
var source=ZemaxNonSequentialReader.Read(args[0]).OpenDocument();
var dll=typeof(NonSequentialDocument).Assembly.Location;
var launch=new Sensor();
var request=new NonSequentialDocumentTraceRequest(OutputMode:NonSequentialTraceOutputMode.SummaryOnly);
try
{
    new NonSequentialDocumentTracer().Trace(source,Optic.CreateBlank().Materials,request,launch);
}
catch(Complete) when(launch.Rays.Count==8192) {}
if(launch.Rays.Count!=8192)throw new Exception("Prefix not captured");
// This specimen has equal 460/570 nm weights, a 0.4 x 0.4 x 0.02 mm
// uniform box centred on (0,0,1.6) and isotropic emission. Locate each
// consecutive 6-draw group in the unmodified public System.Random stream.
var rng = new Random(source.TraceSettings.RandomSeed);
var values=new double[6];
for(int i=0;i<values.Length;i++)values[i]=rng.NextDouble();
long p=0;
foreach(var ray in launch.Rays)
{
    while(ray.Wave!=(values[0]<.5 ? 460:570)
       || ray.Point[0]!=(values[1]-.5)*.4 || ray.Point[1]!=(values[2]-.5)*.4
       || ray.Point[2]!=1.6+(values[3]-.5)*.02)
    {
        if(++p>10000000)throw new Exception("Unmatched source coordinates");
        Array.Copy(values,1,values,0,5);
        values[5]=rng.NextDouble();
    }
    ray.Cursor=p;
    var shift=ray.End.Zip(ray.Point,(a,b)=>a-b).ToArray();
    var length=Math.Sqrt(shift.Sum(v=>v*v));
    double nz=2*values[4]-1, rho=Math.Sqrt(1-nz*nz), azimuth=2*Math.PI*values[5];
    double[] expected=[rho*Math.Cos(azimuth),rho*Math.Sin(azimuth),nz];
    ray.DirectionDifference=shift.Zip(expected,(a,b)=>Math.Abs(a/length-b)).Max();
    for(int i=0;i<values.Length;i++)values[i]=rng.NextDouble();
    p+=6;
}
File.WriteAllText(args[1],JsonSerializer.Serialize(new {
    hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll))),source.TraceSettings,launch.Rays
}));
sealed class Complete:Exception {}
sealed class Sensor:INonSequentialTraceSink
{
    public List<Root> Rays=new();
    public void OnBranch(NonSequentialRayBranch branch)
    {
        if(branch.Segments.Count==0)throw new Exception("Missing launch segment");
        var s=branch.Segments[0];
        if(Rays.Count==0 || !Rays[^1].Point.SequenceEqual([s.Start.X,s.Start.Y,s.Start.Z]))
        {
            if(Rays.Count==8192)throw new Complete();
            Rays.Add(new Root {Point=[s.Start.X,s.Start.Y,s.Start.Z],Wave=s.WavelengthNanometers,End=[s.End.X,s.End.Y,s.End.Z]});
        }
        var item=Rays[^1];
        item.Branches++;
        item.Segments+=branch.Segments.Count;
        foreach(var p in branch.Segments)if(p.InteractionKind is {} kind&&kind.ToString().StartsWith("Diffuse")){item.HasDiffuse=true;break;}
    }
}
sealed class Root
{
    public long Cursor {get;set;}
    public double DirectionDifference {get;set;}
    public double[] Point {get;set;}
    public double[] End {get;set;}
    public double Wave {get;set;}
    public int Branches {get;set;}
    public int Segments {get;set;}
    public bool HasDiffuse {get;set;}
}

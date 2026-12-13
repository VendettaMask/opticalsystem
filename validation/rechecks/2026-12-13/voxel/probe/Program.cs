using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Backend;
using System.Text.Json;
using System.Security.Cryptography;
using System.IO.Compression;
var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(NonSequentialDocument).Assembly.Location)));
var file=Directory.GetFiles("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous","Voxel detector for*ZMX").Single();
var import=ZemaxNonSequentialReader.Read(file);
Console.WriteLine(string.Join("\n",import.Diagnostics));
if(!import.CanApply)throw new Exception("import");
var scene=import.Document!;
var optic=Optic.CreateBlank();
var original=scene.Clone();
var detector=scene.Objects.Single(o=>o.Parameters is DetectorVolumeParameters);
var mirror=scene.Objects[2];
scene.Replace(detector.Id,detector with {Parameters=((DetectorVolumeParameters)detector.Parameters) with{HalfWidthX=1.4}});
scene.Replace(mirror.Id,mirror with {Parameters=((CylindricalSurfaceParameters)mirror.Parameters) with{Radius=-2.1}});
Console.WriteLine(JsonSerializer.Serialize(scene.TraceSettings));
await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:scene),"edited.staropt");
var reopened=(await StarOptProjectStore.LoadAsync("edited.staropt")).NonSequentialDocument!;
if(!Equals(reopened.FindObject(mirror.Id).Parameters,scene.FindObject(mirror.Id).Parameters)||!Equals(reopened.FindObject(detector.Id).Parameters,scene.FindObject(detector.Id).Parameters))throw new Exception("roundtrip");
var tracer=new NonSequentialDocumentTracer();
var references=new []{("original",original),("edited",scene),("reopened",reopened)};
if(args.Contains("db")){
 foreach(var key in new[]{"sample","polar-original","polar-edited","continued-original","continued-edited"}){
 var doc=key.EndsWith("edited")?scene:original;var accum=NonSequentialVolumeAccumulator.Create(doc).Single();
 using var fileIn=new BufferedStream(File.OpenRead(key+".ZRD"),1<<20);
 using var reader=new BinaryReader(fileIn);
 if(reader.ReadInt32()!=2005)throw new Exception("format");reader.ReadInt32();
 var rec=new byte[240];
 long count=0,segments=0;
 while(fileIn.Position<fileIn.Length){
  count++;int n=reader.ReadInt32();Vector3D a=default;
  for(int i=0;i<n;i++){
   fileIn.ReadExactly(rec);
   int inside=BitConverter.ToInt32(rec,20);
   var b=new Vector3D(BitConverter.ToDouble(rec,56),BitConverter.ToDouble(rec,64),BitConverter.ToDouble(rec,72));
   if(i>0&&(inside==5||inside==6)){
      double end=BitConverter.ToDouble(rec,136);
      double start=inside==6&&key.StartsWith("polar")?end/Math.Pow(.996, BitConverter.ToDouble(rec,128)/25):end;
      accum.Add(a,b,end,1,i==1,start);
   }
   a=b;segments++;
  }
 }
 var f=accum.ToFrame();Save("events-"+key+".gz",f);
 Console.WriteLine($"{key} {count} {segments} {f.TotalPowerWatts:R}");
 }
}
foreach(var (tag,doc) in references){
 if(!args.Contains(tag))continue;
 var watch=System.Diagnostics.Stopwatch.StartNew();
 var geo=doc.Objects.Select(o=>new{o.Kind,faces=NonSequentialDisplayGeometry.LocalFaces(doc,o).Length}).ToArray();
 var work=new Count();
 var trace=tracer.Trace(doc,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly){Progress=work});
 if (work.LaunchedRays!=2_000_000)throw new Exception("count");
 var f=trace.Detectors.Single();
 var result=new{hash,import.SourceSha256,geo,work.LaunchedRays,trace.TotalBranchCount,trace.TotalSegmentCount,trace.EnergyBalance,f.PixelsX,f.PixelsY,f.VolumeSlices,f.TotalPowerWatts,elapsed=watch.Elapsed.TotalSeconds};
 Console.WriteLine(JsonSerializer.Serialize(result));
 File.WriteAllText("core-"+tag+".json",JsonSerializer.Serialize(result));
 Save("core-"+tag+".gz",f);
}
static void Save(string path,NonSequentialDetectorFrame f){
 using var writer = new BinaryWriter(new GZipStream(File.Create(path),CompressionMode.Compress));
 foreach(var w in f.PowerByWavelength.Single().Value)writer.Write(w);
 foreach(var w in f.VolumeAbsorptionByWavelength!.Single().Value)writer.Write(w);
}
sealed class Count:IProgress<NonSequentialTraceProgress>{
 public long LaunchedRays;
 public void Report(NonSequentialTraceProgress p)=>LaunchedRays=p.LaunchedRays;
}

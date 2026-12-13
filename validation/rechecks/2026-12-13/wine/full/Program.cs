using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using System.Text.Json;
using OpticalSystemDesign.Core.Serialization;
using System.Security.Cryptography;
var result=ZemaxNonSequentialReader.Read(args[0]);
Console.WriteLine(JsonSerializer.Serialize(result.Diagnostics,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
if(!result.CanApply)throw new Exception("import");
var doc=result.OpenDocument();var mat=Optic.CreateBlank().Materials;
var z=doc.Objects[1];
var src=doc.Objects[3];
Console.WriteLine(JsonSerializer.Serialize(src.Parameters));
Console.WriteLine(JsonSerializer.Serialize(doc.TraceSettings));
Console.WriteLine(JsonSerializer.Serialize(doc.Wavelengths));
var tracer=new NonSequentialDocumentTracer();
var layout=tracer.Trace(doc,mat,new(NonSequentialTracePurpose.Layout));
Console.WriteLine("layout "+layout.Branches.Count);

var prof=(FreeformZParameters)z.Parameters;
var controls=prof.Points.ToArray();controls[1]=new(controls[1].Z,4.65);
var original=doc;
var archive=Path.Combine(args[1],"bin","source.staropt");
await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),archive);
var edited=(await StarOptProjectStore.LoadAsync(archive)).NonSequentialDocument!;
edited.Replace(z.Id,z with{Parameters=new FreeformZParameters(controls,prof.Solid,prof.Material,prof.Behavior)});
var output=Path.Combine(args[1],"bin","updated.staropt");
await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:edited),output);
var reopened=(await StarOptProjectStore.LoadAsync(output)).NonSequentialDocument!;
var scenes=new Dictionary<string,NonSequentialDocument>{{"original",original},{"edited",edited},{"reopened",reopened}};
Parallel.ForEach(scenes,p=>{
var state=p.Key;
var model=p.Value;
var clock=System.Diagnostics.Stopwatch.StartNew();
var count=NonSequentialDocumentTracer.SourceRayCount(model);
if(count!=27100000)throw new Exception(count.ToString());
var trace=new NonSequentialDocumentTracer().Trace(model,Optic.CreateBlank().Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly),new Watch(state));
var det=trace.Detectors.Single();
var powers=det.PowerByWavelength.Values.Aggregate(new double[det.PixelsX*det.PixelsY],(a,b)=>{for(var i=0;i<a.Length;i++)a[i]+=b[i];return a;});
var hist=det.HitCountByWavelength!.Values.Sum(bin=>bin.Sum());
var sig=System.Runtime.InteropServices.MemoryMarshal.AsBytes(powers.AsSpan()).ToArray();
var sha=Convert.ToHexString(SHA256.HashData(sig));
File.WriteAllBytes(Path.Combine(args[1],"bin",state+"-local.bin"),sig);
using var read=new BinaryReader(new System.IO.Compression.GZipStream(File.OpenRead(Path.Combine(args[1],
    (state=="original"?"original":"edited")+"-full-native.bin.gz")),System.IO.Compression.CompressionMode.Decompress));
double peak=0,mae=0,refPower=0;
foreach(var x in powers){
var y=read.ReadDouble();peak=Math.Max(peak,Math.Abs(x-y));mae+=Math.Abs(x-y);refPower+=y;
}
var summary=JsonSerializer.Serialize(new{state,count,hist,trace.EnergyBalance,trace.TotalSegmentCount,trace.TotalBranchCount,sha,refPower,mae=mae/powers.Length,peak,elapsed=clock.Elapsed.TotalSeconds});
File.WriteAllText(Path.Combine(args[1],state+"-full-run.json"),summary);
Console.WriteLine(summary);
});
if(!File.ReadAllBytes(Path.Combine(args[1],"bin","edited-local.bin")).SequenceEqual(File.ReadAllBytes(Path.Combine(args[1],"bin","reopened-local.bin"))))throw new Exception("Roundtrip mismatch");
sealed class Watch(string state):INonSequentialTraceSink{
int i;
public void OnBranch(NonSequentialRayBranch b){
if(++i%1000000==0)Console.WriteLine($"{DateTime.Now:HH:mm:ss} {state} {i}");
}
}
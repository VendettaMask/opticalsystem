using System.Text.Json;
using System.Security.Cryptography;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Raytrace;
string Sha(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
var read=ZemaxNonSequentialReader.Read(args[0]);
Console.WriteLine($"{Sha(args[0])} {read.CanApply}");
foreach(var d in read.Diagnostics.Where(x=>x.Blocking).Take(12))Console.WriteLine(d);
if(!read.CanApply)return 1;
var model=read.Document!;
var optic=Optic.CreateBlank();
var edited=model.Clone();
var b=edited.Objects[2];
var pl=b.Parameters.BulkScatter!.Photoluminescence!;
Console.WriteLine($"Original density {pl.DensityPerCubicCentimeter:R}; mean path at 470nm {pl.MeanFreePath(470):R}; {JsonSerializer.Serialize(model.TraceSettings)}");
edited.Replace(b.Id,b with{Parameters=b.Parameters with{BulkScatter=pl.WithMedium(pl.ExtinctionCoefficient,pl.ExtinctionNanometers,pl.DensityPerCubicCentimeter/2).AsBulk()}});
var project=Path.Combine(args[1],"temp","edited.staropt");
await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:edited),project);
var opened=(await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
if(JsonSerializer.Serialize(opened.Objects[2].Parameters)!=JsonSerializer.Serialize(edited.Objects[2].Parameters))throw new Exception("Photoluminescence settings");
var watch=System.Diagnostics.Stopwatch.StartNew();
foreach(var (phase,doc) in new[]{("original",model),("edited",edited),("reopened",opened)}){
 var capture=new Count();
 var q=new NonSequentialDocumentTracer().Trace(doc,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly),capture);
 var geometry=doc.Objects.Select(o=>new{o.Kind,faces=NonSequentialDisplayGeometry.LocalFaces(doc,o).Length}).ToArray();
 var result=new{core=Sha(typeof(NonSequentialDocument).Assembly.Location),read.SourceSha256,q.TotalBranchCount,q.TotalSegmentCount,q.EnergyBalance,geometry,
    capture.Launched,capture.Scattered,capture.MoreThanOne,capture.Changed,capture.Terminated,
    detectors=q.Detectors.Select(x=>new{x.PixelsX,x.PixelsY,x.TotalPowerWatts,x.SpectralPowerWatts,
      rgb=NonSequentialColorimetry.DetectorRgb(x,doc),flux=x.PowerByWavelength,hits=x.HitCountByWavelength})};
 var data=JsonSerializer.Serialize(result);
 var file=Path.Combine(args[1],"local-"+phase+".json");File.WriteAllText(file,data);
 Console.WriteLine($"{phase} {watch.Elapsed.TotalSeconds:F2}s {q.TotalBranchCount} {q.TotalSegmentCount} {capture.Launched} {capture.Scattered} {capture.Changed} {capture.MoreThanOne} {JsonSerializer.Serialize(q.EnergyBalance)} {Sha(file)}");
 if(capture.Launched!=2_500_000 || capture.Changed==0)throw new Exception("Scatter count");
 if(phase=="reopened"&&File.ReadAllText(Path.Combine(args[1],"local-edited.json"))!=data)throw new Exception("Not identical after reload");
}
return 0;
sealed class Count:INonSequentialTraceSink {
 public int Launched,Scattered,MoreThanOne,Changed;
 public Dictionary<string,int> Terminated=new();
 public void OnBranch(NonSequentialRayBranch branch){
  if(branch.ParentId==null&& ++Launched%250000==0)Console.WriteLine($"{DateTime.Now:T} {Launched} {Scattered} {Changed}");
  var n=0;
  foreach(var s in branch.Segments)if(s.InteractionKind==RayInteractionKind.VolumeScattered)n++;
  if(n>0)Scattered++;
  if(n>1)MoreThanOne++;
  if(branch.WavelengthNanometers>499)Changed++;
  var k=branch.TerminationReason.ToString();
  Terminated[k]=1+Terminated.GetValueOrDefault(k);
 }
}

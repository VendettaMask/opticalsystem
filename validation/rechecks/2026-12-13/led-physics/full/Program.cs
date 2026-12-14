using System.Text.Json;
using System.Security.Cryptography;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
var app=Path.GetFullPath("../../../../src/OpticalSystemDesign.App");
var output = Environment.GetEnvironmentVariable("OPTICAL_LED_OUTPUT") ?? "after";
Directory.CreateDirectory(output);
var dll=typeof(NonSequentialDocument).Assembly.Location;
var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll)));
foreach(var key in new[]{"led"})
{
 var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".staropt");
 try
 {
 var name=key=="led"?"led_model.ZMX":"simple LXHL-BD01 LED model.ZMX";
 var read=ZemaxNonSequentialReader.Read(Path.Combine(app,"Assets/NonSequentialExamples/Sources",name));
 var doc=read.Document!;var original=doc.Clone();
 var d=doc.Objects.Single(o=>o.Parameters is DetectorRectangleParameters);
 var p=(DetectorRectangleParameters)d.Parameters;
 doc.Replace(d.Id,d with{Parameters=p with{WidthMillimeters=22, HeightMillimeters=22,Polar=p.Polar is {} polar?polar with{RadiusMillimeters=11}:null}});
 var optic=Optic.CreateBlank();
 await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),file);
 var loaded=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
 if(!loaded.Wavelengths.SequenceEqual(doc.Wavelengths)||!loaded.InactiveSystemWavelengths!.SequenceEqual(doc.InactiveSystemWavelengths!)||!Equals(loaded.FindObject(d.Id).Parameters,doc.FindObject(d.Id).Parameters))throw new Exception("wavelength or parameter mismatch");
 string? edited=null;
 foreach(var (stage,run) in new[]{("fixed",original),("edited",doc),("reopened",loaded)}.Where(t=>args.Length==0||args.Contains(t.Item1)))
 {
 var watch=System.Diagnostics.Stopwatch.StartNew();
 var geometry=run.Objects.Select(o=>new {o.Name,faces=NonSequentialDisplayGeometry.LocalFaces(run,o).Length}).ToArray();
 var work=new Count();
 var r=new NonSequentialDocumentTracer().Trace(run,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly){Progress=work});
 if(work.LaunchedRays!=1000000)throw new Exception("ray count");
 var outdata=JsonSerializer.Serialize(new {name,hash,read.SourceSha256,run.Wavelengths,run.InactiveSystemWavelengths,geometry,work.LaunchedRays,r.TotalBranchCount,r.EnergyBalance,detectors=r.Detectors.Select(det=>new{det.PixelsX,det.PixelsY,det.TotalPowerWatts,flux=det.PowerByWavelength,hits=det.HitCountByWavelength})});
 File.WriteAllText(Path.Combine(output, $"full-{stage}.json"),outdata);
 Console.WriteLine($"{key} {stage} {watch.Elapsed.TotalSeconds:F2}s {r.EnergyBalance.DetectorPowerWatts:R} W {hash}");
 if(stage=="edited")edited=outdata;
 if(stage=="reopened"&&edited is not null&&edited!=outdata)throw new Exception("reopened trace mismatch");
 }
 }
 finally{if(File.Exists(file))File.Delete(file);}
}
sealed class Count:IProgress<NonSequentialTraceProgress>
{
 public long LaunchedRays;
 public void Report(NonSequentialTraceProgress p)=>LaunchedRays=p.LaunchedRays;
}

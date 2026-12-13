using System.Text.Json;
using System.Security.Cryptography;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
var assets=Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Birefringence");
var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(NonSequentialDocument).Assembly.Location)));
if(hash!="A21EB5B7509092A9BE50E2F48BFA07C3C37CB7A3BC43099294E18B6209CA8926")throw new Exception("Wrong Core binary");
var results=new List<object>();
foreach(var key in new[]{"prism","disp","cube"})
{
 using var previous=JsonDocument.Parse(File.ReadAllBytes(key+"-full.json"));
 var z=previous.RootElement;
 var read=ZemaxNonSequentialReader.Read(Path.Combine(assets,z.GetProperty("name").GetString()!));
 if(!read.CanApply||read.SourceSha256!=z.GetProperty("SourceSha256").GetString())throw new Exception("source");
 var doc=read.Document!;
 var optic=Optic.CreateBlank();var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".staropt");
 try{
 await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),file);
 var loaded=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
 foreach(var run in new[]{doc,loaded})
 {
 var t=System.Diagnostics.Stopwatch.StartNew();var work=new Count();
 var r=new NonSequentialDocumentTracer().Trace(run,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly){Progress=work});
 if(work.LaunchedRays!=z.GetProperty("rays").GetInt32())throw new Exception("ray count");
 var err=new List<object>();
 foreach(var (d,i) in r.Detectors.Select((v,i)=>(v,i)))
 {
 var original=z.GetProperty("detectors")[i];
 var core=Enumerable.Range(0,d.PixelsX*d.PixelsY).Select(j=>d.PowerByWavelength.Values.Sum(p=>p[j])).ToArray();
 var grid=original.GetProperty("grid").EnumerateArray().Select(g=>g.GetDouble()).ToArray();
 if(grid.Length!=core.Length)throw new Exception("grid shape");
 var max=grid.Zip(core).Max(p=>Math.Abs(p.First-p.Second));
 if(max!=0)throw new Exception($"grid changed {max}");
 err.Add(new{i,d.PixelsX,d.PixelsY,d.TotalPowerWatts,deltaVsArchived=max});
 }
 if(r.TotalBranchCount!=z.GetProperty("TotalBranchCount").GetInt64()||JsonSerializer.Serialize(r.EnergyBalance)!=z.GetProperty("EnergyBalance").GetRawText())
    throw new Exception("energy");
 results.Add(new{key,reopened=run==loaded,hash,read.SourceSha256,work.LaunchedRays,r.TotalBranchCount,r.EnergyBalance,detectors=err});
 Console.WriteLine($"{key} {t.Elapsed.TotalSeconds:F3}s {work.LaunchedRays} rays {r.TotalBranchCount} branches; grids and balance unchanged");
 File.WriteAllText("official12/confirm.json",JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
 }
 }finally{File.Delete(file);}
}
sealed class Count:IProgress<NonSequentialTraceProgress>
{
 public long LaunchedRays;
 public void Report(NonSequentialTraceProgress p)=>LaunchedRays=p.LaunchedRays;
}

using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
var assets=Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Birefringence");
var external=args[0] is "system" or "allrows";
var refdata=JsonDocument.Parse(File.ReadAllBytes(external?"active.json":"report.json"));
if(external)assets=Path.GetDirectoryName(assets)!;
if(args[0]=="controls"){Compare.Run();return;}
if(args[0]=="tables"){ await Waves.Run(Path.GetDirectoryName(assets)!,args.Length>1); return; }
foreach(var key in args.Skip(1))
{
 try
 {
 var name=refdata.RootElement.GetProperty("cases").GetProperty(key).GetProperty(external?"file":"source").GetString()!;
 var read=ZemaxNonSequentialReader.Read(Path.Combine(assets,name));
 if(args[0]=="allrows")
     read=ZemaxNonSequentialReader.Parse(string.Join("\n",read.Records.Where(r=>r.Keyword!="FTYP").Select(r=>r.Original)),
          Path.GetFileName(name),Path.GetDirectoryName(Path.Combine(assets,name)));
 Console.WriteLine($"{key}: {read.CanApply} "+string.Join(" ",read.Diagnostics.Select(d=>d.Code+" "+d.Message)));
 if(!read.CanApply)continue;
 var doc=read.Document!;
 foreach(var o in doc.Objects)Console.WriteLine($"{o.Name} {o.Parameters.GetType()} {o.Parameters.Waveplate}");
 var optic=Optic.CreateBlank();var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".staropt");
 try{
 await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),file);
 var loaded=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
 string? previous=null;
 foreach(var run in new[]{doc,loaded})
 {
 var t=System.Diagnostics.Stopwatch.StartNew();
 var check=args[0]=="check";
 var result=new NonSequentialDocumentTracer().Trace(run,optic.Materials,new(OutputMode:check?NonSequentialTraceOutputMode.InMemory:NonSequentialTraceOutputMode.SummaryOnly,RayCountOverride:check?8:null));
 var detectors=result.Detectors.Select(d=>new {d.DetectorName,d.PixelsX,d.PixelsY,d.TotalPowerWatts,
    grid=Enumerable.Range(0,d.PixelsX*d.PixelsY).Select(i=>d.PowerByWavelength.Values.Sum(p=>p[i])).ToArray()});
 var output=JsonSerializer.Serialize(new {name,read.SourceSha256,rays=NonSequentialDocumentTracer.SourceRayCount(run),result.TotalBranchCount,result.EnergyBalance,detectors});
 Console.WriteLine($"{key} {t.Elapsed.TotalSeconds:F3}s {result.TotalBranchCount} {result.EnergyBalance}");
 if(args[0]=="allrows"){File.WriteAllText($"{key}-allrows.json",output);break;}
 if(previous!=null&&previous!=output)throw new Exception("reopen mismatch");
 if(check)File.WriteAllText($"{key}-segments.json",JsonSerializer.Serialize(result.Branches));
 if(previous!=null)File.WriteAllText($"{key}-{args[0]}.json",output);
 previous=output;
 }
 }finally{File.Delete(file);}
 }catch(Exception ex){Console.WriteLine(ex);}
}

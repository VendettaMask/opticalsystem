using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
var assets=Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
var refdata=JsonDocument.Parse(File.ReadAllBytes("rect.json"));
foreach(var key in args)
{
 var name=key=="cube"?@"Birefringence\Imaging through Birefringent Cube.ZMX":refdata.RootElement.GetProperty("cases").GetProperty(key).GetProperty("file").GetString()!;
 var read=ZemaxNonSequentialReader.Read(Path.Combine(assets,name));
 Console.WriteLine($"{key}: {read.CanApply} "+string.Join(" ",read.Diagnostics.Select(d=>d.Code+" "+d.Message)));
 if(!read.CanApply)continue;
 var optic=Optic.CreateBlank();
 foreach(var variant in new[]{"legacy","chord","active"})
 {
    var doc=variant=="active"?read.Document!:ZemaxNonSequentialReader.Parse(
        string.Join("\n",read.Records.Where(r=>r.Keyword!="FTYP").Select(r=>r.Original)),
        Path.GetFileName(name),Path.GetDirectoryName(Path.Combine(assets,name))).Document!;
    RectVariant.Enabled = variant!="legacy";
    var watch=System.Diagnostics.Stopwatch.StartNew();
    var result=new NonSequentialDocumentTracer().Trace(doc,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly));
    var detectors=result.Detectors.Select(d=>new {d.DetectorName,d.PixelsX,d.PixelsY,d.TotalPowerWatts,
        grid=Enumerable.Range(0,d.PixelsX*d.PixelsY).Select(i=>d.PowerByWavelength.Values.Sum(p=>p[i])).ToArray()});
    var output=JsonSerializer.Serialize(new {name,read.SourceSha256,rays=NonSequentialDocumentTracer.SourceRayCount(doc),result.TotalBranchCount,result.EnergyBalance,detectors});
    File.WriteAllText($"{key}-{(key=="cube"&&variant=="legacy"?"allslots":variant)}.json",output);
    Console.WriteLine($"{key} {variant} {watch.Elapsed.TotalSeconds:F3}s {result.TotalBranchCount} {result.EnergyBalance}");
 }
}
internal static class RectVariant { internal static bool Enabled; }

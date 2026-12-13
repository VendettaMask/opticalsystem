using System.Text.Json;
using System.IO.Compression;
using System.Security.Cryptography;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
var assets=Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/LightningTrace");
var paths = Directory.GetFiles(assets,"*.ZMX").Order().ToArray();
if(args.Contains("controls")){Paired.Run(paths);return;}
foreach(var (key,path) in new[]{("demo",paths[1]),("opt",paths[2])})
{
 try{
 var read=ZemaxNonSequentialReader.Read(path);
 Console.WriteLine($"{key}: {read.CanApply} "+string.Join(" ",read.Diagnostics.Select(d=>d.Code+" "+d.Message).Distinct()));
 if(!read.CanApply)continue;
 var doc=read.Document!;
 var optic=Optic.CreateBlank();
 var file=Path.GetFullPath(key+".staropt");
 var detector=doc.Objects.Last();var parameters=(DetectorRectangleParameters)detector.Parameters;
 var original=doc.Clone();
 doc.Replace(detector.Id,detector with{Parameters=parameters with{WidthMillimeters=parameters.WidthMillimeters*.9}});
 await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),file);
 var loaded=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
 string? prev=null;
 foreach(var (kind,run) in new[]{("original",original),("edited",doc),("reopened",loaded)})
 {
   if(run.OriginalDesign?.Sha256!=read.SourceSha256||!Convert.FromBase64String(run.OriginalDesign.OriginalFileBase64).AsSpan().SequenceEqual(File.ReadAllBytes(path)))throw new Exception("Source not preserved");
   var meshes=run.Objects.Select((o,i)=>new{index=i+1,kind=o.Kind.ToString(),faces=NonSequentialDisplayGeometry.LocalFaces(run,o)}).ToArray();
   var geometry=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(meshes)));
   var counts=meshes.Select(m=>new{m.index,m.kind,faces=m.faces.Count()}).ToArray();
   Console.WriteLine($"{kind} geometry: "+string.Join(", ",counts.Select(t=>t.kind+"="+t.faces)));
   if(args.Contains("short")) continue;
   var t=System.Diagnostics.Stopwatch.StartNew();
   var result=new NonSequentialDocumentTracer().Trace(run,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly));
   var d=result.Detectors.Single();
   var grid=new double[d.PixelsX*d.PixelsY];
   foreach(var (index,plane) in d.PowerByWavelength){
      var scale=key=="demo"?1:683*NonSequentialColorimetry.Response(run.Wavelengths[index-1].Nanometers).Y;
      for(int j=0;j<grid.Length;j++)grid[j]+=scale*plane[j];
   }
   var bytes=System.Runtime.InteropServices.MemoryMarshal.AsBytes(grid.AsSpan()).ToArray();
   using(var writer=new GZipStream(File.Create($"core-{key}-{kind}.bin.gz"),CompressionLevel.Optimal))writer.Write(bytes);
   var hash=Convert.ToHexString(SHA256.HashData(bytes));
   var output=JsonSerializer.Serialize(new{read.SourceSha256,read.Diagnostics,read.FileName,run.OriginalDesign.HasDormantCoatings,
      run.TraceSettings,rays=NonSequentialDocumentTracer.SourceRayCount(run),result.TotalBranchCount,result.EnergyBalance,counts,geometry,
      width=((DetectorRectangleParameters)run.Objects.Last().Parameters).WidthMillimeters,d.PixelsX,d.PixelsY,d.TotalPowerWatts,
      power=grid.Sum(),nonzero=grid.Count(v=>v>0),hash},new JsonSerializerOptions{WriteIndented=true});
   Console.WriteLine($"{key}/{kind}: {t.Elapsed.TotalSeconds:F3}s, {grid.Sum():G17}, {result.TotalBranchCount}, {result.EnergyBalance}");
   File.WriteAllText($"core-{key}-{kind}.json",output);
   if(kind=="edited")prev=output;
   if(kind=="reopened"&&prev!=output) throw new Exception("reopen mismatch");
 }
 }catch(Exception ex){Console.WriteLine(ex);Environment.ExitCode=1;}
}

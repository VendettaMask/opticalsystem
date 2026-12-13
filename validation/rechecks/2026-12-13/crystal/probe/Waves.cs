using System.Text.Json;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

internal static class Waves
{
 public static async Task Run(string root, bool full)
 {
  using var cases=JsonDocument.Parse(File.ReadAllBytes("waves.json"));
  var all=new SortedDictionary<string,object>();
  var options=new NonSequentialDocumentTraceRequest(full ? NonSequentialTracePurpose.Analysis : NonSequentialTracePurpose.Layout,
       OutputMode:NonSequentialTraceOutputMode.SummaryOnly);
  string Result(NonSequentialDocument doc)
  {
   var count=NonSequentialDocumentTracer.SourceRayCount(doc,options);
   if(count==0)return "no source";
   var trace=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials,options);
   return JsonSerializer.Serialize(new {count,trace.TotalBranchCount,trace.EnergyBalance,detectors=trace.Detectors.Select(d=>new{
     d.TotalPowerWatts,d.PixelsX,d.PixelsY,bins=d.PowerByWavelength.OrderBy(k=>k.Key).Select(p=>new{
       p.Key,hash=Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(p.Value.ToArray().AsSpan())))})})});
  }
  foreach(var pair in cases.RootElement.GetProperty("cases").EnumerateObject())
  {
   var status=new Dictionary<string,object>();
   all[pair.Name]=status;
   var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".staropt");
   try {
    var item=pair.Value;
    var read=ZemaxNonSequentialReader.Read(Path.Combine(root,pair.Name));status["canApply"]=read.CanApply;
    if(!read.CanApply)status["diagnostics"]=read.Diagnostics.Where(d=>d.Blocking).ToArray();
    var doc=read.OpenDocument();
    var active=item.GetProperty("active").GetInt32();
    var expected=item.GetProperty("native").EnumerateArray().ToArray();
    var raw=item.GetProperty("slots").EnumerateArray().ToArray();
    bool Same(JsonElement p,NonSequentialWavelength q)=>Math.Abs(p[0].GetDouble()*1e3-q.Nanometers)<1e-9&&Math.Abs(p[1].GetDouble()-q.Weight)<1e-10;
    status["sha"]=read.SourceSha256;
    status["match"]=string.Equals(read.SourceSha256,item.GetProperty("sha").GetString(),StringComparison.OrdinalIgnoreCase)
       && expected.Length==active && doc.Wavelengths.Count>=active && expected.Select((p,i)=>Same(p,doc.Wavelengths[i])).All(b=>b);
    status["active"]=active;
    status["extraSourceBands"]=doc.Wavelengths.Count-active;
    status["stored"]=read.CanApply ? doc.InactiveSystemWavelengths is {} inactive&&inactive.Count==raw.Length-active&&raw.Skip(active).Select((p,i)=>Same(p,inactive[i])).All(b=>b)
       : doc.ZemaxSource is not null;
    if(pair.Name.Contains("Extraordinary dispersion"))
    {
     var original=string.Join("\n",read.Records.Where(r=>r.Keyword!="FTYP").Select(r=>r.Original));
     var legacy=ZemaxNonSequentialReader.Parse(original).Document!;
     status["noFtyp"]=legacy.InactiveSystemWavelengths==null&&legacy.Wavelengths.Take(24).SequenceEqual(doc.Wavelengths.Take(2).Concat(doc.InactiveSystemWavelengths!));
     var json=JsonSerializer.Serialize(doc);
     var reopened=JsonSerializer.Deserialize<NonSequentialDocument>(json)!.Clone();
     status["json"]=reopened.Wavelengths.SequenceEqual(doc.Wavelengths)&&reopened.InactiveSystemWavelengths!.SequenceEqual(doc.InactiveSystemWavelengths!);
    }
    var runs=new List<object>();status["runs"]=runs;
    for(int i=0;i<(doc.TextConfigurations?.Count??1);i++)
    {
      if(doc.TextConfigurations!=null)doc.SelectTextConfiguration(i);
      await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),file);
      var loaded=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
      var same=doc.Wavelengths.SequenceEqual(loaded.Wavelengths)&&(doc.InactiveSystemWavelengths??[]).SequenceEqual(loaded.InactiveSystemWavelengths??[])
        && doc.TextConfigurations?.ActiveIndex==loaded.TextConfigurations?.ActiveIndex;
      var before=read.CanApply?Result(doc):"blocked";
      var after=read.CanApply?Result(loaded):"blocked";
      runs.Add(new {i,same,replay=before==after,before});
    }
   }catch(Exception e){status["error"]=e.ToString();}
   finally{if(File.Exists(file))File.Delete(file);}
   Console.WriteLine($"{all.Count} {pair.Name} {status.GetValueOrDefault("error")}");
   File.WriteAllText(full?"analysis-tables.json":"tables.json",JsonSerializer.Serialize(all,new JsonSerializerOptions {WriteIndented=true}));
  }
 }
}

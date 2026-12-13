using System.Text.Json;
using System.Security.Cryptography;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
var root=Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(NonSequentialDocument).Assembly.Location)));
var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".staropt");
using var native=JsonDocument.Parse(File.ReadAllBytes("mems/report.json"));
try
{
 var loaded=ZemaxNonSequentialReader.Read(Path.Combine(root,"Miscellaneous/MEMS device.zmx"));
 var doc=loaded.Document!;
 var item=doc.Objects.Single(o=>o.Parameters is MemsMirrorParameters);
 var optic=Optic.CreateBlank();
 var report=new List<object>();var t=new NonSequentialDocumentTracer();
 foreach(var pair in native.RootElement.GetProperty("cases").EnumerateObject())
 {
   var p=pair.Value.GetProperty("loaded");var key=pair.Name;
   var param=new MemsMirrorParameters(p[0].GetInt32(),p[1].GetInt32(),p[2].GetDouble(),p[3].GetDouble(),-p[4].GetDouble(),-p[5].GetDouble(),-p[6].GetDouble(),-p[7].GetDouble(),p[8].GetInt32(),[p[9].GetInt32()]);
   if(args.Contains("simulate"))doc.Replace(item.Id,item with{Parameters=param});
   else if(key!="original")
   {
       var text="MODE NSC\nUNIT MM\nWAVM 1 1 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\nNSOH NSC_DMDT 0 0\nNSOP 0 0 100 0 0 0 MIRROR\n"+
           string.Join("\n",p.EnumerateArray().Select((e,i)=>$"NSOD {i+1} {e.GetRawText()}"));
       var control=ZemaxNonSequentialReader.Parse(text);
       if(!control.CanApply)throw new Exception(string.Join("\n",control.Diagnostics));
       doc=control.Document!;
       item=doc.Objects.Single();
   }
   using var records=JsonDocument.Parse(File.ReadAllBytes("mems/"+key+"-rays.json"));
   int hitErrors=0,n=0,hits=0;double maxZ=0,maxDirection=0;
   foreach(var ray in records.RootElement.GetProperty("rays").EnumerateArray())
   {
     n++;
     var segments=ray.GetProperty("segments");var src=segments[0];
     var trace=t.Trace(doc,optic.Materials,new(DirectRay:new(new(src.GetProperty("x").GetDouble(),src.GetProperty("y").GetDouble(),0),new(0,0,1),1000)));
     var mirror=trace.Branches.SelectMany(b=>b.Segments).FirstOrDefault(s=>s.ObjectId==item.Id);
     if((mirror!=null)!=(segments[1].GetProperty("hitObj").GetInt32()==2)){hitErrors++;continue;}
     if(mirror==null)continue;
     hits++;
     maxZ=Math.Max(maxZ,Math.Abs(mirror.End.Z-segments[1].GetProperty("z").GetDouble()));
     var want=segments[2];
     var delta=mirror.OutgoingDirection-new Vector3D(want.GetProperty("l").GetDouble(),want.GetProperty("m").GetDouble(),want.GetProperty("n").GetDouble());
     maxDirection=Math.Max(maxDirection,Math.Max(Math.Abs(delta.X),Math.Max(Math.Abs(delta.Y),Math.Abs(delta.Z))));
   }
   report.Add(new{key,n,hits,hitErrors,maxZ,maxDirection});
   Console.WriteLine($"{key} {n}, hits {hits}, errors {hitErrors}, dz {maxZ:R}, dn {maxDirection:R}");
   if(key!="original")continue;
   foreach(var stage in new[]{"summary","edited"})
   {
   if(stage=="edited")
   {
     var original=(MemsMirrorParameters)doc.FindObject(item.Id).Parameters;
     var mirrors=new MemsMirrorParameters(original.Columns,original.Rows,original.Width,original.Height,
                   original.Angle0,original.Angle1,original.Angle2,original.AxisRotation,original.AddressMode,[0])
                   { DisplayZemaxAngles=original.DisplayZemaxAngles };
     doc.Replace(item.Id,item with {Parameters=mirrors});
   }
   await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),file);
   var reopened=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
   string? prev=null;
   foreach(var check in new[]{doc,reopened})
   {
     var result=t.Trace(check,optic.Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly));
     var detectors=result.Detectors.Select(d=>new {d.DetectorName,d.PixelsX,d.PixelsY,d.TotalPowerWatts,
          grid=Enumerable.Range(0,d.PixelsX*d.PixelsY).Select(i=>d.PowerByWavelength.Values.Sum(w=>w[i])).ToArray()}).ToArray();
     var summary=JsonSerializer.Serialize(new{loaded.SourceSha256,hash,count=NonSequentialDocumentTracer.SourceRayCount(check),detectors,
        result.EnergyBalance,mesh=NonSequentialDisplayGeometry.LocalFaces(check,check.FindObject(item.Id))});
     if(prev!=null&&summary!=prev)throw new Exception("reopen");
     Console.WriteLine(string.Join(',',detectors.Select(d=>d.TotalPowerWatts)));
     if(prev!=null)File.WriteAllText($"mems/{args[0]}-{stage}.json",summary);
     prev=summary;
   }
   }
 }
 File.WriteAllText($"mems/{args[0]}-directions.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
}
finally{if(File.Exists(file))File.Delete(file);}

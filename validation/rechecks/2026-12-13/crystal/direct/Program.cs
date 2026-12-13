using System.Text.Json;
using System.Security.Cryptography;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
var root=Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(NonSequentialDocument).Assembly.Location)));
using var all=JsonDocument.Parse(File.ReadAllBytes("tables.json"));
var results=new List<object>();
foreach(var pair in all.RootElement.EnumerateObject())
{
 if(!pair.Value.GetProperty("canApply").GetBoolean()||pair.Value.GetProperty("runs")[0].GetProperty("before").GetString()!="no source")continue;
 var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".staropt");
 try
 {
 var doc=ZemaxNonSequentialReader.Read(Path.Combine(root,pair.Name)).Document!;
 var optic=Optic.CreateBlank();
 for(int i=0;i<(doc.TextConfigurations?.Count??1);i++)
 {
 if(doc.TextConfigurations!=null)doc.SelectTextConfiguration(i);
 await StarOptProjectStore.SaveAsync(new([optic],0,NonSequentialDocument:doc),file);
 var loaded=(await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
 var vertices=doc.Objects.Where(o=>o.Enabled).SelectMany(o=>NonSequentialDisplayGeometry.LocalFaces(doc,o).SelectMany(f=>f.Select(v=>doc.ToWorldPoint(o.Id,v)))).ToArray();
 var xmin=vertices.Min(v=>v.X);var ymin=vertices.Min(v=>v.Y);var zmin=vertices.Min(v=>v.Z);
 var dx=vertices.Max(v=>v.X)-xmin;var dy=vertices.Max(v=>v.Y)-ymin;
 var wave=doc.Wavelengths.Single(w=>w.IsPrimary).Nanometers;
 var sample=new List<object>();var hits=0;
 foreach(var u in Enumerable.Range(0,7))
 foreach(var v in Enumerable.Range(0,7))
 {
 var origin=new Vector3D(xmin+dx*(u+.5)/7,ymin+dy*(v+.5)/7,zmin-1);
 var request=new NonSequentialDocumentTraceRequest(DirectRay:new(origin,new(0,0,1),wave));
 var t=new NonSequentialDocumentTracer();
 var before=t.Trace(doc,optic.Materials,request);var after=t.Trace(loaded,optic.Materials,request);
 var digest=JsonSerializer.Serialize(before.Branches);
 if(digest!=JsonSerializer.Serialize(after.Branches)||before.EnergyBalance!=after.EnergyBalance)throw new Exception("replay");
 var hit=before.Branches.Any(b=>b.Segments.Any(s=>s.ObjectId.HasValue));
 if(hit)hits++;
 sample.Add(new {origin,hit,digest=Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(digest)))});
 }
 Console.WriteLine($"{pair.Name} {i} {hits}/49");
 results.Add(new{pair.Name,i,hits,wave,hash,sample});
 }
 }catch(Exception e){Console.WriteLine(e);results.Add(new{pair.Name,error=e.ToString()});}
 finally{if(File.Exists(file))File.Delete(file);}
 File.WriteAllText("direct.json",JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
}

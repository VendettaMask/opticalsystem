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
foreach(var state in args.Skip(2).DefaultIfEmpty("original")){
var model=doc;
if(state.StartsWith("edited")){
 var p=(FreeformZParameters)z.Parameters;
 var pts=p.Points.ToArray();pts[1]=new(pts[1].Z,4.65);
 doc.Replace(z.Id,z with{Parameters=new FreeformZParameters(pts,p.Solid,p.Material,p.Behavior)});
}
var archive=Path.Combine(args[1],"bin",state+".staropt");
await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),archive);
var saved=(await StarOptProjectStore.LoadAsync(archive)).NonSequentialDocument!;
var path=Path.Combine(args[1],"bin",state+"-full-check.zrd");
var data=File.ReadAllBytes(path);
int I(int i)=>BitConverter.ToInt32(data,i);
double D(int i,int k)=>BitConverter.ToDouble(data,i+40+k*8);
Vector3D V(int i,int k)=>new(D(i,k),D(i,k+1),D(i,k+2));
var roots=new List<int>();
for(int i=8;i<data.Length;i+=4+240*I(i))roots.Add(i+4);
var ids=model.Objects.Select((x,i)=>(x.Id,i)).ToDictionary(t=>t.Id,t=>t.i+1);
var rows=new string[roots.Count];
int sz=4096;
var initial=model.Objects[0] with{Kind=NonSequentialObjectKind.SourceRay};
var rayStopwatch=System.Diagnostics.Stopwatch.StartNew();
Parallel.For(0,(roots.Count+sz-1)/sz,new ParallelOptions{MaxDegreeOfParallelism=5},row=>{
 var chunk=roots.GetRange(row*sz,Math.Min(sz,roots.Count-row*sz));
 var sources=chunk.Select(i=>initial with{Id=Guid.NewGuid(),Parameters=new SourceRayParameters(D(i,12),D(i,8)<.5?1:2,V(i,2),V(i,5))}).ToList();
 var batch=new NonSequentialDocument(model.Name,model.Wavelengths,[..model.Objects.Select(x=>x.Id==src.Id ? x with{Enabled=false}:x),..sources],model.AmbientMaterial,model.TraceSettings);
 var run=new NonSequentialDocumentTracer().Trace(batch,mat,new(MaximumRetainedBranches:sz));
 if(run.Branches.Count!=chunk.Count)throw new Exception($"Lost rays {run.Branches.Count} {run.TotalBranchCount} {chunk.Count}");
 var order=sources.Select((x,j)=>(x.Id,j)).ToDictionary(t=>t.Id,t=>t.j);
 foreach(var branch in run.Branches){
 int o=order[branch.SourceObjectId!.Value],root=chunk[o],n=I(root-4);
 double sum=0,pe=0,de=0,op=0,pw=0;
 int matched=0;
 var so=string.Join('.',branch.Segments.Select(q=>q.ObjectId==null?0:ids[q.ObjectId.Value]));
 var sn=string.Join('.',Enumerable.Range(1,n-1).Select(j=>I(root+240*j+8)));
 for(int j=1;j<n && j<=branch.Segments.Count;j++){
 var q=root+240*j;
 var seg=branch.Segments[j-1];int obj=I(q+8);
 if(obj==0||!seg.ObjectId.HasValue||obj!=ids[seg.ObjectId.Value]||I(q+12)!=seg.FaceNumber)break;
 matched++;
 pe=Math.Max(pe,(seg.End-V(q,2)).Length);
 sum+=D(q,0)*D(q,11);
 op=Math.Max(op,Math.Abs(sum-seg.CumulativeOpticalPathLength));
 pw=Math.Max(pw,Math.Abs(D(q,12)-seg.Intensity));
 if(j+1<n)de=Math.Max(de,(seg.OutgoingDirection-V(q+240,5)).Length);
 }
 rows[row*sz+o]=$"{sn},{so},{I(root+(n-1)*240)},{matched},{pe:R},{de:R},{op:R},{pw:R}";
 }
});
Console.WriteLine($"{rows.Length} in {rayStopwatch.Elapsed} s");
File.WriteAllLines(Path.Combine(args[1],"bin",state+"-errors.csv"),rows);
}

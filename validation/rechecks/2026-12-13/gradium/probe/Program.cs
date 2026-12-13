using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using System.Text.Json;
using OpticalSystemDesign.Core.Serialization;
using System.Security.Cryptography;
var result=ZemaxNonSequentialReader.Read(args[0]);
Console.WriteLine(JsonSerializer.Serialize(result.Diagnostics));if(!result.CanApply)throw new Exception("import");
var doc=result.OpenDocument();var mat=Optic.CreateBlank().Materials;
var z=doc.Objects[1];
foreach(var state in new[]{"original","edited"}){
 if(state=="edited"){
 var lens=(StandardLensParameters)z.Parameters;
 doc.Replace(z.Id,z with{Parameters=lens with{Gradium=lens.Gradium! with{OffsetMillimeters=1.1}}});}
 var path=Path.Combine(args[1],"native",state,"gradium.zrd");
 var data=File.ReadAllBytes(path);
 int I(int i)=>BitConverter.ToInt32(data,i);
 double D(int i,int k)=>BitConverter.ToDouble(data,i+40+k*8);
 Vector3D V(int i,int k)=>new(D(i,k),D(i,k+1),D(i,k+2));
 var roots=new List<int>();
 if(I(0)!=2005)throw new Exception("Expected full data");
 for(int i=8;i<data.Length;){var num=I(i);i+=4;roots.Add(i);i+=240*num;if(i>data.Length||num<=0)throw new Exception();}
 Console.WriteLine($"{state} {roots.Count} native");
 var archive=Path.Combine(args[1],"build",state+".staropt");
 await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),archive);
 var saved=(await StarOptProjectStore.LoadAsync(archive)).NonSequentialDocument!;
 string? previous=null;
 foreach(var model in new[]{doc,saved}){
 var digests=new string[roots.Count];
 var order=roots.Select((root,index)=>(root,index)).ToDictionary(x=>x.root,x=>x.index);
 double exit=0;
 int extras=0;double extraError=0,detector=0; int mismatch=0,points=0,hits=0,misses=0;
 double pos=0,dir=0,opl=0,power=0;
 var gate=new object();
 Parallel.ForEach(roots.Chunk(512),new ParallelOptions{MaxDegreeOfParallelism=6},chunk=>{
 var inputs=chunk.Select(i=>model.Objects[0] with{Id=Guid.NewGuid(),Kind=NonSequentialObjectKind.SourceRay,Parameters=new SourceRayParameters(D(i,12),1,V(i,2),V(i,5))}).ToArray();
 var map=inputs.Select((x,j)=>(x.Id,chunk[j])).ToDictionary(a=>a.Id,a=>a.Item2);
 var batch=new NonSequentialDocument(model.Name,model.Wavelengths,[..inputs,..model.Objects.Skip(1)],model.AmbientMaterial,model.TraceSettings);
 var run=new NonSequentialDocumentTracer().Trace(batch,mat,new());
 if(run.Branches.Count!=chunk.Length)throw new Exception("Lost rays");
 foreach(var branch in run.Branches){
 var root=map[branch.SourceObjectId!.Value];var n=I(root-4);
 using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
 var words=new byte[8];
 foreach(var seg in branch.Segments){
  foreach(var number in new[]{seg.End.X,seg.End.Y,seg.End.Z,seg.OutgoingDirection.X,seg.OutgoingDirection.Y,seg.OutgoingDirection.Z,seg.CumulativeOpticalPathLength,seg.Intensity}){
   BitConverter.TryWriteBytes(words,number); hash.AppendData(words);
  }
 }
 digests[order[root]]=Convert.ToHexString(hash.GetHashAndReset());
 double sum=0;
 lock(gate){
 var extra=branch.Segments.Count==n && branch.Segments[n-3].ObjectId is null;
 if(extra){
  extras++;
  var a=V(root+(n-3)*240,2);var b=V(root+(n-2)*240,2);var step=branch.Segments[n-3].End;
  var t=(step.Z-a.Z)/(b.Z-a.Z); if(!(t>=0&&t<=1))throw new Exception();
  extraError=Math.Max(extraError,(step-(a+(b-a)*t)).Length);
 }
 if(branch.Segments.Count!=(extra?n:n-1)){mismatch++;continue;}
 for(int j=1;j<n;j++){
 var q=root+j*240;
 var o=I(q+8);var f=I(q+12);
 var s=branch.Segments[j-1+(extra&&j>=n-2?1:0)];
 if(s.FaceNumber!=f || (s.ObjectId==null?0:s.ObjectId==model.Objects[1].Id?2:3)!=o)mismatch++;
 points++;
 if(o==2&&f==2)exit=Math.Max(exit,(V(q,2)-s.End).Length);
 if(o==3){hits++;detector=Math.Max(detector,(V(q,2)-s.End).Length);}
 pos=Math.Max(pos,(V(q,2)-s.End).Length);
 sum+=D(q,0)*D(q,11);opl=Math.Max(opl,Math.Abs(sum-s.CumulativeOpticalPathLength));
 power=Math.Max(power,Math.Abs(D(q,12)-s.Intensity));
 if(o==0 || (j+1<n && I(q+240+8)!=0))dir=Math.Max(dir,(V(o==0?q:q+240,5)-s.OutgoingDirection).Length);
 }
 if(I(root+(n-1)*240+8)!=3)misses++;
 }
 }
 });
 var digest=Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(string.Concat(digests))));
 if(previous is null){previous=digest;continue;}
 if(previous!=digest||mismatch!=0||hits!=100000||roots.Count!=100000||misses!=0)throw new Exception("Trace comparison failed.");
 var report=JsonSerializer.Serialize(new{state,rays=roots.Count,sha=Convert.ToHexString(SHA256.HashData(data)),points,hits,misses,mismatch,extras,extraError,detector,exit,digest,roundTripEqual=previous==digest,pos,dir,opl,power});
 Console.WriteLine(report);File.WriteAllText(Path.Combine(args[1],state+".json"),report);
}



}

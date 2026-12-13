using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using System.Text.Json;using OpticalSystemDesign.Core.Coordinates;
using System.Security.Cryptography;
var result=ZemaxNonSequentialReader.Read(args[0]);
Console.WriteLine(JsonSerializer.Serialize(result.Diagnostics));if(!result.CanApply)throw new Exception("import");
var doc=result.OpenDocument();var mat=Optic.CreateBlank().Materials;
var z=doc.Objects[2];
foreach(var state in new[]{"original","edited"}){
 if(state=="edited"){
 var lens=(MeshObjectParameters)z.Parameters;
 doc.Replace(z.Id,z with{Parameters=lens with{Gradient=lens.Gradient! with{BaseIndex=1.61}}});}
 var archive=Path.Combine(args[1],"build",state+".staropt");
 await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),archive);
 var saved=(await StarOptProjectStore.LoadAsync(archive)).NonSequentialDocument!;
 string? previous=null;
 foreach(var model in new[]{doc,saved}){
 var run=new NonSequentialDocumentTracer().Trace(model,mat,new(MaximumRetainedBranches:10000));
 using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);var words=new byte[8];
 foreach(var branch in run.Branches)foreach(var seg in branch.Segments){
  foreach(var number in new[]{seg.FaceNumber,seg.End.X,seg.End.Y,seg.End.Z,seg.OutgoingDirection.X,seg.OutgoingDirection.Y,seg.OutgoingDirection.Z,seg.CumulativeOpticalPathLength,seg.Intensity}){
   BitConverter.TryWriteBytes(words,number); hash.AppendData(words);
  }
 }
 var digest=Convert.ToHexString(hash.GetHashAndReset());if(previous!=null&&digest!=previous)throw new Exception("reopen changed trace");previous=digest;
 Console.WriteLine(JsonSerializer.Serialize(new{state,digest,run.EnergyBalance,run.TotalBranchCount,run.TotalSegmentCount,run.SegmentCount,hits=run.Branches.Count(x=>x.TerminationReason.ToString()=="DetectorHit")}));
 }
 foreach(var set in new[]{state,"control-"+state}){
 foreach(var folder in new[]{"","supplemental"}){
 var data=File.ReadAllBytes(Path.Combine(args[1],"native",folder,set,"prism.zrd"));
 int I(int i)=>BitConverter.ToInt32(data,i);
 double D(int i,int k)=>BitConverter.ToDouble(data,i+40+k*8);
 Vector3D V(int i,int k)=>new(D(i,k),D(i,k+1),D(i,k+2));
 var roots=new List<int>();
 if(I(0)!=2005)throw new Exception("Expected full data");
 for(int i=8;i<data.Length;){var num=I(i);i+=4;roots.Add(i);i+=240*num;if(i>data.Length||num<=0)throw new Exception();}
 var rows=new string[roots.Count];
 Parallel.For(0,roots.Count,new ParallelOptions{MaxDegreeOfParallelism=4},j=>{
 var model=doc.Clone();model.TraceSettings=model.TraceSettings with{TraceSurfaceScattering=set==state};
 var root=roots[j];var src=model.Objects[0];var exr=D(root,15);var exi=D(root,16);var eyr=D(root,17);var eyi=D(root,18);
 var pol=new SystemPolarization(false,double.Hypot(exr,exi),double.Hypot(eyr,eyi),Math.Atan2(exi,exr)*180/Math.PI,Math.Atan2(eyi,eyr)*180/Math.PI);
 model.Replace(src.Id,src with{Kind=NonSequentialObjectKind.SourceRay,LocalCoordinateSystem=CoordinateSystem.Global,
  Parameters=new SourceRayParameters(D(root,12),1,V(root,2),V(root,5)){Physics=new NonSequentialSourcePhysics(pol)}});
 var run=new NonSequentialDocumentTracer().Trace(model,mat,new());
 var paths=run.Branches.Where(b=>b.TerminationReason.ToString()=="DetectorHit"&&b.Segments[^1].End.X==0).OrderByDescending(b=>b.Segments[^1].Intensity).ToList();
 var native=Enumerable.Range(1,I(root-4)-1).Select(i=>root+i*240).Where(q=>I(q+8)==4&&D(q,2)==0).OrderByDescending(q=>D(q,12)).ToList();
 int matched=0,total=0;double pos=0,dir=0,opl=0,power=0,det=0;
 var available=paths.ToList();
 foreach(var k in native){
    var contacts=new List<(int q,double path)>();double sum=0;var chain=new List<int>();
    for(var q=k;q>root;q=root+I(q+24)*240)chain.Add(q);chain.Reverse();
    foreach(var q in chain){sum+=D(q,0)*D(q,11);if(I(q+8)!=0)contacts.Add((q,sum));}
    var branch=available.FirstOrDefault(b=>b.Segments.Where(s=>s.ObjectId!=null).Select(s=>(model.Objects.ToList().FindIndex(o=>o.Id==s.ObjectId)+1,s.FaceNumber)).SequenceEqual(contacts.Select(c=>(I(c.q+8),I(c.q+12)))));
    if(branch==null)continue;available.Remove(branch);matched++;
    var seg=branch.Segments.Where(s=>s.ObjectId!=null).ToArray();
    for(int t=0;t<seg.Length;t++){
      var s=seg[t];var(q,p)=contacts[t];total++;
      pos=Math.Max(pos,(s.End-V(q,2)).Length);
      if(I(q+8)==4)det=Math.Max(det,(s.End-V(q,2)).Length);
      var ix=chain.IndexOf(q);if(ix+1<chain.Count&&I(chain[ix+1]+8)!=0)dir=Math.Max(dir,(s.OutgoingDirection-V(chain[ix+1],5)).Length);
      opl=Math.Max(opl,Math.Abs(p-s.CumulativeOpticalPathLength));
      if(ix+1<chain.Count)power=Math.Max(power,Math.Abs(s.Intensity-D(chain[ix+1],12)));
      if(j==0&&matched==1&&folder==""&&set==state) Console.WriteLine($"{I(q+8)}.{I(q+12)} native {V(q,2).Y:G10} local {s.End.Y:G10} nativeP {D(q,12):G9} localP {s.Intensity:G9} OPD={p-s.CumulativeOpticalPathLength:G9}");
    }
 }
 rows[j]=JsonSerializer.Serialize(new{j,native=native.Count,local=paths.Count,matched,total,pos,dir,opl,power,det});
 });
 File.WriteAllLines(Path.Combine(args[1],set+"-"+folder+".jsonl"),rows);
 Console.WriteLine($"{set} {folder} complete {rows.Length}");
 }}
}


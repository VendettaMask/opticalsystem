using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using System.Text.Json;
var file=Directory.GetFiles("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous","Voxel detector for*ZMX").Single();
foreach(var tag in args){
 var scene=ZemaxNonSequentialReader.Read(file).Document!;
 var detector=scene.Objects.Single(o=>o.Parameters is DetectorVolumeParameters);
 var mirror=scene.Objects[2];
 if(tag.EndsWith("edited")){
 scene.Replace(detector.Id,detector with {Parameters=((DetectorVolumeParameters)detector.Parameters) with{HalfWidthX=1.4}});
 scene.Replace(mirror.Id,mirror with {Parameters=((CylindricalSurfaceParameters)mirror.Parameters) with{Radius=-2.1}});}
 var query=NonSequentialDocumentTracer.CompileIntersections(scene);
 using var f=new BufferedStream(File.OpenRead(tag+".ZRD"),1<<20);using var reader=new BinaryReader(f);
 if(reader.ReadInt32()!=2005)throw new Exception("format");reader.ReadInt32();
 var rec=new byte[240];var count=new int[7];var mismatch=new int[7];var worst=new double[7];var reflected=new double[7];var errors=new List<object>();
 long launch=0,segments=0,outside=0;double maxOverrun=0;
 Vector3D V(int i)=>new(BitConverter.ToDouble(rec,i),BitConverter.ToDouble(rec,i+8),BitConverter.ToDouble(rec,i+16));
 while(f.Position<f.Length){
   launch++;int n=reader.ReadInt32();Vector3D a=default;Vector3D? bounce=null;int prev=0;
   for(int j=0;j<n;j++){
     f.ReadExactly(rec);segments++;int hit=BitConverter.ToInt32(rec,8);
     var b=V(56);var dir=V(80);
     if(bounce.HasValue)reflected[prev]=Math.Max(reflected[prev],(bounce.Value-dir).Length);
     bounce=null;
     if(j!=0){
       count[hit]++;
       var q=query.Intersect(new(a,dir,550));
       var target=hit==0?(Guid?)null:scene.Objects[hit-1].Id;
       if(target!=q?.ObjectId){
         mismatch[hit]++;
         if(hit is 3 or 4) {
            var excess = Math.Max(Math.Abs(b.Z)-10,Math.Abs(b.X)-1.9);
            if(excess>0) outside++;
            maxOverrun = Math.Max(maxOverrun,excess);
         }
         if(mismatch[hit]<=12)errors.Add(new{launch,j,hit,start=a,dir,local=q?.Position,expected=b});
       }else if(q!=null){
          worst[hit]=Math.Max(worst[hit],(q.Position-b).Length);
          if(hit==3||hit==4){var v=q.Normal;bounce=dir-2*(v.X*dir.X+v.Y*dir.Y+v.Z*dir.Z)*v;}
       }
     }
     a=b;prev=hit;
   }
 }
 var result=JsonSerializer.Serialize(new{launch,segments,count,mismatch,outside,maxOverrun,worst,reflected,errors},new JsonSerializerOptions{WriteIndented=true});
 File.WriteAllText("rays-details-"+tag+".json",result);
 Console.WriteLine($"{tag}: {launch}/{segments} mismatched {mismatch.Sum()}, max {worst.Max()}, reflection {reflected.Max()}");
}

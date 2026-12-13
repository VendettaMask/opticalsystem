using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Backend;
using System.Text.Json;
using System.Security.Cryptography;
var result = ZemaxNonSequentialReader.Read(args[0]);
Console.WriteLine(JsonSerializer.Serialize(new{result.SourceSha256, result.CanApply, result.Diagnostics, first=result.Records.First(r=>r.Keyword=="NCOM").Values}));
if(!result.CanApply) return 1;
var doc = result.OpenDocument();
var mat = Optic.CreateBlank().Materials;
var scratch = args[1];
var expected = new[]{"A+B","A-B","A&B","A^B","A$B"};
foreach (var z in new[]{1d, 1.25})
{
 var parent = doc.Objects[1];
 doc.Replace(parent.Id,parent with{LocalCoordinateSystem=parent.LocalCoordinateSystem with{Origin=new(0,0,z)}});
 for(int i=0;i<5;i++)
 {
  doc.SelectTextConfiguration(i);
  var saved = Check(doc);
  await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),scratch);
  doc = (await StarOptProjectStore.LoadAsync(scratch)).NonSequentialDocument!;
  var restored = Check(doc);
  if(saved!=restored)throw new Exception("changed");
  Console.WriteLine(saved);

  string Check(NonSequentialDocument d)
  {
   var o = d.Objects[2];
   var e = ((BooleanSolidParameters)o.Parameters).Expression;
   if(e!=expected[i] || d.TextConfigurations!.ActiveIndex!=i)throw new Exception("incorrect column");
   var meshes = d.Objects.Select(item =>
   {
    var local = NonSequentialDisplayGeometry.LocalFaces(d,item);
    if ((item.Parameters is NullObjectParameters) != (local.Length == 0))
        throw new Exception("Nonempty solid or empty null fixture expected.");
    using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    foreach (var polygon in local)
    {
     digest.AppendData(BitConverter.GetBytes(polygon.Length));
     foreach(var vertex in polygon)
     {
      var world = d.ToWorldPoint(item.Id,vertex);
      if(!double.IsFinite(world.Length)) throw new Exception("Nonfinite mesh.");
      digest.AppendData(BitConverter.GetBytes(world.X));
      digest.AppendData(BitConverter.GetBytes(world.Y));
      digest.AppendData(BitConverter.GetBytes(world.Z));
     }
    }
    return new{kind=item.Kind.ToString(),faces=local.Length,worldSha=Convert.ToHexString(digest.GetHashAndReset())};
   }).ToArray();
   var records=new List<object>(); var count = 0; double error=0, pathError=0;
   foreach(var x in new[]{0d,.6,-.6})
   foreach(var direction in new[]{1,-1})
   {
    var radius=Math.Sqrt(1-x*x);
    double[] hits = i switch{0=>[-radius,z+radius],1=>[-radius,z-radius],2=>[z-radius,radius],3=>[-radius,z-radius,radius,z+radius],_=>[radius,z+radius]};
    if(direction<0)Array.Reverse(hits);
    var ray = new RealRay(new(x,2.5,-3*direction),new(0,0,direction),550);
    var segments = new NonSequentialDocumentTracer().Trace(d,mat,new(DirectRay:ray)).Branches.Single().Segments;
    var selected = segments.Where(s=>s.ObjectId==o.Id).ToList();
    if(hits.Length!=selected.Count)throw new Exception($"Expected {hits.Length}, got {selected.Count} in {e}");
    foreach(var (h,s) in hits.Zip(selected))
    {
     error=Math.Max(error,Math.Abs(h-s.End.Z));
     pathError=Math.Max(pathError,Math.Abs(Math.Abs(h-ray.Origin.Z)-s.CumulativeOpticalPathLength));
     records.Add(new{x,direction,face=s.FaceNumber,p=new[]{s.End.X,s.End.Y,s.End.Z},k=new[]{s.OutgoingDirection.X,s.OutgoingDirection.Y,s.OutgoingDirection.Z},
      normal=new[]{s.SurfaceNormal.X,s.SurfaceNormal.Y,s.SurfaceNormal.Z},opl=s.CumulativeOpticalPathLength});count++;
    }
   }
   return JsonSerializer.Serialize(new{z,configuration=i+1,label=d.Objects[0].Name,expression=e,faces=meshes[2].faces,meshes,hits=count,error,pathError,records});
  }
 }
}
return 0;

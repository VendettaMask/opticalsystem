using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Rays;
using System.Security.Cryptography;
using System.Text.Json;
var led=Path.Combine(args[0],"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX");
var doc=ZemaxNonSequentialReader.Read(led).OpenDocument();
var scene=NonSequentialDocumentTracer.CompileIntersections(doc);
var bodyScene=NonSequentialDocumentTracer.CompileIntersections(new NonSequentialDocument("body",doc.Wavelengths,[doc.Objects[0]]));
var source=doc.Objects[2];var materials=Optic.CreateBlank().Materials;
Console.WriteLine(JsonSerializer.Serialize(doc.Objects[0].Parameters));
var result=new List<object>();
foreach(var sign in new[]{1,-1})
foreach(var h in new[]{1e-3,1e-4,1e-5,1e-6,1e-7,5e-8,2e-8,1e-8,1e-9}){
 int bad=0,bodyBad=0,blocked=0; double worst=0; int selected=-1;object? detail=null;
 for(int i=0;i<1800;i++){
  double a=i*Math.PI/900;
  var o=new Vector3D(0,0,1.6);
  var rho=Math.Sqrt((2-h)*(2+h));
  var p=new Vector3D(rho*Math.Cos(a),rho*Math.Sin(a),3+h);
  var dir=(p-o)/(p-o).Length;
  if(sign<0){o=p+dir*.5;dir=-dir;}
  var ray=new RealRay(o,dir,460);
  var b=bodyScene.Intersect(ray);
  if(b is null||b.FaceNumber!=2||(b.Position-p).Length>1e-11)bodyBad++;
  var hit=scene.Intersect(ray);
  if(hit!=null && hit.ObjectId!=doc.Objects[0].Id && (hit.Position-o).Length < (p-o).Length-1e-11){blocked++;continue;}
  var delta=hit==null?100:(hit.Position-p).Length;
  worst=Math.Max(worst,delta);
  if(hit==null||hit.FaceNumber!=2||delta>1e-11){
   bad++;
   if(detail==null){selected=i;detail=new{o,dir,p,hit};}
  }
 }
 Console.WriteLine($"{sign} {h:G3}mm {bodyBad} body misses, {blocked} occluded, {bad} assembly misses, worst {worst:G4} i={selected}");
 result.Add(new{sign,h,bad,bodyBad,blocked,worst,selected,detail});
}
File.WriteAllText(Path.Combine(args[1],"edge.json"),JsonSerializer.Serialize(result));

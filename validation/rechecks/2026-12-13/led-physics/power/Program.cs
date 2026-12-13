using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Rays;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
var dir=args[1];
var control=Path.Combine(args[0],"validation/rechecks/2026-12-08/remaining-24/native-led-paired/native-led-paired.json");
var led=Path.Combine(args[0],"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX");
var materials=Optic.CreateBlank().Materials;
var model=ZemaxNonSequentialReader.Read(led).OpenDocument();
Console.WriteLine(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(led))));
Console.WriteLine(JsonSerializer.Serialize(model.TraceSettings));
var source=model.Objects[2];
Console.WriteLine(JsonSerializer.Serialize(source.Parameters));
var records=new List<object>();
foreach(var (i,h) in new[] { (1,2e-8),(13,1e-8),(31,1e-9),(8,1e-6),(5,1e-7),(0,1e-4) })
{
 var theta=i*Math.PI/900;
 var o=new Vector3D(0,0,1.6);
 double r=Math.Sqrt((2-h)*(2+h));
 var p=new Vector3D(r*Math.Cos(theta),r*Math.Sin(theta),3+h);
 var k=(p-o)/(p-o).Length;
 var jones=Polarization(k,-Math.Sin(theta),Math.Cos(theta),0);
 var batch=WithSource(model,o,k,jones,1,1);
 batch.TraceSettings=batch.TraceSettings with{UsePolarization=true,SplitFresnelRays=false,TraceSurfaceScattering=false,ApplyBulkAbsorption=true};
 var run=new NonSequentialDocumentTracer().Trace(batch,materials); 
 var q=run.Branches.Single().Segments;
 var n=q[0].IncidentField!.RefractiveIndex;
 var cos=k.X*p.X/2+k.Y*p.Y/2+k.Z*h/2;
 var m=n*cos;
 var ct=Math.Sqrt(1-n*n*(1-cos*cos));
 var T=4*m*ct/((m+ct)*(m+ct));
 var measured=run.Detectors.Single().TotalPowerWatts;
 var row=new{i,h,p,k,n,cos,T,measured,delta=measured-T, first=q[0].End, energy=run.EnergyBalance};
 Console.WriteLine($"{i} {h:R} measured {measured:R} ideal {T:R} err {row.delta:G5}");
 records.Add(row);
}
File.WriteAllText(Path.Combine(dir,"power.json"),JsonSerializer.Serialize(records));
NonSequentialDocument WithSource(NonSequentialDocument template,Vector3D origin,Vector3D direction,SystemPolarization jones,int wave,double power){
 var doc=template.Clone();
 var physics=((SourceParameters)source.Parameters).Physics??new();
 var ray=source with{Kind=NonSequentialObjectKind.SourceRay,LocalCoordinateSystem=new(origin),ReferenceObjectId=null,
  Parameters=new SourceRayParameters(power,wave,LocalDirection:direction){Physics=physics with{Polarization=jones,PositiveTimePhaseConvention=true}}};
 doc.Replace(source.Id,ray);return doc;
}
SystemPolarization Polarization(Vector3D dir,Complex ex,Complex ey,Complex ez){
 dir/=dir.Length;
 var y=new Vector3D(0,dir.Z,-dir.Y);y/=y.Length;
 var x=new Vector3D(y.Y*dir.Z-y.Z*dir.Y,y.Z*dir.X,-y.Y*dir.X);x/=x.Length;
 var field=new ComplexElectricField(ex,ey,ez);
 var a=field.Dot(x);var b=field.Dot(y);
 return new(false,a.Magnitude,b.Magnitude,a.Phase*180/Math.PI,b.Phase*180/Math.PI);
}

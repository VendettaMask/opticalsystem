using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
var text=File.ReadAllText("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Birefringence/Color Fringes.ZMX");
foreach(var mode in new[]{"0","1","2","3"})
{
var read=ZemaxNonSequentialReader.Parse(text.Replace("NSBR 0 3 1","NSBR 0 "+mode+" 1"));
Console.WriteLine($"{mode} {read.CanApply} "+string.Join(" ",read.Diagnostics.Select(d=>d.Code)));
if(!read.CanApply)continue;
var doc=read.Document!;
var emitter=doc.Objects[0];
var old=(SourceEllipseParameters)emitter.Parameters;
doc.Replace(emitter.Id,emitter with{ Kind=NonSequentialObjectKind.SourceRay, Parameters=new SourceRayParameters(PowerWatts:.0625,WavelengthNumber:2)
   {Physics=old.Physics! with {Spectrum=null,SpectrumProtocol=null}}});
var t=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials);
File.WriteAllText($"modes/mode{mode}-core.json",JsonSerializer.Serialize(t.Branches));
foreach(var e in t.Branches.SelectMany(b=>b.Segments))Console.WriteLine($"{e.ObjectId} {e.End.Y:R} {e.End.Z:R} {e.Intensity:R}");
}
foreach(var changed in new[]{text.Replace("NSCS 7 1 0 1 1","NSCS 7 1 1 1 1"),text+"\nENVD 40 1 0",text.Replace("NSCS 24 0 0","NSCS 24 0 1")})
{
var read=ZemaxNonSequentialReader.Parse(changed);
Console.WriteLine($"{read.CanApply} "+string.Join(" ",read.Diagnostics.Select(d=>d.Code)));
}

using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.NonSequential;
var root=Path.GetFullPath("../../../../src/OpticalSystemDesign.App/Assets/NonSequentialExamples");
var outputs=new List<object>();
var materials=Optic.CreateBlank().Materials;
int i=0;
foreach(var relative in new[]{"Miscellaneous/Freeform optimization.zmx","Phosphors and Fluorescence/White LED Phosphor.zmx"})
{
    var path=Path.Combine(root,relative);
    var original=ZemaxNonSequentialReader.Read(path);
    var file=original.Objects.Single(x=>x.Type=="NSC_SFIL");
    var blocked=original.Diagnostics.Where(d=>d.Blocking).Select(d=>new {d.ObjectNumber,d.Code,d.Message}).ToArray();
    Console.WriteLine($"{relative} | {file.MappedObject?.Kind} | {original.CanApply} | {JsonSerializer.Serialize(blocked.Take(8))}");
    if (original.CanApply||file.MappedObject?.Parameters is not SourceFileParameters)throw new Exception("Original scope");
    var control=ZemaxNonSequentialReader.Parse(File.ReadAllText($"obj/control{i}.zmx"),$"control{i}.zmx",Path.GetDirectoryName(path));
    if (!control.CanApply)throw new InvalidDataException(string.Join("\n",control.Diagnostics));
    var doc=control.Document!;
    var source=doc.Objects[0];
    var parameters=(SourceFileParameters)source.Parameters;
    var size=NonSequentialDisplayGeometry.LocalFaces(doc,source);
    var before=Run(doc);
    Console.WriteLine($"Traced {i}");
    var project=$"obj/source{i}.staropt";
    await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),project);
    var restored=(await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
    var after=Run(restored);
    if(JsonSerializer.Serialize(before)!=JsonSerializer.Serialize(after))throw new Exception("Reopen");
    var old=restored.Objects[0];
    var edit=(SourceFileParameters)old.Parameters;
    restored.Replace(old.Id,old with { Parameters=edit with {PowerWatts=edit.PowerWatts*2} });
    await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:restored),project);
    var changed=(await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
    var doubled=Run(changed);
    if(JsonSerializer.Serialize(size)!=JsonSerializer.Serialize(NonSequentialDisplayGeometry.LocalFaces(changed,changed.Objects[0])))throw new Exception("Symbol changed");
    outputs.Add(new { relative, blocked, parameters.Data.Count, parameters.PowerWatts,parameters.Columns,parameters.Rows,parameters.PrePropagation,parameters.Randomize, faces=size.Length,before, identicalReopen=true,doubled });
    File.WriteAllText("local.json",JsonSerializer.Serialize(outputs));
    i++;
}
object Run(NonSequentialDocument doc)
{
    var result=new NonSequentialDocumentTracer().Trace(doc,materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly));
    var det=result.Detectors.Single();
    var pixels=det.PowerByWavelength.Values.Single();
    var hits=det.HitCountByWavelength!.Values.Single().Sum();
    Console.WriteLine($"{result.TotalBranchCount} {result.EnergyBalance.SourcePowerWatts:G17} {hits} {det.TotalPowerWatts:G17}");
    return new {result.TotalBranchCount,result.EnergyBalance,hits,det.TotalPowerWatts,pixels};
}

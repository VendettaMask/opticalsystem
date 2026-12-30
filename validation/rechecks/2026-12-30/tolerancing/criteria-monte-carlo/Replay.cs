using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Tolerancing;
using OpticalSystemDesign.Core.Backend;

using OpticalSystemDesign.Core.Services;
using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
var root=Path.GetFullPath(args[0]);
var repo=Path.GetFullPath(args[5]);
var dir=Path.GetFullPath(args[1]);
int iterations=int.Parse(args[2]);
int count=int.Parse(args[3]), workers=int.Parse(args[4]);
string bin=repo+"/src/OpticalSystemDesign.App/bin/Release/net10.0";
AssemblyLoadContext.Default.Resolving += (c,a)=>File.Exists(bin+"/"+a.Name+".dll")?c.LoadFromAssemblyPath(Path.GetFullPath(bin+"/"+a.Name+".dll")):null;
var file=repo+"/src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx";
if (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))) != "B08F276F4BE00FB0D578D3DF88FEECE2A0897E34B1F62169CB2C4DEC7DE0B40E")
    throw new InvalidDataException("Manufacturing sample has changed.");
using var app=WorkbenchApplication.Create("blank",bin+"/NoUserCatalogs",bin+"/LensLibrary");
app.Documents.OpenAsync(file,CancellationToken.None).GetAwaiter().GetResult();
var rows=app.Tolerancing.GetImportedOperands().Where(r=>r.Kind!=ToleranceOperandKind.TestWavelength).ToArray();
var key=Path.GetFileName(dir);
var spec=key.Split('-');
bool higher=spec[4].Contains("MTF");
if (!higher && spec[0] != "3") throw new InvalidDataException("This WFE replay uses sampling 3.");
var criterion=higher ? ToleranceCriterion.Mtf : ToleranceCriterion.RmsWavefront;
var mtf=higher ? new ToleranceMtfSettingsDto(50,int.Parse(spec[0]),0,spec[4].Contains("Geo")?
    ToleranceMtfMethod.Geometric:ToleranceMtfMethod.Fourier,OpticalSystemDesign.Application.Contracts.ToleranceMtfDirection.Average,false) : null;
var active=iterations==0?rows.Skip(1).ToArray():rows;
var o=new ZemaxZmxImporter().Import(File.ReadAllText(file));
var rt=new WorkbenchRuntime(o,null,null);
var snap=rt.CurrentOptic.ToSnapshot();
const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var build=typeof(WorkbenchRuntime).GetMethod("BuildConfiguredTolerancingWorker",flags)!;
var execute=typeof(MonteCarlo).GetMethod("EvaluateSampledTrial",BindingFlags.Static|BindingFlags.NonPublic)!;
double[][] Read(string name)=>File.ReadLines(dir+"/"+name+".csv").Take(count).Select(line=>line.Split(',').Select(double.Parse).ToArray()).ToArray();
var values=Read("values");
var tezi=Enumerable.Range(39,5).ToDictionary(j=>j,j=>Read("tezi"+j));
var meta=File.ReadLines(dir+"/metadata.txt").Select(l=>Regex.Match(l,@"^(\d+): (\w+).*?\bNominalValue=(\S+)")).Where(m=>m.Success).ToDictionary(m=>int.Parse(m.Groups[1].Value),m=>(code:m.Groups[2].Value,nom:double.Parse(m.Groups[3].Value)));
if(meta.Count!=50 || rows.Length!=49 || values.Length!=count) throw new Exception("input dimensions");
string[] lines=new string[count]; int done=0;
var focusProperty=typeof(Tolerancing).GetProperty("NominalFocus",flags)!;
object? initialFocus=null;
if(iterations>0 && higher){
 var copy=Optic.FromSnapshot(snap);
 var nominal=(Tolerancing)build.Invoke(rt,[copy,active,criterion,mtf,ToleranceCompensationAlgorithm.DampedLeastSquares,null,null])!;
 var initial=new SensitivityAnalysis(copy,nominal).EvaluateNominal(iterations,CancellationToken.None);
 initialFocus=focusProperty.GetValue(nominal);
 Console.WriteLine($"Nominal {initial.Criterion} {initialFocus}");
}
var clock=System.Diagnostics.Stopwatch.StartNew();
Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=workers},i=>{
 using var par=ComputationParallelism.SuppressNestedParallelism();
 var optic=Optic.FromSnapshot(snap);
 var study=(Tolerancing)build.Invoke(rt,[optic,active,criterion,mtf,ToleranceCompensationAlgorithm.DampedLeastSquares,null,null])!;
 if(initialFocus!=null)focusProperty.SetValue(study,initialFocus);
 var x=values[i];
 double D(int j)=>(x[j]-meta[j].nom)*(meta[j].code is "TRAD" or "TTHI" or "TEDX" or "TEDY"?10:1);
 if(study.Perturbations.Count!=48) throw new Exception("perturbation count");
 var stream=new RecordedVariates();
 for(int j=2;j<50;j++){
  if(j is >=39 and <=43)continue;
  var row=rows[j-1];
  if(row.Index!=j+1 || row.Distribution.ToString()!="Normal")throw new InvalidDataException(row.Index.ToString());
  stream.Add((2*D(j)-row.Minimum-row.Maximum)/(row.Maximum-row.Minimum));
 }
 for(int j=39;j<=43;j++){
  var zern=tezi[j][i];
  var norm=Math.Sqrt(zern.Sum(v=>v*v));
  if(zern.Length!=44 || Math.Abs(norm*10-rows[j-1].Maximum)>1e-14)throw new InvalidDataException();
  foreach(double a in zern)stream.Add(a/norm);
 }
 var trial=(TolerancingTrialResult)execute.Invoke(null,[optic,study,i,stream,iterations,CancellationToken.None])!;
 if(!trial.IsValid || stream.Left!=0)throw new InvalidDataException($"trial {i}, left={stream.Left}");
 double z=x[0], y=trial.CompensatedCriterion;
 var gap=iterations>0?trial.Compensators!.Single().Value:optic.SurfaceGroup.Items[^2].Thickness;
 // With no optimization ZTD reports the ignored COMP's nominal, not the gap in MC_Txxxx.zmx.
 var referenceGap=iterations>0?x[1]*10:meta[1].nom*10-D(8)-D(9)-D(10);
 var limit=higher?.05:1;
 // A separate post-run check. Never feed the native gap into compensation.
 var controlled=y;
 if(iterations>0) {
  study.Compensators.Single().Value=referenceGap;
  controlled=study.Evaluate().Criterion;
 }
 lines[i]=$"{i+1},{z:R},{y:R},{y-z:R},{referenceGap:R},{gap:R},{(gap-referenceGap)*1e3:R},{(higher?z>=limit:z<=limit)},{(higher?y>=limit:y<=limit)},{trial.Criterion:R},{controlled:R},{controlled-z:R}";
 var n=Interlocked.Increment(ref done);
 Console.WriteLine($"{n} / {count} {clock.Elapsed} trial={i+1} error={y-z:G7}");
});
var output=Path.Combine(root,key+".csv");
File.WriteAllLines(output,new[]{"trial,native,local,error,native_gap_mm,gap_mm,gap_error_um,native_pass,local_pass,before,at_native_gap,at_native_gap_error"}.Concat(lines));
foreach(var line in lines.Take(4))Console.WriteLine(line);
Console.WriteLine($"{done} / {count} {clock.Elapsed}");

// Supply only the inputs to the Release sampler. No access to native outputs here.
// Box-Muller with radius 2 recovers the requested truncated-normal draw from its angle.
sealed class RecordedVariates:Random {
 readonly Queue<double> values=new();
 public int Left=>values.Count;
 public void Add(double normalized){
   if(!double.IsFinite(normalized)||Math.Abs(normalized)>=1)throw new InvalidDataException($"out of bounds: {normalized}");
   var angle=Math.Acos(normalized)/(2*Math.PI);
   if(Math.Abs(Math.Cos(2*Math.PI*angle)-normalized)>1e-14)throw new InvalidDataException();
   values.Enqueue(Math.Exp(-2));values.Enqueue(angle);
 }
 public override double NextDouble()=>values.Dequeue();
}

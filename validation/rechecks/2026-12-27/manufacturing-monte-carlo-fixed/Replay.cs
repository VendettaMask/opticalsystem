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

CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
var root=Path.GetFullPath(args[0]);
var repo=Path.GetFullPath(Path.Combine(root,"../.."));
var dir=Path.GetFullPath(args[1]);
int iterations=int.Parse(args[2]);
int count=int.Parse(args[3]), workers=int.Parse(args[4]);
string bin=repo+"/src/OpticalSystemDesign.App/bin/Release/net10.0";
AssemblyLoadContext.Default.Resolving += (c,a)=>File.Exists(bin+"/"+a.Name+".dll")?c.LoadFromAssemblyPath(Path.GetFullPath(bin+"/"+a.Name+".dll")):null;
var file=repo+"/src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx";
var app=WorkbenchApplication.Create("blank",bin+"/NoUserCatalogs",bin+"/LensLibrary");
app.Documents.OpenAsync(file,CancellationToken.None).GetAwaiter().GetResult();
var rows=app.Tolerancing.GetImportedOperands().Where(r=>r.Kind!=ToleranceOperandKind.TestWavelength).ToArray();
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
var clock=System.Diagnostics.Stopwatch.StartNew();
Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=workers},i=>{
 using var par=ComputationParallelism.SuppressNestedParallelism();
 var optic=Optic.FromSnapshot(snap);
 var study=(Tolerancing)build.Invoke(rt,[optic,rows,ToleranceCriterion.RmsSpotRadius,null,ToleranceCompensationAlgorithm.DampedLeastSquares,null,null])!;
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
 double z=x[0]*1e4, y=trial.CompensatedCriterion*1e3, gap=trial.Compensators!.Single().Value;
 lines[i]=$"{i+1},{z:R},{y:R},{y-z:R},{x[1]*10:R},{gap:R},{(gap-x[1]*10)*1e3:R},{z<=50},{y<=50},{(z<=50)==(y<=50)},{trial.Criterion*1e3:R}";
 var n=Interlocked.Increment(ref done);
 if(n%100==0)Console.WriteLine($"{n} / {count} {clock.Elapsed}");
});
var output=Path.Combine(root,$"replay-{iterations}-{count}.csv");
File.WriteAllLines(output,new[]{"Trial,Zemax_um,Release_um,Diff_um,ZemaxS5_mm,ReleaseS5_mm,GapDiff_um,ZemaxPass50,ReleasePass50,Same50,BeforeCompensation_um"}.Concat(lines));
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


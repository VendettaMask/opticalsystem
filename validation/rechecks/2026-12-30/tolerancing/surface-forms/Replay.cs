using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var (repo, data, output) = (args[0], args[1], args[2]);
var bin = repo + "/src/OpticalSystemDesign.App/bin/Release/net10.0";
AssemblyLoadContext.Default.Resolving += (c, a) => File.Exists(bin + "/" + a.Name + ".dll")
    ? c.LoadFromAssemblyPath(Path.GetFullPath(bin + "/" + a.Name + ".dll")) : null;
var file = repo + "/src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx";
if (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))) != "B08F276F4BE00FB0D578D3DF88FEECE2A0897E34B1F62169CB2C4DEC7DE0B40E")
    throw new InvalidDataException("Manufacturing sample has changed.");
var build = typeof(WorkbenchRuntime).GetMethod("BuildConfiguredTolerancingWorker", BindingFlags.Instance | BindingFlags.NonPublic)!;
var original=File.ReadAllText(file).ReplaceLineEndings("\n");
var prefix=original[..original.IndexOf("TOL COMP",StringComparison.Ordinal)];
var coefficients=File.ReadLines(data+"/coefficients.csv").Skip(1).Select(l=>l.Split(',')).ToLookup(a=>a[0]);
var sensitivity = new List<string>{"case,idx,native_min_um,min_um,error_min_um,native_max_um,max_um,error_max_um,saved_max_um"};
var samples=new List<string>{"case,trial,native_um,local_um,error_um"};
Directory.CreateDirectory(output);
using var app = WorkbenchApplication.Create("blank", bin + "/NoUserCatalogs", bin + "/LensLibrary");
var resolve = app.Tolerancing.GetType().GetMethod("ResolveControlRows", BindingFlags.Static | BindingFlags.NonPublic)!;
foreach(var g in File.ReadLines(data+"/cases.csv").Skip(1).Select(l=>l.Split(',')).GroupBy(a=>a[0]))
{
    var head=g.First();
    var lens=prefix.Replace("\nSURF 2\n","\n"+(head[1]==""?"":head[1].Replace('|','\n')+"\n")+"SURF 2\n")+head[2].Replace('|','\n')+"\n";
    var path=Path.GetFullPath(output+"/"+g.Key+".zmx");
    File.WriteAllText(path,lens,Encoding.Unicode);
    await app.Documents.OpenAsync(path);
    var active = (IReadOnlyList<ToleranceOperandDto>)resolve.Invoke(null, [app.Tolerancing.GetImportedOperands()])!;
    if (active.Any(r=>!r.Enabled))throw new Exception(g.Key);
    var rt=new WorkbenchRuntime(new ZemaxZmxImporter().Import(lens),null,null);
    Tolerancing Study(Optic optic) => (Tolerancing)build.Invoke(rt, [optic, active, ToleranceCriterion.RmsSpotRadius,
        null, ToleranceCompensationAlgorithm.DampedLeastSquares, null, null])!;
    var sa = new SensitivityAnalysis(rt.CurrentOptic, Study(rt.CurrentOptic));
    var nom=sa.EvaluateNominal(0, default).Criterion;
    var result=sa.Run(0);
    double worst=0;
    double? observed=null;
    foreach(var sample in coefficients[g.Key].GroupBy(row=>int.Parse(row[1])))
    {
        var copy=rt.CurrentOptic.Clone();
        var study=Study(copy);
        foreach(var overlay in sample)
        {
            var mode=overlay[4] switch
            {
                "TEXI"=>SurfaceFormMode.FringeZernike,"TEZI"=>SurfaceFormMode.StandardZernike,
                "ISOA"=>SurfaceFormMode.IsoPower,"ISOB"=>SurfaceFormMode.IsoIrregularityPv,
                "ISOC"=>SurfaceFormMode.IsoRotationalIrregularityPv,_=>SurfaceFormMode.IsoIrregularityRms
            };
            var form = new SurfaceFormPerturbation("measured",1,mode,1,true,2,5,IsoSurfaceFormUnit.Nanometers,.6328);
            form.ApplyMeasuredSag(copy,overlay.Skip(6).Select(x=>double.Parse(x)*10).ToArray(),double.Parse(overlay[5])*10);
        }
        var measured=study.Evaluate().Criterion*1000;
        if(sample.Key==0){observed=measured-nom*1000;continue;}
        var native=double.Parse(sample.First()[2])*10000;
        var error=measured-native;
        worst=Math.Max(worst,Math.Abs(error));
        samples.Add($"{g.Key},{sample.Key},{native:R},{measured:R},{error:R}");
    }
    foreach(var line in g)
    {
        var index=int.Parse(line[3]);
        var row=result.Single(r=>r.Perturbation==studyName(active[index]));
        var low=(row.NegativeCriterion-nom)*1000;
        var high=(row.PositiveCriterion-nom)*1000;
        double a=double.Parse(line[5])*10000,b=double.Parse(line[6])*10000;
        Console.WriteLine($"{g.Key,-21} min={low-a:g5} max={high-b:g5} MC={worst:g5} saved={observed-b:g5}");
        sensitivity.Add($"{g.Key},{index},{a:R},{low:R},{low-a:R},{b:R},{high:R},{high-b:R},{observed:R}");
    }
}
File.WriteAllLines(output+"/sensitivity.csv",sensitivity);
File.WriteAllLines(output+"/samples.csv",samples);
string studyName(ToleranceOperandDto row)=>(string)typeof(WorkbenchRuntime).GetMethod("ToleranceOperandName",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[row])!;

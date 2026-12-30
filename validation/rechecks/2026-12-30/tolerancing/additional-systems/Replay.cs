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
var operandName = typeof(WorkbenchRuntime).GetMethod("ToleranceOperandName", BindingFlags.Static | BindingFlags.NonPublic)!;
Directory.CreateDirectory(output);
foreach(var id in args.Skip(3))
{
    var file = Path.GetFullPath(output+"/"+id+".zmx");
    var spec=id.Split('-');
    var system=spec[4];
    var relative=system=="Cooke"?"Objectives/Cooke 40 degree field.zmx":
        system=="Asphere"?"Objectives/Even Asphere.zmx":"Zoom systems/Zoom lens.zmx";
    var lens=File.ReadAllText(Path.Combine(repo,"src/OpticalSystemDesign.App/Assets/SequentialExamples",relative));
    var tol=File.ReadAllText(Path.Combine(data,id,"tol.txt")).Trim().ReplaceLineEndings("\r\n");
    lens=Regex.Replace(lens,@"(?m)^(TOL |TCMM ).*\r?\n","");
    lens=lens.Replace("MNUM ",tol+"\r\nMNUM ");
    if(system.StartsWith("Zoom"))lens=lens.Replace("MNUM 3 1","MNUM 3 "+system.Substring(4));
    if(spec.Contains("asym"))lens=lens.Replace("XFLN 0 0 0","XFLN 0 3 -7").Replace("YFLN 0 14 20","YFLN 0 12 16");
    File.WriteAllText(file,lens,Encoding.Unicode);
    if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))!=File.ReadAllText(Path.Combine(data,id,"sha256.txt")).Trim())
        throw new InvalidDataException("Different native and local prescription: "+id);
    using var app = WorkbenchApplication.Create("blank", bin + "/NoUserCatalogs", bin + "/LensLibrary");
await app.Documents.OpenAsync(Path.GetFullPath(file));
var rows = app.Tolerancing.GetImportedOperands();
var resolve = app.Tolerancing.GetType().GetMethod("ResolveControlRows", BindingFlags.Static | BindingFlags.NonPublic)!;
var active = (IReadOnlyList<ToleranceOperandDto>)resolve.Invoke(null, [rows])!;
var names = active.Where(row=>row.Kind!=ToleranceOperandKind.Compensator).Select(row=>(string)operandName.Invoke(null,[row])!).ToArray();
    int count=4;
    if(names.Length!=count) throw new Exception(id+" "+string.Join(",",names));
    var split=id.Split('-');
    int sampling=int.Parse(split[0]), cycles=int.Parse(split[1]);
    var fields = Enum.Parse<ToleranceFieldMode>(split[2].Replace("_",""));
    var criterion = split[3] switch
    {
        "BoresightError"=>ToleranceCriterion.Boresight,
        "GeometricMTFAverage" or "DiffMTFAverage"=>ToleranceCriterion.Mtf,
        _=>Enum.Parse<ToleranceCriterion>(split[3],true)
    };
    var mtf = criterion==ToleranceCriterion.Mtf?new ToleranceMtfSettingsDto(50,sampling,0,
        split[3].StartsWith("Geo")?ToleranceMtfMethod.Geometric:ToleranceMtfMethod.Fourier,
        OpticalSystemDesign.Application.Contracts.ToleranceMtfDirection.Average,false):null;
    var isSpot=criterion.Unit()=="mm";
    var local=isSpot?1e3:1;
    var native=isSpot?1e3:1;
    var subset = active.Where(row=>row.Kind==ToleranceOperandKind.Compensator? cycles>0:
        Array.IndexOf(names,(string)operandName.Invoke(null,[row])!)<count).ToArray();
    var compensation=split.Contains("od")?ToleranceCompensationAlgorithm.OrthogonalDescent:
        split.Contains("focus")?ToleranceCompensationAlgorithm.ParaxialFocus:ToleranceCompensationAlgorithm.DampedLeastSquares;
    var request = new TolerancingRequestDto(1,0,0,0,1234,cycles,subset,criterion,MtfSettings:mtf,
        CompensationAlgorithm:compensation,Evaluation:new(sampling,fields,split.Contains("split") && criterion.IsRms()));
    var watch=System.Diagnostics.Stopwatch.StartNew();
    try
    {
        var r=await app.Tolerancing.RunAsync(request);
        var values=r.SensitivityRows.ToDictionary(row=>row.Perturbation);
        var outRows=new List<string>{"position,code,field,native_nominal,nominal,native_min,min,native_max,max,nominal_error,min_error,max_error,rank"};
        double max=0,maxNom=0; int worst=-1;
        foreach(var line in File.ReadLines($"{data}/{id}/raw.csv").Skip(1))
        {
            var cols=line.Split(',');
            int i=int.Parse(cols[0]),f=int.Parse(cols[4]);
            if(i>=count)continue;
            if(!values.TryGetValue(names[i],out var pair))throw new InvalidDataException($"{names[i]} {values.Keys.FirstOrDefault()} {r.Summary}");
            double At(string text,IReadOnlyList<ToleranceFieldValueDto>? items) => local * (f==0?double.Parse(text):items!.Single(v=>v.FieldNumber==f).Value);
            var nom=At(r.SensitivityStatistics!.Nominal,r.NominalFields);
            var minus=At(pair.NegativeMerit,pair.NegativeFields)-nom;
            var plus=At(pair.PositiveMerit,pair.PositiveFields)-nom;
            double zn=double.Parse(cols[5])*native,zm=double.Parse(cols[6])*native,zp=double.Parse(cols[7])*native;
            if(Math.Max(Math.Abs(minus-zm),Math.Abs(plus-zp))>max){max=Math.Max(Math.Abs(minus-zm),Math.Abs(plus-zp));worst=i+1;}
            maxNom=Math.Max(maxNom,Math.Abs(nom-zn));
            outRows.Add($"{i+1},{cols[1]},{f},{zn:R},{nom:R},{zm:R},{minus:R},{zp:R},{plus:R},{nom-zn:R},{minus-zm:R},{plus-zp:R},{Array.IndexOf(r.SensitivityRows.ToArray(),pair)+1}");
        }
        File.WriteAllLines($"{output}/{id}.csv",outRows);
        Console.WriteLine($"{id} {outRows.Count-1} nomDiff={maxNom:G7} maxDelta={max:G7} row={worst} t={watch.Elapsed.TotalSeconds:F2}");
    }
    catch(Exception ex){Console.WriteLine(id+" "+ex);Environment.ExitCode=1;}
}

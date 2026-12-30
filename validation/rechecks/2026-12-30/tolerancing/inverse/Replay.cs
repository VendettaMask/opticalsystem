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
var operandName = typeof(WorkbenchRuntime).GetMethod("ToleranceOperandName", BindingFlags.Static | BindingFlags.NonPublic)!;
using var app = WorkbenchApplication.Create("blank", bin + "/NoUserCatalogs", bin + "/LensLibrary");
await app.Documents.OpenAsync(Path.GetFullPath(file));
var rows = app.Tolerancing.GetImportedOperands();
foreach (var mode in new[]{ToleranceAnalysisMode.InverseLimit,ToleranceAnalysisMode.InverseIncrement})
{
    var run = await app.Tolerancing.RunAsync(new TolerancingRequestDto(1,0,0,0,1234,1,rows,
        Mode:mode, InverseValue:mode==ToleranceAnalysisMode.InverseLimit?.017:.002));
    var native=File.ReadAllLines(Path.Combine(data, mode+"-native.csv")).Skip(1).Select(s=>s.Split(',')).ToArray();
    if (native.Length!=48 || run.InverseRows?.Count!=48) throw new InvalidDataException("48 rows required");
    var lines=new List<string>{"number,code,endpoint,unit,native_tolerance,local_tolerance,error,native_um,local_um,error_um,status"};
    for(int i=0;i<48;i++)
    {
        var x=native[i];
        var row=run.InverseRows[i];
        bool length=x[1] is "TRAD" or "TTHI" or "TEDX" or "TEDY" or "TEZI";
        var unit=length?"mm":x[1] is "TETX" or "TETY"?"deg":"1";
        for(int j=0;j<2;j++)
        {
            var side=j==0?"min":"max";
            var point=j==0?row.Minimum:row.Maximum;
            double a=double.Parse(x[j+2])*(length?10:1), b=double.Parse(point.AdjustedTolerance);
            double c=double.Parse(x[j+4])*1e4, d=double.Parse(point.Criterion)*1e3;
            if(!double.IsFinite(b-a+d-c)) throw new InvalidDataException();
            lines.Add($"{i+1},{x[1]},{side},{unit},{a:R},{b:R},{b-a:R},{c:R},{d:R},{d-c:R},{point.Status}");
        }
    }
    File.WriteAllLines(Path.Combine(output,mode+".csv"), lines);
    Console.WriteLine($"{mode} {lines.Count-1} endpoints");
}

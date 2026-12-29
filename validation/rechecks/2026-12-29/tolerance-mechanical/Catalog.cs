using System.Globalization;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using OpticalSystemDesign.Application.Services;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var root = Path.GetFullPath(args[0]);
var bin = Path.Combine(root, "src/OpticalSystemDesign.App/bin/Release/net10.0");
AssemblyLoadContext.Default.Resolving += (c, a) => File.Exists(bin + "/" + a.Name + ".dll")
    ? c.LoadFromAssemblyPath(Path.GetFullPath(bin + "/" + a.Name + ".dll")) : null;
var examples = Path.Combine(root, "src/OpticalSystemDesign.App/Assets/SequentialExamples");
var paths = Directory.EnumerateFiles(examples, "*", SearchOption.AllDirectories)
    .Where(path => Path.GetExtension(path).Equals(".zmx", StringComparison.OrdinalIgnoreCase))
    .OrderBy(path => path, StringComparer.Ordinal).ToArray();
var result = new List<string> { "Example,ExpectedRows,ImportedRows,EnabledRows,Result" };
int total = 0, problems = 0;
using var app = WorkbenchApplication.Create("blank", bin + "/NoUserCatalogs", bin + "/LensLibrary");
foreach (var path in paths)
{
    var name = Path.GetRelativePath(examples, path).Replace('\\', '/');
    int expected = File.ReadLines(path).Count(line => Regex.IsMatch(line.TrimStart(), @"(?i)^TOL\s+(?!TOFF\b)"));
    try
    {
        await app.Documents.OpenAsync(path);
        var rows = app.Tolerancing.GetImportedOperands();
        var enabled = rows.Count(r => r.Enabled);
        total += rows.Count;
        var valid = expected == rows.Count && enabled == expected
            && (expected == 0 || app.Tolerancing.ValidateOperands(rows).IsValid);
        result.Add($"\"{name}\",{expected},{rows.Count},{enabled},{(valid ? "OK" : "REVIEW")}");
        if (!valid) problems++;
    }
    catch (Exception error)
    {
        Console.WriteLine(name + " " + error.GetBaseException().Message);
        result.Add($"\"{name}\",{expected},,,ERROR");
        problems++;
    }
    if ((result.Count - 1) % 10 == 0) Console.WriteLine($"{result.Count - 1}/{paths.Length}");
}
File.WriteAllLines(Path.Combine(args[1], "catalog.csv"), result, Encoding.UTF8);
Console.WriteLine($"Examples {paths.Length}, imported {total} records, errors {problems}.");
if (paths.Length != 95 || total != 50 || problems != 0) throw new InvalidDataException("Review import results.");

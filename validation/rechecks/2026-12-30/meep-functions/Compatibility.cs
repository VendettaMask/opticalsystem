using System.Globalization;
using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.MicroOptics;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var root = Path.GetFullPath(Path.Combine(args[0], "../../../.."));
var work = Directory.CreateDirectory(Path.Combine(root, "artifacts", "meep-mixed")).FullName;
var summary = new List<string> { "file,format,restored_format" };
string Format(string path)
{
    using var json = JsonDocument.Parse(File.ReadAllBytes(path));
    return json.RootElement.GetProperty("Format").GetString()!;
}
var archive = Path.Combine(work, "restore.micro.json");
foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "validation", "rechecks"),
    "*.micro.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
{
    var project = await NanoSceneFile.LoadProjectAsync(path);
    await NanoSceneFile.SaveProjectAsync(archive, project);
    var copy = await NanoSceneFile.LoadProjectAsync(archive);
    if (JsonSerializer.Serialize(project.Scene) != JsonSerializer.Serialize(copy.Scene) ||
        project.Spectrum.Length != copy.Spectrum.Length ||
        project.FiniteField?.AllFields().Count() != copy.FiniteField?.AllFields().Count())
        throw new InvalidDataException(path);
    summary.Add($"{Path.GetRelativePath(root, path).Replace('\\','/')},{Format(path)},{Format(archive)}");
}
File.WriteAllLines(Path.Combine(work, "compatibility.csv"), summary);
Console.WriteLine($"Round-tripped {summary.Count - 1} files");

// Split each current into eight equal, coincident copies. Compare all
// sixteen recorders with the two independent native Meep sample series.
var scene = MicroOpticsExamples.FiniteMixed().Scene;
var pair = scene.Finite!.Sources(scene).Select(s => s with
    { Profile = s.Profile! with { Amplitude = s.Profile.Amplitude / 8 } }).ToArray();
var full = scene.WithSources(Enumerable.Range(0, 8).SelectMany(_ => pair).ToArray())
    .WithMonitors(Enumerable.Range(0, 8).SelectMany(_ => scene.Monitors).ToArray());
var result = NanoFiniteSolver.Calculate(full);
await NanoSceneFile.SaveProjectAsync(archive, new(full, [], result));
var restored = await NanoSceneFile.LoadProjectAsync(archive);
var fields = restored.FiniteField!.AllFields().ToArray();
if (fields.Length != 16 || restored.Scene.Finite!.Sources(restored.Scene).Count() != 16)
    throw new InvalidDataException("Source or monitor count");
double[][] Native(string name) => File.ReadLines(Path.Combine(args[0], name)).Skip(1)
    .Select(row => row.Split(',').Select(value => double.Parse(value)).ToArray()).ToArray();
var traces = Native("trace.csv");
var phasors = Native("phasor.csv");
double dt = 0, df = 0;
for (int i = 0; i < fields.Length; i++)
{
    var f = fields[i];
    if (f.MonitorIndex != i || f.Excitations?.Count != 16 || f.Values.Count != 25 ||
        f.Trace?.Samples.Count != 4049 || f.Step != 4048)
        throw new InvalidDataException($"Recording {i}");
    for (int k = 0; k < 4049; k++)
        dt = Math.Max(dt, (f.Trace.Samples[k] - traces[k][1 + i % 2]).Magnitude);
    for (int k = 0; k < 25; k++)
    {
        var row = phasors[(i % 2) * 25 + k];
        df = Math.Max(df, (f.Values[k] - new Complex(row[4], row[5])).Magnitude);
    }
}
Console.WriteLine($"16 sources, 16 monitors. Max differences: {dt:R} (trace), {df:R} (DFT)");
if (!(dt <= 2e-12 && df <= 1e-13)) throw new InvalidDataException("Native comparison failed");

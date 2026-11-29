using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Concurrent;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Raytrace;

var repository = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
var mode = args.Length > 2 ? args[2] : "no-ri";
var limitSeconds = args.Length > 3 ? int.Parse(args[3]) : 45;
var logicalProcessors = args.Length > 5 ? int.Parse(args[5]) : 2;
Directory.CreateDirectory(output);
try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; if (OperatingSystem.IsWindows()) Process.GetCurrentProcess().ProcessorAffinity = (nint)((1L << logicalProcessors) - 1); } catch { }
var options = new JsonSerializerOptions { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
var settingsPath = Path.Combine(output, "selected-settings.json");
if (!File.Exists(settingsPath)) settingsPath = Path.Combine(Path.GetDirectoryName(output)!, "selected-settings.json");
var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(settingsPath))!;
var sources = new[] {
    "Image Simulation/Example 2, Double Gauss Experimental Arrangement.ZMX",
    "Image Simulation/Example 1, A singlet eyepiece.ZMX",
    "Objectives/Double Gauss 28 degree field.zmx"
};
if (mode == "comparison") sources = sources.Concat(new[] {
    "Image Simulation/Example 4, a diffraction limited system.ZMX",
    "Image Simulation/Example 6, tilted image plane.ZMX"
}).ToArray();
if (mode is "phase" or "full") sources = sources.Append("Image Simulation/Example 6, tilted image plane.ZMX").ToArray();
if (args.Length > 4) sources = sources.Where(source => source.Contains(args[4], StringComparison.OrdinalIgnoreCase)).ToArray();
var results = new List<object>();
void Write() => File.WriteAllText(Path.Combine(output, mode + ".json"), JsonSerializer.Serialize(new {
    Scope = "Read-only, same-settings image simulation stage timings. No optical precision certification.",
    CoreSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(Optic).Assembly.Location))),
    ApplicationSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(WorkbenchRuntime).Assembly.Location))),
    Worker = $"BelowNormal, {logicalProcessors} logical processors; each stage capped at {limitSeconds} seconds", Mode = mode, Results = results
}, options));
foreach (var relative in mode is "stacks" or "full-stacks" ? sources.Take(1) : sources)
{
    var source = Path.Combine(repository, "src/OpticalSystemDesign.App/Assets/SequentialExamples", relative);
    var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(source);
    var optic = imported.ActiveOptic;
    var runtime = new WorkbenchRuntime(optic);
    var settings = runtime.MergeAnalysisSettings("Image Simulation", saved);
    if (mode == "comparison")
    {
        settings["NumRays"] = "8 x 8";
        settings["ImageWidth"] = "32";
        settings["ImageHeight"] = "24";
        settings["WavelengthNumber"] = "1";
    }
    if (mode is "no-ri" or "rename" or "stacks") settings["RelativeIllumination"] = "False";
    if (mode == "rename") optic.Name = "Anonymous system";
    var analysis = (ImageSimulationAnalysis)typeof(WorkbenchRuntime).GetMethod("CreateAnalysis", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(runtime, ["Image Simulation", settings])!;
    var config = (ImageSimulationConfig)typeof(ImageSimulationAnalysis).GetField("_config", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(analysis)!;
    var watch = Stopwatch.StartNew();
    var cpuStart = Process.GetCurrentProcess().TotalProcessorTime;
    var allocatedStart = GC.GetTotalAllocatedBytes();
    using var submissions = args.Contains("--measure") ? SequentialTraceMeasurement.Begin() : null;
    object? measured = null; string? error = null;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(limitSeconds));
    using var cancel = ComputationCancellation.Push(timeout.Token);
    long checkpoints = 0;
    var stacks = new ConcurrentDictionary<string, int>();
    Action observe = () =>
    {
        if (Interlocked.Increment(ref checkpoints) % 10000 != 0) return;
        var frames = new StackTrace(false).GetFrames().Select(frame => frame.GetMethod())
            .Where(method => method?.DeclaringType?.Namespace?.StartsWith("OpticalSystemDesign.Core") == true)
            .Select(method => method!.DeclaringType!.Name + "." + method.Name).Take(18);
        stacks.AddOrUpdate(string.Join(" <- ", frames), 1, (_, value) => value + 1);
    };
    using var observer = mode is "stacks" or "full-stacks" ? (IDisposable)typeof(ComputationCancellation)
        .GetMethod("ObserveCheckpoints", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [observe])! : null;
    Console.WriteLine($"START {mode} {relative}");
    try
    {
        if (mode == "phase")
        {
            var wave = optic.Wavelengths.First(wavelength => wavelength.IsPrimary);
            var values = DiffractionEngine.ComputeHuygensPsf(optic, (.1, .2), wave, 8, 9, .02,
                aimAtStop: optic.RayAimingEnabled).Values.Cast<double>().ToArray();
            measured = new { Width = 9, Height = 9, Values = values,
                ImageSha256 = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values))) };
        }
        else if (mode == "basis")
        {
            measured = ImageSimulationEngine.GenerateBasis(optic, optic.Wavelengths.First(wave => wave.IsPrimary), config).GeometricFallbackCount;
        }
        else if (mode == "axis")
        {
            var value = IlluminationMetrics.Evaluate(optic, (0, 0), config.WavelengthsMicrometers[0], 32);
            measured = value;
        }
        else if (mode == "grid")
        {
            var maximum = FieldCoordinates.MaximumRadius(optic.Fields);
            var halfY = config.FieldHeight > 0 && maximum > 1e-12 ? Math.Clamp(config.FieldHeight / (2 * maximum), 1e-9, 1) : 1;
            var halfX = Math.Clamp(halfY * config.ImageWidth / Math.Max(1.0, config.ImageHeight), 1e-9, 1);
            var fields = (from row in Enumerable.Range(0, 9) from column in Enumerable.Range(0, 9)
                select (config.FieldCenterX - halfX + 2 * halfX * column / 8, config.FieldCenterY + halfY - 2 * halfY * row / 8)).ToArray();
            var values = IlluminationMetrics.EvaluateFields(optic, fields, config.WavelengthsMicrometers[0], 32);
            measured = new { Fields = values.Count, Nodes = values.Sum(value => value.SampledPupilNodes), MaximumNodes = values.Max(value => value.SampledPupilNodes), Values = values };
        }
        else
        {
            var data = runtime.BuildAnalysisData("Image Simulation", settings, timeout.Token);
            measured = new { data.Outcome, data.OutcomeReason,
                ImageSha256 = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data.PlotSeries))),
                Pixels = data.PlotSeries.SelectMany(series => series.Points).Select(point => new[] { point.Red, point.Green, point.Blue }).ToArray(),
                Values = data.Values.Where(pair => pair.Key is "Pipeline" or "EffectiveAberrationMode" or "MeanAbsoluteChange" or "MaximumOutputValue" or "OutputShape").ToDictionary() };
        }
    }
    catch (Exception exception) { error = exception.ToString(); }
    watch.Stop();
    results.Add(new { Source = relative, SourceSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))),
        optic.Name, Surfaces = optic.SurfaceGroup.Items.Count, optic.FieldDefinition, optic.RayAimingEnabled,
        Settings = settings, Seconds = watch.Elapsed.TotalSeconds,
        CpuSeconds = (Process.GetCurrentProcess().TotalProcessorTime - cpuStart).TotalSeconds,
        AllocatedBytes = GC.GetTotalAllocatedBytes() - allocatedStart, RaySubmissions = submissions?.RayCount,
        TimedOut = timeout.IsCancellationRequested, Measured = measured, Error = error,
        Checkpoints = checkpoints, StackSamples = stacks.OrderByDescending(pair => pair.Value).Take(20).ToArray() });
    Write();
    Console.WriteLine($"DONE {watch.Elapsed.TotalSeconds:F3}s {relative} {(error is null ? "OK" : "ERROR")}");
}

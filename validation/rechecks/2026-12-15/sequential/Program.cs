using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;

if (!(args.Length == 2 && args[1] == "--grid") &&
    !(args.Length == 3 && args[2] is "--mtf" or "--psf"))
    throw new ArgumentException("Probe <repository> --grid | Probe <repository> <scratch> --mtf|--psf");
var folder = Path.GetFullPath(args[0]);
if (args[1] == "--grid")
{
    GridBench.Run(folder);
    return;
}
var scratch = Path.GetFullPath(args[1]);
Directory.CreateDirectory(scratch);
var reference = Path.Combine(folder, "validation/rechecks/2026-11-08/fft-default-phase-recovery");
using var archive = ZipFile.OpenRead(Path.Combine(reference, "formal-evidence.zip"));
using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(reference, "converged-native-comparison.json")));
using var models = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,
    "validation/rechecks/2026-12-12/accuracy/study-95/final-models.json")));
var core = Hash(typeof(FftPupilSampling).Assembly.Location);
var application = Hash(typeof(WorkbenchRuntime).Assembly.Location);
foreach (var row in manifest.RootElement.GetProperty("rows").EnumerateArray())
{
    var index = row.GetProperty("index").GetInt32();
    var key = row.GetProperty("key").GetString()!;
    if ((key == "MTF") != (args[2] == "--mtf")) continue;
    // The archived #831 already passed the later study. The other PSF rows
    // cover its nine differences and two close rows.
    if (index == 831) continue;
    var path = Path.Combine(scratch, $"{index}.json");
    using var stream = archive.GetEntry($"formal/{index:D4}/request.json")!.Open();
    using var bytes = new MemoryStream();
    stream.CopyTo(bytes);
    var hash = Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray()));
    if (hash != row.GetProperty("requestSha256").GetString()) throw new InvalidDataException("Request identity");
    using var input = JsonDocument.Parse(bytes.ToArray());
    var request = input.RootElement.GetProperty("request");
    var settings = request.GetProperty("workbenchSettings").Deserialize<Dictionary<string,string>>()!;
    var sourceHash = row.GetProperty("native")[0].GetProperty("sourceSha256").GetString();
    var lens = models.RootElement.EnumerateArray().Single(model =>
        model.GetProperty("sourceSha256").GetString() == sourceHash).GetProperty("lens").GetString()!;
    var source = Path.Combine(folder, "src/OpticalSystemDesign.App/Assets/SequentialExamples", lens);
    if (Hash(source) != sourceHash || settings["Sampling"] != (key == "FFT PSF Cross Section" ? "32" : "64"))
        throw new InvalidDataException("Source or sampling");
    var configuration = request.GetProperty("configuration").GetInt32();
    var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(source);
    var runtime = new WorkbenchRuntime(imported.Configurations[configuration - 1]);
    if (key != "MTF")
    {
        var psf = runtime.BuildAnalysisData(key, settings);
        if (psf.Outcome != AnalysisOutcome.Success ||
            psf.Values["FourierSamplingValidation"] is not FourierValidationReport { Validated: true } validated ||
            validated.RequestedPupilSampling != int.Parse(settings["Sampling"]) || psf.PlotSeries.Count != 1)
            throw new InvalidDataException($"Unexpected PSF result: {index}, {psf.OutcomeReason}");
        var series = psf.PlotSeries.Single();
        var isGrid = key == "PSF";
        if (series.Points.Count != (isGrid ? 16384 : 201) || series.XUnit != AnalysisAxisUnit.Micrometer ||
            series.XQuantity != AnalysisAxisQuantity.ImageHeight ||
            (isGrid && (series.YUnit != AnalysisAxisUnit.Micrometer || series.YQuantity != AnalysisAxisQuantity.ImageHeight)) ||
            (isGrid ? series.ValueQuantity : series.YQuantity) != AnalysisAxisQuantity.Irradiance ||
            (isGrid ? series.ValueUnit : series.YUnit) != AnalysisAxisUnit.Dimensionless)
            throw new InvalidDataException("PSF units or dimensions");
        var points = series.Points.Select(p => new { x = p.X, y = p.Y, value = p.Value });
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new { index, key, lens, configuration, sourceHash,
            core, application, returned = validated.ReturnedPupilSampling, points }));
        Console.WriteLine($"{index}: {key}, {validated.ReturnedPupilSampling}, {Hash(path)}");
        continue;
    }
    var selected = runtime.BuildAnalysisData("MTF", settings);
    if (selected.Outcome != AnalysisOutcome.Unavailable || selected.PlotSeries.Count != 0 ||
        selected.Values["PupilPhaseSampling"] is not FftPupilSampling { Status: FftPhaseSamplingStatus.UndersampledPhase } phase ||
        phase.MaximumStepWaves <= .5) throw new InvalidDataException($"Unexpected selected grid status: {index}");
    settings["FourierSamplingMode"] = "Automatic";
    var result = runtime.BuildAnalysisData("MTF", settings);
    if (result.Outcome != AnalysisOutcome.Success ||
        result.Values["FourierSamplingValidation"] is not FourierValidationReport { Validated: true } report ||
        report.RequestedPupilSampling != 64 || report.ReturnedPupilSampling <= 64 ||
        result.PlotSeries.Count != 2 || result.PlotSeries.Any(series => series.Points.Count != 300 ||
            series.XUnit != AnalysisAxisUnit.CyclesPerMillimeter || series.YUnit != AnalysisAxisUnit.Dimensionless ||
            series.XQuantity != AnalysisAxisQuantity.SpatialFrequency || series.YQuantity != AnalysisAxisQuantity.Modulation))
        throw new InvalidDataException($"Unexpected adaptive result: {index}, {result.OutcomeReason}");
    var curves = result.PlotSeries.Select(series => new { series.Name, x = series.Points.Select(point => point.X),
        y = series.Points.Select(point => point.Y) });
    File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new { index, lens, configuration, sourceHash, core, application,
        selectedStep = phase.MaximumStepWaves, returned = report.ReturnedPupilSampling, curves }));
    Console.WriteLine($"{index}: {phase.MaximumStepWaves:G7} waves, {report.ReturnedPupilSampling}, {Hash(path)}");
}

static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

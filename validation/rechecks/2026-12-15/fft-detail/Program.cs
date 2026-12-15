using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;

var output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(output);
var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(PsfAnalysis).Assembly.Location)));
if (args[1] == "log")
{
    var optic = Optic.CreateCookeTriplet();
    var results = new List<object>();
    foreach (var wave in new[] { 0, 1 })
    foreach (var normalize in new[] { false, true })
    foreach (var axis in new[] { "X", "Y" })
    {
        AnalysisSeries Profile(string mode) => new FftPsfCrossSectionAnalysis(optic, 64, wavelengthNumber: wave,
            fieldNumber: 1, type: axis + "-" + mode, normalize: normalize).GenerateData().PlotSeries.Single();
        var linear = Profile("linear");
        var log = Profile(axis == "X" ? "log" : "对数");
        if (linear.YUnit != AnalysisAxisUnit.Dimensionless || log.YUnit != AnalysisAxisUnit.Decibel ||
            !linear.Points.Select(p => p.X).SequenceEqual(log.Points.Select(p => p.X)))
            throw new InvalidDataException("Inconsistent axes");
        var maxError = linear.Points.Zip(log.Points, (a, b) => Math.Abs(10 * Math.Log10(Math.Max(1e-12, a.Y)) - b.Y)).Max();
        results.Add(new { axis, wave, normalize, points = log.Points.Count, minDb = log.Points.Min(p => p.Y),
            maxDb = log.Points.Max(p => p.Y), maxError, linearHash = Hash(linear.Points) });
    }
    Console.WriteLine(JsonSerializer.Serialize(new { hash, results }));
    return;
}
if (args[1] is not ("matched" or "cones" or "rim")) throw new ArgumentException("Use log, cones, rim or matched");
const string reference = "validation/rechecks/2026-11-08/fft-default-phase-recovery";
using var archive = ZipFile.OpenRead(Path.Combine(reference, "formal-evidence.zip"));
using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(reference, "converged-native-comparison.json")));
using var models = JsonDocument.Parse(File.ReadAllBytes("validation/rechecks/2026-12-12/accuracy/study-95/final-models.json"));
if (args[1] is "cones" or "rim")
{
    using var frozen = ZipFile.OpenRead("validation/repairs/2026-10-21/sequential-corpus-full-evidence.zip");
    foreach (var file in frozen.Entries.Where(f => f.FullName.EndsWith("fft-psf-cross-section/native/data.txt", StringComparison.Ordinal)))
    {
        var ids = file.FullName.Split('/')[2].Split('-');
        var index = int.Parse(ids[0]);
        if (args[1] == "rim" && index is not (195 or 247 or 739 or 2725)) continue;
        var model = models.RootElement.EnumerateArray().Single(x => x.GetProperty("index").GetInt32() == int.Parse(ids[1]));
        using var st = frozen.GetEntry(file.FullName.Replace("data.txt", "request.json"))!.Open();
        using var req = JsonDocument.Parse(st);
        var source = Path.Combine("src/OpticalSystemDesign.App/Assets/SequentialExamples", model.GetProperty("lens").GetString()!);
        if (Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(source))) != model.GetProperty("sourceSha256").GetString())
            throw new InvalidDataException("Source identity");
        var number = req.RootElement.GetProperty("wavelength").GetInt32();
        var field = req.RootElement.GetProperty("field").GetInt32();
        var cfg = req.RootElement.GetProperty("configuration").GetInt32();
        try
        {
            var optic = (await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(source)).Configurations[cfg - 1];
            if (optic.ImageSpaceAfocal || number < 1) { Console.WriteLine(JsonSerializer.Serialize(new { index, skip = "outside domain" })); continue; }
            var color = optic.Wavelengths[number - 1];
            var direction = SpotAnalysisEngine.DefinedFields(optic)[field - 1];
            if (args[1] == "rim")
            {
                Vector3D Marginal(double px, double py)
                {
                    var ray = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(direction.Hx, direction.Hy,
                        px, py, color.Micrometers, optic.RayAimingEnabled).Rays.Single();
                    return optic.SequentialRayTracer.TraceToSurface(ray, optic.SurfaceGroup.Items.Count - 1)!.Direction;
                }
                var rays = new[] { Marginal(0, 0), Marginal(0, 1), Marginal(0, -1), Marginal(1, 0), Marginal(-1, 0) };
                double Aspect(Vector3D[] directions, bool normalize)
                {
                    var chief = directions[0];
                    double Sine(Vector3D edge)
                    {
                        var cos = chief.X * edge.X + chief.Y * edge.Y + chief.Z * edge.Z;
                        if (normalize) cos /= chief.Length * edge.Length;
                        return Math.Sin(Math.Acos(Math.Clamp(cos, -1, 1)));
                    }
                    return (Sine(directions[3]) + Sine(directions[4])) / (Sine(directions[1]) + Sine(directions[2])) - 1;
                }
                var localRays = rays.Select(r => optic.SurfaceGroup.Items[^1].CoordinateSystem.ToLocalDirection(r)).ToArray();
                var cone = new { raw = Aspect(rays, false), unit = Aspect(rays, true),
                    local = Aspect(localRays, false), localUnit = Aspect(localRays, true) };
                foreach (var (sx, sy) in new[] { (1d, 1d), (1 + 1e-13, 1d), (1d, 1 + 1e-13), (1 + 1e-13, 1 + 1e-13),
                    (Math.BitIncrement(1d), 1d), (1d, Math.BitIncrement(1d)) })
                {
                    var grid = new PupilGridSpecification(32, true, true, sx) { StretchY = sy };
                    var axes = DiffractionEngine.ComputeFftAxisProfiles(optic, direction, color, 32, 64, color, explicitGrid: grid);
                    var countInside = (from x in Enumerable.Range(0, 32) from y in Enumerable.Range(0, 32)
                        where grid.Coordinate(x) * grid.Coordinate(x) + grid.YCoordinate(y) * grid.YCoordinate(y) <= 1
                        select x).Count();
                    AnalysisPoint[] Points(double[] values) => values.Select((v, i) => new AnalysisPoint((i-31) * axes.Spacing, v)).ToArray();
                    var outcome = PsfProfilePresentation.CreateCrossSectionDataFromProfiles("FFT PSF Cross Section",
                        "X", new AnalysisData("PSF", new Dictionary<string, object>()), Points(axes.Horizontal), Points(axes.Vertical),
                        axes.Unit, "X-线性", interpolateFftProfile: true);
                    Console.WriteLine(JsonSerializer.Serialize(new { index, hash, sx, sy, countInside, cone,
                        y = outcome.PlotSeries.Single().Points.Select(p => p.Y) }));
                }
                continue;
            }
            var rms = DiffractionEngine.WorkingFNumbers(optic, direction, color, optic.RayAimingEnabled);
            var arithmetic = DiffractionEngine.WorkingFNumbers(optic, direction, color, optic.RayAimingEnabled, true);
            var strict = (T: 0d, S: 0d);
            try { strict = DiffractionEngine.WorkingFNumbers(optic, direction, color, optic.RayAimingEnabled, true, true); }
            catch (InvalidOperationException) { }
            var count = req.RootElement.GetProperty("pupilSampling").GetInt32();
            var phases = new List<FftPupilSampling>();
            AnalysisData profile;
            using (FftPupilSampling.RequireResolvedResults())
            using (FftPupilSampling.ObserveForValidation(phases))
                profile = new FftPsfCrossSectionAnalysis(optic, count, 2 * count, wavelengthNumber: number,
                    fieldNumber: field, type: "X-线性").GenerateData();
            if (profile.Outcome != AnalysisOutcome.Success) { Console.WriteLine(JsonSerializer.Serialize(new { index, skip = profile.Outcome.ToString() })); continue; }
            var points = profile.PlotSeries.Single().Points;
            Console.WriteLine(JsonSerializer.Serialize(new { index, color.Micrometers, rmsT = rms.Tangential, rmsS = rms.Sagittal,
                arithmeticT = arithmetic.Tangential, arithmeticS = arithmetic.Sagittal, strictT = strict.T, strictS = strict.S,
                count, hash, phase = phases.Max(p => p.MaximumStepWaves),
                x = points.Select(p => p.X), y = points.Select(p => p.Y) }));
        }
        catch (Exception e) { Console.WriteLine(JsonSerializer.Serialize(new { index, skip = e.GetType().Name })); }
    }
    return;
}
foreach (var row in manifest.RootElement.GetProperty("rows").EnumerateArray())
{
    var index = row.GetProperty("index").GetInt32();
    var key = row.GetProperty("key").GetString();
    if (key == "MTF" || index == 831) continue;
    using var stream = archive.GetEntry($"formal/{index:D4}/request.json")!.Open();
    using var bytes = new MemoryStream();
    stream.CopyTo(bytes);
    if (Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray())) != row.GetProperty("requestSha256").GetString())
        throw new InvalidDataException("Request identity");
    using var input = JsonDocument.Parse(bytes.ToArray());
    var request = input.RootElement.GetProperty("request");
    var sourceHash = row.GetProperty("native")[0].GetProperty("sourceSha256").GetString();
    var lens = models.RootElement.EnumerateArray().Single(m =>
        m.GetProperty("sourceSha256").GetString() == sourceHash).GetProperty("lens").GetString()!;
    var source = Path.Combine("src/OpticalSystemDesign.App/Assets/SequentialExamples", lens);
    if (Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(source))) != sourceHash)
        throw new InvalidDataException("Source identity");
    var configuration = request.GetProperty("configuration").GetInt32();
    var imported = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(source);
    var optic = imported.Configurations[configuration - 1];
    var wave = request.GetProperty("wavelength").GetInt32();
    var field = request.GetProperty("field").GetInt32();
    var picture = key == "PSF";
    if (wave < 1 || field != 1 || request.GetProperty("polarization").GetBoolean())
        throw new InvalidDataException("Unexpected selectors");
    foreach (var n in row.GetProperty("native").EnumerateArray().Select(s => s.GetProperty("sampling").GetInt32())
        .Prepend(request.GetProperty("pupilSampling").GetInt32()))
    {
        var phases = new List<FftPupilSampling>();
        AnalysisData data;
        // Offline finite sums only. Record all phase failures separately and never publish these as validated.
        using (FftPupilSampling.RequireResolvedResults())
        using (FftPupilSampling.ObserveForValidation(phases))
            data = picture
                ? new PsfAnalysis(optic, n, 2 * n, wave, field, imageDeltaMicrometers: .25,
                    zemaxCompatible: true, displaySize: 128).GenerateData()
                : new FftPsfCrossSectionAnalysis(optic, n, 2 * n, wavelengthNumber: wave,
                    fieldNumber: field, type: "X-线性").GenerateData();
        if (data.Outcome != AnalysisOutcome.Success || phases.Count == 0) throw new InvalidDataException($"No sum for {index}/{n}");
        var series = data.PlotSeries.Single();
        if (series.XUnit != AnalysisAxisUnit.Micrometer ||
            (picture ? series.ValueUnit : series.YUnit) != AnalysisAxisUnit.Dimensionless)
            throw new InvalidDataException("Unexpected units");
        var points = series.Points.Select(p => new { x = p.X, y = p.Y, value = p.Value });
        var phase = phases.Max(p => p.MaximumStepWaves);
        var resolved = phases.All(p => p.Status == FftPhaseSamplingStatus.ResolvedAtNodes);
        var spacing = data.Values["ImageDeltaMicrometers"];
        var stretch = data.Values.GetValueOrDefault("PupilGridStretchX");
        var peak = data.Values["UnaberratedPeakRatio"];
        var json = new { hash, index, n, wave, field, configuration, sourceHash, phase, resolved, spacing, stretch, peak, points };
        File.WriteAllBytes(Path.Combine(output, $"{index}-{n}.json"), JsonSerializer.SerializeToUtf8Bytes(json));
        Console.WriteLine($"{index}/{n} phase={phase:G6} resolved={resolved} pitch={spacing}");
    }
}

static string Hash(object input) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));

using System.Diagnostics;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Raytrace;
using Wavelength = OpticalSystemDesign.Core.Domain.Wavelength;
using PsfStep = OpticalSystemDesign.Core.Analysis.MetalAnalysisDevice.PsfStep;

namespace OpticalSystemDesign.Tests;

public sealed partial class MetalAnalysisTests
{
    private static async Task<Optic> Lens(string name, bool aim)
    {
        if (name == "Cooke")
        {
            var cooke = Optic.CreateCookeTriplet();
            cooke.RayAimingEnabled = aim;
            return cooke;
        }
        var path = name == "Conic interconnect" ? "Interconnects/Conic interconnect.ZMX" : $"Objectives/{name}.zmx";
        var example = SequentialExampleCatalog.Examples.Single(e => e.RelativePath == path);
        var runtime = new OpticalSystemDesign.Application.Runtime.WorkbenchRuntime(Optic.CreateBlank());
        await runtime.LoadAsync(example.FilePath);
        var optic = runtime.CurrentOptic;
        optic.RayAimingEnabled = aim;
        return optic;
    }

    [MetalFact]
    public async Task EvenPupil() => CheckLens(await Lens("Even Asphere", false));

    [MetalFact]
    public async Task FinitePupil() => CheckLens(await Lens("Relay lens", false));

    [MetalFact]
    public async Task FiniteAiming() => CheckLens(await Lens("Relay lens", true));

    [MetalFact]
    public async Task InfiniteAiming() => CheckLens(await Lens("Cooke", true));

    [MetalFact]
    public async Task ExtendedComplexCorrelation()
    {
        CheckOffAxis(await Lens("Even Asphere", false), 0);
        CheckOffAxis(await Lens("Relay lens", false), 0);
        CheckOffAxis(await Lens("Relay lens", true), 0);
        CheckOffAxis(await Lens("Cooke", true), 0);
        CheckOffAxis(await Lens("Conic interconnect", false), 0);
    }

    [MetalFact]
    public async Task ConicPupil()
    {
        var optic = await Lens("Conic interconnect", false);
        CheckLens(optic);
        optic.RayAimingEnabled = true;
        CheckLens(optic);
    }

    [MetalFact]
    public async Task AsphericStopMutation()
    {
        // Synthetic variation only. Exercise both scalar surface types
        // before the stop, then change the polynomial on this same optic.
        var optic = await Lens("Relay lens", true);
        var first = optic.SurfaceGroup.Items[1];
        optic.SurfaceGroup.Items[2].Conic = -.3;
        var radius = first.Radius;
        foreach (double a4 in new[] { 2e-8, -4e-8 })
        {
            first.Geometry = new EvenAsphereGeometry(radius, -.45, [0, a4, 1e-12]);
            optic.InvalidateRayTraceCache();
            CheckLens(optic);
        }
    }

    private void CheckLens(Optic optic)
    {
        var grid = new PupilGridSpecification(128, true, true, 1);
        foreach (double y in new[] { 0, .65 })
        {
            int rays = 0, probes = 0;
            WavefrontResult Run(bool enabled)
            {
                using var session = new AnalysisGpuSession(enabled);
                return WavefrontEngine.GenerateChiefRayGrid(optic, (0, y), optic.Wavelengths[0], grid,
                    optic.RayAimingEnabled, null, null, allowGeometricReference: true, useSystemFocalReference: false);
            }
            var cpu = Run(false);
            AnalysisGpuSession.PupilTraceObserver.Value = (n, elapsed) => rays += n;
            MetalAnalysisDevice.PupilWorkObserver.Value = (r, a, f) => { probes = a; log.WriteLine($"Phase3 replay {r}, stop probes {a}, CPU aims {f}"); };
            WavefrontResult gpu;
            try { gpu = Run(true); }
            finally
            {
                AnalysisGpuSession.PupilTraceObserver.Value = null;
                MetalAnalysisDevice.PupilWorkObserver.Value = null;
            }
            log.WriteLine($"Phase3 Y{y} Metal {rays} of {cpu.Samples.Count}, lost {cpu.VignettedRayCount}");
            Assert.InRange(rays, cpu.Samples.Count / 4, cpu.Samples.Count);
            Assert.Equal(optic.RayAimingEnabled, probes > 0);
            Assert.Equal(cpu.VignettedRayCount, gpu.VignettedRayCount);
            Assert.Equal(cpu.ReferenceOpticalPath, gpu.ReferenceOpticalPath);
            Assert.Equal(cpu.Samples.Count, gpu.Samples.Count);
            for (int i = 0; i < cpu.Samples.Count; i++) Assert.Equal(cpu.Samples[i], gpu.Samples[i]);
        }
    }

    [MetalFact]
    public async Task Phase3EvenTimingAndPrecision() => await CompareLens("Even Asphere", false);

    [MetalFact]
    public async Task Phase3FiniteTimingAndPrecision() => await CompareLens("Relay lens", false);

    [MetalFact]
    public async Task Phase3FiniteStopTimingAndPrecision() => await CompareLens("Relay lens", true);

    [MetalFact]
    public async Task Phase3InfiniteStopTimingAndPrecision() => await CompareLens("Cooke", true);

    [MetalFact]
    public async Task Phase3ConicTimingAndPrecision() => await CompareLens("Conic interconnect", false);

    private async Task CompareLens(string name, bool aim)
    {
        var master = await Lens(name, aim);
        string label = $"Phase3 {name} aim={aim}";
        var grid = new PupilGridSpecification(256, true, true, 1);
        log.WriteLine($"{label}, wavelength {master.Wavelengths[0].Nanometers} nm");
        var points = new List<PupilSample>();
        for (int row = 0; row < grid.SampleCount; row++)
            for (int column = 0; column < grid.SampleCount; column++)
                if (grid.ContainsSample(column, row))
                    points.Add(new(grid.Coordinate(column), grid.YCoordinate(row), 1));
        Assert.Equal(50617, points.Count);
        await Compare($"{label} trace", enabled => Task.FromResult(
            TraceTrial(master.Clone(), grid, points, enabled)), 0);
        foreach (string key in new[] { "PSF", "MTF" })
        {
            await Compare($"{label} {key} 256", async enabled =>
            {
                // Each service gets a fresh prescription, workspace and ray cache.
                using var workspace = new WorkspaceCoordinator(new OpticContext(master.Clone()));
                var analyses = new AnalysisService(workspace, new WorkbenchModeService(workspace));
                int replay = 0, probes = 0, retries = 0;
                MetalAnalysisDevice.PupilWorkObserver.Value = (r, p, f) => (replay, probes, retries) = (r, p, f);
                try
                {
                    var trial = await FullAnalysisTrial(analyses, key, false, enabled);
                    Assert.Equal(enabled && aim, probes > 0);
                    if (enabled) log.WriteLine($"{key} replay {replay}, probes {probes}, CPU aims {retries}, values {trial.Values.Length}");
                    return trial;
                }
                finally { MetalAnalysisDevice.PupilWorkObserver.Value = null; }
            }, key == "MTF" ? 3e-12 : 1e-10);
        }
    }

    // Stop the clock at the same interface on both backends, before reference
    // sphere projection. Include generation, aiming, transfers and verification.
    private Trial TraceTrial(Optic optic, PupilGridSpecification grid, List<PupilSample> points, bool enabled)
    {
        var wave = optic.Wavelengths[0];
        var aim = optic.RayAimingEnabled;
        var data = new double[points.Count * 12];
        int index = 0;
        void Append(Vector3D origin, Vector3D position, Vector3D direction, double path, double intensity, double launch)
        {
            data[index++] = origin.X;
            data[index++] = origin.Y;
            data[index++] = origin.Z;
            data[index++] = position.X;
            data[index++] = position.Y;
            data[index++] = position.Z;
            data[index++] = direction.X;
            data[index++] = direction.Y;
            data[index++] = direction.Z;
            data[index++] = path;
            data[index++] = intensity;
            data[index++] = launch;
        }

        using var session = new AnalysisGpuSession(enabled);
        if (!enabled)
        {
            var start = Stopwatch.GetTimestamp();
            var bundle = optic.SequentialRayTracer.RayGenerator.GenerateNormalizedPupilSamples(
                0, 0, wave.Micrometers, points, aim);
            var result = optic.SequentialRayTracer.TraceFinalSamples(bundle);
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            for (int i = 0; i < points.Count; ++i)
            {
                var hit = result[i];
                if (hit is null) { index += 12; continue; }
                Append(bundle.Rays[i].Origin, hit.Position, hit.Direction,
                    hit.PhaseInclusiveOpticalPathLength ?? hit.CumulativeOpticalPathLength,
                    hit.Intensity, bundle.Rays[i].Intensity);
            }
            return new Trial(ms, data);
        }

        int rays = 0, probes = 0, retries = 0, replay = 0;
        MetalAnalysisDevice.PupilWorkObserver.Value = (r, p, f) => (replay, probes, retries) = (r, p, f);
        AnalysisGpuSession.PupilTraceObserver.Value = (n, _) => rays = n;
        try
        {
            var start = Stopwatch.GetTimestamp();
            var result = MetalAnalysisDevice.TryTracePupil(optic, (0, 0), wave, grid, points, aim);
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.NotNull(result);
            AssertDevice(true, session.UsedDevice);
            Assert.InRange(rays, points.Count / 4, points.Count);
            Assert.Equal(aim, probes > 0);
            Assert.Equal(points.Count, result.Length);
            log.WriteLine($"Trace replay {replay}, probes {probes}, CPU aims {retries}");
            foreach (ref readonly var hit in result.AsSpan())
                Append(hit.Origin, hit.Position, hit.Direction, hit.Path, hit.Intensity, hit.Launch);
            return new Trial(ms, data, rays, ms);
        }
        finally
        {
            AnalysisGpuSession.PupilTraceObserver.Value = null;
            MetalAnalysisDevice.PupilWorkObserver.Value = null;
        }
    }

    [MetalFact]
    public void PsfRasterMatchesBilinearAndFullPeak()
    {
        const int n = 32;
        const double spacing = .127;
        var bands = new[] { (Wavelength: new Wavelength { Weight = .35 }, Result: Source(spacing)),
            (Wavelength: new Wavelength { Weight = .75 }, Result: Source(.1297)) };
        double total = bands.Sum(b => b.Wavelength.Weight);
        const double ideal = .97;
        PsfResult Source(double pitch)
        {
            var image = new double[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    image[i, j] = (i * 13 + j * 19) % 97 / 2.0;
            image[0, 0] = 100;
            return new(image, n / 2, n, 4, pitch);
        }
        foreach (int width in new[] { n, 15 })
        foreach (bool normalize in new[] { false, true })
        foreach (bool logScale in new[] { false, true })
        {
            const int center = (n - 1) / 2;
            var data = new double[n, n];
            double fullPeak = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double sum = 0;
                    foreach (var (wave, source) in bands)
                        sum += wave.Weight * PsfAnalysis.BilinearSample(source, (j - center) * spacing,
                            (i - center) * spacing) / 100;
                    data[i, j] = sum / total / ideal;
                    fullPeak = Math.Max(fullPeak, data[i, j]);
                }

            var raster = PsfIntensityRaster.Compose(bands, n, width, spacing, true, total, ideal, normalize, logScale,
                out double centerValue, out double peak, out double windowPeak);
            int offset = (n - width) / 2;
            double divisor = normalize ? fullPeak : 1;
            Assert.Equal(data[center, center] / divisor, centerValue);
            Assert.Equal(fullPeak / divisor, peak);
            var series = new AnalysisSeries("X", "Y", raster);
            var dto = WorkbenchMapper.ToSeriesDto(series);
            Assert.IsType<AnalysisPointDto[]>(dto.Points);
            Assert.Equal(width * width, dto.Points.Count);
            double localPeak = 0;
            int index = 0;
            foreach (var p in raster)
            {
                int i = offset + index / width, j = offset + index % width;
                var linear = data[i, j] / divisor;
                localPeak = Math.Max(localPeak, linear);
                var value = logScale ? 10 * Math.Log10(Math.Max(1e-12, linear)) : linear;
                double x = (j - center) * spacing, y = (i - center) * spacing;
                Assert.Equal(new AnalysisPoint(x, y, Value: value), p);
                Assert.Equal(new AnalysisPointDto(x, y, Value: value), dto.Points[index++]);
            }
            Assert.Equal(width * width, index);
            Assert.Equal(localPeak, windowPeak);
            if (width < n) Assert.True(windowPeak < peak);
        }
    }

    [MetalFact]
    public async Task PsfSmallAndCroppedPreserveReference()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        foreach (var (lens, aim, n, width, band, normalized) in new[]
        {
            ("Cooke", true, 64, 128, 1, false),
            ("Relay lens", true, 128, 128, 1, false),
            ("Cooke", true, 128, 256, 1, true),
            ("Even Asphere", false, 256, 128, 1, true),
            ("Cooke", false, 256, 256, 0, false),
            ("Conic interconnect", false, 512, 512, 1, false)
        })
        {
            var master = await Lens(lens, aim);
            AnalysisData Run(bool enabled)
            {
                using var session = new AnalysisGpuSession(enabled);
                var data = new PsfAnalysis(master.Clone(), n, 2 * n, band, fieldNumber: 1,
                    normalize: normalized, zemaxCompatible: true, displaySize: width).GenerateData();
                AssertDevice(enabled, session.UsedDevice);
                Assert.Equal(OpticalSystemDesign.Core.Analysis.AnalysisOutcome.Success, data.Outcome);
                return data;
            }
            var cpu = Run(false);
            var metal = Run(true);
            Assert.IsType<PsfIntensityRaster>(metal.Series!.Points);
            Assert.Equal(cpu.PlotOptions, metal.PlotOptions);
            Assert.Equal(cpu.Series, metal.Series with { Points = cpu.Series!.Points });
            foreach (var key in new[] { "StrehlRatio", "PeakStrehlRatio", "DisplayedWindowPeakRatio" })
                Assert.InRange(Math.Abs((double)cpu.Values[key] - (double)metal.Values[key]), 0, 1e-10);
            foreach (var key in new[] { "WorkingFNumber", "UnaberratedPeakRatio", "ImageDeltaMicrometers",
                "GridSize", "DisplaySize", "PupilSampling", "StopAimingFallbackUsed", "Normalized" })
                Assert.Equal(cpu.Values[key], metal.Values[key]);
            Assert.Equal((bool[])cpu.Values["UseRayAiming"], (bool[])metal.Values["UseRayAiming"]);
            Assert.Equal(width * width, metal.Series.Points.Count);
            double max = 0;
            for (int i = 0; i < width * width; i++)
            {
                var a = cpu.Series.Points[i];
                var b = metal.Series.Points[i];
                if (a.X != b.X || a.Y != b.Y) Assert.Fail($"Axis difference at {i}.");
                max = Math.Max(max, Math.Abs(a.Value!.Value - b.Value!.Value));
            }
            Assert.InRange(max, 0, 1e-10);
            log.WriteLine($"PSF reference {lens} {n} display {width} max {max:G9}");
        }
    }

    private sealed record PsfTrial(double Ms, double MiB, int Rays, int Probes, double TraceMs,
        double PupilMs, double FourierMs, double ReadMs, double ImageMs, double PointsMs, double ResultMs, int PowerPasses)
    {
        public string Csv() => FormattableString.Invariant($"{Ms:F4},{MiB:F3},{Rays},{Probes},{TraceMs:F4},{PupilMs:F4},{FourierMs:F4},{ReadMs:F4},{ImageMs:F4},{PointsMs:F4},{ResultMs:F4},{PowerPasses}");
    }

    [MetalFact]
    public Task Phase4CompletePsf() => MeasurePsfGrid([64, 128, 256, 512]);

    [MetalFact]
    public Task Phase4MaximumGridPsf() => MeasurePsfGrid([1024]);

    private async Task MeasurePsfGrid(int[] sizes)
    {
        log.WriteLine($"Device: {AnalysisGpuSession.AvailableDevice}");
        foreach (var (name, aim) in new[] { ("Conic interconnect", false), ("Even Asphere", false),
            ("Relay lens", false), ("Relay lens", true), ("Cooke", true) })
        {
            var master = await Lens(name, aim);
            foreach (int n in sizes)
                await MeasurePsf(master, name, n);
        }
    }

    private async Task MeasurePsf(Optic master, string name, int sampling)
    {
        int display = Math.Min(512, sampling * 2);
        var count = display * display;
        // Consume every point after RunAsync. Only the reusable numerical
        // buffer survives between requests, never either object graph.
        var reference = new (double X, double Y, double Value)[count];
        double worst = 0;
        var cpu = new List<double>();
        var gpu = new List<double>();
        var rows = new List<string>();
        string? unavailable = null;

        async Task<PsfTrial?> Run(bool enabled, bool first)
        {
            using var workspace = new WorkspaceCoordinator(new OpticContext(master.Clone()));
            var service = new AnalysisService(workspace, new WorkbenchModeService(workspace));
            var parameters = service.GetParameters("PSF");
            var settings = service.MergeSettings("PSF", new Dictionary<string, string>
            {
                ["Sampling"] = $"{sampling} x {sampling}", ["Display"] = $"{display} x {display}",
                ["WavelengthNumber"] = parameters.Single(p => p.Key == "WavelengthNumber").Choices![1],
                ["FieldNumber"] = parameters.Single(p => p.Key == "FieldNumber").Choices![0]
            });
            var request = new AnalysisRequestDto(Guid.NewGuid(), 1, "PSF", settings) { UseGpuAcceleration = enabled };
            int rays = 0, probes = 0, verified = 0;
            double traceMs = 0;
            var marks = new long[Enum.GetValues<PsfStep>().Length];
            MetalAnalysisDevice.PsfObserver.Value = stage =>
            {
                marks[(int)stage] = Stopwatch.GetTimestamp();
                if (stage == PsfStep.Verified) verified++;
            };
            AnalysisGpuSession.PupilTraceObserver.Value = (n, t) => { rays += n; traceMs += t.TotalMilliseconds; };
            MetalAnalysisDevice.PupilWorkObserver.Value = (_, p, _) => probes += p;
            try
            {
                long allocated = GC.GetTotalAllocatedBytes();
                long start = Stopwatch.GetTimestamp();
                var result = await service.RunAsync(request);
                long end = Stopwatch.GetTimestamp();
                var bytes = GC.GetTotalAllocatedBytes() - allocated;
                if (result.View.Outcome != OpticalSystemDesign.Application.Contracts.AnalysisOutcome.Success)
                {
                    Assert.True(name == "Even Asphere" && sampling == 64 && cpu.Count == 0, result.View.OutcomeReason);
                    Assert.Equal(OpticalSystemDesign.Application.Contracts.AnalysisOutcome.Unavailable, result.View.Outcome);
                    Assert.Contains("Fourier image sampling changed", result.View.OutcomeReason);
                    Assert.Empty(result.View.Series);
                    var reason = $"{result.View.Outcome}: {result.View.OutcomeReason}";
                    if (first) unavailable = reason;
                    else Assert.Equal(unavailable, reason);
                    return null;
                }
                Assert.False(name == "Even Asphere" && sampling == 64, "The original sampling gate must reject this configuration.");
                AssertDevice(enabled, result.Provenance.GpuDeviceUsed);
                Assert.Equal(enabled ? 1 : 0, verified);
                Assert.Equal(enabled && sampling >= 128, rays > 0);
                Assert.Equal(enabled && sampling >= 256 && master.RayAimingEnabled, probes > 0);
                var points = Assert.Single(result.View.Series).Points;
                Assert.IsType<AnalysisPointDto[]>(points);
                Assert.Equal(count, points.Count);
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i];
                    if (p.Value is not double v || !double.IsFinite(v)) Assert.Fail($"Invalid PSF pixel {i}.");
                    if (first) reference[i] = (p.X, p.Y, p.Value!.Value);
                    else
                    {
                        var expected = reference[i];
                        if (p.X != expected.X || p.Y != expected.Y) Assert.Fail($"PSF axis difference at {i}.");
                        worst = Math.Max(worst, Math.Abs(p.Value!.Value - expected.Value));
                    }
                }
                Assert.InRange(worst, 0, 1e-10);
                double Interval(PsfStep from, PsfStep to) =>
                    Stopwatch.GetElapsedTime(marks[(int)from], marks[(int)to]).TotalMilliseconds;
                return new(Stopwatch.GetElapsedTime(start, end).TotalMilliseconds, bytes / 1048576d, rays, probes, traceMs,
                    Interval(PsfStep.Pupil, PsfStep.Fourier),
                    Interval(PsfStep.Fourier, enabled ? PsfStep.Readback : PsfStep.Image),
                    enabled ? Interval(PsfStep.Readback, PsfStep.Verified) : 0,
                    Interval(PsfStep.Image, PsfStep.Points), Interval(PsfStep.Points, PsfStep.Ready),
                    Stopwatch.GetElapsedTime(marks[(int)PsfStep.Ready], end).TotalMilliseconds, verified);
            }
            finally
            {
                AnalysisGpuSession.PupilTraceObserver.Value = null;
                MetalAnalysisDevice.PupilWorkObserver.Value = null;
                MetalAnalysisDevice.PsfObserver.Value = null;
            }
        }

        for (int pair = 0; pair < 9; ++pair)
        {
            bool metalFirst = pair % 2 != 0;
            var first = await Run(metalFirst, true);
            var second = await Run(!metalFirst, false);
            if (first is null || second is null)
            {
                Assert.Equal(0, pair);
                Assert.Null(first);
                Assert.Null(second);
                log.WriteLine($"Phase4 rejected {name} aim={master.RayAimingEnabled} N={sampling} {unavailable}");
                return;
            }
            if (pair < 2) continue;
            var (a, b) = metalFirst ? (second, first) : (first, second);
            cpu.Add(a.Ms);
            gpu.Add(b.Ms);
            rows.Add($"{pair - 1},{(metalFirst ? "Metal" : "CPU")},{a.Csv()},{b.Csv()}");
        }
        double c = cpu.Order().ElementAt(3), g = gpu.Order().ElementAt(3);
        log.WriteLine($"Phase4 {name} aim={master.RayAimingEnabled} N={sampling} CPU {c:F3} Metal {g:F3} ratio {c / g:F2} max {worst:G9}");
        foreach (var row in rows) log.WriteLine(FormattableString.Invariant(
            $"PAIR,{name},{master.RayAimingEnabled},{sampling},{display},{row},{worst:G12}"));
    }
}

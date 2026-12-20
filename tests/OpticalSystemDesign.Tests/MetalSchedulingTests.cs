using System.Diagnostics;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using Outcome = OpticalSystemDesign.Application.Contracts.AnalysisOutcome;
using Step = OpticalSystemDesign.Core.Analysis.MetalAnalysisDevice.PsfStep;

namespace OpticalSystemDesign.Tests;

public sealed partial class MetalAnalysisTests
{
    [MetalFact]
    public Task Phase5Small() => RunSchedule([32, 64, 128]);

    [MetalFact]
    public Task Phase5Large() => RunSchedule([256, 512]);

    [MetalFact]
    public async Task Phase5ColdStart()
    {
        // Run in a fresh test host to exercise the lazy-device branch.
        // Never reset the process-wide accelerator if another test used it.
        bool cold = !AnalysisGpuSession.DeviceInitialized;
        log.WriteLine($"Cold device: {cold}");
        var master = await Lens("Cooke", true);
        foreach (int n in new[] { 32, 64 })
        {
            if (cold || n == 32) await MeasureSchedule(master, "Cooke", n, "PSF", hostOnly: true);
            await MeasureSchedule(master, "Cooke", n, "MTF", hostOnly: true);
        }
        Assert.Equal(cold, !AnalysisGpuSession.DeviceInitialized);
    }

    [MetalFact]
    public async Task Phase5BusyQueue()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var master = await Lens("Relay lens", true);
        using var release = new ManualResetEventSlim(false);
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = Task.Run(() =>
        {
            using var session = new AnalysisGpuSession(true);
            Assert.True(session.TryExecute(0, _ =>
            {
                locked.SetResult();
                Assert.True(release.Wait(TimeSpan.FromSeconds(20)), "A small request waited for Metal.");
            }));
        });
        try
        {
            await locked.Task.WaitAsync(TimeSpan.FromSeconds(10));
            foreach (int n in new[] { 64, 128 })
                foreach (var key in new[] { "PSF", "MTF" })
                    await MeasureSchedule(master, "Relay lens", n, key, hostOnly: true);
        }
        finally
        {
            release.Set();
            await holder;
        }
        // A busy device is still usable by a subsequent request.
        await MeasureSchedule(master, "Relay lens", 64, "PSF");
    }

    [MetalFact]
    public async Task Phase5ExactSmallWavefronts()
    {
        foreach (var (name, aim) in new[] { ("Cooke", true), ("Relay lens", true),
            ("Relay lens", false), ("Even Asphere", false), ("Conic interconnect", false) })
        {
            var master = await Lens(name, aim);
            foreach (int n in new[] { 32, 64 })
            foreach (var y in new[] { 0d, .65 })
            {
                var grid = new PupilGridSpecification(n, true, true, 1);
                WavefrontResult Run(bool auto)
                {
                    using var session = new AnalysisGpuSession(auto);
                    var optic = master.Clone();
                    var wavefront = WavefrontEngine.GenerateChiefRayGrid(optic, (0, y), optic.Wavelengths[0],
                        grid, aim, null, null, allowGeometricReference: true, useSystemFocalReference: false);
                    Assert.Null(session.UsedDevice);
                    return wavefront;
                }
                var cpu = Run(false);
                int small = 0, solved = 0;
                MetalAnalysisDevice.PsfObserver.Value = step =>
                {
                    if (step == Step.SmallPupil) small++;
                    if (step == Step.SmallAim) solved++;
                };
                WavefrontResult automatic;
                try { automatic = Run(true); }
                finally { MetalAnalysisDevice.PsfObserver.Value = null; }
                log.WriteLine($"Grid {name} N{n} Y{y} compact {small} solved {solved} count {cpu.Samples.Count}");
                Assert.Equal(1, small);
                Assert.Equal(aim ? 1 : 0, solved);
                Assert.Equal(cpu.ReferenceOpticalPath, automatic.ReferenceOpticalPath);
                Assert.Equal(cpu.VignettedRayCount, automatic.VignettedRayCount);
                Assert.Equal(cpu.Samples.Count, automatic.Samples.Count);
                for (int i = 0; i < cpu.Samples.Count; i++) Assert.Equal(cpu.Samples[i], automatic.Samples[i]);
            }
        }
    }

    private async Task RunSchedule(int[] sizes)
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        log.WriteLine($"Device: {AnalysisGpuSession.AvailableDevice}");
        foreach (var (name, aim) in new[] { ("Conic interconnect", false), ("Even Asphere", false),
            ("Relay lens", false), ("Relay lens", true), ("Cooke", true) })
        {
            var master = await Lens(name, aim);
            foreach (int n in sizes)
                foreach (var key in new[] { "PSF", "MTF" })
                    await MeasureSchedule(master, name, n, key);
        }
    }

    private sealed record ScheduledTrial(double Ms, int Rays, int Probes, int Passes, double TraceMs,
        double FourierMs, double Allocated, string? Rejection = null);

    private async Task MeasureSchedule(Optic master, string name, int n, string key, bool hostOnly = false)
    {
        bool psf = key == "PSF";
        int display = Math.Min(512, n * 2);
        string label = $"{name},{master.RayAimingEnabled},{key},{n}";
        double worst = 0;
        var reference = new List<(double X, double Y, double? Value)>();
        var lengths = new List<int>();
        async Task<ScheduledTrial> Run(bool automatic, bool first)
        {
            using var workspace = new WorkspaceCoordinator(new OpticContext(master.Clone()));
            var service = new AnalysisService(workspace, new WorkbenchModeService(workspace));
            var options = new Dictionary<string, string>
            {
                ["Sampling"] = psf ? $"{n} x {n}" : n.ToString(),
                ["WavelengthNumber"] = "1", ["FieldNumber"] = "1"
            };
            if (psf)
            {
                var parameters = service.GetParameters(key);
                options["Display"] = $"{display} x {display}";
                options["WavelengthNumber"] = parameters.Single(p => p.Key == "WavelengthNumber").Choices![1];
                options["FieldNumber"] = parameters.Single(p => p.Key == "FieldNumber").Choices![0];
            }
            var settings = service.MergeSettings(key, options);
            var request = new AnalysisRequestDto(Guid.NewGuid(), 1, key, settings) { UseGpuAcceleration = automatic };
            int rays = 0, probes = 0, passes = 0;
            int compact = 0, aimed = 0;
            double traceMs = 0, fourierMs = 0;
            long transform = 0;
            AnalysisGpuSession.PupilTraceObserver.Value = (count, time) => { rays += count; traceMs += time.TotalMilliseconds; };
            MetalAnalysisDevice.PupilWorkObserver.Value = (_, count, _) => probes += count;
            MetalAnalysisDevice.PsfObserver.Value = step =>
            {
                if (step == Step.Fourier) transform = Stopwatch.GetTimestamp();
                if (step == Step.SmallPupil) compact++;
                if (step == Step.SmallAim) aimed++;
                if (step == (psf ? Step.Verified : Step.AxesVerified))
                {
                    passes++;
                    fourierMs += Stopwatch.GetElapsedTime(transform).TotalMilliseconds;
                }
            };
            try
            {
                long bytes = GC.GetTotalAllocatedBytes();
                long start = Stopwatch.GetTimestamp();
                var result = await service.RunAsync(request);
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var allocated = (GC.GetTotalAllocatedBytes() - bytes) / 1048576d;
                if (result.View.Outcome != Outcome.Success)
                {
                    Assert.True(name == "Even Asphere" && (n == 32 || psf && n == 64), result.View.OutcomeReason);
                    Assert.Equal(Outcome.Unavailable, result.View.Outcome);
                    Assert.Empty(result.View.Series);
                    Assert.Contains(psf ? "Fourier image sampling changed" : "0.9698", result.View.OutcomeReason);
                    return new(ms, rays, probes, passes, traceMs, fourierMs, allocated, result.View.OutcomeReason);
                }
                Assert.False(name == "Even Asphere" && (n == 32 || psf && n == 64));
                AssertDevice(rays > 0 || passes > 0, result.Provenance.GpuDeviceUsed);
                bool available = automatic && !hostOnly;
                Assert.Equal(automatic && (hostOnly || n <= 64) ? 1 : 0, compact);
                Assert.Equal(automatic && master.RayAimingEnabled && (hostOnly || n <= 64 || psf && n == 128) ? 1 : 0, aimed);
                Assert.Equal(available && n >= 128, rays > 0);
                Assert.Equal(available && (n >= 128 || psf && n == 64) ? 1 : 0, passes);
                Assert.Equal(available && master.RayAimingEnabled && n >= 128 && (!psf || n >= 256), probes > 0);
                Assert.NotEmpty(result.View.Series);
                if (psf) Assert.Equal(display * display, Assert.Single(result.View.Series).Points.Count);
                if (first)
                {
                    reference.Clear();
                    lengths.Clear();
                }
                int i = 0, line = 0;
                foreach (var series in result.View.Series)
                {
                    Assert.NotEmpty(series.Points);
                    if (first) lengths.Add(series.Points.Count);
                    else Assert.Equal(lengths[line], series.Points.Count);
                    line++;
                    foreach (var point in series.Points)
                    {
                        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || point.Value is double v && !double.IsFinite(v))
                            Assert.Fail($"Non-finite point {label} {i}");
                        if (first) reference.Add((point.X, point.Y, point.Value));
                        else
                        {
                            var expected = reference[i];
                            if (expected.X != point.X || psf && (expected.Y != point.Y || !point.Value.HasValue)
                                || expected.Value.HasValue != point.Value.HasValue) Assert.Fail($"Axis or channel difference {label} {i}");
                            worst = Math.Max(worst, Math.Abs(expected.Y - point.Y));
                            if (point.Value is double value) worst = Math.Max(worst, Math.Abs(expected.Value!.Value - value));
                        }
                        i++;
                    }
                }
                Assert.Equal(lengths.Count, line);
                Assert.Equal(reference.Count, i);
                Assert.InRange(worst, 0, psf ? 1e-10 : 3e-12);
                return new(ms, rays, probes, passes, traceMs, fourierMs, allocated);
            }
            finally
            {
                AnalysisGpuSession.PupilTraceObserver.Value = null;
                MetalAnalysisDevice.PupilWorkObserver.Value = null;
                MetalAnalysisDevice.PsfObserver.Value = null;
            }
        }

        var pairs = new List<string>();
        for (int pair = 0; pair < (hostOnly ? 1 : 9); pair++)
        {
            bool autoFirst = (pair & 1) != 0;
            var a = await Run(autoFirst, true);
            var b = await Run(!autoFirst, false);
            Assert.Equal(a.Rejection, b.Rejection);
            if (a.Rejection != null)
            {
                Assert.Equal(0, pair);
                log.WriteLine($"Phase5 rejected {label} {a.Rejection}");
                return;
            }
            if (hostOnly)
            {
                Assert.Equal(0, worst);
                log.WriteLine($"Host {label} CPU {a.Ms:F4} auto {b.Ms:F4} max {worst:G12}");
                return;
            }
            if (pair < 2) continue;
            var (cpu, auto) = autoFirst ? (b, a) : (a, b);
            pairs.Add(FormattableString.Invariant($"{label},{pair - 1},{autoFirst},{cpu.Ms:F4},{auto.Ms:F4},{cpu.Allocated:F3},{auto.Allocated:F3},{auto.Rays},{auto.Probes},{auto.Passes},{auto.TraceMs:F4},{auto.FourierMs:F4},{reference.Count}"));
        }
        foreach (var pair in pairs) log.WriteLine(FormattableString.Invariant($"SCHED,{pair},{worst:G12}"));
    }
}

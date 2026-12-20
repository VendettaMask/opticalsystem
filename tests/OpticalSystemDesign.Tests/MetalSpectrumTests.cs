using System.Diagnostics;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using Outcome = OpticalSystemDesign.Application.Contracts.AnalysisOutcome;
using Step = OpticalSystemDesign.Core.Analysis.MetalAnalysisDevice.PsfStep;
using Wavelength = OpticalSystemDesign.Core.Domain.Wavelength;

namespace OpticalSystemDesign.Tests;

// These assertions require an idle accelerator by construction. Keep the
// rest of xUnit parallel and exercise contention explicitly inside tests.
[CollectionDefinition(nameof(MetalHardware), DisableParallelization = true)]
public sealed class MetalHardware { }

[Collection(nameof(MetalHardware))]
public sealed partial class AnalysisGpuTests { }

[Collection(nameof(MetalHardware))]
public sealed partial class MetalAnalysisTests
{
    [MetalFact]
    public Task Phase8Small() => StabilityMatrix([64, 128]);

    [MetalFact]
    public Task Phase8Medium() => StabilityMatrix([256]);

    [MetalFact]
    public Task Phase8Large() => StabilityMatrix([512]);

    [MetalFact]
    public Task Phase8ImageMedium() => StabilityMatrix([256], imagesOnly: true);

    [MetalFact]
    public Task Phase8ImageLarge() => StabilityMatrix([512], imagesOnly: true);

    private async Task StabilityMatrix(int[] sizes, bool imagesOnly = false)
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        log.WriteLine($"Device: {AnalysisGpuSession.AvailableDevice}");
        foreach (var key in new[] { "PSF", "MTF" })
            await SpectrumCase("Cooke", Optic.CreateCookeTriplet(), key, 128, true, warmOnly: true, stability: true);
        var lenses = new[] { ("Cooke", Optic.CreateCookeTriplet()), ("Tessar", Optic.CreateTessarLens()),
            ("Relay", await Lens("Relay lens", false)) };
        foreach (int n in sizes)
            foreach (var (name, master) in lenses)
                foreach (string key in imagesOnly ? new[] { "PSF" } : new[] { "PSF", "MTF" })
                    await SpectrumCase(name, master, key, n, true, stability: true);
    }

    [MetalFact]
    public Task Phase6BenchSmall() => SpectrumGrid([64, 128]);

    [MetalFact]
    public Task Phase6BenchLarge() => SpectrumGrid([256]);

    [MetalFact]
    public Task Phase6Extended512() => SpectrumGrid([512]);

    [MetalFact]
    public Task Phase7Small() => SpectrumGrid([64, 128], compare: true);

    [MetalFact]
    public Task Phase7Large() => SpectrumGrid([256], compare: true);

    [MetalFact]
    public Task Phase7Extended() => SpectrumGrid([512], compare: true);

    [MetalFact]
    public async Task Phase7ImageRows()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        await SpectrumCase("Cooke", Optic.CreateCookeTriplet(), "PSF", 256, true, warmOnly: true);
        await SpectrumCase("Cooke", Optic.CreateCookeTriplet(), "PSF", 256, true);
        await SpectrumCase("Tessar", Optic.CreateTessarLens(), "PSF", 256, true);
        await SpectrumCase("Relay", await Lens("Relay lens", false), "PSF", 256, true);
    }

    [MetalFact]
    public async Task Phase7Relay()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var master = await Lens("Relay lens", false);
        Assert.Equal(2, master.Fields.Count);
        Assert.Equal(3, master.Wavelengths.Count);
        foreach (int n in new[] { 128, 256 })
            foreach (var key in new[] { "PSF", "MTF" })
                await SpectrumCase("Relay", master, key, n, compare: true);
    }

    private async Task SpectrumGrid(int[] sizes, bool compare = false)
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        log.WriteLine($"Device: {AnalysisGpuSession.AvailableDevice}");
        if (compare && sizes.Contains(64))
        {
            // Exercise the application mapping, CPU, and both schedules
            // before the smallest timed cases enter the tiered JIT.
            var warm = Optic.CreateCookeTriplet();
            foreach (var key in new[] { "PSF", "MTF" })
                await SpectrumCase("Cooke", warm, key, 128, true, warmOnly: true);
        }
        foreach (var (name, master) in new[] { ("Cooke", Optic.CreateCookeTriplet()), ("Tessar", Optic.CreateTessarLens()) })
        {
            Assert.Equal(3, master.Fields.Count);
            Assert.Equal(3, master.Wavelengths.Count);
            foreach (int n in sizes)
                foreach (string key in new[] { "PSF", "MTF" })
                    await SpectrumCase(name, master, key, n, compare);
        }
    }

    [MetalFact]
    public async Task Phase8CompletedRowsSurviveCompetingSubmission()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        foreach (int n in new[] { 128, 256 })
        {
            var lens = Optic.CreateCookeTriplet();
            AnalysisData Curves() => new MtfAnalysis(lens.Clone(), n, 2 * n, fieldNumber: 1,
                wavelengthNumber: 0, zemaxCompatible: true).GenerateData();
            AnalysisData cpu;
            using (var off = new AnalysisGpuSession(false)) cpu = Curves();
            using var session = new AnalysisGpuSession(true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var scope = OpticalSystemDesign.Core.Services.ComputationCancellation.Push(timeout.Token);
            using var acquire = new ManualResetEventSlim();
            using var busy = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            // The holder can enter only after the first submission releases
            // the gate. It stays there until the last row has been verified.
            var holder = Task.Factory.StartNew(() =>
            {
                acquire.Wait(timeout.Token);
                using var other = new AnalysisGpuSession(true);
                Assert.True(other.TryExecute(0, _ =>
                {
                    busy.Set();
                    release.Wait(timeout.Token);
                }));
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            int submitted = 0, consumed = 0, traced = 0, retraced = 0;
            MetalAnalysisDevice.PsfObserver.Value = step =>
            {
                if (step == Step.TraceCommand) submitted++;
                if (step == Step.CompletedBand) consumed++;
                if (step == Step.SmallPupil) retraced++;
            };
            AnalysisGpuSession.PupilTraceObserver.Value = (_, _) =>
            {
                if (++traced == 1)
                {
                    acquire.Set();
                    busy.Wait(timeout.Token);
                }
                if (traced == 3) release.Set();
            };
            AnalysisData auto;
            try { auto = Curves(); }
            finally
            {
                acquire.Set();
                release.Set();
                MetalAnalysisDevice.PsfObserver.Value = null;
                AnalysisGpuSession.PupilTraceObserver.Value = null;
                await holder;
            }
            AssertDevice(true, session.UsedDevice);
            Assert.Equal((1, 2, 3, 0), (submitted, consumed, traced, retraced));
            Assert.Equal(2, auto.SeriesList!.Count);
            Assert.Equal(cpu.SeriesList!.Count, auto.SeriesList.Count);
            double worst = 0;
            foreach (var (a, b) in cpu.SeriesList.Zip(auto.SeriesList))
            {
                Assert.Equal(a.Points.Count, b.Points.Count);
                Assert.NotEmpty(a.Points);
                foreach (var (p, q) in a.Points.Zip(b.Points))
                {
                    Assert.Equal(p.X, q.X);
                    worst = Math.Max(worst, Math.Abs(p.Y - q.Y));
                }
            }
            Assert.InRange(worst, 0, 3e-12);
            log.WriteLine($"Contended {n} commands={submitted} completed={consumed} CPU retraces={retraced} max={worst:G12}");
        }
    }

    [MetalFact]
    public void Phase8ChangedBandInvalidatesPendingTrace()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var optic = Optic.CreateCookeTriplet();
        var waves = optic.Wavelengths.ToArray();
        using var metal = new AnalysisGpuSession(true);
        using var request = MetalAnalysisDevice.BeginMtfGrid(optic, 128, waves.Length);
        var grid = new PupilGridSpecification(128, true, true, 1);
        WavefrontResult Plane(int b) => WavefrontEngine.GenerateChiefRayGrid(optic, (0, .5), waves[b],
            grid, false, null, null, allowGeometricReference: true, useSystemFocalReference: false);
        int submissions = 0, completed = 0;
        MetalAnalysisDevice.PsfObserver.Value = step =>
        {
            if (step == Step.TraceCommand) submissions++;
            if (step == Step.CompletedBand) completed++;
        };
        try
        {
            MetalAnalysisDevice.SelectMtfBand(optic, waves, 0);
            _ = Plane(0);
            Assert.Equal(1, submissions);
            waves[1].Nanometers += 7;
            optic.InvalidateRayTraceCache();
            for (int b = 1; b < waves.Length; b++)
            {
                MetalAnalysisDevice.SelectMtfBand(optic, waves, b);
                var actual = Plane(b);
                using var cpu = new AnalysisGpuSession(false);
                var expected = Plane(b);
                Assert.Equal(expected.VignettedRayCount, actual.VignettedRayCount);
                Assert.Equal(expected.Samples.ToArray(), actual.Samples.ToArray());
            }
            Assert.Equal((2, 1), (submissions, completed));
        }
        finally { MetalAnalysisDevice.PsfObserver.Value = null; }
    }

    [MetalFact]
    public async Task Phase8SimultaneousPsfAndMtfKeepTheirOwnResults()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        AnalysisData Analyze(bool psf) => psf
            ? new PsfAnalysis(Optic.CreateTessarLens(), 128, 256, wavelengthNumber: 0, fieldNumber: 2,
                zemaxCompatible: true).GenerateData()
            : new MtfAnalysis(Optic.CreateCookeTriplet(), 128, 256, wavelengthNumber: 0, fieldNumber: 0,
                zemaxCompatible: true).GenerateData();
        AnalysisData image, curves;
        using (var host = new AnalysisGpuSession(false))
        {
            image = Analyze(true);
            curves = Analyze(false);
        }
        using var rendezvous = new Barrier(2);
        double Run(bool psf)
        {
            var expected = (psf ? image : curves).SeriesList!;
            double worst = 0;
            for (int i = 0; i < 6; i++)
            {
                using var session = new AnalysisGpuSession(true);
                int verified = 0;
                bool entered = false;
                AnalysisGpuSession.PupilTraceObserver.Value = (_, _) => verified++;
                MetalAnalysisDevice.PsfObserver.Value = step =>
                {
                    if (step is Step.Verified or Step.AxesVerified) verified++;
                    if (step != Step.Pupil || entered) return;
                    entered = true;
                    Assert.True(rendezvous.SignalAndWait(TimeSpan.FromSeconds(15)));
                };
                AnalysisData data;
                try { data = Analyze(psf); }
                finally
                {
                    MetalAnalysisDevice.PsfObserver.Value = null;
                    AnalysisGpuSession.PupilTraceObserver.Value = null;
                }
                Assert.True(entered);
                AssertDevice(verified > 0, session.UsedDevice);
                Assert.Equal(psf ? 1 : 6, data.SeriesList!.Count);
                Assert.Equal(expected.Count, data.SeriesList.Count);
                foreach (var (a, b) in expected.Zip(data.SeriesList))
                {
                    Assert.Equal(a.Points.Count, b.Points.Count);
                    Assert.NotEmpty(a.Points);
                    foreach (var (p, q) in a.Points.Zip(b.Points))
                    {
                        if (p.X != q.X || psf && (p.Y != q.Y || p.Value is null || q.Value is null))
                            Assert.Fail("Concurrent analysis changed an axis or dropped an intensity.");
                        worst = Math.Max(worst, psf ? Math.Abs(p.Value!.Value - q.Value!.Value) : Math.Abs(p.Y - q.Y));
                    }
                }
            }
            Assert.InRange(worst, 0, psf ? 1e-10 : 3e-12);
            return worst;
        }
        var errors = await Task.WhenAll(Task.Run(() => Run(true)), Task.Run(() => Run(false)));
        log.WriteLine($"Concurrent PSF max={errors[0]:G12}, MTF max={errors[1]:G12}");
    }

    [MetalFact]
    public void Phase8PhaseEdgesAndSpectralRows()
    {
        // Gaps, blocked nodes, zero amplitude, an exact half-wave boundary
        // and a nonfinite illuminated phase must all retain the old verdict.
        var grid = new PupilGridSpecification(8, true, true, 1);
        foreach (double delta in new[] { 0, .5, .500001, double.NaN })
        {
            var pupil = new System.Numerics.Complex[8, 8];
            var phases = new double[64];
            var samples = new List<WavefrontSample>();
            for (int j = 0; j < 64; j++)
            {
                if (j % 7 == 0) continue;
                double power = j % 5 == 0 ? 0 : 1;
                if (power != 0 && j % 11 != 0) pupil[j / 8, j % 8] = 1;
                phases[j] = j == 19 ? delta : 0;
                samples.Add(new(grid.Coordinate(j % 8), grid.YCoordinate(j / 8), 0, 0, 0, phases[j], power));
            }
            var expected = FftPupilSampling.Assess(new(samples, 1, 1, 0), grid, pupil, s => s.OpdWaves);
            Assert.Equal(expected, FftPupilSampling.AssessOrdered(pupil, phases));
        }
        const int size = 256;
        var bands = Enumerable.Range(0, 5).Select(k =>
        {
            var values = new double[size, size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    values[y, x] = (x * 13 + y * 23 + k * 7) % 97;
            return (new Wavelength { Weight = k * .125 }, new PsfResult(values, 128, size, 4, .12 + k * .003));
        }).ToArray();
        foreach (int count in new[] { 3, 4, 5 })
        {
            var chosen = bands[..count];
            (double[], double, double, double) Run(bool previous)
            {
                var old = MetalAnalysisDevice.PhaseSeven.Value;
                MetalAnalysisDevice.PhaseSeven.Value = previous;
                try
                {
                    var data = PsfIntensityRaster.Compose(chosen, size, 175, .127, true, chosen.Sum(b => b.Item1.Weight),
                        .97, true, true, out double center, out double peak, out double window);
                    return (data.Pixels.ToArray(), center, peak, window);
                }
                finally { MetalAnalysisDevice.PhaseSeven.Value = old; }
            }
            var a = Run(true);
            var b = Run(false);
            Assert.Equal((a.Item2, a.Item3, a.Item4), (b.Item2, b.Item3, b.Item4));
            Assert.Equal(a.Item1, b.Item1);
        }
    }

    [MetalFact]
    public void Phase6UnequalWeightsAndFieldOrder()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var master = Optic.CreateCookeTriplet();
        master.Wavelengths.Move(0, 2);
        master.Wavelengths[0].Weight = .2;
        master.Wavelengths[1].Weight = .5;
        master.Wavelengths[2].Weight = 1.25;
        master.Fields.Move(2, 0);
        CheckImage(master);
        CheckCurves(master, "实部", 1, 6);
        CheckCurves(master, "虚部", 1, 6);
        master.RayAimingEnabled = true;
        CheckCurves(master, "调制", 1, 0);
        master.RayAimingEnabled = false;
        master.Wavelengths.Add(new() { Nanometers = 515, Weight = 0, IsPrimary = false });
        master.Wavelengths.Add(new() { Nanometers = 558, Weight = .35, IsPrimary = false });
        // Fifteen planes must cross the twelve-plane command cap. The
        // boundary splits a field but may never split a wavelength sum.
        CheckCurves(master, "调制", 2, 12);
    }

    private void CheckImage(Optic lens, bool hostOnly = false)
    {
        PsfResult[] Run(bool enabled)
        {
            using var session = new AnalysisGpuSession(enabled);
            var optic = lens.Clone();
            var bands = DiffractionEngine.ComputeFftPsfSpectrum(optic, (0, .7), optic.Wavelengths.ToArray(),
                128, 256, cellCenteredPupil: true, zemaxFftSampling: true, ignoreScalarTransmission: true,
                interpolateScalarPupilAmplitude: true);
            AssertDevice(enabled && !hostOnly, session.UsedDevice);
            Assert.Equal(optic.Wavelengths.ToArray(), bands.Select(b => b.Wavelength).ToArray());
            return bands.Select(b => b.Result).ToArray();
        }
        var cpu = Run(false);
        var auto = Run(true);
        double worst = 0;
        for (int b = 0; b < cpu.Length; b++)
        {
            Assert.Equal(cpu[b], auto[b] with { Values = cpu[b].Values });
            for (int i = 0; i < 256; i++)
                for (int j = 0; j < 256; j++)
                    worst = Math.Max(worst, Math.Abs(cpu[b].Values[i, j] - auto[b].Values[i, j]));
        }
        log.WriteLine($"Reordered per-band PSF host={hostOnly} max {worst:G12}");
        Assert.InRange(worst, 0, hostOnly ? 0 : 1e-10);
    }

    private void CheckCurves(Optic lens, string type, int commands, int reuse)
    {
        AnalysisData Run(bool enabled)
        {
            int submitted = 0, shared = 0;
            using var session = new AnalysisGpuSession(enabled);
            MetalAnalysisDevice.PsfObserver.Value = step =>
            {
                if (step == Step.SpectrumCommand) submitted++;
                if (step == Step.ReusedLaunches) shared++;
            };
            try
            {
                var data = new MtfAnalysis(lens.Clone(), 128, 256, wavelengthNumber: 0, fieldNumber: 0,
                    type: type, showDiffractionLimit: true, zemaxCompatible: true).GenerateData();
                AssertDevice(enabled && commands > 0, session.UsedDevice);
                Assert.Equal(enabled ? commands : 0, submitted);
                Assert.Equal(enabled ? reuse : 0, shared);
                Assert.Equal(7, data.SeriesList!.Count);
                return data;
            }
            finally { MetalAnalysisDevice.PsfObserver.Value = null; }
        }

        var cpu = Run(false);
        var auto = Run(true);
        foreach (var key in new[] { "MaximumFrequency", "CutoffFrequency", "FrequencyUnit", "PupilSampling", "GridSize" })
            Assert.Equal(cpu.Values[key], auto.Values[key]);
        Assert.Equal((double[])cpu.Values["WavelengthsMicrometers"], (double[])auto.Values["WavelengthsMicrometers"]);
        double worst = 0;
        foreach (var (a, b) in cpu.SeriesList!.Zip(auto.SeriesList!))
        {
            Assert.Equal(a, b with { Points = a.Points });
            Assert.Equal(a.Points.Count, b.Points.Count);
            foreach (var (p, q) in a.Points.Zip(b.Points))
            {
                if (p.X != q.X) Assert.Fail("Frequency order changed.");
                worst = Math.Max(worst, Math.Abs(p.Y - q.Y));
            }
        }
        log.WriteLine($"MTF {type} bands={lens.Wavelengths.Count} aim={lens.RayAimingEnabled} commands={commands} reused={reuse} max {worst:G12}");
        Assert.InRange(worst, 0, commands == 0 ? 0 : 3e-12);
    }

    [MetalFact]
    public void Phase6BusyQueueAndCancellation()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var master = Optic.CreateCookeTriplet();
        using var holder = new AnalysisGpuSession(true);
        Assert.True(holder.TryExecute(0, _ =>
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var scope = OpticalSystemDesign.Core.Services.ComputationCancellation.Push(deadline.Token);
            CheckImage(master, hostOnly: true);
            CheckCurves(master, "调制", 0, 0);
        }));
        using (var canceled = OpticalSystemDesign.Core.Services.ComputationCancellation.Push(new CancellationToken(true)))
            Assert.ThrowsAny<OperationCanceledException>(() => new MtfAnalysis(master.Clone(), 128, 256,
                wavelengthNumber: 0, fieldNumber: 0, zemaxCompatible: true).GenerateData());
        CheckCurves(master, "调制", 1, 6);
    }

    [MetalFact]
    public void Phase6RejectedBatchDoesNotPublishHardware()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        using var session = new AnalysisGpuSession(true);
        var first = new MetalAnalysisDevice.SpectrumPlane(new System.Numerics.Complex[64, 64], 1, 128);
        var last = new MetalAnalysisDevice.SpectrumPlane(new System.Numerics.Complex[64, 64], 1, 128);
        first.Pupil[0, 0] = 1;
        last.Pupil[2, 3] = 1e-26;
        Assert.False(MetalAnalysisDevice.TrySpectrum([first, last], 128, axes: false));
        Assert.Null(session.UsedDevice);
        Assert.Equal(0, first.Image[0, 0]);
        last.Pupil[2, 3] = 1;
        Assert.True(MetalAnalysisDevice.TrySpectrum([first, last], 128, axes: false));
        AssertDevice(true, session.UsedDevice);
        Assert.Equal(100, first.Image[0, 0]);
        Assert.Equal(100, last.Image[0, 0]);
    }

    [MetalFact]
    public void Phase7GroupsAndLongSpectra()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        for (int fields = 1; fields <= 64; fields++)
            for (int bands = 1; fields * bands <= 64; bands++)
                for (int cap = 1; cap <= 12; cap++)
                {
                    int remaining = fields * bands, groups = 0;
                    while (remaining > 0)
                    {
                        int count = MetalAnalysisDevice.SpectrumGroupSize(remaining, cap, bands);
                        Assert.InRange(count, 1, Math.Min(remaining, cap));
                        remaining -= count;
                        groups++;
                    }
                    Assert.Equal((fields * bands + cap - 1) / cap, groups);
                }
        Assert.Equal(7, MetalAnalysisDevice.SpectrumGroupSize(13, 12, 1));
        Assert.Equal(10, MetalAnalysisDevice.SpectrumGroupSize(15, 12, 5));
        var master = Optic.CreateCookeTriplet();
        for (int i = 0; i < 10; i++)
            master.Wavelengths.Add(new() { Nanometers = 493 + i * 11, Weight = i / 10d, IsPrimary = false });
        master.Wavelengths.Move(0, 12);
        int transforms = 0, claims = 0;
        MetalAnalysisDevice.PsfObserver.Value = step =>
        {
            if (step == Step.Verified) claims++;
            if (step == Step.SpectrumCommand) transforms++;
        };
        try { CheckImage(master); }
        finally { MetalAnalysisDevice.PsfObserver.Value = null; }
        Assert.Equal(13, claims);
        Assert.Equal(2, transforms);
        CheckCurves(master, "调制", 4, 36);
    }

    [MetalFact]
    public void Phase7InterruptedAndChangedSpectrum()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var lens = Optic.CreateTessarLens();
        using var session = new AnalysisGpuSession(true);
        using var cancel = new CancellationTokenSource();
        int commands = 0;
        MetalAnalysisDevice.PsfObserver.Value = step =>
        {
            if (step == Step.TraceCommand && ++commands == 1) cancel.Cancel();
        };
        try
        {
            using var stop = OpticalSystemDesign.Core.Services.ComputationCancellation.Push(cancel.Token);
            Assert.ThrowsAny<OperationCanceledException>(() => new MtfAnalysis(lens, 128, 256,
                wavelengthNumber: 0, fieldNumber: 0, zemaxCompatible: true).GenerateData());
        }
        finally { MetalAnalysisDevice.PsfObserver.Value = null; }
        Assert.Equal(1, commands);
        Assert.Null(session.UsedDevice);
        CheckCurves(lens, "调制", 1, 6);
        lens.Wavelengths[2].Nanometers = 621;
        lens.Fields[1].YAngleDegrees = 7;
        lens.SurfaceGroup.Items[1].Radius *= 1.001;
        lens.InvalidateRayTraceCache();
        CheckCurves(lens, "调制", 1, 6);
        CheckImage(lens);
    }

    [MetalFact]
    public void Phase7ParallelRejection()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var planes = Enumerable.Range(0, 3).Select(_ => new MetalAnalysisDevice.SpectrumPlane(
            new System.Numerics.Complex[256, 256], 1, 0)).ToArray();
        foreach (var p in planes) p.Pupil[1, 1] = 1;
        planes[^1].Pupil[3, 3] = 1e-26;
        using var session = new AnalysisGpuSession(true);
        Assert.False(MetalAnalysisDevice.TrySpectrum(planes, 512, axes: true));
        Assert.Null(session.UsedDevice);
        planes[^1].Pupil[3, 3] = 0;
        Assert.True(MetalAnalysisDevice.TrySpectrum(planes, 512, axes: true));
        AssertDevice(true, session.UsedDevice);
    }

    private sealed record SpectralTrial(double Ms, double MiB, int Traces, int Rays, int Powers,
        double TraceMs, int Commands, int Reused, int Points, int TraceCommands);

    private async Task SpectrumCase(string name, Optic master, string key, int n, bool compare, bool warmOnly = false,
        bool stability = false)
    {
        // PSF has a one-field selector. Include a complete request per field.
        // MTF returns all curves in a single workbench request.
        bool psf = key == "PSF";
        string label = $"{name},{key},{n}";
        int display = Math.Min(512, 2 * n);
        int fields = master.Fields.Count, planes = fields * master.Wavelengths.Count;
        var reference = new (double X, double Y, double? Value)[psf ? fields * display * display : 2 * fields * 300];
        double maximum = 0, priorError = 0, autoError = 0;
        async Task<SpectralTrial> Run(bool automatic, bool first, bool previous = false)
        {
            int submitted = 0, chunks = 0, completed = 0, projected = 0;
            double error = 0;
            var oldSchedule = MetalAnalysisDevice.PreviousSchedule.Value;
            var oldSeven = MetalAnalysisDevice.PhaseSeven.Value;
            MetalAnalysisDevice.PreviousSchedule.Value = previous && !stability;
            MetalAnalysisDevice.PhaseSeven.Value = previous && stability;
            int points = 0, rays = 0, traces = 0, powers = 0, commands = 0, reused = 0;
            double traceMs = 0, duration = 0;
            long bytes = 0;
            AnalysisGpuSession.PupilTraceObserver.Value = (count, elapsed) =>
            {
                rays += count;
                chunks += (count + 65535) / 65536;
                traces++;
                traceMs += elapsed.TotalMilliseconds;
            };
            MetalAnalysisDevice.PsfObserver.Value = step =>
            {
                if (step == (psf ? Step.Verified : Step.AxesVerified)) powers++;
                if (step == Step.SpectrumCommand) commands++;
                if (step == Step.TraceCommand) submitted++;
                if (step == Step.ReusedLaunches) reused++;
                if (step == Step.CompletedBand) completed++;
                if (step == Step.ProjectedPupil) projected++;
            };
            try
            {
                for (int field = 0; field < (psf ? fields : 1); field++)
                {
                    using var workspace = new WorkspaceCoordinator(new OpticContext(master.Clone()));
                    var service = new AnalysisService(workspace, new WorkbenchModeService(workspace));
                    var options = new Dictionary<string, string>
                    {
                        ["Sampling"] = psf ? $"{n} x {n}" : n.ToString(),
                        ["WavelengthNumber"] = "0", ["FieldNumber"] = "0"
                    };
                    if (psf)
                    {
                        var parameters = service.GetParameters(key);
                        options["WavelengthNumber"] = parameters.Single(p => p.Key == "WavelengthNumber").Choices![0];
                        options["FieldNumber"] = parameters.Single(p => p.Key == "FieldNumber").Choices![field];
                        options["Display"] = $"{display} x {display}";
                    }
                    var settings = service.MergeSettings(key, options);
                    var request = new AnalysisRequestDto(Guid.NewGuid(), 1, key, settings) { UseGpuAcceleration = automatic };
                    long allocated = GC.GetTotalAllocatedBytes();
                    var start = Stopwatch.GetTimestamp();
                    var result = await service.RunAsync(request);
                    duration += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    bytes += GC.GetTotalAllocatedBytes() - allocated;
                    Assert.True(result.View.Outcome == Outcome.Success, $"{label} field {field + 1} {result.View.OutcomeReason}");
                    AssertDevice(automatic && (psf || n >= 128), result.Provenance.GpuDeviceUsed);
                    Assert.Equal(psf ? 1 : 2 * fields, result.View.Series.Count);
                    foreach (var series in result.View.Series)
                    {
                        Assert.Equal(psf ? display * display : 300, series.Points.Count);
                        foreach (var p in series.Points)
                        {
                            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || psf && !p.Value.HasValue
                                || p.Value is double v && !double.IsFinite(v)) Assert.Fail($"Invalid {label} point {points}");
                            if (first) reference[points] = (p.X, p.Y, p.Value);
                            else
                            {
                                var a = reference[points];
                                if (p.X != a.X || psf && p.Y != a.Y || p.Value.HasValue != a.Value.HasValue)
                                    Assert.Fail($"Different {label} axis at {points}");
                                error = Math.Max(error, Math.Abs(p.Y - a.Y));
                                if (p.Value is double z) error = Math.Max(error, Math.Abs(z - a.Value!.Value));
                            }
                            points++;
                        }
                    }
                }
                Assert.Equal(reference.Length, points);
                maximum = Math.Max(maximum, error);
                if (previous) priorError = Math.Max(priorError, error);
                else if (automatic) autoError = Math.Max(autoError, error);
                Assert.InRange(maximum, 0, psf ? 1e-10 : 3e-12);
                Assert.Equal(automatic && (psf || n >= 128) ? planes : 0, powers);
                int expectedCommands = psf ? fields : n switch { 64 => 0, 512 => (planes + 4) / 5, _ => 1 };
                Assert.Equal(automatic ? expectedCommands : 0, commands);
                bool share = automatic && !psf && n >= 128 && (stability || !previous || name != "Relay");
                Assert.Equal(share ? planes - fields : 0, reused);
                // Common PSF spacing stretches the red pupil. Its active
                // node count can fall below the 2048-node trace threshold.
                if (automatic && psf && n == 128 && name == "Relay") Assert.Equal(4, traces);
                else if (automatic && psf && n == 128) Assert.Equal(name == "Cooke" ? 6 : 5, traces);
                else Assert.Equal(automatic && n >= 128 ? planes : 0, traces);
                bool folded = share && (stability || !previous);
                Assert.Equal(folded && n == 256 ? fields * 2 - 1 : folded && n == 128 ? fields : chunks, submitted);
                Assert.Equal(!previous && share ? chunks - submitted : 0, completed);
                if (stability) Assert.Equal(automatic && !previous ? planes : 0, projected);
                return new(duration, bytes / 1048576d, traces, rays, powers, traceMs, commands, reused, points, submitted);
            }
            finally
            {
                MetalAnalysisDevice.PreviousSchedule.Value = oldSchedule;
                MetalAnalysisDevice.PhaseSeven.Value = oldSeven;
                MetalAnalysisDevice.PsfObserver.Value = null;
                AnalysisGpuSession.PupilTraceObserver.Value = null;
            }
        }

        var pairs = new List<string>();
        if (compare)
        {
            // CPU, sixth-stage scheduling and automatic. Balance the six
            // permutations. Always compare both policies directly with CPU.
            string[] orders = ["CPA", "PAC", "ACP", "APC", "CAP", "PCA"];
            var cpuPoints = new (double X, double Y, double? Value)[reference.Length];
            int warmups = n >= 256 ? 2 : 4;
            int repetitions = warmOnly ? 0 : stability ? 24 : n >= 256 ? 6 : 12;
            for (int sample = -warmups; sample < repetitions; sample++)
            {
                var order = sample < 0 ? orders[0] : orders[sample % 6];
                SpectralTrial? cpu = null, prior = null, auto = null;
                foreach (char mode in order)
                {
                    var value = await Run(mode != 'C', mode == 'C', mode == 'P');
                    if (mode == 'C')
                    {
                        cpu = value;
                        if (sample == -warmups) Array.Copy(reference, cpuPoints, reference.Length);
                        else Assert.True(cpuPoints.AsSpan().SequenceEqual(reference));
                    }
                    if (mode == 'P') prior = value;
                    if (mode == 'A') auto = value;
                }
                if (sample < 0) continue;
                pairs.Add(FormattableString.Invariant($"{label},{sample + 1},{order},{cpu!.Ms:F4},{prior!.Ms:F4},{auto!.Ms:F4},{prior.TraceMs:F4},{auto.TraceMs:F4},{prior.TraceCommands},{auto.TraceCommands},{auto.Traces},{auto.Rays},{auto.Powers},{auto.Commands},{auto.Reused},{auto.Points},{prior.MiB:F3},{auto.MiB:F3}"));
            }
            foreach (var pair in pairs) log.WriteLine(FormattableString.Invariant($"{(stability ? "STABLE" : "PLAN")},{pair},{priorError:G12},{autoError:G12}"));
            return;
        }
        for (int pair = 0; pair < 9; pair++)
        {
            bool autoFirst = (pair & 1) != 0;
            var a = await Run(autoFirst, true);
            var b = await Run(!autoFirst, false);
            if (pair < 2) continue;
            var (cpu, auto) = autoFirst ? (b, a) : (a, b);
            pairs.Add(FormattableString.Invariant($"{label},{pair - 1},{autoFirst},{cpu.Ms:F4},{auto.Ms:F4},{cpu.MiB:F3},{auto.MiB:F3},{auto.Traces},{auto.Rays},{auto.Powers},{auto.TraceMs:F4},{auto.Commands},{auto.Reused},{auto.Points}"));
        }
        foreach (var pair in pairs) log.WriteLine(FormattableString.Invariant($"MULTI,{pair},{maximum:G12}"));
    }
}

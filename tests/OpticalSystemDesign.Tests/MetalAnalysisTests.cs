using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Services;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed partial class MetalAnalysisTests(ITestOutputHelper log)
{
    private sealed class MetalFactAttribute : FactAttribute
    {
        public MetalFactAttribute()
        {
            if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64
                || Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_GPU_VALIDATION") != "1")
                Skip = "Requires explicit Apple Silicon hardware validation.";
        }
    }

    private static void AssertDevice(bool enabled, string? name)
    {
        if (!enabled) Assert.Null(name);
        else Assert.EndsWith("(Metal)", name);
    }

    [MetalFact]
    public void BatchedPupilMatchesManagedWavefront()
    {
        WavefrontResult Check(Optic optic, int size, (double Hx, double Hy) field, int band, bool expectTrace = true)
        {
            int rays = 0;
            var wave = optic.Wavelengths[band];
            var grid = new PupilGridSpecification(size, true, true, 1);
            WavefrontResult Run(bool enabled)
            {
                using var session = new AnalysisGpuSession(enabled);
                return WavefrontEngine.GenerateChiefRayGrid(optic, field, wave, grid, false, optic.Wavelengths[1], null,
                    allowGeometricReference: true, useSystemFocalReference: false);
            }

            var reference = Run(false);
            AnalysisGpuSession.PupilTraceObserver.Value = (n, elapsed) =>
            {
                rays += n;
                log.WriteLine($"Pupil {size}, field {field}, {wave.Nanometers} nm: {n} distinct Metal rays, {elapsed.TotalMilliseconds:F3} ms");
            };
            WavefrontResult actual;
            try { actual = Run(true); }
            finally { AnalysisGpuSession.PupilTraceObserver.Value = null; }
            if (expectTrace) Assert.InRange(rays, reference.Samples.Count / 4, reference.Samples.Count);
            else Assert.Equal(0, rays);
            Assert.Equal(reference.VignettedRayCount, actual.VignettedRayCount);
            Assert.Equal(reference.ReferenceOpticalPath, actual.ReferenceOpticalPath);
            Assert.Equal(reference.Samples.Count, actual.Samples.Count);
            for (int i = 0; i < reference.Samples.Count; i++) Assert.Equal(reference.Samples[i], actual.Samples[i]);
            log.WriteLine($"Exact samples {actual.Samples.Count}, vignetted {actual.VignettedRayCount}");
            return actual;
        }

        var optic = Optic.CreateCookeTriplet();
        var first = Check(optic, 256, (0, 0), 0);
        Check(optic, 129, (.1, .65), 1);
        Check(optic, 256, (0, 1), 0);
        Check(optic, 256, (0, 1), 1);
        Check(optic, 256, (0, 1), 2);
        Check(Optic.CreateTessarLens(), 128, (0, .5), 2);
        optic.SurfaceGroup.Items[1].PhysicalAperture = new OpticalSystemDesign.Core.Apertures.CircularAperture(3.5);
        optic.InvalidateRayTraceCache();
        var clipped = Check(optic, 256, (0, 0), 0);
        Assert.True(clipped.VignettedRayCount > first.VignettedRayCount);
        optic.SurfaceGroup.Items[1].PhysicalAperture = null;
        optic.SurfaceGroup.Items[1].Radius += .1;
        optic.InvalidateRayTraceCache();
        var changed = Check(optic, 256, (0, 0), 0);
        Assert.NotEqual(first.Rms, changed.Rms);
        optic.SurfaceGroup.Items[1].Conic = -.1;
        optic.InvalidateRayTraceCache();
        Check(optic, 128, (0, 0), 0);
        optic.SurfaceGroup.Items[1].Geometry = new EvenAsphereGeometry(22, 0, new double[11]);
        optic.InvalidateRayTraceCache();
        Check(optic, 128, (0, 0), 0, false);
        Check(Optic.CreateDemo(), 128, (0, 0), 1, false);
        using var budget = OpticalSystemDesign.Core.Raytrace.SequentialTraceMeasurement.BeginCpuBudget(100_000);
        Check(Optic.CreateCookeTriplet(), 128, (0, 0), 0, false);
        Assert.True(budget.RayCount >= 20_000);
    }

    [MetalFact]
    public void OffAxisMetalPupilPreservesSamplingAndComplexCorrelation()
    {
        foreach (var optic in new[] { Optic.CreateCookeTriplet(), Optic.CreateTessarLens() })
            CheckOffAxis(optic, 1);
    }

    private void CheckOffAxis(Optic optic, int band)
    {
        var wave = optic.Wavelengths[band];
        var field = (.1, .55);
        PsfResult Psf() => DiffractionEngine.ComputeFftPsf(optic, field, wave, 128, 256,
            cellCenteredPupil: true, zemaxFftSampling: true, ignoreScalarTransmission: true,
            interpolateScalarPupilAmplitude: true);
        MtfResult Mtf() => DiffractionEngine.ComputeFftMtfFromPupil(optic, field, wave, 128, 256,
            cellCenteredPupil: true, zemaxFftSampling: true);
        using var cpu = new AnalysisGpuSession(false);
        var psf = Psf();
        var mtf = Mtf();
        int batches = 0;
        AnalysisGpuSession.PupilTraceObserver.Value = (_, _) => batches++;
        try
        {
            using var gpu = new AnalysisGpuSession(true);
            var actualPsf = Psf();
            var actualMtf = Mtf();
            Assert.Equal(2, batches);
            Assert.Equal(psf.PupilPhaseSampling, actualPsf.PupilPhaseSampling);
            Assert.Equal(psf.UnaberratedPeakRatio, actualPsf.UnaberratedPeakRatio);
            Assert.Equal(psf.SampleSpacingMicrometers, actualPsf.SampleSpacingMicrometers);
            Assert.Equal(mtf.TangentialFrequency, actualMtf.TangentialFrequency);
            Assert.Equal(mtf.SagittalFrequency, actualMtf.SagittalFrequency);
            double intensity = psf.Values.Cast<double>().Zip(actualPsf.Values.Cast<double>(), (a, b) => Math.Abs(a - b)).Max();
            double axis = mtf.TangentialOtf!.Concat(mtf.SagittalOtf!)
                .Zip(actualMtf.TangentialOtf!.Concat(actualMtf.SagittalOtf!), (a, b) => (a - b).Magnitude).Max();
            log.WriteLine($"Off-axis {optic.SurfaceGroup.Items.Count} surfaces PSF {intensity:G9}, complex OTF {axis:G9}");
            Assert.InRange(intensity, 0, 1e-10);
            Assert.InRange(axis, 0, 3e-12);
        }
        finally { AnalysisGpuSession.PupilTraceObserver.Value = null; }
    }

    [MetalFact]
    public void InverseTransformIndependentlyReportsHardwareAndPreservesNormalization()
    {
        const int n = 512;
        var input = new Complex[n, n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                input[y, x] = new(.001 * Math.Sin(.13 * x + .21 * y), .001 * Math.Cos(.17 * x - .33 * y));
        var spectrum = (Complex[,])input.Clone();
        using (new AnalysisGpuSession(false)) DiffractionEngine.FourierTransform2D(spectrum);
        // A fresh session prevents the forward transform from satisfying the hardware assertion.
        using var gpu = new AnalysisGpuSession(true);
        DiffractionEngine.FourierTransform2D(spectrum, inverse: true);
        AssertDevice(true, gpu.UsedDevice);
        var error = spectrum.Cast<Complex>().Zip(input.Cast<Complex>(), (a, b) => (a - b).Magnitude).Max();
        log.WriteLine($"Independent inverse on {gpu.UsedDevice} max {error:G9}");
        Assert.InRange(error, 0, 1e-11);
    }

    [MetalFact]
    public void AsymmetricOddPupilPreservesShiftAndComplexAxes()
    {
        var optic = Optic.CreateCookeTriplet();
        var wave = optic.Wavelengths.First(w => w.IsPrimary);
        PsfResult Psf() => DiffractionEngine.ComputeFftPsf(optic, (.1, .65), wave, 97, 256);
        MtfResult Mtf() => DiffractionEngine.ComputeFftMtfFromPupil(optic, (.1, .65), wave, 97, 256);
        using var cpu = new AnalysisGpuSession(false);
        var reference = Psf();
        var axes = Mtf();
        using (var gpu = new AnalysisGpuSession(true))
        {
            var actual = Psf();
            AssertDevice(true, gpu.UsedDevice);
            Assert.Equal(reference.SampleSpacingMicrometers, actual.SampleSpacingMicrometers);
            var error = actual.Values.Cast<double>().Zip(reference.Values.Cast<double>(), (a, b) => Math.Abs(a - b)).Max();
            log.WriteLine($"Off-axis PSF max {error:G9}");
            Assert.InRange(error, 0, 1e-10);
        }
        using (var gpu = new AnalysisGpuSession(true))
        {
            var actual = Mtf();
            AssertDevice(true, gpu.UsedDevice);
            Assert.Equal(axes.TangentialFrequency, actual.TangentialFrequency);
            Assert.Equal(axes.SagittalFrequency, actual.SagittalFrequency);
            var error = axes.TangentialOtf!.Concat(axes.SagittalOtf!)
                .Zip(actual.TangentialOtf!.Concat(actual.SagittalOtf!), (a, b) => (a - b).Magnitude).Max();
            log.WriteLine($"Off-axis complex OTF max {error:G9}");
            Assert.InRange(error, 0, 3e-12);
        }
    }

    [MetalFact]
    public void LargeKernelsAndAmbiguousNegativeMassKeepTheOriginalGates()
    {
        const int size = 64;
        var source = new double[96, 96];
        for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++)
                source[y, x] = .5 + .5 * Math.Sin(x * .2 + y * .3);
        var kernels = new double[1, size * size];
        for (int k = 0; k < size * size; k++) kernels[0, k] = .5 + Math.Cos(k) * .4;
        using var cpu = new AnalysisGpuSession(false);
        var reference = ImageSimulationEngine.ConvolveSampledPsfGrid(source, kernels, 1, 1, size);
        using (var gpu = new AnalysisGpuSession(true))
        {
            var result = ImageSimulationEngine.ConvolveSampledPsfGrid(source, kernels, 1, 1, size);
            AssertDevice(true, gpu.UsedDevice);
            double peak = result.Values.Cast<double>().Zip(reference.Values.Cast<double>(), (a, b) => Math.Abs(a - b)).Max();
            log.WriteLine($"64 x 64 PSF grid max {peak:G9}");
            Assert.InRange(peak, 0, 1e-12);
        }

        var mean = new double[16, 16];
        mean[7, 7] = 1;
        foreach (double mass in new[] { Math.BitDecrement(1e-12), Math.BitIncrement(1e-12) })
        {
            mean[0, 0] = -mass;
            using var gpu = new AnalysisGpuSession(true);
            var result = ImageSimulationEngine.ConvolvePsfIntensity(source, [], new double[0, 96, 96], mean);
            Assert.Null(gpu.UsedDevice);
            Assert.Equal(mass, result.MaximumNegativeMass);
            Assert.Equal(mass > 1e-12 ? source.Cast<double>().Count(v => v > 0) : 0, result.CorrectedKernelCount);
        }
    }

    [MetalFact]
    public void OutOfRangeAndCancellationDoNotPublishMetalResults()
    {
        AssertDevice(true, AnalysisGpuSession.AvailableDevice);
        var input = new Complex[256, 256];
        input[3, 5] = new(1e30, -1e-30);
        var reference = (Complex[,])input.Clone();
        using (new AnalysisGpuSession(false)) DiffractionEngine.FourierTransform2D(reference);
        using var gpu = new AnalysisGpuSession(true);
        DiffractionEngine.FourierTransform2D(input);
        Assert.Null(gpu.UsedDevice);
        Assert.Equal(reference.Cast<Complex>(), input.Cast<Complex>());

        var source = new double[128, 128];
        for (int i = 0; i < source.Length; i++) source[i / 128, i % 128] = 10;
        var psf = new double[1, 64];
        for (int i = 0; i < psf.Length; i++) psf[0, i] = 1;
        var result = ImageSimulationEngine.ConvolveSampledPsfGrid(source, psf, 1, 1, 8);
        Assert.Null(gpu.UsedDevice);
        Assert.Equal(10, result.Values[64, 64]);

        var original = new Complex[256, 256];
        original[3, 7] = Complex.One;
        using var cancel = new CancellationTokenSource();
        using (ComputationCancellation.Push(cancel.Token))
        using (ComputationCancellation.ObserveCheckpoints(cancel.Cancel))
            Assert.ThrowsAny<OperationCanceledException>(() => DiffractionEngine.FourierTransform2D(original));
        Assert.Equal(Complex.One, original[3, 7]);
        Assert.Null(gpu.UsedDevice);
        DiffractionEngine.FourierTransform2D(original);
        AssertDevice(true, gpu.UsedDevice);
    }

    // No speed assertion: report regressions as well as gains. Never count an
    // automatic fallback as a GPU sample. Both paths include readback/validation.
    private sealed record Trial(double Ms, double[] Values, int Rays = 0, double PupilMs = 0);
    private async Task Compare(string label, Func<bool, Task<Trial>> run, double tolerance, bool complex = false)
    {
        double peak = 0;
        var cpu = new List<double>();
        var metal = new List<double>();
        var batches = new List<Trial>();
        for (int i = 0; i < 9; i++)
        {
            var first = await run(i % 2 != 0);
            var second = await run(i % 2 == 0);
            var (reference, actual) = i % 2 == 0 ? (first, second) : (second, first);
            Assert.Equal(reference.Values.Length, actual.Values.Length);
            Assert.NotEmpty(reference.Values);
            for (int j = 0; j < reference.Values.Length; j += complex ? 2 : 1)
            {
                double d = reference.Values[j] - actual.Values[j];
                double error = complex ? double.Hypot(d, reference.Values[j + 1] - actual.Values[j + 1]) : Math.Abs(d);
                peak = Math.Max(peak, error);
            }
            Assert.InRange(peak, 0, tolerance);
            if (i < 2) continue;
            cpu.Add(reference.Ms);
            metal.Add(actual.Ms);
            if (actual.Rays > 0) batches.Add(actual);
        }
        double a = cpu.Order().ElementAt(3), b = metal.Order().ElementAt(3);
        log.WriteLine($"{label} CPU {a:F3} ms Metal {b:F3} ms ratio {a / b:F3} max {peak:G9}");
        log.WriteLine("CPU   " + string.Join(" ", cpu.Select(v => v.ToString("F3"))));
        log.WriteLine("Metal " + string.Join(" ", metal.Select(v => v.ToString("F3"))));
        if (batches.Count > 0)
        {
            log.WriteLine("Distinct GPU rays " + string.Join(" ", batches.Select(t => t.Rays)));
            log.WriteLine("Pupil trace ms " + string.Join(" ", batches.Select(t => t.PupilMs.ToString("F3"))));
        }
    }

    private async Task CompareFullAnalysis(string key, bool spectrum)
    {
        await Compare($"Cooke {key} 256{(spectrum ? " spectrum" : "")}", async enabled =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            return await FullAnalysisTrial(app.Analyses, key, spectrum, enabled);
        }, 1e-10);
    }

    private static async Task<Trial> FullAnalysisTrial(IAnalysisService analyses, string key, bool spectrum, bool enabled)
    {
        var options = new Dictionary<string, string>
        {
            ["Sampling"] = key == "PSF" ? "256 x 256" : "256",
            ["WavelengthNumber"] = spectrum ? "0" : "1",
            ["FieldNumber"] = spectrum ? "0" : "1"
        };
        if (key == "PSF")
        {
            var parameters = analyses.GetParameters(key);
            options["Display"] = "512 x 512";
            options["WavelengthNumber"] = parameters.Single(p => p.Key == "WavelengthNumber").Choices![spectrum ? 0 : 1];
            options["FieldNumber"] = parameters.Single(p => p.Key == "FieldNumber").Choices![spectrum ? 1 : 0];
        }
        var settings = analyses.MergeSettings(key, options);
        var request = new AnalysisRequestDto(Guid.NewGuid(), 1, key, settings) { UseGpuAcceleration = enabled };
        int rays = 0, batches = 0;
        double pupilMs = 0;
        AnalysisGpuSession.PupilTraceObserver.Value = (n, time) => { batches++; rays += n; pupilMs += time.TotalMilliseconds; };
        var start = Stopwatch.GetTimestamp();
        try
        {
            var result = await analyses.RunAsync(request);
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.True(result.View.Outcome == OpticalSystemDesign.Application.Contracts.AnalysisOutcome.Success, result.View.OutcomeReason);
            AssertDevice(enabled, result.Provenance.GpuDeviceUsed);
            int expectedBatches = spectrum ? (key == "MTF" ? 9 : 3) : 1;
            Assert.Equal(enabled ? expectedBatches : 0, batches);
            Assert.Equal(enabled, rays > 0);
            var values = new List<double>();
            foreach (var series in result.View.Series)
                foreach (var p in series.Points)
                {
                    values.Add(p.X);
                    values.Add(p.Y);
                    if (p.Value.HasValue) values.Add(p.Value.Value);
                }
            return new Trial(ms, values.ToArray(), rays, pupilMs);
        }
        finally { AnalysisGpuSession.PupilTraceObserver.Value = null; }
    }

    [MetalFact]
    public async Task FullSpectrumTimingAndPrecision()
    {
        log.WriteLine($"Device: {AnalysisGpuSession.AvailableDevice}");
        await CompareFullAnalysis("PSF", true);
        await CompareFullAnalysis("MTF", true);
    }

    [MetalFact]
    public async Task MatchedInputTimingAndPrecision()
    {
        log.WriteLine($"Device: {AnalysisGpuSession.AvailableDevice}");
        foreach (int size in new[] { 512, 1024 })
        {
            var input = new Complex[size, size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    input[y, x] = new(.5 * Math.Sin(x * .73 + y * .11), .5 * Math.Cos(y * .13 - x * .37));
            await Compare($"FFT {size}", enabled =>
            {
                var data = (Complex[,])input.Clone();
                using var session = new AnalysisGpuSession(enabled);
                var start = Stopwatch.GetTimestamp();
                DiffractionEngine.FourierTransform2D(data);
                var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                AssertDevice(enabled, session.UsedDevice);
                var values = new double[data.Length * 2];
                MemoryMarshal.Cast<Complex, double>(MemoryMarshal.CreateReadOnlySpan(ref data[0, 0], data.Length)).CopyTo(values);
                return Task.FromResult(new Trial(ms, values));
            }, 1e-7, complex: true);
        }
        var pupil = new Complex[256, 256];
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                double u = (x - 127.5) / 128, v = (y - 127.5) / 128;
                if (u * u + v * v <= 1)
                    pupil[y, x] = Complex.FromPolarCoordinates(1, u * u * u * 2 + v * v - u * v);
            }
        await Compare("MTF two complex axes 256", enabled =>
        {
            using var session = new AnalysisGpuSession(enabled);
            var start = Stopwatch.GetTimestamp();
            var axes = DiffractionEngine.FourierPupilAutocorrelation(pupil, 512);
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            AssertDevice(enabled, session.UsedDevice);
            var values = axes.Tangential.Concat(axes.Sagittal).ToArray();
            return Task.FromResult(new Trial(ms, MemoryMarshal.Cast<Complex, double>(values.AsSpan()).ToArray()));
        }, 3e-12, complex: true);

        await CompareFullAnalysis("PSF", false);
        await CompareFullAnalysis("MTF", false);

        const int h = 192, w = 256, k = 20;
        var source = new double[h, w];
        var maps = new double[1, h, w];
        var mean = new double[k, k];
        var component = new double[k, k];
        var samples = new double[6, k * k];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            source[y, x] = (x + y) % 7 == 0 ? 0 : .2 + (x % 17) / 17d;
            maps[0, y, x] = (y % 23 - 11) / 11d;
        }
        for (int field = 0; field < 6; field++) for (int tap = 0; tap < k * k; tap++)
        {
            samples[field, tap] = .1 + ((tap * 13 + field * 7) % 31) / 31d;
            mean[tap / k, tap % k] = samples[0, tap] / (k * k);
            component[tap / k, tap % k] = Math.Sin(tap) / (k * k);
        }
        foreach (bool grid in new[] { true, false })
            await Compare(grid ? "Complete grid + halo" : "Signed basis", enabled =>
            {
                using var session = new AnalysisGpuSession(enabled);
                var start = Stopwatch.GetTimestamp();
                var result = grid
                    ? ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 2, 3, k, angularRaster: true,
                        fieldsAtEdges: true, includeHalo: true)
                    : ImageSimulationEngine.ConvolvePsfIntensity(source, [component], maps, mean, angularRaster: true);
                var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                AssertDevice(enabled, session.UsedDevice);
                var values = new double[result.Values.Length + 2];
                Buffer.BlockCopy(result.Values, 0, values, 0, result.Values.Length * sizeof(double));
                values[^2] = result.CorrectedKernelCount;
                values[^1] = result.MaximumNegativeMass;
                return Task.FromResult(new Trial(ms, values));
            }, 1e-12);
    }
}

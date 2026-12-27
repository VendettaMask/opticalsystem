using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;

namespace IndependentAcceptance;

internal static class AdvancedTests
{
    public static void GeometrySagAndNormalMatchClosedForm()
    {
        const double radius = 50d;
        const double x = 30d; // r=30, so the sphere sag is exactly 10 for R=50.
        var sphere = new StandardGeometry(radius, 0d);
        var sphereSag = sphere.Sag(x, 0d);
        Check.Near(10d, sphereSag, 1e-12, "sphere sag R=50 at r=30");
        Check.Near(radius - Math.Sqrt(radius * radius - x * x), sphereSag, 1e-12,
            "sphere sag closed form");
        var normal = sphere.SurfaceNormal(new Vector3D(x, 0d, sphereSag));
        var outward = new Vector3D(x, 0d, sphereSag - radius) / radius;
        Check.Near(1d, Math.Abs(Dot(normal, outward)), 1e-12, "sphere normal unit alignment");

        var parabola = new StandardGeometry(radius, -1d);
        Check.Near(x * x / (2d * radius), parabola.Sag(x, 0d), 1e-12, "parabolic conic sag");

        const double a2 = 2e-5, a4 = 3e-8;
        var asphere = new EvenAsphereGeometry(radius, -1d, new[] { a2, a4 });
        var r2 = x * x;
        Check.Near(r2 / (2d * radius) + a2 * r2 + a4 * r2 * r2,
            asphere.Sag(x, 0d), 1e-12, "even asphere sag = conic base + a2 r^2 + a4 r^4");
    }

    public static void SpotMetricMatchesWeightedRayDefinition()
    {
        var optic = TestOptics.CreateSinglet();
        var samples = new List<PupilSample>();
        for (var iy = -4; iy <= 4; iy++)
        for (var ix = -4; ix <= 4; ix++)
        {
            var px = ix / 4d;
            var py = iy / 4d;
            if (px * px + py * py <= 1d + 1e-12)
                samples.Add(new PupilSample(px, py, 1d + 0.1d * ((ix * 9 + iy + 20) % 3)));
        }

        var result = SpotMetricEvaluator.EvaluatePupilSamples(
            optic, 0d, 0d, samples, wavelengthNumber: 1, reference: "centroid");
        Check.True(result.Metrics is not null, "spot metric exists");
        var weighted = result.Wavelengths
            .SelectMany(wavelength => wavelength.Rays.Select(ray =>
                (ray.X, ray.Y, Weight: ray.Weight * wavelength.SpectralWeight)))
            .ToArray();
        Check.True(weighted.Length > 0, "spot result returns weighted rays");
        var total = weighted.Sum(ray => ray.Weight);
        var cx = weighted.Sum(ray => ray.Weight * ray.X) / total;
        var cy = weighted.Sum(ray => ray.Weight * ray.Y) / total;
        Check.Near(0d, cx, 1e-11, "centroid-referenced spot has zero x centroid");
        Check.Near(0d, cy, 1e-11, "centroid-referenced spot has zero y centroid");
        var rms = Math.Sqrt(weighted.Sum(ray => ray.Weight * (ray.X * ray.X + ray.Y * ray.Y)) / total);
        var maximum = weighted.Max(ray => Math.Sqrt(ray.X * ray.X + ray.Y * ray.Y));
        Check.Near(rms, result.Metrics!.RmsSpotRadius, Math.Max(1e-12, rms * 1e-12),
            "RMS spot radius equals root of weighted squared radii");
        Check.Near(maximum, result.Metrics.MaximumSpotRadius, 1e-12, "maximum spot radius equals max radius");
    }

    public static void WavefrontSamplesObeyOnAxisMirrorSymmetry()
    {
        var optic = TestOptics.CreateSinglet();
        var wavefront = WavefrontEngine.GenerateChiefRayUniform(
            optic, (0d, 0d), optic.Wavelengths[0], samplesAcrossPupil: 9, cellCentered: false,
            aimAtStop: false, useSystemFocalReference: true);
        var valid = wavefront.Samples.Where(sample => sample.Intensity > 0).ToArray();
        Check.True(valid.Length > 20, "wavefront has enough valid samples");
        Check.Near(0d, wavefront.Rms - Math.Sqrt(valid.Average(sample =>
            sample.OpdWaves * sample.OpdWaves)), 1e-12, "WavefrontResult.Rms matches sample RMS");

        var byCoordinate = valid.ToDictionary(
            sample => (Math.Round(sample.NormalizedPupilX, 12), Math.Round(sample.NormalizedPupilY, 12)),
            sample => sample);
        var pairs = 0;
        foreach (var sample in valid)
        {
            var key = (Math.Round(-sample.NormalizedPupilX, 12), Math.Round(sample.NormalizedPupilY, 12));
            if (!byCoordinate.TryGetValue(key, out var mirror)) continue;
            Check.Near(mirror.OpdWaves, sample.OpdWaves, 1e-10,
                $"symmetric OPD at x={sample.NormalizedPupilX}, y={sample.NormalizedPupilY}");
            Check.Near(mirror.Intensity, sample.Intensity, 1e-12,
                $"symmetric intensity at x={sample.NormalizedPupilX}, y={sample.NormalizedPupilY}");
            pairs++;
        }
        Check.True(pairs > 10, "found mirrored wavefront sample pairs");
    }

    public static void ZernikeFitRecoversKnownSyntheticWavefront()
    {
        var coordinates = new List<(double X, double Y)>();
        for (var ring = 1; ring <= 8; ring++)
        for (var angleIndex = 0; angleIndex < 12; angleIndex++)
        {
            var radius = ring / 8d;
            var angle = 2d * Math.PI * angleIndex / 12d;
            coordinates.Add((radius * Math.Cos(angle), radius * Math.Sin(angle)));
        }
        coordinates.Add((0d, 0d));
        var zero = coordinates.Select(point => new WavefrontSample(
            point.X, point.Y, 0d, 0d, 0d, 0d, 1d)).ToArray();
        var known = ZernikeFitEngine.FitFringe(zero, 15, requireFullRank: true);
        for (var i = 0; i < known.Count; i++)
            known = known.Select((coefficient, index) => index == i
                ? coefficient with { Value = (i % 2 == 0 ? 0.012 : -0.007) * (i + 1) }
                : coefficient).ToArray();

        var samples = coordinates.Select(point => new WavefrontSample(
            point.X, point.Y, 0d, 0d, 0d,
            ZernikeFitEngine.Evaluate(known, point.X, point.Y), 1d)).ToArray();
        var fitted = ZernikeFitEngine.FitFringe(samples, 15, requireFullRank: true);
        Check.Equal(15, fitted.Count, "Zernike coefficient count");
        for (var i = 0; i < fitted.Count; i++)
            Check.Near(known[i].Value, fitted[i].Value, 1e-9, $"Zernike term {i + 1} recovery");
    }

    public static void EncircledEnergyConvergesBetweenPupilSamplings()
    {
        static double[] Curve(int sampling)
        {
            var data = new DiffractionEncircledEnergyAnalysis(
                FocusedTestSinglet(markStop: true), sampling, 2 * sampling, 81,
                1, 1, "encircled", "centroid", 60d).GenerateData();
            Check.Equal(AnalysisOutcome.Success, data.Outcome, $"encircled energy outcome at sampling {sampling}");
            return data.PlotSeries[^1].Points.Select(point => point.Y).ToArray();
        }
        // A fixed-sampling control must start where the selected pupil grid
        // resolves the wavefront. The earlier 50 mm image plane is 46 mm from
        // focus and needs far more than 256 pupil samples; FINDINGS.md records
        // the separate normal-adaptive-runtime control for that condition.
        var coarse = Curve(128);
        var fine = Curve(256);
        var finest = Curve(512);
        Check.Equal(coarse.Length, fine.Length, "same number of radial knots at 256");
        Check.Equal(fine.Length, finest.Length, "same number of radial knots at 512");
        var maximum128To256 = coarse.Zip(fine, (a, b) => Math.Abs(a - b)).Max();
        var maximum256To512 = fine.Zip(finest, (a, b) => Math.Abs(a - b)).Max();
        Check.True(maximum128To256 < 5e-3 && maximum256To512 < 5e-3,
            "encircled-energy pupil-sampling convergence failed: " +
            $"128->256 {maximum128To256:E3} (end {coarse[^1]:R}->{fine[^1]:R}); " +
            $"256->512 {maximum256To512:E3} (end {fine[^1]:R}->{finest[^1]:R}); threshold 5e-3");
    }

    public static void NonSequentialTraceConservesPowerAndSeedIsDeterministic()
    {
        var path = Path.Combine(TestPaths.RepositoryRoot(),
            "src", "OpticalSystemDesign.App", "Assets", "NonSequentialExamples",
            "Miscellaneous", "Even asphere.zmx");
        var import = OpticalSystemDesign.Core.FileIO.ZemaxNonSequentialReader.Read(path);
        Check.True(import.CanApply, "Even asphere example is directly applyable");
        var document = import.OpenDocument();
        var materials = TestOptics.CreateSinglet().Materials;
        var tracer = new NonSequentialDocumentTracer();
        var request = new NonSequentialDocumentTraceRequest(
            OutputMode: NonSequentialTraceOutputMode.SummaryOnly,
            MaximumRetainedBranches: 2000,
            RandomSeed: 17,
            RayCountOverride: 20_000);
        var first = tracer.Trace(document, materials, request);
        var second = tracer.Trace(document, materials, request);
        Check.True(first.EnergyBalance.SourcePowerWatts > 0d, "non-sequential source power is positive");
        var source = first.EnergyBalance.SourcePowerWatts;
        foreach (var (label, value) in new[]
                 {
                     ("detector", first.EnergyBalance.DetectorPowerWatts),
                     ("absorbed", first.EnergyBalance.AbsorbedPowerWatts),
                     ("escaped", first.EnergyBalance.EscapedPowerWatts),
                     ("truncated", first.EnergyBalance.TruncatedPowerWatts)
                 })
            Check.True(double.IsFinite(value) && value >= -1e-12 * source,
                $"non-sequential {label} power is finite and non-negative: {value:R}");
        Check.True(first.TotalBranchCount > 0, "non-sequential trace produces branches");
        Check.True(first.TotalSegmentCount > 0, "non-sequential trace produces segments");
        Check.Near(source, first.EnergyBalance.AccountedPowerWatts, 1e-8 * source,
            "non-sequential accounted power equals source power");
        Check.Near(first.EnergyBalance.AccountedPowerWatts, second.EnergyBalance.AccountedPowerWatts,
            1e-10 * source, "same seed reproduces total accounted power");
        Check.Equal(first.TotalBranchCount, second.TotalBranchCount,
            "same seed reproduces total branch count");
    }

    public static void OnAxisMtfHasEqualTangentialAndSagittalCurves()
    {
        var optic = TestOptics.CreateSinglet();
        var wave = optic.Wavelengths[0];
        var psf = DiffractionEngine.ComputeFftPsf(optic, (0, 0), wave, 32, 64);
        var mtf = DiffractionEngine.ComputeFftMtf(psf, optic, wave);
        Check.Equal(mtf.Tangential.Count, mtf.Sagittal.Count, "T/S MTF lengths");
        var worst = 0d;
        for (var i = 0; i < mtf.Tangential.Count; i++)
            worst = Math.Max(worst, Math.Abs(mtf.Tangential[i] - mtf.Sagittal[i]));
        Check.True(worst < 1e-10, $"on-axis T/S MTF difference {worst:E3} < 1e-10");
    }

    private static Optic FocusedTestSinglet(bool markStop)
    {
        var optic = TestOptics.CreateSinglet();
        var wave = optic.Wavelengths[0];
        var matrix = optic.Paraxial.GetTransferMatrix(1, 2, wave.Nanometers);
        optic.SurfaceGroup.Items[2].Thickness = -matrix.A / matrix.C;
        if (markStop) optic.SurfaceGroup.Items[2].IsStop = true;
        optic.SurfaceGroup.Renumber();
        return optic;
    }

    public static void HuygensPsfWithExplicitStopIsFinite()
    {
        var optic = FocusedTestSinglet(markStop: true);
        var wave = optic.Wavelengths[0];
        var pitch = DiffractionEngine.DefaultHuygensImageDeltaMillimeters(optic, (0, 0), wave, 32);
        var psf = DiffractionEngine.ComputeHuygensPsf(
            optic, (0, 0), wave, numRays: 32, imageSize: 64, pixelPitchMillimeters: pitch);
        var finite = CountFiniteNonNegative(psf);
        Check.Equal(psf.Values.Length, finite, "Huygens PSF with explicit stop has all finite non-negative pixels");
        Check.True(psf.Values.Cast<double>().Max() > 0d, "Huygens PSF with explicit stop has positive energy");
        Check.Equal(64, psf.GridSize, "Huygens PSF grid size");
    }

    public static void HuygensPsfWithoutExplicitStopMustNotReturnSilentNaN()
    {
        var optic = FocusedTestSinglet(markStop: false);
        var wave = optic.Wavelengths[0];
        var pitch = DiffractionEngine.DefaultHuygensImageDeltaMillimeters(optic, (0, 0), wave, 32);
        var fft = DiffractionEngine.ComputeFftPsf(optic, (0, 0), wave, 32, 64);
        Check.Equal(fft.Values.Length, CountFiniteNonNegative(fft),
            "the same stop-less singlet has a finite non-negative FFT PSF");
        PsfResult huygens;
        try
        {
            huygens = DiffractionEngine.ComputeHuygensPsf(
                optic, (0, 0), wave, numRays: 32, imageSize: 64, pixelPitchMillimeters: pitch);
        }
        catch (AnalysisDataUnavailableException)
        {
            // An explicit unavailable outcome is honest for this unsupported
            // stop configuration; a silent array of NaN values is not.
            return;
        }
        var finite = CountFiniteNonNegative(huygens);
        Check.Equal(huygens.Values.Length, finite,
            "Huygens PSF silently returned NaN for a valid entrance-pupil singlet with no IsStop surface: " +
            $"finite {finite}/{huygens.Values.Length}; setting the rear surface IsStop=true makes the same call finite");
    }

    private static int CountFiniteNonNegative(PsfResult psf)
    {
        var count = 0;
        foreach (var value in psf.Values)
            if (double.IsFinite(value) && value >= 0d) count++;
        return count;
    }

    public static void LensScalerScalesGeometryAndEffectiveFocalLength()
    {
        var original = TestOptics.CreateSinglet();
        var eflBefore = original.Paraxial.EstimateEffectiveFocalLength();
        var scaled = LensScaler.Scale(original, 2d, 1, 3);
        Check.Near(2d * TestOptics.FrontRadius, scaled.SurfaceGroup.Items[1].Radius, 1e-9,
            "scaled front radius");
        Check.Near(2d * TestOptics.RearRadius, scaled.SurfaceGroup.Items[2].Radius, 1e-9,
            "scaled rear radius");
        Check.Near(2d * TestOptics.CenterThickness, scaled.SurfaceGroup.Items[1].Thickness, 1e-9,
            "scaled center thickness");
        Check.Near(2d * TestOptics.ImageDistance, scaled.SurfaceGroup.Items[2].Thickness, 1e-9,
            "scaled image distance");
        Check.Near(2d * eflBefore, scaled.Paraxial.EstimateEffectiveFocalLength(), 1e-7,
            "scaled effective focal length");
        Check.Throws<ArgumentOutOfRangeException>(
            () => LensScaler.Scale(original, 0d, 1, 3),
            "zero lens scale factor is rejected");
    }

    public static void ToleranceSensitivityReportsBothRangeEndpoints()
    {
        var optic = TestOptics.CreateSinglet();
        var x = 1d;
        var variable = new DelegateVariable("x", () => x, value => x = value, 0d, 10d);
        var tolerancing = optic.CreateTolerancing();
        tolerancing.AddOperand(new Operand("residual", 0d, 1d, () => x - 1d));
        tolerancing.AddPerturbation(new VariableRangePerturbation(
            "x +/- 0.25", variable, -0.25d, 0.25d, normalDistribution: false));
        var sensitivity = new SensitivityAnalysis(optic, tolerancing).Run();
        Check.Equal(1, sensitivity.Count, "sensitivity result count");
        Check.Near(0.0625d, sensitivity[0].NegativeMerit, 1e-14, "negative endpoint merit");
        Check.Near(0.0625d, sensitivity[0].PositiveMerit, 1e-14, "positive endpoint merit");
        Check.Near(0.0625d, sensitivity[0].WorstMerit, 1e-14, "worst endpoint merit");
        Check.Near(0.0625d, sensitivity[0].DeltaMerit, 1e-14, "delta merit from nominal zero");
        Check.Near(1d, x, 1e-14, "sensitivity analysis restores the variable");
    }

    public static void CloneDoesNotShareMutableSurfaceState()
    {
        var original = TestOptics.CreateSinglet();
        var clone = original.Clone();
        clone.SurfaceGroup.Items[1].Radius = 123.25d;
        Check.Near(TestOptics.FrontRadius, original.SurfaceGroup.Items[1].Radius, 1e-12,
            "original radius is unchanged after clone edit");
        Check.Near(123.25d, clone.SurfaceGroup.Items[1].Radius, 1e-12, "clone radius edit applied");
        Check.Near(original.Paraxial.EstimateEffectiveFocalLength(),
            TestOptics.CreateSinglet().Paraxial.EstimateEffectiveFocalLength(), 1e-12,
            "a fresh singlet is unaffected by another clone");
    }

    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}

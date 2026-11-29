using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class AfocalBoundedEnergyTests
{
    [Theory]
    [InlineData(false, "chief", "encircled", false)]
    [InlineData(false, "centroid", "ensquared", true)]
    [InlineData(true, "chief", "ensquared", true)]
    [InlineData(true, "centroid", "encircled", false)]
    public void AngularWindowMatchesTheCompleteDenseFourierSum(bool monochromatic, string reference, string type, bool offAxis)
    {
        var field = (Hx: 0d, Hy: offAxis ? .7 : 0);
        DenseWindowAgrees(AfocalEnergyWorkflowTests.Riflescope(), field, monochromatic, reference, type, .5);
    }

    [Theory]
    [InlineData("chief")]
    [InlineData("centroid")]
    public void FiniteSpectralWindowRetainsTheDenseNormalization(string reference)
        => DenseWindowAgrees(Optic.CreateCookeTriplet(), (0, .5), false, reference, "encircled", 10);

    [Fact]
    public void AngularVertexReferenceUsesDirectionRatherThanReadoutHeight()
        => DenseWindowAgrees(AfocalEnergyWorkflowTests.Riflescope(), (0, .0001), true, "vertex", "encircled", .5);

    [Theory]
    [InlineData(false, "centroid")]
    [InlineData(true, "chief")]
    public void DenseAngularWindowMatchesAnIndependentFullFftAtNonzeroField(bool monochromatic, string reference)
        => DenseWindowAgrees(AfocalEnergyWorkflowTests.Riflescope(), (0, .7), monochromatic, reference, "encircled", .5, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VertexWindowOutsideTheIndependentAngularPeriodIsRejected(bool dense)
    {
        var optic = AfocalEnergyWorkflowTests.Riflescope();
        var rejection = Assert.Throws<ArgumentOutOfRangeException>(() =>
            DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(optic, (0, .7), optic.Wavelengths.ToArray(),
                dense ? 64 : 256, "vertex", "encircled", .5, false, dense));
        Assert.Contains("physical independent Fourier interval", rejection.Message);
    }

    [Fact]
    public void FiniteVertexWindowOutsideTheIndependentPeriodIsAlsoRejected()
    {
        var optic = Optic.CreateCookeTriplet();
        var rejection = Assert.Throws<ArgumentOutOfRangeException>(() =>
            DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(optic, (0, .5), optic.Wavelengths.ToArray(),
                256, "vertex", "encircled", 10, false));
        Assert.Contains("physical independent Fourier interval", rejection.Message);
    }

    [Theory]
    [InlineData(16, DiffractionEnergyIntegrationConvention.FftCumulative)]
    [InlineData(32, DiffractionEnergyIntegrationConvention.PsfPixelArea)]
    public void PixelAreaAngularVertexRetainsAnglesAndIgnoresReadoutTranslation(int sampling,
        DiffractionEnergyIntegrationConvention convention)
    {
        var optic = AfocalEnergyWorkflowTests.Riflescope();
        optic.Fields.Clear();
        optic.Fields.Add(new OpticalSystemDesign.Core.Domain.FieldPoint { Y = .0025 });
        AnalysisData Run() => new DiffractionEncircledEnergyAnalysis(optic, sampling, 128, 101, 2, 1,
            "encircled", "vertex", .4, convention).GenerateData();
        var before = Run();
        optic.SurfaceGroup.Items[^2].Thickness += 100;
        var after = Run();
        Assert.InRange(before.PlotSeries.Last().Points.Last().Y, .1, 1);
        Assert.All(before.PlotSeries, s => Assert.Equal(AnalysisAxisUnit.Milliradian, s.XUnit));
        foreach (var pair in before.PlotSeries.Zip(after.PlotSeries))
            foreach (var points in pair.First.Points.Zip(pair.Second.Points))
            {
                Assert.Equal(points.First.X, points.Second.X, 12);
                Assert.Equal(points.First.Y, points.Second.Y, 9);
            }
        var finite = new DiffractionEncircledEnergyAnalysis(Optic.CreateCookeTriplet(), sampling, 128, 101, 2, 1,
            "encircled", "vertex", 10, convention).GenerateData();
        Assert.All(finite.PlotSeries, s => Assert.Equal(AnalysisAxisUnit.Micrometer, s.XUnit));
    }

    [Fact]
    public void DenseAngularSpectralWeightsAreIndependentOfWavelengthListOrder()
    {
        var optic = AfocalEnergyWorkflowTests.Riflescope();
        var weights = new[] { .2, 1.7, .65 };
        for (var i = 0; i < optic.Wavelengths.Count; i++) optic.Wavelengths[i].Weight = weights[i];
        DenseWindowAgrees(optic, (0, .7), false, "centroid", "encircled", .5, true);
        var forward = DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(optic, (0, .7), optic.Wavelengths.ToArray(),
            64, "centroid", "encircled", .5, false, true);
        var reverse = DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(optic, (0, .7), optic.Wavelengths.Reverse().ToArray(),
            64, "centroid", "encircled", .5, false, true);
        for (var i = 0; i < 64; i++) Assert.Equal(forward.Fraction(.5 * i / 63), reverse.Fraction(.5 * i / 63), 11);
    }

    private static void DenseWindowAgrees(Optic optic, (double Hx, double Hy) field,
        bool monochromatic, string reference, string type, double maximum, bool dense = false)
    {
        var waves = (monochromatic ? optic.Wavelengths.Take(1) : optic.Wavelengths).ToArray();
        var n = dense ? 64 : 256; var size = (dense ? 8 : 2) * n;
        // This is a same-node finite-sum equivalence check, not a convergence
        // certificate. The separate guard test retains rejection of aliased OPD.
        var results = DiffractionEngine.ComputeFftCumulativeEnergySpectrum(optic, field, waves, n, false, dense);
        var pitch = results[0].Result.SampleSpacingMicrometers;
        var weights = waves.Select(w => w.Weight / waves.Max(w => w.Weight)
            * Math.Pow(waves.Min(w => w.Micrometers) / w.Micrometers, 2)).ToArray();
        var samples = Enumerable.Range(0, size).SelectMany(y => Enumerable.Range(0, size).Select(x =>
            new EnergySample((x - size / 2d + 1) * pitch, (y - size / 2d + 1) * pitch,
                results.Select((r, i) => weights[i] * r.Result.Values[(y + 1) % size, (x + 1) % size]).Sum()))).ToArray();
        var power = samples.Sum(s => s.Weight);
        var center = reference == "centroid"
            ? (samples.Sum(s => s.X * s.Weight) / power, samples.Sum(s => s.Y * s.Weight) / power) : (0d, 0d);
        if (reference == "vertex")
        {
            var primary = optic.Wavelengths.FirstOrDefault(w => w.IsPrimary) ?? optic.Wavelengths[0];
            var chief = RayBundleMetrics.Trace(optic, optic.SurfaceGroup.Items[^1].Number,
                optic.Wavelengths.ToList().IndexOf(primary) + 1, field.Hx, field.Hy,
                [new OpticalSystemDesign.Core.Raytrace.PupilSample(0, 0, 1)], requireUnvignetted: true,
                includeSurfaceTransmission: false, aimAtStop: results[0].Result.UseRayAiming)[0];
            var direction = ImageSpaceAnalysisSupport.DirectionAnglesMilliradians(optic.SurfaceGroup.Items[^1], chief.Direction);
            center = (-direction.X, -direction.Y);
        }
        var full = new FftCumulativeEnergyGrid(samples, center, type);
        var bounded = DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(
            optic, field, waves, n, reference, type, maximum, false, dense);
        Assert.Equal(pitch, bounded.ImagePitch, 12);
        for (var i = 0; i < n; i++)
        {
            var radius = maximum * i / (n - 1d);
            Assert.InRange(Math.Abs(full.Fraction(radius) - bounded.Fraction(radius)), 0, 1e-10);
        }
        Assert.InRange(bounded.Fraction(maximum), .5, 1);
    }

    [Fact]
    public void BoundedAngularReadoutRetainsThePupilPhaseGuard()
    {
        var optic = AfocalEnergyWorkflowTests.Riflescope();
        using var required = FftPupilSampling.RequireResolvedResults();
        var rejection = Assert.Throws<FftPupilSamplingException>(() =>
            DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(optic, (0, 1), optic.Wavelengths.ToArray(),
                256, "centroid", "encircled", .5, false));
        Assert.Equal(FftPhaseSamplingStatus.UndersampledPhase, rejection.Diagnostics.Status);
        Assert.True(rejection.Diagnostics.MaximumStepWaves > FftPupilSampling.MaximumAdjacentStepWaves);
    }

    [Fact]
    public void AngularWindowIsIndependentOfTheReadoutPlanePosition()
    {
        var optic = AfocalEnergyWorkflowTests.Riflescope();
        IBoundedFftEnergyImageGrid Run() => DiffractionEngine.ComputeBoundedSpectralCumulativeEnergy(
            optic, (0, 0), optic.Wavelengths.ToArray(), 256, "centroid", "encircled", .5, true);
        var before = Run();
        optic.SurfaceGroup.Items[^2].Thickness += 100;
        var after = Run();
        Assert.Equal(before.ImagePitch, after.ImagePitch, 12);
        for (var i = 0; i <= 100; i++)
            Assert.Equal(before.Fraction(.5 * i / 100), after.Fraction(.5 * i / 100), 9);
    }
}

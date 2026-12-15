using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class FftPsfIntensityScaleTests
{
    // Full-grid finite sums and printed coordinates from the sealed 2026-10-21
    // native reports. The 32-grid phase guard is checked separately below.
    [Theory]
    [InlineData("Miscellaneous/Parabolas at 90 degrees.zmx", 1, 1, 16.51611, .412774)]
    [InlineData("Optical testing/Twyman Green Interferometer.zmx", 2, 1, 9.22378, .404516)]
    [InlineData("Tilted systems & prisms/Offner relay.zmx", 1, 1, 21.99241, .391273)]
    [InlineData("Tilted systems & prisms/Lens pivoted about a point.zmx", 1, 2, 43.87899, .012265)]
    public async Task AsymmetricMarginalsSetThePhysicalWindowWithoutChangingTheWorkingFNumber(
        string source, int configuration, int wavelength, double boundary, double intensity)
    {
        var optic = await Example(source, configuration);
        var wave = optic.Wavelengths[wavelength - 1];
        var field = SpotAnalysisEngine.DefinedFields(optic)[0];
        var reference = DiffractionEngine.WorkingFNumber(optic, field, wave, optic.RayAimingEnabled);
        var data = new FftPsfCrossSectionAnalysis(optic, 32, wavelengthNumber: wavelength).GenerateData();
        var points = Assert.Single(data.PlotSeries).Points;
        Assert.Equal(201, points.Count);
        Assert.InRange(Math.Abs(points[^1].X - boundary), 0, 5.1e-6);
        Assert.InRange(Math.Abs(points[96].Y - intensity), 0, 1e-5 + .002 * intensity);
        Assert.Equal(reference, Assert.IsType<double>(data.Values["WorkingFNumber"]), 10);
        var fast = DiffractionEngine.ComputeFftAxisProfiles(optic, field, wave, 32, 64, wave);
        Assert.Equal(points[^1].X, 32 * fast.Spacing, 10);
    }

    [Fact]
    public async Task OneMissingEdgeUsesTheOppositeFullZoneAngleOnlyForThePsfWindow()
    {
        var optic = await Example("Tilted systems & prisms/OAP using Chebyshev Polynomial surface.zmx", 1);
        var wave = optic.Wavelengths[0];
        var before = DiffractionEngine.WorkingFNumber(optic, (0, 0), wave, optic.RayAimingEnabled);
        // z = -r² / 2000 mm. The surface normal has slope r/1000 and
        // the reflection doubles its angular change across the available radius.
        var angle = 2 * (Math.Atan(60d / 1000) - Math.Atan((60d - 35.5) / 1000));
        var expected = 15 * wave.Micrometers / (2 * Math.Sin(angle));
        var result = new FftPsfCrossSectionAnalysis(optic, 32, wavelengthNumber: 1).GenerateData();
        Assert.InRange(Math.Abs(Assert.Single(result.PlotSeries).Points[^1].X - expected), 0, 1e-7);
        Assert.Equal(before, DiffractionEngine.WorkingFNumber(optic, (0, 0), wave, optic.RayAimingEnabled));
        Assert.Throws<InvalidOperationException>(() => DiffractionEngine.WorkingFNumbers(optic,
            (0, 0), wave, optic.RayAimingEnabled, strictFullPupil: true));
    }

    [Fact]
    public async Task CorrectWindowDoesNotAuthorizeAnUnresolvedPhase()
    {
        var optic = await Example("Tilted systems & prisms/Lens pivoted about a point.zmx", 1);
        using var scope = FftPupilSampling.RequireResolvedResults();
        var error = Assert.Throws<FftPupilSamplingException>(() =>
            new FftPsfCrossSectionAnalysis(optic, 32, wavelengthNumber: 2).GenerateData());
        Assert.Equal(FftPhaseSamplingStatus.UndersampledPhase, error.Diagnostics.Status);
    }

    private static async Task<Optic> Example(string relativePath, int configuration)
    {
        var path = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "src/OpticalSystemDesign.App/Assets/SequentialExamples", relativePath);
        return (await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(path)).Configurations[configuration - 1];
    }

    [Theory]
    [InlineData("X-对数", 1, false, 0)]
    [InlineData("Y-对数", 0, true, 0)]
    [InlineData("X-log", 0, false, 4)]
    [InlineData("Y-log", 1, true, 4)]
    public void DecibelsAreAppliedOnlyAfterLinearIrradianceInterpolation(
        string type, int wavelength, bool normalized, double range)
    {
        var optic = Optic.CreateCookeTriplet();
        AnalysisData Profile(string kind) => new FftPsfCrossSectionAnalysis(optic, 64,
            wavelengthNumber: wavelength, fieldNumber: 1, type: kind, normalize: normalized,
            graphScaleMicrometers: range).GenerateData();
        var linear = Profile(type[..2] + "线性");
        var logarithmic = Profile(type);
        Assert.Equal(AnalysisOutcome.Success, logarithmic.Outcome);
        Assert.Equal(type, logarithmic.Values["Type"]);
        Assert.Equal(type, logarithmic.Values["ProfileType"]);
        Assert.Equal(linear.Values["ProfileIdealPeak"], logarithmic.Values["ProfileIdealPeak"]);
        Assert.Equal(linear.Values["StrehlRatio"], logarithmic.Values["StrehlRatio"]);
        var source = Assert.Single(linear.PlotSeries);
        var actual = Assert.Single(logarithmic.PlotSeries);
        Assert.Equal(AnalysisAxisUnit.Dimensionless, source.YUnit);
        Assert.Equal(AnalysisAxisUnit.Decibel, actual.YUnit);
        Assert.Equal(AnalysisAxisQuantity.Irradiance, actual.YQuantity);
        Assert.Equal(source.XUnit, actual.XUnit);
        Assert.Equal(source.Points.Count, actual.Points.Count);
        Assert.True(actual.Points.Max(p => p.Y) > actual.Points.Min(p => p.Y));
        foreach (var (a, b) in source.Points.Zip(actual.Points))
        {
            Assert.Equal(a.X, b.X);
            Assert.Equal(10 * Math.Log10(Math.Max(1e-12, a.Y)), b.Y, 11);
        }
    }
}

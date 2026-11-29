using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class AfocalRelativeIlluminationTests
{
    private static Optic Cone()
    {
        var optic = new Optic();
        optic.Aperture.Value = 2;
        optic.Fields.Add(new FieldPoint { Y = 2 });
        optic.Wavelengths.Add(new Wavelength { Nanometers = 550 });
        optic.SurfaceGroup.Replace([
            new OpticalSurface { Label = "Object", Thickness = 10 },
            new OpticalSurface { IsStop = true, Thickness = 10, SemiDiameter = 1 },
            new OpticalSurface { Label = "Image" }
        ]);
        return optic;
    }

    [Theory]
    [InlineData(IlluminationSamplingKind.AdaptivePupil)]
    [InlineData(IlluminationSamplingKind.UniformImageCosine)]
    [InlineData(IlluminationSamplingKind.FiniteImageCosine)]
    public void AfocalApplicabilityIsIndependentOfQuadratureAndPolarization(IlluminationSamplingKind sampling)
    {
        var optic = Cone(); optic.ImageSpaceAfocal = true;
        foreach (var polarization in new[] { false, true })
        {
            var data = new RelativeIlluminationAnalysis(optic, fieldDensity: 2,
                sampling: sampling, usePolarization: polarization).GenerateData();
            Assert.Equal(AnalysisOutcome.NotApplicable, data.Outcome);
            Assert.Equal(IlluminationMetrics.RelativeIlluminationNotApplicableReason(optic), data.OutcomeReason);
            Assert.Empty(data.PlotSeries);
            Assert.False(data.Values.ContainsKey("RelativeIllumination"));
            Assert.False(data.Values.ContainsKey("EffectiveFNumbers"));
            var scalar = Assert.Throws<AnalysisDataUnavailableException>(() =>
                IlluminationMetrics.RelativeToAxis(optic, (0, 1), .55, sampling: sampling, usePolarization: polarization));
            Assert.Equal(data.OutcomeReason, scalar.Reason);
        }
    }

    [Fact]
    public void AngularDetectorWeightsPixelsWithTransmittedPower()
    {
        var optic = Cone();
        optic.ImageSpaceAfocal = true;
        double[,] pixels = { { 1, .5 }, { .25, .75 } };
        ImageSimulationEngine.ApplyRelativeIllumination(pixels, optic, optic.Wavelengths[0], .1, .1, 10, 0, 0);
        Assert.All(pixels.Cast<double>(), power => Assert.InRange(power, 0, 1));
        Assert.True(pixels.Cast<double>().Max() > 0);
    }

    [Fact]
    public void AngularDetectorChangesFieldCoverageAtFixedPitchWithoutResizingTheSource()
    {
        var optic = Cone();
        optic.ImageSpaceAfocal = true;
        var wave = optic.Wavelengths[0];
        var normal = ImageSimulationEngine.GenerateDistortionGrid(optic, wave, 31, 31, 5, 1,
            detectorPitch: .00005);
        var large = ImageSimulationEngine.GenerateDistortionGrid(optic, wave, 31, 31, 5, 1,
            detectorPitch: .00005, detectorWidth: 41, detectorHeight: 41);
        var coarse = ImageSimulationEngine.GenerateDistortionGrid(optic, wave, 31, 31, 5, 1,
            detectorPitch: .0001);
        Assert.Equal(normal[15, 20], large[20, 25]);
        Assert.Equal(normal[15, 25], coarse[15, 20]);
        Assert.True(Math.Abs(coarse[15, 20].X - coarse[15, 15].X) > 1e-5);
    }

    [Fact]
    public void RawProjectedAreaIsNotRenamedAsAfocalRelativeIllumination()
    {
        var optic = Cone();
        var focal = IlluminationMetrics.Evaluate(optic, (0, 0), .55);
        Assert.True(focal.ProjectedCosineArea > 0);
        Assert.Null(IlluminationMetrics.RelativeIlluminationNotApplicableReason(optic));
        optic.ImageSpaceAfocal = true;
        // This synthetic finite cone isolates the meaning of the raw integration
        // API; its finite geometry is not a physical afocal lens control.
        Assert.Equal(focal, IlluminationMetrics.Evaluate(optic, (0, 0), .55));
    }
}

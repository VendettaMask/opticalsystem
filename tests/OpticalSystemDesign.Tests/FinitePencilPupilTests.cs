using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Tests;

public sealed class FinitePencilPupilTests
{
    [Fact]
    public async Task MeasuredPupilAndWavefrontAgreeWithTheNativeReportAfterReopening()
    {
        var source = await LoadAxicon();
        foreach (var optic in new[] { source, Optic.FromSnapshot(source.ToSnapshot()) })
        {
            // #939 reports both quantities. An angular magnification of
            // -1.70581e9 is a vertex derivative, not the observed pupil.
            Assert.InRange(Math.Abs(optic.Paraxial.EstimateExitPupilDiameter() + 8.793474476022913e-8), 0, 1e-20);
            var measured = FinitePencilPupil.Measure(optic);
            Assert.True(measured.HasValue);
            Assert.Equal(-463.1391, measured.Value.Z, 4);
            Assert.Equal(143.1731, measured.Value.Diameter, 4);

            var map = new WavefrontAnalysis(optic, pupilSampling: 64, wavelengthNumber: 1, fieldNumber: 1,
                sampleProjectedExitPupil: true).GenerateData();
            Assert.Equal(3001, map.Series!.Points.Count);
            Assert.InRange(Math.Abs(Convert.ToDouble(map.Values["PeakToValleyWaves"]) - 11792.035845285433), 0, 1e-6);
            Assert.Equal(measured.Value.Diameter, Convert.ToDouble(map.Values["PupilDiameterMillimeters"]));
        }
    }

    [Fact]
    public async Task ChangingTheApexToASmoothHyperboloidKeepsTheVertexPupil()
    {
        var optic = await LoadAxicon();
        var surface = Assert.IsType<StandardGeometry>(optic.SurfaceGroup.Items[3].Geometry);
        surface.Radius = .1;
        optic.InvalidateRayTraceCache();
        Assert.Null(FinitePencilPupil.Measure(optic));
        Assert.Equal(optic.Paraxial.EstimateExitPupilLocation(), FinitePencilPupil.Distance(optic));
    }

    [Fact]
    public void GaussianUnderflowHasGeometricSupportButContributesNoOpticalPower()
    {
        var optic = Optic.CreateCookeTriplet();
        optic.Apodization = new ZemaxApodization(ZemaxApodizationType.Gaussian, 512);
        PupilSample[] points = [new(0, 0, 1), new(0, .9, 1)];
        var batch = WavefrontEngine.GenerateChiefRayBatch(optic, (0, 0), optic.Wavelengths[0],
            points, false, keepGeometricSupport: true);
        Assert.True(batch.Samples[0].Intensity > 0);
        Assert.Equal(0d, batch.Samples[1].LaunchIntensity);
        Assert.Equal(0d, batch.Samples[1].Intensity);
        Assert.NotNull(batch.Samples[1].ImageDirection);
    }

    private static async Task<Optic> LoadAxicon()
    {
        var root = new DirectoryInfo(Environment.CurrentDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "OpticalSystemDesign.slnx")))
            root = root.Parent;
        Assert.NotNull(root);
        var path = Path.Combine(root.FullName, "src/OpticalSystemDesign.App/Assets/SequentialExamples",
            "Miscellaneous/Axicon model.zmx");
        return (await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(path)).Configurations[0];
    }
}

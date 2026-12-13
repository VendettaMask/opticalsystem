using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class FinitePencilIlluminationTests
{
    [Theory]
    [InlineData(5, 3.633979335364326)]
    [InlineData(10, 3.470932608493867)]
    [InlineData(20, 3.3933173500555904)]
    [InlineData(40, 3.3551948391087656)]
    public async Task AxialOperandUsesTheObservedExitPupil(int density, double native)
    {
        var optic = await LoadAxicon();
        var measurement = IlluminationMetrics.Evaluate(optic, (0, 0), .55, density,
            sampling: IlluminationSamplingKind.FiniteImageCosine, includeScalarTransmission: false);
        Assert.InRange(Math.Abs(native - measurement.EffectiveFNumber), 0, 1e-9);
        Assert.Equal((2 * density + 1) * (2 * density + 1), measurement.IntegrationSamples);
    }

    [Fact]
    public async Task PlotResolvesTheDirectionalJumpWithoutChangingThePhysicalField()
    {
        var optic = await LoadAxicon();
        var fields = optic.Fields.ToArray();
        var data = new RelativeIlluminationAnalysis(optic, 20, 21, 1,
            sampling: IlluminationSamplingKind.FiniteImageCosine, includeScalarTransmission: false).GenerateData();
        Assert.Equal(0d, data.Values["MaxFieldDegrees"]);
        Assert.Equal(1d, data.Values["PhysicalAxisRelativeIllumination"]);
        Assert.Equal(1e-6, data.Values["PlotMaximumFieldDegrees"]);
        var points = Assert.Single(data.PlotSeries).Points;
        Assert.Equal(21, points.Count);
        Assert.Equal(0d, points[0].X);
        Assert.Equal(1e-6, points[^1].X);
        Assert.Equal(.9935457747333409, points[0].Y, 10);
        Assert.Equal(.99997599082989, points[1].Y, 10);
        Assert.Equal(1d, points[^1].Y);
        Assert.Equal(fields, optic.Fields.ToArray());
        var view = new WorkbenchRuntime(optic).BuildAnalysisView("Relative Illumination",
            new Dictionary<string, string> { ["RayDensity"] = "20", ["FieldDensity"] = "21" });
        Assert.Contains("曲线探测角范围", view.ReportText);
        Assert.Contains("物理轴上相对照度", view.ReportText);
        Assert.Contains("单侧探测角范围内的峰值", view.ReportText);
    }

    [Fact]
    public async Task ARequestedNonzeroFieldIsNeverExpanded()
    {
        var optic = await LoadAxicon();
        optic.Fields.Add(new() { Y = 2e-7 });
        var data = new RelativeIlluminationAnalysis(optic, 20, 3, 1,
            sampling: IlluminationSamplingKind.FiniteImageCosine, includeScalarTransmission: false).GenerateData();
        Assert.False(data.Values.ContainsKey("PlotMaximumFieldDegrees"));
        Assert.Equal(2e-7, Assert.Single(data.PlotSeries).Points[^1].X);
    }

    private static async Task<Optic> LoadAxicon()
    {
        var root = new DirectoryInfo(Environment.CurrentDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "OpticalSystemDesign.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var file = Path.Combine(root.FullName, "src/OpticalSystemDesign.App/Assets/SequentialExamples",
            "Miscellaneous/Axicon model.zmx");
        return (await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(file)).Configurations[0];
    }
}

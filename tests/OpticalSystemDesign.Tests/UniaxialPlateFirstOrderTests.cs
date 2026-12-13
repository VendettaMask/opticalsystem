using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class UniaxialPlateFirstOrderTests
{
    private const string ProbeFocal = "WalkOffProbeFocalLengthMillimeters";

    // Independent EFFL and GetFirstOrderData controls in seq/geometry/plate-native.json.
    [Theory]
    [InlineData(0, 20, 100)]
    [InlineData(1, 20, -0.036662647018213756)]
    [InlineData(1, 8, -0.014661833557515349)]
    [InlineData(1, 27, -0.049500925396930746)]
    public async Task OneSidedRayRetainsWalkOffAndLeavesCenteredPowerUnchanged(int branch, double diameter, double native)
    {
        var optic = await Load(branch);
        optic.Aperture.Value = diameter;
        var values = new FirstOrderAnalysis(optic).GenerateData().Values;
        double Number(string key) => Assert.IsType<double>(values[key]);
        Assert.Equal(100, Number("EffectiveFocalLength"), 12);
        Assert.Equal(100 / diameter, Number("FNumber"), 12);
        Assert.Equal(.01, Number("OpticalPowerInverseMillimeters"), 12);
        Assert.Equal(false, values["IncludesChiefRayWalkOff"]);
        var h = Number("WalkOffProbeHeightMillimeters");
        var u = Number("WalkOffProbeSlopeY");
        Assert.Equal(diameter * 1e-4, h);
        Assert.Equal(-h / u, Number(ProbeFocal));
        Assert.Equal(100, -h / (u - Number("WalkOffProbeChiefSlopeY")), 9);
        Assert.InRange(Math.Abs(native - Number(ProbeFocal)), 0, 1e-12);
        Assert.InRange(Math.Abs(Math.Abs(native) / diameter - Number("WalkOffProbeFNumber")), 0, 1e-13);
        var reopened = new FirstOrderAnalysis(Optic.FromSnapshot(optic.ToSnapshot())).GenerateData().Values;
        foreach (var (key, value) in values) Assert.Equal(value, reopened[key]);
    }

    [Fact]
    public async Task BlockedProbeAndTiltedPlateOmitTheWholeDiagnostic()
    {
        var optic = await Load(1);
        var stop = optic.SurfaceGroup.Items[1];
        var aperture = stop.PhysicalAperture;
        stop.PhysicalAperture = new CircularAperture(.001);
        CheckAbsent();
        stop.PhysicalAperture = aperture;
        Assert.True(new FirstOrderAnalysis(optic).GenerateData().Values.ContainsKey(ProbeFocal));
        var exit = optic.SurfaceGroup.Items[3];
        exit.CoordinateSystem = exit.CoordinateSystem with { RotationXDegrees = 2 };
        CheckAbsent();

        void CheckAbsent()
        {
            var data = new FirstOrderAnalysis(optic).GenerateData();
            Assert.Equal(100d, data.Values["EffectiveFocalLength"]);
            Assert.DoesNotContain(data.Values.Keys, key => key.StartsWith("WalkOffProbe", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ReportSeparatesCenteredAndOneSidedMeasurements()
    {
        var view = new WorkbenchRuntime(await Load(1)).BuildAnalysisView("First Order");
        Assert.Contains(view.Rows, row => row.Metric == "居中近轴有效焦距 (mm)" && row.Value == "100");
        Assert.Contains(view.Rows, row => row.Metric.Contains("平板单边焦距") && row.Value.StartsWith("-0.036662647"));
        Assert.Contains("平板单边 F 数", view.ReportText);
        Assert.Contains("含走离", view.ReportText);
        Assert.Contains("居中近轴量包含主光线走离：否", view.ReportText);
        Assert.DoesNotContain("WalkOffProbe", view.ReportText);
    }

    private static async Task<Optic> Load(int branch)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "reference-closure", "crystal-cube.zmx");
        return (await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(path)).Configurations[branch];
    }
}

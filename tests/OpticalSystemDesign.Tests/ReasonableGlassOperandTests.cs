using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class ReasonableGlassOperandTests
{
    [Theory]
    [InlineData(0, 0, 0, .03)]
    [InlineData(4, .01, 25, .2040220576)]
    public void SelectedCatalogCoordinatesUseTheDocumentedWeightedEuclideanDistance(double wn, double wa, double wp, double expected)
    {
        var optic = Create();
        var row = Row(); row.ZemaxDataParameters = [wn, wa, wp, 0];
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.Equal(expected, result.Value, 9);
        Assert.Equal(2 * Math.Pow(expected - .005, 2), result.Contribution, 9);
        row.Target = 1;
        Assert.Equal(1, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Value);
        // New evaluation reads the actual edited model and catalog selection.
        ModelGlassParameters.Write(optic, optic.SurfaceGroup.Items[1], "nd", 1.65);
        Assert.NotEqual(result.Value, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row()])).Value);
        optic.Materials.SetPreferredGlassCatalogs(["NO_SUCH_RGLA_CATALOG"]);
        Assert.Contains("catalog", Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row()])).Error);
    }

    [Fact]
    public void RealBundledGlassUsesItsActualNominalAndPartialDispersionData()
    {
        var optic = Optic.CreateCookeTriplet(); optic.Materials.SetPreferredGlassCatalogs(["SCHOTT"]);
        var map = ReasonableGlassMetrics.CatalogCoordinates(optic.Materials);
        var bk7 = Assert.Single(map, value => value.Name.EndsWith(":N-BK7", StringComparison.Ordinal));
        Assert.InRange(bk7.Nd, 1.5167, 1.5169); Assert.InRange(bk7.Vd, 64.1, 64.3);
        var model = new ModelGlassMaterial("Matching descriptors", bk7.Nd, bk7.Vd, bk7.DPgF);
        Assert.Equal(0, ReasonableGlassMetrics.NearestDistance(model, map));
        Assert.All(map, value => Assert.StartsWith("SCHOTT:", value.Name));
    }

    [Fact]
    public void InvalidRangesMaterialsAndWeightsAreExplicitErrors()
    {
        var optic = Create();
        var range = Row(); range.ZemaxIntegerParameters[1] = 2;
        var weight = Row(); weight.ZemaxDataParameters[1] = -1;
        foreach (var row in new[] { range, weight }) Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        optic.SurfaceGroup.Items[1].MaterialAfter = new AirMaterial();
        Assert.Contains("model", Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row()])).Error);
    }

    [Fact]
    public void FormalDampedLeastSquaresOptimizesActualModelGlassCoordinates()
    {
        var optic = Create(); optic.SurfaceGroup.Items[1].MaterialAfter = new ModelGlassMaterial("Design", 1.62, 50, .01, varyNd: true);
        var row = Row(); row.Target = 0; optic.MeritFunctionOperands.Add(row);
        var runtime = new WorkbenchRuntime(optic);
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 40);
        Assert.True(result.FinalMerit < result.InitialMerit);
        Assert.InRange(result.FinalMerit, 0, 1e-7);
        Assert.Equal(1.6, ((ModelGlassMaterial)runtime.CurrentOptic.SurfaceGroup.Items[1].MaterialAfter).Nd, 5);
    }

    [Fact]
    public async Task NativeProjectAndEditorPreserveTheLocalContract()
    {
        var optic = Create(); optic.MeritFunctionOperands.Add(Row());
        var path = Path.Combine(Path.GetTempPath(), $"glass-merit-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var row = Assert.Single(restored.MeritFunctionOperands); Assert.False(row.CompatibilityOnly);
            var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(restored, [row])); Assert.Equal(.03, result.Value, 10);
            using var app = WorkbenchApplication.Create("cooke");
            Assert.Equal(6, Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == "RGLA").Parameters!.Count);
            var imported = OpticalFormatCatalog.Import("""
                MODE SEQ
                ENPD 2
                WAVM 1 .55 1
                SURF 0
                  DISZ 20
                SURF 1
                  STOP
                  DISZ 20
                SURF 2
                  DISZ 0
                RGLA 1 1 0 0 0 0 .005 2 0 0
                """, ".zmx");
            Assert.True(Assert.Single(Optic.FromSnapshot(imported.ToSnapshot()).MeritFunctionOperands).CompatibilityOnly);
        }
        finally { File.Delete(path); }
    }

    private static Optic Create()
    {
        const string catalog = "RGLA_ANALYTICAL_TEST";
        ExternalGlassCatalogDatabase.Register(new()
        {
            CatalogName = catalog,
            Glasses = [new() { Name = "A", ReferenceIndexD = 1.6, ReferenceAbbeNumber = 50,
                RelativePartialDispersionDeviation = .01, DispersionFormulaNumber = 1,
                DispersionCoefficients = [2.56, 0, 0, 0, 0, 0], MinimumWavelengthMicrometers = .3, MaximumWavelengthMicrometers = 2 },
                new() { Name = "B", ReferenceIndexD = 1.8, ReferenceAbbeNumber = 30,
                    RelativePartialDispersionDeviation = -.02, DispersionFormulaNumber = 1,
                    DispersionCoefficients = [3.24, 0, 0, 0, 0, 0], MinimumWavelengthMicrometers = .3, MaximumWavelengthMicrometers = 2 }]
        });
        var optic = Optic.CreateCookeTriplet(); optic.Materials.SetPreferredGlassCatalogs([catalog]);
        optic.SurfaceGroup.Items[1].MaterialAfter = new ModelGlassMaterial("Design", 1.62, 52, .011);
        return optic;
    }
    private static MeritOperandDefinition Row() => new()
    { Type = "RGLA", Target = .005, Weight = 2, ZemaxIntegerParameters = [1, 1], ZemaxDataParameters = [0, 0, 0, 0] };
}

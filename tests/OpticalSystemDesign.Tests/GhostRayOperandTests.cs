using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class GhostRayOperandTests
{
    [Theory]
    [InlineData("GPRT", .00147456)]
    [InlineData("GPRX", .3)]
    [InlineData("GPRY", -.4)]
    public void ParallelPlateGhostHasAnalyticalCoordinatesAndFresnelPower(string code, double expected)
    {
        var optic = Plate(); var row = Row(code);
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.Equal(expected, result.Value, 10);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(3, 6.647777092828614)]
    [InlineData(-5, 6.647777092828614)]
    public void IncidenceCanAddressTheOriginalFinalLegOrAnExplicitGhostSurface(int target, double expected)
    {
        var row = Row("GAOI"); row.ZemaxDataParameters = [target, 0, 0, 1, 0, 0];
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(Plate(), [row]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.Equal(expected, result.Value, 8);
    }

    [Fact]
    public void RealGhostRayTraversesTheGlassThreeTimesAndLeavesThePrescriptionUntouched()
    {
        var optic = Plate(); var row = Row("GPRY"); row.ZemaxDataParameters = [0, 1, 0, 0];
        var options = new System.Text.Json.JsonSerializerOptions
        { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
        var original = System.Text.Json.JsonSerializer.Serialize(optic.ToSnapshot(), options);
        var expected = 30 * Math.Tan(10 * Math.PI / 180)
            + 15 * Math.Tan(Math.Asin(Math.Sin(10 * Math.PI / 180) / 1.5));
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.Equal(expected, result.Value, 9);
        Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(optic.ToSnapshot(), options));
    }

    [Fact]
    public void ParaxialGhostUsesTheReflectedMatrixAndDiffersFromTheFiniteAngleRay()
    {
        var optic = Plate(); var row = Row("GPSY"); row.ZemaxDataParameters = [0, 1, 0, 0];
        var paraxial = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(paraxial.Error), paraxial.Error);
        Assert.Equal(40 * Math.Tan(10 * Math.PI / 180), paraxial.Value, 10);
        row.Type = "GPRY";
        var real = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(real.Error), real.Error);
        Assert.True(Math.Abs(real.Value - paraxial.Value) > .001);
    }

    [Theory]
    [InlineData(0, .025)]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public void PlaneGhostPupilHasTheAnalyticalVirtualPositionAndActivePupilMagnification(int mode, double expected)
    {
        var optic = Plate(); var row = new MeritOperandDefinition
        {
            Type = "GPIM",
            ZemaxIntegerParameters = [3, 2],
            ZemaxDataParameters = [mode, 0, 0, 0]
        };
        var exact = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(exact.Error), exact.Error); Assert.Equal(expected, exact.Value, 12);
        row.ZemaxIntegerParameters = [-1, -1];
        Assert.Equal(exact.Value, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Value, 12);
    }

    [Fact]
    public void PoweredGhostMatchesTheIndependentRationalRayMatrix()
    {
        var optic = Plate(); optic.SurfaceGroup.Items[2].Radius = 50; optic.SurfaceGroup.Items[3].Radius = -50;
        // Air -> glass(1.5), two physical reflections and glass -> air:
        // A=-3667/1875, B=-598/125, C=-1088/9375, D=-497/625.
        var expected = new[] { 497d / 2990, 1088d / 18335, 625d / 497 };
        for (var mode = 0; mode < 3; mode++)
        {
            var row = new MeritOperandDefinition { Type = "GPIM", ZemaxIntegerParameters = [3, 2], ZemaxDataParameters = [mode, 0, 0, 0] };
            var value = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
            Assert.True(string.IsNullOrEmpty(value.Error), value.Error); Assert.Equal(expected[mode], value.Value, 10);
        }
    }

    [Fact]
    public void InvalidBounceOrderAndVignettedPathsNeverReturnADirectRay()
    {
        var optic = Plate(); var row = Row("GPRX"); row.ZemaxIntegerParameters = [2, 3];
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        row = Row("GPRX"); optic.SurfaceGroup.Items[3].PhysicalAperture = new OpticalSystemDesign.Core.Apertures.CircularAperture(.01);
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
    }

    [Theory]
    [InlineData("GPRT")]
    [InlineData("GPRX")]
    [InlineData("GPRY")]
    [InlineData("GAOI")]
    [InlineData("GPSX")]
    [InlineData("GPSY")]
    public async Task ProjectAndEditorKeepThePhysicalGhostParameters(string code)
    {
        var optic = Plate(); var row = Row(code);
        if (code == "GAOI") row.ZemaxDataParameters = [0, 0, 0, 0, .3, -.4];
        optic.MeritFunctionOperands.Add(row);
        var path = Path.Combine(Path.GetTempPath(), $"ghost-ray-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var saved = Assert.Single(restored.MeritFunctionOperands);
            Assert.False(saved.CompatibilityOnly);
            Assert.Equal(row.ZemaxDataParameters, saved.ZemaxDataParameters);
            Assert.Equal(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Value,
                Assert.Single(MeritFunctionCatalog.EvaluateAll(restored, [saved])).Value, 10);
            using var app = WorkbenchApplication.Create("cooke");
            var type = Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == code);
            Assert.False(type.CompatibilityOnly); Assert.Equal(code == "GAOI" ? 8 : 6, type.Parameters!.Count);
        }
        finally { File.Delete(path); }
    }

    private static MeritOperandDefinition Row(string code) => new()
    { Type = code, ZemaxIntegerParameters = [3, 2], ZemaxDataParameters = [0, 0, .3, -.4] };

    [Fact]
    public void CoatedGhostReversesBothFilmOrderAndExteriorMediaOnTheReturnLeg()
    {
        var optic = Plate();
        optic.SurfaceGroup.Items[2].CoatingModel = new CoherentMultilayerCoating([
            new(new ConstantIndexMaterial("Film one", 1.3), 550 / (4 * 1.3)),
            new(new ConstantIndexMaterial("Film two", 2), 550d / (4 * 2))]);
        var reflection = Math.Pow((4 - 1.5 * 1.3 * 1.3) / (4 + 1.5 * 1.3 * 1.3), 2);
        var expected = (1 - reflection) * .96 * reflection * .04;
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row("GPRT")]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.Equal(expected, result.Value, 10);
    }

    private static Optic Plate()
    {
        var optic = new Optic(); optic.Aperture.Value = 2;
        optic.Fields.Add(new() { Y = 10 }); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.ImportLegacySurfaces([new() { Thickness = double.PositiveInfinity },
            new() { Thickness = 10, SemiDiameter = 50, IsStop = true },
            new() { Thickness = 5, SemiDiameter = 50 }, new() { Thickness = 20, SemiDiameter = 50 },
            new() { Thickness = 0, SemiDiameter = 50 }]);
        optic.SurfaceGroup.Items[2].MaterialAfter = new ConstantIndexMaterial("Plate", 1.5);
        optic.SurfaceGroup.Items[3].MaterialBefore = new ConstantIndexMaterial("Plate", 1.5);
        return optic;
    }
}

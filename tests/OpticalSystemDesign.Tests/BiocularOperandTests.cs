using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class BiocularOperandTests
{
    [Theory]
    [InlineData("BIOC", -.25, 0)]
    [InlineData("BIOD", 0, .5)]
    public void ActualRightChiefRayIsMatchedToTheLeftImagePoint(string code, double x, double y)
    {
        var left = Eye(0, 0); var right = Eye(x, y);
        var row = Row(code);
        var value = Assert.Single(MeritFunctionCatalog.EvaluateAll(new MeritConfigurationContext([left, right]), [row]));
        Assert.True(string.IsNullOrEmpty(value.Error), value.Error);
        var expected = Math.Atan((code == "BIOC" ? -x : y) / 20) * 1000;
        Assert.Equal(expected, value.Value, 7);
        Assert.Equal(2 * Math.Pow(expected - .1, 2), value.Contribution, 6);
    }

    [Fact]
    public void DirectionCosinesAndAnglesDescribeTheSameFieldAndDoNotMutateTheConfigurations()
    {
        var left = Eye(0, 0); var right = Eye(.2, -.3);
        var options = new System.Text.Json.JsonSerializerOptions
        { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
        var leftBefore = System.Text.Json.JsonSerializer.Serialize(left.ToSnapshot(), options);
        var rightBefore = System.Text.Json.JsonSerializer.Serialize(right.ToSnapshot(), options);
        var angle = Row("BIOC"); angle.ZemaxDataParameters[2] = 5;
        var cosine = angle.Clone(); cosine.ZemaxDataParameters[1] = 1;
        cosine.ZemaxDataParameters[2] = Math.Sin(5 * Math.PI / 180);
        var context = new MeritConfigurationContext([left, right]);
        var values = MeritFunctionCatalog.EvaluateAll(context, [angle, cosine]);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        Assert.Equal(values[0].Value, values[1].Value, 9);
        Assert.Equal(leftBefore, System.Text.Json.JsonSerializer.Serialize(left.ToSnapshot(), options));
        Assert.Equal(rightBefore, System.Text.Json.JsonSerializer.Serialize(right.ToSnapshot(), options));
    }

    [Fact]
    public void MissingConfigurationInvalidCosinesAndBlockedRaysAreErrors()
    {
        var left = Eye(0, 0); var right = Eye(0, 0); var row = Row("BIOC");
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(left, [row])).Error));
        row.ZemaxDataParameters[1] = 1; row.ZemaxDataParameters[2] = 1;
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(new MeritConfigurationContext([left, right]), [row])).Error));
        row = Row("BIOC"); right.SurfaceGroup.Items[^1].PhysicalAperture = new OpticalSystemDesign.Core.Apertures.CircularAperture(.01);
        row.ZemaxDataParameters[2] = 20;
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(new MeritConfigurationContext([left, right]), [row])).Error));
    }

    [Theory]
    [InlineData("BIOC")]
    [InlineData("BIOD")]
    public async Task NativeProjectPreservesTheCrossConfigurationEvaluation(string code)
    {
        var optics = new[] { Eye(0, 0), Eye(.2, -.1) };
        optics[0].MeritFunctionOperands.Add(Row(code));
        var path = Path.Combine(Path.GetTempPath(), $"biocular-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new(optics, 0), path);
            var restored = await StarOptProjectStore.LoadAsync(path);
            var row = Assert.Single(restored.Configurations[0].MeritFunctionOperands);
            var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(new MeritConfigurationContext(restored.Configurations), [row]));
            Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
            Assert.False(row.CompatibilityOnly);
            using var app = WorkbenchApplication.Create("cooke");
            var type = Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == code);
            Assert.False(type.CompatibilityOnly); Assert.Equal(6, type.Parameters!.Count);
        }
        finally { File.Delete(path); }
    }

    private static MeritOperandDefinition Row(string code) => new()
    { Type = code, Target = .1, Weight = 2, ZemaxIntegerParameters = [1, 2], ZemaxDataParameters = [1, 0, 0, 0] };

    [Fact]
    public void OrderedIntermediateImageStateIsUsedForTheCurrentEyeOnly()
    {
        var left = Eye(.2, 0); var right = Eye(0, 0);
        var values = MeritFunctionCatalog.EvaluateAll(new MeritConfigurationContext([left, right]),
            [Row("BIOC"), new() { Type = "IMSF", ZemaxIntegerParameters = [1, 0] }, Row("BIOC")]);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        Assert.InRange(values[0].Value, 9.99, 10);
        Assert.InRange(Math.Abs(values[2].Value), 0, 1e-8);
        Assert.Equal(3, left.SurfaceGroup.Items.Count); Assert.Equal(3, right.SurfaceGroup.Items.Count);
    }

    private static Optic Eye(double imageX, double imageY)
    {
        var optic = new Optic(); optic.Aperture.Value = 2; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.ImportLegacySurfaces([new() { Thickness = double.PositiveInfinity },
            new() { Thickness = 20, IsStop = true, SemiDiameter = 50 }, new() { Thickness = 0, SemiDiameter = 50 }]);
        var image = optic.SurfaceGroup.Items[^1];
        image.CoordinateSystem = new CoordinateSystem(new(imageX, imageY, image.CoordinateSystem.Origin.Z));
        return optic;
    }
}

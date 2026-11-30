using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class SkewGaussianBeamOperandTests
{
    public static TheoryData<string> Codes => new("GBSD", "GBSP", "GBSR", "GBSS", "GBSW");

    [Theory]
    [MemberData(nameof(Codes))]
    public void OffAxisFreeSpaceUsesTheRealChiefRayPathLength(string code)
    {
        var optic = Space(10);
        var distance = 20 / Math.Cos(10 * Math.PI / 180) + 10;
        var zr = Math.PI * .2 * .2 / .00055;
        var expected = code switch
        {
            "GBSD" => .2 / zr,
            "GBSP" => distance,
            "GBSR" => distance + zr * zr / distance,
            "GBSS" => .2 * Math.Sqrt(1 + distance * distance / (zr * zr)),
            _ => .2
        };
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row(code)]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.InRange(Math.Abs(result.Value - expected), 0, 2e-5 * Math.Max(1, Math.Abs(expected)));
        Assert.Equal(2 * Math.Pow(result.Value - .1, 2), result.Contribution, 12);
    }

    [Theory]
    [InlineData(.2)]
    [InlineData(-.2)]
    public void ObliquePlaneRefractionHasThePhysicalTangentialAndSagittalBeamSizes(double signedWaist)
    {
        var optic = Space(15);
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("Glass", 1.5);
        optic.SurfaceGroup.Renumber();
        var row = Row("GBSW"); row.ZemaxIntegerParameters[1] = 1;
        row.ZemaxDataParameters[2] = 0; row.ZemaxDataParameters[3] = signedWaist;
        var theta = 15 * Math.PI / 180;
        var ratio = Math.Cos(Math.Asin(Math.Sin(theta) / 1.5)) / Math.Cos(theta);
        var expected = .2 * (signedWaist > 0 ? ratio : 1);
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.Equal(expected, result.Value, 7);
    }

    [Fact]
    public void BothAxesAgreeWithTheSharedParaxialMatrixOnlyInItsPhysicalOnAxisLimit()
    {
        var optic = Optic.CreateCookeTriplet();
        foreach (var field in optic.Fields) { field.X = field.Y = 0; }
        var primary = optic.Wavelengths.ToList().FindIndex(w => w.IsPrimary) + 1;
        var expected = optic.Paraxial.GaussianBeam(2, optic.Wavelengths[primary - 1].Micrometers, .2, -10);
        foreach (var waist in new[] { .2, -.2 })
        {
            var actual = SkewGaussianBeamMetrics.Compute(optic, 1, 2, primary, 1, -10, waist);
            Assert.InRange(Math.Abs(expected.Size - actual.Size), 0, 2e-7);
            Assert.InRange(Math.Abs(expected.WaistToSurface - actual.WaistToSurface), 0, 2e-5);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    public void InvalidSurfaceWaveFieldAndWaistFail(int parameter, int value)
    {
        var row = Row("GBSS");
        if (parameter == 0) row.ZemaxIntegerParameters[0] = value + 2;
        else if (parameter == 1) row.ZemaxDataParameters[0] = value;
        else if (parameter == 2) row.ZemaxDataParameters[1] = value;
        else row.ZemaxDataParameters[3] = value;
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(Space(0), [row])).Error));
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task NativeProjectAndEditorPreserveTheSixTypedParameters(string code)
    {
        var optic = Space(10); var row = Row(code); optic.MeritFunctionOperands.Add(row);
        var path = Path.Combine(Path.GetTempPath(), $"skew-gaussian-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var saved = Assert.Single(restored.MeritFunctionOperands);
            Assert.False(saved.CompatibilityOnly);
            Assert.Equal(row.ZemaxIntegerParameters, saved.ZemaxIntegerParameters);
            Assert.Equal(row.ZemaxDataParameters, saved.ZemaxDataParameters);
            Assert.Equal(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Value,
                Assert.Single(MeritFunctionCatalog.EvaluateAll(restored, [saved])).Value, 10);
            using var app = WorkbenchApplication.Create("cooke");
            var type = Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == code);
            Assert.False(type.CompatibilityOnly);
            Assert.Equal(6, type.Parameters!.Count);
            Assert.Equal("EndSurface", type.Parameters[1].ValueKind);
        }
        finally { File.Delete(path); }
    }

    private static MeritOperandDefinition Row(string code) => new()
    { Type = code, Weight = 2, Target = .1, ZemaxIntegerParameters = [1, 2], ZemaxDataParameters = [1, 1, -10, .2] };

    private static Optic Space(double angle)
    {
        var optic = new Optic(); optic.Aperture.Value = 2;
        optic.Fields.Add(new FieldPoint { Y = angle }); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.ImportLegacySurfaces([new() { Thickness = 100, SemiDiameter = 50 },
            new() { Thickness = 20, SemiDiameter = 50, IsStop = true }, new() { Thickness = 0, SemiDiameter = 50 }]);
        return optic;
    }
}

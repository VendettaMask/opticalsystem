using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class RealPowerOperandTests
{
    [Theory]
    [InlineData("POWF", false)]
    [InlineData("POWF", true)]
    [InlineData("POWP", false)]
    [InlineData("POWP", true)]
    public void DirectionalPowerDisentanglesActualFiniteOrInfiniteObjectVergence(string code, bool finite)
    {
        var optic = ThinLens(finite);
        var rows = new[] { 4, 5, 6, 7, 13, 14, 15, 16 }.Select(data => Row(code, data)).ToArray();
        var values = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        var expected = new[] { 30d, 20, 30, 20, 100d / 3, 50, 100d / 3, 50 };
        for (var index = 0; index < values.Count; index++) Assert.Equal(expected[index], values[index].Value, 6);
        Assert.Equal(2 * Math.Pow(values[0].Value - .25, 2), values[0].Contribution, 6);
    }

    [Fact]
    public void OffAxisRealAngularResponseIsNotTheParaxialPower()
    {
        var optic = ThinLens(false); optic.Fields[0].Y = 10;
        var rows = new[] { Row("POWF", 4), Row("POWF", 5) };
        foreach (var row in rows) row.ZemaxDataParameters[2] = 1;
        var values = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        Assert.Equal(30 * Math.Cos(Math.PI / 18), values[0].Value, 5);
        Assert.Equal(20 * Math.Cos(Math.PI / 18), values[1].Value, 5);
    }

    [Fact]
    public void PupilPowerUsesItsActualReferenceRayAndNotTheChiefRayResult()
    {
        var optic = ThinLens(false); var row = Row("POWP", 6); row.ZemaxDataParameters[4] = .5;
        var y = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(y.Error), y.Error);
        Assert.Equal(30 / (1 + Math.Pow(.03 * .5, 2)), y.Value, 6);
        row.ZemaxDataParameters[0] = 7;
        var x = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.Equal(20 / Math.Sqrt(1 + Math.Pow(.03 * .5, 2)), x.Value, 6);
    }

    [Fact]
    public void DiagonalFieldThroughRotatedAstigmaticLensRetainsTheCrossAxisPower()
    {
        var optic = ThinLens(false); optic.Fields[0].X = optic.Fields[0].Y = .001;
        var lens = optic.SurfaceGroup.Items[1]; lens.CoordinateSystem = new CoordinateSystem(lens.CoordinateSystem.Origin, 0, 0, 45);
        var rows = new[] { 4, 5, 6, 7 }.Select(data => Row("POWF", data)).ToArray();
        foreach (var row in rows) row.ZemaxDataParameters[1] = row.ZemaxDataParameters[2] = 1 / Math.Sqrt(2);
        var values = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        var expected = new[] { 20, 30, 25, 25 };
        for (var index = 0; index < values.Count; index++) Assert.InRange(Math.Abs(values[index].Value - expected[index]), 0, 2e-5);
    }

    [Fact]
    public void ThickSystemReturnsEffectiveRatherThanBackFocalLengthAndReevaluatesMaterialChanges()
    {
        var optic = ThickLens(1.5); var row = Row("POWF", 16); row.ZemaxIntegerParameters[0] = 2;
        var value = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(value.Error), value.Error); Assert.Equal(1 / (.02 - 1d / 3000), value.Value, 5);
        row.ZemaxIntegerParameters[0] = 0;
        Assert.Equal(value.Value, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Value, 6);
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("Changed", 2);
        optic.SurfaceGroup.SynchronizeFollowingMedia(1); optic.InvalidateRayTraceCache();
        Assert.Equal(1 / .039, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Value, 5);
        optic.LensLengthUnit = LensLengthUnit.Inch;
        Assert.Equal(1 / .039 / 25.4, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Value, 6);
    }

    [Fact]
    public void NewPowerDrivesFormalDampedLeastSquaresOnTheActualSurfaceRadius()
    {
        var optic = ThickLens(1.5); optic.SurfaceGroup.Items[1].RadiusVariable = true;
        var row = Row("POWF", 7); row.ZemaxIntegerParameters[0] = 2; row.Target = 25;
        optic.MeritFunctionOperands.Add(row); var runtime = new WorkbenchRuntime(optic);
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 40);
        Assert.True(result.FinalMerit < result.InitialMerit); Assert.InRange(result.FinalMerit, 0, 1e-7);
        Assert.Equal(290d / 9, runtime.CurrentOptic.SurfaceGroup.Items[1].Radius, 4);
    }

    [Fact]
    public void UnverifiedAggregatesBadReferencesAndDegeneratePowerAreExplicitErrors()
    {
        var optic = ThinLens(false); var aggregate = Row("POWF", 0); var badWave = Row("POWF", 4);
        badWave.ZemaxIntegerParameters[1] = 99;
        var edge = Row("POWP", 4); edge.ZemaxDataParameters[3] = 1;
        foreach (var row in new[] { aggregate, badWave, edge }) Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        optic.SurfaceGroup.Items[1].InteractionModel = new ParaxialLensInteractionModel(0, 0);
        var power = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row("POWF", 4)])); Assert.InRange(Math.Abs(power.Value), 0, 1e-8);
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row("POWF", 13)])).Error));
        optic.SurfaceGroup.Items[^1].MaterialAfter = new ConstantIndexMaterial("Output glass", 1.5);
        Assert.Throws<NotSupportedException>(() => RealRayPowerMetrics.Compute(optic, 0, 1, 0, 0, 0, 0));
    }

    [Theory]
    [InlineData("POWF", 6)]
    [InlineData("POWP", 8)]
    public async Task NativeProjectAndEditorPreserveTypedColumnsWhileUnverifiedSourceStaysReadOnly(string code, int slots)
    {
        var optic = ThinLens(false); optic.MeritFunctionOperands.Add(Row(code, 6));
        var path = Path.Combine(Path.GetTempPath(), $"real-power-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var copy = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var row = Assert.Single(copy.MeritFunctionOperands); Assert.False(row.CompatibilityOnly);
            Assert.Equal(30, Assert.Single(MeritFunctionCatalog.EvaluateAll(copy, [row])).Value, 6);
            Assert.Contains("STAROPT", Assert.Throws<NotSupportedException>(() => OpticalFormatCatalog.Export(copy, ".zmx")).Message);
            using var app = WorkbenchApplication.Create("cooke");
            var type = Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == code);
            Assert.False(type.CompatibilityOnly); Assert.Equal(slots, type.Parameters!.Count);
            var imported = OpticalFormatCatalog.Import($"MODE SEQ\nENPD 2\nWAVM 1 .55 1\nSURF 0\n DISZ INFINITY\nSURF 1\n STOP\n DISZ 20\nSURF 2\n DISZ 0\n{code} 0 1 4 0 0 0 .25 2 0 0\n", ".zmx");
            Assert.True(Assert.Single(Optic.FromSnapshot(imported.ToSnapshot()).MeritFunctionOperands).CompatibilityOnly);
        }
        finally { File.Delete(path); }
    }

    private static MeritOperandDefinition Row(string code, int data) => new()
    { Type = code, Target = .25, Weight = 2, ZemaxIntegerParameters = [0, 1], ZemaxDataParameters = code == "POWP" ? [data, 0, 0, 0, 0, 0] : [data, 0, 0, 0] };
    private static Optic ThinLens(bool finite)
    {
        var optic = new Optic(); optic.Aperture.Value = 2; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = finite ? 100 : double.PositiveInfinity },
            new() { IsStop = true, SemiDiameter = 10, Thickness = 5, InteractionModel = new ParaxialLensInteractionModel(.02, .03) },
            new() { SemiDiameter = 100 }]); return optic;
    }
    private static Optic ThickLens(double index)
    {
        var optic = new Optic(); optic.Aperture.Value = 2; optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = double.PositiveInfinity },
            new() { Radius = 50, IsStop = true, SemiDiameter = 5, Thickness = 5, MaterialAfter = new ConstantIndexMaterial("Lens", index) },
            new() { Radius = -50, SemiDiameter = 5, Thickness = 50 }, new() { SemiDiameter = 100 }]);
        optic.SurfaceGroup.SynchronizeFollowingMedia(1); return optic;
    }
}

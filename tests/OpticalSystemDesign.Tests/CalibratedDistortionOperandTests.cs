using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class CalibratedDistortionOperandTests
{
    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(50)]
    public void CompleteRealChiefFanMatchesTheAnalyticalTangentProjection(double degrees)
    {
        var optic = Projection(degrees);
        var values = MeritFunctionCatalog.EvaluateAll(optic, [Row(0), Row(1)]);
        Assert.All(values, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        var angle = degrees * Math.PI / 180;
        var ratio = Math.Tan(angle) / angle;
        var scale = 10 * (1 + ratio);
        var percent = 100 * (ratio - 1) / (ratio + 1);
        var interior = Math.Acos(Math.Sqrt(20 / scale));
        var absolute = Math.Max(Math.Abs(20 * Math.Tan(angle) - scale * angle), Math.Abs(20 * Math.Tan(interior) - scale * interior));
        Assert.Equal(percent, values[0].Value, 7); Assert.Equal(absolute, values[1].Value, 7);
        Assert.Equal(2 * Math.Pow(percent - .25, 2), values[0].Contribution, 7);
        // Calibration is a property of the full fan, independent of discrete intermediate editor fields.
        optic.Fields.Add(new() { Y = .7 * degrees });
        Assert.Equal(values[0].Value, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row(0)])).Value);
        optic.SurfaceGroup.Items[1].Thickness = 40; optic.SurfaceGroup.Renumber();
        var changed = MeritFunctionCatalog.EvaluateAll(optic, [Row(0), Row(1)]);
        Assert.Equal(values[0].Value, changed[0].Value, 7); Assert.Equal(2 * values[1].Value, changed[1].Value, 7);
        optic.LensLengthUnit = LensLengthUnit.Inch;
        Assert.Equal(changed[1].Value / 25.4, Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [Row(1)])).Value, 10);
    }

    [Fact]
    public void UnsupportedConjugatesAndInvalidInputsNeverBecomeZeroDistortion()
    {
        var optic = Projection(30); var row = Row(0); row.ZemaxIntegerParameters[0] = 99;
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        row = Row(2); Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row])).Error));
        optic.SurfaceGroup.Items[0].Thickness = 100;
        Assert.Throws<NotSupportedException>(() => CalibratedFThetaMetrics.Compute(optic, 1));
        optic = Projection(0); Assert.Throws<ArgumentOutOfRangeException>(() => CalibratedFThetaMetrics.Compute(optic, 1));
        optic = Projection(30); optic.ImageSpaceAfocal = true;
        Assert.Throws<NotSupportedException>(() => CalibratedFThetaMetrics.Compute(optic, 1));
    }

    [Fact]
    public async Task ProjectEditorAndImportKeepTheLocalAndUnverifiedSourceContractsSeparate()
    {
        var optic = Projection(30); optic.MeritFunctionOperands.Add(Row(0));
        var path = Path.Combine(Path.GetTempPath(), $"calibrated-distortion-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var row = Assert.Single(restored.MeritFunctionOperands); Assert.False(row.CompatibilityOnly);
            Assert.True(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(restored, [row])).Error));
            using var app = WorkbenchApplication.Create("cooke");
            Assert.Equal(6, Assert.Single(app.Optimization.GetMeritOperandTypes(), type => type.Code == "DISC").Parameters!.Count);
            var source = OpticalFormatCatalog.Import("""
                MODE SEQ
                ENPD 2
                WAVM 1 .55 1
                SURF 0
                  DISZ INFINITY
                SURF 1
                  STOP
                  DISZ 20
                SURF 2
                  DISZ 0
                DISC 1 0 0 0 0 0 .25 2 0 0
                """, ".zmx");
            Assert.True(Assert.Single(Optic.FromSnapshot(source.ToSnapshot()).MeritFunctionOperands).CompatibilityOnly);
        }
        finally { File.Delete(path); }
    }

    private static MeritOperandDefinition Row(int absolute) => new()
    { Type = "DISC", Target = .25, Weight = 2, ZemaxIntegerParameters = [1, absolute], ZemaxDataParameters = [0, 0, 0, 0] };
    private static Optic Projection(double maximumDegrees)
    {
        var optic = new Optic(); optic.Aperture.Value = 2; optic.Fields.Add(new() { Y = maximumDegrees });
        optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.ImportLegacySurfaces([new() { Thickness = double.PositiveInfinity },
            new() { IsStop = true, SemiDiameter = 50, Thickness = 20 }, new() { SemiDiameter = 50 }]);
        return optic;
    }
}

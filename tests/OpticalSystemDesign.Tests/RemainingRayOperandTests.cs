using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class RemainingRayOperandTests
{
    [Theory]
    [InlineData("TRAD", 1.8)]
    [InlineData("TRAE", -2.4)]
    public void TransverseComponentsUseThePhysicalSignedIntercept(string code, double expected)
    {
        var optic = Space();
        var row = Row(code, 0, .3, -.4);
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(result.Error), result.Error);
        Assert.Equal(expected, result.Value, 10);
        Assert.Equal(2 * Math.Pow(expected - .25, 2), result.Contribution, 10);
        // Raw source slots take precedence over stale convenience properties.
        row.Surface = 999; row.Wavelength = 999; row.Px = -1; row.Py = 1;
        var repeated = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.Equal(result.Value, repeated.Value);
    }

    [Theory]
    [InlineData("TRAD")]
    [InlineData("TRAE")]
    public void ComponentsShareThePrimaryWavelengthChiefRayAndImageLocalAxes(string code)
    {
        var optic = Optic.CreateCookeTriplet();
        var row = Row(code, 0, .2, -.3);
        row.ZemaxIntegerParameters[1] = 1;
        row.ZemaxDataParameters[1] = .6;
        var wave = optic.Wavelengths[0].Micrometers;
        var primary = optic.Wavelengths.First(w => w.IsPrimary).Micrometers;
        var sample = optic.SequentialRayTracer.TraceGenericFinalSample(0, .6, .2, -.3, wave)!.Position;
        var chief = optic.SequentialRayTracer.TraceGenericFinalSample(0, .6, 0, 0, primary)!.Position;
        var frame = optic.SurfaceGroup.Items[^1].CoordinateSystem;
        var difference = frame.ToLocalDirection(sample - chief);
        var actual = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(actual.Error), actual.Error);
        Assert.Equal(code == "TRAD" ? difference.X : difference.Y, actual.Value, 10);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(20, true)]
    public void HyperhemisphereDetectsTheOtherSphericalBranchInLocalCoordinates(double localZ, bool expected)
    {
        var surface = new OpticalSurface
        {
            Geometry = new StandardGeometry(10),
            CoordinateSystem = new CoordinateSystem(new(12, -8, 35), 20, -30, 15)
        };
        var point = surface.CoordinateSystem.ToGlobalPoint(new Vector3D(0, 0, localZ));
        Assert.Equal(expected, RayIntersectionMetrics.IsHyperhemisphere(surface, point));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void HyperhemisphereUsesActualWideConeReflectorIntersections(int pupilZone)
    {
        var path = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "src/OpticalSystemDesign.App/Assets/SequentialExamples/Miscellaneous/Elliptical reflector 320 degree light cone .zmx");
        var optic = OpticalFormatCatalog.Import(File.ReadAllText(path), ".zmx");
        var row = Row("HHCN", 1, 0, pupilZone);
        var actual = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(actual.Error), actual.Error);
        Assert.Equal(pupilZone == 0 ? 0d : 1d, actual.Value);
    }

    [Theory]
    [InlineData("TRAD")]
    [InlineData("TRAE")]
    [InlineData("HHCN")]
    public async Task SourceEditorAndProjectPreserveExecutableRowsAndAllSlots(string code)
    {
        var source = $"""
            MODE SEQ
            UNIT MM
            ENPD 10
            WAVM 1 .55 1
            SURF 0
              DISZ 100
            SURF 1
              STOP
              DISZ 20
            SURF 2
              DISZ 0
            {code} {(code == "HHCN" ? 1 : 0)} 1 0 0 .3 -.4 .25 2 0 0
            """;
        var optic = OpticalFormatCatalog.Import(source, ".zmx");
        var row = Assert.Single(optic.MeritFunctionOperands);
        Assert.False(row.CompatibilityOnly);
        Assert.True(row.Enabled);
        var value = Assert.Single(MeritFunctionCatalog.EvaluateAll(optic, [row]));
        Assert.True(string.IsNullOrEmpty(value.Error), value.Error);
        var path = Path.Combine(Path.GetTempPath(), $"remaining-rays-{Guid.NewGuid():N}.staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0), path);
            var restored = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var saved = Assert.Single(restored.MeritFunctionOperands);
            Assert.Equal(row.ZemaxIntegerParameters, saved.ZemaxIntegerParameters);
            Assert.Equal(row.ZemaxDataParameters, saved.ZemaxDataParameters);
            Assert.Equal(value.Value, Assert.Single(MeritFunctionCatalog.EvaluateAll(restored, [saved])).Value);
            using var app = WorkbenchApplication.Create("cooke");
            var descriptor = Assert.Single(app.Optimization.GetMeritOperandTypes(), d => d.Code == code);
            Assert.False(descriptor.CompatibilityOnly);
            Assert.Equal(6, descriptor.Parameters!.Count);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("TRAD", 999, 1, .2)]
    [InlineData("TRAE", 2, 999, .2)]
    [InlineData("HHCN", 1, 1, 2)]
    public void InvalidReferencesAndPupilsReportErrors(string code, int surface, int wave, double pupil)
    {
        var row = Row(code, surface, pupil, 0);
        row.ZemaxIntegerParameters[1] = wave;
        var result = Assert.Single(MeritFunctionCatalog.EvaluateAll(Space(), [row]));
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    private static MeritOperandDefinition Row(string code, int surface, double px, double py) => new()
    {
        Type = code,
        Surface = surface,
        Wavelength = 1,
        Px = px,
        Py = py,
        Target = .25,
        Weight = 2,
        ZemaxIntegerParameters = [surface, 1],
        ZemaxDataParameters = [0, 0, px, py]
    };

    [Fact]
    public void SignedTransverseComponentDrivesFormalDampedLeastSquares()
    {
        var optic = Space(); optic.SurfaceGroup.Items[1].ThicknessVariable = true;
        var row = Row("TRAE", 0, 0, -.4); row.Target = -2.2; optic.MeritFunctionOperands.Add(row);
        var runtime = new WorkbenchRuntime(optic);
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 40);
        Assert.True(result.FinalMerit < result.InitialMerit); Assert.InRange(result.FinalMerit, 0, 1e-8);
        Assert.Equal(10, runtime.CurrentOptic.SurfaceGroup.Items[1].Thickness, 5);
    }

    private static Optic Space()
    {
        var optic = new Optic("Finite free propagation");
        optic.Aperture.Value = 10;
        optic.Fields.Add(new FieldPoint());
        optic.Wavelengths.Add(new Wavelength { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.ImportLegacySurfaces([
            new() { Thickness = 100, SemiDiameter = 50 },
            new() { Thickness = 20, SemiDiameter = 50, IsStop = true },
            new() { Thickness = 0, SemiDiameter = 50 }]);
        return optic;
    }
}

using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialDetectorInterpolationTests
{
    internal static NonSequentialDocument Scene(double x, double y, bool interpolate, bool field = false, bool coherent = false)
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(new(x, y, -10)),
            Parameters = new SourceRayParameters(LayoutRayCount: 1, AnalysisRayCount: 1)
                { Physics = new(new SystemPolarization(false, 1, 0), "detector-interpolation") }
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            Parameters = new DetectorRectangleParameters(4, 4, 2, 2) { UsePixelInterpolation = interpolate }
        };
        return new("pixel interpolation", [new("green", 550, 1, true)], [source, detector],
            traceSettings: new(UsePolarization: field, CoherentDetection: coherent) { UseUnpolarizedFresnel = false });
    }

    private static NonSequentialDocumentTraceResult Trace(NonSequentialDocument doc) =>
        new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);

    [Theory]
    [InlineData(0, 0, .25, .25, .25, .25)]
    [InlineData(-1, -1, 1, 0, 0, 0)]
    [InlineData(1.5, 0, 0, .5, 0, .5)]
    [InlineData(1.999, 0, 0, .5, 0, .5)]
    [InlineData(-1.999, 0, .5, 0, .5, 0)]
    public void BilinearPowerIsConservedAndCountsThePhysicalHitOnce(double x, double y, double a, double b, double c, double d)
    {
        var trace = Trace(Scene(x, y, true)); var frame = Assert.Single(trace.Detectors);
        Assert.Equal(new[] { a, b, c, d }, frame.PowerByWavelength[1].ToArray());
        Assert.Equal(1, frame.HitCountByWavelength![1].Sum());
        Assert.Equal(1, frame.AngularHitCountByWavelength![1].Sum());
        Assert.Equal(1, frame.TotalPowerWatts, 12);
        Assert.Equal(1, trace.EnergyBalance.SourcePowerWatts, 12);
    }

    [Fact]
    public void InteriorPixelsMatchIndependentNativeSingleRayControls()
    {
        var path = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation/rechecks/2026-12-05/software-repair/native-detector-interpolation.json");
        using var reference = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var row in reference.RootElement.EnumerateArray().Where(r => Math.Abs(r.GetProperty("x").GetDouble()) < 2))
        {
            var frame = Assert.Single(Trace(Scene(row.GetProperty("x").GetDouble(), row.GetProperty("y").GetDouble(),
                row.GetProperty("interpolate").GetBoolean())).Detectors);
            var expected = row.GetProperty("flux").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            Assert.Equal(expected, frame.PowerByWavelength[1].ToArray());
            Assert.Equal((long)row.GetProperty("hits").GetDouble(), frame.HitCountByWavelength![1].Sum());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StokesAndComplexFieldsUseTheSamePowerShares(bool coherent)
    {
        var frame = Assert.Single(Trace(Scene(0, 0, true, field: true, coherent)).Detectors);
        Assert.All(frame.StokesByWavelength![1].I, power => Assert.Equal(.25, power, 12));
        Assert.All(frame.StokesByWavelength[1].Q, power => Assert.Equal(.25, power, 12));
        if (coherent)
        {
            Assert.All(frame.CoherentByWavelength![1].PowerWatts, power => Assert.Equal(.25, power, 12));
            Assert.All(frame.CoherentByWavelength[1].RawPowerWatts, power => Assert.Equal(.25, power, 12));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NativePixelAndCoherentOptionsRemainIndependentThroughProjectRoundTrip(bool interpolate, bool normalize)
    {
        const string header = "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\n";
        const string source = "NSOH NSC_SRAY 0 0 source\nNSOP 0 0 -10 0 0 0\nNSOD 1 1\nNSOD 2 1\nNSOD 3 1\nNSOD 4 1\nNSOD 5 0\nNSOD 6 0\nNSOD 7 0\nNSOD 8 1\nNSOD 9 0\n";
        const string detector = "NSOH NSC_DETE 0 0 detector\nNSOP 0 0 0 0 0 0 ABSORB\nNSOD 1 2\nNSOD 2 2\nNSOD 3 2\nNSOD 4 2\n";
        var imported = ZemaxNonSequentialReader.Parse(header + source + detector + $"NSCS 22 0 1 {(interpolate ? 1 : 0)} 0 {(normalize ? 1 : 0)}\n");
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var doc = imported.Document!;
        Assert.Null(NonSequentialRayDatabaseHeader.Create(doc).SurfaceBsdfProtocol);
        var parameters = Assert.IsType<DetectorRectangleParameters>(doc.Objects.Last().Parameters);
        Assert.Equal(interpolate, parameters.UsePixelInterpolation); Assert.Equal(normalize, parameters.NormalizeCoherentPower);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("pixel-interpolation.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(parameters, restored.Objects.Last().Parameters);
        Assert.Equal(JsonSerializer.Serialize(Trace(doc)), JsonSerializer.Serialize(Trace(restored)));
    }
}

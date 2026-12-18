using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialBulkAbsorptionSwitchTests
{
    [Theory]
    [InlineData(true, .5)]
    [InlineData(false, 1)]
    public async Task BulkPowerIsIndependentOfInterfacePowerAndKeepsTheExactPhysicalPathOnReopen(bool absorb, double expected)
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with { LocalCoordinateSystem = new(new(0, 0, -10)) };
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        { Parameters = new StandardLensParameters(0, 0, 0, 0, 10, 5, "bulk") };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 20)), Parameters = new DetectorRectangleParameters(10, 10, 1, 1) };
        var doc = new NonSequentialDocument("bulk control", [new("green", 550, 1, true)], [source, lens, detector],
            traceSettings: new() { UseUnpolarizedFresnel = false, SplitFresnelRays = false, ApplyBulkAbsorption = absorb });
        var materials = Optic.CreateBlank().Materials;
        materials.Register(new ConstantIndexMaterial("bulk", 1.5, .00055 * Math.Log(2) / (4 * Math.PI * 10)));
        var before = new NonSequentialDocumentTracer().Trace(doc, materials);
        Assert.Equal(expected, Assert.Single(before.Detectors).TotalPowerWatts, 12);
        Assert.Equal(35, Assert.Single(before.Branches).Segments.Last().CumulativeOpticalPathLength, 11);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("bulk.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        if (!absorb) NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(absorb, reopened.TraceSettings.ApplyBulkAbsorption);
        var after = new NonSequentialDocumentTracer().Trace(reopened, materials);
        Assert.Equal(JsonSerializer.Serialize(before.Detectors), JsonSerializer.Serialize(after.Detectors));
        Assert.Equal(before.EnergyBalance, after.EnergyBalance);
    }
}

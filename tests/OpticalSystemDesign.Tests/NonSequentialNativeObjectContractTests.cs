using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialNativeObjectContractTests
{
    private const string Source = "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\nNSOH NSC_SRAY 0 0 source\nNSOP 0 0 0 0 0 0\nNSOD 1 1\nNSOD 2 1\nNSOD 3 1\nNSOD 4 1\nNSOD 5 0\nNSOD 9 0\n";
    private const string Detector = "NSOH NSC_DETE 0 0 detector\nNSOP 0 0 10 0 0 0 ABSORB\nNSOD 1 10\nNSOD 2 10\nNSOD 3 1\nNSOD 4 1\n";

    [Theory]
    [InlineData(0, 0, 0, 1)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(0, 0, -1, 0)]
    [InlineData(2, 1, 0, 0)]
    public void NativeZeroVectorDefaultAndNonzeroDirectionsKeepTheirPhysicalMeaning(double x, double y, double z, double power)
    {
        var text = Source + FormattableString.Invariant($"NSOD 6 {x}\nNSOD 7 {y}\nNSOD 8 {z}\n") + Detector;
        var import = ZemaxNonSequentialReader.Parse(text);
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var result = new NonSequentialDocumentTracer().Trace(import.Document!, Optic.CreateBlank().Materials);
        Assert.Equal(power, Assert.Single(result.Detectors).TotalPowerWatts, 12);
        Assert.Equal(1, result.EnergyBalance.SourcePowerWatts, 12);
    }

    [Fact]
    public async Task NativeDrawingIsPersistedAndRenderedWithoutChangingTraceOrRayIdentity()
    {
        var import = ZemaxNonSequentialReader.Parse(Source + "NSOD 6 0\nNSOD 7 0\nNSOD 8 1\n" + Detector + "NSCS 4 0 0 0 2 0 0 1 1 0 0\n");
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.Document!; var item = doc.Objects.Last(); Assert.True(item.DrawLocalAxes);
        var hash = NonSequentialSceneHasher.Compute(doc); var before = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var clone = doc.Clone(); clone.Replace(item.Id, item with { DrawLocalAxes = false });
        Assert.Equal(hash, NonSequentialSceneHasher.Compute(clone));
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(new NonSequentialDocumentTracer().Trace(clone, Optic.CreateBlank().Materials)));
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("axes.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        var axesOnly = new NonSequentialDocument("axes", doc.Wavelengths, [doc.Objects.Last()]);
        var axesPath = files.Path("axes-only.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: axesOnly), axesPath);
        NonSequentialGaussianScatteringTests.RejectDowngrade(axesPath, 60);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.True(reopened.Objects.Last().DrawLocalAxes);
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(new NonSequentialDocumentTracer().Trace(reopened, Optic.CreateBlank().Materials)));
        using var app = OpticalSystemDesign.Application.Services.WorkbenchApplication.Create();
        await app.Documents.OpenAsync(path); app.Modes.SwitchTo(OpticalSystemDesign.Application.Contracts.OpticalWorkbenchMode.NonSequential);
        var scene = await app.Visualization.BuildSceneAsync(OpticalSystemDesign.Application.Contracts.SceneDimension.ThreeDimensional);
        Assert.NotNull(scene.ThreeDimensional);
        Assert.Contains(scene.ThreeDimensional.Surfaces, s => s.LocalFrame is { DrawAxes: true });
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void ExplicitAlwaysIgnoreIsAnOpticalSwitchAndCannotBeDropped(int ignored, bool enabled)
    {
        var import = ZemaxNonSequentialReader.Parse(Source + "NSOD 6 0\nNSOD 7 0\nNSOD 8 1\nNSCS 4 0 " + ignored + " 0 2 0 0 0 1 0 0\n" + Detector);
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        Assert.Equal(enabled, import.Document!.Objects.First().Enabled);
        var result = new NonSequentialDocumentTracer().Trace(import.Document!, Optic.CreateBlank().Materials);
        Assert.Equal(enabled ? 1 : 0, result.EnergyBalance.SourcePowerWatts);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task NativeGlobalRotationFlagMatchesTheCapturedMatrixAndPersists(int global)
    {
        var root = ProductDependencyArchitectureTests.RepositoryRoot();
        using var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,
            "validation/rechecks/2026-12-05/nsc-completion/nsCS4-slot7-native-properties.json")));
        var row = data.RootElement.GetProperty("variants").EnumerateArray().First(r => global == 1
            ? r.GetProperty("slot").GetInt32() == 6 : r.GetProperty("slot").GetInt32() == 7 && r.GetProperty("flag").GetInt32() == 0);
        var expected = row.GetProperty("matrix").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        var text = Source + "NSOD 6 0\nNSOD 7 0\nNSOD 8 1\n" + Detector.Replace("0 0 10 0 0 0", "0 25 72 23 -17 11")
            + $"NSCS 4 0 0 0 2 0 {global} 0 1 0 0\n";
        var imported = ZemaxNonSequentialReader.Parse(text);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("rotation.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: imported.Document), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        foreach (var doc in new[] { imported.Document!, reopened })
        {
            var frame = doc.Objects.Last().LocalCoordinateSystem;
            var axes = new[] { frame.ToGlobalDirection(new(1, 0, 0)), frame.ToGlobalDirection(new(0, 1, 0)), frame.ToGlobalDirection(new(0, 0, 1)) };
            for (var c = 0; c < 3; c++)
            {
                Assert.Equal(expected[c], axes[c].X, 13);
                Assert.Equal(expected[c + 3], axes[c].Y, 13);
                Assert.Equal(expected[c + 6], axes[c].Z, 13);
            }
            Assert.Equal(new OpticalSystemDesign.Core.Backend.Vector3D(expected[9], expected[10], expected[11]), frame.Origin);
        }
    }
}

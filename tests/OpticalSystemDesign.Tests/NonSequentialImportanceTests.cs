using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialImportanceTests
{
    private static string Original => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath == "Scattering/Importance Sampling Demonstration.ZMX").FilePath;

    [Fact]
    public async Task TargetReferencesAndInactiveSlotsRoundTripWithBothFullSources()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var read = ZemaxNonSequentialReader.Read(Original);
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        var doc = read.Document!;
        Assert.Equal(8, doc.Objects.Count);
        Assert.All(doc.Objects, item => Assert.True(item.Parameters.ExportAsTriangles));
        var targets = doc.Objects[1].Parameters.ImportanceSampling!;
        Assert.True(targets.Enabled);
        Assert.Equal(4, targets.Targets.Count);
        Assert.All(targets.Targets, target => Assert.Equal(doc.Objects[2].Id, target.ObjectId));
        Assert.False(doc.Objects[5].Parameters.ImportanceSampling!.Enabled);
        Assert.Throws<InvalidOperationException>(() => doc.Remove(doc.Objects[2].Id));
        Assert.Equal(2_000_000, NonSequentialDocumentTracer.SourceRayCount(doc));
        NonSequentialDocumentTraceResult Run(NonSequentialDocument scene) => new NonSequentialDocumentTracer()
            .Trace(scene, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        var before = Run(doc);
        Assert.Equal(2, before.Detectors.Count);
        Assert.All(before.Detectors, detector => Assert.True(detector.TotalPowerWatts > 0));
        Assert.InRange(Math.Abs(before.EnergyBalance.SourcePowerWatts - before.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        var path = files.Path("original.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.All(reopened.Objects, item => Assert.True(item.Parameters.ExportAsTriangles));
        var after = Run(reopened);
        Assert.Equal(before.TotalBranchCount, after.TotalBranchCount);
        Assert.Equal(before.EnergyBalance, after.EnergyBalance);
        Assert.Equal(JsonSerializer.Serialize(before.Detectors), JsonSerializer.Serialize(after.Detectors));
        var evidence = Environment.GetEnvironmentVariable("OPTICAL_IMPORTANCE_EVIDENCE");
        if (!string.IsNullOrEmpty(evidence))
            await File.WriteAllTextAsync(Path.Combine(evidence, "core.json"),
                JsonSerializer.Serialize(new { before.TotalBranchCount, before.EnergyBalance, before.Detectors }));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 70);
    }

    [Theory]
    [InlineData("Scattering/Importance Sampling Demonstration.ZMX")]
    [InlineData("Scattering/Tabular BSDF scattering surface with Importance Sampling.ZMX")]
    public async Task EditingAndReopeningATargetPreservesTheLayout(string relativePath)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var source = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == relativePath).FilePath;
        if (relativePath.Contains("Tabular") && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OPTICAL_TABULAR_EVIDENCE")))
        {
            var copy = files.Path("test.zmx");
            File.WriteAllText(copy, File.ReadAllText(source).Replace("BrownVinyl.bsdf", "mirror.bsdf"));
            File.WriteAllText(files.Path("mirror.bsdf"), NonSequentialTabularReflectionTests.Profile);
            source = copy;
        }
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(source);
        var mirror = app.NonSequential.GetDocument().Objects[1];
        var config = mirror.Parameters.ImportanceSampling!;
        var edit = new NonSequentialImportanceSampling(true, config.Targets.Select(t => t with { Radius = .9 * t.Radius }).ToArray());
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(mirror) with
            { Parameters = mirror.Parameters with { ImportanceSampling = edit } });
        Assert.True(app.Documents.Undo());
        Assert.Equal(config.Targets[0], app.NonSequential.GetDocument().Objects[1].Parameters.ImportanceSampling!.Targets[0]);
        Assert.True(app.Documents.Redo());
        var path = files.Path("edit.staropt");
        await app.Documents.SaveAsync(path);
        var layout = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
        Assert.NotEmpty(scene.ThreeDimensional!.Rays);
        Assert.Contains(scene.ThreeDimensional.Surfaces, s => s.SurfaceNumber == 2);
        await app.Documents.OpenAsync(path);
        var saved = app.NonSequential.GetDocument().Objects[1];
        Assert.Equal(edit.Targets.ToArray(), saved.Parameters.ImportanceSampling!.Targets.ToArray());
        Assert.Equal(mirror.Parameters.ExportAsTriangles, saved.Parameters.ExportAsTriangles);
        var replay = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        Assert.Equal(layout.BranchCount, replay.BranchCount);
        Assert.Equal(layout.DetectorPowerWatts, replay.DetectorPowerWatts);
    }
}

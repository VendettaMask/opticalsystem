using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialSourceDocumentTests(ITestOutputHelper output)
{
    [Fact]
    public async Task EveryPackagedFileOpensInTheWorkspaceAndRoundTripsAllSourceObjects()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
        foreach (var example in NonSequentialExampleCatalog.Examples)
        {
            var result = await app.NonSequential.InspectZemaxNscAsync(example.FilePath);
            await app.Documents.OpenAsync(example.FilePath);
            Assert.Equal(example.FilePath, app.Documents.CurrentPath);
            app.NonSequential.OpenZemaxNscDocument(result, app.NonSequential.GetDesignSceneIdentity());
            var document = app.NonSequential.GetDocument();
            output.WriteLine($"{example.RelativePath} | {result.Mode} | {(result.CanApply ? "native" : "source")} | {document.Objects.Count}/{result.Objects.Count}");
            var path = files.Path("scene.staropt");
            await app.Documents.SaveAsync(path);
            await app.Documents.OpenAsync(path);
            if (result.CanApply)
            {
                Assert.Equal(result.Objects.Count, app.NonSequential.GetDocument().Objects.Count);
                Assert.Null(app.NonSequential.GetDocument().ZemaxSource);
                var layout = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var sourceRays = Core.NonSequential.NonSequentialDocumentTracer.SourceRayCount(result.Document!,
                    new(Purpose: Core.NonSequential.NonSequentialTracePurpose.Layout));
                if (sourceRays == 0) Assert.Equal(0, layout.BranchCount);
                else Assert.True(layout.BranchCount >= sourceRays);
                continue;
            }
            var source = Assert.IsType<ZemaxNscSource>(document.ZemaxSource);
            Assert.Equal(example.Sha256, source.Sha256.ToLowerInvariant());
            Assert.Equal(result.Objects.Select(o => (o.Surface, o.Type, o.Records.Count)), source.Design.Objects.Select(o => (o.Surface, o.Type, o.Records.Count)));
            var reopened = app.NonSequential.GetDocument().ZemaxSource!;
            Assert.Equal(result.OriginalFileBase64, reopened.OriginalFileBase64);
            Assert.Equal(source.Blockers, reopened.Blockers);
            var geometry = await app.Visualization.BuildSceneAsync(new VisualizationRequestDto(SceneDimension.ThreeDimensional));
            Assert.Equal(document.Objects.Count, geometry.ThreeDimensional!.Surfaces.Count);
            Assert.Empty(geometry.ThreeDimensional.Rays);
        }
    }

    public static IEnumerable<object[]> MixedExamples() =>
        NonSequentialExampleCatalog.Examples.Where(e => ZemaxNonSequentialReader.Read(e.FilePath).Mode == "SEQ")
            .Select(e => new object[] { e.RelativePath });

    [Theory]
    [MemberData(nameof(MixedExamples))]
    public async Task MixedSourceOpensEditsDrawsAndReopens(string name)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        var example = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == name);
        await app.Documents.OpenAsync(example.FilePath);
        app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
        var source = Assert.IsType<ZemaxNscSource>(app.NonSequential.GetDocument().ZemaxSource);
        var (obj, cell) = source.Design.Objects.SelectMany(o => source.NumericCells(o.Number)
            .Where(c => !c.Driven && c.Column is >= 1 and <= 3).Select(c => (o, c))).First();
        var edited = source.EditNumericCell(obj.Number, cell.Column, cell.Value + .125);
        app.NonSequential.OpenZemaxNscDocument(edited, app.NonSequential.GetDesignSceneIdentity(), sourceEdit: true);
        int config = edited.Records.FirstOrDefault(r => r.Keyword == "MNUM") is { } mnum ? int.Parse(mnum.Values[0]) - 1 : 0;
        var request = new VisualizationRequestDto(SceneDimension.ThreeDimensional, ConfigurationIndex: config, TraceMixedSystem: true, DeleteVignetted: false);
        var scene = await app.Visualization.BuildSceneAsync(request);
        Assert.Equal(config + 1, scene.Configuration!.Number);
        Assert.Contains(scene.ThreeDimensional!.Surfaces, s => s.Faces.Count > 0);
        Assert.Contains(scene.ThreeDimensional.Rays, r => r.Segments.Count > 1);
        var path = files.Path("mixed.staropt");
        await app.Documents.SaveAsync(path);
        await app.Documents.OpenAsync(path);
        var reopened = await app.Visualization.BuildSceneAsync(request);
        Assert.Equal(scene.ThreeDimensional.Rays.SelectMany(r => r.Points), reopened.ThreeDimensional!.Rays.SelectMany(r => r.Points));
        app.Modes.SwitchTo(OpticalWorkbenchMode.Sequential);
        var sequential = await app.Visualization.BuildSceneAsync(request);
        Assert.Equal(reopened.ThreeDimensional.Rays.SelectMany(r => r.Points), sequential.ThreeDimensional!.Rays.SelectMany(r => r.Points));
    }

    [Fact]
    public void HeaderDetectionAndSourceIntakeAcceptUtf16WithoutBom()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var text = "MODE NSC\nUNIT MM\nSURF 1\nNSOH NSC_NEWTYPE 0 0 物体\nNSOP 1 2 3 4 5 6\nWAVM 1 0.55 1\n";
        foreach (var encoding in new[] { System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode })
        {
            var path = files.Path("utf16.zmx");
            var bytes = encoding.GetBytes(text);
            File.WriteAllBytes(path, bytes);
            var source = ZemaxNonSequentialReader.Read(path).OpenDocument().ZemaxSource!;
            Assert.Equal(text, source.Text);
            Assert.Equal(bytes, Convert.FromBase64String(source.OriginalFileBase64));
        }
    }

    [Theory]
    [InlineData("Birefringence/Color Fringes.ZMX", 5)]
    [InlineData("Birefringence/Extraordinary dispersion.ZMX", 4)]
    public async Task GeneralDocumentOpenRoutesByModeAndBlocksIncompleteTracing(string relativePath, int objectCount)
    {
        using var app = WorkbenchApplication.Create();
        var example = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == relativePath);
        await app.Documents.OpenAsync(example.FilePath);
        Assert.Equal(example.FilePath, app.Documents.CurrentPath);
        var document = app.NonSequential.GetDocument();
        Assert.Null(document.ZemaxSource);
        Assert.Equal(objectCount, document.Objects.Count);
        var layout = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        Assert.True(layout.BranchCount > 0);
    }

    internal const string UnsupportedSource =
        "MODE NSC\nUNIT MM\nWAVM 1 0.55 1\nSURF 1\nTYPE NONSEQCO\nNSOH NSC_NEWTYPE 0 0 object\nNSOP 1 2 3 4 5 6\n";

    [Fact]
    public async Task UnknownObjectOpensAsSourceAndBlocksIncompleteTracing()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        var path = files.Path("unknown.zmx");
        await File.WriteAllTextAsync(path, UnsupportedSource);
        await app.Documents.OpenAsync(path);
        var source = Assert.IsType<ZemaxNscSource>(app.NonSequential.GetDocument().ZemaxSource);
        Assert.Single(source.Design.Objects);
        Assert.NotEmpty(source.Blockers);
        await Assert.ThrowsAsync<NotSupportedException>(() => app.NonSequentialAnalysis.PrepareLayoutSessionAsync());
        Assert.Null(app.NonSequentialAnalysis.GetCurrentLayoutSession());
    }
}

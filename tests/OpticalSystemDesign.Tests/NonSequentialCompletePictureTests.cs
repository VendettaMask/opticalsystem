using System.Text.Json;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialCompletePictureTests
{
    [Fact]
    public async Task DatabaseDisplayCoversLaterSourcesAtEveryBudgetWithoutRetracingOrChangingTheScene()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("three.staropt"); var doc = NonSequentialDisplaySampleTests.MultiSourceScene();
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        using var app = WorkbenchApplication.Create("blank"); await app.Documents.OpenAsync(path); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        var identity = app.NonSequential.GetDesignSceneIdentity(); var revision = app.Events.Revision;
        var session = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync(); Assert.Equal(1350, session.BranchCount);
        var layoutBytes = File.ReadAllBytes(session.RayDatabasePath);
        foreach (var limit in new[] { 20, 800, 1200, 2000 })
        {
            var scene = await app.Visualization.BuildSceneAsync(new Dto.VisualizationRequestDto(Dto.SceneDimension.ThreeDimensional, NonSequentialDisplayBranchLimit: limit));
            var rays = scene.ThreeDimensional!.Rays; var data = scene.NonSequentialLayoutResult!;
            Assert.Equal(Math.Min(limit, 1350), rays.Count); Assert.Equal(1350, data.MatchedBranchCount); Assert.Equal(rays.Count, data.DisplayedBranchCount);
            Assert.Equal(3, data.SourceCount); Assert.Equal(3, data.DisplayedSourceCount);
            Assert.Equal(3, rays.Select(r => r.NonSequentialSourceObjectId).Distinct().Count()); Assert.Equal(rays.Count, rays.Select(r => r.NonSequentialBranchId).Distinct().Count());
            Assert.All(rays, r => Assert.Equal(2, r.Segments.Count)); Assert.Equal(session.Id, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
        }
        Assert.Equal(layoutBytes, File.ReadAllBytes(session.RayDatabasePath)); Assert.Equal(revision, app.Events.Revision); Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
        Assert.Null(app.NonSequentialAnalysis.GetCurrentSession());
        var first = app.NonSequential.GetDocument().Objects[0]; app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(first) with { X = 30 });
        var hidden = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional); Assert.True(hidden.NonSequentialLayoutResult!.IsStale); Assert.Empty(hidden.ThreeDimensional!.Rays);
        var stale = await app.Visualization.BuildSceneAsync(new Dto.VisualizationRequestDto(Dto.SceneDimension.ThreeDimensional, IncludeStaleNonSequentialRays: true, NonSequentialDisplayBranchLimit: 37));
        Assert.True(stale.NonSequentialLayoutResult!.IsStale); Assert.Equal(37, stale.ThreeDimensional!.Rays.Count);
    }

    [Fact]
    public async Task SourceOnlyEscapedRaysRetainTheirActualBandWithoutAnySurfaceInteraction()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles(); var doc = NonSequentialDisplaySampleTests.MultiSourceScene(7);
        doc = new(doc.Name, doc.Wavelengths, doc.Objects.Take(3).ToArray()); var path = files.Path("escaped.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        using var app = WorkbenchApplication.Create("blank"); await app.Documents.OpenAsync(path); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.NonSequentialAnalysis.PrepareLayoutSessionAsync(); var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
        Assert.Equal(21, scene.ThreeDimensional!.Rays.Count);
        foreach (var ray in scene.ThreeDimensional.Rays)
        {
            var number = Array.FindIndex(doc.Objects.ToArray(), o => o.Id == ray.NonSequentialSourceObjectId);
            Assert.Equal(doc.Wavelengths[number].Nanometers, ray.WavelengthNanometers); Assert.Equal(number, ray.WavelengthIndex);
            Assert.Single(ray.Segments); Assert.Null(ray.Segments[0].TargetSurfaceNumber);
        }
    }

    [Fact]
    public void DisplaySamplingHonoursTheSelectedDatabaseFilterAndPreservesCompleteBranches()
    {
        var doc = NonSequentialDisplaySampleTests.MultiSourceScene(40); using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("filtered.starrdb");
        using (var stream = File.Create(path)) using (var writer = new NonSequentialRayDatabaseWriter(stream, NonSequentialRayDatabaseHeader.Create(doc)))
        { new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(NonSequentialTracePurpose.Layout, OutputMode: NonSequentialTraceOutputMode.RayDatabase), writer); writer.Complete(); }
        using var app = WorkbenchApplication.Create("blank"); using var session = new NonSequentialLayoutSession(app.Events); session.Set(path, "D5");
        var selected = session.LoadLayoutBranches(doc, maximumCount: 11)!; Assert.Equal(120, selected.MatchedBranchCount); Assert.Equal(11, selected.Branches.Count); Assert.Equal(3, selected.DisplayedSourceCount);
        Assert.All(selected.Branches, b => Assert.Equal(2, b.Segments.Count));
        session.Set(path, "D99"); var empty = session.LoadLayoutBranches(doc, maximumCount: 11)!; Assert.Empty(empty.Branches); Assert.Equal(0, empty.MatchedBranchCount);
    }
}

using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialRaySourceCountTests
{
    internal static string Text(int analysis = 257) => FormattableString.Invariant($"""
        MODE NSC
        UNIT MM
        WAVM 1 .55 1
        PWAV 1
        SURF 1
        TYPE NONSEQCO
        NSOH NSC_SRAY 0 0 fixed direction
        NSOP 0 0 -5 0 0 0
        NSOD 1 3
        NSOD 2 {analysis}
        NSOD 3 2
        NSOD 4 1
        NSOD 5 0
        NSOD 6 0
        NSOD 7 0
        NSOD 8 2
        NSOD 9 0
        NSOH NSC_DETE 0 0 receiver
        NSOP 0 0 5 0 0 0 ABSORB
        NSOD 1 5
        NSOD 2 5
        NSOD 3 4
        NSOD 4 4
        """);

    [Theory]
    [InlineData(NonSequentialTracePurpose.Layout, null, 3)]
    [InlineData(NonSequentialTracePurpose.Analysis, null, 257)]
    [InlineData(NonSequentialTracePurpose.Analysis, 17, 17)]
    public void ImportedFixedDirectionSourceEmitsTheRequestedCountAndDividesTotalPower(
        NonSequentialTracePurpose purpose, int? rayOverride, int expected)
    {
        var imported = ZemaxNonSequentialReader.Parse(Text());
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var request = new NonSequentialDocumentTraceRequest(purpose, RayCountOverride: rayOverride);
        Assert.Equal(expected, NonSequentialDocumentTracer.SourceRayCount(imported.Document!, request));
        var result = new NonSequentialDocumentTracer().Trace(imported.Document!, Optic.CreateBlank().Materials, request);
        Assert.Equal(expected, result.TotalBranchCount);
        Assert.Equal(2, result.EnergyBalance.SourcePowerWatts, 12);
        Assert.Equal(2, result.Detectors.Single().TotalPowerWatts, 12);
        Assert.All(result.Branches, b =>
        { Assert.Equal(new Vector3D(0, 0, 1), b.FinalDirection); Assert.Equal(2d / expected, b.Segments.Single().Intensity, 12); });
    }

    [Fact]
    public void SavedCountsUseTheExistingTenMillionSceneBudgetAndRejectInvalidValues()
    {
        var result = ZemaxNonSequentialReader.Parse(Text(10_000_000));
        Assert.True(result.CanApply, string.Join("\n", result.Diagnostics));
        Assert.Equal(10_000_000, result.Document!.TraceSettings.MaximumTotalSourceRays);
        Assert.Equal(10_000_000, NonSequentialDocumentTracer.SourceRayCount(result.Document));
        var request = new NonSequentialDocumentTraceRequest(DirectRay: new(new(0, 0, -1), new(0, 0, 1), 550));
        Assert.Equal(1, NonSequentialDocumentTracer.SourceRayCount(result.Document, request));
        Assert.False(ZemaxNonSequentialReader.Parse(Text(10_000_001)).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(Text(0)).CanApply);
        var single = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay);
        Assert.Equal(1, NonSequentialDocumentTracer.SourceRayCount(new("legacy", [new("green", 550, 1, true)], [single])));
    }

    [Fact]
    public async Task CountsAreEditableAndUndoableAndSurviveNativeSaveReopenWithTheVersionGate()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var input = files.Path("ray-source.zmx"); await File.WriteAllTextAsync(input, Text());
        using var app = WorkbenchApplication.Create(); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(input);
        var source = app.NonSequential.GetDocument().Objects.First();
        var p = Assert.IsType<Dto.SourceRayParameters>(source.Parameters);
        Assert.Equal(3, p.LayoutRayCount); Assert.Equal(257, p.AnalysisRayCount);
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(source) with
        { Parameters = p with { LayoutRayCount = 7, AnalysisRayCount = 513 } });
        Assert.True(app.Documents.Undo());
        Assert.Equal(257, ((Dto.SourceRayParameters)app.NonSequential.GetDocument().Objects.First().Parameters).AnalysisRayCount);
        Assert.True(app.Documents.Redo());
        var path = files.Path("ray-source.staropt"); await app.Documents.SaveAsync(path);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var savedSource = Assert.IsType<SourceRayParameters>(saved.Objects.First().Parameters);
        Assert.Equal(7, savedSource.LayoutRayCount); Assert.Equal(513, savedSource.AnalysisRayCount);
        Assert.True(savedSource.Physics?.PositiveTimePhaseConvention);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        await app.Documents.OpenAsync(path);
        Assert.Equal(513, ((Dto.SourceRayParameters)app.NonSequential.GetDocument().Objects.First().Parameters).AnalysisRayCount);
    }

    [Fact]
    public async Task IndependentRayCountsStillRequireVersion41WithoutZemaxSourcePhase()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            Parameters = new SourceRayParameters(LayoutRayCount: 7, AnalysisRayCount: 513)
        };
        var scene = new NonSequentialDocument("counts", [new("green", 550, 1, true)], [source]);
        var path = files.Path("counts.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 41);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(513, NonSequentialDocumentTracer.SourceRayCount(restored));
        Assert.Equal(7, NonSequentialDocumentTracer.SourceRayCount(restored, new(NonSequentialTracePurpose.Layout)));
    }
}

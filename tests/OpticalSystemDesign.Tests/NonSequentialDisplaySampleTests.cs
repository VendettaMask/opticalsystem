using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialDisplaySampleTests
{
    private static readonly Guid[] Sources = Enumerable.Range(1, 5).Select(i => new Guid(i, 0, 0, new byte[8])).ToArray();
    private static NonSequentialRayBranch Branch(long id, Guid source, double wave, bool stub = false) =>
        new(id, null, 0, source, [], stub ? NonSequentialTerminationReason.Split : NonSequentialTerminationReason.Escaped, .1, wave, new(id, 0, 0), new(0, 0, 1));

    [Fact]
    public void LateSourcesAndBandsReceiveEqualDisplayRoomAndTerminalPathsTakePriority()
    {
        var sample = new NonSequentialBranchDisplaySample(36, Sources); var originals = new List<NonSequentialRayBranch>(); long id = 0;
        foreach (var source in Sources.Take(3)) foreach (var wave in new[] { 450d, 650 }) for (var i = 0; i < 200; i++)
        { var b = Branch(++id, source, wave, i < 100); originals.Add(b); sample.Add(b); }
        var result = sample.Branches(); Assert.Equal(36, result.Count); Assert.Equal(1200, sample.MatchedBranchCount); Assert.Equal(3, sample.SourceCount);
        Assert.Equal(6, result.GroupBy(b => (b.SourceObjectId, b.WavelengthNanometers)).Count());
        Assert.All(result.GroupBy(b => (b.SourceObjectId, b.WavelengthNanometers)), g => Assert.Equal(6, g.Count()));
        Assert.All(result, b => { Assert.Equal(NonSequentialTerminationReason.Escaped, b.TerminationReason); Assert.Same(originals[(int)b.Id - 1], b); });
        Assert.Equal(result.Select(b => b.Id).Order(), result.Select(b => b.Id));
        var again = new NonSequentialBranchDisplaySample(36, Sources); foreach (var b in originals) again.Add(b);
        Assert.Equal(result.Select(b => b.Id), again.Branches().Select(b => b.Id));
    }

    [Fact]
    public void SpareRoomIsRedistributedAndGrowingSmallStrataKeepTheirEarlierCandidates()
    {
        var sample = new NonSequentialBranchDisplaySample(20, Sources); long id = 0;
        for (var i = 0; i < 1000; i++) sample.Add(Branch(++id, Sources[0], 550));
        sample.Add(Branch(++id, Sources[1], 550)); sample.Add(Branch(++id, Sources[2], 550));
        Assert.Equal(new[] { 18, 1, 1 }, Sources.Take(3).Select(s => sample.Branches().Count(b => b.SourceObjectId == s)));
        for (var i = 0; i < 4; i++) sample.Add(Branch(++id, Sources[1], 550));
        Assert.Equal(new[] { 14, 5, 1 }, Sources.Take(3).Select(s => sample.Branches().Count(b => b.SourceObjectId == s)));
        for (var i = 0; i < 100; i++) sample.Add(Branch(++id, Sources[2], 550));
        var counts = Sources.Take(3).Select(s => sample.Branches().Count(b => b.SourceObjectId == s)).ToArray();
        Assert.Equal(20, counts.Sum()); Assert.Equal(5, counts[1]); Assert.InRange(Math.Abs(counts[0] - counts[2]), 0, 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(100)]
    public void CapacityIsAlwaysRespectedEvenWhenThereAreMoreStrataThanSlots(int capacity)
    {
        var sample = new NonSequentialBranchDisplaySample(capacity, Sources); var input = new List<NonSequentialRayBranch>();
        for (var i = 0; i < 1000; i++)
        {
            var branch = Branch(i + 1, Sources[(i * 7) % Sources.Length], 400 + i % 31, i % 3 == 0); input.Add(branch); sample.Add(branch);
            var selected = sample.Branches(); Assert.Equal(Math.Min(capacity, i + 1), selected.Count); Assert.Equal(selected.Count, selected.Select(b => b.Id).Distinct().Count());
        }
        var again = new NonSequentialBranchDisplaySample(capacity, Sources); foreach (var b in input) again.Add(b);
        Assert.Equal(sample.Branches().Select(b => b.Id), again.Branches().Select(b => b.Id));
    }

    [Fact]
    public void SmallStreamsAndAllSplitFiltersStayCompleteAndCancellationIsHonoured()
    {
        var sample = new NonSequentialBranchDisplaySample(10, Sources); var input = Enumerable.Range(1, 7).Select(i => Branch(i, Sources[i % 3], 550, true)).ToArray();
        foreach (var b in input) sample.Add(b); Assert.Equal(input, sample.Branches());
        using var cancel = new CancellationTokenSource(); cancel.Cancel(); using var scope = ComputationCancellation.Push(cancel.Token);
        Assert.Throws<OperationCanceledException>(() => sample.Add(input[0])); Assert.Equal(7, sample.MatchedBranchCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => new NonSequentialBranchDisplaySample(0, Sources));
    }

    internal static NonSequentialDocument MultiSourceScene(int layout = 450)
    {
        var sources = Sources.Take(3).Select((id, i) => NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourcePoint, id: id) with
        { LocalCoordinateSystem = new(new((i - 1) * 15, 0, -5)), Parameters = new SourcePointParameters(WavelengthNumber: i + 1, ConeHalfAngleDegrees: 5, LayoutRayCount: layout, AnalysisRayCount: 19) });
        var mirror = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with { Parameters = new PlaneRectangleParameters(70, 16) };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, -10)), Parameters = new DetectorRectangleParameters(70, 16, 13, 13, FrontOnly: false) };
        return new("three sources", [new("blue", 450, 1, false), new("green", 550, 1, true), new("red", 650, 1, false)], sources.Append(mirror).Append(detector).ToArray());
    }

    [Fact]
    public void DisplaySelectionDoesNotAlterThePhysicsRandomStreamDetectorsOrFullSink()
    {
        var doc = MultiSourceScene(); var materials = Optic.CreateBlank().Materials; var tracer = new NonSequentialDocumentTracer();
        var full = tracer.Trace(doc, materials, new(NonSequentialTracePurpose.Layout, MaximumRetainedBranches: 10000)); var sink = new Counter();
        var display = tracer.Trace(doc, materials, new(NonSequentialTracePurpose.Layout, OutputMode: NonSequentialTraceOutputMode.LayoutSample, MaximumRetainedBranches: 30), sink);
        Assert.Equal(1350, full.TotalBranchCount); Assert.Equal(full.TotalBranchCount, display.TotalBranchCount); Assert.Equal(full.TotalSegmentCount, display.TotalSegmentCount);
        Assert.Equal(1350, sink.Count); Assert.Equal(30, display.Branches.Count);
        Assert.Equal(JsonSerializer.Serialize(full.EnergyBalance), JsonSerializer.Serialize(display.EnergyBalance));
        Assert.Equal(JsonSerializer.Serialize(full.Detectors), JsonSerializer.Serialize(display.Detectors));
        Assert.All(display.Branches.GroupBy(b => b.SourceObjectId), g => Assert.Equal(10, g.Count()));
        Assert.Equal(3, display.Branches.Select(b => b.SourceObjectId).Distinct().Count());
        Assert.All(display.Branches, b => { Assert.Equal(2, b.Segments.Count); Assert.Equal(NonSequentialTerminationReason.DetectorHit, b.TerminationReason); });
    }
    private sealed class Counter : INonSequentialTraceSink { public int Count; public void OnBranch(NonSequentialRayBranch branch) => Count++; }
}

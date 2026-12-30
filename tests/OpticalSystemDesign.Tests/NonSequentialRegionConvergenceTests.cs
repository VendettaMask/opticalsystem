using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using D = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialRegionConvergenceTests
{
    private static DetectorRegion Setup(WorkbenchApplication app)
    {
        app.Modes.SwitchTo(D.OpticalWorkbenchMode.NonSequential);
        app.NonSequential.AddObject(D.NonSequentialObjectKind.SourceRay);
        var id = app.NonSequential.AddObject(D.NonSequentialObjectKind.DetectorRectangle);
        var row = app.NonSequential.GetDocument().Objects.Single(o => o.Id == id);
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(row) with
        {
            Z = 10, Parameters = new D.DetectorRectangleParameters(10, 10, 8, 8, true, true) { UsePixelInterpolation = true }
        });
        return new(id, 8, 8, DetectorChannel.Position);
    }

    [Fact]
    public async Task ConvergenceUsesBatchMeanAcrossSessionReplayAndPathQueries()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var region = Setup(app);
        var quarter = region with { Shape = DetectorRegionShape.Rectangle, Points = [new(3,3), new(3,3)] };
        var path = files.Path("batch.starrdb");
        var read = new D.NonSequentialDetectorViewRequestDto(region.DetectorId, DataType: D.NonSequentialDetectorDataType.PixelPower);
        var analysis = app.NonSequentialAnalysis;
        var request = new D.NonSequentialTraceRunRequestDto(Command: D.NonSequentialTraceCommand.Converge,
            RayDatabasePath: path, RayCountOverride: 10, Convergence: new([new("All", region), new("Corner", quarter, .03)], 150));
        var run = await analysis.TraceAsync(request);
        Assert.Equal(10, run.TracePassCount);
        Assert.True(run.Convergence!.Converged);
        Assert.Equal(1, run.SourcePowerWatts, 11);
        Assert.Equal(.25, run.Convergence.History.Last().Estimates[1].MeanWatts, 11);
        var session = analysis.GetCurrentSession()!;
        Assert.Equal(1, session.PowerRows!.Single(r => r.ObjectId == region.DetectorId).Detected, 11);
        var live = analysis.GetDetectorView(read);
        Assert.Equal(1, live.Values.Sum(), 11);
        Assert.Equal(100, live.Statistics.TotalHits);
        var result = analysis.TraceRegion(read, quarter);
        Assert.Equal(.25, result.Watts, 11);
        Assert.Equal(result.Watts, Assert.Single(result.Paths).Watts, 11);
        Assert.Equal(100, result.Paths[0].Contributions);
        Assert.Equal(8, result.Paths[0].Examples.Count);
        var angle = analysis.TraceRegion(read with { Space = D.NonSequentialDetectorSpace.Angle },
            region with { Channel = DetectorChannel.Angle });
        Assert.Equal(1, angle.Watts, 11);
        Assert.Equal(100, angle.Hits);
        await Assert.ThrowsAsync<InvalidOperationException>(() => analysis.TraceAsync(new(Command: D.NonSequentialTraceCommand.TraceOnly)));
        var quick = await analysis.TraceAsync(request with { OutputMode = D.NonSequentialTraceOutputMode.DetectorOnly, RayDatabasePath = null });
        Assert.Equal(run.TracePassCount, quick.TracePassCount);
        Assert.Equal(run.Convergence.History.SelectMany(b => b.Estimates), quick.Convergence!.History.SelectMany(b => b.Estimates));
        Assert.Equal(live.Values, analysis.GetDetectorView(read).Values);
        Assert.Throws<InvalidOperationException>(() => analysis.TraceRegion(read, region));
        analysis.SelectRayDatabase(path);
        Assert.True(analysis.GetCurrentSession()!.Convergence!.Converged);
        Assert.Equal(1, analysis.GetDetectorView(read).Values.Sum(), 11);
        Assert.Equal(1, analysis.InspectRayDatabase(path).Paths.Sum(p => p.TotalPowerWatts), 11);
        using var stream = File.OpenRead(path);
        using var reader = new NonSequentialRayDatabaseReader(stream);
        Assert.Equal(100, reader.ReadBranches().Select(b => b.Id).Distinct().Count());
    }

    [Fact]
    public async Task DuplicateWavelengthRowsShareThePowerBinAcrossViewerAndPaths()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var region = Setup(app);
        app.NonSequential.UpdateWavelengths([new(0, "green", 550, 1, true), new(1, "same", 550, 1, false)]);
        var service = app.NonSequentialAnalysis;
        await service.TraceAsync(new(RayDatabasePath: files.Path("alias.starrdb"), RayCountOverride: 10));
        var view = service.GetDetectorView(new(region.DetectorId, WavelengthNumber: 2));
        var trace = service.TraceRegion(view.RegionRequest!, region with { WavelengthNumber = 2 });
        Assert.Equal(1, trace.Watts, 12);
        Assert.Equal(trace.Watts, view.RegionPower.Sum(), 12);
        Assert.Equal(trace.Watts, view.Statistics.TotalPowerWatts, 12);
        Assert.Equal(10, view.Statistics.TotalHits);
    }

    [Fact]
    public async Task RegionKeepsViewFilterAndRejectsOverwrittenDatabaseFromSameScene()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var region = Setup(app);
        var path = files.Path("same.starrdb");
        var service = app.NonSequentialAnalysis;
        await service.TraceAsync(new(RayDatabasePath: path));
        var view = service.GetDetectorView(new(region.DetectorId));
        service.SelectRayDatabase(path, "D999");
        Assert.Equal(1, service.TraceRegion(view.RegionRequest!, region).Watts, 12);
        var replacement = files.Path("replacement.starrdb");
        await service.TraceAsync(new(RayDatabasePath: replacement, RayCountOverride: 3));
        File.Copy(replacement, path, overwrite: true);
        Assert.Throws<InvalidOperationException>(() => service.TraceRegion(view.RegionRequest!, region));
        Assert.Equal(1, view.RegionPower.Sum(), 12);
    }

    [Fact]
    public async Task DarkSelectionCannotPassAndOrdinaryAppendStillAccumulates()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var region = Setup(app);
        var off = region with { Shape = DetectorRegionShape.Circle, Points = [new(0,0),new(1,0)] };
        var service = app.NonSequentialAnalysis;
        var run = await service.TraceAsync(new(Command: D.NonSequentialTraceCommand.Converge, RayCountOverride: 2,
            Convergence: new([new("Power", region), new("Dark", off)], 25), OutputMode: D.NonSequentialTraceOutputMode.DetectorOnly));
        Assert.False(run.Convergence!.Converged);
        Assert.Equal(12, run.TracePassCount);
        Assert.Null(run.Convergence.History.Last().Estimates.Last().RelativeError);
        Assert.Equal(0, run.Convergence.History.Last().Streak);
        await service.TraceAsync(new(RayDatabasePath: files.Path("first.starrdb")));
        await service.TraceAsync(new(Command: D.NonSequentialTraceCommand.TraceOnly, RayDatabasePath: files.Path("second.starrdb")));
        Assert.Equal(2, service.GetCurrentSession()!.DetectorPowerWatts, 11);
        Assert.Equal(2, service.GetCurrentSession()!.PowerRows!.Single(r => r.ObjectId is null).Detected, 11);
    }

    [Fact]
    public void IndependentThresholdsResetAllTargetsOnNinthBatchAndRecoverOnTwelfth()
    {
        var src = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay);
        var det = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            { Parameters = new DetectorRectangleParameters(10,10,8,8) };
        var doc = new NonSequentialDocument("case", [new("green", 550, 1, true)], [src,det]);
        var all = new DetectorRegion(det.Id,8,8,DetectorChannel.Position);
        var area = all with { Shape = DetectorRegionShape.Polygon, Points = [new(0,0), new(3,0), new(0,3)] };
        Assert.True(area.Contains(1,2));
        Assert.False(area.Contains(4,4));
        var run = new NonSequentialConvergence(doc, new([new("All",all), new("Area",area,.0105)], 32), [src.Id], 1);
        for (int i = 1; i <= 12; i++)
        {
            run.Observe(null!, 0, new(det.Id,DetectorChannel.Position,1,0, i == 9 ? 1.1 : 1));
            run.Observe(null!, 0, new(det.Id,DetectorChannel.Position,1,63, i == 9 ? .9 : 1));
            var check = run.CompleteBatch();
            Assert.Equal(i switch { 8 => 1, 10 => 1, 11 => 2, 12 => 3, _ => 0 }, check.Streak);
            Assert.Equal(i == 12, run.Finished);
        }
    }

    [Fact]
    public void ExactSelectionIsolatesDirectTransmissionThroughTwoMillimeterGlassPlate()
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay);
        var plate = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        {
            LocalCoordinateSystem = new(new(0, 0, 5)),
            Parameters = new BoxParameters(20, 20, 2, "N-BK7")
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new(new(0, 0, 10)),
            Parameters = new DetectorRectangleParameters(20, 20, 8, 8)
        };
        var doc = new NonSequentialDocument("plate", [new("d", 587.6, 1, true)], [source, plate, detector]);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(SplitFresnelRays: true));
        var broad = NonSequentialPathFilter.Parse("SEQ(Q1,T2,T2,D3)").Bind(doc);
        var arrivals = trace.Branches.Where(broad).ToArray();
        var paths = NonSequentialPathAnalyzer.Analyze(doc, arrivals);
        var direct = paths.MaxBy(p => p.TotalPowerWatts)!;
        var exact = NonSequentialPathFilter.Parse(direct.FilterExpression).Bind(doc);
        Assert.Equal(3, Assert.Single(trace.Branches, b => exact(b)).Segments.Count);
        Assert.Equal(4, arrivals.Length);
        Assert.Equal(.917066497, direct.TotalPowerWatts, 9);
        Assert.Equal(.918698428, paths.Sum(p => p.TotalPowerWatts), 9);
        var region = NonSequentialRegionAnalyzer.Analyze(doc, new(detector.Id, 8, 8, DetectorChannel.Position), trace.Branches);
        Assert.Equal(4, region.Paths.Count);
        Assert.Equal(trace.Detectors.Single().TotalPowerWatts, region.Watts, 12);
        Assert.Equal(direct.TotalPowerWatts, region.Paths[0].Watts, 12);
    }

    [Fact]
    public void SurfaceLedgerUsesRealSplitEventsEvenWhenDatabaseExcludesEverything()
    {
        var src = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay);
        var splitter = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        {
            LocalCoordinateSystem = new(new(0,0,5)),
            Parameters = new PlaneRectangleParameters(20,20,NonSequentialSurfaceBehavior.Refractive,"Air","N-BK7")
        };
        var doc = new NonSequentialDocument("power", [new("green",550,1,true)], [src,splitter]);
        var ledger = new NonSequentialPowerLedger();
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(PathFilterExpression:"D99", SplitFresnelRays:true) { Ledger = ledger });
        Assert.Empty(result.Branches);
        var surface = ledger.Snapshot().Single(r => r.ObjectId == splitter.Id);
        Assert.Equal(1, surface.Incidences);
        Assert.InRange(surface.Reflected, .03, .05);
        Assert.Equal(1, surface.Transmitted + surface.Reflected, 11);
        Assert.Equal(1, ledger.Snapshot().Single(r => r.ObjectId is null).Escaped, 11);
    }

    [Fact]
    public void PolarSeamAndVoxelLayersPreserveProjectedPower()
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            { LocalCoordinateSystem = new(new(0,0,-2)) };
        var volume = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorVolume) with
            { Parameters = new DetectorVolumeParameters(1,1,1,2,2,3) };
        var doc = new NonSequentialDocument("volume", [new("green",550,1,true)], [source,volume]);
        var run = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var region = new DetectorRegion(volume.Id,2,2,DetectorChannel.Volume);
        var all = NonSequentialRegionAnalyzer.Analyze(doc,region,run.Branches);
        Assert.Equal(3,all.Watts,11);
        Assert.Equal(3,all.Hits);
        var middle = NonSequentialRegionAnalyzer.Analyze(doc, region with { Slice = 2 }, run.Branches);
        Assert.Equal(1, middle.Watts, 11);
        Assert.Equal(0, Assert.Single(Assert.Single(middle.Paths).Examples).Segments[^1].End.Z, 10);
        Assert.Equal(0,NonSequentialRegionAnalyzer.Analyze(doc,region with { Channel = DetectorChannel.Absorption },run.Branches).Watts);
        var polar = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            { Parameters = new DetectorRectangleParameters(20,20,19,36,false) { Polar = new(180,10) } };
        var cap = new NonSequentialDocument("cap", doc.Wavelengths, [polar]);
        var trace = new NonSequentialDocumentTracer().Trace(cap, Optic.CreateBlank().Materials,
            new(DirectRay:new(new(0,0,0), new(0,0,1),550)));
        var seam = new DetectorRegion(polar.Id,19,36,DetectorChannel.Angle, Polar:true,
            Shape:DetectorRegionShape.Rectangle, Points:[new(0,35),new(18,1)]);
        Assert.Equal(3d/36,NonSequentialRegionAnalyzer.Analyze(cap,seam,trace.Branches).Watts,11);
    }
}

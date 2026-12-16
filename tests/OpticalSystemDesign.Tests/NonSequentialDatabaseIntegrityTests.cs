using System.Buffers.Binary;
using System.Security.Cryptography;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialDatabaseIntegrityTests
{
    private static async Task Open(WorkbenchApplication app, string path, NonSequentialDocument? scene = null)
    {
        if (scene is not null)
            await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), path);
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(path);
    }

    [Theory]
    [InlineData(Dto.NonSequentialTraceOutputMode.DetectorOnly)]
    [InlineData(Dto.NonSequentialTraceOutputMode.RayDatabase)]
    public async Task PresentationEditsKeepTraceAndLayoutButPhysicalChangesInvalidateBoth(Dto.NonSequentialTraceOutputMode mode)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var project = files.Path("presentation.staropt");
        var database = mode == Dto.NonSequentialTraceOutputMode.RayDatabase ? files.Path("original.starrdb") : null;
        await Open(app, project, NonSequentialPowerComparisonTests.ComponentScene(0, 0));
        var service = app.NonSequentialAnalysis;
        var detector = app.NonSequential.GetDocument().Objects.Single(o => o.Kind == Dto.NonSequentialObjectKind.DetectorRectangle);
        var query = new Dto.NonSequentialDetectorViewRequestDto(detector.Id);
        var original = NonSequentialOrganizationTests.Update(detector);
        var design = app.NonSequential.GetDesignSceneIdentity();
        var layout = await service.PrepareLayoutSessionAsync();
        var run = await service.TraceAsync(new(mode, RayDatabasePath: database));
        var before = service.GetDetectorView(query);
        Assert.True(before.Statistics.TotalPowerWatts > 0);
        var edited = original with { Name = "Renamed screen", Visible = !original.Visible };
        foreach (var change in new[] { original with { Name = edited.Name }, edited })
        {
            app.NonSequential.UpdateObject(change);
            Assert.NotEqual(design, app.NonSequential.GetDesignSceneIdentity());
            Assert.True(app.Documents.GetSnapshot().IsDirty);
            var session = Assert.IsType<Dto.NonSequentialTraceSessionDto>(service.GetCurrentSession());
            Assert.False(session.IsStale);
            Assert.Equal(run.SessionId, session.Id);
            Assert.Equal(layout.Id, (await service.PrepareLayoutSessionAsync()).Id);
            var view = service.GetDetectorView(query);
            Assert.False(view.IsStale);
            Assert.Equal(change.Name, view.DetectorName);
            Assert.Equal(before.Statistics, view.Statistics);
            Assert.Equal(before.Values.ToArray(), view.Values.ToArray());
        }
        if (database is not null)
        {
            var page = service.GetRayDatabasePage();
            Assert.False(page.IsStale);
            var branch = Assert.Single(page.Branches);
            Assert.Equal(edited.Name, branch.Segments.Last().ObjectName);
            Assert.Equal(edited.Name, service.GetRayDatabaseBranch(database, branch.Id).Branch.Segments.Last().ObjectName);
            var appended = await service.TraceAsync(new(Command: Dto.NonSequentialTraceCommand.TraceOnly));
            Assert.Equal(2, appended.TracePassCount);
            Assert.Equal(2 * before.Statistics.TotalPowerWatts, service.GetDetectorView(query).Statistics.TotalPowerWatts, 12);
            await app.Documents.SaveAsync(project);
            using var reopened = WorkbenchApplication.Create("blank");
            await Open(reopened, project);
            Assert.False(reopened.NonSequentialAnalysis.OpenRayDatabase(database).IsStale);
            var replay = reopened.NonSequentialAnalysis.GetDetectorView(query);
            Assert.Equal(edited.Name, replay.DetectorName);
            Assert.Equal(before.Values.ToArray(), replay.Values.ToArray());
        }
        foreach (var change in new[] { edited with { X = 100 }, edited with { Enabled = false } })
        {
            app.NonSequential.UpdateObject(change);
            Assert.True(service.GetCurrentSession()!.IsStale);
            Assert.True(service.GetCurrentLayoutSession()!.IsStale);
            Assert.Throws<InvalidOperationException>(() => service.GetDetectorView(query));
            Assert.True(app.Documents.Undo());
            Assert.False(service.GetCurrentSession()!.IsStale);
            Assert.False(service.GetCurrentLayoutSession()!.IsStale);
        }
    }

    [Fact]
    public void TraceHashSkipsOnlyPresentationAndOldHeadersStillCheckTheOriginalIdentity()
    {
        var scene = NonSequentialPowerComparisonTests.ComponentScene(0, 0);
        var header = NonSequentialRayDatabaseHeader.Create(scene);
        var legacy = header with { UsesTraceHash = false, SceneHash = NonSequentialSceneHasher.Compute(scene) };
        using var bytes = new MemoryStream();
        using (var writer = new NonSequentialRayDatabaseWriter(bytes, legacy, leaveOpen: true))
            writer.Complete();
        bytes.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(bytes);
        Assert.False(reader.Header.UsesTraceHash);
        Assert.False(reader.IsStale(scene));
        var source = scene.Objects[0];
        scene.ReplaceObjects([source with { DisplayOpacity = .5, Visible = !source.Visible, Name = "New source" }]);
        Assert.Equal(header.SceneHash, header.ComputeCurrentHash(scene));
        Assert.True(reader.IsStale(scene));
        scene.ReplaceObjects([source with { Enabled = false }]);
        Assert.NotEqual(header.SceneHash, header.ComputeCurrentHash(scene));
    }

    [Theory]
    [InlineData(null, 2)]
    [InlineData("E", 0)]
    public async Task ReopenRestoresWholeTraceTotalsEvenWhenAllStoredPathsWereFilteredOut(string? filter, int stored)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var project = files.Path("scene.staropt");
        var path = files.Path("two.starrdb");
        var scene = NonSequentialPowerComparisonTests.ComponentScene(0, 0);
        Dto.NonSequentialTraceSessionDto before;
        using (var app = WorkbenchApplication.Create("blank"))
        {
            await Open(app, project, scene);
            var request = new Dto.NonSequentialTraceRunRequestDto(RandomSeed: 19, PathFilterExpression: filter);
            await app.NonSequentialAnalysis.TraceAsync(request);
            await app.NonSequentialAnalysis.TraceAsync(request with
                { Command = Dto.NonSequentialTraceCommand.TraceOnly, RayDatabasePath = path });
            before = Assert.IsType<Dto.NonSequentialTraceSessionDto>(app.NonSequentialAnalysis.GetCurrentSession());
        }

        using var reopened = WorkbenchApplication.Create("blank");
        await Open(reopened, project);
        var service = reopened.NonSequentialAnalysis;
        Assert.False(service.OpenRayDatabase(path).IsStale);
        var actual = Assert.IsType<Dto.NonSequentialTraceSessionDto>(service.GetCurrentSession());
        Assert.True(actual.HasTraceSummary);
        Assert.False(actual.IsStale);
        Assert.Equal(2, actual.TracePassCount);
        Assert.Equal(19, actual.RandomSeed);
        Assert.Equal(before.Elapsed, actual.Elapsed);
        Assert.Equal(before.SourceObjectIds, actual.SourceObjectIds);
        Assert.Equal(stored, actual.BranchCount);
        Assert.Equal(stored, actual.SegmentCount);
        Assert.Equal(2, actual.SourcePowerWatts);
        Assert.Equal(2, actual.DetectorPowerWatts);
        Assert.Equal(before.DetectorPowerWatts, actual.DetectorPowerWatts);
        Assert.Equal(stored, service.GetRayDatabasePage().Branches.Sum(b => b.Segments.Count));
        Assert.Equal(stored, service.GetDetectorView(new(scene.Objects[1].Id,
            DataType: Dto.NonSequentialDetectorDataType.PixelPower)).Statistics.TotalPowerWatts);
        // Loading the file does not silently authorize a new accumulation configuration.
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TraceAsync(new(
            RandomSeed: 19, Command: Dto.NonSequentialTraceCommand.TraceOnly, PathFilterExpression: filter)));
    }

    [Fact]
    public async Task ExternalSceneReplacementCannotBeRepublishedUnderTheOriginalScene()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        using var other = WorkbenchApplication.Create("blank");
        var scene = NonSequentialPowerComparisonTests.ComponentScene(0, 0);
        var source = scene.Objects[0];
        await Open(app, files.Path("base.staropt"), scene);
        var changed = scene.Clone();
        changed.Replace(source.Id, source with
            { Parameters = ((SourceRayParameters)source.Parameters) with { PowerWatts = .25 } });
        await Open(other, files.Path("other.staropt"), changed);
        var path = files.Path("first.starrdb");
        var replacement = files.Path("replacement.starrdb");
        var next = files.Path("next.starrdb");
        var service = app.NonSequentialAnalysis;
        var first = await service.TraceAsync(new(RayDatabasePath: path));
        var second = await other.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: replacement));
        Assert.Equal(1, first.DetectorPowerWatts);
        Assert.Equal(.25, second.DetectorPowerWatts);
        File.Copy(replacement, path, true);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        Assert.True(service.GetCurrentSession()!.IsStale);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TraceAsync(new(
            Command: Dto.NonSequentialTraceCommand.TraceOnly, RayDatabasePath: next)));
        Assert.False(File.Exists(next));
        Assert.Equal(first.SessionId, service.GetCurrentSession()!.Id);
        Assert.Equal(await File.ReadAllBytesAsync(replacement), await File.ReadAllBytesAsync(path));
        await service.TraceAsync(new(RayDatabasePath: next));
        Assert.Equal(1, service.GetCurrentSession()!.DetectorPowerWatts);
    }

    [Fact]
    public async Task SameLengthAndTimestampCannotHideAChangedDatabaseDuringAppend()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        await Open(app, files.Path("scene.staropt"), NonSequentialPowerComparisonTests.ComponentScene(0, 0));
        var service = app.NonSequentialAnalysis;
        var path = files.Path("first.starrdb");
        var next = files.Path("next.starrdb");
        var first = await service.TraceAsync(new(RayDatabasePath: path));
        var original = File.ReadAllBytes(path);
        var stamp = File.GetLastWriteTimeUtc(path);
        var bytes = original.ToArray();
        var index = checked((int)BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(bytes.Length - 16)));
        var prefix = bytes.AsSpan(0, index).LastIndexOf("SUM1"u8);
        Assert.True(prefix > 0);
        var payload = prefix + 4 + SHA256.HashSizeInBytes;
        var position = bytes.AsSpan(payload, index - payload).IndexOf("\"SourcePowerWatts\":1"u8);
        Assert.True(position >= 0);
        bytes[payload + position + "\"SourcePowerWatts\":"u8.Length] = (byte)'2';
        File.WriteAllBytes(path, bytes);
        Assert.Throws<InvalidDataException>(() => service.SelectRayDatabase(path));
        Assert.Equal(first.SessionId, service.GetCurrentSession()!.Id);
        SHA256.HashData(bytes.AsSpan(payload, index - payload), bytes.AsSpan(prefix + 4, SHA256.HashSizeInBytes));
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.False(service.GetCurrentSession()!.IsStale);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TraceAsync(new(
            Command: Dto.NonSequentialTraceCommand.TraceOnly, RayDatabasePath: next)));
        Assert.False(File.Exists(next));
        Assert.Equal(first.SessionId, service.GetCurrentSession()!.Id);
        Assert.Equal(1, service.GetCurrentSession()!.SourcePowerWatts);
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(next)!, ".next.starrdb.*.tmp"));
    }

    [Fact]
    public async Task SummaryFromAnotherRunCannotBeAttachedToAValidSetOfPaths()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        await Open(app, files.Path("scene.staropt"), NonSequentialPowerComparisonTests.ComponentScene(0, 0));
        var service = app.NonSequentialAnalysis;
        var path = files.Path("original.starrdb");
        var other = files.Path("second.starrdb");
        await service.TraceAsync(new(RayDatabasePath: path));
        var latest = await service.TraceAsync(new(RayDatabasePath: other));
        var first = File.ReadAllBytes(path);
        var second = File.ReadAllBytes(other);
        static int Index(byte[] data) => checked((int)BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(data.Length - 16)));
        var start = first.AsSpan(0, Index(first)).LastIndexOf("SUM1"u8);
        var secondStart = second.AsSpan(0, Index(second)).LastIndexOf("SUM1"u8);
        Assert.True(start > 0 && secondStart > 0);
        var mixed = first[..start].Concat(second[secondStart..Index(second)]).Concat(first[Index(first)..]).ToArray();
        BinaryPrimitives.WriteInt64LittleEndian(mixed.AsSpan(mixed.Length - 16), start + Index(second) - secondStart);
        File.WriteAllBytes(path, mixed);
        using var reader = new NonSequentialRayDatabaseReader(File.OpenRead(path));
        Assert.Single(reader.ReadAllBranches());
        Assert.Throws<OperationCanceledException>(() => reader.GetContentIdentity(new CancellationToken(true)));
        Assert.Throws<InvalidDataException>(() => service.OpenRayDatabase(path));
        Assert.Equal(latest.SessionId, service.GetCurrentSession()!.Id);
    }

    [Fact]
    public async Task LegacyCameraCaptureKeepsUnknownPassCountAndUnchangedPixelPower()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var (detector, _) = await CameraNonSequentialServiceTests.Setup(app);
        var service = app.NonSequentialAnalysis;
        var live = await app.CameraImaging.CaptureNonSequentialDetectorAsync(detector);
        var original = await app.CameraImaging.SimulateAsync(CameraNonSequentialServiceTests.Request(live));
        var path = files.Path("old-camera.starrdb");
        using (var reader = new NonSequentialRayDatabaseReader(File.OpenRead(service.GetCurrentSession()!.RayDatabasePath)))
        using (var writer = new NonSequentialRayDatabaseWriter(File.Create(path), reader.Header))
        {
            foreach (var branch in reader.ReadBranches()) writer.OnBranch(branch);
            writer.Complete();
        }
        service.SelectRayDatabase(path);
        var legacy = await app.CameraImaging.CaptureNonSequentialDetectorAsync(detector);
        Assert.True(legacy.TracePassCountUnknown);
        Assert.Equal(0, legacy.TracePassCount);
        var replayed = await app.CameraImaging.SimulateAsync(CameraNonSequentialServiceTests.Request(legacy));
        Assert.Equal(original.PhotoElectrons, replayed.PhotoElectrons);
        await Assert.ThrowsAsync<InvalidDataException>(() => app.CameraImaging.SimulateAsync(
            CameraNonSequentialServiceTests.Request(live with { TracePassCount = 0 })));
    }

    [Fact]
    public async Task LegacyFileKeepsReadablePathsWithoutInventingTraceCounters()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        var doc = NonSequentialPowerComparisonTests.ComponentScene(0, 0);
        await Open(app, files.Path("scene.staropt"), doc);
        var path = files.Path("legacy.starrdb");
        var materials = Optic.CreateBlank().Materials;
        using (var stream = File.Create(path))
        using (var writer = new NonSequentialRayDatabaseWriter(stream,
                   NonSequentialRayDatabaseHeader.Create(doc, materials: materials)))
        {
            new NonSequentialDocumentTracer().Trace(doc, materials, new(), writer);
            writer.Complete();
        }
        var service = app.NonSequentialAnalysis;
        service.OpenRayDatabase(path);
        var loaded = Assert.IsType<Dto.NonSequentialTraceSessionDto>(service.GetCurrentSession());
        Assert.False(loaded.HasTraceSummary);
        Assert.Equal(0, loaded.TracePassCount);
        Assert.Single(service.GetRayDatabasePage().Branches);
        Assert.Equal(1, service.GetDetectorView(new(doc.Objects[1].Id)).Statistics.TotalPowerWatts);
    }
}

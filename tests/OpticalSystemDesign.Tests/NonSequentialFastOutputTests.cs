using System.Text.Json;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using D = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialFastOutputTests
{
    private static string Example(string name) => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", name);
    private const string Bulk = "Scattering/Bulk scatter.ZMX";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void LaunchWorkersPreserveRayOrderAndRandomStream(bool scatter, bool sobol)
    {
        var doc = ZemaxNonSequentialReader.Read(Example(Bulk)).OpenDocument();
        var source = doc.Objects[0];
        var point = (SourcePointParameters)source.Parameters;
        doc.Replace(source.Id, source with
        {
            Parameters = point with
            {
                ConeHalfAngleDegrees = 17,
                Physics = (point.Physics ?? new()) with { UseSobolSampling = sobol }
            }
        });
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = scatter, CoherentDetection = true };
        var tracer = new NonSequentialDocumentTracer();
        var mat = Optic.CreateBlank().Materials;
        var request = new NonSequentialDocumentTraceRequest(RandomSeed: 31, RayCountOverride: 2111, MaximumRetainedBranches: 3000)
        { MaximumLaunchWorkers = 1 };
        var serial = tracer.Trace(doc, mat, request);
        var batched = tracer.Trace(doc, mat, request with { MaximumLaunchWorkers = 4 });
        Assert.Equal(2111, serial.Branches.Count);
        Assert.Equal(serial.EnergyBalance, batched.EnergyBalance);
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(serial.Branches).AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(batched.Branches)));
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(serial.Detectors).AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(batched.Detectors)));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "E")]
    public async Task DetectorOnlyAndPublishedDatabaseMatchIndependentReplay(bool coherent, string? filter)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        app.Modes.SwitchTo(D.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(Example(Bulk));
        if (coherent) app.NonSequential.UpdatePhysicsSettings(false, true);
        var service = app.NonSequentialAnalysis;
        var detector = app.NonSequential.GetDocument().Objects.Single(o => o.Parameters is D.DetectorRectangleParameters);
        var query = new D.NonSequentialDetectorViewRequestDto(detector.Id,
            DataType: coherent ? D.NonSequentialDetectorDataType.CoherentPower : D.NonSequentialDetectorDataType.PixelPower);
        var request = new D.NonSequentialTraceRunRequestDto(RandomSeed: 73, RayCountOverride: 2603, PathFilterExpression: filter);
        var path = files.Path("complete.starrdb");
        var stored = await service.TraceAsync(request with { RayDatabasePath = path });
        var published = service.GetDetectorView(query);
        var quick = request with { OutputMode = D.NonSequentialTraceOutputMode.DetectorOnly };
        var result = await service.TraceAsync(quick);
        Assert.Null(result.RayDatabasePath);
        Assert.Equal(0, result.RayDatabaseBytes);
        Assert.False(service.GetCurrentSession()!.HasRayDatabase);
        Assert.Equal(stored.DetectorPowerWatts, result.DetectorPowerWatts);
        Assert.Equal(stored.SegmentCount, result.SegmentCount);
        Assert.Equal(stored.MatchedBranchCount, result.MatchedBranchCount);
        var live = service.GetDetectorView(query);
        Assert.Equal(published.Values.ToArray(), live.Values.ToArray());
        Assert.Equal(published.Statistics, live.Statistics);
        Assert.Throws<InvalidOperationException>(() => service.GetRayDatabasePage());
        Assert.Throws<InvalidOperationException>(() => service.GetDetectorView(query with { PathFilterExpression = filter is null ? "E" : "" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TraceAsync(request with { Command = D.NonSequentialTraceCommand.TraceOnly }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TraceAsync(quick with { RayDatabasePath = files.Path("bad.starrdb") }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.TraceAsync(quick, new CancellationToken(true)));
        Assert.Equal(result.SessionId, service.GetCurrentSession()!.Id);
        Assert.True(File.Exists(path));
        service.SelectRayDatabase(path, filter);
        var replay = service.GetDetectorView(query);
        Assert.Equal(live.Values.ToArray(), replay.Values.ToArray());
        Assert.Equal(live.Statistics, replay.Statistics);
        await service.TraceAsync(quick);
        app.NonSequential.UpdatePhysicsSettings(false, !coherent);
        Assert.True(service.GetCurrentSession()!.IsStale);
        Assert.Throws<InvalidOperationException>(() => service.GetDetectorView(query));
        await service.TraceAsync(quick with { Command = D.NonSequentialTraceCommand.ClearOnly });
        Assert.Null(service.GetCurrentSession());
    }

    [Theory]
    [InlineData(Bulk, 2603)]
    [InlineData("Ray splitting/Ronchi test.zmx", 80)]
    [InlineData("Coherence Interference and Diffraction/Interference Example 3- Coherence Length Reduces Fringe Visibility.ZMX", 350)]
    [InlineData("Coherence Interference and Diffraction/Interference Example 4- Diffraction Limited Imaging.ZMX", 50)]
    public void BinaryAndLegacyAreLosslessAndOrdered(string name, int rays)
    {
        var doc = ZemaxNonSequentialReader.Read(Example(name)).OpenDocument();
        if (name == Bulk) doc.TraceSettings = doc.TraceSettings with { CoherentDetection = true };
        var mat = Optic.CreateBlank().Materials;
        var trace = new NonSequentialDocumentTracer().Trace(doc, mat,
            new(MaximumRetainedBranches: 100000, RayCountOverride: rays));
        Assert.NotEmpty(trace.Branches);
        Assert.Equal(trace.TotalBranchCount, trace.Branches.Count);
        var original = NonSequentialRayDatabaseHeader.Create(doc, materials: mat);
        foreach (var header in new[] { original, original with { FormatVersion = 6 } })
        {
            using var stream = new MemoryStream();
            using (var writer = new NonSequentialRayDatabaseWriter(stream, header, true))
            {
                foreach (var b in trace.Branches) writer.OnBranch(b);
                writer.Complete();
            }
            stream.Position = 0;
            using var reader = new NonSequentialRayDatabaseReader(stream, true);
            var output = reader.ReadBranches().ToArray();
            Assert.Equal(trace.Branches.Count, output.Length);
            Assert.True(JsonSerializer.SerializeToUtf8Bytes(trace.Branches).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(output)));
            Assert.Equal(trace.Branches[^1].Id, reader.ReadRange(output.Length - 1, 1).Single().Id);
            var bytes = stream.GetBuffer();
            int firstChunk = 52 + BitConverter.ToInt32(bytes, 16);
            bytes[firstChunk + 16] ^= 1;
            Assert.Throws<InvalidDataException>(() => reader.ReadBranches().ToArray());
        }
    }

    [Fact]
    public void BinaryCountsAndTrailingBytesAreBounded()
    {
        Assert.Throws<InvalidDataException>(() => NonSequentialBranchBinary.Decode([], 513));
        Assert.Throws<InvalidDataException>(() => NonSequentialBranchBinary.Decode([], 1));
        var bytes = new byte[38];
        Assert.Throws<InvalidDataException>(() => NonSequentialBranchBinary.Decode(bytes, 1));
        BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, 33);
        Assert.Throws<InvalidDataException>(() => NonSequentialBranchBinary.Decode(bytes, 1));
    }
}

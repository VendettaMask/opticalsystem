using System.Globalization;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialBranchPowerTests(ITestOutputHelper output)
{
    private static string Proof(string file) =>
        Path.Combine(NonSequentialPolarDetectorTests.Root, "validation/rechecks/2026-12-13/led-proof", file);

    private static NonSequentialRayBranch RoundTrip(NonSequentialRayDatabaseHeader header, NonSequentialRayBranch branch)
    {
        using var file = new MemoryStream();
        using var writer = new NonSequentialRayDatabaseWriter(file, header, leaveOpen: true);
        writer.OnBranch(branch);
        writer.Complete();
        file.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(file);
        var stored = Assert.Single(reader.ReadBranches());
        Assert.Same(reader.Header.SceneHash, stored.SourceSceneHash);
        Assert.Equal(reader.Header.SplittingMode, stored.EffectiveSplittingMode);
        return stored;
    }

    private static NonSequentialRayBranch LegacyBranch(NonSequentialRayDatabaseHeader header, NonSequentialRayBranch branch) =>
        RoundTrip(header with { SplittingMode = null }, branch with { EffectiveSplittingMode = null, SourceSceneHash = null });

    private static NonSequentialBranchPowerComparison Read(NonSequentialDocument doc)
    {
        var materials = Optic.CreateBlank().Materials;
        using var file = new MemoryStream();
        var header = NonSequentialRayDatabaseHeader.Create(doc, materials: materials);
        using var writer = new NonSequentialRayDatabaseWriter(file, header, leaveOpen: true);
        var trace = new NonSequentialDocumentTracer().Trace(doc, materials, new(), writer);
        writer.Complete();
        var before = file.ToArray();
        file.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(file);
        var branch = Assert.Single(trace.Branches);
        var result = NonSequentialPowerComparison.ReadBranch(doc, materials, reader, reader.BuildBranchIndex(), branch.Id);
        Assert.Equal(before, file.ToArray());
        Assert.Equal(branch.Segments.Select(s => s.Intensity), result.Segments.Select(s => s.PhysicalPowerWatts));
        Assert.Equal(Assert.Single(trace.Detectors).TotalPowerWatts, result.PhysicalPowerWatts);
        return result;
    }

    [Fact]
    public void DatabaseSeparatesIndependentPhysicalFluxFromNativePhaseReadingsForFiveLedPaths()
    {
        var rows = File.ReadLines(Proof("intervals.csv")).Skip(1).Where(l => l.StartsWith("LED-", StringComparison.Ordinal))
            .ToDictionary(line => line[..line.IndexOf('"')].TrimEnd(','),
                line => double.Parse(line[(line.LastIndexOf('"') + 2)..].Split(',')[0], CultureInfo.InvariantCulture));
        Assert.Equal(12, rows.Count);
        using var controls = JsonDocument.Parse(File.ReadAllText(Path.Combine(NonSequentialPolarDetectorTests.Evidence,
            "native-led-paired", "native-led-paired.json")));
        double physical = 0, comparison = 0;
        Assert.Equal(5, controls.RootElement.GetArrayLength());
        foreach (var row in controls.RootElement.EnumerateArray())
        {
            var actual = Read(NonSequentialPolarDetectorTests.PairedLedDocument(row));
            var angle = row.GetProperty("angle").GetDouble().ToString("G", CultureInfo.InvariantCulture);
            var native = row.GetProperty("rays")[0].GetProperty("segments").EnumerateArray()
                .Skip(1).Select(s => s.GetProperty("intensity").GetDouble()).ToArray();
            Assert.Equal(native.Length, actual.Segments.Count);
            foreach (var segment in actual.Segments)
            {
                Assert.True(rows.Remove($"LED-{angle},{segment.SegmentIndex + 1}", out var expected));
                physical = Math.Max(physical, Math.Abs(expected - segment.PhysicalPowerWatts));
                comparison = Math.Max(comparison, Math.Abs(native[segment.SegmentIndex] - segment.ComparisonPowerWatts));
            }
            Assert.InRange(Math.Abs(actual.ComparisonPowerWatts - native[^1]), 0, 1e-12);
        }
        Assert.Empty(rows);
        output.WriteLine($"LED physical {physical:R}, comparison {comparison:R}");
        Assert.InRange(physical, 0, 1e-12);
        Assert.InRange(comparison, 0, 1e-12);
    }

    [Fact]
    public void AllTwentyDetectorContributionsAnd960PixelsAgreeWithTheirOwnIndependentReadings()
    {
        var rows = File.ReadLines(Proof("pixels.csv")).Skip(1).Select(line => line.Split(','))
            .ToDictionary(f => (int.Parse(f[0]), int.Parse(f[1]), int.Parse(f[2])),
                f => double.Parse(f[3], CultureInfo.InvariantCulture));
        Assert.Equal(960, rows.Count);
        using var native = JsonDocument.Parse(File.ReadAllText(Path.Combine(NonSequentialPolarDetectorTests.Root,
            "validation/rechecks/2026-12-06/continuation/detector-controls/native-detector-components.json")));
        var scenes = native.RootElement.EnumerateArray().Where(r => r.GetProperty("polarized").GetBoolean()).ToArray();
        Assert.Equal(20, scenes.Length);
        double physical = 0, comparison = 0;
        foreach (var row in scenes)
        {
            var flag = row.GetProperty("flag").GetInt32();
            var mirror = row.GetProperty("mirroring").GetInt32();
            var actual = Read(NonSequentialPowerComparisonTests.ComponentScene(flag, mirror));
            var pixels = actual.Pixels.ToDictionary(p => p.PixelNumber);
            var nativePixels = row.GetProperty("pixels");
            Assert.Equal(48, nativePixels.GetArrayLength());
            double sum = 0;
            for (int i = 0; i < 48; i++)
            {
                Assert.True(rows.Remove((mirror, flag, i), out var expected));
                sum += expected;
                var value = pixels.GetValueOrDefault(i + 1);
                physical = Math.Max(physical, Math.Abs(expected - (value?.PhysicalPowerWatts ?? 0)));
                comparison = Math.Max(comparison, Math.Abs(nativePixels[i].GetDouble() - (value?.ComparisonPowerWatts ?? 0)));
            }
            physical = Math.Max(physical, Math.Abs(sum - actual.PhysicalPowerWatts));
            comparison = Math.Max(comparison, Math.Abs(row.GetProperty("power").GetDouble() - actual.ComparisonPowerWatts));
        }
        Assert.Empty(rows);
        output.WriteLine($"Detector physical {physical:R}, comparison {comparison:R}");
        Assert.InRange(physical, 0, 1e-12);
        Assert.InRange(comparison, 0, 1e-12);
    }

    [Fact]
    public void ReplayRejectsAnEditedAnalyzerEvenWhenObjectIdsAreUnchanged()
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        var tracer = new NonSequentialDocumentTracer();
        var trace = tracer.Trace(doc, materials);
        var copy = doc.Clone();
        var original = NonSequentialPowerComparison.Replay(copy, trace, materials).Detectors.Single();
        var detector = copy.Objects[1];
        var p = Assert.IsType<DetectorRectangleParameters>(detector.Parameters);
        copy.Replace(detector.Id, detector with { Parameters = p with { PolarizationComponent = 1 } });
        Assert.Throws<InvalidOperationException>(() => NonSequentialPowerComparison.Replay(copy, trace));
        var updated = NonSequentialPowerComparison.Replay(copy, tracer.Trace(copy, materials)).Detectors.Single();
        Assert.True(Math.Abs(original.PhysicalPowerWatts - updated.PhysicalPowerWatts) > .6);
        Assert.Equal(original.PhysicalPowerWatts, NonSequentialPowerComparison.Replay(doc, trace).Detectors.Single().PhysicalPowerWatts);
    }

    [Theory]
    [InlineData(NonSequentialSplittingMode.SimpleStochastic, true)]
    [InlineData(NonSequentialSplittingMode.SimpleStochastic, false)]
    [InlineData(NonSequentialSplittingMode.None, true)]
    [InlineData(NonSequentialSplittingMode.None, false)]
    public void DatabaseUsesActualModeForDirectAndCopiedBranches(NonSequentialSplittingMode mode, bool direct)
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        var tracer = new NonSequentialDocumentTracer();
        using var file = new MemoryStream();
        var header = NonSequentialRayDatabaseHeader.Create(doc, materials: materials);
        Assert.NotEqual(mode, header.SplittingMode);
        using var writer = new NonSequentialRayDatabaseWriter(file, header, leaveOpen: true);
        var result = tracer.Trace(doc, materials, new(SplittingMode: mode), direct ? writer : null);
        var branch = Assert.Single(result.Branches);
        if (!direct) writer.OnBranch(branch);
        var other = tracer.Trace(doc, materials);
        Assert.Throws<InvalidOperationException>(() => writer.OnBranch(Assert.Single(other.Branches)));
        writer.Complete();
        file.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(file);
        Assert.Equal(mode, reader.Header.SplittingMode);
        Assert.False(reader.Header.TraceSettings.SplitFresnelRays);
        var index = reader.BuildBranchIndex();
        if (mode == NonSequentialSplittingMode.SimpleStochastic)
            Assert.Throws<NotSupportedException>(() =>
                NonSequentialPowerComparison.ReadBranch(doc, materials, reader, index, branch.Id));
        else
            Assert.Equal(result.Detectors.Single().TotalPowerWatts,
                NonSequentialPowerComparison.ReadBranch(doc, materials, reader, index, branch.Id).PhysicalPowerWatts);
    }

    [Fact]
    public void RepeatedLegacyDatabaseCopiesStayUnknownAndCannotEnablePowerComparison()
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        var header = NonSequentialRayDatabaseHeader.Create(doc, materials: materials);
        Assert.Equal(NonSequentialSplittingMode.FullFresnel, header.SplittingMode);
        var trace = new NonSequentialDocumentTracer().Trace(doc, materials, new(SplittingMode: NonSequentialSplittingMode.SimpleStochastic));
        var old = LegacyBranch(header, Assert.Single(trace.Branches));
        Assert.Null(old.EffectiveSplittingMode);
        var copy = RoundTrip(header, old with { });
        Assert.Null(copy.EffectiveSplittingMode);
        using var file = new MemoryStream();
        using var writer = new NonSequentialRayDatabaseWriter(file, header, leaveOpen: true);
        writer.OnBranch(copy);
        writer.Complete();
        file.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(file);
        Assert.Null(reader.Header.SplittingMode);
        var index = reader.BuildBranchIndex();
        var indexed = reader.ReadBranchById(copy.Id, index);
        Assert.NotNull(indexed);
        Assert.Same(reader.Header.SceneHash, indexed.SourceSceneHash);
        Assert.Null(indexed.EffectiveSplittingMode);
        Assert.Throws<NotSupportedException>(() => NonSequentialPowerComparison.ReadBranch(doc, materials, reader, index, copy.Id));
    }

    [Theory]
    [InlineData(NonSequentialSplittingMode.FullFresnel, true)]
    [InlineData(NonSequentialSplittingMode.FullFresnel, false)]
    [InlineData(NonSequentialSplittingMode.None, true)]
    [InlineData(NonSequentialSplittingMode.None, false)]
    [InlineData(NonSequentialSplittingMode.SimpleStochastic, true)]
    [InlineData(NonSequentialSplittingMode.SimpleStochastic, false)]
    public void DatabaseRejectsMixingLegacyAndKnownBranchesInEitherOrder(NonSequentialSplittingMode mode, bool legacyFirst)
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        var header = NonSequentialRayDatabaseHeader.Create(doc, materials: materials);
        var trace = new NonSequentialDocumentTracer().Trace(doc, materials, new(SplittingMode: mode));
        var branch = Assert.Single(trace.Branches);
        var known = RoundTrip(header with { SplittingMode = null }, branch);
        Assert.Equal(mode, known.EffectiveSplittingMode);
        var old = LegacyBranch(header, branch);
        using var file = new MemoryStream();
        using var writer = new NonSequentialRayDatabaseWriter(file, header, leaveOpen: true);
        var first = legacyFirst ? old : known;
        writer.OnBranch(first);
        Assert.Throws<InvalidOperationException>(() => writer.OnBranch(legacyFirst ? known : old));
        Assert.Equal(1, writer.BranchCount);
        Assert.Equal(first.Segments.Count, writer.SegmentCount);
        writer.Complete();
        file.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(file);
        Assert.Equal(first.EffectiveSplittingMode, reader.Header.SplittingMode);
        Assert.Single(reader.ReadBranches());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WriterRejectsOtherSceneBeforeAndAfterBindingEvenWithSameObjectIds(bool fromDatabase)
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        var other = doc.Clone();
        var detector = other.Objects[1];
        var parameters = Assert.IsType<DetectorRectangleParameters>(detector.Parameters);
        other.Replace(detector.Id, detector with { Parameters = parameters with { PolarizationComponent = 1 } });
        var header = NonSequentialRayDatabaseHeader.Create(doc, materials: materials);
        var foreign = NonSequentialRayDatabaseHeader.Create(other, materials: materials);
        Assert.NotEqual(header.SceneHash, foreign.SceneHash);
        var tracer = new NonSequentialDocumentTracer();
        var branch = Assert.Single(tracer.Trace(other, materials).Branches);
        var rejected = fromDatabase ? RoundTrip(foreign, branch) : branch;
        var foreignLegacy = LegacyBranch(foreign, branch);
        using var file = new MemoryStream();
        using var writer = new NonSequentialRayDatabaseWriter(file, header, leaveOpen: true);
        Assert.Throws<InvalidOperationException>(() => writer.OnBranch(rejected));
        Assert.Throws<InvalidOperationException>(() => writer.OnBranch(foreignLegacy));
        Assert.Throws<InvalidOperationException>(() => tracer.Trace(other, materials, new(), writer));
        Assert.Throws<InvalidOperationException>(() => tracer.Trace(other, materials,
            new(OutputMode: NonSequentialTraceOutputMode.RayDatabase, SplittingMode: NonSequentialSplittingMode.SimpleStochastic), writer));
        Assert.Equal(0, file.Length);
        var valid = Assert.Single(tracer.Trace(doc, materials).Branches);
        writer.OnBranch(RoundTrip(header with { SceneHash = header.SceneHash.ToLowerInvariant() }, valid));
        Assert.Throws<InvalidOperationException>(() => writer.OnBranch(rejected with { }));
        Assert.Equal(1, writer.BranchCount);
        writer.Complete();
        file.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(file);
        Assert.False(reader.IsStale(doc, materials));
        Assert.Single(reader.ReadBranches());
    }

    [Fact]
    public void EmptyDatabaseKeepsHeaderModeAndUnattributedManualBranchesUseTheDeclaredMode()
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        var header = NonSequentialRayDatabaseHeader.Create(doc, materials: materials);
        var branch = Assert.Single(new NonSequentialDocumentTracer().Trace(doc, materials).Branches);
        foreach (var mode in new NonSequentialSplittingMode?[] { null, NonSequentialSplittingMode.FullFresnel })
        {
            var declared = header with { SplittingMode = mode };
            using var file = new MemoryStream();
            using var writer = new NonSequentialRayDatabaseWriter(file, declared, leaveOpen: true);
            writer.Complete();
            file.Position = 0;
            using var reader = new NonSequentialRayDatabaseReader(file);
            Assert.Empty(reader.ReadBranches());
            Assert.Equal(mode, reader.Header.SplittingMode);
            var unstamped = branch with { EffectiveSplittingMode = null, SourceSceneHash = null };
            Assert.Equal(mode, RoundTrip(declared, unstamped).EffectiveSplittingMode);
        }
    }

    [Fact]
    public void ReplayChecksTheMaterialModelEvenWhenItsNameDoesNotChange()
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        doc.AmbientMaterial = "test-medium";
        materials.Register(new ConstantIndexMaterial(doc.AmbientMaterial, 1.01));
        var trace = new NonSequentialDocumentTracer().Trace(doc, materials);
        var snapshot = materials.CreateSnapshot();
        materials.Register(new ConstantIndexMaterial(doc.AmbientMaterial, 1.02));
        Assert.Throws<InvalidOperationException>(() => NonSequentialPowerComparison.Replay(doc, trace, materials));
        Assert.Equal(trace.Detectors.Single().TotalPowerWatts,
            NonSequentialPowerComparison.Replay(doc, trace, snapshot).Detectors.Single().PhysicalPowerWatts);
    }

    [Fact]
    public void StochasticOverrideIsRejectedEvenWithOnlyOneAbsorbingHit()
    {
        var doc = NonSequentialPowerComparisonTests.ComponentScene(4, 0);
        var materials = Optic.CreateBlank().Materials;
        var trace = new NonSequentialDocumentTracer().Trace(doc, materials,
            new(SplittingMode: NonSequentialSplittingMode.SimpleStochastic));
        Assert.Single(trace.Branches);
        Assert.Throws<NotSupportedException>(() => NonSequentialPowerComparison.Replay(doc, trace));
        foreach (var mode in new NonSequentialSplittingMode?[] { null, NonSequentialSplittingMode.SimpleStochastic })
        {
            using var file = new MemoryStream();
            var header = NonSequentialRayDatabaseHeader.Create(doc, materials: materials) with { SplittingMode = mode };
            using var writer = new NonSequentialRayDatabaseWriter(file, header, leaveOpen: true);
            // Simulate a legacy record with no per-branch provenance.
            writer.OnBranch(trace.Branches[0] with { EffectiveSplittingMode = null });
            writer.Complete();
            file.Position = 0;
            using var reader = new NonSequentialRayDatabaseReader(file);
            Assert.Equal(mode, reader.Header.SplittingMode);
            Assert.Throws<NotSupportedException>(() =>
                NonSequentialPowerComparison.ReadBranch(doc, materials, reader, reader.BuildBranchIndex(), trace.Branches[0].Id));
        }
    }
}

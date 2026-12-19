using System.IO.Compression;
using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialFilamentTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static string Example => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath == "Reflectors/3 helical lamps with reflectors.ZMX").FilePath;

    [Theory]
    [InlineData(8)]
    [InlineData(-1.25)]
    [InlineData(0)]
    public void FilamentEmissionUsesUniformWirePositionAndIndependentIsotropicDirection(double turns)
    {
        var parameters = new SourceFilamentParameters(5, 2, turns, AnalysisRayCount: 8192);
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceFilament) with
        { Parameters = parameters, LocalCoordinateSystem = new(new(3, 4, 5), 25, -31, 90) };
        var doc = new NonSequentialDocument("filament control", [new("green", 550, 1, true)], [source]);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(MaximumRetainedBranches: 8192));
        Assert.Equal(8192, trace.Branches.Count);
        double positionSum = 0, xSum = 0, ySum = 0, zSum = 0, zSquaredSum = 0;
        foreach (var branch in trace.Branches)
        {
            var p = doc.ToLocalPoint(source.Id, branch.FinalOrigin!.Value);
            var k = doc.ToLocalDirection(source.Id, branch.FinalDirection!.Value);
            var fraction = p.Z / parameters.LengthMillimeters;
            Assert.InRange(fraction, -1e-14, 1 + 1e-14);
            Assert.InRange((p - parameters.Position(Math.Clamp(fraction, 0, 1))).Length, 0, 1e-11);
            Assert.Equal(1, k.Length, 12);
            positionSum += fraction; xSum += k.X; ySum += k.Y; zSum += k.Z; zSquaredSum += k.Z * k.Z;
        }
        Assert.InRange(positionSum / 8192, .48, .52);
        Assert.InRange(xSum / 8192, -.05, .05);
        Assert.InRange(ySum / 8192, -.05, .05);
        Assert.InRange(zSum / 8192, -.05, .05);
        Assert.InRange(zSquaredSum / 8192, 1d / 3 - .025, 1d / 3 + .025);
        Assert.Equal(1, trace.EnergyBalance.EscapedPowerWatts, 12);
        var faces = NonSequentialDisplayGeometry.LocalFaces(doc, source);
        Assert.NotEmpty(faces);
        for (var i = 0; i < faces.Length; i++)
            Assert.InRange(((faces[i][0] + faces[i][1]) / 2 - parameters.Position((double)i / faces.Length)).Length, 0, 1e-12);
    }

    [Fact]
    public void ImportedFilamentConvertsLengthsAndReferenceCoordinatesWithoutScalingTurnsOrPower()
    {
        NonSequentialDocument Import(string unit, double scale)
        {
            var text = FormattableString.Invariant($"""
                MODE NSC
                UNIT {unit}
                WAVM 1 .55 1
                PWAV 1
                SURF 1
                TYPE NONSEQCO
                NSOH NSC_NULL 0 0 frame
                NSOP {10 / scale} {20 / scale} {30 / scale} 0 0 90
                NSOH NSC_SHLX 1 0 wire
                NSOP {1 / scale} 0 0 0 0 0
                NSOD 1 20
                NSOD 2 128
                NSOD 3 2
                NSOD 4 1
                NSOD 5 0
                NSOD 6 {20 / scale}
                NSOD 7 {10 / scale}
                NSOD 8 -1.25
                """);
            var imported = ZemaxNonSequentialReader.Parse(text);
            Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
            var p = Assert.IsType<SourceFilamentParameters>(imported.Document!.Objects[1].Parameters);
            Assert.Equal(20, p.LengthMillimeters); Assert.Equal(10, p.RadiusMillimeters);
            Assert.Equal(-1.25, p.Turns); Assert.Equal(2, p.PowerWatts);
            Assert.InRange((p.Position(.2) - new Vector3D(0, -10, 4)).Length, 0, 1e-12);
            return imported.Document;
        }
        var mm = Import("MM", 1); var cm = Import("CM", 10);
        var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        var a = tracer.Trace(mm, materials).Branches; var b = tracer.Trace(cm, materials).Branches;
        Assert.Equal(a.Count, b.Count);
        foreach (var (x, y) in a.Zip(b))
        { Assert.Equal(x.FinalOrigin, y.FinalOrigin); Assert.Equal(x.FinalDirection, y.FinalDirection); }
        var invalid = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceFilament) with
        { Parameters = new SourceFilamentParameters(RadiusMillimeters: -1) };
        Assert.Throws<InvalidDataException>(() => new NonSequentialDocument("invalid", mm.Wavelengths, [invalid]));
    }

    [Fact]
    public async Task OriginalReflectorsUseNativeFilamentsAcrossWorkspaceEditingAnalysisAndProjectReopen()
    {
        var imported = ZemaxNonSequentialReader.Read(Example);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        Assert.Equal(3, imported.Document!.Objects.Count(o => o.Parameters is SourceFilamentParameters));
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(Example);
        var layout = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        Assert.Equal(108, layout.BranchCount);
        var visual = await app.Visualization.BuildSceneAsync(new Dto.VisualizationRequestDto(Dto.SceneDimension.ThreeDimensional));
        Assert.Equal(3, visual.ThreeDimensional!.Surfaces.Count(s => s.Material == "SOURCE"));
        var source = app.NonSequential.GetDocument().Objects.First(o => o.Kind == Dto.NonSequentialObjectKind.SourceFilament);
        var initial = app.NonSequential.GetDesignSceneIdentity();
        var p = Assert.IsType<Dto.SourceFilamentParameters>(source.Parameters);
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(source) with
        { Parameters = p with { Turns = -2.5, LengthMillimeters = 7 } });
        var changed = app.NonSequential.GetDesignSceneIdentity(); Assert.NotEqual(initial, changed);
        Assert.True(app.Documents.Undo()); Assert.Equal(initial, app.NonSequential.GetDesignSceneIdentity());
        Assert.True(app.Documents.Redo()); Assert.Equal(changed, app.NonSequential.GetDesignSceneIdentity());
        var analysis = await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
            RayDatabasePath: files.Path("filaments.starrdb"), RayCountOverride: 128));
        Assert.True(analysis.DetectorPowerWatts > 0);
        var path = files.Path("filaments.staropt"); await app.Documents.SaveAsync(path);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Null(restored.ZemaxSource);
        var trace = new NonSequentialDocumentTracer().Trace(restored, Optic.CreateBlank().Materials, new(RayCountOverride: 128));
        await app.Documents.OpenAsync(path);
        Assert.Equal(changed, app.NonSequential.GetDesignSceneIdentity());
        var again = new NonSequentialDocumentTracer().Trace((await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!,
            Optic.CreateBlank().Materials, new(RayCountOverride: 128));
        Assert.Equal(JsonSerializer.Serialize(trace.Detectors), JsonSerializer.Serialize(again.Detectors));
        var edited = (Dto.SourceFilamentParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == source.Id).Parameters;
        Assert.Equal(-2.5, edited.Turns); Assert.Equal(7, edited.LengthMillimeters);
        var formatPath = files.Path("filament-format.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: restored), formatPath);
        RejectDowngrade(formatPath);
    }

    [Fact]
    public void OriginalThreeMillionRayBudgetCompletesWithEveryDetectorAndConservedPower()
    {
        var imported = ZemaxNonSequentialReader.Read(Example);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var sourceRays = imported.Document!.Objects.Select(o => o.Parameters).OfType<SourceParameters>().Sum(s => s.AnalysisRayCount);
        Assert.Equal(3_000_000, sourceRays);
        var result = new NonSequentialDocumentTracer().Trace(imported.Document, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        Assert.Equal(3, result.Detectors.Count);
        Assert.All(result.Detectors, d => Assert.True(d.TotalPowerWatts > 0));
        Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            SourceRays = sourceRays,
            result.EnergyBalance,
            result.TotalBranchCount,
            result.TotalSegmentCount,
            Detectors = result.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts })
        }));
    }

    private static void RejectDowngrade(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var originalLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        using var source = new MemoryStream(bytes, 52, originalLength);
        using var inflater = new BrotliStream(source, CompressionMode.Decompress);
        var json = System.Text.Json.Nodes.JsonNode.Parse(inflater)!;
        Assert.InRange(json["FormatVersion"]!.GetValue<int>(), 39, StarOptProjectStore.ProjectFormatVersion);
        json["FormatVersion"] = 38;
        var payload = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
        using var compressed = new MemoryStream();
        using (var compressor = new BrotliStream(compressed, CompressionLevel.Optimal, true)) compressor.Write(payload);
        var header = bytes[..52];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), payload.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), checked((int)compressed.Length));
        System.Security.Cryptography.SHA256.HashData(payload).CopyTo(header, 20);
        Assert.Contains("require STAROPT project version", Assert.Throws<InvalidDataException>(() => StarOptProjectStore.Deserialize(
            header.Concat(compressed.ToArray()).Concat(bytes[(52 + originalLength)..]).ToArray())).Message);
    }
}

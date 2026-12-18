using System.IO.Compression;
using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialGaussianScatteringTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static string BeamSplitter => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath == "Ray splitting/Beam splitter.ZMX").FilePath;

    [Theory]
    [InlineData(.1)]
    [InlineData(.5)]
    [InlineData(5)]
    public void IsotropicSamplingMatchesTheUnitDiskConditionedGaussian(double sigma)
    {
        var face = new NonSequentialGaussianFace(1, 1, sigma, sigma);
        var random = new Random(19); double sum = 0; var inner = 0;
        const int count = 32768;
        for (var i = 0; i < count; i++)
        {
            var k = NonSequentialGaussianScattering.Sample(face, new(0, 0, 1), new(0, 0, 1), random, () => { });
            Assert.Equal(1, k.Length, 12); Assert.InRange(k.Z, 0, 1);
            var r2 = k.X * k.X + k.Y * k.Y; sum += r2;
            if (r2 <= .25) inner++;
        }
        var variance = sigma * sigma;
        var expectedMean = variance - 1 / (Math.Exp(1 / variance) - 1);
        var expectedCdf = (1 - Math.Exp(-.25 / variance)) / (1 - Math.Exp(-1 / variance));
        Assert.InRange(Math.Abs(sum / count - expectedMean), 0, .006);
        Assert.InRange(Math.Abs((double)inner / count - expectedCdf), 0, .012);
    }

    [Fact]
    public void ZeroWidthsAreSpecularAndGrazingScatteringStaysInTheOutgoingHemisphere()
    {
        var delta = new NonSequentialGaussianFace(1, 1, 0, 0);
        var specular = new Vector3D(1, 0, 0); var normal = new Vector3D(0, 0, 1); var random = new Random(53);
        Assert.Equal(specular, NonSequentialGaussianScattering.Sample(delta, specular, normal, random, () => { }));
        Assert.Throws<OperationCanceledException>(() => NonSequentialGaussianScattering.Sample(delta, specular, normal,
            random, () => throw new OperationCanceledException()));
        var singular = new NonSequentialGaussianFace(1, 1, 0, .1, Model: NonSequentialGaussianModel.PlaneOfIncidence);
        var mirror = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        {
            Parameters = new PlaneRectangleParameters(2, 2, NonSequentialSurfaceBehavior.Reflective)
            { GaussianScattering = new([singular]) }
        };
        var inactive = new NonSequentialDocument("inactive singular Gaussian", [new("green", 550, 1, true)], [mirror],
            traceSettings: new() { TraceSurfaceScattering = false });
        inactive.TraceSettings = inactive.TraceSettings with { TraceSurfaceScattering = true };
        Assert.Throws<InvalidDataException>(inactive.Validate);
        Assert.Throws<InvalidDataException>(() => NonSequentialGaussianScattering.Sample(singular, specular, normal, random, () => { }));
        var grazing = new NonSequentialGaussianFace(1, 1, .001, .01, Model: NonSequentialGaussianModel.PlaneOfIncidence);
        for (var i = 0; i < 1024; i++)
        {
            var k = NonSequentialGaussianScattering.Sample(grazing, specular, normal, random, () => { });
            Assert.Equal(1, k.Length, 12); Assert.InRange(k.Z, 0, 1);
        }
    }

    [Fact]
    public void AnisotropicSamplingUsesThePlaneOfIncidenceAndUnchangedDirectionCosineWidths()
    {
        var face = new NonSequentialGaussianFace(1, 1, .03, .15, Model: NonSequentialGaussianModel.PlaneOfIncidence);
        var random = new Random(31); double x = 0, x2 = 0, y = 0, y2 = 0;
        const int count = 32768;
        for (var i = 0; i < count; i++)
        {
            var k = NonSequentialGaussianScattering.Sample(face, new(.5, 0, Math.Sqrt(.75)), new(0, 0, 1), random, () => { });
            x += k.X; y += k.Y; x2 += Math.Pow(k.X - .5, 2); y2 += k.Y * k.Y;
            Assert.InRange(k.Z, 0, 1);
        }
        Assert.InRange(x / count, .499, .501); Assert.InRange(y / count, -.004, .004);
        Assert.InRange(x2 / count, .00043, .00047);
        Assert.InRange(y2 / count, .0108, .0117);
        Assert.Throws<OperationCanceledException>(() => NonSequentialGaussianScattering.Sample(face,
            new(0, 0, 1), new(0, 0, 1), random, () => throw new OperationCanceledException()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(.25)]
    [InlineData(1)]
    public void SharedMirrorTransportAccountsForAbsorptionAndTheGlobalScatteringSwitch(double survival)
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { LocalCoordinateSystem = new(new(0, 0, .5)), Parameters = new SourceRayParameters(LocalDirection: new(0, 0, -1), AnalysisRayCount: 4096) };
        var mirror = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        {
            Parameters = new PlaneRectangleParameters(20, 20, NonSequentialSurfaceBehavior.Reflective)
            { GaussianScattering = new([new(1, 1, .1, .1, Survival: survival, Model: NonSequentialGaussianModel.PlaneOfIncidence)]) }
        };
        var doc = new NonSequentialDocument("Gaussian reflection", [new("green", 550, 1, true)], [source, mirror]);
        var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        var trace = tracer.Trace(doc, materials, new(MaximumRetainedBranches: 4096));
        Assert.Equal(4096, trace.TotalBranchCount);
        Assert.Equal(survival, trace.EnergyBalance.EscapedPowerWatts, 12);
        Assert.Equal(1 - survival, trace.EnergyBalance.AbsorbedPowerWatts, 12);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
        Assert.All(trace.Branches.SelectMany(b => b.Segments), s => Assert.Equal(RayInteractionKind.DiffuseReflection, s.InteractionKind));
        var frame = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Null) with
        { LocalCoordinateSystem = new(new(3, -5, 8), 23, -17, 39) };
        var rotated = new NonSequentialDocument("rotated Gaussian reflection", doc.Wavelengths,
            [frame, source with { ReferenceObjectId = frame.Id }, mirror with { ReferenceObjectId = frame.Id }]);
        var rotatedTrace = tracer.Trace(rotated, materials, new(MaximumRetainedBranches: 4096));
        foreach (var (a, b) in trace.Branches.Zip(rotatedTrace.Branches))
            Assert.InRange((a.FinalDirection!.Value - rotated.ToLocalDirection(frame.Id, b.FinalDirection!.Value)).Length, 0, 1e-11);
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false, UsePolarization = true };
        var disabled = tracer.Trace(doc, materials, new(MaximumRetainedBranches: 4096));
        Assert.Equal(1, disabled.EnergyBalance.EscapedPowerWatts, 12);
        Assert.All(disabled.Branches.SelectMany(b => b.Segments), s => Assert.Equal(RayInteractionKind.Reflected, s.InteractionKind));
        Assert.All(disabled.Branches, b => Assert.Equal(new Vector3D(0, 0, 1), b.FinalDirection));
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = true };
        Assert.Throws<InvalidDataException>(doc.Validate);
    }

    [Fact]
    public async Task KnownGaussianDirectionModelImportsItsActualParametersAndRetainsUnusedSavedSlots()
    {
        var mirror = "NSOH NSC_RECT 0 0 Gaussian mirror\nNSOP 0 0 0 0 0 0 MIRROR\nNSOD 1 10\nNSOD 2 10\n"
            + "NSCS 2 0 4 1 0 1 0 0 0 0\nNSCS 9 0 0 Gaussian_XY.DLL _NONE_\n"
            + "NSCS 9 0 1 .25\nNSCS 9 0 2 .01\nNSCS 9 0 3 .25\n"
            + "NSCS 9 0 4 .05\nNSCS 9 0 5 .25\nNSCS 9 0 6 0\n";
        var text = NonSequentialRaySourceCountTests.Text(4096).Replace("NSOH NSC_DETE", mirror + "NSOH NSC_DETE");
        var imported = ZemaxNonSequentialReader.Parse(text);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var gaussian = imported.Document!.Objects.Single(o => o.Kind == NonSequentialObjectKind.PlaneRectangle).Parameters.GaussianScattering!;
        var face = Assert.Single(gaussian.Faces);
        Assert.Equal(.25, face.Survival); Assert.Equal(.01, face.SigmaP); Assert.Equal(.25, face.SigmaQ);
        Assert.Equal(.05, face.UnusedParameter4); Assert.Equal(.25, face.UnusedParameter5);
        var trace = new NonSequentialDocumentTracer().Trace(imported.Document, Optic.CreateBlank().Materials);
        // This minimal fixture uses Core's unpolarized-power setting. Imported
        // MIRROR now carries its documented thick aluminium substrate.
        var reflection = (Math.Pow(1 - .7, 2) + 49) / (Math.Pow(1 + .7, 2) + 49);
        Assert.Equal(.5 * reflection, trace.EnergyBalance.EscapedPowerWatts, 12);
        Assert.Equal(2 - .5 * reflection, trace.EnergyBalance.AbsorbedPowerWatts, 12);
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("gaussian-model.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: imported.Document), path);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(JsonSerializer.Serialize(gaussian), JsonSerializer.Serialize(restored.Objects[1].Parameters.GaussianScattering));
        RejectDowngrade(path, 62);
        Assert.False(ZemaxNonSequentialReader.Parse(text.Replace("NSCS 2 0 4 1 0 1", "NSCS 2 0 4 .5 0 1")).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(text.Replace("NSCS 2 0 4 1 0 1", "NSCS 2 0 4 1 0 2")).CanApply);
        Assert.True(ZemaxNonSequentialReader.Parse(text.Replace("NSCS 2 0 4 1 0 1", "NSCS 2 0 4 0 0 2")).CanApply);
    }

    [Fact]
    public async Task OriginalBeamSplitterRetainsEveryInactiveGaussianFaceThroughEditingAndNativeReopen()
    {
        var imported = ZemaxNonSequentialReader.Read(BeamSplitter);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var doc = imported.Document!;
        Assert.False(doc.TraceSettings.TraceSurfaceScattering); Assert.True(doc.TraceSettings.UsePolarization);
        Assert.Equal(4, doc.Objects.Sum(o => o.Parameters.GaussianScattering?.Faces.Count ?? 0));
        foreach (var p in doc.Objects.Select(o => o.Parameters).Where(p => p.GaussianScattering is not null))
        {
            Assert.IsType<MeshObjectParameters>(p);
            Assert.Equal(new[] { 1, 2 }, p.GaussianScattering!.Faces.Select(f => f.FaceNumber));
            Assert.All(p.GaussianScattering.Faces, f =>
            { Assert.Equal(.5, f.Fraction); Assert.Equal(.1, f.SigmaP); Assert.Equal(.1, f.SigmaQ); });
        }
        var before = JsonSerializer.Serialize(doc.Objects.Select(o => o.Parameters.GaussianScattering));
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create();
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(BeamSplitter);
        Assert.True((await app.NonSequentialAnalysis.PrepareLayoutSessionAsync()).BranchCount > 0);
        var item = app.NonSequential.GetDocument().Objects.First(o => o.Parameters.GaussianScattering is not null);
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(item) with { Name = "Coated splitter" });
        Assert.NotNull(app.NonSequential.GetDocument().Objects.Single(o => o.Id == item.Id).Parameters.GaussianScattering);
        Assert.True(app.Documents.Undo()); Assert.True(app.Documents.Redo());
        var execution = await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
            RayDatabasePath: files.Path("splitter.starrdb"), RayCountOverride: 128));
        Assert.True(execution.DetectorPowerWatts > 0);
        var path = files.Path("splitter.staropt"); await app.Documents.SaveAsync(path);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Null(saved.ZemaxSource);
        Assert.Equal(before, JsonSerializer.Serialize(saved.Objects.Select(o => o.Parameters.GaussianScattering)));
        var trace = new NonSequentialDocumentTracer().Trace(saved, Optic.CreateBlank().Materials, new(RayCountOverride: 128));
        await app.Documents.OpenAsync(path);
        var again = new NonSequentialDocumentTracer().Trace((await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!,
            Optic.CreateBlank().Materials, new(RayCountOverride: 128));
        Assert.Equal(JsonSerializer.Serialize(trace.Detectors), JsonSerializer.Serialize(again.Detectors));
        RejectDowngrade(path, 63);
        saved.TraceSettings = saved.TraceSettings with { TraceSurfaceScattering = true };
        Assert.Throws<InvalidDataException>(saved.Validate);
    }

    [Fact]
    public void OriginalBeamSplitterCompletesTheSavedRayBudgetAndConservesPower()
    {
        var imported = ZemaxNonSequentialReader.Read(BeamSplitter);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var result = new NonSequentialDocumentTracer().Trace(imported.Document!, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        Assert.True(result.EnergyBalance.DetectorPowerWatts > 0);
        Assert.True(result.TotalBranchCount > 1);
        Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            SourceRays = NonSequentialDocumentTracer.SourceRayCount(imported.Document!),
            result.EnergyBalance,
            result.TotalBranchCount,
            result.TotalSegmentCount,
            Detectors = result.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts })
        }));
    }

    [Fact]
    public void InvalidAndUnimplementedScatteringCannotBecomeAnExecutableScene()
    {
        Assert.Throws<InvalidDataException>(() => new NonSequentialGaussianScattering([new(1, 1, double.NaN, .1)]));
        Assert.Throws<InvalidDataException>(() => new NonSequentialGaussianScattering([new(1, 1, .1, .1), new(1, 1, .1, .1)]));
        var faces = new[] { new NonSequentialGaussianFace(1, 1, .1, .1) };
        var config = new NonSequentialGaussianScattering(faces); faces[0] = new(1, .5, 2, 2);
        Assert.Equal(1, config.Faces[0].Fraction);
        Assert.Throws<NotSupportedException>(() => ((IList<NonSequentialGaussianFace>)config.Faces)[0] = faces[0]);
        var absentFace = ZemaxZmxReader.Decode(File.ReadAllBytes(BeamSplitter)).Replace("NSCS 2 0 2 ", "NSCS 2 999 2 ");
        Assert.Contains(ZemaxNonSequentialReader.Parse(absentFace, assetDirectory: Path.GetDirectoryName(BeamSplitter)).Diagnostics,
            d => d.Blocking && d.Message.Contains("网格面不存在"));
        var mixed = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == "Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX");
        var imported = ZemaxNonSequentialReader.Read(mixed.FilePath);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        Assert.Equal(new OpticalSystemDesign.Core.Backend.Vector3D(0, 0, 1),
            Assert.IsType<SourceRayParameters>(imported.Document!.Objects.First().Parameters).Direction);
        var modified = ZemaxZmxReader.Decode(File.ReadAllBytes(mixed.FilePath)).Replace("Gaussian_XY.DLL", "Unimplemented.DLL");
        Assert.Contains(ZemaxNonSequentialReader.Parse(modified).Diagnostics,
            d => d.Blocking && d.Code == "UnmappedObjectRecord");
    }

    internal static void RejectDowngrade(string path, int expectedVersion = 41)
    {
        var bytes = File.ReadAllBytes(path);
        var compressedLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        using var source = new MemoryStream(bytes, 52, compressedLength);
        using var inflater = new BrotliStream(source, CompressionMode.Decompress);
        var json = System.Text.Json.Nodes.JsonNode.Parse(inflater)!;
        Assert.Equal(expectedVersion, json["FormatVersion"]!.GetValue<int>()); json["FormatVersion"] = expectedVersion - 1;
        var payload = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
        using var compressed = new MemoryStream();
        using (var compressor = new BrotliStream(compressed, CompressionLevel.Optimal, true)) compressor.Write(payload);
        var header = bytes[..52];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), payload.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), checked((int)compressed.Length));
        System.Security.Cryptography.SHA256.HashData(payload).CopyTo(header, 20);
        Assert.Contains($"version {expectedVersion}", Assert.Throws<InvalidDataException>(() => StarOptProjectStore.Deserialize(
            header.Concat(compressed.ToArray()).Concat(bytes[(52 + compressedLength)..]).ToArray())).Message);
    }
}

using System.IO.Compression;
using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialIdealCoatingImportTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData("Ray splitting/Twyman-Green.ZMX")]
    [InlineData("Coherence Interference and Diffraction/Interference Example 1- A Simple Interferometer.ZMX")]
    public void SavedSourceRayCountsCompleteInSharedCore(string relative)
    {
        var imported = ZemaxNonSequentialReader.Read(NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == relative).FilePath);
        Assert.True(imported.CanApply);
        var result = new NonSequentialDocumentTracer().Trace(imported.Document!, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        Assert.True(result.EnergyBalance.DetectorPowerWatts > 0);
        Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        Assert.Empty(result.Branches);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            File = relative,
            Rays = imported.Document!.Objects
            .Select(o => o.Parameters).OfType<SourceParameters>().Sum(o => o.AnalysisRayCount),
            result.EnergyBalance,
            result.TotalBranchCount,
            result.TotalSegmentCount
        }));
    }

    [Theory]
    [InlineData("Ray splitting/Twyman-Green.ZMX")]
    [InlineData("Coherence Interference and Diffraction/Interference Example 1- A Simple Interferometer.ZMX")]
    public async Task OriginalInterferometersOpenTraceEditAndReopenThroughTheWorkspace(string relative)
    {
        var example = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == relative);
        var imported = ZemaxNonSequentialReader.Read(example.FilePath);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        Assert.False(imported.Document!.TraceSettings.TraceSurfaceScattering);
        Assert.Contains(imported.Document.Objects, o => o.Parameters is MeshObjectParameters { IdealCoatings: not null });
        using var app = WorkbenchApplication.Create();
        await app.Documents.OpenAsync(example.FilePath);
        var layout = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        Assert.True(layout.BranchCount > 0);
        var dto = app.NonSequential.GetDocument();
        var mesh = dto.Objects.First(o => o.Parameters is Application.Contracts.MeshObjectParameters { IdealCoatings: not null });
        var before = ((Application.Contracts.MeshObjectParameters)mesh.Parameters).IdealCoatings!;
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(mesh) with { Name = "Coated prism" });
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(
            ((Application.Contracts.MeshObjectParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == mesh.Id).Parameters).IdealCoatings));
        var current = app.NonSequential.GetDocument();
        app.NonSequential.UpdateSceneSettings(new(current.Name, current.AmbientMaterial, current.Wavelengths, current.TraceSettings),
            app.NonSequential.GetDesignSceneIdentity(), app.Events.Revision);
        Assert.False(app.NonSequential.GetDocument().TraceSettings.TraceSurfaceScattering);
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var executed = await app.NonSequentialAnalysis.TraceAsync(new(Application.Contracts.NonSequentialTraceOutputMode.RayDatabase,
            RayDatabasePath: files.Path("trace.starrdb"), RayCountOverride: 128));
        Assert.True(executed.DetectorPowerWatts > 0);
        var path = files.Path("interferometer.staropt");
        await app.Documents.SaveAsync(path);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Contains(saved.Objects, o => o.Parameters.IdealCoatings?.RequiresPolarizedTracing == true);
        RejectVersionDowngrade(path, 63);
        Assert.Null(saved.ZemaxSource);
        Assert.False(saved.TraceSettings.TraceSurfaceScattering);
        Assert.Equal(imported.Document.Wavelengths, saved.Wavelengths);
        var tracer = new NonSequentialDocumentTracer();
        var trace = tracer.Trace(saved, Optic.CreateBlank().Materials, new(RayCountOverride: 128));
        Assert.Contains(trace.Detectors, d => d.TotalPowerWatts > 0);
        Assert.InRange(Math.Abs(trace.EnergyBalance.AccountedPowerWatts - trace.EnergyBalance.SourcePowerWatts), 0, 1e-10);
        await app.Documents.OpenAsync(path);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var again = tracer.Trace(restored, Optic.CreateBlank().Materials, new(RayCountOverride: 128));
        Assert.Equal(JsonSerializer.Serialize(trace.Detectors), JsonSerializer.Serialize(again.Detectors));
    }

    [Theory]
    [InlineData(.2, false)]
    [InlineData(.5, false)]
    [InlineData(.8, true)]
    public async Task ExplicitFaceTransmissionOverridesBareFresnelAndPersistsWithoutTheSourceResource(double transmission, bool polarized)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var prism = NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath == "Ray splitting/Twyman-Green.ZMX");
        var asset = Path.Combine(Path.GetDirectoryName(prism.FilePath)!, "..", "Objects", "Polygon Objects", "splitter.pob");
        var resource = files.Path("splitter.pob");
        File.Copy(asset, resource);
        var text = "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\n"
            + "NSOH NSC_SRAY 0 0\nNSOP .1 .2 -5 0 0 0\nNSOD 1 1\nNSOD 2 1\nNSOD 3 1\nNSOD 4 1\nNSOD 5 0\nNSOD 6 0\nNSOD 7 0\nNSOD 8 1\nNSOD 9 0\n"
            + "NSOH NSC_POBJ 0 0 splitter.pob\nNSOP 0 0 0 0 0 0\nNSOD 1 1\nNSOD 2 1\n"
            + FormattableString.Invariant($"NSCS 1 1 I.{transmission * 100:00}\n")
            + "NSOH NSC_DETE 0 0 transmitted\nNSOP 0 0 10 0 0 0 ABSORB\nNSOD 1 5\nNSOD 2 5\nNSOD 3 1\nNSOD 4 1\n"
            + "NSOH NSC_DETE 0 0 reflected\nNSOP 0 0 -10 0 0 0 ABSORB\nNSOD 1 5\nNSOD 2 5\nNSOD 3 1\nNSOD 4 1\n";
        var source = files.Path("control.zmx");
        await File.WriteAllTextAsync(source, text);
        var imported = ZemaxNonSequentialReader.Read(source);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var scene = imported.Document!;
        scene.TraceSettings = scene.TraceSettings with { UsePolarization = polarized, CoherentDetection = polarized };
        var tracer = new NonSequentialDocumentTracer();
        var importedMesh = scene.Objects.Single(o => o.Parameters is MeshObjectParameters);
        var importedParameters = (MeshObjectParameters)importedMesh.Parameters;
        Assert.True(importedParameters.IdealCoatings!.RequiresPolarizedTracing);
        if (!polarized)
        {
            var inactive = tracer.Trace(scene, Optic.CreateBlank().Materials);
            Assert.Equal(1, inactive.Detectors.Single(d => d.DetectorName == "transmitted").TotalPowerWatts, 12);
            Assert.Equal(0, inactive.Detectors.Single(d => d.DetectorName == "reflected").TotalPowerWatts, 12);
            // A user-created coating, unlike an imported polarization-dependent one,
            // also splits the scalar ray. Check exactly the original fractions.
            scene.Replace(importedMesh.Id, importedMesh with
            {
                Parameters = importedParameters with
                { IdealCoatings = new(importedParameters.IdealCoatings.Faces) }
            });
        }
        var trace = tracer.Trace(scene, Optic.CreateBlank().Materials);
        Assert.Equal(transmission, trace.Detectors.Single(d => d.DetectorName == "transmitted").TotalPowerWatts, 12);
        Assert.Equal(1 - transmission, trace.Detectors.Single(d => d.DetectorName == "reflected").TotalPowerWatts, 12);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
        await File.WriteAllTextAsync(source, text.Replace("I.", "UNKNOWN."));
        var unknown = ZemaxNonSequentialReader.Read(source);
        Assert.False(unknown.CanApply);
        Assert.Contains(unknown.Diagnostics, d => d.Blocking && d.Code == "UnmappedObjectRecord");
        var path = files.Path("control.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), path);
        File.Delete(resource);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(JsonSerializer.Serialize(trace.Detectors), JsonSerializer.Serialize(tracer.Trace(restored, Optic.CreateBlank().Materials).Detectors));
        var mesh = scene.Objects.Single(o => o.Parameters is MeshObjectParameters);
        var parameters = (MeshObjectParameters)mesh.Parameters;
        var coatings = parameters.IdealCoatings!;
        Assert.Equal(2, coatings.Faces.Single().FaceNumber);
        Assert.Throws<NotSupportedException>(() => ((IList<NonSequentialIdealFaceCoating>)coatings.Faces).Clear());
        Assert.Throws<InvalidDataException>(() => scene.Replace(mesh.Id, mesh with
        { Parameters = parameters with { IdealCoatings = new([new(999, .5)]) } }));
        var tirScene = scene.Clone();
        tirScene.Replace(mesh.Id, mesh with
        {
            Parameters = parameters with
            { Material = "N-BK7", IdealCoatings = new([new(2, transmission), new(3, transmission)]) }
        });
        var ray = tirScene.Objects.First();
        tirScene.Replace(ray.Id, ray with
        {
            LocalCoordinateSystem = new(new(.1, .2, .05)),
            Parameters = ((SourceRayParameters)ray.Parameters) with { LocalDirection = new(.995, 0, .1) }
        });
        var tir = tracer.Trace(tirScene, Optic.CreateBlank().Materials, new(MaximumSegmentsPerRay: 1));
        var branch = Assert.Single(tir.Branches);
        Assert.Equal(Core.Interactions.RayInteractionKind.TotalInternalReflection, Assert.Single(branch.Segments).InteractionKind);
        Assert.Equal(Assert.Single(branch.Segments).Intensity, branch.FinalIntensity, 12);
        Assert.Equal(1, tir.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Fact]
    public async Task DisabledSurfaceScatteringAloneStillRequiresVersion37()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var scene = new NonSequentialDocument("Scalar", [new("Primary", 550, 1, true)]);
        scene.TraceSettings = scene.TraceSettings with { TraceSurfaceScattering = false };
        var path = files.Path("disabled.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: scene), path);
        RejectVersionDowngrade(path, 37);
    }

    private static void RejectVersionDowngrade(string path, int requiredVersion)
    {
        var bytes = File.ReadAllBytes(path);
        var previousLength = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        using var original = new MemoryStream(bytes, 52, previousLength);
        using var inflater = new BrotliStream(original, CompressionMode.Decompress);
        var json = System.Text.Json.Nodes.JsonNode.Parse(inflater)!;
        Assert.Equal(requiredVersion, json["FormatVersion"]!.GetValue<int>());
        json["FormatVersion"] = requiredVersion - 1;
        var payload = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
        using var compressed = new MemoryStream();
        using (var compressor = new BrotliStream(compressed, CompressionLevel.Optimal, true)) compressor.Write(payload);
        var header = bytes[..52];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), payload.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), checked((int)compressed.Length));
        System.Security.Cryptography.SHA256.HashData(payload).CopyTo(header, 20);
        var downgraded = header.Concat(compressed.ToArray()).Concat(bytes[(52 + previousLength)..]).ToArray();
        Assert.Contains($"version {requiredVersion}", Assert.Throws<InvalidDataException>(() => StarOptProjectStore.Deserialize(downgraded)).Message);
    }

    [Fact]
    public void DisablingSurfaceScatteringPreservesTheModelAndUsesSpecularReflection()
    {
        var doc = NonSequentialBsdfTests.Scene(.5, 512);
        var tracer = new NonSequentialDocumentTracer();
        var diffuse = tracer.Trace(doc, Optic.CreateBlank().Materials);
        Assert.NotNull(diffuse.BsdfStatistics);
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false };
        var specular = tracer.Trace(doc, Optic.CreateBlank().Materials);
        Assert.Null(specular.BsdfStatistics);
        Assert.NotNull(doc.Objects[1].SurfaceBsdf);
        Assert.InRange(Math.Abs(1e-10 - specular.EnergyBalance.DetectorPowerWatts), 0, 1e-22);
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = true };
        Assert.Equal(JsonSerializer.Serialize(diffuse.Detectors), JsonSerializer.Serialize(tracer.Trace(doc, Optic.CreateBlank().Materials).Detectors));
    }

    [Fact]
    public void DuplicateWavelengthBudgetPreservesRowsAndUsesTheDetectorsPhysicalBins()
    {
        var waves = Enumerable.Range(0, 24).Select(i => new NonSequentialWavelength("row " + i, i == 0 ? 632.8 : 550, 1, i == 0)).ToArray();
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { Parameters = new DetectorRectangleParameters(10, 10, 100, 100) };
        var doc = new NonSequentialDocument("duplicate bands", waves, [detector], traceSettings: new(UsePolarization: true));
        Assert.Equal(24, doc.Wavelengths.Count);
        Assert.Equal(100 * 100 * 2 * 18L, NonSequentialFieldBudget.NumericSlots(doc));
        var sparse = new NonSequentialDocument("distinct bands",
            waves.Select((w, i) => w with { Nanometers = 500 + i }).ToArray(),
            [detector with { Parameters = new DetectorRectangleParameters(10, 10, 200, 200) }],
            traceSettings: new(UsePolarization: true));
        sparse.Validate(); // Sparse incoherent Stokes charges occupied cells at runtime.
        sparse.TraceSettings = sparse.TraceSettings with { CoherentDetection = true };
        Assert.Throws<InvalidOperationException>(sparse.Validate); // Dense coherent storage keeps its original guard.
    }
}

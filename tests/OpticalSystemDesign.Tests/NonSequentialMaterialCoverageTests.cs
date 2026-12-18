using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialMaterialCoverageTests
{
    [Fact]
    public async Task ImportedLensletMaterialIsFrozenAndCannotBeReplacedByAnOlderAliasAfterReopen()
    {
        var root = ProductDependencyArchitectureTests.RepositoryRoot();
        var imported = ZemaxNonSequentialReader.Read(Path.Combine(root,
            "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx"));
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics)); var document = imported.Document!;
        var lenslets = (RectangularLensletArrayParameters)document.Objects[2].Parameters;
        Assert.Contains(lenslets.Material, NonSequentialSceneHasher.ReferencedMaterialNames(document));
        Assert.True(document.MaterialSnapshots.ContainsKey(lenslets.Material));
        var registry = new MaterialRegistry(); registry.Register(lenslets.Material, new AbbeMaterial(lenslets.Material, 1.7, 50));
        var request = new NonSequentialDocumentTraceRequest(DirectRay: new(new(0, 0, 0), new(0, 0, 1), 550));
        var trace = new NonSequentialDocumentTracer().Trace(document, registry, request);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("materials.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: document), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var after = new NonSequentialDocumentTracer().Trace(reopened, registry, request);
        Assert.Equal(JsonSerializer.Serialize(trace.Branches), JsonSerializer.Serialize(after.Branches));
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,
            "validation/rechecks/2026-12-06/continuation/projector-rays-segments32/native-projector-rays.json")));
        // The central ray intersects actual cap vertices in this independently
        // refined reference; no polygon interpolation error enters the path.
        var native = reference.RootElement[0].GetProperty("segments").EnumerateArray().Skip(1).ToArray();
        var actual = Assert.Single(trace.Branches).Segments; Assert.Equal(native.Length, actual.Count);
        var opticalPath = 0d;
        for (var i = 0; i < native.Length; i++)
        {
            var n = native[i]; opticalPath += n.GetProperty("pathLength").GetDouble() * n.GetProperty("index").GetDouble();
            Assert.InRange((actual[i].End - new Vector3D(n.GetProperty("x").GetDouble(), n.GetProperty("y").GetDouble(), n.GetProperty("z").GetDouble())).Length, 0, 1e-10);
            Assert.InRange(Math.Abs(actual[i].CumulativeOpticalPathLength - opticalPath), 0, 1e-10);
        }
    }

    [Fact]
    public void UnfrozenLensletSceneIdentityIncludesItsActualOpticalMaterialModel()
    {
        var array = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.RectangularLensletArray) with
        { Parameters = new RectangularLensletArrayParameters(Material: "control") };
        var doc = new NonSequentialDocument("material identity", [new("green", 550, 1, true)], [array]);
        var a = new MaterialRegistry(); a.Register("control", new AbbeMaterial("control", 1.5, 60));
        var b = new MaterialRegistry(); b.Register("control", new AbbeMaterial("control", 1.6, 60));
        Assert.NotEqual(NonSequentialSceneHasher.Compute(doc, a), NonSequentialSceneHasher.Compute(doc, b));
        Assert.NotEqual(NonSequentialSceneHasher.ComputeTrace(doc, a), NonSequentialSceneHasher.ComputeTrace(doc, b));
    }
}

using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialRingArrayTests(ITestOutputHelper output)
{
    [Fact]
    public void RingTransportMatchesIndependentUncompressedNativeDirectionsAndOpticalPaths()
    {
        var root = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation/rechecks/2026-12-05/nsc-completion/ring-ray-controls-double");
        using var references = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "native-ring-rays.json")));
        foreach (var reference in references.RootElement.EnumerateArray())
        {
            var file = reference.GetProperty("status").GetProperty("savedFile").GetString()!;
            var template = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
            { Enabled = false, Parameters = new StandardLensParameters(3, -3, 0, 0, 1, 1, "N-BK7") };
            var layout = new RingArrayLayout(reference.GetProperty("mode").GetInt32(), reference.GetProperty("radius").GetDouble(),
                17, reference.GetProperty("beta").GetDouble(), reference.GetProperty("gamma").GetDouble(), 360, reference.GetProperty("epsilon").GetDouble());
            var array = new NonSequentialObjectDefinition(Guid.NewGuid(), "ring", NonSequentialObjectKind.LensArray, true, true,
                Core.Coordinates.CoordinateSystem.Global, null, null,
                new LensArrayParameters(template.Id, 1, 1, 1, default, new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default, ring: layout));
            var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            { LocalCoordinateSystem = new(new(0, 0, 100)), Parameters = new DetectorRectangleParameters(200, 200, 11, 11) };
            var doc = new NonSequentialDocument("native ray control", [new("green", 550, 1, true)], [template, array, detector],
                traceSettings: new() { UseUnpolarizedFresnel = false, SplitFresnelRays = false });
            var origin = reference.GetProperty("source").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
                new(DirectRay: new(new(origin[0], origin[1], origin[2]), new(0, 0, 1), 550)));
            var actual = Assert.Single(trace.Branches).Segments;
            var native = reference.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            Assert.Equal(native.Length, actual.Count);
            double maxPosition = 0, maxDirection = 0, maxPath = 0, path = 0;
            for (var i = 0; i < native.Length; i++)
            {
                var n = native[i];
                Vector3D V(JsonElement row, string x, string y, string z) => new(row.GetProperty(x).GetDouble(), row.GetProperty(y).GetDouble(), row.GetProperty(z).GetDouble());
                maxPosition = Math.Max(maxPosition, (actual[i].End - V(n, "x", "y", "z")).Length);
                if (i + 1 < native.Length) maxDirection = Math.Max(maxDirection, (actual[i].OutgoingDirection - V(native[i + 1], "l", "m", "n")).Length);
                path += n.GetProperty("pathLength").GetDouble() * n.GetProperty("index").GetDouble();
                maxPath = Math.Max(maxPath, Math.Abs(actual[i].CumulativeOpticalPathLength - path));
            }
            output.WriteLine(JsonSerializer.Serialize(new { file, maxPosition, maxDirection, maxPath }));
            Assert.InRange(maxPosition, 0, 1e-10);
            Assert.InRange(maxDirection, 0, 1e-12);
            Assert.InRange(maxPath, 0, 1e-10);
        }
    }
    [Fact]
    public async Task ImportedSpiralHasCompleteLiveGeometryAndRetainsEditedRadiusAndAllInstancesOnReopen()
    {
        var root = ProductDependencyArchitectureTests.RepositoryRoot();
        var imported = ZemaxNonSequentialReader.Read(Path.Combine(root,
            "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX"));
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var doc = imported.Document!;
        var item = doc.Objects.Single(o => o.Parameters is LensArrayParameters);
        var array = (LensArrayParameters)item.Parameters;
        Assert.Equal(20, array.Placements.Count);
        Assert.Equal(new Vector3D(2, 0, 0), array.Placements[0].Origin);
        Assert.InRange(array.Placements[19].Origin.Length, 4.84999999999, 4.85000000001);
        Assert.NotEmpty(NonSequentialDisplayGeometry.LocalFaces(doc, item));
        var changed = new LensArrayParameters(array.TemplateId, array.CountX, 1, 1, default,
            new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default, ring: array.Ring! with { Radius = 2.1 });
        doc.Replace(item.Id, item with { Parameters = changed });
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("spiral.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 65);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(JsonSerializer.Serialize(changed), JsonSerializer.Serialize(Assert.IsType<LensArrayParameters>(reopened.FindObject(item.Id).Parameters)));
        Assert.Equal(NonSequentialDisplayGeometry.LocalFaces(doc, doc.FindObject(item.Id)).Count(),
            NonSequentialDisplayGeometry.LocalFaces(reopened, reopened.FindObject(item.Id)).Count());
        Assert.Equal(NonSequentialSceneHasher.Compute(doc), NonSequentialSceneHasher.Compute(reopened));
    }

    [Theory]
    [InlineData(10, -1)]
    [InlineData(-10, 1)]
    public void SphericalRingPointsTowardPositiveRadiusCenterAndAwayFromNegativeRadiusCenter(double radius, int xSign)
    {
        var frame = new RingArrayLayout(1, radius, 17, 30, 0, 360, 0).CreatePlacements(4)[0];
        Assert.Equal(5, frame.Origin.X, 12);
        Assert.Equal(radius * (1 - Math.Cos(Math.PI / 6)), frame.Origin.Z, 12);
        var axis = frame.ToGlobalDirection(new(0, 0, 1));
        Assert.Equal(xSign * .5, axis.X, 12);
        Assert.Equal(Math.Cos(Math.PI / 6), axis.Z, 12);
    }

    [Fact]
    public void RingStepsAtCompleteTurnsAndKeepsTheOriginalOverlapRejection()
    {
        var frames = new RingArrayLayout(0, 2, 7, 0, 30, 720, 2).CreatePlacements(12);
        Assert.Equal(2, frames[5].Origin.Length, 12);
        Assert.Equal(4, frames[6].Origin.Length, 12);
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        { Parameters = new StandardLensParameters(0, 0, 0, 0, 1, 1, "N-BK7"), Enabled = false };
        var ring = new NonSequentialObjectDefinition(Guid.NewGuid(), "ring", NonSequentialObjectKind.LensArray, true, true,
            Core.Coordinates.CoordinateSystem.Global, null, null,
            new LensArrayParameters(lens.Id, 10, 1, 1, default, new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default,
                ring: new(0, 1, 0, 0, 0, 360, 0)));
        Assert.Throws<NotSupportedException>(() => new NonSequentialDocument("overlap", [new("green", 550, 1, true)], [lens, ring]));
    }
}

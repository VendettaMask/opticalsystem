using System.Globalization;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialConcaveExtrusionTests(ITestOutputHelper output)
{
    private static readonly (double X, double Y)[] C = [(-3, -3), (3, -3), (3, -1), (-1, -1), (-1, 1), (3, 1), (3, 3), (-3, 3)];
    private static string Contour(IEnumerable<(double X, double Y)> points) => string.Join('\n', points.Select(p =>
        FormattableString.Invariant($"LIN {p.X:R} {p.Y:R}")));

    internal static ZemaxNscImportResult Import(string contour, double length = 2, double sx = 1, double sy = 1,
        double dx = 0, double dy = 0, string material = "", string unit = "MM", string reference = "profile.uda")
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        File.WriteAllText(files.Path(reference), contour);
        var text = $"MODE NSC\nUNIT {unit}\nWAVM 1 .55 1\nSURF 1\nTYPE NONSEQCO\n"
            + $"NSOH NSC_EXTR 0 0 {reference}\nNSOP 0 0 0 0 0 0 {material}\n"
            + string.Join('\n', new[] { length, sx, sy, sx, sy, dx, dy }.Select((p, i) =>
                $"NSOD {i + 1} {p.ToString("R", CultureInfo.InvariantCulture)} 0"));
        return ZemaxNonSequentialReader.Parse(text, assetDirectory: Path.GetDirectoryName(files.Path(reference)));
    }

    private static NonSequentialDocument RequireScene(ZemaxNscImportResult import)
    { Assert.True(import.CanApply, string.Join('\n', import.Diagnostics)); return import.Document!; }

    [Fact]
    public void HeaderOnlyContourNamesWithSpacesResolveAsOnePortableAsset()
    {
        var import = Import(Contour(C), reference: "new concave outline.uda");
        var doc = RequireScene(import);
        Assert.Equal("new concave outline.uda", Assert.Single(import.Assets).Reference);
        Assert.Single(doc.MeshAssets);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ConcaveCapsPreserveNotchesWindingAndExactVolume(bool reverse, bool zeroTerminator)
    {
        var doc = RequireScene(Import(Contour(reverse ? C.Reverse() : C) + (zeroTerminator ? "\n0 0\n0 0\n" : "\nBRK\n")));
        var mesh = Assert.Single(doc.MeshAssets);
        Assert.True(mesh.IsClosed && mesh.IsManifold && mesh.IsConnected && mesh.IsOrientable);
        Assert.False(mesh.HasSelfIntersections); Assert.Equal(56, mesh.SignedVolumeCubicMillimeters, 10);
        var item = doc.Objects.Single(); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        foreach (var (x, y, inside) in new[] { (-2d, 0d, true), (2d, 2d, true), (2d, -2d, true), (0d, 0d, false), (2d, 0d, false), (4d, 2d, false) })
        {
            var front = scene.IntersectObject(item.Id, new(new(x, y, -1), new(0, 0, 1), 550));
            if (!inside) { Assert.Null(front); continue; }
            Assert.NotNull(front); Assert.Equal(1, front.DistanceMillimeters, 11); Assert.Equal(1, front.FaceNumber);
            Assert.True(front.Entering); Assert.Equal(-1, front.Normal.Z, 11);
            var back = scene.IntersectObject(item.Id, new(new(x, y, 1), new(0, 0, 1), 550));
            Assert.NotNull(back); Assert.Equal(1, back.DistanceMillimeters, 11); Assert.Equal(2, back.FaceNumber);
            Assert.False(back.Entering); Assert.Equal(1, back.Normal.Z, 11);
        }
        var wall = scene.IntersectObject(item.Id, new(new(0, 0, 1), new(-1, 0, 0), 550))!;
        Assert.Equal(-1, wall.Position.X, 11); Assert.True(wall.Entering); Assert.Equal(3, wall.FaceNumber);
        Assert.Equal(1, wall.Normal.X, 11);
    }

    [Theory]
    [InlineData("MM", 1d)]
    [InlineData("IN", 25.4d)]
    public void ScalingDecenterAndRigidFramesKeepPhysicalCapsAndSlantedWalls(string unit, double mm)
    {
        var doc = RequireScene(Import(Contour(C), sx: 2, sy: 3, dx: 4, dy: -2, unit: unit));
        Assert.Equal(336 * Math.Pow(mm, 3), doc.MeshAssets.Single().SignedVolumeCubicMillimeters, 6);
        var item = doc.Objects.Single() with { LocalCoordinateSystem = new(new(100, -40, 70), 17, 29, -31) };
        doc.Replace(item.Id, item); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        RealRay Ray(Vector3D p, Vector3D d) => new(doc.ToWorldPoint(item.Id, mm * p), doc.ToWorldDirection(item.Id, d), 550);
        var front = scene.IntersectObject(item.Id, Ray(new(-4, 0, -1), new(0, 0, 1)))!;
        Assert.Equal(mm, front.DistanceMillimeters, 9); Assert.Equal(1, front.FaceNumber);
        // The back contour is shifted by (4,-2); the open C stays open at both ends.
        Assert.Null(scene.IntersectObject(item.Id, Ray(new(4, -2, 3), new(0, 0, -1))));
        var back = scene.IntersectObject(item.Id, Ray(new(0, -2, 3), new(0, 0, -1)))!;
        Assert.Equal(mm, back.DistanceMillimeters, 9); Assert.Equal(2, back.FaceNumber);
        var side = scene.IntersectObject(item.Id, Ray(new(5, 0, 1), new(-1, 0, 0)))!;
        var local = doc.ToLocalPoint(item.Id, side.Position) / mm;
        Assert.Equal(0, local.X, 9); Assert.Equal(1, local.Z, 9); Assert.Equal(3, side.FaceNumber);
    }

    [Fact]
    public async Task ConcaveGlassPrismTracesInsideOutsideAndAfterNativeSaveWithoutSourceResources()
    {
        var doc = RequireScene(Import(Contour(C), material: "N-BK7"));
        var original = doc.Objects.Single();
        doc = new(doc.Name, doc.Wavelengths, doc.Objects, meshAssets: doc.MeshAssets,
            traceSettings: new() { SplitFresnelRays = false, UseUnpolarizedFresnel = false });
        var materials = Optic.CreateBlank().Materials;
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("concave.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(doc.MeshAssets.Single().Sha256, restored.MeshAssets.Single().Sha256);
        foreach (var scene in new[] { doc, restored })
        {
            foreach (var (origin, expectedSegments) in new[] { (new Vector3D(-2, 0, -1), 2), (new Vector3D(-2, 0, 1), 1), (new Vector3D(0, 0, -1), 0) })
            {
                var trace = new NonSequentialDocumentTracer().Trace(scene, materials, new(DirectRay: new(origin, new(0, 0, 1), 550)));
                Assert.Equal(expectedSegments, trace.TotalSegmentCount);
                Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 11);
                Assert.All(trace.Branches.SelectMany(b => b.Segments), s => Assert.Equal(original.Id, s.ObjectId));
                if (origin.Z == 1)
                    Assert.Equal(materials.Resolve("N-BK7").RefractiveIndex(550),
                        trace.Branches.Single().Segments.Single().CumulativeOpticalPathLength, 10);
            }
        }
    }

    [Fact]
    public void ConcavePrismParticipatesInNativeBooleanIntersectionWithoutFillingTheNotch()
    {
        var imported = RequireScene(Import(Contour(C)));
        var prism = imported.Objects.Single() with { Enabled = false };
        var box = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        { Enabled = false, LocalCoordinateSystem = new(new(0, 0, 1)), Parameters = new BoxParameters(5, 5, 2) };
        var boolean = new NonSequentialObjectDefinition(Guid.NewGuid(), "intersection", NonSequentialObjectKind.BooleanSolid, true, true,
            Core.Coordinates.CoordinateSystem.Global, null, null, new BooleanSolidParameters("A&B", [prism.Id, box.Id]));
        var doc = new NonSequentialDocument("concave intersection", imported.Wavelengths, [prism, box, boolean], meshAssets: imported.MeshAssets);
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        Assert.Null(scene.Intersect(new(new(0, 0, -1), new(0, 0, 1), 550)));
        var front = scene.Intersect(new(new(-2, 0, -1), new(0, 0, 1), 550))!;
        Assert.Equal(boolean.Id, front.ObjectId); Assert.True(front.Entering); Assert.Equal(0, front.Position.Z, 11);
        var wall = scene.Intersect(new(new(0, 0, 1), new(-1, 0, 0), 550))!;
        Assert.Equal(-1, wall.Position.X, 11); Assert.True(wall.Entering); Assert.Equal(1, wall.Normal.X, 11);
    }

    [Fact]
    public void StraightThroughCollinearVerticesDoNotCreateCracksOrExtraFaces()
    {
        var points = new (double, double)[] { (-3, -3), (1, -3), (3, -3), (3, -1), (-1, -1), (-1, 1), (3, 1), (3, 3), (-3, 3) };
        var doc = RequireScene(Import(Contour(points)));
        Assert.Equal(56, doc.MeshAssets.Single().SignedVolumeCubicMillimeters, 10);
        Assert.Equal(28, doc.MeshAssets.Single().TriangleCount);
    }

    [Theory]
    [InlineData("LIN -2 -2\nLIN 2 2\nLIN -2 2\nLIN 2 -2", "自相交")]
    [InlineData("LIN -2 -2\nLIN 2 -2\nLIN -2 -2\nLIN 2 2\nLIN -2 2", "轮廓")]
    [InlineData("LIN 1 1\nLIN 1 1\nLIN 3 1\nLIN 3 3\nLIN 1 3", "重复")]
    [InlineData("LIN 1 1\nLIN 3 1\nLIN 2 1\nLIN 2 3\nLIN 1 3", "轮廓")]
    [InlineData("LIN 1 1\nLIN 2 1\nLIN 3 1", "重叠")]
    [InlineData("LIN -2 -2\nLIN 2 -2\nLIN 2 2\nBRK\nLIN 3 3\nLIN 4 3\nLIN 4 4", "多个轮廓")]
    [InlineData("LIN -2 -2\nLIN 2 -2\nLIN 2 2\n0 0\nLIN 3 3", "多个轮廓")]
    public void InvalidAndMultipleContoursRemainBlocked(string contour, string reason)
    {
        var import = Import(contour); Assert.False(import.CanApply); Assert.Null(import.Document);
        Assert.Contains(import.Diagnostics, d => d.Blocking && d.Message.Contains(reason));
    }

    [Fact]
    public void OriginRecordsTerminateContoursInsteadOfInventingAnAdditionalVertex()
    {
        var doc = RequireScene(Import("LIN 0 0\nLIN 2 0\nLIN 2 2\nLIN 0 2\nLIN 0 0\n0 0"));
        Assert.Equal(4, doc.MeshAssets.Single().SignedVolumeCubicMillimeters, 11);
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        Assert.Null(scene.Intersect(new(new(.2, .2, -1), new(0, 0, 1), 550)));
        Assert.NotNull(scene.Intersect(new(new(1.5, 1.5, -1), new(0, 0, 1), 550)));
    }

    [Fact]
    public void OriginalLetterCGeometryMapsWithTheLiveReflectiveGratingBoundary()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Geometry Creation",
            "Boolean Example 3-  a diffractive scattering Boolean object.ZMX");
        var import = ZemaxNonSequentialReader.Read(path);
        Assert.IsType<MeshObjectParameters>(import.Objects[2].MappedObject!.Parameters);
        Assert.IsType<BooleanSolidParameters>(import.Objects[3].MappedObject!.Parameters);
        Assert.DoesNotContain(import.Diagnostics, d => d.Code == "ObjectDefinition");
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        Assert.NotNull(import.Document);
        Assert.Contains(import.Diagnostics, d => d.Code == "InheritedGratingScatter" && !d.Blocking);
        var contour = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path))!, "Objects", "Apertures", "letterC.uda"));
        var mesh = Assert.Single(RequireScene(Import(contour)).MeshAssets);
        Assert.True(mesh.IsClosed && mesh.IsManifold && !mesh.HasSelfIntersections);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            import.SourceSha256,
            import.CanApply,
            mesh.TriangleCount,
            mesh.SignedVolumeCubicMillimeters,
            Mapped = import.Objects.Count(o => o.MappedObject is not null),
            Blockers = import.Diagnostics.Where(d => d.Blocking).Select(d => new { d.ObjectNumber, d.Code, d.Message })
        }));
    }
}

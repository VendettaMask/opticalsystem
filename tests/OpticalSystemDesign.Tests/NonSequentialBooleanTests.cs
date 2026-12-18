using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialBooleanTests(ITestOutputHelper output)
{
    private static (NonSequentialDocument Doc, Guid Boolean, Guid A, Guid B) Pair(string expression, string material = "Air")
    {
        var a = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        { Enabled = false, LocalCoordinateSystem = new(new(10, 0, 0)), Parameters = new BoxParameters(4, 4, 4, "Air") };
        var b = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        { Enabled = false, LocalCoordinateSystem = new(new(11, 0, 0)), Parameters = new BoxParameters(4, 4, 4, "Air") };
        var boolean = new NonSequentialObjectDefinition(Guid.NewGuid(), "combination", NonSequentialObjectKind.BooleanSolid, true, true,
            new(new(0, 0, 10)), null, null, new BooleanSolidParameters(expression, [a.Id, b.Id], material));
        return (new("CSG", [new("green", 550, 1, true)], [a, b, boolean], traceSettings: new() { UseUnpolarizedFresnel = false, SplitFresnelRays = false }), boolean.Id, a.Id, b.Id);
    }

    [Theory]
    [InlineData("A+B", -2, 3)]
    [InlineData("A&B", -1, 2)]
    [InlineData("A-B", -2, -1)]
    [InlineData("A$B", 2, 3)]
    [InlineData("B-A", 1, 2)]
    [InlineData("A+B&B", -1, 3)]
    public void AllOperatorsUseNativeParentFramesAndLeftToRightOrder(string expression, double entry, double exit)
    {
        var (doc, id, _, _) = Pair(expression); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        var ray = new RealRay(new(-10, 0, 10), new(1, 0, 0), 550);
        var hit = scene.Intersect(ray)!; Assert.Equal(id, hit.ObjectId); Assert.True(hit.Entering);
        Assert.Equal(entry, hit.Position.X, 10); Assert.Equal(-1, hit.Normal.X, 10);
        var second = scene.Intersect(ray with { Origin = hit.Position + new Vector3D(.0001, 0, 0) })!;
        Assert.False(second.Entering); Assert.Equal(exit, second.Position.X, 10); Assert.Equal(1, second.Normal.X, 10);
    }

    [Fact]
    public void XorRetainsBothDisjointIntervalsAndCoincidentCutsProduceNoPhantomFace()
    {
        var (doc, id, a, b) = Pair("A^B"); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        var ray = new RealRay(new(-10, 0, 10), new(1, 0, 0), 550); var xs = new List<double>();
        for (var i = 0; i < 4; i++)
        { var h = scene.Intersect(ray)!; xs.Add(h.Position.X); Assert.Equal(i % 2 == 0, h.Entering); ray = ray with { Origin = h.Position + new Vector3D(.0001, 0, 0) }; }
        foreach (var (expected, actual) in new[] { -2d, -1, 2, 3 }.Zip(xs)) Assert.Equal(expected, actual, 10);
        Assert.Null(scene.Intersect(ray));
        var first = doc.FindObject(a); doc.Replace(b, doc.FindObject(b) with { LocalCoordinateSystem = first.LocalCoordinateSystem });
        Assert.Null(NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(new(-10, 0, 10), new(1, 0, 0), 550)));
        doc.Replace(id, doc.FindObject(id) with { Parameters = new BooleanSolidParameters("A-B", [a, b]) });
        Assert.Null(NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(new(-10, 0, 10), new(1, 0, 0), 550)));
    }

    [Fact]
    public void LiveGeometryReferencesAndRigidCoordinateChainsInvalidateBoundsAndRespectDeletion()
    {
        var (doc, id, a, b) = Pair("A-B"); var ray = new RealRay(new(-10, 0, 10), new(1, 0, 0), 550);
        Assert.Equal(-2, NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(ray)!.Position.X, 10);
        var first = doc.FindObject(a); doc.Replace(a, first with { Parameters = new BoxParameters(6, 4, 4) });
        Assert.Equal(-3, NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(ray)!.Position.X, 10);
        Assert.Throws<InvalidOperationException>(() => doc.Remove(a));
        Assert.Throws<InvalidOperationException>(() => doc.RemoveObjects(new HashSet<Guid> { a, b }));
        var target = doc.FindObject(id); doc.Replace(id, target with { LocalCoordinateSystem = new(new(0, 0, 20), 0, 90) });
        var moved = NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(new(0, 0, 30), new(0, 0, -1), 550))!;
        Assert.Equal(23, moved.Position.Z, 10);
        // Moving all templates in a reference frame must leave their relative Boolean geometry invariant.
        doc.ReplaceObjects([doc.FindObject(a) with { LocalCoordinateSystem = new(new(110, 0, 0)) }, doc.FindObject(b) with { LocalCoordinateSystem = new(new(111, 0, 0)) }]);
        Assert.Equal(moved.Position, NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(new(0, 0, 30), new(0, 0, -1), 550))!.Position);
        var frame = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Null) with { LocalCoordinateSystem = new(new(50, 100, 200), 30, 0, 90) };
        doc.Insert(0, frame); doc.ReplaceObjects([doc.FindObject(a) with { ReferenceObjectId = frame.Id }, doc.FindObject(b) with { ReferenceObjectId = frame.Id }]);
        var referenced = NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(new(0, 0, 30), new(0, 0, -1), 550))!;
        Assert.InRange((moved.Position - referenced.Position).Length, 0, 1e-10);
        Assert.Throws<InvalidDataException>(() => doc.Move(a, doc.Objects.Count - 1));
        doc.Validate(); Assert.Equal(a, doc.Objects[1].Id);
    }

    [Fact]
    public void CavityNormalsInsideLaunchAndResultMaterialDriveActualRefractionAndOpticalPath()
    {
        var outer = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Sphere) with { Enabled = false, Parameters = new SphereParameters(3, "BK7") };
        var hole = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Sphere) with { Enabled = false, Parameters = new SphereParameters(1, "BK7") };
        var boolean = new NonSequentialObjectDefinition(Guid.NewGuid(), "shell", NonSequentialObjectKind.BooleanSolid, true, true,
            Core.Coordinates.CoordinateSystem.Global, null, null, new BooleanSolidParameters("A-B", [outer.Id, hole.Id], "BK7"));
        var doc = new NonSequentialDocument("shell", [new("green", 550, 1, true)], [outer, hole, boolean], traceSettings: new() { SplitFresnelRays = false, UseUnpolarizedFresnel = false });
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc); var entry = scene.Intersect(new(new(0, 0, 0), new(0, 0, 1), 550))!;
        Assert.True(entry.Entering); Assert.Equal(1, entry.Position.Z, 12); Assert.Equal(-1, entry.Normal.Z, 12);
        foreach (var origin in new[] { new Vector3D(0, 0, 0), new Vector3D(0, 0, 2), new Vector3D(.2, 0, -5) })
        {
            var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(origin, new(0, 0, 1), 550)));
            Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 10);
            Assert.DoesNotContain(result.Branches, b => b.TerminationReason == NonSequentialTerminationReason.MaximumSegments);
            Assert.All(result.Branches.SelectMany(b => b.Segments), s => Assert.Equal(boolean.Id, s.ObjectId));
            if (origin.Z == 2) Assert.Single(result.Branches.Single().Segments);
        }
        var air = doc.Clone(); air.Replace(boolean.Id, boolean with { Parameters = new BooleanSolidParameters("A-B", [outer.Id, hole.Id], "Air") });
        var ray = new RealRay(new(.2, 0, -5), new(0, 0, 1), 550);
        var refracted = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: ray));
        var unchanged = new NonSequentialDocumentTracer().Trace(air, Optic.CreateBlank().Materials, new(DirectRay: ray));
        Assert.True(refracted.Branches.Single().Segments.First().OutgoingDirection.X < 0);
        Assert.All(unchanged.Branches.Single().Segments, s => Assert.Equal(0, s.OutgoingDirection.X, 12));
        var axial = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(new(0, 0, 0), new(0, 0, 1), 550)));
        var segments = axial.Branches.Single().Segments; var n = Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550);
        Assert.Equal(2, segments.Last().End.Z - segments.First().End.Z, 12);
        Assert.Equal(2 * n, segments.Last().CumulativeOpticalPathLength - segments.First().CumulativeOpticalPathLength, 10);
        using var database = new MemoryStream();
        using (var writer = new NonSequentialRayDatabaseWriter(database, NonSequentialRayDatabaseHeader.Create(doc), true))
        { foreach (var branch in axial.Branches) writer.OnBranch(branch); writer.Complete(); }
        database.Position = 0; using var reader = new NonSequentialRayDatabaseReader(database, true);
        Assert.Equal(segments.Last().CumulativeOpticalPathLength, reader.ReadBranches().Single().Segments.Last().CumulativeOpticalPathLength);
    }

    [Fact]
    public void TangenciesAndDisconnectedTorusIntervalsRemainRealAnalyticBoundaries()
    {
        var sphere = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Sphere) with { Enabled = false, Parameters = new SphereParameters(1) };
        var torus = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.TorusSurface) with { Enabled = false, Parameters = new TorusSurfaceParameters(10, 2) { Solid = true } };
        var boolean = new NonSequentialObjectDefinition(Guid.NewGuid(), "ring", NonSequentialObjectKind.BooleanSolid, true, true,
            Core.Coordinates.CoordinateSystem.Global, null, null, new BooleanSolidParameters("B-A", [sphere.Id, torus.Id]));
        var doc = new NonSequentialDocument("ring", [new("green", 550, 1, true)], [sphere, torus, boolean]);
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc); var ray = new RealRay(new(-20, 0, 0), new(1, 0, 0), 550);
        foreach (var expected in new[] { -12d, -8, 8, 12 })
        { var hit = scene.Intersect(ray)!; Assert.Equal(expected, hit.Position.X, 9); ray = ray with { Origin = hit.Position + new Vector3D(.0001, 0, 0) }; }
        doc.Replace(boolean.Id, boolean with { Parameters = new BooleanSolidParameters("A", [sphere.Id]) });
        Assert.Null(NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(new(-5, 1, 0), new(1, 0, 0), 550)));
    }

    [Fact]
    public void UnsupportedOpticalInheritanceAndInvalidExpressionsRemainBlocked()
    {
        var (doc, id, a, b) = Pair("A+B"); var parent = doc.FindObject(a);
        Assert.Throws<NotSupportedException>(() => doc.Replace(a, parent with { Parameters = parent.Parameters with { Waveplate = new("BK7", new(0, 0, 1)) } }));
        Assert.Throws<InvalidDataException>(() => new BooleanSolidParameters("A+(B)", [a, b]));
        Assert.Throws<InvalidDataException>(() => new BooleanSolidParameters("A+C", [a, b]));
        Assert.Throws<InvalidDataException>(() => doc.Replace(id, doc.FindObject(id) with { Parameters = new BooleanSolidParameters("A", [id]) }));
    }

    [Fact]
    public void SourcesInsideAnOrdinarySolidTorusStartInItsActualMaterial()
    {
        var torus = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.TorusSurface) with
        { Parameters = new TorusSurfaceParameters(10, 2, Behavior: NonSequentialSurfaceBehavior.Refractive) { Solid = true, Material = "BK7" } };
        var doc = new NonSequentialDocument("inside torus", [new("green", 550, 1, true)], [torus], traceSettings: new() { SplitFresnelRays = false, UseUnpolarizedFresnel = false });
        var materials = Optic.CreateBlank().Materials;
        var result = new NonSequentialDocumentTracer().Trace(doc, materials, new(DirectRay: new(new(10, 0, 0), new(0, 1, 0), 550)));
        var segment = Assert.Single(result.Branches.Single().Segments);
        Assert.Equal(2, segment.SegmentLength, 9); Assert.Equal(2 * materials.Resolve("BK7").RefractiveIndex(550), segment.CumulativeOpticalPathLength, 9);
    }

    [Theory]
    [InlineData("Boolean Example 2-  a lens with a hexagonal edge.ZMX")]
    [InlineData("Boolean Example 4-  a lens mount.ZMX")]
    [InlineData("Boolean Example 5-  a complex light pipe.ZMX")]
    public async Task OriginalGeometryOnlyFilesPreserveAllBytesAndHaveIndependentlyProbedPhysicalBoundaries(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Geometry Creation", file);
        var import = ZemaxNonSequentialReader.Read(path); Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        Assert.Equal(File.ReadAllBytes(path), import.OriginalBytes()); var doc = import.Document!;
        using var files = new CameraSensorFileTests.TemporaryFiles(); var project = files.Path("original.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), project);
        var restored = (await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
        Assert.Equal(doc.Objects.Select(o => o.Id), restored.Objects.Select(o => o.Id));
        Assert.Equal(doc.MeshAssets.Select(m => m.Sha256), restored.MeshAssets.Select(m => m.Sha256));
        doc = restored;
        Assert.Equal(0, NonSequentialDocumentTracer.SourceRayCount(doc));
        var saved = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        Assert.Equal(0, saved.TotalSegmentCount);
        var item = doc.Objects.Single(o => o.Parameters is BooleanSolidParameters); var solid = (BooleanSolidParameters)item.Parameters;
        Assert.Equal("Air", solid.Material); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        var faces = NonSequentialDisplayGeometry.LocalFaces(doc, item); Assert.NotEmpty(faces);
        var contributions = new HashSet<int>(); var controls = 0;
        foreach (var parentId in solid.ParentIds)
        {
            var parent = doc.FindObject(parentId); var parentFaces = NonSequentialDisplayGeometry.LocalFaces(doc, parent);
            foreach (var face in parentFaces.Where((_, i) => i % Math.Max(1, parentFaces.Length / 48) == 0))
            {
                if (face.Length < 3) continue;
                Vector3D Transform(Vector3D p) => doc.ToWorldPoint(item.Id, doc.ToLocalPoint(solid.FrameId, doc.ToWorldPoint(parentId, p)));
                var faceCenter = face.Aggregate(Vector3D.Zero, (a, b) => a + b) * (1d / face.Length);
                var u = face[1] - face[0]; var v = face[2] - face[0];
                var normal = new Vector3D(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X); if (normal.Length < 1e-12) continue; normal = normal * (1 / normal.Length);
                var direction = doc.ToWorldDirection(item.Id, doc.ToLocalDirection(solid.FrameId, doc.ToWorldDirection(parentId, normal)));
                foreach (var center in new[] { faceCenter }.Concat(face.SelectMany(p => new[] { faceCenter + (p - faceCenter) * .5, faceCenter + (p - faceCenter) * .75 })))
                {
                    var ray = new RealRay(Transform(center) + direction * .1, -1 * direction, 550);
                    if (scene.IntersectObject(item.Id, ray) is not { } hit) continue;
                    contributions.Add(hit.FaceNumber / 1_000_000);
                    if (controls++ % 12 != 0) continue;
                    var traced = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
                        new(DirectRay: ray with { Origin = hit.Position + direction * .01 }));
                    Assert.Contains(traced.Branches.SelectMany(b => b.Segments), s => s.ObjectId == item.Id);
                    Assert.Equal(1, traced.EnergyBalance.AccountedPowerWatts, 9);
                }
            }
        }
        output.WriteLine(JsonSerializer.Serialize(new { Contributions = contributions, Parents = solid.ParentIds.Select(id => doc.FindObject(id)).Select(o => new { o.Kind, o.LocalCoordinateSystem, o.Parameters }) }));
        Assert.Equal(solid.ParentIds.Count, contributions.Count);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            File = file,
            import.SourceSha256,
            SavedSourceRays = 0,
            IndependentBoundaryQueries = controls,
            ContributingParents = contributions.Count,
            RenderedTriangles = faces.Length,
            OriginalMaterial = solid.Material
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExtrudedLinearPrismsRetainExactFrontBackAndSidePlanes(bool closedRepeat)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        File.WriteAllText(files.Path("HEXAGON.UDA"), "LIN -1 -1\nLIN 1 -1\nLIN 1 1\nLIN -1 1\n" + (closedRepeat ? "LIN -1 -1\n" : "") + "BRK\n");
        var original = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Geometry Creation", "Boolean Example 2-  a lens with a hexagonal edge.ZMX");
        var import = ZemaxNonSequentialReader.Parse(File.ReadAllText(original), assetDirectory: Path.GetDirectoryName(files.Path("HEXAGON.UDA")));
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics)); var doc = import.Document!;
        var prism = doc.Objects.First(); Assert.IsType<MeshObjectParameters>(prism.Parameters);
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        var origin = doc.ToWorldPoint(prism.Id, new(.025, .025, -1));
        var hit = scene.IntersectObject(prism.Id, new(origin, new(0, 0, 1), 550))!;
        Assert.Equal(1, hit.DistanceMillimeters, 12); Assert.Equal(1, hit.FaceNumber); Assert.True(hit.Entering);
        var rear = scene.IntersectObject(prism.Id, new(doc.ToWorldPoint(prism.Id, new(.025, .025, 20)), new(0, 0, 1), 550))!;
        Assert.Equal(20, rear.DistanceMillimeters, 12); Assert.Equal(2, rear.FaceNumber); Assert.False(rear.Entering);
        var side = scene.IntersectObject(prism.Id, new(doc.ToWorldPoint(prism.Id, new(.025, .025, 20)), new(1, 0, 0), 550))!;
        Assert.Equal(.025, side.DistanceMillimeters, 12); Assert.Equal(3, side.FaceNumber);
    }
}

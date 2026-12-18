using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialBooleanArrayTests
{
    internal static string Original => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Geometry Creation",
        "Array Example 3-  an array of Boolean objects.ZMX");
    internal static NonSequentialDocument OriginalScene()
    {
        var imported = ZemaxNonSequentialReader.Read(Original);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        Assert.Equal(File.ReadAllBytes(Original), imported.OriginalBytes());
        Assert.Contains(imported.Diagnostics, d => d.Code == "AnalyticBooleanReconstruction" && !d.Blocking);
        return imported.Document!;
    }
    internal static NonSequentialDocumentTraceResult TraceInstance(NonSequentialDocument doc, int index, Vector3D? start = null)
    {
        var array = doc.Objects.Single(o => o.Parameters is LensArrayParameters); var p = (LensArrayParameters)array.Parameters;
        var frame = p.Placements[index];
        return new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new(doc.ToWorldPoint(array.Id, frame.ToGlobalPoint(start ?? new(0, 0, 10))),
                doc.ToWorldDirection(array.Id, frame.ToGlobalDirection(new(0, 0, 1))), 550), SplittingMode: NonSequentialSplittingMode.None));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(29)]
    [InlineData(30)]
    [InlineData(450)]
    [InlineData(899)]
    public void OriginalDenseArrayRetainsEveryInstanceAndExactFrontBackAndTemplateIdentity(int index)
    {
        var doc = OriginalScene(); var array = doc.Objects.Single(o => o.Parameters is LensArrayParameters);
        var p = (LensArrayParameters)array.Parameters; Assert.Equal(900, p.Placements.Count);
        var trace = TraceInstance(doc, index); var segments = trace.Branches.SelectMany(b => b.Segments).Where(s => s.ObjectId == p.TemplateId).ToArray();
        Assert.Equal(2, segments.Length); Assert.Equal(new[] { 1_000_001, 1_000_002 }, segments.Select(s => s.FaceNumber));
        var z = segments.Select(s => p.Placements[index].ToLocalPoint(doc.ToLocalPoint(array.Id, s.End)).Z).ToArray();
        Assert.Equal(16, z[0], 9); Assert.Equal(19, z[1], 9); Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 11);
        Assert.True(((BooleanSolidParameters)doc.FindObject(p.TemplateId).Parameters).AnalyticCadReconstruction);
    }

    [Fact]
    public void TemplatePoseChangesInvalidateTheArrayBoundsAndTheRayDatabaseAndFailedEditsAreAtomic()
    {
        var doc = OriginalScene(); var array = doc.Objects.Single(o => o.Parameters is LensArrayParameters); var p = (LensArrayParameters)array.Parameters;
        Assert.DoesNotContain(TraceInstance(doc, 0, new(0, 0, 19.5)).Branches.SelectMany(b => b.Segments), s => s.ObjectId == p.TemplateId);
        var before = TraceInstance(doc, 0); using var stream = new MemoryStream();
        using (var writer = new NonSequentialRayDatabaseWriter(stream, NonSequentialRayDatabaseHeader.Create(doc), true))
        { foreach (var branch in before.Branches) writer.OnBranch(branch); writer.Complete(); }
        stream.Position = 0; using var reader = new NonSequentialRayDatabaseReader(stream, true);
        Assert.False(reader.IsStale(doc)); Assert.Equal(JsonSerializer.Serialize(before.Branches), JsonSerializer.Serialize(reader.ReadBranches().ToArray()));
        var lens = doc.Objects.Single(o => o.Parameters is StandardLensParameters); var identity = NonSequentialSceneHasher.Compute(doc);
        doc.Replace(lens.Id, lens with { LocalCoordinateSystem = new(new(0, 0, 3)) });
        var exit = Assert.Single(TraceInstance(doc, 0, new(0, 0, 19.5)).Branches.SelectMany(b => b.Segments), s => s.ObjectId == p.TemplateId);
        Assert.Equal(21, doc.ToLocalPoint(array.Id, exit.End).Z, 9); Assert.NotEqual(identity, NonSequentialSceneHasher.Compute(doc)); Assert.True(reader.IsStale(doc));
        var stable = NonSequentialSceneHasher.Compute(doc);
        Assert.Throws<NotSupportedException>(() => doc.Replace(array.Id, array with
        {
            Parameters = new LensArrayParameters(p.TemplateId, 2, 1, 1,
            new(1, 1, 1), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), p.Tilt)
        }));
        Assert.Equal(stable, NonSequentialSceneHasher.Compute(doc)); Assert.Equal(21, doc.ToLocalPoint(array.Id,
            Assert.Single(TraceInstance(doc, 0, new(0, 0, 19.5)).Branches.SelectMany(b => b.Segments), s => s.ObjectId == p.TemplateId).End).Z, 9);
    }

    [Fact]
    public async Task DenseArrayGeometryRoundTripsWithEmbeddedAssetsAndSourcePhaseVersion62AndLiveDependencies()
    {
        var doc = OriginalScene(); using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("boolean-array.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        // The imported source phase requires version 62; array geometry itself starts at version 58.
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.All(restored.MeshAssets, a => Assert.True(a.HasGeometry));
        Assert.Equal(JsonSerializer.Serialize(TraceInstance(doc, 899)), JsonSerializer.Serialize(TraceInstance(restored, 899)));
        var p = (LensArrayParameters)restored.Objects.Single(o => o.Parameters is LensArrayParameters).Parameters;
        Assert.Throws<InvalidOperationException>(() => restored.Remove(p.TemplateId));
        var solid = (BooleanSolidParameters)restored.FindObject(p.TemplateId).Parameters;
        Assert.Throws<InvalidOperationException>(() => restored.Remove(solid.ParentIds[0]));
    }

    internal static (NonSequentialDocument Doc, Guid Template, Guid Array) Synthetic(bool polarized)
    {
        var a = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Sphere) with
        { Enabled = false, Visible = false, Parameters = new SphereParameters(2, "Air"), LocalCoordinateSystem = new(new(10, 20, 30), 13, 27, 41) };
        var b = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        { Enabled = false, Visible = false, ReferenceObjectId = a.Id, Parameters = new BoxParameters(6, 6, 2), LocalCoordinateSystem = CoordinateSystem.Global };
        var solid = new NonSequentialObjectDefinition(Guid.NewGuid(), "live Boolean lens", NonSequentialObjectKind.BooleanSolid, false, false,
            new(new(-400, 250, 90), 31, -22, 18), null, null, new BooleanSolidParameters("A&B", [a.Id, b.Id], "BK7"));
        var array = new NonSequentialObjectDefinition(Guid.NewGuid(), "Boolean lens array", NonSequentialObjectKind.LensArray, true, true,
            new(new(15, -20, 8), 17, 23, 37), null, null,
            new LensArrayParameters(solid.Id, 2, 1, 1, new(20, 1, 1), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new(11, 7, 13)));
        return (new("tilted Boolean array", [new("green", 550, 1, true)], [a, b, solid, array], traceSettings: new()
        {
            UsePolarization = polarized,
            UseUnpolarizedFresnel = false,
            SplitFresnelRays = false
        }), solid.Id, array.Id);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void TiltedInstancesMatchAnIndependentSolidIncludingPolarizationAndPhysicalOpticalPath(bool polarized, int index)
    {
        var (doc, template, array) = Synthetic(polarized); var item = doc.FindObject(array); var p = (LensArrayParameters)item.Parameters;
        var placement = p.Placements[index]; var localStart = new Vector3D(.2, .3, -4);
        var ray = new RealRay(doc.ToWorldPoint(array, placement.ToGlobalPoint(localStart)), doc.ToWorldDirection(array, placement.ToGlobalDirection(new(0, 0, 1))), 550);
        var independent = doc.Objects.Where(o => o.Id != array).Select(o => o.Id == template ? o with
        {
            Enabled = true,
            LocalCoordinateSystem = placement.MoveWithFrame(CoordinateSystem.Global, item.LocalCoordinateSystem)
        } : o).ToArray();
        var control = new NonSequentialDocument("independent Boolean", doc.Wavelengths, independent, traceSettings: doc.TraceSettings);
        var engine = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        var actual = engine.Trace(doc, materials, new(DirectRay: ray)); var expected = engine.Trace(control, materials, new(DirectRay: ray));
        Assert.Equal(expected.EnergyBalance.AccountedPowerWatts, actual.EnergyBalance.AccountedPowerWatts, 10);
        Assert.Equal(expected.EnergyBalance.EscapedPowerWatts, actual.EnergyBalance.EscapedPowerWatts, 10);
        var x = Assert.Single(actual.Branches).Segments; var y = Assert.Single(expected.Branches).Segments;
        Assert.Equal(y.Count, x.Count); Assert.NotEmpty(x);
        for (var i = 0; i < x.Count; i++)
        {
            Assert.Equal(template, x[i].ObjectId); Assert.Equal(y[i].FaceNumber, x[i].FaceNumber);
            Assert.InRange((x[i].End - y[i].End).Length, 0, 1e-10); Assert.InRange((x[i].OutgoingDirection - y[i].OutgoingDirection).Length, 0, 1e-10);
            Assert.Equal(y[i].CumulativeOpticalPathLength, x[i].CumulativeOpticalPathLength, 9);
            if (polarized) Assert.InRange(System.Numerics.Complex.Abs(x[i].IncidentField!.State.First.Field.X - y[i].IncidentField!.State.First.Field.X), 0, 1e-7);
        }
    }

    [Fact]
    public void UnsupportedTemplateOpticsAndForwardOrRecursiveReferencesRemainRejected()
    {
        var (doc, template, array) = Synthetic(false); var solid = doc.FindObject(template); var parent = doc.FindObject(((BooleanSolidParameters)solid.Parameters).ParentIds[0]);
        Assert.Throws<NotSupportedException>(() => doc.Replace(parent.Id, parent with { Parameters = parent.Parameters with { LambertianSettings = new([new(1, .4, 3)], true) } }));
        var entries = doc.Objects.ToList(); var a = entries.Single(o => o.Id == array); entries.Remove(a); entries.Insert(0, a);
        Assert.Throws<InvalidDataException>(() => new NonSequentialDocument("forward template", doc.Wavelengths, entries));
    }

    [Fact]
    public void DenseDisplayUsesAClippedSharedTemplateAndKeepsAllNineHundredPlacementsWithinBudget()
    {
        var doc = OriginalScene(); var array = doc.Objects.Single(o => o.Parameters is LensArrayParameters); var p = (LensArrayParameters)array.Parameters;
        var faces = NonSequentialDisplayGeometry.LocalFaces(doc, array);
        Assert.InRange(faces.Length, 900, 1_000_000); Assert.Equal(0, faces.Length % 900);
        var per = faces.Length / 900;
        for (var i = 0; i < 900; i += 29)
            for (var f = 0; f < per; f++)
                for (var vertex = 0; vertex < faces[f].Length; vertex++)
                    Assert.InRange((p.Placements[i].ToLocalPoint(faces[i * per + f][vertex]) - p.Placements[0].ToLocalPoint(faces[f][vertex])).Length, 0, 1e-9);
    }
}

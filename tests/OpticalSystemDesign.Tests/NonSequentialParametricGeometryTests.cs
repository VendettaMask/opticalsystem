using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialParametricGeometryTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void MemsPackedTernaryStatesAddressRowsColumnsAndPixelsWithExactReflections(int mode)
    {
        var mirrors = new MemsMirrorParameters(mode == 0 ? 1 : 5, mode == 0 ? 5 : 1, 10, 10, 0, 5, -5, 0, mode, [116]);
        var item = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.MemsMirror) with { Parameters = mirrors };
        var doc = new NonSequentialDocument("MEMS", [new("green", 550, 1, true)], [item]);
        var expected = new[] { -5d, -5d, 0, 5d, 5d };
        for (var i = 0; i < 5; i++)
        {
            var point = mirrors.Pixel(mode == 0 ? 0 : i, mode == 0 ? i : 0).Center;
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
                new(DirectRay: new RealRay(point - new Vector3D(0, 0, 5), new(0, 0, 1), 550)));
            var segment = trace.Branches.Single().Segments.Single();
            Assert.Equal(Math.Sin(2 * expected[i] * Math.PI / 180), segment.OutgoingDirection.Y, 12);
            Assert.Equal(-Math.Cos(2 * expected[i] * Math.PI / 180), segment.OutgoingDirection.Z, 12);
            Assert.Equal(point, segment.End); Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
        }
        Assert.Equal(5, NonSequentialDisplayGeometry.LocalFaces(doc, item).Length);
    }

    [Fact]
    public void ClockedMemsMirrorsHaveRealGapsAndFinitePixelEdges()
    {
        var item = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.MemsMirror) with
        { Parameters = new MemsMirrorParameters(1, 1, 2, 2, 45, 0, 0, 90, 2, [0]) };
        var doc = new NonSequentialDocument("clocked", [new("green", 550, 1, true)], [item]);
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        Assert.Null(scene.Intersect(new(new(.9, 0, -5), new(0, 0, 1), 550)));
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(new(0, 0, -5), new(0, 0, 1), 550)));
        Assert.Equal(-1, result.Branches.Single().Segments.Single().OutgoingDirection.X, 12);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(14348907)]
    [InlineData(3)]
    public void UndefinedMemsStateDigitsAreRejected(int state) => Assert.Throws<InvalidDataException>(() => new MemsMirrorParameters(packedStates: [state]));

    private static (NonSequentialDocument Document, Guid Template, Guid Array) ArrayScene()
    {
        var template = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        { Enabled = false, Parameters = new StandardLensParameters(0, 0, 0, 0, 1, 1, "Air") };
        var array = new NonSequentialObjectDefinition(Guid.NewGuid(), "array", NonSequentialObjectKind.LensArray, true, true, new(new(0, 0, 5)), null, null,
            new LensArrayParameters(template.Id, 2, 1, 2, new(5, 1, 7), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new()));
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 30)), Parameters = new DetectorRectangleParameters(30, 30, 10, 10) };
        return (new("array", [new("green", 550, 1, true)], [template, array, detector], traceSettings: new() { UseUnpolarizedFresnel = false }), template.Id, array.Id);
    }

    [Fact]
    public void LensInstancesUseTheLiveTemplateExactFacesAndParentRayIdentity()
    {
        var (doc, templateId, arrayId) = ArrayScene(); var ray = new RealRay(new(5, 0, 0), new(0, 0, 1), 550);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: ray));
        Assert.Equal(1, trace.EnergyBalance.DetectorPowerWatts, 12);
        var faces = trace.Branches.Single().Segments.Where(s => s.ObjectId == templateId).ToArray();
        Assert.Equal(new[] { 5d, 6, 12, 13 }, faces.Select(s => s.End.Z)); Assert.All(faces, s => Assert.Equal(1, Math.Abs(s.SurfaceNormal.Z), 12));
        Assert.DoesNotContain(trace.Branches.SelectMany(b => b.Segments), s => s.ObjectId == arrayId);
        var template = doc.Objects.Single(o => o.Id == templateId);
        doc.Replace(templateId, template with { Parameters = ((StandardLensParameters)template.Parameters) with { CenterThicknessMillimeters = 2 } });
        var changed = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: ray));
        Assert.Equal(new[] { 5d, 7, 12, 14 }, changed.Branches.Single().Segments.Where(s => s.ObjectId == templateId).Select(s => s.End.Z));
        Assert.Throws<InvalidOperationException>(() => doc.Remove(templateId));
        Assert.Throws<InvalidOperationException>(() => doc.RemoveObjects(new HashSet<Guid> { templateId }));
        using var data = new MemoryStream(); using (var writer = new NonSequentialRayDatabaseWriter(data, NonSequentialRayDatabaseHeader.Create(doc), true))
        { foreach (var b in changed.Branches) writer.OnBranch(b); writer.Complete(); }
        data.Position = 0; using var reader = new NonSequentialRayDatabaseReader(data, true);
        Assert.Equal(changed.Detectors.Single().TotalPowerWatts, NonSequentialDetectorReconstruction.Reconstruct(doc, reader.ReadBranches()).Single().TotalPowerWatts, 12);
    }

    [Fact]
    public void ArrayNonorthogonalAxesAndNonlinearSpacingRemainActualRigidPlacements()
    {
        var (doc, templateId, arrayId) = ArrayScene(); var item = doc.Objects.Single(o => o.Id == arrayId);
        var p = new LensArrayParameters(templateId, 3, 2, 1, new(5, 8, 1), new(2, 0, 0), new(1, 2, 0), new(0, 0, 3), new(0, 0, 37), new(.3, .2, 0));
        doc.Replace(arrayId, item with { Parameters = p });
        Assert.Equal(6, p.Placements.Count); Assert.Equal(11.2, p.Placements[2].Origin.X, 12);
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        foreach (var frame in p.Placements)
        {
            var q = doc.ToWorldPoint(arrayId, frame.Origin);
            Assert.NotNull(scene.Intersect(new(q - new Vector3D(0, 0, 5), new(0, 0, 1), 550)));
        }
    }

    [Fact]
    public void TiltedArrayInstancesMatchTheSameLensInItsOwnFrame()
    {
        var (doc, templateId, arrayId) = ArrayScene(); var template = doc.Objects.Single(o => o.Id == templateId);
        var lens = new StandardLensParameters(20, -20, 0, 0, 2, 1, "UniformTest");
        doc.Replace(templateId, template with { Parameters = lens });
        var item = doc.Objects.Single(o => o.Id == arrayId);
        var array = new LensArrayParameters(templateId, 2, 1, 1, new(5, 1, 1), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new(17, 23, 37));
        doc.Replace(arrayId, item with { Parameters = array, LocalCoordinateSystem = new(new(10, 20, 30), 11, 19, 31) });
        var standalone = new NonSequentialDocument("single", doc.Wavelengths, [template with { Enabled = true, Parameters = lens }], traceSettings: doc.TraceSettings with { SplitFresnelRays = false });
        doc.TraceSettings = doc.TraceSettings with { SplitFresnelRays = false };
        var registry = Optic.CreateBlank().Materials; registry.Register(new global::OpticalSystemDesign.Core.Materials.ConstantIndexMaterial("UniformTest", 1.5));
        var ray = new RealRay(new(0, 0, -5), new Vector3D(.1, .03, 1) / new Vector3D(.1, .03, 1).Length, 550);
        var reference = new NonSequentialDocumentTracer().Trace(standalone, registry, new(DirectRay: ray)).Branches.Single().Segments;
        var frame = array.Placements[1];
        Vector3D Point(Vector3D p) => doc.ToWorldPoint(arrayId, frame.ToGlobalPoint(p));
        Vector3D Direction(Vector3D k) => doc.ToWorldDirection(arrayId, frame.ToGlobalDirection(k));
        var actual = new NonSequentialDocumentTracer().Trace(doc, registry, new(DirectRay: new(Point(ray.Origin), Direction(ray.Direction), 550))).Branches.Single().Segments.Where(s => s.ObjectId == templateId).ToArray();
        Assert.Equal(2, actual.Length);
        for (var i = 0; i < 2; i++)
        {
            Assert.InRange((Point(reference[i].End) - actual[i].End).Length, 0, 1e-10);
            Assert.InRange((Direction(reference[i].OutgoingDirection) - actual[i].OutgoingDirection).Length, 0, 1e-12);
        }
    }

    [Fact]
    public void OverlappingArraysAndUnsupportedTemplatePhysicsRemainRejected()
    {
        var (doc, templateId, arrayId) = ArrayScene(); var item = doc.Objects.Single(o => o.Id == arrayId);
        Assert.Throws<NotSupportedException>(() => doc.Replace(arrayId, item with { Parameters = new LensArrayParameters(templateId, 2, 1, 1, new(1, 1, 1), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new()) }));
        var template = doc.Objects.Single(o => o.Id == templateId);
        Assert.Throws<NotSupportedException>(() => doc.Replace(templateId, template with { Parameters = template.Parameters with { Grating = new(.2, 1) } }));
        Assert.Throws<InvalidDataException>(() => new LensArrayParameters(templateId, 2, 1, 1, new(-1, 1, 1), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new()));
    }

    [Theory]
    [InlineData("Miscellaneous/MEMS device.zmx")]
    [InlineData("Geometry Creation/Array Example 1-  a three-dimensional array of lenses.ZMX")]
    public void OriginalParametricFilesOpenAndCompleteAllSavedSourceRays(string relative)
    {
        var import = ZemaxNonSequentialReader.Read(Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", relative));
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics)); var doc = import.Document!;
        var rays = NonSequentialDocumentTracer.SourceRayCount(doc);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        output.WriteLine(JsonSerializer.Serialize(new
        {
            File = relative,
            SourceRays = rays,
            trace.TotalBranchCount,
            trace.TotalSegmentCount,
            trace.EnergyBalance,
            DetectorFrames = trace.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts })
        }));
        Assert.InRange(Math.Abs(trace.EnergyBalance.SourcePowerWatts - trace.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        if (rays > 0) Assert.True(trace.Detectors.Sum(d => d.TotalPowerWatts) > 0);
        else
        {
            // The original is geometry-only: independently probe every instance, retaining its original bytes/settings.
            var array = doc.Objects.Single(o => o.Parameters is LensArrayParameters); var p = (LensArrayParameters)array.Parameters;
            foreach (var frame in p.Placements)
            {
                var point = doc.ToWorldPoint(array.Id, frame.Origin); var direction = doc.ToWorldDirection(array.Id, frame.ToGlobalDirection(new(0, 0, 1)));
                var control = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(point - direction * .01, direction, 550)));
                Assert.Contains(control.Branches.SelectMany(b => b.Segments), s => s.ObjectId == p.TemplateId);
                Assert.Equal(1, control.EnergyBalance.AccountedPowerWatts, 10);
            }
            output.WriteLine("Original geometry-only file: all 30 instances independently probed; no saved sources were added.");
        }
    }
}

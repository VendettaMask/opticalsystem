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

public sealed class NonSequentialAnnularLensTests(ITestOutputHelper output)
{
    internal static string OriginalPath => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Fresnel Lenses", "A complex Fresnel lens with individually controllable rings.zmx");
    private static NonSequentialDocument Scene(StandardLensParameters p)
    {
        var item = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with { Parameters = p };
        return new("annular", [new("green", 550, 1, true)], [item], traceSettings: new() { UseUnpolarizedFresnel = false, SplitFresnelRays = false });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2.5)]
    public void AxialHolesAndFiniteAnnularCapsHaveExactGeometricExtents(double inner)
    {
        var doc = Scene(new(0, 0, 0, 0, 4, 5, "Air") { InnerRadiusMillimeters = inner }); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        foreach (var radius in new[] { 0d, .5, 2, 3, 4.9, 5.1 })
        {
            var hit = scene.Intersect(new(new(radius, 0, -1), new(0, 0, 1), 550));
            if (radius < inner || radius > 5) { Assert.Null(hit); continue; }
            Assert.NotNull(hit); Assert.Equal(0, hit.Position.Z, 12); Assert.True(hit.Entering);
        }
        Assert.All(NonSequentialDisplayGeometry.LocalFaces(doc, doc.Objects.Single()).SelectMany(f => f), p => Assert.InRange(Math.Sqrt(p.X * p.X + p.Y * p.Y), Math.Max(0, inner - 1e-12), 5 + 1e-12));
    }

    [Fact]
    public void InnerWallFacesTheHoleAndInsideLaunchUsesActualGlass()
    {
        var doc = Scene(new(0, 0, 0, 0, 4, 5, "BK7") { InnerRadiusMillimeters = 1 }); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        var enter = scene.Intersect(new(new(0, 0, 2), new(1, 0, 0), 550))!;
        Assert.Equal(6, enter.FaceNumber); Assert.True(enter.Entering); Assert.Equal(-1, enter.Normal.X, 12); Assert.Equal(1, enter.Position.X, 12);
        var leave = scene.Intersect(new(new(2, 0, 2), new(-1, 0, 0), 550))!;
        Assert.Equal(6, leave.FaceNumber); Assert.False(leave.Entering); Assert.Equal(-1, leave.Normal.X, 12);
        var tangent = scene.Intersect(new(new(-2, 1, 2), new(1, 0, 0), 550))!;
        Assert.Equal(3, tangent.FaceNumber); Assert.False(tangent.Entering);
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(new(2, 0, 2), new(0, 0, 1), 550)));
        Assert.Equal(2 * Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550), result.Branches.Single().Segments.Single().CumulativeOpticalPathLength, 10);
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 10);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, -1)]
    [InlineData(-20, 0)]
    public void AnnularConicFacesMatchAnIndependentFullLensOutsideTheHole(double radius, double conic)
    {
        var full = new StandardLensParameters(radius, -30, conic, 0, 8, 5, "BK7");
        var ray = new RealRay(new(3, 0, -5), new(0, 0, 1), 550);
        var a = new NonSequentialDocumentTracer().Trace(Scene(full), Optic.CreateBlank().Materials, new(DirectRay: ray));
        var b = new NonSequentialDocumentTracer().Trace(Scene(full with { InnerRadiusMillimeters = 1 }), Optic.CreateBlank().Materials, new(DirectRay: ray));
        var left = a.Branches.Single().Segments; var right = b.Branches.Single().Segments; Assert.Equal(left.Count, right.Count);
        for (var i = 0; i < left.Count; i++)
        { Assert.InRange((left[i].End - right[i].End).Length, 0, 1e-10); Assert.InRange((left[i].OutgoingDirection - right[i].OutgoingDirection).Length, 0, 1e-12); Assert.Equal(left[i].CumulativeOpticalPathLength, right[i].CumulativeOpticalPathLength, 10); }
    }

    [Theory]
    [InlineData("NSC_SLEN", "MIRROR")]
    [InlineData("NSC_SLEN", "ABSORB")]
    [InlineData("NSC_CBLK", "MIRROR")]
    [InlineData("NSC_CBLK", "ABSORB")]
    public void NativeReflectingAndAbsorbingSolidsRetainTheirFrontOriginAndActualInteraction(string type, string material)
    {
        var values = type == "NSC_SLEN" ? new[] { 0d, 0, 5, 5, 4, 0, 0, 5, 5 } : new[] { 5d, 4, 5 };
        var text = "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQ\nNSOH " + type + " 0 0\nNSOP 0 0 0 0 0 0 " + material + "\n"
            + string.Join('\n', values.Select((v, i) => $"NSOD {i + 1} {v.ToString(CultureInfo.InvariantCulture)} 0 0 1 0 0"));
        var import = ZemaxNonSequentialReader.Parse(text); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics));
        var trace = new NonSequentialDocumentTracer().Trace(import.Document!, Optic.CreateBlank().Materials, new(DirectRay: new(new(2, 0, -1), new(0, 0, 1), 550)));
        var segment = Assert.Single(trace.Branches.Single().Segments); Assert.Equal(0, segment.End.Z, 12);
        if (material == "MIRROR")
        {
            // Uncoated native MIRROR has n=0.7 and k=7. At normal incidence
            // both polarization components have this same power reflectance.
            const double expected = ((1 - .7) * (1 - .7) + 7 * 7) / ((1 + .7) * (1 + .7) + 7 * 7);
            Assert.Equal(-1, segment.OutgoingDirection.Z, 12);
            Assert.Equal(expected, trace.EnergyBalance.EscapedPowerWatts, 12);
            Assert.Equal(1 - expected, trace.EnergyBalance.AbsorbedPowerWatts, 12);
        }
        else Assert.Equal(1, trace.EnergyBalance.AbsorbedPowerWatts, 12);
    }

    [Fact]
    public async Task LiveMaterialChainsSurviveNativeSaveAndRejectDeletionCyclesAndNonRefractiveMasters()
    {
        var master = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with { Enabled = false, Parameters = new StandardLensParameters(Material: "Air") };
        var middle = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with { Enabled = false, Parameters = new StandardLensParameters(Material: "PMMA") { MaterialSourceId = master.Id } };
        var target = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with { Parameters = new StandardLensParameters(0, 0, 0, 0, 4, 5, "PMMA") { MaterialSourceId = middle.Id, InnerRadiusMillimeters = 1 } };
        var doc = new NonSequentialDocument("links", [new("green", 550, 1, true)], [master, middle, target], traceSettings: new() { UseUnpolarizedFresnel = false, SplitFresnelRays = false });
        Assert.Equal("Air", doc.ResolveLensMaterial((StandardLensParameters)target.Parameters));
        doc.Replace(master.Id, master with { Parameters = ((StandardLensParameters)master.Parameters) with { Material = "BK7" } });
        Assert.Equal("BK7", doc.ResolveLensMaterial((StandardLensParameters)target.Parameters));
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(new(2, 0, -1), new(0, 0, 1), 550)));
        var s = trace.Branches.Single().Segments;
        Assert.Equal(4, s[1].End.Z - s[0].End.Z, 12);
        Assert.Equal(4 * Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550), s[1].CumulativeOpticalPathLength - s[0].CumulativeOpticalPathLength, 10);
        Assert.Throws<InvalidOperationException>(() => doc.Remove(master.Id));
        Assert.Throws<InvalidOperationException>(() => doc.RemoveObjects(new HashSet<Guid> { middle.Id }));
        Assert.Throws<InvalidDataException>(() => doc.Replace(master.Id, master with { Parameters = ((StandardLensParameters)master.Parameters) with { MaterialSourceId = target.Id } }));
        Assert.Throws<InvalidDataException>(() => doc.Move(master.Id, 2));
        Assert.Throws<InvalidDataException>(() => doc.Replace(master.Id, master with { Parameters = ((StandardLensParameters)master.Parameters) with { Behavior = NonSequentialSurfaceBehavior.Reflective } }));
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("annular.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 52);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal("BK7", restored.ResolveLensMaterial((StandardLensParameters)restored.FindObject(target.Id).Parameters));
        using var database = new MemoryStream(); using (var writer = new NonSequentialRayDatabaseWriter(database, NonSequentialRayDatabaseHeader.Create(doc), true))
        { foreach (var branch in trace.Branches) writer.OnBranch(branch); writer.Complete(); }
        database.Position = 0; using var reader = new NonSequentialRayDatabaseReader(database, true); Assert.Equal(s.Select(x => x.CumulativeOpticalPathLength), reader.ReadBranches().Single().Segments.Select(x => x.CumulativeOpticalPathLength));
    }

    [Fact]
    public async Task OriginalFiveRingsPreserveTheirSourceStateAndEachExactOpticalSurfaceIsProbed()
    {
        var import = ZemaxNonSequentialReader.Read(OriginalPath); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics));
        Assert.Equal(File.ReadAllBytes(OriginalPath), import.OriginalBytes()); var doc = import.Document!;
        Assert.Equal(0, NonSequentialDocumentTracer.SourceRayCount(doc)); Assert.Equal(5, doc.Objects.Count(o => o.Parameters is StandardLensParameters));
        var initial = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly)); Assert.Equal(0, initial.TotalSegmentCount);
        var rays = 0; var boundaries = 0;
        foreach (var item in doc.Objects.Where(o => o.Parameters is StandardLensParameters))
        {
            var p = (StandardLensParameters)item.Parameters;
            var own = new NonSequentialDocument("independent ring", doc.Wavelengths, doc.Objects.Select(o => o with { Enabled = o.Id == item.Id }).ToArray(), traceSettings: doc.TraceSettings with { SplitFresnelRays = false, UseUnpolarizedFresnel = false });
            foreach (var angle in Enumerable.Range(0, 16).Select(i => i * Math.PI / 8))
            {
                var r = (p.InnerRadiusMillimeters + p.SemiDiameterMillimeters) / 2;
                var ray = new RealRay(own.ToWorldPoint(item.Id, new(r * Math.Cos(angle), r * Math.Sin(angle), -1)), own.ToWorldDirection(item.Id, new(0, 0, 1)), 550);
                var trace = new NonSequentialDocumentTracer().Trace(own, Optic.CreateBlank().Materials, new(DirectRay: ray));
                var segments = trace.Branches.Single().Segments; Assert.Contains(segments, s => s.FaceNumber == 1); Assert.Contains(segments, s => s.FaceNumber == 2);
                Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 9); rays++; boundaries += segments.Count;
            }
        }
        using var files = new CameraSensorFileTests.TemporaryFiles(); var project = files.Path("original.staropt"); await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), project);
        var restored = (await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!; Assert.Equal(4, restored.Objects.Count(o => o.Parameters is StandardLensParameters { MaterialSourceId: not null }));
        Assert.All(restored.Objects.Select(o => o.Parameters).OfType<StandardLensParameters>(), l => Assert.Equal("MISC:PMMA", restored.ResolveLensMaterial(l)));
        output.WriteLine(JsonSerializer.Serialize(new { File = Path.GetFileName(OriginalPath), import.SourceSha256, SavedSourceRays = 0, Rings = 5, IndependentFormalRays = rays, PhysicalBoundaryHits = boundaries, MaterialLinks = 4 }));
    }

    [Fact]
    public void NativeMaterialPickupUsesTheDriverAndUnimplementedAsphericTermsRemainBlocked()
    {
        var text = File.ReadAllText(OriginalPath); var at = text.IndexOf("PMMA", StringComparison.Ordinal); Assert.True(at > 0);
        var changed = text[..at] + "N-BK7" + text[(at + 4)..]; var import = ZemaxNonSequentialReader.Parse(changed);
        Assert.True(import.CanApply, string.Join('\n', import.Diagnostics));
        var doc = import.Document!; var expected = doc.ResolveLensMaterial((StandardLensParameters)doc.Objects[0].Parameters);
        Assert.Contains("N-BK7", expected); Assert.All(doc.Objects.Select(o => o.Parameters).OfType<StandardLensParameters>(), p => Assert.Equal(expected, doc.ResolveLensMaterial(p)));
        var highOrder = System.Text.RegularExpressions.Regex.Replace(text, @"(?m)^(\s*NSOD 19\s+)0\.000000000000E\+00", "${1}1.000000000000E-05");
        Assert.NotEqual(text, highOrder); var blocked = ZemaxNonSequentialReader.Parse(highOrder);
        Assert.False(blocked.CanApply); Assert.Contains(blocked.Diagnostics, d => d.Blocking && d.Message.Contains("高阶"));
    }

    [Fact]
    public void ThicknessAtANonzeroRadialApertureIsConvertedToTheActualRearVertex()
    {
        var text = File.ReadAllText(OriginalPath);
        text = new System.Text.RegularExpressions.Regex(@"(?m)^(\s*NSOD 5\s+)0\.000000000000E\+00").Replace(text, "${1}9.000000000000E+00", 1);
        var import = ZemaxNonSequentialReader.Parse(text); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics));
        var doc = import.Document!; var id = doc.Objects[0].Id; var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        var front = scene.IntersectObject(id, new(new(9, 0, -1), new(0, 0, 1), 550))!;
        var back = scene.IntersectObject(id, new(front.Position + new Vector3D(0, 0, .0001), new(0, 0, 1), 550))!;
        Assert.Equal(1, front.FaceNumber); Assert.Equal(2, back.FaceNumber); Assert.Equal(9, back.Position.Z - front.Position.Z, 10);
    }

    [Fact]
    public void InnerWallsRetainTheirTruePositionAndNormalsUnderRigidTiltAndDecenter()
    {
        var doc = Scene(new(0, 0, 0, 0, 4, 5, "Air") { InnerRadiusMillimeters = 1 }); var item = doc.Objects[0];
        doc.Replace(item.Id, item with { LocalCoordinateSystem = new(new(7, -11, 23), 15, 20, 30) });
        var origin = doc.ToWorldPoint(item.Id, new(0, 0, 2)); var direction = doc.ToWorldDirection(item.Id, new(1, 0, 0));
        var hit = NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(origin, direction, 550))!;
        Assert.Equal(6, hit.FaceNumber); Assert.True(hit.Entering); Assert.InRange((hit.Position - doc.ToWorldPoint(item.Id, new(1, 0, 2))).Length, 0, 1e-10);
        Assert.InRange((hit.Normal - doc.ToWorldDirection(item.Id, new(-1, 0, 0))).Length, 0, 1e-12);
    }
}

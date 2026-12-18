using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialBooleanOpticsTests
{
    internal static (NonSequentialDocument Doc, Guid A, Guid B, Guid Solid) Scene(
        NonSequentialRuledGrating? grating = null, NonSequentialMeshCoatings? coatings = null,
        string material = "Air", bool polarized = false, bool mirror = false, double clock = 0)
    {
        var a = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Enabled = false,
            LocalCoordinateSystem = new(new(10, 20, 30), 13, 27, 41),
            Parameters = new StandardLensParameters(0, 0, 0, 0, 2, 5, "Air") { Grating = grating, IdealCoatings = coatings }
        };
        var b = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        { Enabled = false, ReferenceObjectId = a.Id, LocalCoordinateSystem = new(new(0, 0, 1)), Parameters = new BoxParameters(20, 20, 6) };
        var solid = new NonSequentialObjectDefinition(Guid.NewGuid(), "optical intersection", NonSequentialObjectKind.BooleanSolid, true, true,
            new(new(0, 0, 10), 17, -23, clock), null, null, new BooleanSolidParameters("A&B", [a.Id, b.Id], material,
                mirror ? NonSequentialSurfaceBehavior.Reflective : NonSequentialSurfaceBehavior.Refractive));
        var doc = new NonSequentialDocument("Boolean surface optics", [new("green", 550, 1, true)], [a, b, solid],
            traceSettings: new() { UsePolarization = polarized, UseUnpolarizedFresnel = false, SplitFresnelRays = false });
        return (doc, a.Id, b.Id, solid.Id);
    }

    private static NonSequentialDocumentTraceResult Trace(NonSequentialDocument doc, Guid solid, Vector3D localOrigin,
        Vector3D? localDirection = null, NonSequentialSplittingMode splitting = NonSequentialSplittingMode.None) =>
        new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new(doc.ToWorldPoint(solid, localOrigin), doc.ToWorldDirection(solid, localDirection ?? new(0, 0, 1)), 550),
            SplittingMode: splitting, MinimumRelativeIntensity: 1e-12));

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 71)]
    [InlineData(true, 0)]
    [InlineData(true, 71)]
    public void CoatedBooleanFacesRetainPhysicalPowerAndCompositeFaceIdentity(bool polarized, double clock)
    {
        var (doc, a, _, id) = Scene(coatings: new([new(1, .8), new(2, .6)]), polarized: polarized, clock: clock);
        var result = Trace(doc, id, new(.2, .3, -1), splitting: NonSequentialSplittingMode.FullFresnel);
        var forward = doc.ToWorldDirection(id, new(0, 0, 1));
        var transmitted = result.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.Escaped
            && b.FinalDirection is { } d && d.X * forward.X + d.Y * forward.Y + d.Z * forward.Z > .99).Sum(b => b.FinalIntensity);
        Assert.Equal(.8 * .6 / (1 - .2 * .4), transmitted, 10);
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 10);
        Assert.All(result.Branches.SelectMany(b => b.Segments), s => Assert.Equal(id, s.ObjectId));
        Assert.All(result.Branches.SelectMany(b => b.Segments), s => Assert.Contains(s.FaceNumber, new[] { 1, 2 }));
        var parent = doc.FindObject(a);
        var identity = NonSequentialSceneHasher.Compute(doc);
        doc.Replace(a, parent with { Parameters = ((StandardLensParameters)parent.Parameters) with { IdealCoatings = new([new(1, .5)]) } });
        Assert.NotEqual(identity, NonSequentialSceneHasher.Compute(doc));
        Assert.Equal(.5, Trace(doc, id, new(.2, .3, -1)).EnergyBalance.EscapedPowerWatts, 11);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 67)]
    [InlineData(true, 0)]
    [InlineData(true, 67)]
    public void GratingUsesTheResultMaterialAndRotatesWithTheBooleanNotTheTemplate(bool polarized, double clock)
    {
        var (doc, a, _, id) = Scene(new(.2, 1), material: "BK7", polarized: polarized, clock: clock);
        var trace = Trace(doc, id, new(.2, .4, -1));
        var segment = trace.Branches.SelectMany(b => b.Segments).First(s => s.FaceNumber == 1 && s.InteractionKind == RayInteractionKind.Transmitted);
        var local = doc.ToLocalDirection(id, segment.OutgoingDirection);
        var n = Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550);
        Assert.Equal(0, local.X, 10); Assert.Equal(.11 / n, local.Y, 10); Assert.True(local.Z > 0);
        Assert.Equal(.11, doc.ToLocalDirection(id, trace.Branches.Last().FinalDirection!.Value).Y, 10);
        Assert.Equal(id, segment.ObjectId); Assert.Equal(1, segment.FaceNumber);
        var parent = doc.FindObject(a);
        doc.Replace(a, parent with { LocalCoordinateSystem = new(new(110, -40, 230), -21, 9, 73) });
        var moved = Trace(doc, id, new(.2, .4, -1));
        var after = moved.Branches.SelectMany(b => b.Segments).First(s => s.FaceNumber == 1 && s.InteractionKind == RayInteractionKind.Transmitted);
        Assert.InRange((segment.End - after.End).Length, 0, 1e-10);
        Assert.InRange((segment.OutgoingDirection - after.OutgoingDirection).Length, 0, 1e-10);
    }

    [Fact]
    public void NonFirstTemplatePhaseUsesItsOwnGrooveCoordinateAndNeverTheBooleanLocalY()
    {
        var (doc, a, b, id) = Scene(new(.2, 1), material: "BK7", polarized: true);
        // With B first in the expression, A's local origin is displaced in the result.
        var first = doc.FindObject(a); doc.Replace(a, first with { LocalCoordinateSystem = new(new(10, 0, 0)) });
        var second = doc.FindObject(b); doc.Replace(b, second with { ReferenceObjectId = null, LocalCoordinateSystem = new(new(12, 3, 1)) });
        var item = doc.FindObject(id); doc.Replace(id, item with
        {
            LocalCoordinateSystem = CoordinateSystem.Global,
            Parameters = new BooleanSolidParameters("B&A", [a, b], "BK7")
        });
        Complex Field(double y)
        {
            var trace = Trace(doc, id, new(-1.8, y - 3, -4));
            var back = trace.Branches.SelectMany(r => r.Segments).Last(s => s.FaceNumber == 2);
            Assert.Equal(id, back.ObjectId); return back.IncidentField!.State.First.Field.X;
        }
        const double dy = .0011;
        var ratio = Field(.40037 + dy) / Field(.40037); ratio /= ratio.Magnitude;
        var expected = Complex.FromPolarCoordinates(1, 2 * Math.PI * .2 * dy * 1000);
        Assert.InRange(Complex.Abs(ratio - expected), 0, 1e-8);
        // Absolute phase also agrees with an independent ordinary lens at the same physical plane.
        var reference = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        { LocalCoordinateSystem = new(new(-2, -3, -1)), Parameters = new StandardLensParameters(0, 0, 0, 0, 2, 5, "BK7") { Grating = new(.2, 1) } };
        var independent = new NonSequentialDocument("ordinary lens", doc.Wavelengths, [reference], traceSettings: doc.TraceSettings);
        var ray = new RealRay(new(-1.8, .40037 - 3, -4), new(0, 0, 1), 550);
        var result = new NonSequentialDocumentTracer().Trace(independent, Optic.CreateBlank().Materials, new(DirectRay: ray));
        var ordinary = result.Branches.SelectMany(r => r.Segments).Last(s => s.FaceNumber == 2).IncidentField!.State.First.Field.X;
        Assert.InRange(Complex.Abs(Field(.40037) - ordinary), 0, 1e-8);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SubtractedCoatedCavityFlipsNormalAndUsesActualIncidentAndExitMedia(bool polarized)
    {
        var outer = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        { Enabled = false, Parameters = new BoxParameters(20, 20, 10) };
        var cavity = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        { Enabled = false, LocalCoordinateSystem = new(new(0, 0, -2)), Parameters = new StandardLensParameters(0, 0, 0, 0, 4, 4, "Air") { IdealCoatings = new([new(1, .3)]) } };
        var solid = new NonSequentialObjectDefinition(Guid.NewGuid(), "coated cavity", NonSequentialObjectKind.BooleanSolid, true, true,
            CoordinateSystem.Global, null, null, new BooleanSolidParameters("A-B", [outer.Id, cavity.Id], "BK7"));
        var doc = new NonSequentialDocument("cavity", [new("green", 550, 1, true)], [outer, cavity, solid],
            traceSettings: new() { UsePolarization = polarized, UseUnpolarizedFresnel = false, SplitFresnelRays = false });
        var direction = new Vector3D(.1, 0, Math.Sqrt(.99)); var trace = Trace(doc, solid.Id, new(.1, 0, -3), direction);
        var hit = trace.Branches.First().Segments.First(); Assert.True(hit.SurfaceNormal.Z > 0);
        Assert.Equal(1_000_001, hit.FaceNumber); Assert.Equal(solid.Id, hit.ObjectId);
        Assert.Equal(Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550) * .1, hit.OutgoingDirection.X, 10);
        var next = trace.Branches.First().Segments[1]; Assert.Equal(.3, next.Intensity / hit.Intensity, 10);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 10);
        doc.TraceSettings = doc.TraceSettings with { MaximumSegmentsPerRay = 1 };
        var tir = Trace(doc, solid.Id, new(.1, 0, -3), new(Math.Sqrt(.75), 0, .5));
        var reflected = tir.Branches.First().Segments.First();
        Assert.Equal(RayInteractionKind.TotalInternalReflection, reflected.InteractionKind);
        Assert.Equal(-.5, reflected.OutgoingDirection.Z, 10); Assert.Equal(1, tir.EnergyBalance.AccountedPowerWatts, 10);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ReflectiveGratingsDiffractInBothOrdinaryAndBooleanPaths(bool boolean, bool polarized)
    {
        var (doc, _, _, id) = Scene(new(.2, 1, true, [new(-1, .25, 0), new(0, .5, 0), new(1, .25, 0)]), mirror: true, polarized: polarized);
        if (!boolean)
        {
            var mirror = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
            {
                Parameters = new StandardLensParameters(0, 0, 0, 0, 2, 5, "Air")
                {
                    Behavior = NonSequentialSurfaceBehavior.Reflective,
                    Grating = new(.2, 1, true, [new(-1, .25, 0), new(0, .5, 0), new(1, .25, 0)])
                }
            };
            doc = new("ordinary reflective grating", doc.Wavelengths, [mirror], traceSettings: doc.TraceSettings); id = mirror.Id;
        }
        var trace = Trace(doc, id, new(.2, .3, -1), splitting: NonSequentialSplittingMode.FullFresnel);
        var paths = trace.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.Escaped).ToArray(); Assert.Equal(3, paths.Length);
        Assert.Equal(new[] { .25, .25, .5 }, paths.Select(p => p.FinalIntensity).Order().ToArray());
        var directions = paths.Select(p => doc.ToLocalDirection(id, p.FinalDirection!.Value)).OrderBy(p => p.Y).ToArray();
        foreach (var (expected, actual) in new[] { -.11, 0, .11 }.Zip(directions))
        { Assert.Equal(expected, actual.Y, 10); Assert.True(actual.Z < 0); }
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 11);
    }

    [Fact]
    public async Task OpticalInheritanceRoundTripsWithVersionGateAndLiveParentProperties()
    {
        var (doc, _, _, id) = Scene(new(.2, 1), new([new(1, .7)])); using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("optical-boolean.staropt"); await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var before = Trace(doc, id, new(.2, .3, -1)); var after = Trace(restored, id, new(.2, .3, -1));
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 56);
        var plain = Scene().Doc; var oldPath = files.Path("plain-boolean.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: plain), oldPath);
        NonSequentialGaussianScatteringTests.RejectDowngrade(oldPath, 51);
    }

    [Fact]
    public void SecondParentOpticalFacesKeepCompositeIdsAndDatabaseInvalidatesWhenTheirGratingChanges()
    {
        var (doc, a, b, id) = Scene(new(.2, 1), polarized: true);
        var solid = doc.FindObject(id); doc.Replace(id, solid with { Parameters = new BooleanSolidParameters("B&A", [b, a]) });
        var trace = Trace(doc, id, new(.2, .3, -1));
        var front = trace.Branches.SelectMany(p => p.Segments).First(p => p.FaceNumber == 1_000_001 && p.InteractionKind == RayInteractionKind.Transmitted);
        Assert.Equal(.11, doc.ToLocalDirection(id, front.OutgoingDirection).Y, 11);
        using var data = new MemoryStream();
        using (var writer = new NonSequentialRayDatabaseWriter(data, NonSequentialRayDatabaseHeader.Create(doc), true))
        { foreach (var branch in trace.Branches) writer.OnBranch(branch); writer.Complete(); }
        data.Position = 0; using var reader = new NonSequentialRayDatabaseReader(data, true);
        Assert.False(reader.IsStale(doc));
        Assert.Equal(JsonSerializer.Serialize(trace.Branches), JsonSerializer.Serialize(reader.ReadBranches().ToArray()));
        var parent = doc.FindObject(a); doc.Replace(a, parent with { Parameters = parent.Parameters with { Grating = new(.3, 1) } });
        Assert.True(reader.IsStale(doc));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CurvedInheritedGroovesAndFilmsAgreeWithAnIndependentOrdinaryLens(bool polarized)
    {
        var (doc, a, _, id) = Scene(new(.2, 1), new([new(1, .7)]), material: "BK7", polarized: polarized, clock: 39);
        var parent = doc.FindObject(a); var curved = ((StandardLensParameters)parent.Parameters) with
        { FrontRadiusMillimeters = 30, BackRadiusMillimeters = -50, FrontConic = -1 };
        doc.Replace(a, parent with { Parameters = curved });
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        { LocalCoordinateSystem = doc.FindObject(id).LocalCoordinateSystem, Parameters = curved with { Material = "BK7" } };
        var ordinary = new NonSequentialDocument("independent curved lens", doc.Wavelengths, [lens], traceSettings: doc.TraceSettings);
        var left = Trace(doc, id, new(.2, .4, -1)); var right = Trace(ordinary, lens.Id, new(.2, .4, -1));
        var actual = left.Branches.Last().Segments; var expected = right.Branches.Last().Segments;
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < actual.Count; i++)
        {
            Assert.InRange((actual[i].End - expected[i].End).Length, 0, 1e-8);
            Assert.InRange((actual[i].OutgoingDirection - expected[i].OutgoingDirection).Length, 0, 1e-10);
            Assert.Equal(expected[i].CumulativeOpticalPathLength, actual[i].CumulativeOpticalPathLength, 8);
            Assert.Equal(expected[i].Intensity, actual[i].Intensity, 10);
        }
    }

    [Fact]
    public void NativeReflectiveGratingUsesItsSavedOrderAtTheFrontAndSpecularBackFace()
    {
        var text = "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nSURF 1\nNSOH NSC_DGRL 0 0\nNSOP 0 0 0 0 0 0 MIRROR\n"
            + string.Join('\n', new[] { 0d, 0, 5, 5, 2, 0, 0, 5, 5, .2, 1, 0 }.Select((v, i) => FormattableString.Invariant($"NSOD {i + 1} {v:R} 0")));
        var import = Core.FileIO.ZemaxNonSequentialReader.Parse(text);
        Assert.True(import.CanApply, string.Join('\n', import.Diagnostics)); var doc = import.Document!; var id = doc.Objects.Single().Id;
        var front = Trace(doc, id, new(.1, .2, -1)).Branches.Last().FinalDirection!.Value;
        Assert.Equal(.11, front.Y, 11); Assert.True(front.Z < 0);
        var back = Trace(doc, id, new(.1, .2, 3), new(0, 0, -1)).Branches.Single().FinalDirection!.Value;
        Assert.Equal(0, back.Y, 11); Assert.Equal(1, back.Z, 11);
    }

    [Fact]
    public void AmbiguousCoincidentOpticalFacesAreRejectedRatherThanSelectingAnArbitraryFilm()
    {
        var (doc, a, b, id) = Scene(coatings: new([new(1, .8)]));
        var parent = doc.FindObject(a); var second = doc.FindObject(b);
        doc.Replace(b, second with
        {
            ReferenceObjectId = null,
            LocalCoordinateSystem = parent.LocalCoordinateSystem,
            Kind = NonSequentialObjectKind.StandardLens,
            Parameters = new StandardLensParameters(0, 0, 0, 0, 3, 5, "Air")
        });
        Assert.Contains("重合", Assert.Throws<NotSupportedException>(() => Trace(doc, id, new(.2, .3, -1))).Message);
        // At the shared front plane neither parent has an active response when only A's back is coated.
        doc.Replace(a, parent with { Parameters = ((StandardLensParameters)parent.Parameters) with { IdealCoatings = new([new(2, .7)]) } });
        Assert.Equal(.7, Trace(doc, id, new(.2, .3, -1)).EnergyBalance.EscapedPowerWatts, 11);
    }

    [Fact]
    public void ConcaveMeshParentCoatingsAffectTheMaterialLegButLeaveItsGapOpen()
    {
        var imported = NonSequentialConcaveExtrusionTests.Import("-3 -3\n3 -3\n3 -1\n-1 -1\n-1 1\n3 1\n3 3\n-3 3\nBRK");
        Assert.True(imported.CanApply); var source = imported.Document!; var parent = source.Objects.Single();
        parent = parent with { Enabled = false, Parameters = parent.Parameters with { IdealCoatings = new([new(1, .6)]) } };
        var solid = new NonSequentialObjectDefinition(Guid.NewGuid(), "coated concave solid", NonSequentialObjectKind.BooleanSolid, true, true,
            CoordinateSystem.Global, null, null, new BooleanSolidParameters("A", [parent.Id]));
        var doc = new NonSequentialDocument("mesh optics", source.Wavelengths, [parent, solid], meshAssets: source.MeshAssets,
            traceSettings: new() { SplitFresnelRays = false, UseUnpolarizedFresnel = false });
        var leg = Trace(doc, solid.Id, new(-2, 0, -1)); Assert.Equal(.6, leg.EnergyBalance.EscapedPowerWatts, 11);
        Assert.All(leg.Branches.Single().Segments, s => Assert.Equal(solid.Id, s.ObjectId));
        var gap = Trace(doc, solid.Id, new(0, 0, -1)); Assert.Equal(1, gap.EnergyBalance.EscapedPowerWatts, 11); Assert.Equal(0, gap.TotalSegmentCount);
    }

    [Fact]
    public void UnsupportedCombinedSurfaceModelsAndIncompatibleMaterialsRemainRejected()
    {
        Assert.Throws<NotSupportedException>(() => Scene(coatings: new([new(1, .5)]), mirror: true));
        var (doc, a, _, _) = Scene(); var parent = doc.FindObject(a);
        Assert.Throws<NotSupportedException>(() => doc.Replace(a, parent with
        {
            Parameters = parent.Parameters with
            { Waveplate = new("BK7", new(0, 0, 1)) }
        }));
        Assert.Throws<NotSupportedException>(() => doc.Replace(a, parent with
        {
            Parameters = new StandardLensParameters(0, 0, 0, 0, 2, 5, "Air")
            { Behavior = NonSequentialSurfaceBehavior.Absorbing, Grating = new(.2, 1) }
        }));
    }
}

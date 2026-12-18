using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialLambertianSplitTests
{
    internal static NonSequentialDocument Scene(double fraction = .4, int rays = 3, bool refractive = false)
    {
        var surface = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        {
            Parameters = new PlaneRectangleParameters(20, 20,
            refractive ? NonSequentialSurfaceBehavior.Refractive : NonSequentialSurfaceBehavior.Reflective, "Air", "BK7")
            { LambertianSettings = new([new(1, fraction, rays)], true) }
        };
        return new("physical face scattering", [new("green", 550, 1, true)], [surface], traceSettings: new());
    }
    internal static NonSequentialDocumentTraceResult Trace(NonSequentialDocument doc,
        NonSequentialSplittingMode mode = NonSequentialSplittingMode.FullFresnel, int seed = 1,
        Vector3D? origin = null, Vector3D? direction = null, int? maxBranches = null, double minimum = 0) =>
        new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(origin ?? new(0, 0, -1), direction ?? new(0, 0, 1), 550),
            SplittingMode: mode, RandomSeed: seed, MaximumActiveBranches: maxBranches, MinimumRelativeIntensity: minimum));

    [Theory]
    [InlineData(0, 3, 1)]
    [InlineData(.4, 3, 4)]
    [InlineData(1, 3, 3)]
    [InlineData(.4, 0, 1)]
    public void FullSplittingPartitionsMirrorPowerAndKeepsEachDirectionInItsHemisphere(double f, int n, int count)
    {
        var doc = Scene(f, n); var result = Trace(doc);
        var escaped = result.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.Escaped).ToArray();
        Assert.Equal(count, escaped.Length); Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 12);
        foreach (var b in escaped)
        {
            var s = b.Segments.Last(); Assert.Equal(doc.Objects[0].Id, s.ObjectId); Assert.Equal(1, s.FaceNumber);
            Assert.True(b.FinalDirection!.Value.Z < 0);
            Assert.Equal(s.InteractionKind == RayInteractionKind.DiffuseReflection ? f / n : n == 0 ? 1 : 1 - f, b.FinalIntensity, 12);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FresnelIsAppliedBeforeBothReflectedAndTransmittedDiffuseChannels(bool reverse)
    {
        var doc = Scene(refractive: true);
        if (reverse) doc.AmbientMaterial = "BK7";
        var result = Trace(doc, origin: new(0, 0, reverse ? 1 : -1), direction: new(0, 0, reverse ? -1 : 1));
        var n = Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550);
        var r = Math.Pow((n - 1) / (n + 1), 2);
        var ends = result.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.Escaped).ToArray();
        Assert.Equal(8, ends.Length);
        var incident = 1 - result.EnergyBalance.AbsorbedPowerWatts;
        Assert.Equal(incident * r, ends.Where(b => b.Segments.Last().InteractionKind is RayInteractionKind.Reflected or RayInteractionKind.DiffuseReflection).Sum(b => b.FinalIntensity), 12);
        foreach (var b in ends)
        {
            var kind = b.Segments.Last().InteractionKind;
            var reflection = kind is RayInteractionKind.Reflected or RayInteractionKind.DiffuseReflection;
            var diffuse = kind is RayInteractionKind.DiffuseReflection or RayInteractionKind.DiffuseTransmission;
            Assert.Equal(incident * (reflection ? r : 1 - r) * (diffuse ? .4 / 3 : .6), b.FinalIntensity, 12);
            Assert.True(b.FinalDirection!.Value.Z * (reverse ? -1 : 1) * (reflection ? -1 : 1) > 0);
        }
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Theory]
    [InlineData(NonSequentialSplittingMode.None)]
    [InlineData(NonSequentialSplittingMode.SimpleStochastic)]
    public void NonSplittingUsesBernoulliScatteringAndIgnoresTheSavedScatterRayCount(NonSequentialSplittingMode mode)
    {
        var a = Scene(rays: 3); var b = Scene(rays: 300);
        var diffuse = 0; double cosine = 0;
        for (var seed = 1; seed <= 2048; seed++)
        {
            var x = Trace(a, mode, seed); var y = Trace(b, mode, seed);
            var end = Assert.Single(x.Branches, p => p.TerminationReason == NonSequentialTerminationReason.Escaped);
            var other = Assert.Single(y.Branches, p => p.TerminationReason == NonSequentialTerminationReason.Escaped);
            Assert.Equal(end.FinalDirection, other.FinalDirection); Assert.Equal(1, end.FinalIntensity, 12);
            if (end.Segments.Last().InteractionKind == RayInteractionKind.DiffuseReflection)
            { diffuse++; cosine -= end.FinalDirection!.Value.Z; }
        }
        Assert.InRange(diffuse / 2048d, .37, .43); Assert.InRange(cosine / diffuse, .64, .69);
    }

    [Fact]
    public void NonSplitTransmissionAccountsForTheOmittedReflectionAndLimitsAccountForEveryDiscardedPath()
    {
        var result = Trace(Scene(refractive: true), NonSequentialSplittingMode.None);
        var r = Math.Pow((Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550) - 1)
            / (Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550) + 1), 2);
        Assert.Equal(r, result.EnergyBalance.TruncatedPowerWatts, 12);
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 12);
        var branchCap = Trace(Scene(), maxBranches: 1);
        var intensityCutoff = Trace(Scene(), minimum: .2);
        Assert.Equal(0, branchCap.EnergyBalance.BelowMinimumIntensityWatts);
        Assert.Equal(.4, intensityCutoff.EnergyBalance.BelowMinimumIntensityWatts, 12);
        foreach (var limited in new[] { branchCap, intensityCutoff })
        { Assert.Equal(.4, limited.EnergyBalance.TruncatedPowerWatts, 12); Assert.Equal(1, limited.EnergyBalance.AccountedPowerWatts, 12); }
    }

    [Fact]
    public void ZeroScatterRaysDisableScatteringWithoutChangingTheRandomStreamOrTheOrdinaryRay()
    {
        var off = Scene(.9, 0); var bare = Scene(0, 0);
        Assert.Equal(JsonSerializer.Serialize(Trace(off)), JsonSerializer.Serialize(Trace(bare)).Replace(bare.Objects[0].Id.ToString(), off.Objects[0].Id.ToString()));
    }

    [Theory]
    [InlineData("coherent")]
    [InlineData("psf")]
    public void UnsupportedFieldTransportIsNeverSilentlyTreatedAsScalarPower(string field)
    {
        var doc = Scene();
        if (field == "psf")
        {
            doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false };
            doc.Insert(doc.Objects.Count, NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            { Parameters = new DetectorRectangleParameters() { PsfWavelengthNumber = 1 } });
            doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = true };
        }
        else doc.TraceSettings = doc.TraceSettings with { CoherentDetection = true };
        Assert.Throws<NotSupportedException>(() => Trace(doc));
    }

    [Fact]
    public void PolarizedScatteredBranchesReachTheNextDetectorWithRealTransverseFields()
    {
        var doc = Scene(); doc.TraceSettings = doc.TraceSettings with { UsePolarization = true };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, -2)), Parameters = new DetectorRectangleParameters(200, 200, 5, 5, false) };
        doc.Insert(doc.Objects.Count, detector);
        var result = Trace(doc); var ends = result.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.DetectorHit).ToArray();
        Assert.Equal(4, ends.Length);
        foreach (var branch in ends)
        {
            var segment = branch.Segments.Last(); var field = Assert.IsType<NonSequentialIncidentField>(segment.IncidentField); var k = segment.OutgoingDirection;
            Assert.InRange(Math.Abs(field.State.Power - 1), 0, 1e-14);
            foreach (var mode in new[] { field.State.First.Field, field.State.Second.Field })
                Assert.InRange(System.Numerics.Complex.Abs(mode.X * k.X + mode.Y * k.Y + mode.Z * k.Z), 0, 1e-14);
        }
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Fact]
    public void BoundedFanoutIsValidatedAlsoForARequestOverrideAndLegacyRowsCannotBeActivated()
    {
        var doc = Scene(1, 300); doc.TraceSettings = doc.TraceSettings with { SplitFresnelRays = false };
        var large = doc.Objects[0]; doc.Replace(large.Id, large with { Parameters = large.Parameters with { LambertianSettings = new([new(1, 1, 301)], true) } });
        Assert.Throws<NotSupportedException>(() => Trace(doc));
        Assert.Equal(1, Trace(doc, NonSequentialSplittingMode.None).EnergyBalance.EscapedPowerWatts, 12);
        var legacy = JsonSerializer.Deserialize<NonSequentialLambertianSettings>("{\"Faces\":[{\"FaceNumber\":0,\"Fraction\":0.4,\"ScatterRayCount\":3}]}")!;
        Assert.False(legacy.PhysicalFaceNumbers);
        var item = doc.Objects[0]; doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false };
        doc.Replace(item.Id, item with { Parameters = item.Parameters with { LambertianSettings = legacy } });
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = true };
        Assert.Throws<NotSupportedException>(() => Trace(doc, NonSequentialSplittingMode.None));
    }

    [Fact]
    public async Task PhysicalFaceSettingsRoundTripWithVersion57AndDatabaseReplayAndMutationIdentity()
    {
        var doc = Scene(refractive: true); var before = Trace(doc);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("scatter.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 57);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(Trace(restored)));
        using var data = new MemoryStream();
        using (var writer = new NonSequentialRayDatabaseWriter(data, NonSequentialRayDatabaseHeader.Create(doc), true))
        { foreach (var b in before.Branches) writer.OnBranch(b); writer.Complete(); }
        data.Position = 0; using var reader = new NonSequentialRayDatabaseReader(data, true);
        Assert.Equal("FaceLambertian/1", reader.Header.SurfaceBsdfProtocol);
        Assert.Equal(JsonSerializer.Serialize(before.Branches), JsonSerializer.Serialize(reader.ReadBranches().ToArray()));
        Assert.False(reader.IsStale(doc)); var item = doc.Objects[0];
        doc.Replace(item.Id, item with { Parameters = item.Parameters with { LambertianSettings = new([new(1, .7, 4)], true) } });
        Assert.True(reader.IsStale(doc));
        Assert.True(NonSequentialSurfaceBsdf.IsSupportedProtocol("MeasuredBsdfGrid/11+FaceLambertian/1"));
        Assert.False(NonSequentialSurfaceBsdf.IsSupportedProtocol("MeasuredBsdfGrid/12+FaceLambertian/1"));
        Assert.False(NonSequentialSurfaceBsdf.IsSupportedProtocol("FaceLambertian/1+FaceLambertian/1"));
    }

    private const string Header = "MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\nNSCD 20 1000 0 1e-6 1 1e-6 1 0 1 1 0 1 1000000 0 2\nSURF 1\nTYPE NONSEQCO\n";
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void NativePartialAndZeroCountLambertianReadsAsAnExecutablePhysicalFace(int count)
    {
        var imported = ZemaxNonSequentialReader.Parse(Header + "NSOH NSC_RECT 0 0 partial\nNSOP 0 0 0 0 0 0 MIRROR\nNSOD 1 5\nNSOD 2 5\n"
            + $"NSCS 2 0 1 .4 0 {count} 0 0 0 0\n");
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics.Select(d => d.Message)));
        var settings = imported.Document!.Objects[0].Parameters.LambertianSettings!;
        Assert.True(settings.PhysicalFaceNumbers); Assert.Equal(1, Assert.Single(settings.Faces).FaceNumber);
        Assert.Equal(count, settings.Faces[0].ScatterRayCount);
        Assert.Equal(1, Trace(imported.Document).EnergyBalance.AccountedPowerWatts, 12);
    }

    [Theory]
    [InlineData("0 .4 0 0 0 0 0 0", true)]
    [InlineData("1 .4 0 3 0 0 1 0", false)]
    [InlineData("1 .4 0 3 0 1 0 0", false)]
    public void InactiveNoneMayRetainItsFractionButUnknownFlagsStillBlock(string parameters, bool canApply)
    {
        var imported = ZemaxNonSequentialReader.Parse(Header + "NSOH NSC_RECT 0 0 partial\nNSOP 0 0 0 0 0 0 MIRROR\nNSOD 1 5\nNSOD 2 5\nNSCS 2 0 " + parameters + "\n");
        Assert.Equal(canApply, imported.CanApply);
        if (!canApply) Assert.Contains(imported.Diagnostics, d => d.Code == "UnmappedObjectRecord");
    }

    [Fact]
    public void DisabledBooleanTemplatesScatterWithTheResultNormalAndPreserveTheCompositeFaceId()
    {
        var (doc, a, b, id) = NonSequentialBooleanOpticsTests.Scene();
        var parent = doc.FindObject(a); doc.Replace(a, parent with { Parameters = parent.Parameters with { LambertianSettings = new([new(1, .4, 3)], true) } });
        var solid = doc.FindObject(id); doc.Replace(id, solid with { Parameters = new BooleanSolidParameters("B&A", [b, a], behavior: NonSequentialSurfaceBehavior.Reflective) });
        var ray = new RealRay(doc.ToWorldPoint(id, new(.2, .3, -1)), doc.ToWorldDirection(id, new(0, 0, 1)), 550);
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: ray, SplittingMode: NonSequentialSplittingMode.FullFresnel));
        var ends = result.Branches.Where(p => p.TerminationReason == NonSequentialTerminationReason.Escaped).ToArray(); Assert.Equal(4, ends.Length);
        Assert.All(ends, p =>
        {
            var s = p.Segments.Last(); Assert.Equal(id, s.ObjectId); Assert.Equal(1_000_001, s.FaceNumber);
            Assert.True(doc.ToLocalDirection(id, p.FinalDirection!.Value).Z < 0);
        });
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 12);
        doc.TraceSettings = doc.TraceSettings with { UsePolarization = true };
        doc.Validate();
        var polarized = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: ray, SplittingMode: NonSequentialSplittingMode.FullFresnel));
        Assert.Equal(4, polarized.Branches.Count(b => b.TerminationReason == NonSequentialTerminationReason.Escaped));
        Assert.Equal(1, polarized.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Fact]
    public void TotalInternalReflectionStillHasOnlyReflectedSpecularAndDiffusePower()
    {
        var doc = Scene(refractive: true); doc.AmbientMaterial = "BK7";
        var result = Trace(doc, origin: new(0, 0, 1), direction: new(Math.Sqrt(.75), 0, -.5));
        var ends = result.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.Escaped).ToArray();
        Assert.Equal(4, ends.Length); Assert.All(ends, b => Assert.True(b.FinalDirection!.Value.Z > 0));
        Assert.Contains(ends, b => b.Segments.Last().InteractionKind == RayInteractionKind.TotalInternalReflection);
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Fact]
    public void FilmTransmissionPartitionsBeforeScatteringAndInternalDiffusePathsRetainTheSolidIndex()
    {
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(0, 0, 0, 0, 1, 5, "BK7")
            { IdealCoatings = new([new(1, .8)]), LambertianSettings = new([new(1, .4, 3)], true) }
        };
        var doc = new NonSequentialDocument("film and diffuse medium", [new("green", 550, 1, true)], [lens]);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new(new(0, 0, -1), new(0, 0, 1), 550), MaximumSegmentsPerRay: 8, MinimumRelativeIntensity: 1e-10));
        var initial = trace.Branches.Where(b => b.Level == 1).Select(b => b.Segments[0]).ToArray();
        Assert.Equal(8, initial.Length);
        foreach (var s in initial)
        {
            var reflected = s.InteractionKind is RayInteractionKind.Reflected or RayInteractionKind.DiffuseReflection;
            var diffuse = s.InteractionKind is RayInteractionKind.DiffuseReflection or RayInteractionKind.DiffuseTransmission;
            Assert.Equal((reflected ? .2 : .8) * (diffuse ? .4 / 3 : .6), s.Intensity, 12);
        }
        var n = Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550);
        foreach (var branch in trace.Branches)
        {
            for (var i = 1; i < branch.Segments.Count; i++)
            {
                var before = branch.Segments[i - 1]; var next = branch.Segments[i];
                if (before.End.Z == 0 && before.OutgoingDirection.Z > 0 && before.InteractionKind is RayInteractionKind.Transmitted or RayInteractionKind.DiffuseTransmission)
                    Assert.Equal(n * next.SegmentLength, next.CumulativeOpticalPathLength - before.CumulativeOpticalPathLength, 9);
            }
        }
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 10);
    }

    [Fact]
    public void CoincidentBooleanScatteringCannotChooseAnArbitraryTemplate()
    {
        var first = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Sphere) with
        {
            Enabled = false,
            Parameters = new SphereParameters(2, "Air") { LambertianSettings = new([new(1, .4, 3)], true) }
        };
        var second = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Sphere) with { Enabled = false, Parameters = new SphereParameters(2, "Air") };
        var solid = new NonSequentialObjectDefinition(Guid.NewGuid(), "union", NonSequentialObjectKind.BooleanSolid, true, true,
            OpticalSystemDesign.Core.Coordinates.CoordinateSystem.Global, null, null,
            new BooleanSolidParameters("A+B", [first.Id, second.Id], behavior: NonSequentialSurfaceBehavior.Reflective));
        var doc = new NonSequentialDocument("ambiguous scatter", [new("green", 550, 1, true)], [first, second, solid]);
        Assert.Throws<NotSupportedException>(() => Trace(doc, origin: new(0, 0, -3)));
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false };
        Assert.Equal(1, Trace(doc, origin: new(0, 0, -3)).EnergyBalance.EscapedPowerWatts, 12);
    }

    [Fact]
    public void DirectCameraMaterialCannotOverrideAnActiveNscScatteringLaw()
    {
        var doc = Scene();
        Assert.Throws<NotSupportedException>(() => new OpticalSystemDesign.Core.Analysis.Imaging.DirectCameraScene(doc,
            [new(doc.Objects[0].Id, [.5])], []));
    }

    [Fact]
    public void InactiveScatteringRetainsGratingSettingsAndActivationRequiresAnImplementedCombination()
    {
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(0, 0, 0, 0, 1, 5, "Air")
            { Grating = new(.2, 1), LambertianSettings = new([new(1, .4, 3)], true) }
        };
        var doc = new NonSequentialDocument("dormant scattering and grating", [new("green", 550, 1, true)], [lens],
            traceSettings: new() { TraceSurfaceScattering = false, UseUnpolarizedFresnel = false });
        Assert.Equal(1, Trace(doc).EnergyBalance.AccountedPowerWatts, 12);
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = true };
        Assert.Throws<NotSupportedException>(doc.Validate);
    }
}

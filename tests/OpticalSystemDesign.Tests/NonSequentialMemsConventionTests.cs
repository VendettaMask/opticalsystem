using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialMemsConventionTests
{
    // Independent ZRD launch/impact/outgoing controls under validation/rechecks/2026-12-13/crystal/mems.
    [Theory]
    [InlineData(0, -1.782468479025395, -0.8224366841942246, 100.13026117392847, 0, -0.3090169943749475)]
    [InlineData(90, 5.300474695535598, 6.541900828733063, 99.16048728189323, -0.30901699437494756, 0)]
    [InlineData(35, -8.673523188882285, 4.392966886233989, 100.21800362474444, -0.17724486640549364, -0.25313190266227814)]
    [InlineData(-15, -3.0423231204237435, -0.9801538153459095, 100.02523772414652, 0.07997948340457502, -0.29848749562898563)]
    public async Task ImportedHingeAndStateUseNativeSignsOnce(double axis, double x, double y, double z, double l, double m)
    {
        var read = ZemaxNonSequentialReader.Parse(FormattableString.Invariant($"""
            MODE NSC
            UNIT MM
            WAVM 1 1 1
            PWAV 1
            SURF 1
            TYPE NONSEQCO
            NSOH NSC_DMDT 0 0
            NSOP 0 0 100 0 0 0 MIRROR
            NSOD 1 1
            NSOD 2 1
            NSOD 3 24
            NSOD 4 24
            NSOD 5 9
            NSOD 6 13
            NSOD 7 -5
            NSOD 8 {axis}
            NSOD 9 2
            NSOD 10 0
            """));
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        var doc = read.OpenDocument();
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("mems.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var loaded = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        foreach (var run in new[] { doc, loaded })
        {
            var item = Assert.Single(run.Objects);
            var p = Assert.IsType<MemsMirrorParameters>(item.Parameters);
            Assert.True(p.DisplayZemaxAngles);
            Assert.Equal((9d, 13d, -5d, axis), (p.ConvertEditorAngle(p.Angle0), p.ConvertEditorAngle(p.Angle1),
                p.ConvertEditorAngle(p.Angle2), p.ConvertEditorAngle(p.AxisRotation)));
            var trace = new NonSequentialDocumentTracer().Trace(run, Optic.CreateBlank().Materials,
                new(DirectRay: new(new(x, y, 0), new(0, 0, 1), 1000)));
            var hit = Assert.Single(Assert.Single(trace.Branches).Segments);
            Assert.Equal(z, hit.End.Z, 10);
            Assert.Equal(l, hit.OutgoingDirection.X, 12);
            Assert.Equal(m, hit.OutgoingDirection.Y, 12);
            Assert.Equal(-0.9510565162951536, hit.OutgoingDirection.Z, 12);
            Assert.Single(NonSequentialDisplayGeometry.LocalFaces(run, item));
        }
    }

    [Fact]
    public void HandCreatedAndLegacyMirrorsRetainRightHandedAngles()
    {
        var mirror = new MemsMirrorParameters(angle0: 9, axisRotation: 35);
        Assert.False(mirror.DisplayZemaxAngles);
        Assert.Equal(9, mirror.ConvertEditorAngle(mirror.Angle0));
        Assert.Equal(35, mirror.ConvertEditorAngle(mirror.AxisRotation));
        Assert.DoesNotContain("DisplayZemaxAngles", System.Text.Json.JsonSerializer.Serialize(mirror));
        var doc = new NonSequentialDocument("MEMS", [new("green", 550, 1, true)],
            [NonSequentialObjectDefinition.Create(NonSequentialObjectKind.MemsMirror) with { Parameters = mirror }]);
        var hit = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(DirectRay: new(new(0, 0, -5), new(0, 0, 1), 550))).Branches.Single().Segments.Single();
        Assert.Equal(-0.17724486640549364, hit.OutgoingDirection.X, 12);
        Assert.Equal(0.25313190266227814, hit.OutgoingDirection.Y, 12);
    }
}

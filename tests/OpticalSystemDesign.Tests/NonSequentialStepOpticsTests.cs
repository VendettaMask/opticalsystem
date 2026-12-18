using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialStepOpticsTests
{
    internal static string Root => Path.Combine(AppContext.BaseDirectory, "Fixtures", "StepOptics");
    internal static string Design(string shape, double x = 1.25, string medium = "ABSORB", double scale = 1,
        bool ignore = false, bool back = false, double tilt = 0) => FormattableString.Invariant($"""
        MODE NSC
        UNIT MM X W
        WAVM 1 .55 1
        PWAV 1
        NSCD 100 2000 0 1E-6 5 1E-6 1 0 0 0 0 1 1000000 0 2
        SURF 1
        TYPE NONSEQCO
        NSOH NSC_SRAY 0 0 source
        NSOP {x} .31 {(back ? 6 : -2)} 0 {(back ? 180 + tilt : tilt)} 0
        NSOD 1 1
        NSOD 2 1
        NSOD 3 1
        NSOD 4 1
        NSOD 5 0
        NSOD 6 0
        NSOD 7 0
        NSOD 8 1
        NSOD 9 0
        NSOH NSC_IMPT 0 0 {shape}.step
        NSCS 4 0 {(ignore ? 1 : 0)} 0 2 0 0 0 1 0 0
        NSCS 37 0 2 10 0 1 1 0 0
        NSOP 0 0 0 0 0 0 {medium}
        NSOD 1 {scale}
        NSOD 2 1
        NSOD 3 5
        NSOD 4 5
        NSOD 5 5
        NSOD 9 0
        NSOH NSC_DETE 0 0 front
        NSOP 0 0 8 0 0 0 ABSORB
        NSOD 1 8
        NSOD 2 8
        NSOD 3 61
        NSOD 4 61
        NSOH NSC_DETE 0 0 back
        NSOP 0 0 -4 0 0 0 ABSORB
        NSOD 1 8
        NSOD 2 8
        NSOD 3 61
        NSOD 4 61
        """);

    private static NonSequentialDocument Read(string text)
    {
        var imported = ZemaxNonSequentialReader.Parse(text, assetDirectory: Root);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        return imported.Document!;
    }

    private static NonSequentialDocumentTraceResult Trace(NonSequentialDocument document) =>
        new NonSequentialDocumentTracer().Trace(document, Optic.CreateBlank().Materials);

    [Theory]
    [InlineData(1)]
    [InlineData(.23)]
    [InlineData(1.71)]
    public void CylinderWallAndNearRimRaysUseAnalyticSurfaceAndTrueBounds(double scale)
    {
        var doc = Read(Design("Cylinder", scale: scale));
        var part = doc.Objects[1];
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        for (int i = 0; i < 720; i++)
        {
            double angle = (i + .23) * Math.Tau / 720;
            double x = Math.Cos(angle), y = Math.Sin(angle);
            var side = scene.Intersect(new(new(0, 0, 2 * scale), new(x, y, 0), 550));
            Assert.NotNull(side);
            Assert.Equal(part.Id, side.ObjectId);
            Assert.False(side.Entering);
            Assert.Equal(scale * 2, side.DistanceMillimeters, 11);
            Assert.Equal(x, side.Normal.X, 11);
            Assert.Equal(y, side.Normal.Y, 11);
            Assert.Equal(y > 0 ? 3 : 4, side.FaceNumber);
            double r = scale * (2 - 1e-9);
            var edge = scene.Intersect(new(new(r * x, r * y, -1), new(0, 0, 1), 550));
            Assert.NotNull(edge);
            Assert.Equal(part.Id, edge.ObjectId);
            Assert.Equal(1, edge.DistanceMillimeters, 11);
            Assert.True(edge.Entering);
            Assert.Equal(1, edge.FaceNumber);
            r = scale * (2 + 1e-9);
            Assert.Null(scene.Intersect(new(new(r * x, r * y, -1), new(0, 0, 1), 550), 2));
        }
    }

    [Fact]
    public async Task CylinderUsesOriginalFaceMapAndSourceOnReopen()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        File.Copy(Path.Combine(Root, "Cylinder.step"), files.Path("part.step"));
        File.WriteAllText(files.Path("part.step.ZMN"), "1 4 0 9 1 12 2 15 3 17");
        var imported = ZemaxNonSequentialReader.Parse(Design("part", medium: "N-BK7", tilt: 3),
            assetDirectory: Path.GetDirectoryName(files.Path("part.step")));
        Assert.True(imported.CanApply, string.Join('\n', imported.Diagnostics));
        var doc = imported.OpenDocument();
        var ray = Assert.Single(Trace(doc).Branches);
        Assert.Equal(new[] { 9, 12, 0 }, ray.Segments.Select(s => s.FaceNumber));
        Assert.Equal(4, ray.Segments[1].End.Z, 12);
        Assert.Equal(Math.Sin(3 * Math.PI / 180), ray.Segments[1].OutgoingDirection.X, 12);
        var path = files.Path("cylinder.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 86);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(ray.Segments, Assert.Single(Trace(reopened).Branches).Segments);
    }

    [Fact]
    public void CylinderWithSubToleranceRadiusErrorCannotBePromotedToOptics()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var file = files.Path("approx.step");
        File.WriteAllText(file, File.ReadAllText(Path.Combine(Root, "Cylinder.step"))
            .Replace("CYLINDRICAL_SURFACE('',#5,2.)", "CYLINDRICAL_SURFACE('',#5,2.000000001)"));
        var folder = Path.GetDirectoryName(file);
        var preview = ZemaxNonSequentialReader.Parse(Design("approx", medium: "", ignore: true), assetDirectory: folder);
        Assert.True(preview.CanApply, string.Join('\n', preview.Diagnostics));
        var mesh = Assert.IsType<MeshObjectParameters>(preview.Document!.Objects[1].Parameters);
        Assert.False(mesh.StepDisplay!.CanTrace);
        Assert.False(ZemaxNonSequentialReader.Parse(Design("approx"), assetDirectory: folder).CanApply);
    }

    [Theory]
    [InlineData("Box", 1.25, 1, false, false, 32)]
    [InlineData("Box", 2.7, 1, false, true, 32)]
    [InlineData("Box", 2.7, 1.5, false, false, 32)]
    [InlineData("Box", 1.25, 1, true, true, 32)]
    [InlineData("Reverse", 1.25, 1, false, false, 32)]
    [InlineData("Through", .25, 1, false, true, 24)]
    [InlineData("Through", -1.25, 1, false, false, 24)]
    [InlineData("Reentrant", 1.25, 1, false, true, 24)]
    [InlineData("Reentrant", -1.25, 1, false, false, 24)]
    public void PlanarShellRetainsConcavityHolesAndOrientation(string shape, double x, double scale, bool disabled, bool clear, double volume)
    {
        var doc = Read(Design(shape, x, scale: scale, ignore: disabled));
        var solid = doc.Objects[1];
        var mesh = Assert.IsType<MeshObjectParameters>(solid.Parameters);
        Assert.True(mesh.StepDisplay!.CanTrace);
        Assert.Equal(!disabled, solid.Enabled);
        Assert.Equal(volume, doc.FindMeshAsset(mesh.MeshAssetId).SignedVolumeCubicMillimeters, 11);
        var trace = Trace(doc);
        Assert.Equal(clear ? 1 : 0, trace.Detectors[0].TotalPowerWatts);
        Assert.Equal(clear ? 0 : 1, trace.EnergyBalance.AbsorbedPowerWatts);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts);
        Assert.Equal(clear ? doc.Objects[2].Id : solid.Id, Assert.Single(Assert.Single(trace.Branches).Segments).ObjectId);
    }

    [Theory]
    [InlineData("Box", false)]
    [InlineData("Box", true)]
    [InlineData("Reverse", false)]
    public async Task TiltedRefractionAndPositiveScaleSurviveReopen(string shape, bool reverse)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var doc = Read(Design(shape, medium: "N-BK7", tilt: 3, back: reverse));
        var solid = doc.Objects[1]; var mesh = (MeshObjectParameters)solid.Parameters;
        doc.Replace(solid.Id, solid with { Parameters = mesh with { StepDisplay = mesh.StepDisplay! with { Scale = 1.27 } } });
        var trace = Trace(doc);
        var ray = Assert.Single(trace.Branches);
        Assert.Equal(3, ray.Segments.Count);
        Assert.Equal(reverse ? 2.54 : 0, ray.Segments[0].End.Z, 11);
        Assert.Equal(reverse ? 0 : 2.54, ray.Segments[1].End.Z, 11);
        Assert.Equal(reverse ? 1 : 0, ray.Segments[0].FaceNumber);
        Assert.Equal(reverse ? 0 : 1, ray.Segments[1].FaceNumber);
        Assert.Equal(1, trace.Detectors[reverse ? 1 : 0].TotalPowerWatts, 12);
        Assert.InRange(Math.Abs(ray.Segments[0].OutgoingDirection.X), .034, .035);
        Assert.Equal(Math.Sin(3 * Math.PI / 180), Math.Abs(ray.Segments[1].OutgoingDirection.X), 12);
        var path = files.Path("optics.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 86);
        var again = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(doc.Objects[1].Parameters, again.Objects[1].Parameters);
        Assert.Equal(ray.Segments, Assert.Single(Trace(again).Branches).Segments);
    }

    [Fact]
    public void PolarizedSplitKeepsReflectionTransmissionAndIntensityLedger()
    {
        var design = Design("Reverse", medium: "N-BK7").Replace("1E-6 1 0 0 0 0 1", "1E-6 1 1 0 1 0 1");
        var trace = Trace(Read(design));
        Assert.True(trace.TotalBranchCount > 1);
        Assert.InRange(trace.Detectors[0].TotalPowerWatts, .91, .93);
        Assert.InRange(trace.Detectors[1].TotalPowerWatts, .07, .09);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Fact]
    public void FaceMapUsesTheStoredZeroBasedNativeGroups()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        File.Copy(Path.Combine(Root, "Box.step"), files.Path("Box.step"));
        File.WriteAllText(files.Path("Box.step.ZMN"), "1 6\n0 5\n1 4\n2 3\n3 2\n4 1\n5 0\n", System.Text.Encoding.Unicode);
        var import = ZemaxNonSequentialReader.Parse(Design("Box", medium: "N-BK7"), assetDirectory: files.Path("."));
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        Assert.Equal(new[] { 5, 4, 0 }, Assert.Single(Trace(import.Document!).Branches).Segments.Select(s => s.FaceNumber));
        File.WriteAllText(files.Path("Box.step.ZMN"), "1 6\n0 3\n", System.Text.Encoding.Unicode);
        Assert.False(ZemaxNonSequentialReader.Parse(Design("Box"), assetDirectory: files.Path(".")).CanApply);
    }

    [Fact]
    public void MirrorReflectsAndAReplacedCadSourceCannotBorrowItsProof()
    {
        var doc = Read(Design("Box", medium: "MIRROR", tilt: 3));
        var result = Trace(doc);
        Assert.Equal(1, result.Detectors[1].TotalPowerWatts);
        Assert.True(Assert.Single(result.Branches).Segments[0].OutgoingDirection.Z < 0);
        var item = doc.Objects[1]; var p = (MeshObjectParameters)item.Parameters;
        var old = p.StepDisplay!;
        var other = ((MeshObjectParameters)Read(Design("Reentrant")).Objects[1].Parameters).StepDisplay!;
        var forged = new NonSequentialStepDisplay(other.SourceBase64, other.Sha256, null, null, old.MeshSha256,
            old.Surfaces, false, 1, 5, 5, 5);
        Assert.False(forged.CanTrace);
        Assert.Throws<InvalidDataException>(() => doc.Replace(item.Id, item with { Parameters = p with { StepDisplay = forged } }));
    }

    [Fact]
    public void APositiveScaleCannotCollapseOrOverflowTheOpticalFacets()
    {
        var doc = Read(Design("Box"));
        var item = doc.Objects[1];
        var mesh = (MeshObjectParameters)item.Parameters;
        foreach (double invalid in new[] { 1e-70, 1e100 })
            Assert.Throws<InvalidDataException>(() => doc.Replace(item.Id, item with
            { Parameters = mesh with { StepDisplay = mesh.StepDisplay! with { Scale = invalid } } }));
        Assert.Equal(item, doc.Objects[1]);
    }

    [Fact]
    public void PerturbedLineOrOpenShellCannotUseOpticalIntersections()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var source = File.ReadAllText(Path.Combine(Root, "Box.step"));
        foreach (string modified in new[]{source.Replace("(-2.0,2.0,0.0)","(-2.0,2.0,0.00000001)"),
                     source.Replace("#11 = LINE","#11 = INVALID")})
        {
            Assert.NotEqual(source, modified);
            File.WriteAllText(files.Path("Solid.step"), modified);
            Assert.False(ZemaxNonSequentialReader.Parse(Design("Solid"), assetDirectory: files.Path(".")).CanApply);
        }
    }
}

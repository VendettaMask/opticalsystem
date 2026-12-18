using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialVolumeDetectorTests
{
    private static NonSequentialDocument Scene(DetectorVolumeParameters volume, bool diagonal = false)
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(diagonal ? new(-2, -2, -2) : new(-.5, .5, -2)),
            Parameters = new SourceRayParameters(LocalDirection: diagonal ? new(1, 1, 1) : new(0, 0, 1),
                LayoutRayCount: 1, AnalysisRayCount: 1)
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorVolume) with
        { Parameters = volume };
        return new("volume", [new("green", 550, 1, true)], [source, detector]);
    }

    [Theory]
    [InlineData(false, 2, 6)]
    [InlineData(true, 0, 7)]
    public void CrossingsAreOrderedByXThenYThenZAndDoNotRemoveEnergy(bool diagonal, int first, int second)
    {
        var volume = new DetectorVolumeParameters(1, 1, 1, 2, 2, 2);
        var doc = Scene(volume, diagonal);
        var run = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var frame = Assert.Single(run.Detectors);
        var expected = new double[8]; expected[first] = expected[second] = 1;
        Assert.Equal(expected, frame.PowerByWavelength[1].ToArray());
        Assert.Equal(2, frame.VolumeSlices);
        Assert.Equal(2, volume.Project(frame, 0).TotalPowerWatts);
        Assert.Equal(1, volume.Project(frame, 1).TotalPowerWatts);
        Assert.Equal(1, volume.Project(frame, 2).TotalPowerWatts);
        Assert.Throws<ArgumentOutOfRangeException>(() => volume.Project(frame, 3));
        Assert.Equal(1, run.EnergyBalance.EscapedPowerWatts);
        Assert.Equal(0, run.EnergyBalance.DetectorPowerWatts);
        var replay = Assert.Single(NonSequentialDetectorReconstruction.Reconstruct(doc, run.Branches));
        Assert.Equal(expected, replay.PowerByWavelength[1].ToArray());
    }

    [Fact]
    public void AContainedOpticalCapWinsOverOnlyTheCoincidentMonitorWall()
    {
        var doc = Scene(new(1.2, 1.2, 10));
        var monitor = doc.Objects[1];
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            ContainingObjectId = monitor.Id,
            LocalCoordinateSystem = new(new(0, 0, -10)),
            Parameters = new StandardLensParameters(0, 0, 0, 0, 20, 1)
        };
        var system = new NonSequentialDocument("coincident cap", doc.Wavelengths, [doc.Objects[0], monitor, lens]);
        Guid? FirstBoundary() => NonSequentialDocumentTracer.CompileIntersections(system).Intersect(new(
            new(.033806641551571245, .9994283921257208, 9.878063977990822),
            new(-.005692855842138188, -.9728008122514789, .23157325207204885), 550))?.ObjectId;
        Assert.Equal(lens.Id, FirstBoundary());
        system.Replace(monitor.Id, monitor with { Parameters = new DetectorVolumeParameters(1.2, 1.2, 9.999999) });
        Assert.Equal(monitor.Id, FirstBoundary());
    }

    [Fact]
    public void AbsorptionSlicesFollowBeerLambertAndReplayWithoutDoubleCounting()
    {
        var volume = new DetectorVolumeParameters(1, 1, 1, 1, 1, 2);
        var seed = Scene(volume);
        var monitor = seed.Objects[1];
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            ContainingObjectId = monitor.Id,
            LocalCoordinateSystem = new(new(0, 0, -1)),
            Parameters = new StandardLensParameters(0, 0, 0, 0, 2, .9, "SCHOTT:BK7")
        };
        var doc = new NonSequentialDocument("absorber", seed.Wavelengths, [seed.Objects[0], monitor, lens],
            traceSettings: new(SplitFresnelRays: false) { UseUnpolarizedFresnel = false });
        var run = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var frame = Assert.Single(run.Detectors);
        var replay = Assert.Single(NonSequentialDetectorReconstruction.Reconstruct(doc, run.Branches));
        var transmission = Math.Pow(.996, 1d / 25);
        Assert.Equal(1 - transmission, volume.Project(frame, 1, true).TotalPowerWatts, 13);
        Assert.Equal(transmission * (1 - transmission), volume.Project(frame, 2, true).TotalPowerWatts, 13);
        Assert.Equal(run.EnergyBalance.AbsorbedPowerWatts, volume.Project(frame, 0, true).TotalPowerWatts, 13);
        Assert.Equal(volume.Project(frame, 0, true).TotalPowerWatts, volume.Project(replay, 0, true).TotalPowerWatts);
    }

    [Fact]
    public void DatabaseReplayDoesNotCountTheSharedIncidentLegOfSplitChildrenTwice()
    {
        var seed = Scene(new(1, 1, 2, 1, 1, 11));
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            LocalCoordinateSystem = new(new(0, 0, -.45)),
            Parameters = new StandardLensParameters(0, 0, 0, 0, .9, .9, "SCHOTT:BK7")
        };
        var doc = new NonSequentialDocument("split", seed.Wavelengths, [.. seed.Objects, lens]);
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Contains(result.Branches, b => b.ParentId is not null);
        var live = Assert.Single(result.Detectors);
        var replay = Assert.Single(NonSequentialDetectorReconstruction.Reconstruct(doc, result.Branches));
        Assert.Equal(live.HitCountByWavelength![1].ToArray(), replay.HitCountByWavelength![1].ToArray());
        Assert.Equal(live.PowerByWavelength[1].ToArray(), replay.PowerByWavelength[1].ToArray());
        Assert.Equal(live.VolumeAbsorptionByWavelength![1].ToArray(), replay.VolumeAbsorptionByWavelength![1].ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(.3)]
    public void AnAttenuatingInterfaceDoesNotAlterThePowerOfThePrecedingFlight(double position)
    {
        var seed = Scene(new(1, 1, 1, 1, 1, 4));
        var plane = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        {
            LocalCoordinateSystem = new(new(0, 0, position)),
            Parameters = new PlaneRectangleParameters(2, 2, NonSequentialSurfaceBehavior.Refractive)
            {
                Slide = new("grey.bmp", "Qk06AAAAAAAAADYAAAAoAAAAAQAAAAEAAAABABgAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAgICAAA==")
            }
        };
        var doc = new NonSequentialDocument("transparency", seed.Wavelengths, [.. seed.Objects, plane]);
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var watts = result.EnergyBalance.EscapedPowerWatts;
        Assert.InRange(watts, .1, .9);
        var live = Assert.Single(result.Detectors);
        var replay = Assert.Single(NonSequentialDetectorReconstruction.Reconstruct(doc, result.Branches));
        Assert.Equal(new[] { 1d, 1d, position == 0 ? watts : 1d, watts }, live.PowerByWavelength[1].ToArray());
        Assert.Equal(live.PowerByWavelength[1].ToArray(), replay.PowerByWavelength[1].ToArray());
        Assert.Equal(0, replay.VolumeAbsorptionByWavelength![1].Sum());
    }

    [Fact]
    public void InactiveAxisCannotCorruptTheJacobianOrShape()
    {
        var doc = Scene(new());
        var sheet = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.CylindricalSurface) with
        { Parameters = new CylindricalSurfaceParameters(-2, 0, 1.9, 10) { CurvedAlongX = true } };
        var faces = NonSequentialDisplayGeometry.LocalFaces(doc, sheet);
        Assert.Equal(64, faces.Length);
        Assert.All(faces.SelectMany(f => f), p => Assert.Equal(4, p.X * p.X + (p.Z + 2) * (p.Z + 2), 12));
        Assert.Throws<InvalidDataException>(() => Scene(new(1, 1, 1, 1024, 1024, 2)));
    }

    [Fact]
    public async Task SavedVolumeAndSheetReopenWithIdenticalParametersAndPower()
    {
        var doc = Scene(new(1, 1, 1, 5, 7, 11));
        var source = doc.Objects[0];
        var volume = doc.Objects[1];
        var sheet = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.CylindricalSurface) with
        {
            LocalCoordinateSystem = new(new(20, 0, 0)),
            Parameters = new CylindricalSurfaceParameters(2, 0, 1.9, 10) { CurvedAlongX = true }
        };
        var test = new NonSequentialDocument("saved", doc.Wavelengths, [source, volume, sheet]);
        var optic = Optic.CreateBlank();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".staropt");
        try
        {
            await StarOptProjectStore.SaveAsync(new([optic], 0, NonSequentialDocument: test), path);
            var loaded = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
            Assert.Equal(volume.Parameters, loaded.FindObject(volume.Id).Parameters);
            Assert.Equal(sheet.Parameters, loaded.FindObject(sheet.Id).Parameters);
            var tracer = new NonSequentialDocumentTracer();
            Assert.Equal(tracer.Trace(test, optic.Materials).Detectors.Single().PowerByWavelength[1].ToArray(),
                tracer.Trace(loaded, optic.Materials).Detectors.Single().PowerByWavelength[1].ToArray());
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}

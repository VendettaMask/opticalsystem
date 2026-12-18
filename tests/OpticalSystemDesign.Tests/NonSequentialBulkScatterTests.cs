using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialBulkScatterTests
{
    private static NonSequentialDocument Scene(bool polarization = false, bool coherent = false)
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { LocalCoordinateSystem = new(new(0, 0, -10)), Parameters = new SourceRayParameters(AnalysisRayCount: 2000) };
        var volume = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.Box) with
        { Parameters = new BoxParameters(10, 10, 10, "Air", NonSequentialSurfaceBehavior.Refractive) { BulkScatter = new(5, 0) } };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 10)), Parameters = new DetectorRectangleParameters(20, 20, 10, 10) };
        return new("bulk control", [new("green", 550, 1, true)], [source, volume, detector],
            traceSettings: new(UsePolarization: polarization, CoherentDetection: coherent) { UseUnpolarizedFresnel = false });
    }
    [Fact]
    public void FreeFlightsFollowTheExponentialLawAndSolidAngleCone()
    {
        var model = new NonSequentialBulkScatter(5, 30); var random = new Random(73);
        var flights = Enumerable.Range(0, 100000).Select(_ => model.FreeFlight(random)).ToArray();
        Assert.InRange(flights.Average(), 4.95, 5.05); Assert.InRange(flights.Count(x => x < 5) / 100000d, .628, .637);
        var directions = Enumerable.Range(0, 100000).Select(_ => model.Direction(new(0, 0, 1), random)).ToArray();
        Assert.All(directions, k => { Assert.Equal(1, k.Length, 12); Assert.InRange(k.Z, Math.Cos(Math.PI / 6), 1); });
        Assert.InRange(directions.Average(k => k.Z), .932, .934); Assert.InRange(Math.Abs(directions.Average(k => k.X)), 0, .003);
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void VolumeEventsRetainTheMediumPowerPhaseSeedAndDatabaseReplay(bool polarization, bool coherent)
    {
        var doc = Scene(polarization, coherent); var registry = Optic.CreateBlank().Materials;
        var trace = new NonSequentialDocumentTracer().Trace(doc, registry, new(MaximumRetainedBranches: 10000));
        var events = trace.Branches.SelectMany(b => b.Segments).Where(s => s.FaceNumber == 0).ToArray();
        var volumeMatch = NonSequentialPathFilter.Parse("V2").Bind(doc); var scatterMatch = NonSequentialPathFilter.Parse("S2").Bind(doc);
        Assert.True(trace.Branches.Count(volumeMatch) > 0); Assert.Equal(trace.Branches.Count(volumeMatch), trace.Branches.Count(scatterMatch));
        Assert.InRange(events.Length / 2000d, 1.9, 2.1); Assert.All(events, s => Assert.Equal(new Vector3D(0, 0, 1), s.OutgoingDirection));
        Assert.Equal(1, trace.EnergyBalance.DetectorPowerWatts, 11); Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 11);
        var second = new NonSequentialDocumentTracer().Trace(doc, registry, new(MaximumRetainedBranches: 10000));
        Assert.Equal(events.Select(s => s.End), second.Branches.SelectMany(b => b.Segments).Where(s => s.FaceNumber == 0).Select(s => s.End));
        using var stream = new MemoryStream();
        Assert.Equal(5, NonSequentialRayDatabaseHeader.Create(doc).FormatVersion);
        using (var writer = new NonSequentialRayDatabaseWriter(stream, NonSequentialRayDatabaseHeader.Create(doc), true))
        { foreach (var branch in trace.Branches) writer.OnBranch(branch); writer.Complete(); }
        stream.Position = 0; using var reader = new NonSequentialRayDatabaseReader(stream, true);
        var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, reader.ReadBranches()).Single();
        Assert.Equal(trace.Detectors.Single().PowerByWavelength[1], replay.PowerByWavelength[1]);
        if (coherent) Assert.Equal(trace.Detectors.Single().CoherentByWavelength![1].RawPowerWatts, replay.CoherentByWavelength![1].RawPowerWatts);
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false };
        var off = new NonSequentialDocumentTracer().Trace(doc, registry, new(MaximumRetainedBranches: 10000));
        Assert.DoesNotContain(off.Branches.SelectMany(b => b.Segments), s => s.FaceNumber == 0); Assert.Equal(1, off.EnergyBalance.DetectorPowerWatts, 11);
    }
    [Theory]
    [InlineData(0, 30)]
    [InlineData(1, -1)]
    [InlineData(1, 181)]
    public void InvalidPhysicalSettingsRemainRejected(double path, double angle)
    {
        var doc = Scene(); var item = doc.Objects[1];
        Assert.Throws<InvalidDataException>(() => doc.Replace(item.Id, item with { Parameters = item.Parameters with { BulkScatter = new(path, angle) } }));
    }

    [Fact]
    public void ScalarTracingStillAttenuatesAbsorbingMediaWithoutEnablingPolarization()
    {
        var doc = Scene(); var source = doc.Objects[0]; var detector = doc.Objects[2];
        var scalar = new NonSequentialDocument("scalar absorption", doc.Wavelengths, [source, detector], "WeakAbsorber");
        var registry = Optic.CreateBlank().Materials;
        registry.Register(new global::OpticalSystemDesign.Core.Materials.ConstantIndexMaterial("WeakAbsorber", 1.5, 1e-8));
        var result = new NonSequentialDocumentTracer().Trace(scalar, registry);
        var expected = Math.Exp(-4 * Math.PI * 1e-8 * 20 / .00055);
        Assert.Equal(expected, result.Detectors.Single().TotalPowerWatts, 11); Assert.Equal(1 - expected, result.EnergyBalance.AbsorbedPowerWatts, 11);
        Assert.Null(result.Detectors.Single().StokesByWavelength);
    }
}

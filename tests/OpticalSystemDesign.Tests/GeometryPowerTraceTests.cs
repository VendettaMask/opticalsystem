using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class GeometryPowerTraceTests
{
    private static Optic Lens() => new ZemaxZmxImporter().Import("""
        MODE SEQ
        UNIT MM
        ENPD 6
        XFLN 0
        YFLN 4
        WAVM 1 .5876 1
        SURF 0
          DISZ 100
        SURF 1
          TYPE PARAXIAL
          PARM 1 100
          PARM 2 1
          DIAM 2
          DISZ 10
        SURF 2
          STOP
          DIAM 8
          DISZ 80
        SURF 3
          DIAM 20
        """);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeometryPowerTraceRetainsExactRayPhysicsAndDoesNotContaminatePhaseCache(bool batched)
    {
        var optic = Lens();
        var cache = new RayTraceCache(); optic.ConfigureRayTraceCache(cache, 17);
        var bundle = optic.SequentialRayTracer.RayGenerator.GenerateNormalizedPupilSamples(0, .6, .5876,
            new[] { new PupilSample(0, 0, 1), new PupilSample(.2, .3, 1), new PupilSample(.9, 0, 1) });
        var request = TraceRequest.Selected([1, 2, 3]) with { UseBatchedBackend = batched };
        using var measurement = SequentialTraceMeasurement.Begin();
        using var full = optic.SequentialRayTracer.Trace(bundle, request);
        var fullRays = measurement.RayCount;
        using var geometry = optic.SequentialRayTracer.Trace(bundle, request with { ComputeOpticalPhase = false });
        var geometryRays = measurement.RayCount - fullRays;
        Assert.True(fullRays > geometryRays, $"Full={fullRays}, geometry={geometryRays}");
        foreach (var surface in new[] { 1, 2, 3 })
            for (var ray = 0; ray < bundle.Rays.Count; ray++)
            {
                Assert.Equal(full.TryGetSample(ray, surface, out var a), geometry.TryGetSample(ray, surface, out var b));
                if (!full.TryGetSample(ray, surface, out a)) continue;
                Assert.Equal(a.Position, b.Position); Assert.Equal(a.Direction, b.Direction);
                Assert.Equal(a.IncidentDirection, b.IncidentDirection); Assert.Equal(a.Intensity, b.Intensity);
                Assert.Equal(a.Vignetted, b.Vignetted); Assert.Equal(a.InteractionKind, b.InteractionKind);
                Assert.Equal(a.CumulativePathLength, b.CumulativePathLength);
                Assert.Equal(a.CumulativeOpticalPathLength, b.CumulativeOpticalPathLength);
            }
        Assert.True(full.TryGetSample(1, 1, out var phased));
        Assert.True(geometry.TryGetSample(1, 1, out var unphased));
        Assert.NotEqual(phased.PhaseInclusiveOpticalPathLength, unphased.PhaseInclusiveOpticalPathLength);
        using var restoredFull = optic.SequentialRayTracer.Trace(bundle, request);
        Assert.True(restoredFull.TryGetSample(1, 1, out var again));
        Assert.Equal(phased, again);
        using var restoredGeometry = optic.SequentialRayTracer.Trace(bundle, request with { ComputeOpticalPhase = false });
        Assert.Equal(2, cache.Statistics.EntryCount);
        Assert.Equal(2, cache.Statistics.Hits);
    }

    [Theory]
    [InlineData(false, 0d)]
    [InlineData(false, .9)]
    [InlineData(true, 0d)]
    [InlineData(true, .9)]
    public void PowerDiagnosticsRetainPhysicalAperturesAndPolarizationSupportBoundary(bool polarized, double px)
    {
        var optic = Lens();
        var ray = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, .6, px, .1, .5876).Rays.Single();
        if (polarized)
        {
            // Ideal paraxial interfaces do not acquire a polarization model
            // merely because their scalar phase is no longer requested.
            Assert.Throws<NotSupportedException>(() => optic.SequentialRayTracer.DiagnoseApertures(ray,
                stopAtIncidentImage: true, usePolarization: true));
            Assert.Throws<NotSupportedException>(() => optic.SequentialRayTracer.DiagnoseAperturesForPower(ray,
                default, true, true, false, false));
            return;
        }
        var full = optic.SequentialRayTracer.DiagnoseApertures(ray, stopAtIncidentImage: true, usePolarization: polarized);
        var geometry = optic.SequentialRayTracer.DiagnoseAperturesForPower(ray, default, true, polarized, false, false);
        Assert.Equal(full.InsideAllApertures, geometry.InsideAllApertures);
        Assert.Equal(full.FirstBlockedSurfaceIndex, geometry.FirstBlockedSurfaceIndex);
        Assert.Equal(full.PolarizationWeightedIntensity, geometry.PolarizationWeightedIntensity);
        Assert.NotNull(full.UnclippedImage); Assert.NotNull(geometry.UnclippedImage);
        Assert.Equal(full.UnclippedImage.Position, geometry.UnclippedImage.Position);
        Assert.Equal(full.UnclippedImage.Direction, geometry.UnclippedImage.Direction);
        Assert.Equal(full.UnclippedImage.Intensity, geometry.UnclippedImage.Intensity);
    }

    [Fact]
    public void PhaseRequestsCannotSilentlyUseGeometryOnlyData()
    {
        var optic = Lens(); var bundle = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, .5, 0, .2, .5876);
        Assert.True(new TraceRequest().ComputeOpticalPhase);
        Assert.Throws<ArgumentException>(() => optic.SequentialRayTracer.Trace(bundle,
            TraceRequest.FinalOnly() with { ComputeOpticalPhase = false }));
        Assert.Throws<ArgumentException>(() => optic.SequentialRayTracer.Trace(bundle,
            TraceRequest.FullHistory(true) with { NormalizeOpticalPathDifference = false, ComputeOpticalPhase = false }));
    }

    [Fact]
    public void ANewEvaluationStillRejectsUnsupportedMaterialsAfterAnEarlierValidRequest()
    {
        var optic = Lens();
        Assert.NotEmpty(optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, .3, 0, .2, .5876, true).Rays);
        optic.SurfaceGroup.Items[1].MaterialAfter = new UnresolvedMaterial("Missing diagnostic glass");
        Assert.Throws<OpticCapabilityException>(() => optic.SequentialRayTracer.RayGenerator.GenerateGeneric(0, .3, 0, .2, .5876, true));
        Assert.Throws<OpticCapabilityException>(() => IlluminationMetrics.Evaluate(optic, (0, .3), .5876, 5));
    }
}

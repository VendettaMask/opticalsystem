using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class SurfaceProbeTests
{
    [Theory]
    [InlineData("refractive")]
    [InlineData("tilted")]
    [InlineData("reflective")]
    [InlineData("finite")]
    public void PreparedProbesPreserveCompleteSamplesAndTrialCounts(string family)
    {
        var optic = Optic.CreateCookeTriplet();
        if (family == "finite") optic.SurfaceGroup.Items[0].Thickness = 10;
        if (family == "tilted")
            optic.SurfaceGroup.Items[2].CoordinateSystem = new CoordinateSystem(new(1, -.5, 6), 3, -7, 11);
        if (family == "reflective") optic.SurfaceGroup.Items[1].IsReflective = true;
        foreach (var wavelength in new[] { 486.1, 587.6, 656.3 })
            for (var surface = 0; surface < optic.SurfaceGroup.Items.Count; surface++)
            {
                var probe = optic.SequentialRayTracer.PrepareSurfaceProbe(surface, wavelength);
                foreach (var origin in new[] { new Vector3D(0, 0, -5), new(.3, -.7, -5), new(10000, 0, -5) })
                {
                    // Deliberately non-unit and zero directions exercise the
                    // original normalization and its degenerate-ray convention.
                    foreach (var direction in new[] { new Vector3D(.02, -.01, 2), Vector3D.Zero })
                    {
                        var expected = optic.SequentialRayTracer.TraceToSurface(new(origin, direction, wavelength), surface);
                        using var trials = SequentialTraceMeasurement.Begin();
                        var actual = probe.Trace(origin, direction)?.ToRayTraceSample();
                        Assert.Equal(expected, actual);
                        Assert.Equal(1, trials.RayCount);
                    }
                }
            }
    }

    [Fact]
    public void PreparationIsLocalToTheCurrentMaterialAndCoordinateState()
    {
        var optic = Optic.CreateCookeTriplet();
        var tracer = optic.SequentialRayTracer;
        var ray = new RealRay(new(0, .2, -5), new(.01, .02, 1), 587.6);
        var before = tracer.PrepareSurfaceProbe(2, ray.WavelengthNanometers).Trace(ray.Origin, ray.Direction);
        optic.Materials.Register(new ConstantIndexMaterial("Air", 1.02));
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("edited-glass", 1.65);
        optic.SurfaceGroup.Items[2].CoordinateSystem = new CoordinateSystem(new(.1, .2, 7));
        var prepared = tracer.PrepareSurfaceProbe(2, ray.WavelengthNanometers);
        var expected = tracer.TraceToSurface(ray, 2);
        Assert.Equal(expected, prepared.Trace(ray.Origin, ray.Direction)?.ToRayTraceSample());
        Assert.NotEqual(before, prepared.Trace(ray.Origin, ray.Direction));
        var clone = optic.Clone().SequentialRayTracer;
        Assert.Equal(expected, clone.PrepareSurfaceProbe(2, ray.WavelengthNanometers).Trace(ray.Origin, ray.Direction)?.ToRayTraceSample());
        Parallel.For(0, 32, _ => Assert.Equal(expected, prepared.Trace(ray.Origin, ray.Direction)?.ToRayTraceSample()));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using (ComputationCancellation.Push(cancellation.Token))
            Assert.ThrowsAny<OperationCanceledException>(() => prepared.Trace(ray.Origin, ray.Direction));
    }

    [Fact]
    public void RepeatedTrialProbesAllocateLessThanPublicRayAndResultConversion()
    {
        var optic = Optic.CreateCookeTriplet();
        var tracer = optic.SequentialRayTracer;
        var ray = new RealRay(new(0, .2, -5), new(.01, .02, 1), 587.6);
        var probe = tracer.PrepareSurfaceProbe(2, ray.WavelengthNanometers);
        for (var i = 0; i < 100; i++)
        {
            tracer.TraceToSurface(ray, 2);
            probe.Trace(ray.Origin, ray.Direction);
        }
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) tracer.TraceToSurface(ray, 2);
        var direct = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) probe.Trace(ray.Origin, ray.Direction);
        var prepared = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(prepared < direct, $"Prepared={prepared}, direct={direct} allocated bytes.");
    }
}

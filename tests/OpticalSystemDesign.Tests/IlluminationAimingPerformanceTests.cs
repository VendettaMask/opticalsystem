using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Capabilities;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class IlluminationAimingPerformanceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FieldPreparationIsLocalToTheCurrentOpticAndSupportsConcurrencyAndCancellation(bool finite)
    {
        var optic = Optic.CreateCookeTriplet();
        if (finite)
        {
            optic.SurfaceGroup.Items[0].Thickness = 100;
            optic.FieldDefinition = FieldDefinitionKind.ObjectHeight;
        }
        var generator = optic.SequentialRayTracer.RayGenerator;
        var before = generator.CreatePupilRaySampler(0, .1, .5876, true)(.2, .3);
        var first = optic.SurfaceGroup.Items[1];
        first.MaterialAfter = new ConstantIndexMaterial(first.MaterialAfter.Name, 1.7);
        first.Radius *= 1.02;
        first.CoordinateSystem = first.CoordinateSystem with { RotationXDegrees = .1 };
        foreach (var field in optic.Fields) field.VignetteFactorX = .1;
        var sample = generator.CreatePupilRaySampler(0, .1, .5876, true);
        var expected = generator.GenerateGeneric(0, .1, .2, .3, .5876, true).Rays.Single();
        var actual = sample(.2, .3);
        Assert.NotEqual(before, actual);
        Assert.InRange((expected.Origin - actual.Origin).Length, 0, 1e-10);
        Assert.InRange((expected.Direction - actual.Direction).Length, 0, 1e-12);
        Parallel.For(0, 32, _ => Assert.Equal(actual, sample(.2, .3)));
        var clone = optic.Clone().SequentialRayTracer.RayGenerator.CreatePupilRaySampler(0, .1, .5876, true)(.2, .3);
        Assert.Equal(actual, clone);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using (ComputationCancellation.Push(cancellation.Token))
            Assert.ThrowsAny<OperationCanceledException>(() => sample(.2, .3));
        first.MaterialAfter = new UnresolvedMaterial("same model replaced by missing glass");
        Assert.Throws<OpticCapabilityException>(() => generator.CreatePupilRaySampler(0, .1, .5876, true));
    }

    [Fact]
    public void RoundedStopMapFindsAnAdjacentConvergedLaunchWithoutScanningFarCorners()
    {
        var samples = new List<(double X, double Y)>();
        var map = new RoundedStopMap(samples, true, true, true);
        var x = 1d; var y = 1d;
        Assert.True(StopAimingSolver.Solve(ref map, 0, 0, 1e-12, ref x, ref y, out var residual));
        Assert.Equal(0, residual);
        Assert.Equal(Math.BitIncrement(1), x);
        Assert.Equal(Math.BitIncrement(1), y);
        Assert.InRange(samples.Count, 1, 40);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void UnconvergedRecoveryRetainsEveryOriginalCandidateAndStationaryAxis(bool varyX, bool varyY)
    {
        var samples = new List<(double X, double Y)>();
        var map = new RoundedStopMap(samples, varyX, varyY, false);
        var x = 1d; var y = 1d;
        Assert.False(StopAimingSolver.Solve(ref map, 0, 0, 1e-12, ref x, ref y, out var residual));
        Assert.True(residual > 1e-12);
        var xs = varyX ? Neighborhood() : [1d];
        var ys = varyY ? Neighborhood() : [1d];
        var expected = (from u in xs from v in ys where u != 1 || v != 1 select (u, v)).ToHashSet();
        var actual = samples.Where(p => xs.Contains(p.X) && ys.Contains(p.Y) && p != (1d, 1d)).ToHashSet();
        Assert.True(expected.SetEquals(actual));
        if (!varyX) Assert.DoesNotContain(samples.Where(p => Math.Abs(p.X - 1) < 1e-8), p => p.X != 1);
        if (!varyY) Assert.DoesNotContain(samples.Where(p => Math.Abs(p.Y - 1) < 1e-8), p => p.Y != 1);
    }

    private static double[] Neighborhood()
    {
        var values = new List<double> { 1 };
        var low = 1d; var high = 1d;
        for (var i = 0; i < 32; i++) { low = Math.BitDecrement(low); high = Math.BitIncrement(high); values.Add(low); values.Add(high); }
        return values.ToArray();
    }

    private readonly record struct RoundedStopMap(List<(double X, double Y)> Samples,
        bool VaryX, bool VaryY, bool AdjacentRoot) : IStopMap
    {
        public bool Sample(double x, double y, out Vector3D point)
        {
            Samples.Add((x, y));
            point = AdjacentRoot && x == Math.BitIncrement(1) && y == Math.BitIncrement(1) ? Vector3D.Zero
                : new((VaryX ? 2e-12 : 0) + (Math.Abs(x - 1) > 1e-8 ? x - 1 : 0),
                    (VaryY ? 2e-12 : 0) + (Math.Abs(y - 1) > 1e-8 ? y - 1 : 0), 0);
            return true;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeCoatingTransportPreservesCompletePhysicalSamples(bool reflective)
    {
        var optic = Optic.CreateBlank();
        var surface = optic.SurfaceGroup.Items[1];
        surface.IsReflective = reflective;
        surface.SemiDiameter = 10;
        var coating = new SimpleCoatingModel(.93, .82);
        surface.CoatingModel = coating;
        var ray = new RealRay(new(.1, .2, -1), new(.01, -.02, 1), 550, .7);
        var actual = optic.SequentialRayTracer.TraceToSurface(ray, 1);
        surface.CoatingModel = new CoatingAdapter(coating);
        Assert.Equal(optic.SequentialRayTracer.TraceToSurface(ray, 1), actual);
    }

    [Fact]
    public void NativeParaxialGeometryPreservesAdapterStateAndInterfaceErrors()
    {
        var model = new ParaxialLensInteractionModel(.02, -.01);
        var ray = new RealRay(new(.2, -.3, 0), new(.1, .2, 1), 550, .7, -0d).Normalize();
        var context = new SurfaceInteractionContext(new(0, 0, 1), 1.5, 1.2, 550, false, new PlaneGeometry(),
            SurfacePhaseOpticalPath: (_, _) => 0);
        Assert.Equal(model.Interact(ray, context).Ray, model.InteractGeometry(RayState.FromRealRay(ray), 1.5, 1.2,
            context.Geometry, false).ToRealRay());
        Assert.Throws<NotSupportedException>(() => model.InteractGeometry(RayState.FromRealRay(ray), 1.5, 1.2,
            context.Geometry, true));
        Assert.Throws<NotSupportedException>(() => model.InteractGeometry(RayState.FromRealRay(ray), 1.5, 1.2,
            new StandardGeometry(10), false));
    }

    private sealed class CoatingAdapter(SimpleCoatingModel model) : ICoatingModel
    {
        public string Kind => model.Kind;
        public RealRay Apply(RealRay ray, SurfaceInteractionContext context) => model.Apply(ray, context);
        public ICoatingModel Clone() => new CoatingAdapter(model);
    }
}

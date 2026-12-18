using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.Tests;

public sealed class StrayLightLabTests
{
    [Fact]
    public void ObliqueRayUsesSecondPhysicalIntersectionWhenFirstRootMissesTheBlank()
    {
        var lens = OpticalAssemblyTests.Prescription(glasses: 1);
        lens.SurfaceGroup.Items[1].Radius = -40;
        static double Z(double x) => Math.Sqrt(1600 - x * x) - 40;
        double slope = (Z(4) - Z(-14)) / 18;
        var ray = OpticalAssemblyTests.Ray(-16, Math.Atan2(1, slope) * 180 / Math.PI, Z(-14) - 2 * slope);
        var trace = OpticalAssemblyTests.Trace(lens, OpticalAssemblyTests.Scene(lens), ray);
        var first = Assert.Single(trace.Branches).Segments[0];
        Assert.Equal(1, first.FaceNumber);
        Assert.Equal(4, first.End.X, 8);
        Assert.Equal(Z(4), first.End.Z, 8);
        OpticalAssemblyTests.Balanced(trace);
    }

    [Fact]
    public void PlanePlateHasIndependentFresnelAndProjectedAreaControls()
    {
        var optic = OpticalAssemblyTests.Prescription(glasses: 1);
        var model = new Housing(optic, new(Hood: 0, Finish: Finish.Bare, Pixels: 16, Clearance: .1));
        var plan = new ScanPlan(0, 0, 1, Rays: 512, Cutoff: 1e-9);
        var row = Assert.Single(ExternalScan.Run(model, plan));
        Assert.True(row.DirectWatts > 0);
        Assert.Equal(.04 * .04 / (1 - .04 * .04), row.GhostWatts / row.DirectWatts, 7);
        Assert.True(row.BypassWatts > 0); // The bare 12 mm plate leaves a 0.1 mm annular bypass.
        Assert.Equal((row.GhostWatts + row.BypassWatts) / .0016, row.Pst, 10);
        Assert.Equal(row.Energy.SourcePowerWatts, row.Energy.AccountedPowerWatts, 12);
        Assert.Equal(row.TotalWatts, row.TotalIrradiance.Sum() * .0016 / 256, 12);
        Assert.Equal(row.StrayWatts, row.StrayIrradiance.Sum() * .0016 / 256, 12);
        var tilted = model.Illuminate(new(60, 90), 2, 16);
        var source = tilted.Objects[^1];
        var d = source.LocalCoordinateSystem.ToGlobalDirection(new(0, 0, 1));
        Assert.Equal(.5, d.Z, 10);
        Assert.Equal(Math.Sqrt(.75), d.Y, 10);
        Assert.Equal(Math.PI * model.EntryRadius * model.EntryRadius * 1e-6, ((SourceEllipseParameters)source.Parameters).PowerWatts, 12);
    }

    [Fact]
    public void ShellGeometryAndStrayPowerRespondToIlluminationWithoutMutatingLens()
    {
        var optic = Optic.CreateCookeTriplet();
        var model = new Housing(optic, new(Pixels: 24, Hood: 20));
        Assert.Contains(model.Parts, p => p.Kind == PartKind.Barrel);
        Assert.Equal(2, model.Parts.Count(p => p.Kind == PartKind.Baffle));
        Assert.Equal(model.Parts.Sum(p => p.Profile.Count - 1), model.Surfaces.Count);
        var plan = new ScanPlan(0, 30, 15, Rays: 96, Cutoff: .0001);
        var run = ExternalScan.Run(model, plan);
        Assert.True(run[0].DirectWatts > 0);
        Assert.Equal(0, run[2].DirectWatts);
        var twice = ExternalScan.Run(model, plan with { Irradiance = 2 });
        for (int i = 0; i < run.Count; i++)
        {
            Assert.Equal(run[i].Pst, twice[i].Pst, 10);
            Assert.Equal(run[i].TotalWatts * 2, twice[i].TotalWatts, 12);
            Assert.Equal(run[i].StrayWatts, run[i].Contributions.Values.Sum(), 12);
        }
        Assert.DoesNotContain(model.Scene.Objects, o => o.Parameters is SourceParameters);
        Assert.Equal(4, ExternalScan.Csv(run).Split(Environment.NewLine).Length);
    }

    [Fact]
    public void GridContainsEndpointAndOnlyOneAxisAndHonorsCancellation()
    {
        var plan = new ScanPlan(0, 12, 5, AzimuthCount: 4);
        Assert.Equal(13, plan.Directions().Count);
        Assert.Equal(12, plan.Directions()[^1].Theta);
        Assert.Throws<ArgumentException>(() => (plan with { Step = 0 }).Directions());
        Assert.Throws<ArgumentException>(() => (plan with { End = 90 }).Directions());
        var model = new Housing(OpticalAssemblyTests.Prescription(), new());
        Assert.DoesNotContain(model.Parts, p => p.Kind == PartKind.Spacer);
        Assert.ThrowsAny<OperationCanceledException>(() => ExternalScan.Run(model, plan, token: new(true)));
    }
}

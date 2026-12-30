using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class MicroOpticsExamplesTests
{
    [Fact]
    public async Task AllModelsAreIndependentEditableProjectsWithCalculatedSpectra()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var models = MicroOpticsExamples.Structures();
        Assert.Equal(9, models.Select(m => m.Id).Distinct().Count());
        foreach (var model in models)
        {
            var path = files.Path(model.Id + ".micro.json");
            await NanoSceneFile.SaveAsync(path, model.Scene);
            var loaded = await NanoSceneFile.LoadAsync(path);
            Assert.Equal(model.Scene.Structures, loaded.Structures);
            Assert.Equal(model.Scene, loaded with { Structures = model.Scene.Structures });
            var data = NanoSpectrumSolver.Calculate(loaded);
            Assert.Equal(301, data.Length);
            Assert.All(data, p =>
            {
                Assert.True(p.Resolved);
                Assert.InRange(p.Transmission + p.Reflection, 0, 1 + 1e-7);
            });
        }
        models[0].Scene.Structures[0] = NanoStructure.Pillars;
        Assert.Equal(NanoShape.Box, MicroOpticsExamples.Structures()[0].Scene.Structures.Single().Shape);
    }

    [Fact]
    public void ContinuousGratingUsesOnlyItsTransversePitchAndCanBeRotated()
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == "silica-grating").Scene;
        var s = scene.Structures.Single();
        var cell = new NanoUnitCell(scene);
        Assert.True(cell.UniformX);
        Assert.False(cell.UniformY);
        var rcwa = new NanoRcwa(cell, scene.FourierOrder);
        var orders = rcwa.Orders(600);
        Assert.All(orders, pol =>
        {
            Assert.Equal(3, pol.Length);
            Assert.All(pol, p => Assert.Equal(0, p.M));
            Assert.Contains(pol, p => p.N == 1 && p.Transmission > .001);
        });
        var rotated = scene.Replace(0, s with
        {
            CountX = s.CountY,
            CountY = 1,
            Width = s.Length,
            Length = 4800,
            PitchX = s.PitchY,
            PitchY = 4800
        });
        var other = new NanoRcwa(new NanoUnitCell(rotated), scene.FourierOrder);
        Assert.Equal(rcwa.Sample(600).Transmission, other.Sample(600).Transmission, 10);
        var fdtd = NanoSpectrumSolver.Calculate(scene with { Solver = NanoSolver.Fdtd });
        Assert.True(fdtd[150].Resolved);
        Assert.InRange(Math.Abs(rcwa.Sample(600).Transmission - fdtd[150].Transmission), 0, .01);
    }

    // Independent native S4 runs, see validation/rechecks/2026-12-18/micro-spectrum/s4-meep.
    [Theory]
    [InlineData("silica-grating", 528, 5, .904175757066887, .095824242933113, .787912218723264, .212087781276738)]
    [InlineData("nitride-grating", 479, 5, .713662948506912, .286337051493088, .366466758881555, .633533241118443)]
    [InlineData("step-grating", 617, 5, .564006329002153, .435993592494341, .276067071225428, .723932894700042)]
    [InlineData("step-grating", 617, 25, .556055787813081, .443944133174317, .261418704883817, .738581260459872)]
    public void RidgeWallsUseNormalDisplacementForEitherOrientation(string id, int nm, int order,
        double tx, double rx, double ty, double ry)
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == id).Scene;
        Assert.Equal(25, scene.FourierOrder);
        var rotated = scene.WithStructures(scene.Structures.Select(s => s with
        {
            Width = s.Length,
            Length = s.Width,
            PitchX = s.PitchY,
            PitchY = s.PitchX,
            CountX = s.CountY,
            CountY = s.CountX
        }).ToArray());
        foreach (var model in new[] { scene, rotated })
        {
            var powers = new NanoRcwa(new NanoUnitCell(model), order).Orders(nm);
            int parallel = model == scene ? 0 : 1;
            Assert.Equal(tx, powers[parallel].Sum(p => p.Transmission), 8);
            Assert.Equal(rx, powers[parallel].Sum(p => p.Reflection), 8);
            Assert.Equal(ty, powers[1 - parallel].Sum(p => p.Transmission), 8);
            Assert.Equal(ry, powers[1 - parallel].Sum(p => p.Reflection), 8);
        }
    }

    [Fact]
    public void EditingARidgeIntoAnArrayBoundsTheTwoDimensionalBasis()
    {
        var ridge = MicroOpticsExamples.Structures().First().Scene;
        Assert.Throws<InvalidDataException>(() => (ridge with { FourierOrder = 26 }).Validate());
        var array = ridge.Replace(0, ridge.Structures[0] with { Width = 500 });
        Assert.Equal(5, array.FourierOrder);
        Assert.Throws<InvalidDataException>(() => new NanoRcwa(new NanoUnitCell(array), 6));
        Assert.Equal(5, ridge.WithStructures([]).FourierOrder);
    }

    [Fact]
    public void YeeGridSamplesBothClosedRidgeFacesAndTheStaggeredInterior()
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == "nitride-grating").Scene;
        var cell = new NanoUnitCell(scene);
        var mesh = new NanoMeshPlan(20, 20, 20, 20, 1);
        var geometry = new NanoYeeGeometry(cell, mesh);
        // libctl 4.5.1 geom.c:303-306. The 160 nm ridge includes both
        // endpoints at y = ±80 nm. A half-staggered row has no endpoints.
        foreach (int sign in new[] { -1, 1 })
        {
            Assert.Equal(NanoMaterial.SiliconNitride, geometry.Point(0, sign * 4, 5));
            Assert.Null(geometry.Point(0, sign * 4.5, 5));
            Assert.Equal(NanoMaterial.SiliconNitride, geometry.Point(0, sign * 20, 5));
        }
        var row = Enumerable.Range(-8, 16).ToArray();
        Assert.Equal(9, row.Count(i => geometry.Point(0, i, 5) == NanoMaterial.SiliconNitride));
        Assert.Equal(8, row.Count(i => geometry.Point(0, i + .5, 5) == NanoMaterial.SiliconNitride));
        var film = new NanoUnitCell(MicroOpticsExamples.Structures().Single(m => m.Id == "multilayer").Scene);
        Assert.True(film.UniformX && film.UniformY);
        var stack = new NanoYeeGeometry(film, mesh);
        Assert.Equal(NanoMaterial.Silica, stack.Point(-60, 60, 6));
        Assert.Equal(NanoMaterial.SiliconNitride, stack.Point(60, -60, 10));
    }

    [Fact]
    public void GratingPresetsHavePhysicalModesAndDepthScan()
    {
        var designs = MicroOpticsExamples.Gratings().Select(x => x.Design.Simulate()).ToArray();
        Assert.Equal(7, designs.Length);
        Assert.All(designs, d => Assert.Equal(d.Design.Samples, d.Sweep.Count));
        var reflection = Assert.Single(designs, d => d.Design.Reflective);
        Assert.True(reflection.Target.Z < 0);
        Assert.Null(reflection.Target.EfficiencyPercent);
        var depth = Assert.Single(designs, d => d.Design.Scan == GratingScan.Depth);
        Assert.Equal(40.528473, depth.Sweep[66].EfficiencyPercent!.Value, 6);
        Assert.Contains(designs, d => d.Design.Order == 2 && d.Target.EfficiencyPercent > 0);
    }
}

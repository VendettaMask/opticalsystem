using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoSpectrumTests
{
    [Fact]
    public void BareSilicaMatchesLosslessFabryPerotIncludingBackSurface()
    {
        var plate = NanoScene.Example with { Structures = [] };
        var samples = NanoSpectrumSolver.Calculate(plate);
        Assert.Equal(301, samples.Length);
        Assert.Equal(450, samples.First().Wavelength);
        Assert.Equal(750, samples.Last().Wavelength);
        // Malitson at 0.6 µm, independent Airy expression for air/glass/air.
        const double n = 1.4580377016844404;
        double interfaceR = Math.Pow((1 - n) / (1 + n), 2);
        double phase = 2 * Math.PI * n * plate.Thickness / 600;
        double transmission = 1 / (1 + 4 * interfaceR * Math.Pow(Math.Sin(phase) / (1 - interfaceR), 2));
        Assert.Equal(600, samples[150].Wavelength);
        Assert.Equal(transmission, samples[150].Transmission, 10);
        Assert.Equal(1 - transmission, samples[150].Reflection, 10);
        Assert.All(samples, p => Assert.InRange(Math.Abs(p.PowerBalance), 0, 1e-10));
        var halfWave = NanoSpectrumSolver.Calculate(plate with { Thickness = 600 / (2 * n) });
        Assert.Equal(1, halfWave[150].Transmission, 10);
    }

    private static NanoSpectrumSample Sample(NanoScene scene, int order = 3) =>
        new NanoRcwa(new NanoUnitCell(scene), order).Sample(600);

    // Independent grcwa eigenmode calculation, matched square harmonic set.
    [Theory]
    [InlineData(1, .9117987685594443)]
    [InlineData(2, .882409847952129)]
    [InlineData(3, .8795450815839417)]
    [InlineData(4, .8753360813218508)]
    [InlineData(5, .8725608971964637)]
    public void PillarMatchesFourierModalReferenceAtEachTruncation(int order, double t)
    {
        var sample = Sample(NanoScene.Example, order);
        Assert.Equal(t, sample.Transmission, 8);
        if (order == 3) Assert.Equal(.12045486012530644, sample.Reflection, 8);
    }

    [Fact]
    public void BoxMatchesIndependentPolarizedDiffractionPowersIncludingFirstOrders()
    {
        var scene = NanoScene.Example.Replace(0, NanoStructure.Pillars with
        {
            Shape = NanoShape.Box,
            Height = 200,
            Z = 100,
            PitchX = 720,
            PitchY = 400,
            Width = 360,
            Length = 200
        });
        var rcwa = new NanoRcwa(new NanoUnitCell(scene), 3);
        var orders = rcwa.Orders(600);
        void Check(int pol, double t, double r, double firstT, double firstR)
        {
            var powers = orders[pol];
            Assert.Equal(3, powers.Length);
            Assert.Equal(t, powers.Sum(p => p.Transmission), 8);
            Assert.Equal(r, powers.Sum(p => p.Reflection), 8);
            foreach (int m in new[] { -1, 1 })
            {
                var diffracted = Assert.Single(powers, p => p.M == m && p.N == 0);
                Assert.Equal(firstT, diffracted.Transmission, 7);
                Assert.Equal(firstR, diffracted.Reflection, 7);
            }
        }
        Check(0, .9340864233822993, .0659135538885062, .4193951023, .0289930542);
        Check(1, .666922090980553, .3330778609780708, .0846441984, .1186483983);
        Assert.Equal(.8005042571814262, rcwa.Sample(600).Transmission, 8);
    }

    [Fact]
    public void GeometryMaterialAndRelativePositionMatterWhilePreviewCountsDoNot()
    {
        var scene = NanoScene.Example;
        var s = scene.Structures.Single();
        var original = Sample(scene);
        foreach (var candidate in new[]
        {
            scene.Replace(0, s with { Radius = 70 }),
            scene.Replace(0, s with { Height = 450, Z = 225 }),
            scene.Replace(0, s with { Shape = NanoShape.Box }),
            scene.Replace(0, s with { PitchX = 325 }),
            scene.Replace(0, s with { Z = 445 }),
            scene.Replace(0, s with { Material = NanoMaterial.SiliconNitride }),
            scene with { Thickness = 275 },
            scene with { BaseMaterial = NanoMaterial.Silicon }
        })
            Assert.True(Math.Abs(original.Transmission - Sample(candidate).Transmission) > 1e-4);

        Assert.True(Sample(scene.Replace(0, s with { Material = NanoMaterial.Silicon })).PowerBalance > .01);
        Assert.Equal(original, Sample(scene with
        {
            Structures = [s with { CountY = 1, CountX = 2, X = 15 }],
            BaseX = 800,
            Wavelength = 710,
            MeshStep = 11,
            SourceZ = 1100,
            MonitorZ = 680,
            Margin = 200
        }));
        var second = s with { Height = 100, Z = 650, Radius = 55, X = 80, Y = 50 };
        var shifted = Sample(scene with { Structures = [s, second] }, 2);
        Assert.Equal(shifted, Sample(scene with { Structures = [s, second with { X = 380 }] }, 2));
        Assert.NotEqual(shifted.Transmission, Sample(scene with { Structures = [s, second with { X = 0 }] }, 2).Transmission);
    }

    [Theory]
    [InlineData(NanoSolver.Rcwa)]
    [InlineData(NanoSolver.Fdtd)]
    public void RejectsPeriodicOverlapDifferentPeriodsAndCancellation(NanoSolver solver)
    {
        var scene = NanoScene.Example with { Solver = solver };
        var s = NanoStructure.Pillars;
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(scene with { Structures = [s, s with { X = 305 }] }));
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(scene with { Structures = [s, s with { PitchX = 400 }] }));
        Assert.Throws<OperationCanceledException>(() => NanoSpectrumSolver.Calculate(scene, new CancellationToken(true)));
    }

    [Theory]
    [InlineData("pillars", 10, false)]
    [InlineData("disks", 10, true)]
    [InlineData("rectangles", 20, true)]
    [InlineData("plate", 20, false)]
    [InlineData("nitride-grating", 10, false)]
    public void PlanningUsesMaterialGeometryAndResourceLimits(string id, int dz, bool limited)
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == id).Scene;
        Assert.True(scene.AutoMesh);
        var plan = NanoSpectrumSolver.PlanMesh(scene);
        Assert.Equal(dz, plan.Step);
        Assert.Equal(limited, plan.Limited);
        Assert.True(plan.Dx <= dz && plan.Dy <= dz);
        Assert.Equal(20, NanoSpectrumSolver.PlanMesh(scene with { AutoMesh = false }).Step);
        Assert.Equal(20, scene.MeshStep);
    }

    [Fact]
    public void RefinementHonorsInputAndRejectsInfeasibleGrids()
    {
        var scene = NanoScene.Example;
        var manual = NanoSpectrumSolver.PlanMesh(scene with { AutoMesh = false, MeshStep = 10 });
        var auto = NanoSpectrumSolver.PlanMesh(scene);
        Assert.Equal(manual.Steps, auto.Steps);
        Assert.Equal(manual.Step, auto.Step);
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(scene with { MeshStep = 1 }));
        var plate = scene with { Structures = [], MeshStep = 8 };
        Assert.Equal(8, NanoSpectrumSolver.PlanMesh(plate).Step);
        var thin = plate with { Thickness = 16 };
        var limited = NanoSpectrumSolver.PlanMesh(thin);
        Assert.Equal(4, limited.Target);
        Assert.Equal(8, limited.Step);
        Assert.True(limited.Limited);
        // A shorter window allows the 4 nm grid within the same time-step budget.
        var refined = NanoSpectrumSolver.PlanMesh(thin with { TimeWindowFs = 100 });
        Assert.Equal(4, refined.Step);
        Assert.False(refined.Limited);
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(thin with { AutoMesh = false, MeshStep = 4 }));
    }

    [Fact]
    public void InvalidSolverInputsNeverFallBack()
    {
        var scene = NanoScene.Example;
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(scene, NanoSolver.Rcwa, 0));
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(scene.Replace(0,
            NanoStructure.Pillars with { PitchX = 1000 }), NanoSolver.Rcwa, 1));
        foreach (var invalid in new[] { scene with { MeshStep = 80 }, scene with { MonitorZ = 590 },
            scene with { MeshStep = 1 }, scene with { SourceZ = 852 }, scene with { TimeWindowFs = 10 } })
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(invalid, NanoSolver.Fdtd));
    }

    [Fact]
    public void TimeDomainPlateApproachesAiryAndLossySiliconDissipatesPower()
    {
        var plate = NanoScene.Example with { Solver = NanoSolver.Fdtd, Structures = [] };
        var coarse = NanoSpectrumSolver.Calculate(plate);
        var fine = NanoSpectrumSolver.Calculate(plate with { MeshStep = 10 });
        const double airy = .87222622634115;
        Assert.InRange(Math.Abs(fine[150].Transmission - airy), 0, .0012);
        Assert.True(Math.Abs(fine[150].Transmission - airy) < Math.Abs(coarse[150].Transmission - airy) / 3);
        Assert.All(fine, p =>
        {
            Assert.True(p.Resolved);
            Assert.InRange(Math.Abs(p.PowerBalance), 0, 1e-4);
        });
        var silicon = NanoSpectrumSolver.Calculate(plate with { BaseMaterial = NanoMaterial.Silicon, MeshStep = 10 });
        Assert.InRange(silicon[150].PowerBalance, .15, .25);
    }

    [Fact]
    public void ShortTimeWindowFlagsUnsettledPillarResonances()
    {
        var samples = NanoSpectrumSolver.Calculate(NanoScene.Example with { TimeWindowFs = 100 }, NanoSolver.Fdtd);
        Assert.Equal(301, samples.Length);
        Assert.Contains(samples, s => s.Resolved);
        Assert.Contains(samples, s => !s.Resolved);
    }

    [Fact]
    public void BothPolarizationsOfSmallSilicaBoxAgreeWithRcwa()
    {
        var box = NanoStructure.Pillars with
        {
            Shape = NanoShape.Box,
            Material = NanoMaterial.Silica,
            Height = 100,
            Z = 50,
            Width = 60,
            Length = 80,
            PitchX = 100,
            PitchY = 160
        };
        var scene = NanoScene.Example with { Structures = [box], MeshStep = 10, TimeWindowFs = 150 };
        var samples = NanoSpectrumSolver.Calculate(scene, NanoSolver.Fdtd);
        var reference = new NanoRcwa(new NanoUnitCell(scene), 3);
        foreach (var nm in new[] { 450, 550, 600, 650, 750 })
        {
            var p = samples[nm - 450];
            var q = reference.Sample(nm);
            Assert.True(p.Resolved);
            Assert.InRange(Math.Abs(p.Transmission - q.Transmission), 0, .01);
            Assert.InRange(Math.Abs(p.Reflection - q.Reflection), 0, .01);
        }
    }
}

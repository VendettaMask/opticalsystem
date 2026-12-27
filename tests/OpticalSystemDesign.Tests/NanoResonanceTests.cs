using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoResonanceTests
{
    private static NanoSpectrumSample[] ObliquePillar(double radius) =>
        NanoSpectrumSolver.Calculate(NanoScene.Example with
        {
            Structures = [NanoStructure.Pillars with { Radius = radius }],
            AutoMesh = false,
            MeshStep = 20,
            TimeWindowFs = 200,
            IncidenceDegrees = 30,
            AzimuthDegrees = 90,
            SubpixelInterfaces = true
        }, NanoSolver.Fdtd);

    [Fact]
    public void NarrowObliqueNotchRecoversOnTheLongWavelengthSide()
    {
        var samples = ObliquePillar(90);
        var band = samples.Where(s => s.Wavelength is >= 571 and <= 576).ToArray();
        Assert.All(band, s =>
        {
            Assert.True(s.Resolved);
            Assert.Null(s.Cutoff);
            Assert.Single(s.Orders);
            Assert.InRange(s.Transmission + s.Reflection, .995, 1.001);
        });
        // S4 ±13, validation/rechecks/2026-12-19/micro-fdtd-narrow.
        // The s-polarized dip falls between two integer wavelengths.
        // Check both flanks so a shifted dip cannot pass on recovery alone.
        Assert.Equal(573, band.MinBy(s => s.Transmission)!.Wavelength);
        Assert.InRange(Math.Abs(band[1].Transmission - .73145), 0, .05);
        Assert.InRange(Math.Abs(band[2].Transmission - .52213), 0, .08);
        Assert.InRange(Math.Abs(band[3].Transmission - .94345), 0, .05);
    }

    [Fact]
    public void ObliquePillarNotchTracksTheIndependentSpectraWithoutUsingACutoffResult()
    {
        var samples = ObliquePillar(95);
        var band = samples[(566 - NanoSpectrumSolver.FirstNm)..(571 - NanoSpectrumSolver.FirstNm)];
        Assert.All(band, sample =>
        {
            Assert.True(sample.Resolved);
            Assert.Null(sample.Cutoff);
            Assert.InRange(sample.Transmission + sample.Reflection, .995, 1.001);
        });
        // validation/rechecks/2026-12-19/micro-fdtd-tilt: mean p/s at
        // fixed angle. All four conventional S4 bases and the late 10 nm
        // Meep record place the sampled minimum at the same wavelength.
        double[] meep = [.73931, .62941, .33475, .65707, .68295];
        Assert.Equal(568, band.MinBy(s => s.Transmission)!.Wavelength);
        // Extended Meep s record (ct = 1020 µm), same p/s convention.
        Assert.InRange(Math.Abs(band[2].Transmission - .334365), 0, .01);
        Assert.InRange(band.Zip(meep, (s, t) => Math.Abs(s.Transmission - t)).Average(), 0, .04);
        // The lower resonance shifts by one sample between S4 orders 9 and 11.
        var lower = samples.Where(s => s.Wavelength is >= 530 and <= 540).ToArray();
        Assert.All(lower, s => Assert.True(s.Resolved && s.Cutoff == null));
        Assert.InRange(lower.MinBy(s => s.Transmission)!.Wavelength, 533, 534);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(37)]
    public void ObliqueSubpixelCurlRespectsTheLatticeAxesAndPeriod(double azimuth)
    {
        var post = NanoStructure.Pillars with { Radius = 32, PitchX = 100, PitchY = 120, Height = 80, Z = 40 };
        var scene = NanoScene.Example with
        {
            Structures = [post],
            AutoMesh = false,
            SubpixelInterfaces = true,
            IncidenceDegrees = 30,
            AzimuthDegrees = azimuth,
            Thickness = 100,
            SourceZ = 300,
            MonitorZ = 180,
            TimeWindowFs = 100
        };
        var rotated = scene with
        {
            AzimuthDegrees = azimuth + 90,
            Structures = [post with { PitchX = post.PitchY, PitchY = post.PitchX }]
        };
        Assert.Equal(-scene.Incident.Y, rotated.Incident.X, 14);
        Assert.Equal(scene.Incident.X, rotated.Incident.Y, 14);
        if (azimuth == 90)
        {
            Assert.Equal(0, scene.Incident.X);
            Assert.Equal(0, rotated.Incident.Y);
        }
        var original = NanoSpectrumSolver.Calculate(scene, NanoSolver.Fdtd);
        var swapped = NanoSpectrumSolver.Calculate(rotated, NanoSolver.Fdtd);
        foreach (int nm in new[] { 490, 535, 568, 650, 700 })
        {
            var a = original[nm - NanoSpectrumSolver.FirstNm];
            var b = swapped[nm - NanoSpectrumSolver.FirstNm];
            Assert.True(a.Resolved && b.Resolved);
            Assert.Null(a.Cutoff);
            Assert.Equal(a.Transmission, b.Transmission, 7);
            Assert.Equal(a.Reflection, b.Reflection, 7);
            Assert.InRange(a.Transmission + a.Reflection, .995, 1.001);
        }
    }

    [Fact]
    public void VariableStencilConservesTheDiscreteCurlPairAtThePeriodicSeam()
    {
        double[] e = [1, .2, -.5, .7, .2, -.9, 1.1];
        double[] h = [-.3, .7, .1, .8, -.6, 1, -.3];
        double[] w = [0, 0, 1d / 24, 1d / 24, 0, 0, 1d / 24];
        double sum = 0;
        for (int i = 0; i < e.Length; i++)
        {
            int Wrap(int offset) => (i + offset + e.Length) % e.Length;
            sum += h[i] * NanoFdtd.Forward(e, w, Wrap(-1), i, Wrap(1), Wrap(2));
            sum += e[i] * NanoFdtd.Backward(h, w, Wrap(-2), Wrap(-1), i, Wrap(1));
        }
        Assert.Equal(0, sum, 13);
        Assert.Equal(e[1] - e[0], NanoFdtd.Forward(e, w, 6, 0, 1, 2), 13);
        Assert.Equal((27 * (e[3] - e[2]) - e[4] + e[1]) / 24, NanoFdtd.Forward(e, w, 1, 2, 3, 4), 13);
    }

    [Fact]
    public void TwoPillarNotchesSurviveIndependentTimeWindowsAndFirstMatchesFineMeep()
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == "pillars").Scene with
        {
            AutoMesh = false,
            MeshStep = 20,
            TimeWindowFs = 100,
            SubpixelInterfaces = true
        };
        var data = NanoSpectrumSolver.Calculate(scene, NanoSolver.Fdtd);
        var longer = NanoSpectrumSolver.Calculate(scene with { TimeWindowFs = 200 }, NanoSolver.Fdtd);
        foreach (var s in data.Where(s => s.Wavelength is >= 494 and <= 510 or >= 533 and <= 544))
        {
            var check = longer.Single(point => point.Wavelength == s.Wavelength);
            Assert.True(s.Resolved && check.Resolved);
            Assert.Null(s.Cutoff);
            Assert.InRange(Math.Abs(s.Transmission - check.Transmission), 0, .001);
            Assert.InRange(s.Transmission + s.Reflection, .995, 1.001);
        }
        // Independent 150 pixels/um Lorentz Meep run, normal incidence.
        foreach (var (nm, t) in new[] { (498, .17614585), (500, .03922427), (502, .00542770), (506, .36025893) })
            Assert.InRange(Math.Abs(data[nm - 450].Transmission - t), 0, .05);
        Assert.InRange(data[83..95].MinBy(s => s.Transmission)!.Wavelength, 539, 542);
        Assert.InRange(data[83..95].Min(s => s.Transmission), 0, .03);
    }

    private static NanoScene Posts => MicroOpticsExamples.Structures().Single(m => m.Id == "square-posts").Scene with
    {
        IncidenceDegrees = 30,
        AzimuthDegrees = 90,
        AutoMesh = false,
        TimeWindowFs = 200
    };

    [Fact]
    public void HighContrastCutoffRefinesOnlyTheStableLimitAndLeavesNearbyResonancesOpen()
    {
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 30,
            AzimuthDegrees = 90,
            AutoMesh = false,
            TimeWindowFs = 200,
            SubpixelInterfaces = true
        };
        var data = Review(scene);
        Assert.True(data[0].Resolved);
        Assert.Equal(9, data[0].Cutoff!.VerifiedFourierOrder);
        Assert.Single(data[0].Orders);
        // S4, 19 x 19 Fourier basis, p and s averaged, December 19 rerun.
        Assert.InRange(Math.Abs(data[0].Transmission - .5445762735493316), 0, 1e-6);
        Assert.All(data[1..3], s =>
        {
            Assert.False(s.Resolved);
            Assert.False(s.Cutoff!.Verified);
            Assert.Equal(.2, s.OriginalSample().Transmission);
        });
        Assert.Throws<InvalidDataException>(() => new NanoRcwa(new NanoUnitCell(scene), 9));
        Assert.False(NanoRcwa.CanRefineCutoff(new NanoUnitCell(scene with { AzimuthDegrees = 37 })));
    }

    private static NanoSpectrumSample[] Review(NanoScene scene)
    {
        var cell = new NanoUnitCell(scene);
        var samples = Enumerable.Range(450, 301).Select(nm => new NanoSpectrumSample(nm, .2, .7, .1, false)).ToArray();
        NanoFdtd.ReviewCutoffs(cell, NanoFdtd.Plan(cell), samples, default);
        return samples;
    }

    [Fact]
    public void VectorCutoffVerifiesOrderPowersAndKeepsTheIndependentPulse()
    {
        var data = Review(Posts);
        Assert.Null(data[477 - 450].Cutoff);
        Assert.Null(data[483 - 450].Cutoff);
        foreach (var sample in data[28..33])
        {
            var check = Assert.IsType<NanoCutoffReview>(sample.Cutoff);
            Assert.True(sample.Resolved);
            Assert.True(check.Verified);
            Assert.Null(check.VerifiedStepNm);
            Assert.Equal(5, check.VerifiedFourierOrder);
            Assert.False(sample.OriginalSample().Resolved);
            Assert.Equal(.2, check.Pulse.Transmission);
            Assert.Null(check.Pulse.Cutoff);
            Assert.Equal(sample.Wavelength < 480 ? 2 : 1, sample.Orders.Count);
            Assert.Equal(1, sample.Transmission + sample.Reflection, 8);
        }
        var below = data[29];
        var cone = below.WithDetectors(Posts with { TransmittedDetector = new(30, 90, 1) });
        Assert.Equal(below.Orders.Single(o => o.N == 0).Transmission, cone.DetectedTransmission, 11);
        Assert.True(cone.DetectedTransmission < cone.Transmission);
        Assert.Equal(5, cone.Cutoff!.VerifiedFourierOrder);
        Assert.Equal(.2, cone.OriginalSample().Transmission);
        // Preserve the historical full-basis comparison and verify both
        // polarizations against S4 in nm (micro-s4-rcwa/orders.lua).
        Assert.Equal(.7753322665603155, data[30].Transmission, 8);
        var power = new NanoRcwa(new NanoUnitCell(Posts), 5).Sample(480).Polarized!;
        Assert.Equal(.93408636217512786, power.PT, tolerance: 1e-10);
        Assert.Equal(.065913637824871529, power.PR, tolerance: 1e-10);
        Assert.Equal(.6165781775549154, power.ST, tolerance: 1e-10);
        Assert.Equal(.38342182244509249, power.SR, tolerance: 1e-10);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(90, 0, 1)]
    public void AxisAlignedFullBasisRetainsBothPolarizationsAndTheSignOfTheOpenOrder(double phi, int m, int n)
    {
        var scene = Posts with { IncidenceDegrees = -30, AzimuthDegrees = phi };
        var aligned = new NanoRcwa(new NanoUnitCell(scene), 3).Orders(479);
        var tilted = new NanoRcwa(new NanoUnitCell(scene with { AzimuthDegrees = phi + 1e-8 }), 3).Orders(479);
        for (int pol = 0; pol < 2; pol++)
        {
            Assert.Contains(aligned[pol], o => o.M == m && o.N == n);
            foreach (var order in aligned[pol])
            {
                var expected = tilted[pol].Single(o => o.M == order.M && o.N == order.N);
                Assert.Equal(expected.Transmission, order.Transmission, 8);
                Assert.Equal(expected.Reflection, order.Reflection, 8);
            }
        }
    }

    [Fact]
    public void NormalIncidenceTracksBothRayleighPairsAndRejectsExcessiveWork()
    {
        var motif = Posts.Structures[0] with { PitchX = 480, PitchY = 480, Height = 40, Z = 20, Material = NanoMaterial.Silica };
        var scene = Posts with { Structures = [motif], IncidenceDegrees = 0 };
        var data = Review(scene);
        Assert.NotNull(data[30].Cutoff);
        Assert.True(data[30].Resolved);
        Assert.Single(data[30].Orders);
        Assert.Equal(5, data[29].Orders.Count);
        var huge = motif with { PitchX = 1350, PitchY = 1350 };
        var skipped = Review(scene with { Structures = [huge], TimeWindowFs = 100, MeshStep = 30 });
        Assert.Contains(skipped, s => s.Cutoff != null);
        Assert.All(skipped.Where(s => s.Cutoff != null), s => Assert.False(s.Cutoff!.Verified));
    }
}

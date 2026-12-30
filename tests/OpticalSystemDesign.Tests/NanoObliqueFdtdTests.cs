using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoObliqueFdtdTests
{
    private static NanoScene Plate => NanoScene.Example with
    {
        Structures = [],
        Solver = NanoSolver.Fdtd,
        TimeWindowFs = 100,
        MeshStep = 10
    };

    // Air / fused silica / air, independent Fresnel-Airy sum for equal
    // incident power in p and s. Use the material table, not the ADE fit.
    private static double Airy(NanoScene scene, double wavelength)
    {
        double n = Math.Sqrt(NanoOpticalConstants.Permittivity(NanoMaterial.Silica, wavelength).Real);
        double ci = Math.Cos(scene.IncidenceDegrees * Math.PI / 180);
        double ct = Math.Sqrt(1 - (1 - ci * ci) / (n * n));
        double phase = 2 * Math.PI * n * ct * scene.Thickness / wavelength;
        double T(double a, double b)
        {
            double r = Math.Pow((a - b) / (a + b), 2);
            return 1 / (1 + 4 * r * Math.Pow(Math.Sin(phase) / (1 - r), 2));
        }
        return .5 * (T(n * ci, ct) + T(ci, n * ct));
    }

    [Theory]
    [InlineData(45, 37)]
    [InlineData(-30, -60)]
    [InlineData(80, 145)]
    public void BroadbandPulseKeepsTheSpecifiedAngleAtEveryWavelength(double theta, double phi)
    {
        var plate = Plate with { IncidenceDegrees = theta, AzimuthDegrees = phi };
        var data = NanoSpectrumSolver.Calculate(plate);
        Assert.Equal(301, data.Length);
        Assert.All(data, sample =>
        {
            Assert.True(sample.Resolved);
            var specular = Assert.Single(sample.Orders);
            Assert.Equal(Math.Abs(theta), specular.Direction.PolarDegrees, 10);
            Assert.Equal((phi + (theta < 0 ? 180 : 0) + 360) % 360, specular.Direction.AzimuthDegrees!.Value, 10);
            Assert.InRange(Math.Abs(sample.Transmission - Airy(plate, sample.Wavelength)), 0, .0035);
            Assert.InRange(Math.Abs(sample.PowerBalance), 0, .0001);
        });
    }

    [Fact]
    public void RefinementImprovesPhaseAndDampedPolesAbsorb()
    {
        var scene = Plate with { IncidenceDegrees = 45, AzimuthDegrees = 37 };
        double Error(double step) => Math.Abs(NanoSpectrumSolver.Calculate(scene with { MeshStep = step })[150].Transmission
            - Airy(scene, 600));
        double fine = Error(5);
        Assert.InRange(fine, 0, .0004);
        Assert.True(fine < Error(20) / 8);
        var silicon = NanoSpectrumSolver.Calculate(scene with { BaseMaterial = NanoMaterial.Silicon })[150];
        Assert.True(silicon.Resolved);
        Assert.InRange(silicon.PowerBalance, .05, .4);
    }

    [Fact]
    public void SignedIncidenceChangesThePropagatingOrdersAndCollectedPower()
    {
        var scene = MicroOpticsExamples.Structures().Single(e => e.Id == "silica-grating").Scene with
        {
            Solver = NanoSolver.Fdtd,
            IncidenceDegrees = 30,
            AzimuthDegrees = 90,
            TimeWindowFs = 250,
            TransmittedDetector = new(30, 90, 0),
            ReflectedDetector = new(14.5, 270, .1)
        };
        var data = NanoSpectrumSolver.Calculate(scene);
        var cutoff = data[600 - NanoSpectrumSolver.FirstNm];
        Assert.False(cutoff.Resolved);
        Assert.NotNull(cutoff.Cutoff);
        var sample = cutoff.OriginalSample();
        Assert.True(sample.Resolved);
        Assert.Same(sample.Orders, cutoff.Orders);
        Assert.DoesNotContain(sample.Orders, o => o.N == -2); // grazing at 600 nm
        Assert.Contains(data[0].Orders, o => o.N == -2 && o.Transmission > .01);
        Assert.Equal(2, sample.Orders.Count);
        var zero = Assert.Single(sample.Orders, o => o.N == 0);
        var first = Assert.Single(sample.Orders, o => o.N == -1);
        Assert.Equal(-.25, first.Direction.Y, 12);
        Assert.Equal(zero.Transmission, sample.DetectedTransmission);
        Assert.Equal(first.Reflection, sample.DetectedReflection);
        // A single-grid reading away from cutoff can balance power but still
        // fail the independent grid test below.
        Assert.InRange(Math.Abs(data[640 - NanoSpectrumSolver.FirstNm].PowerBalance), 0, .001);
        // Preserve the original five-order comparison at 600 nm as a diagnostic
        // of the raw pulse. Agreement cannot certify a grazing sample.
        var reference = new NanoRcwa(new NanoUnitCell(scene), 5).Sample(600);
        foreach (var order in sample.Orders)
        {
            var expected = Assert.Single(reference.Orders, o => o.N == order.N);
            Assert.InRange(Math.Abs(order.Transmission - expected.Transmission), 0, .015);
            Assert.InRange(Math.Abs(order.Reflection - expected.Reflection), 0, .015);
        }
        var negative = NanoSpectrumSolver.Calculate(scene with { IncidenceDegrees = -30 });
        var oppositeCutoff = negative[600 - NanoSpectrumSolver.FirstNm];
        Assert.False(oppositeCutoff.Resolved);
        Assert.NotNull(oppositeCutoff.Cutoff);
        var opposite = oppositeCutoff.OriginalSample();
        Assert.True(opposite.Resolved);
        Assert.Equal(0, opposite.DetectedTransmission);
        var reversed = Assert.Single(opposite.Orders, o => o.N == 1);
        Assert.Equal(.25, reversed.Direction.Y, 12);
        Assert.InRange(Math.Abs(first.Transmission - reversed.Transmission), 0, .001);
        CheckMirrorOrders(data[640 - NanoSpectrumSolver.FirstNm], negative[640 - NanoSpectrumSolver.FirstNm]);
    }

    private static void CheckMirrorOrders(NanoSpectrumSample positive, NanoSpectrumSample negative)
    {
        Assert.Equal(positive.Resolved, negative.Resolved);
        Assert.Equal(2, positive.Orders.Count);
        Assert.Equal(positive.Orders.Count, negative.Orders.Count);
        foreach (var order in positive.Orders)
        {
            var mirror = Assert.Single(negative.Orders, o => o.N == -order.N && o.M == order.M);
            Assert.Equal(-order.Direction.Y, mirror.Direction.Y, 12);
            Assert.InRange(Math.Abs(order.Transmission - mirror.Transmission), 0, 1e-8);
            Assert.InRange(Math.Abs(order.Reflection - mirror.Reflection), 0, 1e-8);
        }
    }

    [Fact]
    public void UnsmoothedBlochRidgeHasTheSamePowerInMirrorOrders()
    {
        var scene = MicroOpticsExamples.Structures().Single(e => e.Id == "silica-grating").Scene with
        {
            Solver = NanoSolver.Fdtd, BlochBand = new(640, 640),
            IncidenceDegrees = 30, AzimuthDegrees = 90, TimeWindowFs = 250
        };
        var positive = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        var negative = Assert.Single(NanoSpectrumSolver.Calculate(scene with { IncidenceDegrees = -30 }));
        CheckMirrorOrders(positive, negative);
    }

    [Fact]
    public void SilicaGratingSeparatesGrazingOrdersFromInsufficientGridResolution()
    {
        var scene = MicroOpticsExamples.Structures().Single(e => e.Id == "silica-grating").Scene with
        {
            Solver = NanoSolver.Fdtd, CheckMesh = true, MeshStep = 20,
            IncidenceDegrees = 30, AzimuthDegrees = 90, TimeWindowFs = 250
        };
        var data = NanoSpectrumSolver.Calculate(scene);
        var grazing = data[600 - NanoSpectrumSolver.FirstNm];
        Assert.False(grazing.Resolved);
        Assert.True(grazing.MeshReview!.NearCutoff);
        Assert.True(grazing.MeshReview.TimeStable);
        Assert.InRange(grazing.MeshReview.MaximumPowerChange, 0, .01);
        var peak = data[640 - NanoSpectrumSolver.FirstNm];
        Assert.False(peak.Resolved);
        Assert.False(peak.MeshReview!.NearCutoff);
        Assert.True(peak.MeshReview.TimeStable);
        Assert.True(peak.MeshReview.MaximumPowerChange > .01);
        Assert.Same(peak.MeshReview.Fine, peak.OriginalSample());
        Assert.Same(peak.Orders, peak.OriginalSample().Orders);
    }

    [Fact]
    public void ConicalIncidenceResolvesBothLateralAxesOfTheYeeCell()
    {
        var box = NanoStructure.Pillars with
        {
            Shape = NanoShape.Box,
            Height = 100,
            Z = 50,
            PitchX = 160,
            PitchY = 120,
            Width = 80,
            Length = 60,
            Material = NanoMaterial.Silica
        };
        var scene = Plate with
        {
            Structures = [box],
            IncidenceDegrees = 30,
            AzimuthDegrees = 40,
            MeshStep = 20,
            SourceZ = 420,
            MonitorZ = 300
        };
        var data = NanoSpectrumSolver.Calculate(scene);
        var reference = new NanoRcwa(new NanoUnitCell(scene), 3);
        foreach (int nm in new[] { 450, 550, 600, 650, 750 })
        {
            var sample = data[nm - 450];
            var expected = reference.Sample(nm);
            Assert.True(sample.Resolved);
            Assert.InRange(Math.Abs(sample.Transmission - expected.Transmission), 0, .008);
            Assert.InRange(Math.Abs(sample.Reflection - expected.Reflection), 0, .008);
        }
    }

    // Fixed-angle p/s averages from independent Meep run 50322488718.
    // Keep the same Yee interface positions, material poles and time windows.
    [Theory]
    [InlineData("step-grating", 200, 450, .49769128, .50230909)]
    [InlineData("nitride-grating", 1200, 550, .50828784, .49166484)]
    public void PatternedLayersMatchObliqueReferencePowers(string model, int fs, int nm, double t, double r)
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == model).Scene with
        {
            MeshStep = 20,
            AutoMesh = false,
            TimeWindowFs = fs,
            IncidenceDegrees = 30,
            AzimuthDegrees = 90
        };
        var sample = NanoSpectrumSolver.Calculate(scene, NanoSolver.Fdtd)[nm - NanoSpectrumSolver.FirstNm];
        Assert.True(sample.Resolved);
        Assert.InRange(Math.Abs(sample.Transmission - t), 0, .01);
        Assert.InRange(Math.Abs(sample.Reflection - r), 0, .01);
    }

    [Fact]
    public void ObliqueCutoffKeepsOnlyMeasuredPulseOrdersAndLeavesAGap()
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == "step-grating").Scene with
        {
            Solver = NanoSolver.Fdtd,
            MeshStep = 20,
            AutoMesh = false,
            TimeWindowFs = 200,
            IncidenceDegrees = 30,
            AzimuthDegrees = 90
        };
        var spectrum = NanoSpectrumSolver.Calculate(scene);
        foreach (int nm in new[] { 650, 700, 750 })
        {
            var point = spectrum[nm - NanoSpectrumSolver.FirstNm];
            Assert.True(point.Resolved, $"{nm} nm");
            Assert.InRange(Math.Abs(point.PowerBalance), 0, .003);
            var order = Assert.Single(point.Orders);
            Assert.Equal((0, 0), (order.M, order.N));
            Assert.Equal(point.Transmission, order.Transmission, 10);
            Assert.Equal(point.Reflection, order.Reflection, 10);
        }
        foreach (int nm in Enumerable.Range(598, 5))
        {
            var sample = spectrum[nm - NanoSpectrumSolver.FirstNm];
            Assert.False(sample.Resolved);
            var review = Assert.IsType<NanoCutoffReview>(sample.Cutoff);
            Assert.Equal(review.Pulse.Transmission, sample.Transmission);
            Assert.Equal(review.Pulse.Reflection, sample.Reflection);
            Assert.Same(review.Pulse.Orders, sample.Orders);
            Assert.Null(review.Pulse.Cutoff);
            Assert.Equal(nm, review.Pulse.Wavelength);
            Assert.Equal(nm < 600 ? 2 : 1, sample.Orders.Count);
            Assert.Equal(sample.Transmission, sample.Orders.Sum(o => o.Transmission), 12);
            Assert.Equal(sample.Reflection, sample.Orders.Sum(o => o.Reflection), 12);
        }
        var below = spectrum[599 - NanoSpectrumSolver.FirstNm];
        var grazing = spectrum[600 - NanoSpectrumSolver.FirstNm].OriginalSample();
        Assert.False(grazing.Resolved);
        Assert.Null(grazing.Cutoff);
        Assert.Single(grazing.Orders);
        var narrow = below.WithDetectors(scene with { TransmittedDetector = new(30, 90, 0) });
        Assert.Equal(narrow.Orders.Single(o => o.N == 0).Transmission, narrow.DetectedTransmission);
        var raw = narrow.Cutoff!.Pulse;
        Assert.Equal(raw.Orders.Single(o => o.N == 0).Transmission, raw.DetectedTransmission);
        Assert.True(raw.Resolved);
        Assert.InRange(Math.Abs(raw.Transmission - .527588), 0, .02);

        // Independent Meep 50329960674, away from cutoff.
        var above = spectrum[650 - NanoSpectrumSolver.FirstNm];
        Assert.Null(above.Cutoff);
        Assert.Same(above, above.OriginalSample());
        Assert.InRange(Math.Abs(above.Transmission - .668184), 0, .005);
        Assert.InRange(Math.Abs(above.Reflection - .331833), 0, .005);
    }

    [Fact]
    public void CutoffFollowsPitchAndSignedAngleAndIsNeverAppliedAsAPlanarFitToPillars()
    {
        var model = MicroOpticsExamples.Structures().Single(e => e.Id == "nitride-grating").Scene;
        var scene = model with { IncidenceDegrees = -30, AzimuthDegrees = 90, TimeWindowFs = 200 };
        NanoSpectrumSample[] Review(NanoScene input, CancellationToken token = default)
        {
            var cell = new NanoUnitCell(input);
            var samples = Enumerable.Range(450, 301).Select(nm => new NanoSpectrumSample(nm, .4, .6, 0)).ToArray();
            NanoFdtd.ReviewCutoffs(cell, NanoFdtd.Plan(cell), samples, token);
            return samples;
        }
        var checkedData = Review(scene);
        var cutoff = checkedData[480 - 450];
        Assert.False(cutoff.Resolved);
        Assert.NotNull(cutoff.Cutoff);
        Assert.Empty(cutoff.Orders);
        Assert.Equal(.4, cutoff.Transmission);
        Assert.Equal(.6, cutoff.Reflection);
        Assert.NotNull(checkedData[479 - 450].Cutoff);
        Assert.Null(checkedData[600 - 450].Cutoff);
        var ridge = Assert.Single(scene.Structures);
        var rotated = Review(scene with
        {
            AzimuthDegrees = 0,
            Structures = [ridge with
            {
                PitchX = ridge.PitchY, PitchY = ridge.PitchX,
                Width = ridge.Length, Length = ridge.Width,
                CountX = ridge.CountY, CountY = ridge.CountX
            }]
        });
        Assert.Equal(cutoff.Transmission, rotated[480 - 450].Transmission, 10);
        Assert.NotNull(rotated[479 - 450].Cutoff);
        Assert.Empty(rotated[479 - 450].Orders);
        var conical = Review(scene with { AzimuthDegrees = 75 });
        Assert.Contains(conical, s => s.Cutoff != null);
        Assert.All(conical.Where(s => s.Cutoff != null), s =>
        {
            Assert.False(s.Resolved);
            Assert.True(s.OriginalSample().Resolved);
            Assert.Same(s.OriginalSample().Orders, s.Orders);
        });
        var pillar = Review(NanoScene.Example with
        {
            IncidenceDegrees = 30,
            AzimuthDegrees = 90,
            AutoMesh = false,
            TimeWindowFs = 200
        })[0];
        Assert.False(pillar.Resolved);
        Assert.NotNull(pillar.Cutoff);
        Assert.Equal(.4, pillar.Cutoff.Pulse.Transmission);
        Assert.ThrowsAny<OperationCanceledException>(() => Review(scene, new CancellationToken(true)));
    }

    [Fact]
    public void SwappingBothLateralAxesPreservesConicalGratingPowers()
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == "nitride-grating").Scene with
        {
            MeshStep = 20,
            AutoMesh = false,
            TimeWindowFs = 200,
            IncidenceDegrees = 25,
            AzimuthDegrees = 53
        };
        var ridge = Assert.Single(scene.Structures);
        var swapped = scene with
        {
            AzimuthDegrees = 90 - scene.AzimuthDegrees,
            Structures = [ridge with
            {
                PitchX = ridge.PitchY, PitchY = ridge.PitchX,
                Width = ridge.Length, Length = ridge.Width,
                CountX = ridge.CountY, CountY = ridge.CountX
            }]
        };
        var a = NanoSpectrumSolver.Calculate(scene, NanoSolver.Fdtd);
        var b = NanoSpectrumSolver.Calculate(swapped, NanoSolver.Fdtd);
        Assert.True(a[50].Resolved);
        Assert.InRange(Math.Abs(a[50].Transmission - .51122266), 0, .015);
        foreach (var (x, y) in a.Zip(b))
        {
            Assert.Equal(x.Resolved, y.Resolved);
            Assert.InRange(Math.Abs(x.Transmission - y.Transmission), 0, 1e-9);
            Assert.InRange(Math.Abs(x.Reflection - y.Reflection), 0, 1e-9);
        }
    }

    private sealed class StopAtFirstStep(CancellationTokenSource cancellation) : IProgress<NanoProgress>
    {
        public void Report(NanoProgress value) => cancellation.Cancel();
    }

    [Fact]
    public void ExpensiveOrCancelledRunsNeverReturnSubstitutedSpectra()
    {
        var scene = NanoScene.Example with { Solver = NanoSolver.Fdtd, IncidenceDegrees = 85 };
        var error = Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(scene));
        Assert.Contains("时间步数", error.Message);
        using var cancellation = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => NanoSpectrumSolver.Calculate(
            scene with { IncidenceDegrees = 35 }, NanoSolver.Fdtd,
            progress: new StopAtFirstStep(cancellation), cancellation: cancellation.Token));
    }
}

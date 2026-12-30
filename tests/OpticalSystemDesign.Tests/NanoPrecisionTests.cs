using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoPrecisionTests
{
    [Theory]
    [InlineData(500)]
    [InlineData(550)]
    public void SingularAirOrderLeavesOnlyTheUnverifiedPointBlank(int period)
    {
        var post = NanoStructure.Pillars with
        {
            PitchX = period, PitchY = period, Height = 40, Z = 20, Material = NanoMaterial.Silica
        };
        var scene = NanoScene.Example with { Structures = [post], FourierOrder = 1 };
        var scan = NanoSpectrumSolver.Calculate(scene);
        var local = NanoSpectrumSolver.Calculate(scene with { Precision = new(period, period + 1, 1, 3) });
        Assert.Equal(301, scan.Length);
        Assert.True(scan[period - 451].Resolved);
        Assert.True(scan[period - 449].Resolved);
        Assert.NotNull(local[1].OrderReview);
        Assert.False(local[1].RcwaCutoffUnresolved);
        Assert.Equal(scan[period - 449].Transmission, local[1].OrderReview!.Low.Transmission, 12);
        foreach (var gap in new[] { scan[period - 450], local[0] })
        {
            Assert.True(gap.RcwaCutoffUnresolved);
            Assert.False(gap.Resolved);
            Assert.True(double.IsNaN(gap.Transmission) && double.IsNaN(gap.Reflection));
            Assert.Empty(gap.Orders);
            Assert.Null(gap.Polarized);
            Assert.Null(gap.OrderReview);
            Assert.Null(gap.Cutoff);
        }
    }

    private static NanoScene Plate => NanoScene.Example with
    {
        Structures = [], AutoMesh = false, MeshStep = 10, Thickness = 100, SourceZ = 240, MonitorZ = 160,
        TimeWindowFs = 100, Margin = 80, SubpixelInterfaces = true, Precision = new(573, 573.5, .25)
    };

    // Air / homogeneous film / air, with the full complex index. The reference
    // uses neither Fourier modes nor time stepping.
    private static (double T, double R) Airy(Complex n, double nm, double thickness)
    {
        Complex r = (1 - n) / (1 + n);
        Complex z = Complex.Exp(2 * Math.PI * Complex.ImaginaryOne * n * thickness / nm);
        Complex denominator = 1 - r * r * z * z;
        return (Math.Pow(((1 - r * r) * z / denominator).Magnitude, 2),
            Math.Pow((r * (1 - z * z) / denominator).Magnitude, 2));
    }

    [Fact]
    public void EveryFractionalPointUsesItsOwnPhaseAndOpticalConstants()
    {
        var scene = Plate with { BaseMaterial = NanoMaterial.Silicon };
        var points = NanoSpectrumSolver.Calculate(scene);
        Assert.Equal(new[] { 573d, 573.25, 573.5 }, points.Select(s => s.Wavelength));
        foreach (var sample in points)
        {
            var nm = sample.Wavelength;
            double f = (nm - 570) / 10;
            var index = new Complex(4.015 + f * (3.988 - 4.015), .024131 + f * (.022524 - .024131));
            var target = Airy(index, nm, scene.Thickness);
            Assert.True(sample.Resolved);
            Assert.Equal(target.T, sample.Transmission, 11);
            Assert.Equal(target.R, sample.Reflection, 11);
            var review = Assert.IsType<NanoOrderReview>(sample.OrderReview);
            Assert.True(review.Consistent);
            Assert.Equal((5, 7, 9), (review.LowOrder, review.MiddleOrder, review.HighOrder));
            Assert.Equal(0, review.MaximumPowerChange);
            var filtered = sample.WithDetectors(scene with { TransmittedDetector = new(45, 0, 1) });
            Assert.Equal(0, filtered.DetectedTransmission);
            Assert.Equal(0, filtered.OrderReview!.Low.DetectedTransmission);
            Assert.Equal(sample.Transmission, filtered.Transmission);
        }
    }

    [Fact]
    public void SameTruncationAsS4IsNotProofOfConvergence()
    {
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 30, AzimuthDegrees = 90, Precision = new(573, 573),
            Structures = [NanoStructure.Pillars with { Radius = 90 }]
        };
        var result = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        var check = Assert.IsType<NanoOrderReview>(result.OrderReview);
        // Archived S4, matched material table, micro-interfaces/modal.csv.
        Assert.Equal(.563406401092842, check.Low.Polarized!.ST, tolerance: 1e-10);
        Assert.Equal(.3627378403514484, check.High.Polarized!.ST, tolerance: 1e-10);
        Assert.InRange(check.PPowerChange, 0, .01);
        Assert.True(check.SPowerChange > .20);
        Assert.False(result.Resolved);
        Assert.Equal(check.High.Transmission, result.Transmission);
    }

    [Fact]
    public void DirectCylinderRotatesWithIncidenceAndNormalBasisMatchesBothS4Orientations()
    {
        var rod = NanoStructure.Pillars with
        {
            Material = NanoMaterial.Silica, Radius = 81, PitchX = 680, PitchY = 490, Height = 85, Z = 42.5
        };
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 22, AzimuthDegrees = 31, Structures = [rod],
            Precision = new(591.5, 591.5, .25, 4) { CircularNormals = true }
        };
        var rotated = scene with
        {
            AzimuthDegrees = 121, Structures = [rod with { PitchX = rod.PitchY, PitchY = rod.PitchX, X = 67, Y = -91 }]
        };
        static NanoSpectrumSample Direct(NanoScene s) => Assert.Single(NanoSpectrumSolver.Calculate(
            s with { Precision = s.Precision! with { CircularNormals = false } }));
        var a = Direct(scene);
        var b = Direct(rotated);
        Assert.True(a.Orders.Count > 1);
        Assert.Equal(1, a.Polarized!.PT + a.Polarized.PR, 9);
        Assert.Equal(1, a.Polarized.ST + a.Polarized.SR, 9);
        Assert.Equal(a.Polarized.PT, b.Polarized!.PT, 9);
        Assert.Equal(a.Polarized.ST, b.Polarized.ST, 9);
        foreach (var order in a.Orders)
        {
            var other = b.Orders.Single(o => o.M == -order.N && o.N == order.M);
            Assert.Equal(order.Transmission, other.Transmission, 9);
            Assert.Equal(order.Reflection, other.Reflection, 9);
        }
        // S4's sampled flow is not invariant under a 90 degree grid rotation.
        // Compare each orientation to its own native run, including failed power checks.
        var nv = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        var turned = Assert.Single(NanoSpectrumSolver.Calculate(rotated));
        CheckPower(nv, .90600001318482948, .093999527248340056, .85964113573601886, .1403564290858782);
        CheckPower(turned, .90600595281384888, .093996298497828187, .85963568781808097, .14035792798060251);
        Assert.False(nv.OrderReview!.Low.Resolved);
        Assert.True(nv.OrderReview.High.Resolved);
        Assert.False(nv.Resolved);
        Assert.False(turned.OrderReview!.High.Resolved);
        Assert.False(turned.Resolved);
        Assert.False(scene.WithStructures([]).Precision!.CircularNormals);
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(scene with { Structures = [] }));
    }

    private static void CheckPower(NanoSpectrumSample sample, double pt, double pr, double st, double sr)
    {
        Assert.Equal(pt, sample.Polarized!.PT, tolerance: 1e-9);
        Assert.Equal(pr, sample.Polarized.PR, tolerance: 1e-9);
        Assert.Equal(st, sample.Polarized.ST, tolerance: 1e-9);
        Assert.Equal(sr, sample.Polarized.SR, tolerance: 1e-9);
    }

    // Unmodified S4 7fd00a2, form 'nv', resolution 8, square truncation.
    // See validation/rechecks/2026-12-27/micro-s4-port for inputs and native output.
    [Theory]
    [InlineData(568, 95, .011730989377773955, .99422999663782308, .98863008280016296, .01273015201490962)]
    [InlineData(573, 90, .92750975429120475, .071563346164656691, 1.0374139321974394, .033613389969930581)]
    [InlineData(574, 90, .92860828499381043, .070545752153336583, .94532532918037326, .06546013235094976)]
    public void NativeS4NormalBasisRetainsRawPowersAndRejectsGain(double nm, double radius,
        double pt, double pr, double st, double sr)
    {
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 30, AzimuthDegrees = 90,
            Structures = [NanoStructure.Pillars with { Radius = radius }],
            Precision = new(nm, nm, .25, 5) { CircularNormals = true }
        };
        var point = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        CheckPower(point, pt, pr, st, sr);
        var check = point.OrderReview!;
        Assert.False(point.Resolved);
        Assert.False(check.High.Resolved);
        Assert.False(check.PowerValid);
        Assert.True(double.IsFinite(check.MaximumPowerChange));
        Assert.True(double.IsFinite(check.DirectPowerChange!.Value));
    }

    [Fact]
    public void NinthOrderS4SpectrumKeepsTheMeasuredDifferenceWhenPowerChecksFail()
    {
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 30, AzimuthDegrees = 90,
            Structures = [NanoStructure.Pillars with { Radius = 90 }],
            Precision = new(573, 574, 1) { CircularNormals = true }
        };
        var points = NanoSpectrumSolver.Calculate(scene);
        Assert.False(points[0].Resolved);
        CheckPower(points[0], .92452406738393633, .075742873597305416, .94717395024317608, .031722125719004873);
        Assert.InRange(points[0].OrderReview!.SPowerChange, .09023, .09025);
        Assert.False(points[1].Resolved);
        var check = points[1].OrderReview!;
        Assert.False(check.PowerValid);
        Assert.InRange(check.MaximumPowerChange, .01166, .01167);
        Assert.InRange(check.DirectPowerChange!.Value, .12041, .12042);
        Assert.Equal(.8257834957520136, check.Direct!.Polarized!.ST, tolerance: 1e-9);
        CheckPower(points[1], .92659468952450519, .073582622003514758, .94378821077841735, .053793912957850278);
        Assert.False(check.High.Resolved);
    }

    [Fact]
    public void StableCylinderOrdersCannotHideDisagreementBetweenFactorizations()
    {
        var raw = new NanoSpectrumSample(574, .95, .05, 0);
        var stable = new NanoOrderReview(5, 7, 9, raw, raw, raw, 0, 0)
        {
            Direct = new(574, .83, .17, 0), DirectPowerChange = .12
        };
        Assert.True(stable.PowerValid && stable.OrdersStable);
        Assert.False(stable.Consistent);
        var boundary = stable with { Direct = new(574, .94, .06, 0), DirectPowerChange = .01 };
        Assert.True(boundary.Consistent);
        Assert.False((boundary with { DirectPowerChange = Math.BitIncrement(.01) }).Consistent);
        Assert.False((boundary with { Direct = boundary.Direct! with { Resolved = false } }).Consistent);
    }

    [Fact]
    public void SubGridCylinderUsesS4ZeroFlowDirection()
    {
        var scene = Plate with
        {
            Structures = [NanoStructure.Pillars with { Radius = 1, Height = 80, Z = 40, PitchX = 100, PitchY = 120 }],
            IncidenceDegrees = 30, AzimuthDegrees = 90,
            Precision = new(650.5, 650.5, .25, 3) { CircularNormals = true }
        };
        var sample = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        CheckPower(sample, .9224649473064912, .077535052693476644, .82634742994177524, .17365257005767359);
        Assert.True(sample.Resolved);
    }

    [Fact]
    public void SmallDifferencesCannotOverrideNonPassivePowerOnAnOffResonanceCylinder()
    {
        var scene = Plate with
        {
            Structures = [NanoStructure.Pillars with { Radius = 32, Height = 80, Z = 40, PitchX = 100, PitchY = 120 }],
            IncidenceDegrees = 30, AzimuthDegrees = 90, Precision = new(650.5, 650.5) { CircularNormals = true }
        };
        var sample = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        Assert.False(sample.Resolved);
        Assert.True(sample.OrderReview!.OrdersStable);
        Assert.False(sample.OrderReview.PowerValid);
        Assert.True(sample.OrderReview.High.Resolved);
        CheckPower(sample, .94421731446252999, .055777305023223131, .8794033149952406, .12059667106470405);
        Assert.InRange(sample.OrderReview!.DirectPowerChange!.Value, .002, .0025);
        // Separate 10/5 nm Bloch solve recorded in micro-precision.
        Assert.Equal(.9442806668, sample.Polarized!.PT, tolerance: .0003);
        Assert.Equal(.8796566828, sample.Polarized.ST, tolerance: .0003);
        Assert.Equal(0, sample.WithDetectors(scene with { TransmittedDetector = new(0, 0, 1) })
            .OrderReview!.Direct!.DetectedTransmission);
    }

    [Fact]
    public void OrderBoundCannotCancelPowerMovedBetweenOrders()
    {
        DiffractionPower[] Orders(double t) =>
        [
            new(-1, 0, t, 0, default), new(0, 0, .8 - 2 * t, 0, default), new(1, 0, t, 0, default)
        ];
        Assert.Equal(.012, NanoFdtd.OrderChange(Orders(.1), Orders(.106)), 12);
        Assert.True(double.IsPositiveInfinity(NanoFdtd.OrderChange(Orders(.1), Orders(.1)[1..])));
        Assert.True(double.IsPositiveInfinity(NanoFdtd.OrderChange(Orders(.1), Orders(double.NaN))));
        DiffractionPower[] gain = [new(0, 0, 1.01, 0, default)];
        Assert.True(double.IsPositiveInfinity(NanoFdtd.OrderChange(gain, gain)));
        Assert.Throws<ArithmeticException>(() => NanoRcwa.SampleFromOrders(Plate, 573, [gain, gain]));
        DiffractionPower[] invalid = [new(0, 0, double.NaN, 0, default)];
        Assert.Throws<ArithmeticException>(() => NanoRcwa.SampleFromOrders(Plate, 573, [gain, invalid], retainFailedPower: true));
    }

    [Fact]
    public void BlochUsesARealFractionalWavelengthAndTwoDistinctSpatialGrids()
    {
        var scene = Plate with { Solver = NanoSolver.Fdtd, Precision = new(573.125, 573.125), IncidenceDegrees = 30, AzimuthDegrees = 35 };
        var result = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        var reference = Assert.Single(NanoSpectrumSolver.Calculate(scene, NanoSolver.Rcwa));
        Assert.Equal(573.125, result.Wavelength);
        Assert.True(result.Resolved);
        var review = Assert.IsType<NanoMeshReview>(result.MeshReview);
        Assert.True(review.TimeStable);
        Assert.Equal(10, review.CoarseStepNm);
        Assert.Equal(5, review.FineStepNm);
        Assert.Equal(573.125, review.Coarse.Wavelength);
        Assert.Equal(573.125, review.Fine.Wavelength);
        Assert.Equal(reference.Polarized!.PT, result.Polarized!.PT, tolerance: .001);
        Assert.Equal(reference.Polarized.ST, result.Polarized.ST, tolerance: .001);
        Assert.Equal(30, Assert.Single(result.Orders).Direction.PolarDegrees, 10);
    }

    [Fact]
    public void SiliconLossAndPhaseMatchTheFilmReferenceAtFixedSpacing()
    {
        var scene = Plate with { Solver = NanoSolver.Fdtd, BaseMaterial = NanoMaterial.Silicon, Precision = new(740, 740) };
        var target = Airy(new(3.727, .008362), 740, scene.Thickness);
        var local = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        var control = Assert.Single(NanoSpectrumSolver.Calculate(scene with
        {
            Precision = null, MeshStep = 5, BlochBand = new(740, 740)
        }));
        Assert.True(local.Resolved && control.Resolved);
        Assert.Equal(5, local.MeshReview!.FineStepNm);
        double Error(NanoSpectrumSample s) =>
            Math.Max(Math.Abs(s.Transmission - target.T), Math.Abs(s.Reflection - target.R));
        Assert.InRange(Error(local), 0, .001);
        Assert.True(Error(local) < Error(control));
    }

    [Fact]
    public void AutomaticPrecisionSpacingUsesTheShortestInMaterialWavelengthOfTheBand()
    {
        var scene = Plate with { AutoMesh = true, BaseMaterial = NanoMaterial.Silicon, Precision = new(740, 741) };
        var plan = NanoSpectrumSolver.PlanMesh(scene);
        Assert.Equal(740 / (40 * 3.727), plan.Target, 10);
        Assert.True(plan.Step <= plan.Target);
        Assert.Equal(2 * plan.Step, plan.CoarseStep);
        Assert.Equal(5, NanoSpectrumSolver.PlanMesh(scene with { AutoMesh = false }).Step);
    }

    [Fact]
    public void CutoffAtFractionalWavelengthCannotBeCertifiedByADifferentSolver()
    {
        var scene = MicroOpticsExamples.Structures().Single(m => m.Id == "silica-grating").Scene;
        scene = scene with { Precision = new(599.75, 600.25), IncidenceDegrees = 30, AzimuthDegrees = 90,
            Structures = [scene.Structures[0] with { PitchY = 400, Length = 180 }], MeshStep = 20, AutoMesh = false, TimeWindowFs = 100 };
        var cell = new NanoUnitCell(scene);
        var points = new[] { 599.75, 600, 600.25 }.Select(nm => new NanoSpectrumSample(nm, .8, .2, 0)).ToArray();
        NanoFdtd.ReviewCutoffs(cell, NanoFdtd.Plan(cell), points, default);
        Assert.All(points, s =>
        {
            Assert.False(s.Resolved);
            Assert.NotNull(s.Cutoff);
            Assert.Equal(.8, s.Transmission);
            Assert.Equal(.2, s.Reflection);
            Assert.Equal(s.Wavelength, s.OriginalSample().Wavelength);
            Assert.True(s.OriginalSample().Resolved);
        });
    }

    [Fact]
    public async Task ProjectPreservesThePhysicalGridAndRefusesDowngrades()
    {
        var path = Path.GetTempFileName();
        try
        {
            var scene = Plate with { Precision = new(573.102, 573.108, .002, 7), BlochBand = new(573, 574, false) };
            await NanoSceneFile.SaveAsync(path, scene);
            var restored = await NanoSceneFile.LoadAsync(path);
            Assert.Equal(scene, restored with { Structures = scene.Structures });
            Assert.Equal(new[] { 573.102, 573.104, 573.106, 573.108 },
                NanoSpectrumSolver.Calculate(restored).Select(s => s.Wavelength));
            var text = await File.ReadAllTextAsync(path);
            Assert.Contains("micro-optics-scene-v5", text);
            await File.WriteAllTextAsync(path, text.Replace("scene-v5", "scene-v4"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(path));
            var cylinder = NanoScene.Example with { Precision = new(573, 573) { CircularNormals = true } };
            await NanoSceneFile.SaveAsync(path, cylinder);
            Assert.Equal(cylinder.Precision, (await NanoSceneFile.LoadAsync(path)).Precision);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void HighOrdersRequireOneSymmetricWavelengthWithRoomForTheFullS4Matrices()
    {
        var band = new NanoPrecisionBand(573, 573, .25, 25);
        var cell = new NanoUnitCell(NanoScene.Example with
        {
            Precision = band, IncidenceDegrees = 30, AzimuthDegrees = 90,
            Structures = [NanoStructure.Pillars with { Radius = 90 }]
        });
        Assert.Equal(new[] { 21, 23, 25 }, band.Orders);
        foreach (int m in band.Orders)
        {
            long dim = 2 * (2 * m + 1) * (2 * m + 1);
            long bytes = dim * dim * 16 * (8 * cell.Interfaces.Length + 12);
            if (bytes <= GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 2)
                band.CheckBasis(cell, m, (true, false));
            else
                Assert.Throws<InvalidDataException>(() => band.CheckBasis(cell, m, (true, false)));
            Assert.Throws<InvalidDataException>(() => band.CheckBasis(cell, m, (false, false)));
            Assert.Throws<InvalidDataException>(() =>
                (band with { LastNm = 573.25 }).CheckBasis(cell, m, (true, false)));
        }
        Assert.Throws<InvalidDataException>(() => band.CheckBasis(cell, 26, (true, false)));
        var raw = new NanoSpectrumSample(573, .5, .5, 0);
        var review = new NanoOrderReview(21, 23, 25, raw, raw, raw, 0, .01);
        Assert.True(review.Consistent);
        Assert.False((review with { SPowerChange = Math.BitIncrement(.01) }).Consistent);
    }

    [Fact]
    public void OutOfRangeInvalidBandsAndExcessiveBasesAreRejected()
    {
        foreach (var band in new NanoPrecisionBand[]
        {
            new(449, 451), new(720, 751), new(555, 550), new(550, 551, 0), new(573, 574, .3), new(550, 551, .01),
            new(555.0001, 555.0001), new(550, 550, double.NaN), new(555, 555, .25, 2), new(555, 555, .25, 26)
        })
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(Plate with { Precision = band }));
        var pillar = NanoScene.Example with { Precision = new(574, 574, .25, 13), IncidenceDegrees = 30, AzimuthDegrees = 45 };
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(pillar));
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(pillar with
        { AzimuthDegrees = 90, Precision = new(570, 574, 1, 19) }));
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(pillar with
        { AzimuthDegrees = 90, Precision = new(573, 574, 1, 15) { CircularNormals = true } }));
    }

    [Theory]
    [InlineData(NanoSolver.Fdtd)]
    [InlineData(NanoSolver.Rcwa)]
    public void CancellationCannotPublishAPartialBand(NanoSolver solver)
    {
        using var source = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() =>
            NanoSpectrumSolver.Calculate(Plate, solver, progress: new Stop(source), cancellation: source.Token));
    }

    private sealed class Stop(CancellationTokenSource source) : IProgress<NanoProgress>
    {
        public void Report(NanoProgress value) => source.Cancel();
    }
}

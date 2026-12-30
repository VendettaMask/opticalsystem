using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoBlochTests
{
    private static NanoScene Plate => NanoScene.Example with
    {
        Structures = [],
        Solver = NanoSolver.Fdtd,
        AutoMesh = false,
        BlochBand = new(599, 601),
        IncidenceDegrees = 30,
        AzimuthDegrees = 37,
        MeshStep = 10,
        TimeWindowFs = 100,
        SubpixelInterfaces = true
    };

    [Fact]
    public void RefinementBudgetCountsMirrorRowsAndRetainsAnIndependentCoarseCell()
    {
        var scene = NanoScene.Example with
        {
            IncidenceDegrees = 30,
            AzimuthDegrees = 90,
            Solver = NanoSolver.Fdtd,
            BlochBand = new(573, 574),
            AutoMesh = false,
            MeshStep = 1000d / 120,
            TimeWindowFs = 527.03,
            CheckMesh = true,
            SubpixelInterfaces = true
        };
        var (fine, coarse) = NanoFdtd.PlanPair(new NanoUnitCell(scene));
        Assert.Equal(36, fine.Nx);
        Assert.Equal(36, fine.Ny);
        Assert.Equal(18, coarse!.Nx);
        Assert.Equal(scene.MeshStep, fine.Mesh.Step);
        Assert.Equal(2 * scene.MeshStep, fine.Mesh.CoarseStep);
        foreach (double spacing in new[] { Math.BitDecrement(scene.MeshStep), Math.BitIncrement(scene.MeshStep) })
            Assert.Equal(fine.Mesh, NanoSpectrumSolver.PlanMesh(scene with { MeshStep = spacing }));
        // 8.33 nm actually needs an extra row, removing the mirror reduction.
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(scene with { MeshStep = 8.33 }));
        // Rotating the plane of incidence breaks the X mirror sector.
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(scene with { AzimuthDegrees = 45 }));
        // A manually requested 10 nm grid cannot be halved on this cell.
        // Requesting 20 nm as the coarse input must give the same pair.
        var manual = NanoSpectrumSolver.PlanMesh(scene with { MeshStep = 10 });
        var refined = NanoSpectrumSolver.PlanMesh(scene with { MeshStep = 20 });
        Assert.Equal(10, manual.Step);
        Assert.Equal(20, manual.CoarseStep);
        Assert.Equal(manual.Step, refined.Step);
        Assert.Equal(manual.CoarseStep, refined.CoarseStep);
        Assert.Equal(manual.Steps, refined.Steps);
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(scene with { MeshStep = 5 }));
    }

    [Fact]
    public void HalvingTheTimeStepDoesNotShortenThePhysicalDecayWindow()
    {
        const int steps = 25510;
        int[] coarse = NanoFdtd.BlochCheckpoints(steps, true);
        int[] fine = NanoFdtd.BlochCheckpoints(steps * 2, true);
        Assert.Equal(12, fine.Length);
        for (int i = 0; i < fine.Length; i++)
            Assert.InRange(fine[i] - 2 * coarse[i], 0, 1);
        // The 4.5x reading alone did not settle the 573 nm s field.
        Assert.Contains(229590, fine);
        Assert.Contains(255100, fine);
        Assert.Equal(306120, fine[^1]);
        Assert.Equal(6 * 51021, NanoFdtd.BlochCheckpoints(51021, true)[^1]);
        Assert.Equal([38265, 51020], NanoFdtd.BlochCheckpoints(51020, false));
    }

    [Fact]
    public void TwoGridReviewBoundsEachPolarizationBeforeAveraging()
    {
        var scene = Plate with
        {
            MeshStep = 20,
            CheckMesh = true,
            BlochBand = new(573, 573),
            Thickness = 197,
            SourceZ = 400,
            MonitorZ = 300,
            Margin = 80
        };
        var point = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        var review = Assert.IsType<NanoMeshReview>(point.MeshReview);
        Assert.True(review.TimeStable);
        var a = review.Fine.Polarized!;
        var b = review.Coarse.Polarized!;
        double p = Math.Max(Math.Abs(a.PT - b.PT), Math.Abs(a.PR - b.PR));
        double s = Math.Max(Math.Abs(a.ST - b.ST), Math.Abs(a.SR - b.SR));
        Assert.NotEqual(p, s);
        Assert.Equal(p, review.PPowerChange);
        Assert.Equal(s, review.SPowerChange);
        Assert.Equal(Math.Max(p, s), review.MaximumPowerChange);
        Assert.Equal(Math.Max(p, s) <= .01, point.Resolved);
    }

    [Fact]
    public void FixedAnglePerWavelengthMatchesBothAiryPolarizations()
    {
        var scene = Plate;
        var points = NanoSpectrumSolver.Calculate(scene);
        Assert.Equal([599, 600, 601], points.Select(p => p.Wavelength));
        foreach (var point in points)
        {
            Assert.True(point.Resolved);
            var review = Assert.IsType<NanoBlochReview>(point.BlochReview);
            Assert.Equal(review.RequestedSteps, review.P.Steps);
            Assert.Equal(review.RequestedSteps, review.S.Steps);
            var flux = Assert.IsType<NanoPolarizedFlux>(point.Polarized);
            Assert.Equal(flux.PT, review.P.MonitorT, 12);
            Assert.Equal(flux.PR, review.P.MonitorR, 12);
            Assert.Equal(flux.ST, review.S.MonitorT, 12);
            Assert.Equal(flux.SR, review.S.MonitorR, 12);
            double n = Math.Sqrt(NanoOpticalConstants.Permittivity(scene.BaseMaterial, point.Wavelength).Real);
            double ci = Math.Cos(Math.PI / 6), ct = Math.Sqrt(1 - .25 / (n * n));
            double phase = 2 * Math.PI * n * ct * scene.Thickness / point.Wavelength;
            double T(double a, double b)
            {
                double r = Math.Pow((a - b) / (a + b), 2);
                return 1 / (1 + 4 * r * Math.Pow(Math.Sin(phase) / (1 - r), 2));
            }
            Assert.InRange(Math.Abs(flux.PT - T(n * ci, ct)), 0, .002);
            Assert.InRange(Math.Abs(flux.ST - T(ci, n * ct)), 0, .002);
            Assert.Equal(1, flux.PT + flux.PR, 4);
            Assert.Equal(1, flux.ST + flux.SR, 4);
            Assert.Equal((flux.PT + flux.ST) / 2, point.DetectedTransmission, 12);
            Assert.Equal(30, Assert.Single(point.Orders).Direction.PolarDegrees, 10);
        }
    }

    [Fact]
    public void MixedTensorAtACircularWallIsStableAndRotationCovariant()
    {
        var scene = Plate with
        {
            BlochBand = new(574, 574),
            MeshStep = 20,
            Thickness = 100,
            SourceZ = 300,
            MonitorZ = 180,
            Structures = [NanoStructure.Pillars with { Radius = 32, Height = 80, Z = 40, PitchX = 100, PitchY = 120 }]
        };
        var rotated = scene with
        {
            AzimuthDegrees = scene.AzimuthDegrees + 90,
            Structures = [scene.Structures[0] with { PitchX = 120, PitchY = 100 }]
        };
        var a = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        var b = Assert.Single(NanoSpectrumSolver.Calculate(rotated));
        Assert.True(a.Resolved && b.Resolved);
        Assert.Equal(a.Polarized!.PT, b.Polarized!.PT, 8);
        Assert.Equal(a.Polarized.ST, b.Polarized.ST, 8);
        Assert.InRange(a.Transmission + a.Reflection, .995, 1.001);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MirroredHalfEdgesAndVerticesRecoverBothDiffractedOrders(bool forceComplex)
    {
        var scene = Plate with
        {
            BlochBand = new(550, 550),
            IncidenceDegrees = 0,
            MeshStep = 20,
            SourceZ = 300,
            MonitorZ = 180,
            Thickness = 100,
            Structures = [NanoStructure.Pillars with
            {
                Material = NanoMaterial.SiliconNitride, Radius = 42, PitchX = 600, PitchY = 120, Height = 100, Z = 50
            }]
        };
        var halfCell = new NanoUnitCell(scene) { ForceComplexFields = forceComplex };
        var point = Assert.Single(NanoFdtd.Scan(halfCell, null, default));
        Assert.True(point.Resolved);
        Assert.Equal([-1, 0, 1], point.Orders.Select(o => o.M));
        var left = point.Orders[0];
        var right = point.Orders[2];
        Assert.Equal(left.Transmission, right.Transmission, 11);
        Assert.Equal(left.Reflection, right.Reflection, 11);
        // Compare at exactly zero momentum using the same real current.
        // Also retain the original 1e-9 degree comparison, explicitly using
        // Meep's force-complex-fields? on the zero-momentum side.
        var rotated = scene with
        {
            IncidenceDegrees = forceComplex ? 1e-9 : 0,
            AzimuthDegrees = 0,
            Structures = [scene.Structures[0] with { PitchX = 120, PitchY = 600 }]
        };
        var fullCell = new NanoUnitCell(rotated) { UseXMirror = false };
        var full = Assert.Single(NanoFdtd.Scan(fullCell, null, default));
        Assert.True(full.Resolved);
        Assert.Equal(point.Polarized!.PT, full.Polarized!.ST, 8);
        Assert.Equal(point.Polarized.ST, full.Polarized.PT, 8);
        Assert.Equal(left.Transmission, full.Orders[0].Transmission, 8);
        Assert.Equal(right.Reflection, full.Orders[2].Reflection, 8);
        Assert.Equal(point.BlochReview!.P.MonitorT, full.BlochReview!.S.MonitorT, 8);
        Assert.Equal(point.BlochReview.S.MonitorT, full.BlochReview.P.MonitorT, 8);
        Assert.Equal(point.BlochReview.P.MonitorR, full.BlochReview.S.MonitorR, 8);
        Assert.Equal(point.BlochReview.S.MonitorR, full.BlochReview.P.MonitorR, 8);
    }

    [Fact]
    public void AShortResonanceRecordContinuesOnlyUntilEachPolarizationSettlesOrHitsItsLimit()
    {
        var scene = Plate with
        {
            AzimuthDegrees = 90,
            BlochBand = new(574, 574, AutoExtend: false),
            MeshStep = 20,
            Structures = [NanoStructure.Pillars with { Radius = 90 }]
        };
        var fixedPoint = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        Assert.False(fixedPoint.Resolved);
        var first = fixedPoint.BlochReview!;
        Assert.Equal(first.RequestedSteps, first.P.Steps);
        Assert.Equal(first.RequestedSteps, first.S.Steps);
        var longer = Assert.Single(NanoSpectrumSolver.Calculate(scene with { BlochBand = new(574, 574) }));
        var check = longer.BlochReview!;
        Assert.Equal(fixedPoint.Polarized!.PT, check.P.InitialT, 12);
        Assert.Equal(fixedPoint.Polarized.ST, check.S.InitialT, 12);
        Assert.Equal(fixedPoint.Polarized.PR, check.P.InitialR, 12);
        Assert.Equal(fixedPoint.Polarized.SR, check.S.InitialR, 12);
        Assert.True(check.P.Stable);
        Assert.InRange(check.P.Steps, first.RequestedSteps + 1, check.S.Steps - 1);
        Assert.InRange(check.P.FieldChange, 0, .005);
        Assert.InRange(check.P.PowerChange, 0, .01);
        Assert.Equal(6 * first.RequestedSteps, check.S.Steps);
        Assert.False(check.S.Stable);
        Assert.False(longer.Resolved);
    }

    // Read directly from Meep's structure.get_chi1inv on integer half-grid
    // coordinates. Reproduce with validation/rechecks/2026-12-20/micro-yee.
    [Theory]
    [InlineData(15, 90, 4.5, 0, 0, 0, 0.17070884520194798)]
    [InlineData(24, 90, 7.5, 0, 0, 0, 0.46984243019358535)]
    [InlineData(24, 90, 7, .5, 0, 1, 0.46984243019358535)]
    [InlineData(24, 90, 7, 1, .5, 2, 0.24798018824179183)]
    [InlineData(30, 95, 9.5, 0, 0, 0, 1.0)]
    [InlineData(30, 95, 9, 3, .5, 2, 0.28741932984149565)]
    [InlineData(30, 95, 0, 9, .5, 2, 0.17026233888755707)]
    [InlineData(30, 95, 9, 0, .5, 2, 0.17390305278668491)]
    [InlineData(30, 90, 0, 8.5, 59, 1, 0.17070884520194898)]
    [InlineData(30, 95, 9.5, 3, 30, 0, 0.9483771795554011)]
    public void PillarContactMatchesNativeYeeEdges(int n, int radius, double ix, double iy, double iz,
        int axis, double expected)
    {
        var cell = new NanoUnitCell(NanoScene.Example with
        {
            Structures = [NanoStructure.Pillars with { Radius = radius }]
        });
        double step = cell.X / n;
        var geometry = new NanoYeeGeometry(cell, new(step, step, step, step, 1));
        var fill = new double[4];
        double pillar = radius == 90 ? 5.8579272727022635 : 5.873289457514206;
        double silica = radius == 90 ? 2.1283731220017277 : 2.128932971602816;
        double projection = geometry.Average(ix, iy, iz, axis, fill, out _, out var centre);
        double a = fill[(int)NanoMaterial.Titania], b = fill[(int)NanoMaterial.Silica];
        double parallel = 1 / (1 + a * (pillar - 1) + b * (silica - 1));
        double normal = a / pillar + b / silica + (1 - a - b);
        Assert.Equal(expected, parallel + projection * (normal - parallel), 12);
        var repeated = new double[fill.Length];
        geometry.Average(ix - n, iy, iz, axis, repeated, out _, out var image);
        Assert.Equal(centre, image);
        for (int i = 0; i < fill.Length; i++) Assert.Equal(fill[i], repeated[i], 10);
    }

    // Native Meep 1.25, 574 nm, periodic cell. The second column crosses
    // the X seam, the silica block crosses Y. See micro-interfaces/seams.py.
    [Fact]
    public void PeriodicImagesKeepTheCorrectWallAndVertexCoupling()
    {
        var scene = NanoScene.Example with
        {
            Structures =
            [
                NanoStructure.Pillars with { Radius = 62 },
                NanoStructure.Pillars with { X = 133, Y = -53, Radius = 46 },
                NanoStructure.Pillars with
                {
                    Shape = NanoShape.Box, Material = NanoMaterial.Silica, X = -46, Y = 121, Width = 74, Length = 86
                }
            ]
        };
        var geometry = new NanoYeeGeometry(new NanoUnitCell(scene), new(10, 10, 10, 10, 1));
        var fill = new double[4];
        double Inverse(double x, double y, int axis, NanoMaterial material, double epsilon)
        {
            double projection = geometry.Average(x, y, 30, axis, fill, out double xy, out _);
            double f = fill[(int)material];
            double parallel = 1 / (1 + f * (epsilon - 1));
            double difference = 1 + f * (1 / epsilon - 1) - parallel;
            return axis == -1 ? xy * difference : parallel + projection * difference;
        }

        const double titania = 5.854919556808243, silica = 2.1282629695403115;
        Assert.Equal(0.6836728056780851, Inverse(-13.5, -9, 0, NanoMaterial.Titania, titania), 12);
        Assert.Equal(-0.13841989638153532, Inverse(-14, -9, -1, NanoMaterial.Titania, titania), 12);
        Assert.Equal(0.8409600243454874, Inverse(-8.5, -15, 0, NanoMaterial.Silica, silica), 12);
        Assert.Equal(0.8409600243454874, Inverse(-8.5, 15, 0, NanoMaterial.Silica, silica), 12);
    }

    [Fact]
    public void UndefinedSideNormalAtTheCylinderAxisUsesTheCentreMaterial()
    {
        var cell = new NanoUnitCell(NanoScene.Example with
        {
            Structures = [NanoStructure.Pillars with { Radius = 3 }]
        });
        var geometry = new NanoYeeGeometry(cell, new(10, 10, 10, 10, 1));
        var fill = new double[4];
        geometry.Average(0, 0, 30.5, 2, fill, out double xy, out var centre);
        Assert.Equal(NanoMaterial.Titania, centre);
        Assert.Equal(1, fill[(int)NanoMaterial.Titania]);
        Assert.Equal(0, xy);
    }

    [Fact]
    public void ContactSamplingKeepsThePhysicalBaseForRaisedAndEmbeddedSolids()
    {
        var pillar = NanoStructure.Pillars;
        NanoMaterial? Point(NanoStructure obj, double x, double y)
        {
            var cell = new NanoUnitCell(NanoScene.Example with { Structures = [obj] });
            var geometry = new NanoYeeGeometry(cell, new(10, 10, 10, 10, 1));
            geometry.Average(x, y, 0, 0, new double[4], out _, out var material);
            return material;
        }
        var pointGrid = new NanoYeeGeometry(new NanoUnitCell(NanoScene.Example), new(10, 10, 10, 10, 1));
        Assert.Equal(NanoMaterial.Titania, pointGrid.Point(9.4, 0, 0));
        // libctl tests abs(p.z - center.z) <= height/2 in micrometres.
        // The exact reference coordinates give -.3 - (-.45) > .15 by one ulp.
        Assert.Null(pointGrid.Point(9.6, 0, 0));
        Assert.Equal(NanoMaterial.Silica, pointGrid.Point(9.6, 0, -.5));
        Assert.Equal(NanoMaterial.Titania, Point(pillar, 8.5, 0));
        Assert.NotEqual(NanoMaterial.Titania, Point(pillar with { Z = 301 }, .5, 0));
        Assert.Equal(NanoMaterial.Titania, Point(pillar with { Z = -300 }, .5, 0));
        var ridge = pillar with { Shape = NanoShape.Box, Length = pillar.PitchY };
        Assert.Equal(NanoMaterial.Titania, Point(ridge, 9.5, -15));
        Assert.NotEqual(NanoMaterial.Titania, Point(ridge, 10.5, 0));
    }

    [Theory]
    [InlineData(550)]
    [InlineData(600)]
    public void SingleWavelengthKeepsDiffractedPowerAndSeparatesCutoffReview(int nm)
    {
        var scene = Plate with
        {
            Structures = [NanoStructure.Pillars with
            {
                Shape = NanoShape.Box, PitchX = 400, PitchY = 120, Width = 200, Length = 120,
                Z = 40, Height = 80, Material = NanoMaterial.SiliconNitride
            }],
            BlochBand = new(nm, nm),
            AzimuthDegrees = 0,
            Thickness = 100,
            SourceZ = 300,
            MonitorZ = 180,
            TimeWindowFs = 130,
            MeshStep = 20
        };
        var point = Assert.Single(NanoSpectrumSolver.Calculate(scene));
        Assert.Equal(nm != 600, point.Resolved);
        if (nm == 600)
        {
            Assert.NotNull(point.Cutoff);
            Assert.Same(point.OriginalSample().Orders, point.Orders);
            Assert.NotNull(point.OriginalSample().Polarized);
            Assert.Equal(point.Transmission, .5 * (point.Polarized!.PT + point.Polarized.ST), 12);
            Assert.Single(point.Orders);
            return;
        }
        Assert.Null(point.Cutoff);
        var modal = new NanoRcwa(new NanoUnitCell(scene), 15).Sample(nm);
        Assert.Equal([-1, 0], point.Orders.Select(o => o.M));
        foreach (var o in point.Orders)
        {
            var expected = Assert.Single(modal.Orders, other => other.M == o.M);
            Assert.InRange(Math.Abs(o.Transmission - expected.Transmission), 0, .003);
            Assert.InRange(Math.Abs(o.Reflection - expected.Reflection), 0, .003);
        }
    }

    [Fact]
    public async Task BandRoundTripsAndRejectsInvalidOrCancelledRuns()
    {
        string path = Path.GetTempFileName();
        try
        {
            await NanoSceneFile.SaveAsync(path, Plate);
            Assert.Equal(Plate.BlochBand, (await NanoSceneFile.LoadAsync(path)).BlochBand);
            var fixedBand = new NanoBlochBand(512, 514, AutoExtend: false);
            await NanoSceneFile.SaveAsync(path, Plate with { BlochBand = fixedBand });
            Assert.Equal(fixedBand, (await NanoSceneFile.LoadAsync(path)).BlochBand);
        }
        finally { File.Delete(path); }
        foreach (var band in new NanoBlochBand[] { new(449, 570), new(575, 574), new(750, 751) })
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(Plate with { BlochBand = band }));
        using var cts = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => NanoSpectrumSolver.Calculate(Plate, NanoSolver.Fdtd,
            progress: new Cancel(cts), cancellation: cts.Token));
    }

    private sealed class Cancel(CancellationTokenSource source) : IProgress<NanoProgress>
    {
        public void Report(NanoProgress value) => source.Cancel();
    }
}

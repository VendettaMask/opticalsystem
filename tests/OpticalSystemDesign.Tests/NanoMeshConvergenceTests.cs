using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoMeshConvergenceTests
{
    private static NanoScene Scene => NanoScene.Example with
    {
        Structures = [],
        Solver = NanoSolver.Fdtd,
        AutoMesh = false,
        MeshStep = 20,
        TimeWindowFs = 100,
        CheckMesh = true,
        SubpixelInterfaces = true,
        Thickness = 197,
        SourceZ = 400,
        MonitorZ = 300,
        Margin = 80
    };

    private sealed class Capture : IProgress<NanoProgress>
    {
        internal List<NanoProgress> Updates { get; } = [];
        public void Report(NanoProgress value) => Updates.Add(value);
    }

    [Fact]
    public void TwoGridProgressIsMonotonicAndUnverifiedPulsesStayAccessible()
    {
        var progress = new Capture();
        var plate = Scene with { IncidenceDegrees = 35, AzimuthDegrees = 20 };
        var data = NanoSpectrumSolver.Calculate(plate, NanoSolver.Fdtd, progress: progress);
        Assert.All(progress.Updates, p => Assert.Equal(progress.Updates[^1].Total, p.Total));
        Assert.True(progress.Updates.Zip(progress.Updates.Skip(1)).All(x => x.First.Completed <= x.Second.Completed));
        Assert.Equal(progress.Updates[^1].Total, progress.Updates[^1].Completed);
        Assert.All(data, s => Assert.NotNull(s.MeshReview));
        var single = plate with { CheckMesh = false, MeshStep = 10 };
        var independent = NanoSpectrumSolver.Calculate(single);
        Assert.Equal(independent, data.Select(s => s.OriginalSample()).ToArray());
    }

    [Theory]
    [InlineData(NanoShape.Box)]
    [InlineData(NanoShape.Cylinder)]
    public void AreaIsConservedOnEveryStaggeredGridAcrossBothPeriodicSeams(NanoShape shape)
    {
        var body = NanoStructure.Pillars with
        {
            Shape = shape,
            Material = NanoMaterial.SiliconNitride,
            Radius = 41,
            Width = 77,
            Length = 56,
            PitchX = 140,
            PitchY = 120,
            Height = 133,
            Z = 66.5
        };
        var anchor = body with { Z = 170, Height = 20 };
        var cell = new NanoUnitCell(Scene with { Structures = [anchor, body with { X = 68, Y = 57 }] });
        var fill = new double[4];
        for (int axis = 0; axis < 3; axis++)
        {
            double area = 0;
            for (int i = 0; i < 7; i++)
                for (int j = 0; j < 6; j++)
                {
                    double x = 20 * i - 70 + (axis == 0 ? 10 : 0);
                    double y = 20 * j - 60 + (axis == 1 ? 10 : 0);
                    double projection = NanoHistoricalGrid.FillEdge(cell, x, y, 60, 20, 20, 20, axis, fill);
                    Assert.InRange(projection, 0, 1);
                    Assert.InRange(fill.Sum(), 0, 1);
                    area += 400 * fill[(int)body.Material];
                }
            Assert.Equal(shape == NanoShape.Box ? 77 * 56 : Math.PI * 41 * 41, area, 7);
        }
        NanoHistoricalGrid.FillEdge(cell, 68, 57, 0, 20, 20, 20, 2, fill);
        Assert.Equal(.5, fill[(int)body.Material], 12);
        Assert.Equal(.5, fill[(int)NanoMaterial.Silica], 12);
    }

    [Fact]
    public void APartiallyEmbeddedRidgeReplacesOnlyTheSubstrateItOccupies()
    {
        var cell = new NanoUnitCell(Scene with
        {
            Structures = [NanoStructure.Pillars with { Material = NanoMaterial.Silicon, Height = 50, Z = 20 }]
        });
        var fill = new double[4];
        double normal = NanoHistoricalGrid.FillEdge(cell, 0, 0, 0, 20, 20, 20, 2, fill);
        Assert.Equal(1, normal);
        Assert.Equal(.75, fill[(int)NanoMaterial.Silicon], 12);
        Assert.Equal(.25, fill[(int)NanoMaterial.Silica], 12);
    }

    [Fact]
    public void ThinFilmMatchesAiryAtItsPhysicalThicknessAndPreservesTheOriginalPulse()
    {
        var plate = Scene with { Thickness = 307 };
        var samples = NanoSpectrumSolver.Calculate(plate);
        var plain = NanoSpectrumSolver.Calculate(plate with { CheckMesh = false, SubpixelInterfaces = false });
        var reference = new NanoRcwa(new NanoUnitCell(plate), 1);
        double oldError = 0, newError = 0;
        foreach (int nm in new[] { 450, 500, 550, 600, 650, 700, 750 })
        {
            var sample = samples[nm - 450];
            var check = Assert.IsType<NanoMeshReview>(sample.MeshReview);
            Assert.Equal(20, check.CoarseStepNm);
            Assert.Equal(10, check.FineStepNm);
            Assert.Same(check.Fine, sample.OriginalSample());
            Assert.Equal(check.Fine.Transmission, sample.Transmission);
            var expected = reference.Sample(nm);
            oldError += Math.Abs(plain[nm - 450].Transmission - expected.Transmission);
            newError += Math.Abs(check.Coarse.Transmission - expected.Transmission);
            Assert.InRange(Math.Abs(sample.Transmission - expected.Transmission), 0, .003);
            Assert.True(sample.Resolved);
        }
        Assert.True(newError < oldError / 2);
    }

    [Fact]
    public void TwoRealGridsExcludeTheUnstablePointAndRetainDetectorData()
    {
        var box = NanoStructure.Pillars with
        {
            Shape = NanoShape.Box,
            Material = NanoMaterial.Silica,
            Width = 77,
            Length = 56,
            PitchX = 140,
            PitchY = 120,
            Height = 133,
            Z = 66.5
        };
        var scene = Scene with { Structures = [box] };
        var baseline = NanoSpectrumSolver.Calculate(scene with { SubpixelInterfaces = false });
        var improved = NanoSpectrumSolver.Calculate(scene);
        var mismatch = baseline[0];
        Assert.False(mismatch.Resolved);
        Assert.True(mismatch.MeshReview!.TimeStable);
        Assert.True(mismatch.MeshReview.MaximumPowerChange > .01);
        Assert.NotEmpty(mismatch.OriginalSample().Orders);
        Assert.True(improved[0].Resolved);
        Assert.True(improved[0].MeshReview!.MaximumPowerChange < .01);
        var reference = new NanoRcwa(new NanoUnitCell(scene), 5).Sample(450);
        Assert.InRange(Math.Abs(improved[0].Transmission - reference.Transmission), 0, .003);
        var narrow = improved[0].WithDetectors(scene with { TransmittedDetector = new(40, 50, 1) });
        Assert.Equal(0, narrow.DetectedTransmission);
        Assert.Equal(0, narrow.MeshReview!.Coarse.DetectedTransmission);
        Assert.Equal(0, narrow.OriginalSample().DetectedTransmission);
        Assert.NotNull(narrow.MeshReview);
        Assert.Null(narrow.OriginalSample().MeshReview);
        Assert.Equal(improved[0].MeshReview!.MaximumPowerChange, narrow.MeshReview.MaximumPowerChange);
    }

    [Fact]
    public void OppositeChangesCannotCancelBetweenOrdersOrPolarizations()
    {
        var coarse = new NanoFdtd.PolarizedPower();
        var fine = new NanoFdtd.PolarizedPower();
        coarse.Passes.Add(new() { [(0, 0)] = [(.5, .5)] });
        fine.Passes.Add(new() { [(0, 0)] = [(.5, .5)] });
        coarse.Passes.Add(new() { [(0, 0)] = [(.5, .3)], [(1, 0)] = [(.1, 0)], [(-1, 0)] = [(.1, 0)] });
        fine.Passes.Add(new() { [(0, 0)] = [(.486, .3)], [(1, 0)] = [(.107, 0)], [(-1, 0)] = [(.107, 0)] });
        Assert.Equal(.014, coarse.Change(fine, 0), 12);
        var pulse = new NanoSpectrumSample(500, .7, .3, 0);
        var check = new NanoMeshReview(20, 10, pulse, pulse, .001, false);
        Assert.True(check.Consistent);
        Assert.False((check with { NearCutoff = true }).Consistent);
        Assert.False((check with { Coarse = pulse with { Resolved = false } }).Consistent);
    }

    [Fact]
    public async Task MeshChoiceRoundTripsAndNeverComparesTheSameGridTwice()
    {
        var auto = NanoScene.Example with { CheckMesh = true, SubpixelInterfaces = true };
        var plan = NanoSpectrumSolver.PlanMesh(auto);
        Assert.Equal(10, plan.Step);
        Assert.Equal(20, plan.CoarseStep);
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(auto with { MeshStep = 10 }));
        using var files = new CameraSensorFileTests.TemporaryFiles();
        string path = files.Path("mesh.micro.json");
        await NanoSceneFile.SaveAsync(path, auto);
        var loaded = await NanoSceneFile.LoadAsync(path);
        Assert.True(loaded.CheckMesh && loaded.SubpixelInterfaces);
        Assert.Equal(plan, NanoSpectrumSolver.PlanMesh(loaded));
        var rcwa = NanoSpectrumSolver.Calculate(Scene, NanoSolver.Rcwa);
        Assert.All(rcwa, sample => Assert.Null(sample.MeshReview));
    }
}

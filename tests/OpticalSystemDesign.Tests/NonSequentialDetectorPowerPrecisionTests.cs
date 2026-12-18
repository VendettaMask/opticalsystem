using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialDetectorPowerPrecisionTests
{
    private const int FaintRays = 4096;
    private static readonly double FaintPower = Math.ScaleB(1.0, -55);
    private static readonly double Expected = 1 + FaintRays * FaintPower;

    private static NonSequentialObjectDefinition Detector(DetectorRectangleParameters parameters) =>
        NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with { Parameters = parameters };

    [Fact]
    public void OnlyAnExactHalfwayPixelRetainsItsEquallyNearRunningSum()
    {
        var detector = Detector(new(2, 2, 1, 1));
        var accumulator = new NonSequentialDetectorAccumulator(detector);
        var initial = Math.BitIncrement(1.0);
        var quarter = (initial - 1) / 4;
        void Add(double power) => accumulator.Add(new(0, 0, 0), new(0, 0, 1), 1, power);
        Add(initial);
        Add(quarter);
        Add(quarter);
        var halfway = accumulator.ToFrame();
        Assert.Equal(initial, halfway.PowerByWavelength[1][0]);
        Assert.Equal(initial, halfway.AngularPowerByWavelength![1][0]);
        Add(quarter);
        var above = accumulator.ToFrame();
        Assert.Equal(Math.BitIncrement(initial), above.PowerByWavelength[1][0]);
        Assert.Equal(Math.BitIncrement(initial), above.AngularPowerByWavelength![1][0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConcentratedSourcePowerAgreesWithLedgerAndStreamedReplay(bool unequal)
    {
        const int rays = 100_000;
        static NonSequentialObjectDefinition Source(double power, int count) =>
            NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {
                Parameters = new SourceRayParameters(PowerWatts: power, AnalysisRayCount: count)
            };
        var detector = Detector(new(2, 2, 1, 1)) with { LocalCoordinateSystem = new(new(0, 0, 2)) };
        var scene = new NonSequentialDocument("power", [new("green", 550, 1, true)],
            unequal ? [Source(1, 1), Source(FaintPower * rays, rays), detector] : [Source(1, rays), detector],
            traceSettings: new(MaximumTotalSourceRays: rays + 1));
        var collector = new NonSequentialDetectorCollector(scene);
        var trace = new NonSequentialDocumentTracer().Trace(scene, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly), collector);
        var expected = unequal ? 1 + FaintPower * rays : 1;
        Assert.Equal(expected, trace.EnergyBalance.DetectorPowerWatts);
        var replay = Assert.Single(collector.Snapshot());
        Assert.Equal(expected, replay.MomentsByWavelength![1].PowerWatts);
        foreach (var frame in new[] { Assert.Single(trace.Detectors), replay })
        {
            Assert.Equal(expected, frame.TotalPowerWatts);
            Assert.Equal(expected, Assert.Single(frame.PowerByWavelength[1]));
            Assert.Equal(expected, Assert.Single(frame.AngularPowerByWavelength![1]));
            Assert.Equal(unequal ? rays + 1L : rays, Assert.Single(frame.HitCountByWavelength![1]));
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(1024, true)]
    public void InterpolationPreservesFaintSamplesAndPreviousSnapshots(int size, bool sparse)
    {
        var detector = Detector(new(2, 2, size, size)
        {
            UsePixelInterpolation = true,
            RecordColor = true,
            SpectralRecording = new(2, 500, 700)
        });
        var scene = new NonSequentialDocument("interpolation", [new("green", 550, 1, true), new("red", 650, 1, false)],
            [detector], traceSettings: new(UsePolarization: true));
        var storage = new NonSequentialStokesStorage(scene);
        Assert.Equal(sparse, storage.SparseScalar);
        var accumulator = new NonSequentialDetectorAccumulator(detector, collectMoments: true, stokesStorage: storage);
        void Add(double power) => accumulator.Add(new(0, 0, 0), new(0, 0, 1), 1, power, wavelengthNanometers: 550);
        Add(1);
        var first = accumulator.ToFrame();
        for (var index = 0; index < FaintRays; index++) Add(FaintPower);
        var final = accumulator.ToFrame();
        var lower = (size / 2 - 1) * (size + 1);
        var upper = lower + size + 1;
        foreach (var (frame, expected, hits) in new[] { (first, 1.0, 1L), (final, Expected, FaintRays + 1L) })
        {
            Assert.Equal(expected, frame.TotalPowerWatts);
            Assert.Equal(expected, frame.MomentsByWavelength![1].PowerWatts);
            Assert.Equal(expected, frame.SpectralPowerWatts![0]);
            Assert.Equal(0, frame.SpectralPowerWatts[1]);
            foreach (var pixel in new[] { lower, lower + 1, lower + size, upper })
                Assert.Equal(expected / 4, frame.PowerByWavelength[1][pixel]);
            Assert.Equal(hits, frame.HitCountByWavelength![1][lower]);
            Assert.Equal(0, frame.HitCountByWavelength[1][upper]);
            Assert.Equal(expected, frame.AngularPowerByWavelength![1][upper]);
            Assert.Equal(hits, frame.AngularHitCountByWavelength![1][upper]);
        }
    }

    [Fact]
    public void PolarPowerSplitsAcrossAzimuthsAndExcludesOutOfCapRays()
    {
        const int radial = 61, azimuths = 16;
        var detector = Detector(new(20, 20, radial, azimuths, FrontOnly: false) { Polar = new(60, 10) });
        var accumulator = new NonSequentialDetectorAccumulator(detector);
        accumulator.Add(new(0, 0, 0), new(0, 0, -1), 1, 8);
        accumulator.Add(new(0, 0, 0), new(0, 0, 1), 1, 1);
        var first = accumulator.ToFrame();
        for (var index = 0; index < FaintRays; index++)
            accumulator.Add(new(0, 0, 0), new(0, 0, 1), 1, FaintPower);
        var final = accumulator.ToFrame();
        Assert.Equal(1, first.TotalPowerWatts);
        Assert.Equal(1, first.AngularHitCountByWavelength![1].Sum());
        Assert.Equal(Expected, final.TotalPowerWatts);
        Assert.Equal(FaintRays + 1L, final.HitCountByWavelength![1].Sum());
        for (var azimuth = 0; azimuth < azimuths; azimuth++)
        {
            Assert.Equal(Expected / azimuths, final.PowerByWavelength[1][azimuth * radial]);
            Assert.Equal(Expected / azimuths, final.AngularPowerByWavelength![1][azimuth * radial]);
        }
    }
}

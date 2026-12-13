using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialPointConeSamplingTests
{
    private static NonSequentialDocumentTraceResult Trace(int wavelengthNumber, double degrees, bool sobol)
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourcePoint) with
        {
            Parameters = new SourcePointParameters(1, wavelengthNumber, degrees, 8, 8)
            {
                Physics = new() { UseSobolSampling = sobol }
            }
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new(new(0, 0, 5)),
            Parameters = new DetectorRectangleParameters(12, 12, 100, 100, FrontOnly: false, Absorb: true)
        };
        var doc = new NonSequentialDocument("Cone", [new("green", 550, 1, true)], [source, detector]);
        return new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 10)]
    [InlineData(0, 30)]
    [InlineData(1, 30)]
    public void PointConeReservesTheWavelengthDimensionAndUsesTheChordAzimuth(int wave, double degrees)
    {
        var trace = Trace(wave, degrees, true);
        (double U, double V)[] expected =
        [
            (.5, .5), (.25, .75), (.75, .25), (.375, .625),
            (.875, .125), (.125, .375), (.625, .875), (.3125, .3125)
        ];
        Assert.Equal(expected.Length, trace.TotalBranchCount);
        Assert.Equal(1, Assert.Single(trace.Detectors).TotalPowerWatts, 14);
        for (int j = 0; j < expected.Length; j++)
        {
            var hit = Assert.Single(trace.Branches[j].Segments);
            var (u, v) = expected[j];
            var radius = 5 * Math.Tan(Math.Acos(1 - u * (1 - Math.Cos(degrees * Math.PI / 180))));
            Assert.Equal(radius * Math.Cos(2 * Math.PI * v), hit.End.X, 12);
            Assert.Equal(radius * Math.Sin(2 * Math.PI * v), hit.End.Y, 12);
            Assert.Equal(.125, hit.Intensity);
        }
    }

    [Fact]
    public void NonSobolPointConeRetainsItsOriginalRandomDrawOrder()
    {
        var hit = Assert.Single(Trace(1, 30, false).Branches[0].Segments);
        var random = new Random(1);
        var radius = 5 * Math.Tan(Math.Acos(1 - random.NextDouble() * (1 - Math.Cos(Math.PI / 6))));
        var phi = 2 * Math.PI * random.NextDouble();
        Assert.Equal(radius * Math.Cos(phi), hit.End.X, 12);
        Assert.Equal(radius * Math.Sin(phi), hit.End.Y, 12);
    }
}

using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class PhotometricPrecisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WeakMeridianKeepsTheOppositeLobeAtEitherAzimuthEndpoint(bool reversed)
    {
        var grid = new PhotometricAngularQuantiles([-1, 1], [-.6, -.3, 0, .3, .6],
            reversed ? [0, 0, 0, 1, 0, 0, 1e-20, 0, 0, 0] : [0, 1e-20, 0, 0, 0, 0, 0, 0, 1, 0], 1);
        var u = reversed ? 1 - 1e-9 : 1e-9;
        var weight = Math.Pow(Math.Tan(Math.PI * Math.Min(u, 1 - u) / 2), 2);
        var fractionBelowHorizon = 1e-20 / (1e-20 + weight);
        Assert.True(grid.Direction(u, .999 * fractionBelowHorizon).Y < 0);
        Assert.True(grid.Direction(u, 1.001 * fractionBelowHorizon).Y > 0);
        Assert.True(grid.Direction(reversed ? 1 : 0, .5).Y < 0);
    }

    [Theory]
    [InlineData(180)]
    [InlineData(1e-7)]
    [InlineData(1e-14)]
    public void TypeCInverseMatchesUniformSolidAngleAtNormalAndExtremeScales(double limit)
    {
        foreach (var intensity in new[] { 1.0, 1e308, 1e-318 })
        {
            var table = FormattableString.Invariant($"TILT=NONE\n1 1 1 2 1 1 1 0 0 0 1 1 0\n0 {limit:R}\n0\n{intensity:R} {intensity:R}");
            var source = new PhotometricSourceDistribution(table);
            for (int i = 0; i < 128; i++)
            {
                var u = (i + .5) / 128;
                var ray = source.Next(new Coordinates(.5, u, .25, 0));
                var polar = Math.Atan2(Math.Sqrt(ray.X * ray.X + ray.Y * ray.Y), ray.Z);
                var ratio = Math.Sin(polar / 2) / Math.Sin(limit * Math.PI / 360);
                Assert.InRange(Math.Abs(ratio * ratio - u), 0, 2e-15);
                Assert.Equal(1, ray.Length, 14);
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1e308)]
    [InlineData(1e-318)]
    public void TypeCLinearIntensityObeysIntegratedCellMassAndSkipsBlackBand(double intensity)
    {
        var table = FormattableString.Invariant($"TILT=NONE\n1 1 1 4 1 1 1 0 0 0 1 1 0\n0 60 120 180\n0\n{intensity:R} 0 0 {intensity:R}");
        var source = new PhotometricSourceDistribution(table);
        var angle = Math.PI / 3;
        var halfMass = 1 - Math.Sin(angle) / angle;
        for (int i = 0; i < 128; i++)
        {
            var u = (i + .5) / 128;
            var left = source.Next(new Coordinates(.499, u, .25, 0));
            var right = source.Next(new Coordinates(.501, 1 - u, .25, 0));
            Assert.InRange(left.Z, .5, 1);
            Assert.InRange(right.Z, -1, -.5);
            Assert.Equal(left.Z, -right.Z, 13);
            var theta = Math.Acos(left.Z);
            var mass = 1 - left.Z + (theta * left.Z - Math.Sin(theta)) / angle;
            Assert.InRange(Math.Abs(mass / halfMass - u), 0, 5e-15);
        }
    }

    private sealed class Coordinates(params double[] values) : Random
    {
        private int _index;
        public override double NextDouble() => values[_index++];
    }
}

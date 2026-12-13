using System.Globalization;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class PhotometricQuantileTests
{
    private static PhotometricSourceDistribution Table(double[] h, double[] v, Func<double, double, double> intensity)
    {
        static string Format(IEnumerable<double> data) =>
            string.Join(" ", data.Select(n => n.ToString("R", CultureInfo.InvariantCulture)));
        var rows = h.SelectMany(x => v.Select(y => intensity(x, y)));
        return new($"IESNA:LM-63-1995\nTILT=NONE\n1 1 1 {v.Length} {h.Length} 3 1 0 0 0\n1 1 0\n"
            + $"{Format(v)}\n{Format(h)}\n{Format(rows)}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UniformSolidAngleWeightedDensityHasKnownSobolAngles(bool reflected)
    {
        // A secant intensity cancels the type-A elevation Jacobian at every
        // node. Its cumulative law is linear, including irregular knot spacing.
        var source = Table(reflected ? [0, 10, 90] : [-90, -52, 4, 90], [-40, -5, 1, 24, 40],
            (_, elevation) => 1 / Math.Cos(elevation * Math.PI / 180));
        var rng = new NonSequentialSobolSource(1);
        (double H, double V)[] expected = [(0, 0), (-45, 20), (45, -20), (-22.5, 10), (67.5, -30)];
        for (int i = 0; i < expected.Length; i++)
        {
            rng.BeginRay(i);
            if (i % 2 != 0) _ = rng.NextDouble(); // explicit wavelength draw
            var ray = source.Next(rng);
            Assert.Equal(1, ray.Length, 13);
            Assert.Equal(expected[i].H, Math.Atan2(ray.X, ray.Z) * 180 / Math.PI, 10);
            Assert.Equal(expected[i].V, Math.Asin(ray.Y) * 180 / Math.PI, 10);
        }
    }

    [Fact]
    public void SharpDarkBandsReceiveNoRaysAndMassOrderIsMonotone()
    {
        double[] knots = [-90, -30, -20, -10, 0, 10, 20, 30, 90];
        var density = knots.SelectMany(x => knots.Select(y =>
            Math.Abs(x) == 20 && Math.Abs(y) == 20 ? 1.0 : 0.0)).ToArray();
        var axis = knots.Select(d => d * Math.PI / 180).ToArray();
        var grid = new PhotometricAngularQuantiles(axis, axis, density, 1);
        double previousH = -90, previousV = -90;
        for (int i = 0; i <= 4096; i++)
        {
            var ray = grid.Direction(i / 4096d, i / 4096d);
            var h = Math.Atan2(ray.X, ray.Z) * 180 / Math.PI;
            var v = Math.Asin(ray.Y) * 180 / Math.PI;
            Assert.InRange(Math.Abs(h), 10 - 1e-12, 30 + 1e-12);
            Assert.InRange(Math.Abs(v), 10 - 1e-12, 30 + 1e-12);
            Assert.True(h >= previousH && v >= previousV);
            previousH = h;
            previousV = v;
        }
    }

    [Fact]
    public void DarkAxisAtExactlyHalfDrawUsesTheLitConditionalLimitAtAnyIntensityScale()
    {
        // u=.5 folds to the dark h=0 column. Only the adjacent lit meridian
        // has a defined median, at +20 degrees, far from the first interval.
        foreach (var intensity in new[] { 1.0, 1e-280, 1e-318 })
        {
            var source = Table([0, 45, 90], [-90, -20, 10, 20, 30, 90],
                (h, v) => h == 45 && v == 20 ? intensity : 0);
            var rng = new NonSequentialSobolSource(1);
            rng.BeginRay(0);
            var ray = source.Next(rng);
            Assert.Equal(0, ray.X, 12);
            Assert.Equal(20, Math.Asin(ray.Y) * 180 / Math.PI, 10);
        }
    }

    [Fact]
    public void ConditionalElevationPreservesRelativeMeridianPower()
    {
        // At azimuth zero, a 1:3 mixture of two disjoint elevation
        // lobes puts exactly one quarter of the mass below the horizon.
        double[] v = [-.6, -.3, 0, .3, .6];
        var grid = new PhotometricAngularQuantiles([-1, 1], v, [0, 1, 0, 0, 0, 0, 0, 0, 3, 0], 3);
        var below = grid.Direction(.5, .249);
        var above = grid.Direction(.5, .251);
        Assert.True(below.Y < 0 && above.Y > 0);
        Assert.Equal(0, below.X, 12);
    }
}

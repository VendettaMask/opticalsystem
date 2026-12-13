using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialTabularProjectionTests
{
    private static ZemaxBsdfDistribution Grid()
    {
        var points = (from incidence in new[] { 0d, 60d }
                      from azimuth in new[] { 0d, 90d, 180d, 270d, 360d }
                      from knot in new[] { (0d, 1d), (60d, 2d), (90d, 3d) }
                      select new MeasuredBsdfPoint(BsdfSide.Front, 550, incidence, knot.Item1, azimuth, knot.Item2, 0)).ToArray();
        return new(points, BsdfCoordinates.IncidentPlane, new(false, 1, 1,
            [new(BsdfSide.Front, 0, 0, .4), new(BsdfSide.Front, 60, 0, .8)]));
    }

    private static Vector3D Direction(double cosine) => new(Math.Sqrt(1 - cosine * cosine), 0, cosine);

    [Fact]
    public void OrdinarySamplingUsesProjectedKnotsWithoutChangingTheAbsoluteTable()
    {
        var context = new BsdfContext(Direction(1), Direction(1), 550);
        var grid = Grid();
        var test = Direction(.75);
        var before = grid.Evaluate(context, test);
        var mirror = new ZemaxBsdfDistribution.MirrorReflection(grid, context);
        Assert.Equal(.4, mirror.Energy, 14);
        // At normal incidence the projected knots are (mu, F*mu) = (0,0), (.5,1), (1,1).
        // The solid-angle normalization is 2 pi * (1/4 + 1/2).
        Assert.Equal(1 / (1.5 * Math.PI), mirror.Pdf(test), 11);
        Assert.Equal(.5 / (1.5 * Math.PI), mirror.Pdf(Direction(.25)), 11);
        Assert.Equal(0, mirror.Pdf(Direction(-.25)));
        Assert.Equal(before, grid.Evaluate(context, test));
        Assert.Equal(2, grid.TargetReflection(context, test));
        Assert.NotEqual(before * .75 / .4, mirror.Pdf(test));

        var random = new Random(3309);
        const int count = 16000;
        var below = 0;
        double sum = 0;
        for (var i = 0; i < count; i++)
        {
            var sample = mirror.Sample(random.NextDouble(), random.NextDouble(), random);
            if (sample.Direction.Z < .5) below++;
            sum += sample.Direction.Z;
            Assert.Equal(mirror.Energy, sample.Value * sample.Direction.Z / sample.Pdf, 12);
        }
        Assert.InRange(Math.Abs((double)below / count - 1d / 3), 0, .016);
        Assert.InRange(Math.Abs(sum / count - 11d / 18), 0, .01);
    }

    [Theory]
    [InlineData(.5, .8)]
    [InlineData(.75, .6)]
    public void BothSamplingMethodsClipAtTheRealSurfaceHorizon(double cosine, double expectedTis)
    {
        var context = new BsdfContext(Direction(cosine), Direction(1), 550);
        var mirror = new ZemaxBsdfDistribution.MirrorReflection(Grid(), context);
        Assert.Equal(expectedTis, mirror.Energy, 13);
        double integral = 0;
        const int polar = 256, azimuth = 512;
        for (var j = 0; j < polar; j++)
        {
            var d = Direction((j + .5) / polar);
            for (var k = 0; k < azimuth; k++)
            {
                var (s, c) = Math.SinCos((k + .5) * 2 * Math.PI / azimuth);
                integral += mirror.Pdf(new(d.X * c, d.X * s, d.Z));
            }
        }
        Assert.InRange(Math.Abs(2 * Math.PI * integral / (polar * azimuth) - 1), 0, .001);
        var random = new Random(41787);
        for (int i = 0; i < 4096; i++)
        {
            var sample = mirror.Sample(random.NextDouble(), random.NextDouble(), i < 64 ? null : random);
            Assert.True(sample.Direction.Z > 0);
            Assert.Equal(mirror.Pdf(sample.Direction), sample.Pdf, 12);
            Assert.Equal(expectedTis, sample.Direction.Z * sample.Value / sample.Pdf, 12);
        }
    }
}

using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Tests;

public sealed class AngularImageSamplingTests
{
    [Fact]
    public void KernelConcentrationDoesNotDependOnExposure()
    {
        double[,] kernels = { { 0, 1, 0, 0 }, { 1, 1, 1, 1 }, { 0, .1, 0, 0 }, { .25, .25, .25, .25 } };
        var weights = ImageSimulationEngine.PsfConcentration(kernels, 2, 2);
        Assert.Equal(1, weights[0, 0]);
        Assert.Equal(.25, weights[0, 1]);
        Assert.Equal(weights[0, 0], weights[1, 0], 14);
        Assert.Equal(weights[0, 1], weights[1, 1], 14);
    }

    [Fact]
    public void SingleBinPsfPreservesSubpixelInterceptsInTheInterior()
    {
        var grid = new (double X, double Y)[13, 25];
        var signal = new double[13, 25];
        for (int y = 0; y < 13; y++)
            for (int x = 0; x < 25; x++)
            {
                grid[y, x] = ((x + .3) / 12 - 1, (y + .2) / 6 - 1);
                signal[y, x] = x + y * 2;
            }
        var result = ImageSimulationEngine.WarpImage(signal, grid, true, binWindow: 3,
            concentration: new double[,] { { 1 } });
        for (int y = 1; y < 11; y++)
            for (int x = 1; x < 23; x++)
                Assert.Equal(x + 2 * y + .7, result[y, x], 12);
    }

    [Fact]
    public void GeometricHaloRetainsSpillWithoutRescalingTheActiveField()
    {
        var source = new double[5, 7];
        source[2, 6] = 1;
        var psfs = new double[4, 9];
        for (int i = 0; i < 4; i++)
        {
            psfs[i, 4] = i / 3d;
            psfs[i, 5] = 1 - psfs[i, 4];
        }
        var normal = ImageSimulationEngine.ConvolveSampledPsfGrid(source, psfs, 2, 2, 3,
            angularRaster: true, fieldsAtEdges: true).Values;
        var extended = ImageSimulationEngine.ConvolveSampledPsfGrid(source, psfs, 2, 2, 3,
            angularRaster: true, fieldsAtEdges: true, includeHalo: true).Values;
        for (int r = 0; r < 5; r++)
            for (int c = 0; c < 7; c++)
                Assert.Equal(normal[r, c], extended[r + 1, c + 1], 14);
        Assert.Equal(1, extended.Cast<double>().Sum(), 14);
        Assert.Equal(1 - normal[2, 6], extended[3, 8], 14);
        Assert.True(extended[3, 8] > 0);

        var grid = new (double X, double Y)[5, 7];
        grid[2, 5] = (3.25 / 3, 0);
        var projected = ImageSimulationEngine.WarpImage(extended, grid, angular: true, binWindow: 3, hasHalo: true);
        Assert.Equal(.75 * normal[2, 6] + .25 * extended[3, 8], projected[2, 5], 13);
    }

    [Theory]
    [InlineData(13, 9)]
    [InlineData(32, 24)]
    public void MatchedAngularBinsRetainEveryIdentityCellAndLeaveTheChiefMapIntact(int width, int height)
    {
        var source = new double[height, width];
        var grid = new (double X, double Y)[height, width];
        for (int r = 0; r < height; r++)
            for (int c = 0; c < width; c++)
            {
                source[r, c] = 1 + r * width + c;
                grid[r, c] = (2d * c / (width - 1) - 1, 2d * r / (height - 1) - 1);
            }

        var original = grid.Cast<(double, double)>().ToArray();
        var image = ImageSimulationEngine.WarpImage(source, grid, angular: true, binWindow: 8);
        Assert.Equal(source.Cast<double>().ToArray(), image.Cast<double>().ToArray());
        Assert.Equal(original, grid.Cast<(double, double)>().ToArray());
    }

    [Fact]
    public void RegisteredAngularBinsDoNotWrapOrMixOppositeSidesOfTheDetector()
    {
        var grid = new (double X, double Y)[19, 33];
        var source = new double[19, 33];
        for (int r = 0; r < 19; r++)
        {
            source[r, 0] = 1000;
            source[r, 32] = 1;
            for (int c = 0; c < 33; c++)
                grid[r, c] = ((c - 16) * 1.01 / 16, (r - 9d) / 9);
        }
        var image = ImageSimulationEngine.WarpImage(source, grid, angular: true, binWindow: 8);
        for (int r = 1; r < 18; r++)
        {
            Assert.InRange(image[r, 32], double.Epsilon, 1);
            Assert.InRange(image[r, 0], 1, 1000);
            Assert.Equal(0, image[r, 16]);
            Assert.Equal(image[18 - r, 32], image[r, 32], 12);
        }
    }

    [Theory]
    [InlineData(1, 1, 0, 0)]
    [InlineData(4, 6, 0, 0)]
    [InlineData(4, 6, 3, 5)]
    [InlineData(19, 10, 8, 2)]
    public void IlluminationAndPsfUseTheSamePixelCentersAcrossTheWholeField(int width, int height, int x, int y)
    {
        const int guard = 2;
        var flat = new double[height, width];
        flat[y, x] = 1;
        ImageSimulationEngine.ApplyIlluminationGrid(flat, new double[,] { { 1, 0 }, { 0, 0 } }, 1, true);
        var source = new double[height + 2 * guard, width + 2 * guard];
        source[y + guard, x + guard] = 1;
        var samples = new double[4, 9];
        for (var i = 0; i < 4; i++) samples[i, 2 * i] = 1;
        var result = ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 2, 2, 3,
            guard, angularRaster: true, fieldsAtEdges: true);
        var expected = (1 - (x + .5) / width) * (1 - (y + .5) / height);
        Assert.Equal(expected, flat[y, x], 14);
        Assert.Equal(expected, result.Values[y + guard - 1, x + guard - 1], 14);
        Assert.Equal(1, result.Values.Cast<double>().Sum(), 14);
    }

    [Fact]
    public void FractionalChiefInterceptPreservesAnAffineIrradianceRamp()
    {
        var source = new double[9, 12];
        for (var row = 0; row < 9; row++)
            for (var col = 0; col < 12; col++)
                source[row, col] = 10 + 3 * col - row;
        foreach (var x in new[] { 2.012, 2.499999, 2.5, 2.500001, 8.75 })
            foreach (var y in new[] { 1.2, 3.25, 4.5, 6.875 })
                Assert.InRange(Math.Abs(Sample(source, x, y) - (10 + 3 * x - y)), 0, 1e-13);
    }

    [Fact]
    public void AnIsolatedPeakDoesNotRingOrJumpAtHalfAPixel()
    {
        var image = new double[5, 7];
        image[2, 3] = 1;
        for (int i = 0; i < 128; i++)
        {
            double u = i / 128d, sum = 0;
            for (var y = 0; y < 5; y++)
                for (var x = 0; x < 7; x++)
                {
                    var value = Sample(image, x + u, y - u);
                    Assert.InRange(value, 0d, 1d);
                    sum += value;
                }
            Assert.InRange(Math.Abs(sum - 1), 0, 1e-14);
        }
        Assert.Equal(.5, Sample(image, 3.5, 2));
        Assert.InRange(Math.Abs(Sample(image, 3.5 - 1e-8, 2) - Sample(image, 3.5 + 1e-8, 2)), 0, 4e-8);
    }

    [Fact]
    public void EveryOuterCellRetainsItsOwnValueAndCannotWrapToAnotherRow()
    {
        double[,] source = { { 1, 2, 3, 4 }, { 10, 20, 30, 40 }, { 100, 200, 300, 400 } };
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 4; col++)
                Assert.Equal(source[row, col], Sample(source, col, row));
            Assert.Equal(source[row, 0], Sample(source, -.499, row));
            Assert.Equal(source[row, 3], Sample(source, 3.499, row));
            Assert.Equal(0, Sample(source, -.501, row));
            Assert.Equal(0, Sample(source, 3.501, row));
        }
        Assert.Equal(4, Sample(source, 3, -.25));
        Assert.Equal(400, Sample(source, 3, 2.25));
        Assert.Equal(0, Sample(source, 3, 2.501));
        Assert.Equal(0, Sample(source, double.NaN, 1));
        Assert.Equal(1, Sample(new double[,] { { 1 } }, .25, -.25));
    }

    private static double Sample(double[,] grid, double x, double y) =>
        ImageSimulationEngine.SampleAngularIrradiance(grid, x, y);
}

using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Tests;

public sealed class AngularBoundaryFootprintTests
{
    [Fact]
    public void RgbPresetUsesDispersiveControlLinesWithoutRoundingExplicitWavelengths()
    {
        Assert.Equal(new[] { .606, .535, .4653 }, new ImageSimulationConfig().WavelengthsMicrometers);
        var custom = new ImageSimulationConfig { WavelengthsMicrometers = [.606, .535, .465] };
        Assert.Equal(.465, custom.WavelengthsMicrometers[2]);
    }

    [Theory]
    [InlineData(384, 224, 32)]
    [InlineData(512, 512, 64)]
    public void IsotropicPlaneCrossesAndRecoversWithoutReadingAnotherRow(int w, int h, int window)
    {
        var src = new double[h + 2, w + 2];
        int row = h / 3;
        for (int y = 0; y < h; y++)
        {
            src[y + 1, w] = 1;
            src[y + 1, w + 1] = .125;
            src[y + 1, 1] = 1000;
        }
        double Sample(double stretch)
        {
            var map = new (double X, double Y)[h, w];
            double scale = 1 + 2 * stretch / (w - 1);
            for (int r = 0; r < h; r++)
                for (int c = 0; c < w; c++)
                    map[r, c] = (scale * (2d * c / (w - 1) - 1), scale * (2d * r / (h - 1) - 1));
            var image = ImageSimulationEngine.WarpImage(src, map, true, window, true, new double[,] { { .125 } });
            return image[row, w - 2];
        }
        Assert.Equal(1, Sample(1.01), 11);
        Assert.Equal(.125, Sample(1.04), 11);
        Assert.Equal(1, Sample(1.10), 11);
    }

    [Theory]
    [InlineData(368, 220, 16, 1.016, true)]
    [InlineData(504, 302, 32, 1.016, true)]
    [InlineData(368, 220, 16, 1.043, false)]
    [InlineData(504, 302, 32, 1.036, false)]
    public void FoldedFieldKeepsTheTangentialRegistrationOnEachSideOfTheReflectedStrip(
        int w, int h, int window, double scale, bool overlaps)
    {
        var map = new (double X, double Y)[h, w];
        var src = new double[h + 2, w + 2];
        int chosen = -1;
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                src[r + 1, c + 1] = c;
                map[r, c] = (scale * (2d * c / (w - 1) - 1), scale * (2d * r / (h - 1) - 1));
                double coord = (c - .5 * (w - 1)) * scale + .5 * (w - 1);
                if (c > w / 2 && c < w - window && coord % 1 is > .34 and < .45) chosen = c;
            }
        Assert.True(chosen > 0);
        int i = h / 2;
        double actual = Math.Round((chosen - .5 * (w - 1)) * scale + .5 * (w - 1));
        var image = ImageSimulationEngine.WarpImage(src, map, true, window, true, new double[,] { { .01 } });
        foreach (int r in new[] { i - 5, i + 4 }) Assert.Equal(overlaps ? actual : actual + 1, image[r, chosen], 11);
        foreach (int r in new[] { i - 1, i, i + 8, i - 9 }) Assert.Equal(actual + 1, image[r, chosen], 11);
    }

    [Theory]
    [InlineData(101, 12, .02)]
    [InlineData(128, 16, .015)]
    public void StraddlingEdgeUsesTheTwoLocalIntegratedBins(int size, int kernel, double stretch)
    {
        int row = size / 3;
        int col = size - 2;
        double scale = 1 + stretch;
        double phase = scale * (col + 1) / (2d * size - 1);
        double span = kernel * .5 * (scale * (1 + 1d / (2 * size - 1)) - 1);
        double excess = span / 3;
        var grid = new (double X, double Y)[size, size];
        var source = new double[size + 2, size + 2];
        for (int r = 0; r < size; r++)
        {
            source[r + 1, 1] = 1000;
            source[r + 1, size] = 1;
            source[r + 1, size + 1] = .125;
            for (int c = 0; c < size; c++)
            {
                double x = size - .5 + excess - phase + scale * (c - col);
                grid[r, c] = (2 * x / (size - 1) - 1, 2d * r / (size - 1) - 1);
            }
        }
        var result = ImageSimulationEngine.WarpImage(source, grid, true, kernel, true, new double[,] { { .25 } });
        // Independent midpoint quadrature of the normalized one-sided cosine window.
        const int n = 12000;
        double share = Enumerable.Range(0, n).Average(j => 1 + Math.Cos(Math.PI * (j + .5) / (3 * n))) / 3;
        var expected = 1 - .875 * (2 * share * (1 - share));
        Assert.InRange(Math.Abs(result[row, col] - expected), 0, 1e-9);
        Assert.Equal(0, result[row, col + 1]);
    }

    [Fact]
    public void CurvedDisplacementCanCrossTheSameEdgeTwiceWithoutMovingTheTangentBin()
    {
        const int n = 101, row = 33, col = n - 2, radius = 8;
        var source = new double[n + 2, n + 2];
        var grid = new (double X, double Y)[n, n];
        static double Offset(int c) => .969 + .008 * (c - (col - 4)) * (c - (col - 4));
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
                grid[r, c] = ((c + Offset(c)) / 50 - 1, (r + .6) / 50 - 1);
        source[row + 2, n] = 1;
        source[row + 2, n + 1] = .125;
        source[row + 1, n] = source[row + 1, n + 1] = 100;
        var warped = ImageSimulationEngine.WarpImage(source, grid, true, radius * 2, true, new double[,] { { .25 } });
        static double Excess(int i)
        {
            int c = col - i;
            var slope = 1 + .016 * (c - (col - 4));
            return Offset(c) + slope * (c + 1) / (2 * n - 1) - 1.5;
        }
        Assert.True(Excess(0) > 0 && Excess(radius) > 0 && Excess(radius / 2) < 0);
        double share = 0;
        for (int i = 0; i < radius; i++)
        {
            double a = Excess(i), b = Excess(i + 1);
            double t = Math.Clamp(a / (a - b), 0, 1);
            double from = a > 0 ? 0 : t, to = b > 0 ? 1 : t;
            // Independent quadrature on just the positive portion of the cell.
            if (a <= 0 && b <= 0) continue;
            const int m = 4096;
            for (int j = 0; j < m; j++)
                share += (to - from) * (1 + Math.Cos(Math.PI * (i + from + (j + .5) * (to - from) / m) / radius)) / (radius * m);
        }
        Assert.InRange(share, .01, .99);
        Assert.Equal(1 - .875 * 2 * share * (1 - share), warped[row, col], 9);
    }

    [Fact]
    public void ResidualCellFootprintCanStraddleTheSourceBoundaryWithoutDroppingTheInsideArea()
    {
        const int size = 41;
        var grid = new (double X, double Y)[size, size];
        var source = new double[size + 2, size + 2];
        for (int r = 0; r < size; r++)
        {
            source[r + 1, size] = 1;
            for (int c = 0; c < size; c++)
                grid[r, c] = ((40.525 + (c - 38) * 1.1) / 20 - 1, r / 20d - 1);
        }
        // A 0.10-pitch footprint with 0.025 pitch remaining in the final bin.
        var result = ImageSimulationEngine.WarpImage(source, grid, true, 8, true, new double[,] { { .125 } });
        Assert.Equal(.25, result[20, 38], 11);
        Assert.Equal(0, result[20, 39]);
    }

    [Fact]
    public void TerminalRowIncludesAnInwardRegisteredCellEvenWhenItsUnshiftedCenterIsOutside()
    {
        const int n = 31;
        var grid = new (double X, double Y)[n, n];
        var values = new double[n + 2, n + 2];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                grid[r, c] = (c / 15d - 1, (r + .501) / 15d - 1);
        values[n, 16] = 1;
        values[1, 16] = 1000;
        var result = ImageSimulationEngine.WarpImage(values, grid, true, 8, true, new double[,] { { .25 } });
        // The last row is displaced inward by 1/61 pitch, leaving its
        // projected cell wholly on the last active bin. No opposite-row spill.
        Assert.Equal(1, result[n - 1, 15], 12);
    }

    [Theory]
    [InlineData(false, -.125, 1)]
    [InlineData(false, -.03125, .75)]
    [InlineData(false, .078125, .015625)]
    [InlineData(false, .125, 0)]
    [InlineData(true, -.078125, .984375)]
    [InlineData(true, .03125, .25)]
    [InlineData(true, .125, 0)]
    public void TerminalAcceptanceClipsOnlyTheResidualOfAnIntegratedCell(
        bool vertical, double excess, double area)
    {
        const int w = 53, h = 31;
        const double scale = 1.125, shear = .0625;
        int row = vertical ? 0 : h / 2, col = vertical ? w / 2 : w - 1;
        double u = (col + 1d) / (2 * w - 1), v = (row - h) / (2d * h - 1);
        var grid = new (double X, double Y)[h, w];
        var source = new double[h + 2, w + 2];
        for (int r = 0; r < h + 2; r++)
            for (int c = 0; c < w + 2; c++)
                source[r, c] = (vertical ? r == h : c == 1) ? 1000 : 1;
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                var x = vertical ? c : w - .5 + excess + scale * (c - col - u) + shear * (r - row - v);
                var y = vertical ? -.5 - excess + scale * (r - row - v) + shear * (c - col - u) : r + .25;
                grid[r, c] = (2 * x / (w - 1) - 1, 2 * y / (h - 1) - 1);
            }
        // Projected widths 1/8 and 1/16 have a uniform central plateau
        // and two triangular ends. At excess 5/64 the remaining triangle
        // has area (1/64)^2 / (2 * 1/8 * 1/16) = 1/64.
        double Read(double concentration) => ImageSimulationEngine.WarpImage(source, grid, true, 8, true,
            new double[,] { { concentration } })[row, col];
        Assert.Equal(area, Read(.25), 10);
        double continuous = .5 - excess;
        Assert.Equal(continuous, Read(1), 10);
        Assert.Equal(continuous + .5625 * (area - continuous), Read(.64), 10);
    }

    [Fact]
    public void FullyContainedConvolutionDoesNotBlurTheEdgeTwice()
    {
        const int n = 51;
        var source = new double[n + 2, n + 2];
        var map = new (double X, double Y)[n, n];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                source[r + 1, c + 1] = c % 2;
                map[r, c] = ((c - 25) * .95 / 25, (r - 25) * .95 / 25);
            }
        var projected = ImageSimulationEngine.WarpImage(source, map, true, 16, true, new double[,] { { .125 } });
        for (int r = 0; r < n; r++)
        {
            Assert.Equal(1, projected[r, 0], 13);
            Assert.Equal(1, projected[r, n - 1], 13);
        }
    }
}

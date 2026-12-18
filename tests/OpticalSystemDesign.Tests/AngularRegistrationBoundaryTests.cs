using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Tests;

public sealed class AngularRegistrationBoundaryTests
{
    [Theory]
    [InlineData(730, 522, 5.625, 32)]
    [InlineData(920, 578, 5.375, 64)]
    public void OuterFoldRecoversBothPhysicalCoordinatesWithoutDiscardingPixels(int w, int h, double excess, int window)
    {
        double stretch = 2 * excess / (w - 1);
        var map = new (double X, double Y)[h, w];
        var source = new double[h + 2, w + 2];
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
            {
                map[r, c] = ((1 + stretch) * (2d * c / (w - 1) - 1), (1 + stretch) * (2d * r / (h - 1) - 1));
                source[r + 1, c + 1] = 1 + w * r + c;
            }

        var image = ImageSimulationEngine.WarpImage(source, map, true, window, true, new double[,] { { .04 } });
        int row = (int)Math.Round((h - 1) * .5 + 1.55 / stretch);
        foreach (int r in new[] { row, h - 1 - row })
            for (int i = 13; i <= 16; i++)
            {
                int c = w - 1 - i;
                int sx = c + (int)Math.Round((c - (w - 1) * .5) * stretch);
                int sy = r + (int)Math.Round((r - (h - 1) * .5) * stretch);
                Assert.Equal(source[1 + sy, 1 + sx], image[r, c], 9);
            }
    }

    [Theory]
    [InlineData(-.005, .75)]
    [InlineData(.005, .25)]
    [InlineData(.010, .03125)]
    public void CurvedRimUsesTheRegisteredHalfPitchAndIntegratesBothJacobianTerms(
        double phaseOffset, double outside)
    {
        const int w = 257, h = 65, col = w - 2, row = h / 2;
        const double normal = 1.02, shear = .005, curvature = .001, halo = .125;
        // Set the mean of the two neighbouring registered displacements
        // analytically. At t = +/- .5 the quadratic contributes .25 times
        // its coefficient, including the slope-dependent bin shift.
        double centre = col - 3.5;
        double meanShift = (normal * (centre + 1) + .5 * curvature) / (2 * w - 1)
                         + shear * (row - h) / (2 * h - 1);
        double offset = 1.5 + 1d / 24 + phaseOffset - meanShift - .25 * curvature;
        var map = new (double X, double Y)[h, w];
        var values = new double[h + 2, w + 2];
        for (int r = 0; r < h; r++)
        {
            values[r + 1, w] = 1;
            values[r + 1, w + 1] = halo;
            values[r + 1, 1] = 1000;
            for (int c = 0; c < w; c++)
            {
                var t = c - centre;
                double x = c + offset + (normal - 1) * t + curvature * Math.Min(100, t * t)
                         + shear * (r - row);
                map[r, c] = (2 * x / (w - 1) - 1, 1.01 * (2d * r / (h - 1) - 1));
            }
        }

        var image = ImageSimulationEngine.WarpImage(values, map, true, 32, true, new double[,] { { .25 } });
        // Uniform square, projected spans .020 and .005. At .010 only
        // a triangular area (.0125-.010)^2/(2*.020*.005) reaches the halo.
        Assert.Equal(1 - (1 - halo) * outside, image[row, col], 10);
        Assert.Equal(0, image[row, w - 1]);
    }
}

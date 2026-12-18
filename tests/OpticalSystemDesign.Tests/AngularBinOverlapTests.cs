using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Tests;

public sealed class AngularBinOverlapTests
{
    [Theory]
    [InlineData(-.1875, 0)]
    [InlineData(-.125, .0625)]
    [InlineData(-.0625, .25)]
    [InlineData(0, .5)]
    [InlineData(.125, .9375)]
    [InlineData(.1875, 1)]
    public void RegisteredShearIntegratesTheProjectedSquareAcrossTheMirrorAxis(double offset, double expected)
    {
        const int size = 17;
        var source = new double[size, size];
        var map = new (double X, double Y)[size, size];
        for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
            {
                // The centre's registered offset is (.75 - .125) * 9/33.
                var x = 8.5 + offset - .625 * 9 / 33 + .75 * (c - 8) + .125 * (r - 8);
                map[r, c] = (x / 8 - 1, 1.125 * (r - 8) / 8);
                source[r, c] = c >= 9 ? 1 : 0;
            }
        var image = ImageSimulationEngine.WarpImage(source, map, true, 4,
            concentration: new double[,] { { .25 } });
        // The projection of the residual square has widths 1/4 and
        // 1/8. At offset -1/8 only a triangle of area 1/16 crosses.
        Assert.Equal(expected, image[8, 8], 12);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(.125, false)]
    [InlineData(.125, true)]
    public void IntegratedCellsShareOnlyTheResidualDistortionFootprint(double shear, bool swapAxes)
    {
        const int size = 13;
        var source = new double[size, size];
        var map = new (double X, double Y)[size, size];
        for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
            {
                var x = 6.4375 + .75 * (c - 6) + shear * (r - 5);
                var y = 5 + .75 * (r - 5);
                if (swapAxes)
                {
                    map[c, r] = (y / 6 - 1, x / 6 - 1);
                    source[c, r] = c >= 7 ? 1 : 0;
                }
                else
                {
                    map[r, c] = (x / 6 - 1, y / 6 - 1);
                    source[r, c] = c >= 7 ? 1 : 0;
                }
            }
        var image = ImageSimulationEngine.WarpImage(source, map, true, 4,
            concentration: new double[,] { { .25 } });
        // The cell boundary is 1/16 pitch to the right of the centre.
        // Residual width is 1/4 pitch, or 3/8 with cross-axis shear.
        var expected = shear == 0 ? .25 : 1d / 3;
        Assert.Equal(expected, swapAxes ? image[6, 5] : image[5, 6], 12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(.25)]
    public void ARegisteredInteriorCellAtTheSourceEdgeKeepsLocalHaloPower(double offset)
    {
        const int size = 17;
        var source = new double[size + 2, size + 2];
        var map = new (double X, double Y)[size, size];
        for (var r = 0; r < size; r++)
        {
            source[r + 1, 1] = 1000;
            source[r + 1, size] = 1;
            source[r + 1, size + 1] = .2;
            for (var c = 0; c < size; c++)
                map[r, c] = ((2 * c + offset) / 8 - 1, r / 8d - 1);
        }
        var image = ImageSimulationEngine.WarpImage(source, map, true, 4, hasHalo: true,
            concentration: new double[,] { { .5 } });
        var overhang = offset + 2 * 9d / 33;
        var fraction = 1 - .5 * (1 - 2 * offset) * overhang;
        Assert.Equal((1 - offset + .2 * offset) * fraction, image[7, 8], 12);
        Assert.Equal(0, image[7, 9]);
    }
}

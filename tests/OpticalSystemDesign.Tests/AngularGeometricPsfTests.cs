using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class AngularGeometricPsfTests
{
    [Fact]
    public void ReverseBundlesWrapAroundTheChiefOrWeightedCentroidBeforeBinning()
    {
        SpotRayData[] input = [new(1000 * Math.Tau - 1, 1, 1), new(3, -3, 3)];
        var chief = ImageSimulationEngine.AngularPsfOffsets(input, "chief");
        Assert.Equal(-.001, chief[0].X, 12);
        Assert.Equal(.003, chief[1].X, 12);
        Assert.Equal(-.003, chief[1].Y, 12);
        var centroid = ImageSimulationEngine.AngularPsfOffsets(input, "centroid");
        Assert.Equal(-.003, centroid[0].X, 12);
        Assert.Equal(.001, centroid[1].X, 12);
        Assert.Equal(.003, centroid[0].Y, 12);
        Assert.Equal(-.001, centroid[1].Y, 12);
        Assert.Equal(3, centroid[1].Intensity);
    }

    [Theory]
    [InlineData(100, 16, 32, false)]
    [InlineData(79, 18, 32, false)]
    [InlineData(53, 23, 32, false)] // Equal power with different peak bin counts across the field.
    [InlineData(53, 23, 64, false)]
    [InlineData(91, 14, 128, false)]
    [InlineData(100, 16, 32, true)]
    public async Task AfocalGeometricPsfUsesTheTwoProjectedAnglesAtEveryField(int focalLength, int fullField, int sampling, bool polarized)
    {
        // Independent thin lens. At the stop, every pupil point gives a known
        // angular offset atan(tan(field) - pupil / f) - field on each axis.
        var src = $$"""
            VERS 160527 32 1
            MODE SEQ
            NAME Independent afocal detector
            UNIT MM X W X CM MR CPMM
            ENPD 1
            ENVD 20 1 0
            FTYP 0 0 2 1 0 0 1
            XFLN 0 0
            YFLN 0 30
            FWGN 1 1
            WAVM 1 .55 1
            PWAV 1
            SURF 0
              TYPE STANDARD
              CURV 0
              DISZ INFINITY
              DIAM 1 0 0 0 1
            SURF 1
              STOP
              TYPE STANDARD
              CURV 0
              DISZ 0
              DIAM 0.5 1 0 0 1
            SURF 2
              TYPE PARAXIAL
              CURV 0
              PARM 1 {{focalLength}}
              PARM 2 1
              DISZ 0
              DIAM 1 1 0 0 1
            SURF 3
              TYPE STANDARD
              CURV 0
              DISZ 0
              DIAM 10 1 0 0 1
            """;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zmx");
        try
        {
            await File.WriteAllTextAsync(path, src);
            var optic = await new ZemaxZmxImporter().ImportFileAsync(path);
            Assert.True(optic.ImageSpaceAfocal);
            var grid = ImageSimulationEngine.RenderPsfGrid(optic, new()
            {
                ImageWidth = 640,
                ImageHeight = 480,
                Padding = 0,
                NumRays = sampling,
                PsfSize = 32,
                FieldHeight = fullField,
                AberrationMode = "Geometric",
                UsePolarization = polarized,
                WavelengthsMicrometers = [.55],
                UseRelativeIllumination = false
            });
            var span = fullField * Math.PI / 180;
            var tangent = Math.Tan(.5 * span / 480);
            var pitch = 2 * tangent / Math.Sqrt(1 + 2 * tangent * tangent);
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3; column++)
                {
                    double fx = (column - 1) * span * 640 / 960;
                    double fy = (1 - row) * span / 2;
                    int Offset(double angle, double u) =>
                        (int)Math.Round((Math.Atan(Math.Tan(angle) - .5 * u / focalLength) - angle) / pitch);
                    var counts = new int[32, 32];
                    int side = 2 * sampling;
                    for (int i = 0; i < side; i++)
                        for (int j = 0; j < side; j++)
                        {
                            var x = 2.0 * i / (side - 1) - 1;
                            var y = 2.0 * j / (side - 1) - 1;
                            if (x * x + y * y <= 1)
                                counts[15 - Offset(fy, y), 16 + Offset(fx, x)]++;
                        }
                    double actualPeak = 0;
                    int left = (2 * column + 1) * 213 / 2 - 16, top = 65 + 160 * row;
                    for (int y = 0; y < 32; y++)
                        for (int x = 0; x < 32; x++)
                            actualPeak = Math.Max(actualPeak, grid[0, top + y, left + x]);
                    Assert.True(actualPeak > 0);
                    if (!polarized) Assert.Equal(1, actualPeak, 10);
                    var maximum = counts.Cast<int>().Max();
                    for (int y = 0; y < 32; y++)
                        for (int x = 0; x < 32; x++)
                            Assert.Equal((double)counts[y, x] / maximum, grid[0, top + y, left + x] / actualPeak, 10);
                }
        }
        finally { File.Delete(path); }
    }
}

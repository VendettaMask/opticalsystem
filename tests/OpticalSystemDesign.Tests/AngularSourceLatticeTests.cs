using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class AngularSourceLatticeTests
{
    private static Task<Optic> Lens(string name = "Binocular_System") =>
        new ZemaxZmxImporter().ImportFileAsync(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal", name + ".ZMX"));

    [Fact]
    public async Task DensePsfGridUsesBothEdgesWithoutAccumulatingRoundingError()
    {
        var optic = await Lens();
        const int count = 15;
        foreach (int side in new[] { 29, 30, 89, 90, 128 })
        {
            var grid = ImageSimulationEngine.RenderPsfGrid(optic, new()
            {
                ImageWidth = side,
                ImageHeight = side,
                NumRays = 16,
                PsfSize = 8,
                Padding = 0,
                PsfGridRows = count,
                PsfGridColumns = count,
                AberrationMode = "None",
                FieldHeight = .001,
                UseRelativeIllumination = false,
                WavelengthsMicrometers = [.535]
            });
            var points = (from y in Enumerable.Range(0, side)
                          from x in Enumerable.Range(0, side)
                          where grid[0, y, x] > 0
                          select (x, y)).ToArray();
            Assert.Equal(count * count, points.Length);
            foreach (var axis in new[] { points.Select(p => p.x), points.Select(p => p.y) })
            {
                var positions = axis.Distinct().Order().ToArray();
                Assert.Equal(count, positions.Length);
                for (int i = 0; i < count; i++)
                {
                    var ideal = (i + .5) * side / count - .5;
                    Assert.InRange(Math.Abs(positions[i] - ideal), 0, 1);
                }
                Assert.InRange(Math.Abs(positions.Average() - (side - 1) / 2.0), 0, .51);
            }
        }
    }

    [Fact]
    public async Task ObliquePixelPitchIsTheRmsOfTheTwoMappedCellAxes()
    {
        var optic = await Lens();
        const int n = 128;
        var image = new RgbImage(new double[1, n, n]);
        image.Values[0, n / 2, n / 2] = 1;
        double Pitch(double fieldY)
        {
            var result = ImageSimulationEngine.Simulate(optic, image, new()
            {
                FieldCenterX = .3,
                FieldCenterY = fieldY,
                FieldHeight = .9,
                Padding = 0,
                NumRays = 8,
                AberrationMode = "None",
                WavelengthsMicrometers = [.535],
                UseRelativeIllumination = false
            });
            // The prescription's maximum field is 1.5 degrees. Reconstruct
            // both centre-line vectors as differences of opposite edge means.
            var frame = optic.SurfaceGroup.Items[^1].CoordinateSystem;
            (double X, double Y) Corner(int i, int j)
            {
                var ray = optic.TraceGenericFinalSample(.3 + i * .3 / n, fieldY + j * .3 / n,
                    0, 0, .535, optic.RayAimingEnabled)!;
                var d = frame.ToLocalDirection(ray.Direction);
                return (d.X, d.Y);
            }
            var a = Corner(-1, -1);
            var b = Corner(1, -1);
            var c = Corner(-1, 1);
            var d = Corner(1, 1);
            static double Square(double x) => x * x;
            double horizontal = Square(b.X - a.X + d.X - c.X) + Square(b.Y - a.Y + d.Y - c.Y);
            double vertical = Square(c.X - a.X + d.X - b.X) + Square(c.Y - a.Y + d.Y - b.Y);
            Assert.Equal(Math.Sqrt((horizontal + vertical) / 8), result.DetectorPixelPitch, 13);
            return result.DetectorPixelPitch;
        }
        Assert.InRange(Math.Abs(Pitch(.3) - Pitch(-.3)), 0, 1e-11);
    }

    [Theory]
    [InlineData("Binocular_System", .7, 90)]
    [InlineData("Beam Expander", .1, 270)]
    public async Task BasisUsesRotatedOversampledSourceWithoutIncludingGuardPixels(string name, double height, int rotation)
    {
        var optic = await Lens(name);
        var wave = new Wavelength { Nanometers = 535 };
        var rotated = ImageSimulationEngine.GenerateBasis(optic, wave, new()
        {
            SourceImage = new RgbImage(new double[1, 96, 64]),
            SourceRotationDegrees = rotation,
            Oversampling = 2,
            Padding = 7,
            FieldHeight = height,
            PsfSize = 16,
            NumRays = 16,
            AberrationMode = "Geometric",
            UseRelativeIllumination = false
        });
        var direct = ImageSimulationEngine.GenerateBasis(optic, wave, new()
        {
            ImageWidth = 192,
            ImageHeight = 128,
            Padding = 0,
            FieldHeight = height,
            PsfSize = 16,
            NumRays = 16,
            AberrationMode = "Geometric",
            UseRelativeIllumination = false
        });
        Assert.Equal(direct.MeanPsf.Cast<double>(), rotated.MeanPsf.Cast<double>());
        Assert.Equal(direct.CoefficientGrid.Cast<double>(), rotated.CoefficientGrid.Cast<double>());
    }

    [Fact]
    public async Task DetectorPitchCannotChangeTheAngularConvolutionGrid()
    {
        var optic = await Lens();
        RgbImage Grid(double detectorPitch) => ImageSimulationEngine.RenderPsfGrid(optic, new()
        {
            ImageWidth = 128,
            ImageHeight = 128,
            Padding = 0,
            FieldHeight = .9,
            PixelSizeDirectionCosines = detectorPitch,
            PsfSize = 16,
            NumRays = 16,
            WavelengthsMicrometers = [.535],
            AberrationMode = "Geometric",
            UseRelativeIllumination = false
        });
        var auto = Grid(0);
        Assert.True(auto.Values.Cast<double>().Count(t => t > 0) > 9);
        Assert.Equal(auto.Values.Cast<double>(), Grid(.00025).Values.Cast<double>());
    }

    [Theory]
    [InlineData(64, 48, 32, 24)]
    [InlineData(33, 27, 11, 9)]
    [InlineData(129, 97, 129, 97)]
    [InlineData(109, 1, 109, 1)]
    public async Task PointKernelSurvivesDisplayReductionAndOddRowCounts(int w, int h, int displayW, int displayH)
    {
        var optic = await Lens();
        var result = ImageSimulationEngine.RenderPsfGrid(optic, new()
        {
            ImageWidth = w,
            ImageHeight = h,
            OutputWidth = displayW,
            OutputHeight = displayH,
            Padding = 0,
            PsfGridRows = 1,
            PsfGridColumns = 1,
            PsfSize = 9,
            AberrationMode = "None",
            FieldHeight = .001,
            UseRelativeIllumination = false,
            WavelengthsMicrometers = [.535]
        });
        Assert.Equal(1, result[0, displayH / 2, displayW / 2]);
        Assert.Equal(1, result.Values.Cast<double>().Sum());
    }

    [Theory]
    [InlineData(7, 5, 3, 2)]
    [InlineData(7, 5, 13, 2)]
    [InlineData(7, 5, 1, 1)]
    [InlineData(7, 5, 9, 16)]
    public void FractionalDisplayResamplingPreservesAreaAndSpectralRatios(int w, int h, int dw, int dh)
    {
        var source = new double[3, h, w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                source[0, y, x] = y * w + x;
                source[1, y, x] = .25 * source[0, y, x];
                source[2, y, x] = .75;
            }
        var output = ImageSimulationEngine.ResamplePsfDisplay(source, dh, dw, out var peak);
        Assert.Equal(output.Cast<double>().Max(), peak);
        double total = 0;
        for (int y = 0; y < dh; y++)
            for (int x = 0; x < dw; x++)
            {
                Assert.Equal(.25 * output[0, y, x], output[1, y, x]);
                Assert.Equal(.75, output[2, y, x]);
                total += output[0, y, x];
            }
        Assert.Equal((w * h - 1) * .5, total / (dw * dh), 12);
    }
}

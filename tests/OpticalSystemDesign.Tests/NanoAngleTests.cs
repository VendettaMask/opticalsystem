using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoAngleTests
{
    private static NanoScene Grating => MicroOpticsExamples.Structures().Single(m => m.Id == "silica-grating").Scene;

    [Theory]
    [InlineData(15, 0)]
    [InlineData(45, 90)]
    [InlineData(65, 37)]
    [InlineData(-30, -55)]
    [InlineData(82, 160)]
    public void BothPolarizationsMatchObliqueAirGlassAir(double tilt, double phi)
    {
        var scene = NanoScene.Example with { Structures = [], IncidenceDegrees = tilt, AzimuthDegrees = phi };
        var rcwa = new NanoRcwa(new NanoUnitCell(scene), 2);
        var powers = rcwa.Orders(600);
        const double n = 1.4580377016844404;
        double cos = Math.Cos(tilt * Math.PI / 180);
        double internalCos = Math.Sqrt(1 - (1 - cos * cos) / (n * n));
        double phase = 2 * Math.PI * n * internalCos * scene.Thickness / 600;
        double Transmission(double a, double b)
        {
            double reflectance = Math.Pow((a - b) / (a + b), 2);
            return 1 / (1 + 4 * reflectance * Math.Pow(Math.Sin(phase) / (1 - reflectance), 2));
        }
        Assert.Equal(Transmission(n * cos, internalCos), Assert.Single(powers[0]).Transmission, 9);
        Assert.Equal(Transmission(cos, n * internalCos), Assert.Single(powers[1]).Transmission, 9);
        var p = rcwa.Sample(600);
        var o = Assert.Single(p.Orders);
        Assert.Equal(Math.Abs(tilt), o.Direction.PolarDegrees, 10);
        Assert.Equal((phi + (tilt < 0 ? 180 : 0) + 360) % 360, o.Direction.AzimuthDegrees!.Value, 10);
        Assert.Equal(1, p.Transmission + p.Reflection, 10);
        Assert.Equal(p.Transmission, p.DetectedTransmission);
        Assert.Equal(p.Reflection, p.DetectedReflection);
    }

    [Fact]
    public void SeparateAngularConesSelectDifferentOrdersWithoutRenormalizing()
    {
        var scene = Grating with
        {
            IncidenceDegrees = 30,
            AzimuthDegrees = 90,
            TransmittedDetector = new(30, 90, 0),
            ReflectedDetector = new(14, 270, 1)
        };
        var p = new NanoRcwa(new NanoUnitCell(scene), 4).Sample(600);
        Assert.Equal(2, p.Orders.Count);
        var zero = Assert.Single(p.Orders, o => o.InTransmissionCone);
        var first = Assert.Single(p.Orders, o => o.InReflectionCone);
        Assert.Equal(0, zero.N);
        Assert.Equal(-1, first.N);
        Assert.Equal(Math.Asin(.25) * 180 / Math.PI, first.Direction.PolarDegrees, 10);
        Assert.Equal(270d, first.Direction.AzimuthDegrees!.Value, 10);
        Assert.Equal(zero.Transmission, p.DetectedTransmission);
        Assert.Equal(first.Reflection, p.DetectedReflection);
        Assert.True(p.DetectedTransmission < p.Transmission);
        Assert.Equal(0, p.PowerBalance, 9);
        var all = p.WithDetectors(Grating);
        Assert.Equal(p.Transmission, all.DetectedTransmission);
        Assert.Equal(p.Reflection, all.DetectedReflection);
        Assert.Equal(p.PowerBalance, all.PowerBalance);
        var reverse = new NanoRcwa(new NanoUnitCell(scene with { IncidenceDegrees = -30 }), 4).Sample(600);
        Assert.Equal(first.Transmission, reverse.Orders.Single(o => o.N == 1).Transmission, 9);
        Assert.Equal(0, reverse.DetectedTransmission);
    }

    [Fact]
    public void ConicalIncidenceRotatesBothAxesOfTwoDimensionalLattice()
    {
        var box = NanoStructure.Pillars with
        {
            Shape = NanoShape.Box,
            Material = NanoMaterial.Silica,
            PitchX = 800,
            PitchY = 720,
            Width = 360,
            Length = 250,
            Height = 200,
            Z = 100
        };
        var scene = NanoScene.Example with { Structures = [box], IncidenceDegrees = 35, AzimuthDegrees = 27 };
        var swapped = scene with
        {
            AzimuthDegrees = 63,
            Structures = [box with {
            PitchX = box.PitchY, PitchY = box.PitchX, Length = box.Width, Width = box.Length }]
        };
        var original = new NanoRcwa(new NanoUnitCell(scene), 2).Sample(600);
        var rotated = new NanoRcwa(new NanoUnitCell(swapped), 2).Sample(600);
        Assert.Equal(0, original.PowerBalance, 9);
        Assert.Contains(original.Orders, o => o.M != 0 && o.N != 0 && o.Transmission > 1e-6);
        foreach (var o in original.Orders)
        {
            var other = Assert.Single(rotated.Orders, a => a.M == o.N && a.N == o.M);
            Assert.Equal(o.Direction.X, other.Direction.Y, 11);
            Assert.Equal(o.Direction.Y, other.Direction.X, 11);
            Assert.Equal(o.Transmission, other.Transmission, 9);
            Assert.Equal(o.Reflection, other.Reflection, 9);
        }
    }

    [Fact]
    public void OffAxisOrdersRequireCoverageAndExcludeGrazingDirections()
    {
        var scene = Grating with { IncidenceDegrees = 30, AzimuthDegrees = 90 };
        Assert.Throws<InvalidDataException>(() => new NanoRcwa(new NanoUnitCell(scene), 1).Sample(500));
        var zero = new NanoRcwa(new NanoUnitCell(Grating), 2).Sample(600).Orders.Single(o => o.N == 0);
        Assert.Null(zero.Direction.AzimuthDegrees);
        var cut = new NanoRcwa(new NanoUnitCell(scene), 3).Sample(600);
        Assert.DoesNotContain(cut.Orders, o => o.N == -2);
        Assert.Throws<InvalidDataException>(() => (scene with { IncidenceDegrees = 90 }).Validate());
        Assert.Throws<InvalidDataException>(() => (scene with { AzimuthDegrees = double.NaN }).Validate());
        Assert.Throws<InvalidDataException>(() => (scene with { TransmittedDetector = new(0, 0, -1) }).Validate());
    }

    [Fact]
    public void FdtdUsesTheMeasuredOrderFluxForEachCone()
    {
        var scene = Grating with { TimeWindowFs = 250, TransmittedDetector = new(0, 0, 1) };
        var p = NanoSpectrumSolver.Calculate(scene, NanoSolver.Fdtd)[150];
        Assert.True(p.Resolved);
        Assert.Equal(3, p.Orders.Count);
        Assert.Equal(p.Transmission, p.Orders.Sum(o => o.Transmission), 10);
        Assert.Equal(p.Reflection, p.DetectedReflection, 10);
        Assert.Equal(Assert.Single(p.Orders, o => o.N == 0).Transmission, p.DetectedTransmission);
        Assert.True(p.DetectedTransmission < p.Transmission);
        var first = p.Orders.Single(o => o.N == 1);
        Assert.Equal(90d, first.Direction.AzimuthDegrees!.Value, 10);
        Assert.Equal(Math.Asin(.75) * 180 / Math.PI, first.Direction.PolarDegrees, 10);
    }
}

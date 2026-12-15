using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class CatalogTransmissionPrecisionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NearTransparentSampleRetainsLossSmallerThanOneTransmissionUlp(bool reversed)
    {
        var next = Math.BitDecrement(1);
        var glass = Glass(reversed ? next : 1, reversed ? 1 : next);
        var copy = ComponentSnapshotFactory.ToMaterial(ComponentSnapshotFactory.FromMaterial(glass), "test", new MaterialRegistry());
        foreach (var material in new IMaterial[] { glass, copy })
        {
            foreach (double wave in new[] { 500, 600, 700 })
            {
                var fraction = (reversed ? 800 - wave : wave - 400) / 400;
                var expected = (1 - next) * fraction;
                Assert.InRange(Math.Abs(Absorption(material, wave) / expected - 1), 0, 5e-16);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NearOpaqueSampleRetainsTheSmallerWavelengthDistance(bool reversed)
    {
        const double dark = 1e-18;
        var glass = Glass(reversed ? dark : 1, reversed ? 1 : dark);
        var wave = reversed ? Math.BitIncrement(400) : Math.BitDecrement(800);
        var expected = ((800 - wave) * (reversed ? dark : 1) + (wave - 400) * (reversed ? 1 : dark)) / 400;
        Assert.InRange(Math.Abs(Math.Exp(-Absorption(glass, wave)) / expected - 1), 0, 2e-14);
    }

    private static double Absorption(IMaterial material, double wavelength) =>
        4 * Math.PI * material.ExtinctionCoefficient(wavelength) / (wavelength * 1e-6);

    private static CatalogGlassMaterial Glass(double a, double b) => new("test", "test", "zemax formula 1", 300, 1000,
        [1.5, 0, 0, 0, 0, 0], zemaxData: new OpticalGlassDefinition { InternalTransmissions = [new(.4, a, 1), new(.8, b, 1)] });
}

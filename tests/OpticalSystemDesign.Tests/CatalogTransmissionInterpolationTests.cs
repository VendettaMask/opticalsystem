using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class CatalogTransmissionInterpolationTests
{
    [Theory]
    [InlineData(300, .9)]
    [InlineData(400, .9)]
    [InlineData(800, .8)]
    [InlineData(1000, .8)]
    public void AgfInterpolatesBeerCoefficientPerMillimeterAndRetainsItInSnapshots(double wavelength, double transmission)
    {
        var data = new OpticalGlassDefinition { InternalTransmissions = [new(.4, .81, 2), new(.8, .4096, 4), new(0, 0, 0), new(1, .1, 1)] };
        var material = new CatalogGlassMaterial("control", "control", "zemax formula 1", 300, 1000,
            [1.5, 0, 0, 0, 0, 0], zemaxData: data);
        var restored = ComponentSnapshotFactory.ToMaterial(ComponentSnapshotFactory.FromMaterial(material), "control", new MaterialRegistry());
        var expected = -Math.Log(transmission) * wavelength * 1e-6 / (4 * Math.PI);
        Assert.Equal(expected, material.ExtinctionCoefficient(wavelength), 14);
        Assert.Equal(expected, restored.ExtinctionCoefficient(wavelength), 14);
        // Independently recover intensity through three millimeters.
        var attenuation = Math.Exp(-4 * Math.PI * material.ExtinctionCoefficient(wavelength) * 3 / (wavelength * 1e-6));
        Assert.Equal(Math.Pow(transmission, 3), attenuation, 13);
    }

    [Fact]
    public void EqualThicknessItInterpolatesRawTransmissionBeforeChangingPathLength()
    {
        var data = new OpticalGlassDefinition { InternalTransmissions = [new(.546, .996, 25), new(.580, .995, 25)] };
        var material = new CatalogGlassMaterial("control", "control", "zemax formula 1", 300, 1000,
            [1.5, 0, 0, 0, 0, 0], zemaxData: data);
        var restored = ComponentSnapshotFactory.ToMaterial(ComponentSnapshotFactory.FromMaterial(material), "control", new MaterialRegistry());
        foreach (var glass in new IMaterial[] { material, restored })
        {
            foreach (var (wave, t) in new[] { (546d, .996), (550d, .996 - .001 * 4 / 34), (580d, .995) })
            {
                var k = glass.ExtinctionCoefficient(wave);
                Assert.Equal(t, Math.Exp(-4 * Math.PI * k * 25 / (wave * 1e-6)), 14);
                Assert.Equal(Math.Pow(t, .2), Math.Exp(-4 * Math.PI * k * 5 / (wave * 1e-6)), 14);
            }
        }
    }

    [Fact]
    public void IntermediateWavelengthInterpolatesBeerCoefficientsBeforeConversionToExtinction()
    {
        var data = new OpticalGlassDefinition { InternalTransmissions = [new(.4, .81, 2), new(.8, .4096, 4)] };
        var material = new CatalogGlassMaterial("control", "control", "zemax formula 1", 300, 1000, [1.5, 0, 0, 0, 0, 0], zemaxData: data);
        var expectedAlpha = (-Math.Log(.9) - Math.Log(.8)) / 2;
        Assert.Equal(expectedAlpha * .0006 / (4 * Math.PI), material.ExtinctionCoefficient(600), 14);
    }
}

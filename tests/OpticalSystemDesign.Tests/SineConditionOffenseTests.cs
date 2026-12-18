using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Tests;

public sealed class SineConditionOffenseTests
{
    // Independent historical design data: MIL-HDBK-141, Table 11.9, rows 1 and 6,
    // f'=10 cm, marginal height 1.4 cm. Published curvature/index precision limits comparison.
    [Theory]
    [InlineData(.2582, -.1450, -.2222, -.0489, .7364, 1.751, -.0017)]
    [InlineData(.1634, -.2716, -.2671, -.0783, .0022, 1.657, .0000)]
    public void WelfordMarginalOffenseMatchesThePublishedDoubletSignAndScale(double c1, double c2, double c3, double c4, double gap, double n2, double expected)
    {
        var optic = Doublet(c1, c2, c3, c4, gap, n2);
        var value = optic.Paraxial.SineConditionOffense(.55);
        Assert.InRange(Math.Abs(value - expected), 0, .0002);
        var row = Row(); var result = MeritFunctionCatalog.Evaluate(optic, row); Assert.Empty(result.Error); Assert.Equal(value, result.Value);
        var before = value; optic.SurfaceGroup.Items[^2].Thickness += 17; optic.SurfaceGroup.Renumber();
        Assert.Equal(before, optic.Paraxial.SineConditionOffense(.55), 10);
        optic.LensLengthUnit = LensLengthUnit.Inch; Assert.Equal(before, optic.Paraxial.SineConditionOffense(.55), 10);
    }

    [Fact]
    public void SymmetryAndSingularDefinitionGuardsDoNotReportSuccessfulZeros()
    {
        var optic = Doublet(.2582, -.1450, -.2222, -.0489, .7364, 1.751);
        var row = Row(); row.ZemaxDataParameters[0] = .5;
        Assert.NotEmpty(MeritFunctionCatalog.Evaluate(optic, row).Error);
        optic.SurfaceGroup.Items[1].CoordinateSystem = new(new(1, 0, 0));
        Assert.NotEmpty(MeritFunctionCatalog.Evaluate(optic, Row()).Error);
        Assert.Throws<InvalidOperationException>(() => Doublet(.1526, -.2733, -.2632, -.0986, -.0261, 1.720).Paraxial.SineConditionOffense(.55));
    }

    private static MeritOperandDefinition Row() => new() { Type = "OSCD", ZemaxIntegerParameters = [1, 0], ZemaxDataParameters = [0, 0, 0, 0] };
    private static Optic Doublet(double c1, double c2, double c3, double c4, double gap, double n2)
    {
        var a = new ConstantIndexMaterial("crown", 1.517); var b = new ConstantIndexMaterial("flint", n2);
        var optic = new Optic(); optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.Aperture.Kind = ApertureKind.FloatByStopSize;
        optic.SurfaceGroup.Replace([new(){Thickness=double.PositiveInfinity},
            new(){Radius=10/c1,Thickness=5,MaterialAfter=a,IsStop=true,SemiDiameter=14},
            new(){Radius=10/c2,Thickness=10*gap,MaterialBefore=a,SemiDiameter=20},
            new(){Radius=10/c3,Thickness=3,MaterialAfter=b,SemiDiameter=20},
            new(){Radius=10/c4,Thickness=100,MaterialBefore=b,SemiDiameter=20},new(){SemiDiameter=100}]);
        return optic;
    }
}

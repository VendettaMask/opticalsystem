using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoModalTests
{
    // S4 conventional square basis, same optical table, not the Lorentz
    // fit. See validation/rechecks/2026-12-19/micro-fdtd-resonance/s4.csv.
    [Theory]
    [InlineData(3, 568, .76444478871449284, .2355547550426888, .43984037915643476, .56015735651520282, 95)]
    [InlineData(5, 568, .69481235164693378, .30518715094375826, .11194443739747002, .88805096570602227, 95)]
    [InlineData(5, 574, .028176394962506027, .97182245256624911, .91880746163670513, .081192226265697554, 95)]
    // Same table and truncation as validation/rechecks/2026-12-20/micro-interfaces/modal.csv.
    [InlineData(5, 573, .8646370701665852, .13536233279481588, .563406401092842, .4365924840775032, 90)]
    [InlineData(5, 574, .8894430306277857, .11055646631263706, .08152811366447253, .918466559440915, 90)]
    [InlineData(9, 568, .6397858785006878, .36021358750928795, .016300697635996227, .9836924812901765, 95)]
    [InlineData(9, 573, .8737242094034428, .1262752280814249, .3627378403514484, .6372594474250667, 90)]
    [InlineData(9, 574, .8946085545017315, .10539096433656052, .8257834957423387, .1742108828731289, 90)]
    public void BothPolarizationsAgreeWithS4(int order, int nm, double pt, double pr, double st, double sr, int radius)
    {
        var scene = NanoScene.Example with
        {
            Structures = [NanoStructure.Pillars with { Radius = radius }],
            IncidenceDegrees = 30,
            AzimuthDegrees = 90,
            SubpixelInterfaces = order > 5
        };
        var cell = new NanoUnitCell(scene);
        var solver = order > 5 ? NanoRcwa.CutoffBasis(cell, order) : new NanoRcwa(cell, order);
        var power = solver.Sample(nm).Polarized!;
        Assert.Equal(pt, power.PT, tolerance: 1e-10);
        Assert.Equal(pr, power.PR, tolerance: 1e-10);
        Assert.Equal(st, power.ST, tolerance: 1e-10);
        Assert.Equal(sr, power.SR, tolerance: 1e-10);
    }

    [Fact]
    public void MagneticModesSolveANonHermitianComplexSystem()
    {
        var op = new RcwaMatrix(9);
        for (int i = 0; i < op.Size; i++)
            for (int j = 0; j < op.Size; j++)
                op[i, j] = new Complex(Math.Sin(i + 3 * j * j) + (i == j ? i : 0), Math.Cos(i * i - 2 * j));
        var (values, basis) = op.Modes(default);
        var images = op * basis;
        for (int j = 0; j < op.Size; j++)
        {
            double norm = 0;
            for (int i = 0; i < op.Size; i++)
            {
                norm += Math.Pow(basis[i, j].Magnitude, 2);
                Assert.InRange((images[i, j] - values[j] * basis[i, j]).Magnitude, 0, 1e-11);
            }
            Assert.Equal(1, norm, 11);
        }
        Assert.Throws<OperationCanceledException>(() => op.Modes(new CancellationToken(true)));
    }

    [Fact]
    public void DegenerateAndEvanescentModesOfHomogeneousLayerRemainFinite()
    {
        // Put a uniform silica layer in a periodic cell whose first
        // internal order is exactly tangent. The motif is also silica.
        const int nm = 600;
        double index = Math.Sqrt(NanoOpticalConstants.Permittivity(NanoMaterial.Silica, nm).Real);
        var plate = NanoScene.Example with { Structures = [] };
        var post = NanoStructure.Pillars with
        {
            PitchX = nm / index,
            PitchY = nm / index,
            Z = -100,
            Height = 100,
            Material = NanoMaterial.Silica
        };
        var embedded = plate with { Structures = [post] };
        double T(NanoScene s) => new NanoRcwa(new NanoUnitCell(s), 2).Sample(nm).Transmission;
        Assert.Equal(T(plate), T(embedded), 9);
    }
}

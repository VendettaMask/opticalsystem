using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoModalTests
{
    // Unmodified S4 7fd00a2. See validation/rechecks/2026-12-27/micro-s4-rcwa/orders.lua.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OffsetPatternedLayersMatchS4ByOrderAtConicalIncidence(bool ridge)
    {
        var top = NanoStructure.Pillars with
        {
            Shape = NanoShape.Box, Width = 360, Length = ridge ? 660 : 240,
            Height = 90, Z = 175, PitchX = 800, PitchY = 660
        };
        var bottom = top with
        {
            Shape = ridge ? NanoShape.Box : NanoShape.Cylinder, Material = NanoMaterial.Silica,
            X = 105, Y = ridge ? 0 : -70, Z = 65, Width = 230, Radius = 115, Height = 130
        };
        var scene = NanoScene.Example with { IncidenceDegrees = 22, AzimuthDegrees = 31, Structures = [top, bottom] };
        var orders = new NanoRcwa(new NanoUnitCell(scene), ridge ? 5 : 3).Orders(574);
        Assert.All(orders, pol => Assert.Equal(ridge ? 2 : 4, pol.Length));
        void Check(int m, int n, double pt, double pr, double st, double sr)
        {
            var p = orders[0].Single(o => o.M == m && o.N == n);
            var s = orders[1].Single(o => o.M == m && o.N == n);
            Assert.Equal(pt, p.Transmission, tolerance: 1e-10);
            Assert.Equal(pr, p.Reflection, tolerance: 1e-10);
            Assert.Equal(st, s.Transmission, tolerance: 1e-10);
            Assert.Equal(sr, s.Reflection, tolerance: 1e-10);
        }
        if (ridge)
        {
            Check(0, 0, .48979903121952723, .16209782058848532, .38597600337806803, .065326666780203588);
            Check(-1, 0, .20166501541739831, .14643811078019012, .29920036595832483, .24949693305736673);
        }
        else
        {
            Check(0, 0, .52703815617768079, .040120705876331389, .67815006159074731, .084777105712289386);
            Check(-1, 0, .068418753625397524, .22783440449126083, .033071025371875867, .037517399753315778);
            Check(0, -1, .029620887587649507, .030241719135416515, .030416238754900841, .045610960790566382);
            Check(-1, -1, .021694952069510935, .0550303279552498, .034457783724859123, .055999356674135956);
        }
    }

    [Fact]
    public void PivotedFactorsAreReusableForVectorsAndMultipleRightHandSides()
    {
        var matrix = new RcwaMatrix(7);
        for (int j = 0; j < matrix.Size; j++)
        {
            matrix[(j + 3) % matrix.Size, j] = new Complex(3 + j, j - 2);
            matrix[j, j] = j == 0 ? 0 : new Complex(.2, -.3);
        }
        var factors = matrix.Factor(default);
        var product = matrix * factors.Solve(RcwaMatrix.Identity(7), default);
        for (int i = 0; i < matrix.Size; i++)
            for (int j = 0; j < matrix.Size; j++)
                Assert.InRange((product[i, j] - (i == j ? 1 : 0)).Magnitude, 0, 1e-13);
        Complex[] x = [3, -2, 4, Complex.ImaginaryOne, 0, 1, -3];
        var b = matrix.Multiply(x);
        factors.Solve(b);
        for (int i = 0; i < x.Length; i++) Assert.InRange((x[i] - b[i]).Magnitude, 0, 1e-13);
        Assert.Throws<ArithmeticException>(() => new RcwaMatrix(3).Factor(default));
    }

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
    public void GroupedRightHandSidesMatchSingleColumnOperationsIncludingTheTail()
    {
        const int n = 513;
        var a = new RcwaMatrix(n);
        var x = new RcwaMatrix(n);
        for (int k = 0; k < n; k++)
        {
            a[(k + 3) % n, k] = new Complex(3, k % 7 - 3);
            a[k, k] = new Complex(.125, -.25);
            a[(k + 5) % n, k] = new Complex(-.07, .02);
            for (int i = 0; i < n; i++) x[i, k] = new Complex((i + k) % 11, (i - k) % 5);
        }
        var lu = a.Factor(default);
        var b = a * x;
        var restored = lu.Solve(b, default);
        foreach (int k in new[] { 0, 1, 7, 8, 511, 512 })
        {
            var v = a.Multiply(Enumerable.Range(0, n).Select(i => x[i, k]).ToArray());
            for (int i = 0; i < n; i++) Assert.Equal(v[i], b[i, k]);
            lu.Solve(v);
            for (int i = 0; i < n; i++)
            {
                Assert.Equal(v[i], restored[i, k]);
                Assert.InRange((v[i] - x[i, k]).Magnitude, 0, 1e-12);
            }
        }
        var stop = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => a.Multiply(x, stop));
        Assert.Throws<OperationCanceledException>(() => lu.Solve(b, stop));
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

    [Theory]
    [InlineData(1)]
    [InlineData(1e-180)]
    [InlineData(1e180)]
    public void RightEigenvectorsSurviveBalancingAndIsolatedRowAndColumnPermutations(double scale)
    {
        var a = new RcwaMatrix(6);
        for (int i = 0; i < a.Size; i++)
            for (int j = 0; j < a.Size; j++)
                if (i == j || (i != 2 && j != 4))
                    a[i, j] = new Complex(i == j ? i + 2 : Math.Cos(i - 2 * j), Math.Sin(i * j + 3));
        var (values, vectors) = a.Scale(scale).Modes(default);
        var images = a * vectors;
        for (int j = 0; j < a.Size; j++)
            for (int i = 0; i < a.Size; i++)
                Assert.InRange((images[i, j] - values[j] / scale * vectors[i, j]).Magnitude, 0, 1e-11);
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

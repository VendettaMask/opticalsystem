using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class IrregularSurfaceDerivativeTests
{
    [Fact]
    public void UntiltedIrregularSagMatchesAnIndependentlyExpandedPolynomial()
    {
        var irregular = new OpticalSurface { Geometry = new IrregularGeometry(double.PositiveInfinity, 0, 2, 0, 0, 0, 0, .2, .3, -.1, 0) };
        var polynomial = new OpticalSurface
        {
            Geometry = new PolynomialGeometry(new Dictionary<(int, int), double>
            { [(4, 0)] = .0125, [(2, 2)] = .025, [(0, 4)] = .0125, [(0, 2)] = .075, [(2, 1)] = -.0125, [(0, 3)] = -.0125 })
        };
        foreach (var (x, y) in new[] { (0d, 0d), (1, -2), (-.7, 1.1), (1.3, .4) })
        {
            var expected = SurfaceDifferentialMetrics.At(polynomial, x, y);
            var actual = SurfaceDifferentialMetrics.At(irregular, x, y);
            Assert.InRange(actual.Dx - expected.Dx, -1e-13, 1e-13);
            Assert.InRange(actual.Dy - expected.Dy, -1e-13, 1e-13);
            Assert.InRange(actual.Dxx - expected.Dxx, -1e-13, 1e-13);
            Assert.InRange(actual.Dxy - expected.Dxy, -1e-13, 1e-13);
            Assert.InRange(actual.Dyy - expected.Dyy, -1e-13, 1e-13);
        }
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(.1, 0, 0)]
    [InlineData(8, -12, 37)]
    [InlineData(-17, 9, -54)]
    public void DecenteredTiltedConicAndPerturbationsMatchTheIndependentGeometryNormals(double tiltX, double tiltY, double angle)
    {
        var geometry = new IrregularGeometry(-100, -.4, 6, -1.1, .7, tiltX, tiltY, .02, -.03, .01, angle);
        var surface = new OpticalSurface { Geometry = geometry };
        const double h = .001;
        (double X, double Y) Slope(double x, double y)
        {
            var normal = geometry.SurfaceNormal(new Vector3D(x, y, geometry.Sag(x, y)));
            return (-normal.X / normal.Z, -normal.Y / normal.Z);
        }
        double Derivative(Func<double, double> f, double t) => (f(t - 2 * h) - 8 * f(t - h) + 8 * f(t + h) - f(t + 2 * h)) / (12 * h);
        foreach (var (x, y) in new[] { (0d, 0d), (1, -2), (-3, 1.3) })
        {
            var d = SurfaceDifferentialMetrics.At(surface, x, y); var first = Slope(x, y);
            Assert.InRange(d.Dx - first.X, -1e-11, 1e-11); Assert.InRange(d.Dy - first.Y, -1e-11, 1e-11);
            Assert.InRange(d.Dxx - Derivative(t => Slope(t, y).X, x), -1e-8, 1e-8);
            Assert.InRange(d.Dxy - Derivative(t => Slope(x, t).X, y), -1e-8, 1e-8);
            Assert.InRange(d.Dxy - Derivative(t => Slope(t, y).Y, x), -1e-8, 1e-8);
            Assert.InRange(d.Dyy - Derivative(t => Slope(x, t).Y, y), -1e-8, 1e-8);
        }
    }
}

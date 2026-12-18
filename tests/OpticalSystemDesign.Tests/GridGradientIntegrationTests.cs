using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Propagation;

namespace OpticalSystemDesign.Tests;

public sealed class GridGradientIntegrationTests
{
    private static GridGradientIndexProfile Grid(bool uniform = false)
    {
        const int n = 6;
        var coefficients = new double[n * n * n * 11];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                for (var k = 0; k < n; k++)
                {
                    var offset = ((i * n + j) * n + k) * 11;
                    coefficients[offset] = uniform ? 1.5 : 1.4 + .001 * i * j * k - .003 * k * k;
                    if (!uniform) coefficients[offset + 2] = .002 + .001 * j;
                }
        return new(n, n, n, new(-.5, -.5, 0), new(.2, .2, .2), coefficients);
    }

    [Fact]
    public void VolumeAndInterfaceUseTheSameDomainAndScalarTensorOrder()
    {
        var grid = Grid();
        foreach (var wavelength in new[] { 450d, 625d })
            foreach (var x in new[] { -.5, -.21, 0, .105, .5 })
                foreach (var y in new[] { -.41, 0, .5 })
                    foreach (var z in new[] { 0d, .03, .5, 1, Math.BitIncrement(1d) })
                    {
                        var point = new Vector3D(x, y, z);
                        Assert.True(grid.TryPropagationSample(point, wavelength, out var volume));
                        Assert.Equal(grid.InterfaceRefractiveIndex(point, wavelength), volume.Index);
                        Assert.Equal(grid.Evaluate(point, wavelength).Gradient, volume.Gradient);
                    }
        foreach (var point in new[] { new Vector3D(-.50001, 0, 0), new(0, .50001, 0), new(0, 0, 1.00001) })
        {
            Assert.False(grid.TryPropagationSample(point, 550, out _));
            Assert.Throws<SpatialIndexDomainException>(() => grid.InterfaceRefractiveIndex(point, 550));
            Assert.Throws<SpatialIndexDomainException>(() => grid.Evaluate(point, 550));
            Assert.Throws<SpatialIndexDomainException>(() => grid.PropagationSample(point, 550));
        }
    }

    [Fact]
    public void ShiftedRectangularGridRetainsScalarIndexOrderAcrossWavelengthEvictions()
    {
        const int nx = 9, ny = 8, nz = 6;
        var origin = new Vector3D(-.69, -.38, -.2);
        var spacing = new Vector3D(.19, .112, .035);
        var coefficients = new double[nx * ny * nz * 11];
        for (var i = 0; i < nx; i++)
            for (var j = 0; j < ny; j++)
                for (var k = 0; k < nz; k++)
                {
                    var offset = ((i * ny + j) * nz + k) * 11;
                    coefficients[offset] = 1.25 + (i * i * j + 3 * j * k) * .00045;
                    coefficients[offset + 2] = .05 + .001 * i + .002 * j;
                }
        var grid = new GridGradientIndexProfile(nx, ny, nz, origin, spacing, coefficients);
        foreach (var wave in new[] { 420d, 471, 535, 589, 650, 700, 420 })
            foreach (var x in new[] { origin.X, -.372, -.12, 0, .23, .61, origin.X + spacing.X * (nx - 1) })
                foreach (var y in new[] { origin.Y, -.227, -.01, 0, .091, origin.Y + spacing.Y * (ny - 1) })
                {
                    // At the first axial node the cubic axial interpolant returns
                    // the actual node value. Sum the transverse basis independently.
                    var (sx, bx) = Weights(x, origin.X, spacing.X, nx);
                    var (sy, by) = Weights(y, origin.Y, spacing.Y, ny);
                    var expected = 0d;
                    for (var a = 0; a < 4; a++)
                        for (var b = 0; b < 4; b++)
                        {
                            var at = ((sx + a) * ny + sy + b) * nz * 11;
                            var value = coefficients[at] + Math.Sqrt(coefficients[at + 2] * (wave * wave * 1e-6));
                            expected += bx[a] * by[b] * value;
                        }
                    var point = new Vector3D(x, y, origin.Z);
                    var sample = grid.PropagationSample(point, wave);
                    Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(sample.Index));
                    Assert.Equal(grid.Evaluate(point, wave).Gradient, sample.Gradient);
                }

        static (int Start, double[] Weights) Weights(double point, double origin, double step, int count)
        {
            var start = Math.Clamp((int)Math.Floor(point / step) - (int)(origin / step) - (point > 0 ? 0 : 1), 0, count - 4);
            var u = Math.Clamp((point - origin) / step, 0, count - 1);
            var cell = Math.Min((int)u, count - 2);
            var t = u - cell;
            var s = 1 - t;
            int[,] curvature = { { 0, 0, 0, 0 }, { 4, -9, 6, -1 }, { -1, 6, -9, 4 }, { 0, 0, 0, 0 } };
            var segment = cell - start;
            var values = new double[4];
            for (var k = 0; k < 4; k++)
            {
                var linear = k == segment ? s : k == segment + 1 ? t : 0;
                values[k] = linear + ((s * s * s - s) * curvature[segment, k] +
                    (t * t * t - t) * curvature[segment + 1, k]) / 15;
            }
            return (start, values);
        }
    }

    [Fact]
    public void WavelengthReuseKeepsConstantSchottTermsAndDomainChecks()
    {
        var coefficients = Grid(uniform: true).Values.ToArray();
        for (var i = 0; i < coefficients.Length; i += 11)
            coefficients[i + 1] = .01 + .00001 * i;
        var grid = new GridGradientIndexProfile(6, 6, 6, new(-.5, -.5, 0), new(.2, .2, .2), coefficients);
        var point = new Vector3D(.137, -.08, .33);
        var expected = grid.PropagationSample(point, 550);
        Assert.NotEqual(Vector3D.Zero, expected.Gradient);
        Parallel.For(0, 128, i =>
            Assert.Equal(expected, grid.PropagationSample(point, 410 + 35 * (i % 9))));
        Assert.Throws<SpatialIndexDomainException>(() => grid.PropagationSample(point, double.Epsilon));
        Assert.Throws<SpatialIndexDomainException>(() => grid.InterfaceRefractiveIndex(point, double.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Evaluate(point, double.NaN));
        Assert.Equal(expected, grid.PropagationSample(point, 550));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void SingleDispersiveNodePreventsCrossWavelengthReuse(int coefficient)
    {
        var coefficients = Grid(uniform: true).Values.ToArray();
        coefficients[coefficients.Length - 11 + coefficient] = .001;
        var origin = new Vector3D(-.5, -.5, 0);
        var spacing = new Vector3D(.2, .2, .2);
        var grid = new GridGradientIndexProfile(6, 6, 6, origin, spacing, coefficients);
        var point = new Vector3D(.5, .5, 1);
        var waves = Enumerable.Range(0, 9).Select(i => 410d + 35 * i).ToArray();
        var expected = waves.Select(w => new GridGradientIndexProfile(6, 6, 6, origin, spacing, coefficients)
            .PropagationSample(point, w)).ToArray();
        Assert.Equal(waves.Length, expected.Select(sample => sample.Index).Distinct().Count());
        Parallel.For(0, 72, i =>
        {
            var j = i % waves.Length;
            Assert.Equal(expected[j], grid.PropagationSample(point, waves[j]));
        });
    }

    [Fact]
    public void AcceptedStepsShareOnlyTheCommonEndpointDerivative()
    {
        var grid = Grid(uniform: true);
        var trace = GradientIndexRayIntegrator.TraceDistance(grid, CoordinateSystem.Global, Vector3D.Zero,
            new(0, 0, 1), 550, .5, new(MaximumStep: .125, RetainPath: true));
        Assert.Equal(4, trace.IntegrationAttempts);
        Assert.Equal(5, trace.Path.Count);
        Assert.Equal(1 + 6 * trace.IntegrationAttempts, trace.DifferentialEvaluations);
        Assert.Equal(.75, trace.End.OpticalPathLength, 12);
        Assert.Equal(.5, trace.End.Position.Z, 12);
    }

    [Fact]
    public void OvershootIsRejectedWithoutClampingTheRayOrRelaxingItsTolerance()
    {
        var grid = Grid(uniform: true);
        var settings = new GradientIndexIntegrationOptions(MaximumStep: 1.2, RetainPath: true);
        var trace = GradientIndexRayIntegrator.TraceToSurface(grid, CoordinateSystem.Global, Vector3D.Zero,
            new(0, 0, 1), 550, new PlaneGeometry(), new CoordinateSystem(new(0, 0, 1)), 2, settings);
        Assert.Equal(GradientIndexTermination.SurfaceReached, trace.Termination);
        Assert.True(trace.IntegrationAttempts > 2 * (trace.Path.Count - 1));
        Assert.InRange(Math.Abs(trace.End.Position.Z - 1), 0, settings.SurfaceTolerance);
        Assert.InRange(Math.Abs(trace.End.OpticalPathLength - 1.5), 0, 1.5 * settings.SurfaceTolerance);
        Assert.Throws<InvalidOperationException>(() => GradientIndexRayIntegrator.TraceDistance(
            grid, CoordinateSystem.Global, Vector3D.Zero, new(0, 0, 1), 550, 1.1, settings));
        Assert.Throws<OperationCanceledException>(() => GradientIndexRayIntegrator.TraceDistance(
            grid, CoordinateSystem.Global, Vector3D.Zero, new(0, 0, 1), 550, 1, settings, new(true)));
    }
}

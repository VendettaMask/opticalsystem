using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Tests;

public sealed class InequalityStepScaleTests
{
    [Theory]
    [InlineData(1e-12)]
    [InlineData(1)]
    [InlineData(1e12)]
    public void CoordinateScalePreservesTheConstrainedLeastSquaresSolution(double scale)
    {
        var result = InequalityLeastSquaresStep.Solve(new double[,] { { 1, 0 }, { 0, 1 } },
            [-scale, -2 * scale], new double[,] { { 1, 0 }, { 0, 1 }, { 1, 1 } },
            [.2 * scale, .3 * scale, .4 * scale], .001);
        Assert.True(result.Converged);
        Assert.InRange(Math.Abs(result.Step[0] / scale - .1), 0, 1e-10);
        Assert.InRange(Math.Abs(result.Step[1] / scale - .3), 0, 1e-10);
        Assert.InRange(result.MaximumViolation / scale, 0, 1e-12);
    }

    [Fact]
    public void SmallNonlinearRemainderReceivesARealFeasibilityCorrection()
    {
        static InequalityLinearization Circle(double[] point, bool derivatives) => new(
            [point[0] * point[0] + point[1] * point[1] - 1],
            derivatives ? new double[,] { { 2 * point[0], 2 * point[1] } } : null);
        var result = NonlinearInequalityCorrection.Correct([1, 0], [1, 1e-4], [.9, -.1], [1.1, .1], Circle);
        Assert.True(result.InitialViolation > 0);
        Assert.True(result.Point[0] < 1);
        Assert.True(result.FinalViolation <= 0);
        Assert.InRange(result.Iterations, 1, 2);
    }
}

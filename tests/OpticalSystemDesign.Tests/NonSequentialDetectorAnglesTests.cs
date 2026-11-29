using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialDetectorAnglesTests
{
    [Fact]
    public void CompoundTiltUsesPolarProjection()
    {
        var projected = NonSequentialDetectorAngles.Project(new Vector3D(1, 1, 1));
        var expected = Math.Acos(1 / Math.Sqrt(3)) * 180 / Math.PI / Math.Sqrt(2);
        Assert.Equal(expected, projected.X, 12);
        Assert.Equal(expected, projected.Y, 12);
        Assert.Equal(projected, NonSequentialDetectorAngles.Project(new Vector3D(1, 1, -1)));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(7, 9)]
    [InlineData(64, 64)]
    public void FullAngularGridCoversExactlyOneHemisphere(int nx, int ny)
    {
        var detector = new DetectorRectangleParameters(PixelsX: nx, PixelsY: ny);
        double total = 0;
        for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
                total += NonSequentialDetectorAngles.PixelSolidAngle(detector, x, y);
        Assert.InRange(Math.Abs(total - 2 * Math.PI), 0, 1e-11);
    }

    [Fact]
    public void CroppedAngularRangeAndCornerPixelsRetainTheirPhysicalArea()
    {
        var detector = new DetectorRectangleParameters(PixelsX: 1, PixelsY: 1)
        { AngularXMinDegrees = 0, AngularYMinDegrees = 0 };
        Assert.InRange(Math.Abs(NonSequentialDetectorAngles.PixelSolidAngle(detector, 0, 0) - Math.PI / 2), 0, 1e-12);
        var outside = detector with { AngularXMinDegrees = 80, AngularYMinDegrees = 80 };
        Assert.Equal(0, NonSequentialDetectorAngles.PixelSolidAngle(outside, 0, 0));
    }
}

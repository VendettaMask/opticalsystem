namespace OpticalSystemDesign.Core.NonSequential;

internal static class NonSequentialConeSampling
{
    private static readonly double FourthRootOfMachineEpsilon = Math.Sqrt(Math.Sqrt(Math.BitIncrement(1.0) - 1.0));

    internal static bool RequiresHalfAngle(double radians) => radians > 0 && radians < FourthRootOfMachineEpsilon;

    internal static bool RequiresHalfAngle(NonSequentialObjectParameters parameters)
    {
        var degrees = parameters switch
        {
            SourcePointParameters { Photometry: null } point => point.ConeHalfAngleDegrees,
            SourceRectangleParameters { AngularDistribution: NonSequentialSurfaceSourceAngularDistribution.LegacyUniformCone } rectangle
                => rectangle.AngularHalfAngleDegrees,
            SourceEllipseParameters { AngularDistribution: NonSequentialSurfaceSourceAngularDistribution.LegacyUniformCone } ellipse
                => ellipse.AngularHalfAngleDegrees,
            SourceVolumeRectangleParameters { AngularDistribution: NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone } volume
                => volume.AngularHalfAngleDegrees,
            SourceVolumeEllipseParameters { AngularDistribution: NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone } volume
                => volume.AngularHalfAngleDegrees,
            SourceVolumeCylinderParameters { AngularDistribution: NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone } volume
                => volume.AngularHalfAngleDegrees,
            _ => 0
        };
        return RequiresHalfAngle(degrees * Math.PI / 180);
    }
}

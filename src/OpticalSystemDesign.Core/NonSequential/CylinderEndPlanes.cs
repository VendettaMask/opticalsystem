using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record CylinderEndPlanes(double FrontTiltXDegrees = 0, double FrontTiltYDegrees = 0,
    double BackTiltXDegrees = 0, double BackTiltYDegrees = 0)
{
    internal Vector3D FrontSlope => new(Math.Tan(FrontTiltXDegrees * Math.PI / 180), Math.Tan(FrontTiltYDegrees * Math.PI / 180), 0);
    internal Vector3D BackSlope => new(Math.Tan(BackTiltXDegrees * Math.PI / 180), Math.Tan(BackTiltYDegrees * Math.PI / 180), 0);
    internal void Validate(double radius, double length)
    {
        if (new[] { FrontTiltXDegrees, FrontTiltYDegrees, BackTiltXDegrees, BackTiltYDegrees }
            .Any(x => !double.IsFinite(x) || Math.Abs(x) >= 90)) throw new InvalidDataException("圆柱端面倾斜必须为 -90° 到 90° 内的有限值。");
        if (radius * (BackSlope - FrontSlope).Length >= length) throw new InvalidDataException("圆柱的前后端面相交。");
    }
}

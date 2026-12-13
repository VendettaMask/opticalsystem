using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Rigid ring/arc placements in the array's own frame; dimensions are millimeters and degrees.</summary>
public sealed record RingArrayLayout(int Mode, double Radius, double Alpha, double Beta,
    double Gamma, double Delta, double Epsilon)
{
    // Native ring instances can share the template's homogeneous optical medium.
    // Default and previously saved layouts retain the strict separation contract.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SharedLensMedium { get; init; }

    internal IReadOnlyList<CoordinateSystem> CreatePlacements(int count)
    {
        if (Mode is not (0 or 1) || count is < 1 or > 1000
            || new[] { Radius, Alpha, Beta, Gamma, Delta, Epsilon }.Any(v => !double.IsFinite(v))
            || Mode == 1 && Radius == 0 || Epsilon != 0 && Delta < 0)
            throw new InvalidDataException("环形阵列需要有效模式、有限参数和非退化参考球；阶跃半径暂不支持反向绕转。");
        var frames = new CoordinateSystem[count];
        for (var k = 0; k < count; k++)
        {
            var arc = k * Delta / count;
            var theta = Gamma + arc;
            var around = new CoordinateSystem(Vector3D.Zero, RotationZDegrees: theta);
            var alpha = new CoordinateSystem(Vector3D.Zero, RotationZDegrees: Alpha);
            Vector3D position;
            Matrix3x3 orientation;
            if (Mode == 0)
            {
                // The native spiral uses its absolute clock angle for the
                // continuous radial term, including a nonzero starting azimuth.
                var radius = Radius + Beta * theta + Epsilon * Math.Floor(arc / 360);
                position = around.ToGlobalDirection(new(radius, 0, 0));
                orientation = around.RotationMatrix() * alpha.RotationMatrix();
            }
            else
            {
                var beta = Beta * Math.PI / 180;
                position = around.ToGlobalDirection(new(Math.Abs(Radius) * Math.Sin(beta), 0, Radius * (1 - Math.Cos(beta))));
                var tilt = new CoordinateSystem(Vector3D.Zero, RotationYDegrees: -Math.Sign(Radius) * Beta);
                orientation = around.RotationMatrix() * tilt.RotationMatrix() * alpha.RotationMatrix();
            }
            if (!double.IsFinite(position.Length) || position.Length > 1e9)
                throw new InvalidDataException("环形阵列坐标超过有效范围。");
            frames[k] = CoordinateSystem.FromRotation(position, orientation);
        }
        return Array.AsReadOnly(frames);
    }
}

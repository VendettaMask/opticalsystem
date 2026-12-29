using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Tolerancing;

internal sealed class MechanicalGeometryException(string message) : ArgumentException(message);

/// <summary>Roll about a face's centre of curvature. Runout is read on the other face
/// at a fixed pair of transverse coordinates, not on the moving rim.</summary>
public static class RollGeometry
{
    public static Vector3D Center(OpticalSurface face)
    {
        if (face.IsPlane || !double.IsFinite(face.Radius))
            throw new MechanicalGeometryException("滚转支点面必须有有限的曲率中心。");
        return face.CoordinateSystem.ToGlobalPoint(new(0, 0, face.Radius));
    }

    internal static CoordinateSystem Rotate(CoordinateSystem pose, ElementAlignmentPerturbation row,
        AlignmentSample sample, OpticalSurface front, OpticalSurface rear, Vector3D pivot)
    {
        var read = row.RollSurface == row.First ? rear : front;
        var x = row.Axis is ElementAlignmentAxis.RollX or ElementAlignmentAxis.RollRunoutX;
        var azimuth = row.IsRadial ? sample.Azimuth : x ? 0 : Math.PI / 2;
        var roll = row.RollSurface == row.First ? front : rear;
        var angle = row.IsRunout ? RunoutAngle(read, pivot, sample.Value, azimuth)
            : Math.Sign(roll.Radius) * sample.Value;
        // In OpticStudio 26.1 a live F/# solve on the roll face uses the
        // opposite tilt sense to the signed indicator reading. Fixed radii
        // follow the slope of the projected edge-height difference.
        if (row.IsRunout && roll.ParaxialSolves?.FNumber is not null)
            angle = -Math.CopySign(angle, sample.Value);
        var (sin, cos) = Math.SinCos(azimuth);
        if (!row.IsRadial)
            return x ? pose with { RotationYDegrees = -angle } : pose with { RotationXDegrees = angle };
        // Rotate about the transverse axis perpendicular to the sampled meridian.
        var a = angle * Math.PI / 180;
        return pose with
        {
            RotationXDegrees = Math.Atan2(sin * Math.Sin(a), Math.Cos(a)) * 180 / Math.PI,
            RotationYDegrees = -Math.Asin(cos * Math.Sin(a)) * 180 / Math.PI
        };
    }

    public static double RunoutAngle(OpticalSurface read, Vector3D pivot, double target, double azimuth)
    {
        if (target == 0) return 0;
        var radius = read.SemiDiameter;
        var z0 = read.CoordinateSystem.ToLocalPoint(pivot).Z;
        if (!(radius > 0) || !double.IsFinite(z0)) throw new MechanicalGeometryException("滚转读数面缺少有效通光半径。");
        var (uy, ux) = Math.SinCos(azimuth);
        double Sag(double r) => read.Geometry.Sag(r * ux, r * uy);
        // Invert the projection along the readout axis in the local meridional plane.
        double Height(double r, double sin, double cos)
        {
            double h = Sag(r);
            for (int j = 0; j < 30; j++)
            {
                var t = r * cos + (h - z0) * sin;
                var next = z0 + (Sag(t) - z0 + r * sin) / cos;
                if (Math.Abs(next - h) <= 2e-13 * (1 + Math.Abs(h))) return next;
                h = next;
            }
            throw new MechanicalGeometryException("滚转后读数点超出曲面，无法计算跳动。");
        }
        double Difference(double angle)
        {
            var (sin, cos) = Math.SinCos(angle);
            return Height(radius, sin, cos) - Height(-radius, sin, cos);
        }
        var angle = 0.0;
        for (int i = 0; i < 16; i++)
        {
            var error = Difference(angle) - target;
            if (Math.Abs(error) < 1e-11) return angle * 180 / Math.PI;
            var derivative = (Difference(angle + 1e-6) - Difference(angle - 1e-6)) / 2e-6;
            if (!double.IsFinite(derivative) || Math.Abs(derivative) < 1e-8) break;
            angle -= error / derivative;
            if (Math.Abs(angle) >= Math.PI / 2) break;
        }
        throw new MechanicalGeometryException("无法将滚转跳动转换为角度，请检查两面曲率和跳动上下限。");
    }
}

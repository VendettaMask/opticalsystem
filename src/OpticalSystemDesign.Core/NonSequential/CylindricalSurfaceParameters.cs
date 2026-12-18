using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Rectangular vertex-branch conic in YZ or XZ, extruded along the other axis.</summary>
public sealed record CylindricalSurfaceParameters(double Radius = 5, double Conic = -1,
    double HalfWidthX = 10, double HalfWidthY = 5,
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Reflective) : NonSequentialObjectParameters
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CurvedAlongX { get; init; }
    private double HalfSpan => CurvedAlongX ? HalfWidthX : HalfWidthY;
    internal double Sag(double y) => Radius == 0 ? 0 : y * y / Radius /
        (1 + Math.Sqrt(1 - (1 + Conic) * y * y / (Radius * Radius)));
    [JsonIgnore] internal double EdgeSag => Sag(HalfSpan);
    internal void Validate()
    {
        if (new[] { Radius, Conic, HalfWidthX, HalfWidthY, EdgeSag }.Any(v => !double.IsFinite(v))
            || HalfWidthX <= 0 || HalfWidthY <= 0 || Behavior is not (NonSequentialSurfaceBehavior.Reflective or NonSequentialSurfaceBehavior.Absorbing)
            || Radius != 0 && (1 + Conic) * HalfSpan * HalfSpan >= Radius * Radius)
            throw new InvalidDataException("柱面口径、曲率或交互无效。");
    }
    internal Vector3D[][] Faces()
    {
        Vector3D Point(double x, int j)
        {
            var s = HalfSpan * (2d * j / 64 - 1);
            return CurvedAlongX ? new(s, x < 0 ? HalfWidthY : -HalfWidthY, Sag(s)) : new(x, s, Sag(s));
        }
        return Enumerable.Range(0, 64).Select(j => new[] { Point(-HalfWidthX,j), Point(HalfWidthX,j),
            Point(HalfWidthX,j+1), Point(-HalfWidthX,j+1) }).ToArray();
    }
}

public sealed partial class NonSequentialDocumentTracer
{
    private static LocalHit? IntersectCylindricalSurface(Vector3D origin, Vector3D direction, CylindricalSurfaceParameters p)
    {
        var c = p.Radius == 0 ? 0 : 1 / p.Radius; var k = 1 + p.Conic;
        var a = p.CurvedAlongX ? origin.X : origin.Y;
        var b = p.CurvedAlongX ? direction.X : direction.Y;
        var roots = c == 0 ? (direction.Z == 0 ? [] : new[] { -origin.Z / direction.Z })
            : CylindricalRoots(c * (b * b + k * direction.Z * direction.Z),
                2 * (c * (a * b + k * origin.Z * direction.Z) - direction.Z),
                c * (a * a + k * origin.Z * origin.Z) - 2 * origin.Z);
        foreach (var t in roots.Where(t => double.IsFinite(t) && t > OriginOffset).Order())
        {
            var h = origin + t * direction;
            if (Math.Abs(h.X) > p.HalfWidthX || Math.Abs(h.Y) > p.HalfWidthY
                || Math.Abs(h.Z - p.Sag(p.CurvedAlongX ? h.X : h.Y)) > OriginOffset * Math.Max(1, Math.Abs(h.Z))) continue;
            var normal = Normalize(new(p.CurvedAlongX ? -c * h.X : 0, p.CurvedAlongX ? 0 : -c * h.Y, 1 - k * c * h.Z));
            return new(h, normal, 1, Dot(direction, normal) < 0, false);
        }
        return null;
    }

    private static double[] CylindricalRoots(double a, double b, double c)
    {
        if (a == 0) return b == 0 ? [] : [-c / b];
        var discriminant = b * b - 4 * a * c;
        if (discriminant < 0) return [];
        if (discriminant == 0) return [-b / (2 * a)];
        // The near-vertex root remains accurate for nearly flat cylinders.
        var q = -.5 * (b + Math.CopySign(Math.Sqrt(discriminant), b));
        return [q / a, c / q];
    }
}

using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record TorusSurfaceParameters(double MajorRadius = 10, double MinorRadius = 2,
    double StartDegrees = 0, double StopDegrees = 360,
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Reflective, int ArcSegments = 72, int TubeSegments = 32) : NonSequentialObjectParameters
{
    public bool Solid { get; init; }
    public string Material { get; init; } = "Air";

    internal void Validate()
    {
        if (!(MajorRadius > MinorRadius && MinorRadius > 0 && double.IsFinite(MajorRadius)
            && StartDegrees >= 0 && StopDegrees <= 360 && StartDegrees < StopDegrees && ArcSegments is >= 1 and <= 4096 && TubeSegments is >= 3 and <= 4096
            && (long)ArcSegments * TubeSegments <= 100000 && Enum.IsDefined(Behavior)))
            throw new InvalidDataException("圆环面半径或角度范围无效。");
    }

    internal Vector3D[][] Faces()
    {
        int slices = ArcSegments, sides = TubeSegments;
        Vector3D Point(int i, int j)
        {
            var a = (StartDegrees + (StopDegrees - StartDegrees) * i / slices) * Math.PI / 180;
            var b = Math.PI / 2 + 2 * Math.PI * (j % sides) / sides;
            var r = MajorRadius + MinorRadius * Math.Cos(b);
            return new(r * Math.Sin(a), MinorRadius * Math.Sin(b), r * Math.Cos(a));
        }
        var faces = new List<Vector3D[]>();
        if (Solid && StopDegrees - StartDegrees < 360)
        {
            faces.Add(Enumerable.Range(0, sides).Select(j => Point(0, j)).Reverse().ToArray());
            faces.Add(Enumerable.Range(0, sides).Select(j => Point(slices, j)).ToArray());
        }
        for (int i = 0; i < slices; i++)
            for (int j = 0; j < sides; j++) faces.Add([Point(i, j), Point(i + 1, j), Point(i + 1, j + 1), Point(i, j + 1)]);
        return faces.ToArray();
    }
}

public sealed partial class NonSequentialDocumentTracer
{
    private static LocalHit? IntersectTorus(Vector3D origin, Vector3D direction, TorusSurfaceParameters torus)
    {
        // Center the polynomial at closest approach and scale by the bounding sphere.
        // The small root interval remains accurately representable even for distant rays.
        double extent = torus.MajorRadius + torus.MinorRadius, center = -Dot(origin, direction);
        var p = (origin + center * direction) / extent;
        double reach = 1 - Dot(p, p);
        if (reach < 0) return null;
        var high = Math.Sqrt(reach);
        double low = Math.Max(-high, (OriginOffset - center) / extent);
        if (low > high) return null;
        double r = torus.MajorRadius / extent, tube = torus.MinorRadius / extent;
        var k = Dot(p, p) + r * r - tube * tube;
        var s = 2 * Dot(p, direction);
        var e = 4 * r * r;
        double[] eq = [k*k-e*(p.X*p.X+p.Z*p.Z),2*k*s-2*e*(p.X*direction.X+p.Z*direction.Z),
            s*s+2*k-e*(direction.X*direction.X+direction.Z*direction.Z),2*s,1];
        LocalHit? nearest = null;
        double nearestDistance = double.PositiveInfinity;
        foreach (var root in RealRoots(eq, low, high))
        {
            var t = center + root * extent;
            if (!(t > OriginOffset)) continue;
            var h = origin + t * direction;
            double angle = Math.Atan2(h.X, h.Z) * 180 / Math.PI;
            if (angle < 0) angle += 360;
            if (angle < torus.StartDegrees - 1e-10 || angle > torus.StopDegrees + 1e-10) continue;
            var radial = Math.Sqrt(h.X * h.X + h.Z * h.Z);
            var normal = Normalize(new(h.X * (1 - torus.MajorRadius / radial), h.Y, h.Z * (1 - torus.MajorRadius / radial)));
            nearest = new(h, normal, 0, Dot(direction, normal) < 0, torus.Solid);
            nearestDistance = t;
            break;
        }
        if (torus.Solid && torus.StopDegrees - torus.StartDegrees < 360)
        {
            foreach (var (angle, sign, face) in new[] { (torus.StartDegrees, -1, 1), (torus.StopDegrees, 1, 2) })
            {
                var a = angle * Math.PI / 180;
                var capCenter = new Vector3D(torus.MajorRadius * Math.Sin(a), 0, torus.MajorRadius * Math.Cos(a));
                var normal = new Vector3D(sign * Math.Cos(a), 0, -sign * Math.Sin(a));
                var denominator = Dot(direction, normal);
                if (Math.Abs(denominator) < 1e-15) continue;
                var distance = Dot(capCenter - origin, normal) / denominator;
                var point = origin + distance * direction;
                if (distance <= OriginOffset || distance >= nearestDistance ||
                    Dot(point - capCenter, point - capCenter) > torus.MinorRadius * torus.MinorRadius) continue;
                nearest = new(point, normal, face, denominator < 0, true);
                nearestDistance = distance;
            }
        }
        return nearest;
    }

    // Critical points partition a polynomial into monotone intervals, including tangent roots.
    private static IEnumerable<double> RealRoots(double[] coefficients, double low, double high)
    {
        if (coefficients.Length == 2)
        {
            double x = -coefficients[0] / coefficients[1];
            if (x >= low && x <= high) yield return x;
            yield break;
        }
        var derivative = coefficients.Skip(1).Select((v, i) => v * (i + 1)).ToArray();
        double Value(double x)
        {
            var f = coefficients[^1];
            for (int i = coefficients.Length - 2; i >= 0; i--) f = Math.FusedMultiplyAdd(f, x, coefficients[i]);
            return f;
        }
        double a = low, fa = Value(low);
        var roundoff = 8 * 2.220446049250313e-16 * coefficients.Sum(Math.Abs);
        if (Math.Abs(fa) <= roundoff) yield return a;
        foreach (var b in RealRoots(derivative, low, high).Append(high))
        {
            var fb = Value(b);
            if (Math.Sign(fa) != Math.Sign(fb) && fa != 0 && fb != 0)
            {
                var left = a; var right = b;
                for (int i = 0; i < 64; i++)
                {
                    var mid = (left + right) * 0.5;
                    if (mid == left || mid == right) break;
                    if (Math.Sign(Value(mid)) == Math.Sign(fa)) left = mid; else right = mid;
                }
                yield return (left + right) * 0.5;
            }
            if (Math.Abs(fb) <= roundoff) yield return b;
            a = b; fa = fb;
        }
    }
}

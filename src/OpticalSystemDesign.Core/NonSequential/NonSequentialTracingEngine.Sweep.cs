using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private static LocalHit? IntersectSweep(Vector3D origin, Vector3D direction, SweepSection section)
    {
        var p = origin - section.Center;
        var r = section.Radius;
        var w = section.HalfWidth;
        var outer = r + w;
        var speed2 = direction.X * direction.X + direction.Y * direction.Y;
        var center = -Dot(p, direction);
        var closest = p + center * direction;
        var reach2 = outer * outer + Math.Max(section.MinZ * section.MinZ, section.MaxZ * section.MaxZ)
            - Dot(closest, closest);
        if (reach2 < 0) return null;
        var low = Math.Max(OriginOffset, center - Math.Sqrt(reach2));
        var high = center + Math.Sqrt(reach2);
        if (direction.Z != 0)
        {
            var a = (section.MinZ - p.Z) / direction.Z;
            var b = (section.MaxZ - p.Z) / direction.Z;
            low = Math.Max(low, Math.Min(a, b));
            high = Math.Min(high, Math.Max(a, b));
        }
        if (low > high) return null;
        LocalHit? nearest = null;
        var best = double.PositiveInfinity;
        var middle = (low + high) / 2;
        var half = (high - low) / 2;
        var m = p + middle * direction;
        var h = half * direction;
        const double edgeTolerance = 1e-10;
        void Keep(double t, Vector3D normal, int face)
        {
            if (t <= OriginOffset || !(t < best)) return;
            best = t;
            nearest = new(origin + t * direction, Normalize(normal), face, Dot(normal, direction) < 0, true);
        }

        void Cap(Vector3D radial, double sign, int face)
        {
            var normal = sign * new Vector3D(-radial.Y, radial.X, 0);
            var denom = Dot(normal, direction);
            if (denom == 0) return;
            var t = -Dot(normal, p) / denom;
            var point = p + t * direction;
            var u = Dot(point, radial) - r;
            if (Math.Abs(u) <= w + edgeTolerance && point.Z >= section.Front.Sag(u, section.Offset) - edgeTolerance
                && point.Z <= section.Thickness + section.Back.Sag(u, section.Offset) + edgeTolerance)
                Keep(t, normal, face);
        }

        void Wall(double sign, int face)
        {
            if (speed2 == 0) return;
            var radius = r + sign * w;
            var foot = -(p.X * direction.X + p.Y * direction.Y) / speed2;
            var xy = p + foot * direction;
            var delta2 = (radius * radius - xy.X * xy.X - xy.Y * xy.Y) / speed2;
            if (delta2 < 0) return;
            var delta = Math.Sqrt(delta2);
            Check(foot - delta);
            Check(foot + delta);
            void Check(double t)
            {
                var q = p + t * direction;
                if (section.InArc(q) && q.Z >= section.Front.Sag(w, section.Offset) - edgeTolerance
                    && q.Z <= section.Thickness + section.Back.Sag(w, section.Offset) + edgeTolerance)
                    Keep(t, sign * (q with { Z = 0 }), face);
            }
        }

        void Conic(StandardGeometry surface, double z0, double outward, int face)
        {
            var radius = surface.Radius;
            var plane = radius == 0 || double.IsInfinity(radius);
            var k = 1 + surface.Conic;
            if (plane || speed2 == 0)
            {
                if (direction.Z == 0) return;
                var u = Math.Sqrt(p.X * p.X + p.Y * p.Y) - r;
                if (plane || Math.Abs(u) <= w + edgeTolerance)
                    Candidate((z0 + (plane ? 0 : surface.Sag(u, section.Offset)) - p.Z) / direction.Z);
                return;
            }

            // In the meridian F = (rho-R)^2 + W(z), W = offset^2 + k*z^2 - 2*Rc*z.
            // Eliminate rho = sqrt(x^2+y^2) by forming (rho^2-R^2+W)^2+4*R^2*W.
            // Isolate all real roots in a normalised ray interval, then verify
            // the original, unsquared physical sheet and refine in double precision.
            var z = m.Z - z0;
            var w0 = section.Offset * section.Offset + z * (k * z - 2 * radius);
            var w1 = 2 * h.Z * (k * z - radius);
            var w2 = k * h.Z * h.Z;
            var a = m.X * m.X + m.Y * m.Y - r * r + w0;
            var b = 2 * (m.X * h.X + m.Y * h.Y) + w1;
            var c = h.X * h.X + h.Y * h.Y + w2;
            var fourR2 = 4 * r * r;
            double[] polynomial = [a * a + fourR2 * w0, 2 * a * b + fourR2 * w1, b * b + 2 * a * c + fourR2 * w2, 2 * b * c, c * c];
            var size = polynomial.Length;
            while (size > 1 && polynomial[size - 1] == 0) size--;
            if (size == 1) return;
            foreach (var root in RealRoots(size == polynomial.Length ? polynomial : polynomial[..size], -1, 1))
                Candidate(middle + root * half);

            void Candidate(double t)
            {
                for (var iteration = 0; iteration <= 4; iteration++)
                {
                    var point = p + t * direction;
                    var rho = Math.Sqrt(point.X * point.X + point.Y * point.Y);
                    if (rho == 0) return;
                    var u = rho - r;
                    var dz = point.Z - z0;
                    var radial = (point with { Z = 0 }) / rho;
                    var normal = plane ? new Vector3D(0, 0, 1)
                        : Math.Sign(radius) * ((-u * radial) with { Z = radius - k * dz });
                    if (!plane && iteration < 4)
                    {
                        var residual = u * u + section.Offset * section.Offset + dz * (k * dz - 2 * radius);
                        var slope = -2 * Math.Sign(radius) * Dot(normal, direction);
                        var next = t - residual / slope;
                        if (slope != 0 && next != t && next >= low && next <= high)
                        {
                            t = next;
                            continue;
                        }
                    }
                    if (Math.Abs(u) <= w + edgeTolerance && section.InArc(radial)
                        && Math.Abs(dz - surface.Sag(u, section.Offset)) <= edgeTolerance)
                        Keep(t, outward * normal, face);
                    return;
                }
            }
        }

        // A complete positive turn changes the native ordering of the lens faces.
        var swap = section.Full && section.Turn > 0;
        Conic(section.Front, 0, -1, swap ? 1 : 3);
        Conic(section.Back, section.Thickness, 1, swap ? 3 : 1);
        Wall(-1, section.FlipRims ? 2 : 0);
        Wall(1, section.FlipRims ? 0 : 2);
        if (!section.Full)
        {
            Cap(section.Start, -Math.Sign(section.Turn), 5);
            Cap(section.Radial(section.Turn), Math.Sign(section.Turn), 4);
        }
        return nearest;
    }
}

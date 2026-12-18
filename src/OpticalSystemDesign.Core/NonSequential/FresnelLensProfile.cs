using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

public readonly record struct FresnelVertex(double R, double Z);
public sealed record FresnelNormalProfile(double Radius, double Conic, IReadOnlyList<double> Coefficients, bool Cylindrical)
{
    public IReadOnlyList<double> Coefficients { get; } = Array.AsReadOnly(Coefficients.ToArray());
}

/// <summary>Meridian from the front axis, along every physical groove and the rim, back to the rear axis.</summary>
public sealed record FresnelLensProfile(IReadOnlyList<FresnelVertex> Meridian, double HalfWidth, FresnelNormalProfile? Ideal = null)
{
    public IReadOnlyList<FresnelVertex> Meridian { get; } = Array.AsReadOnly(Meridian.ToArray());
    internal (double X, double Y, double MinZ, double MaxZ) Bounds()
    {
        var r = Meridian.Max(p => p.R);
        return (HalfWidth == 0 ? r : HalfWidth, r, Meridian.Min(p => p.Z), Meridian.Max(p => p.Z));
    }

    internal void Validate(StandardLensParameters lens)
    {
        if (Meridian is not { Count: >= 4 and <= 50000 } || Meridian.Any(p => !double.IsFinite(p.R) || !double.IsFinite(p.Z) || p.R < 0)
            || Meridian[0].R != 0 || Meridian[^1].R != 0 || !double.IsFinite(HalfWidth) || HalfWidth < 0 || lens.Toroid != null)
            throw new InvalidDataException("菲涅耳实体的剖面或基底无效。");
        if (Ideal is { } f && (!double.IsFinite(f.Radius) || !double.IsFinite(f.Conic)
            || f.Coefficients is not { Count: 8 } || f.Coefficients.Any(c => !double.IsFinite(c))))
            throw new InvalidDataException("理想菲涅耳面型参数无效。");
    }

    internal Vector3D[][] Faces()
    {
        var faces = new List<Vector3D[]>();
        void Add(params Vector3D[] points)
        {
            var polygon = points.Distinct().ToArray();
            if (polygon.Length >= 3) faces.Add(polygon);
        }
        for (int i = 1; i < Meridian.Count; i++)
        {
            var a = Meridian[i - 1]; var b = Meridian[i];
            if (HalfWidth > 0)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    Add(new(-HalfWidth, side * a.R, a.Z), new(HalfWidth, side * a.R, a.Z),
                        new(HalfWidth, side * b.R, b.Z), new(-HalfWidth, side * b.R, b.Z));
                    if (i >= Meridian.Count - 2 || b.R == a.R) continue;
                    foreach (double x in new[] { -HalfWidth, HalfWidth })
                        Add(new(x, side * a.R, a.Z), new(x, side * b.R, b.Z), new(x, side * b.R, Meridian[^1].Z), new(x, side * a.R, Meridian[^1].Z));
                }
            }
            else
            {
                const int sectors = 64;
                Vector3D Ring(FresnelVertex p, int index)
                {
                    var angle = 2 * Math.PI * (index % sectors) / sectors;
                    return new(p.R * Math.Cos(angle), p.R * Math.Sin(angle), p.Z);
                }
                for (int j = 0; j < sectors; j++) Add(Ring(a, j), Ring(a, j + 1), Ring(b, j + 1), Ring(b, j));
            }
        }
        return faces.ToArray();
    }
}

public sealed partial class NonSequentialDocumentTracer
{
    private static LocalHit? IntersectFresnel(Vector3D origin, Vector3D direction, FresnelLensProfile shape)
    {
        var profile = shape.Meridian;
        var best = double.PositiveInfinity;
        LocalHit? result = null;
        void Accept(double t, Vector3D normal, int face)
        {
            if (!(t > OriginOffset) || normal.Length == 0) return;
            if (result is { } prior && Math.Abs(best - t) <= 8 * Math.Abs(Math.BitIncrement(t) - t)
                && Dot(prior.Normal, Normalize(normal)) < 1 - 1e-12)
            {
                // At an exact ridge two different outward normals occupy the
                // same point. Neither face defines a unique optical continuation.
                result = prior with { UndefinedNormal = true };
                return;
            }
            if (t >= best) return;
            var point = origin + direction * t;
            bool entering = Dot(direction, normal) < 0;
            normal = Normalize(normal);
            if (face == 1 && shape.Ideal is { } f)
            {
                double x = f.Cylindrical ? 0 : point.X;
                var surface = new EvenAsphereGeometry(f.Radius, f.Conic, f.Coefficients);
                normal = surface.SurfaceNormal(new(x, point.Y, surface.Sag(x, point.Y)));
                if (normal.Z > 0) normal = -normal;
            }
            best = t;
            result = new(point, normal, face, entering, true);
        }
        var sign = Math.Sign(profile[^1].Z - profile[0].Z);
        for (int i = 1; i < profile.Count; i++)
        {
            var a = profile[i - 1]; var b = profile[i];
            double dz = b.Z - a.Z, dr = b.R - a.R;
            var face = i == profile.Count - 1 ? 2 : i == profile.Count - 2 ? 0 : 1;
            if (shape.HalfWidth > 0)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    var normal = new Vector3D(0, side * dz * sign, -dr * sign);
                    var den = Dot(direction, normal);
                    if (den == 0) continue;
                    var t = Dot(new Vector3D(0, side * a.R, a.Z) - origin, normal) / den;
                    var p = origin + direction * t;
                    if (Math.Abs(p.X) <= shape.HalfWidth && Within(side * p.Y, a.R, b.R) && Within(p.Z, a.Z, b.Z))
                        Accept(t, normal, face);
                }
                if (direction.X != 0 && b.R > a.R && face == 1)
                {
                    foreach (int side in new[] { -1, 1 })
                    {
                        var t = (side * shape.HalfWidth - origin.X) / direction.X;
                        var p = origin + direction * t;
                        var r = Math.Abs(p.Y);
                        if (Within(r, a.R, b.R) && Within(p.Z, a.Z + (r - a.R) * dz / dr, profile[^1].Z))
                            Accept(t, new(side, 0, 0), 0);
                    }
                }
                continue;
            }
            if (dz == 0)
            {
                if (direction.Z == 0) continue;
                var t = (a.Z - origin.Z) / direction.Z;
                var p = origin + t * direction;
                if (Within(Math.Sqrt(p.X * p.X + p.Y * p.Y), a.R, b.R)) Accept(t, new(0, 0, -dr * sign), face);
                continue;
            }
            var q = dr * (origin.Z - a.Z) + a.R * dz; var v = dr * direction.Z;
            var dz2 = dz * dz;
            foreach (var t in Quadratic(dz2 * (direction.X * direction.X + direction.Y * direction.Y) - v * v,
                2 * (dz2 * (origin.X * direction.X + origin.Y * direction.Y) - q * v), dz2 * (origin.X * origin.X + origin.Y * origin.Y) - q * q))
            {
                if (!(t > OriginOffset && t < best)) continue;
                var p = origin + direction * t; var r = Math.Sqrt(p.X * p.X + p.Y * p.Y);
                if (!Within(r, a.R, b.R) || !Within(p.Z, a.Z, b.Z)) continue;
                Accept(t, r > 0 ? new(dz * sign * p.X / r, dz * sign * p.Y / r, -dr * sign) : new(0, 0, -dr * sign), face);
            }
        }
        return result;

        static bool Within(double x, double a, double b) => x >= Math.Min(a, b) - 1e-10 && x <= Math.Max(a, b) + 1e-10;
    }
}

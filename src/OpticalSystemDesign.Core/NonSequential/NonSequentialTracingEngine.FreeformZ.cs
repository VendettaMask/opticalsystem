using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    internal static bool UsesProfileLaunchChain(NonSequentialDocument document) =>
        document.Objects.Any(item => item.Enabled && IsSource(item.Kind)) &&
        document.Objects.Count(item => item.Enabled && IsRefractiveProfile(item)) > 1;

    private static bool IsRefractiveProfile(NonSequentialObjectDefinition item) =>
        item.Parameters is FreeformZParameters { Solid: true, Behavior: NonSequentialSurfaceBehavior.Refractive };

    private static HashSet<Guid>? DeclaredProfileMembers(NonSequentialDocument document,
        NonSequentialObjectDefinition? source, SceneHit?[] containing)
    {
        if (source is null || containing.Length < 2 || !containing.All(hit => IsRefractiveProfile(hit!.Item)))
            return null;

        var declared = new HashSet<Guid>();
        while (source.ContainingObjectId is Guid parent)
        {
            source = document.FindObject(parent);
            if (!source.Enabled || !IsRefractiveProfile(source)) return null;
            declared.Add(parent);
        }
        return declared.Count < containing.Length && containing.Count(hit => declared.Contains(hit!.Item.Id)) == declared.Count
            ? declared : null;
    }

    private static NonSequentialObjectDefinition? ActiveProfile(NonSequentialDocument document, HashSet<Guid> members) =>
        members.Select(document.FindObject).Where(IsRefractiveProfile).MaxBy(item => document.IndexOf(item.Id));

    private sealed record ProfileCrossing(HashSet<Guid> Members, string Material);

    private static SceneHit CrossProfiles(NonSequentialDocument document, HashSet<Guid> inside,
        SceneHit boundary, List<SceneHit> profiles)
    {
        var members = new HashSet<Guid>(inside);
        foreach (var contact in profiles)
        {
            if (Math.Abs(contact.Distance - boundary.Distance) > ContactTolerance(boundary.Distance)) continue;
            if (!members.Remove(contact.Item.Id)) members.Add(contact.Item.Id);
        }
        var active = ActiveProfile(document, members);
        var covered = active is not null && document.IndexOf(active.Id) > document.IndexOf(boundary.Item.Id);
        var material = active is not null ? SolidMaterial(active, document) : document.AmbientMaterial;
        return boundary with { SharedMediumInterior = covered, ProfileTransition = new(members, material) };
    }

    // Each meridional interval reduces to x²+y²-r(z)² = 0, of degree at most six.
    // Split at derivative roots so both crossings of a thin annular wall survive.
    private static LocalHit? IntersectFreeformZ(Vector3D o, Vector3D d, FreeformZParameters p)
    {
        var zLast = p.Points[^1].Z;
        double lo = OriginOffset, hi = double.PositiveInfinity;
        static bool Clip(double a, double b, double min, double max, ref double lo, ref double hi)
        {
            if (b == 0) return a >= min && a <= max;
            double start = (min - a) / b, end = (max - a) / b;
            lo = Math.Max(lo, Math.Min(start, end));
            hi = Math.Min(hi, Math.Max(start, end));
            return lo <= hi;
        }
        var radius = p.MaxRadius;
        if (!Clip(o.X, d.X, -radius, radius, ref lo, ref hi) || !Clip(o.Y, d.Y, -radius, radius, ref lo, ref hi)
            || !Clip(o.Z, d.Z, 0, zLast, ref lo, ref hi)) return null;
        LocalHit? hit = null;
        double best = double.PositiveInfinity;
        if (p.Solid && d.Z != 0)
        {
            for (int end = 0; end < 2; end++)
            {
                var cap = end == 0 ? p.Points[0] : p.Points[^1];
                var t = (cap.Z - o.Z) / d.Z;
                if (t <= OriginOffset || t >= best || cap.Radius <= 0) continue;
                var q = o + t * d;
                if (q.X * q.X + q.Y * q.Y > cap.Radius * cap.Radius) continue;
                best = t;
                hit = new(q, new(0, 0, end == 0 ? -1 : 1), end + 1, end == 0 ? d.Z > 0 : d.Z < 0, true);
            }
        }
        Span<double> poly = stackalloc double[7];
        Span<double> roots = stackalloc double[6];
        int step = d.Z < 0 ? -1 : 1;
        for (int i = step > 0 ? 0 : p.Pieces.Count - 1; i >= 0 && i < p.Pieces.Count; i += step)
        {
            double a = lo, b = Math.Min(hi, best);
            var start = p.Points[i].Z;
            if (!Clip(o.Z, d.Z, start, p.Points[i + 1].Z, ref a, ref b) || a >= best) continue;
            var s = p.Pieces[i];
            var q = o + a * d;
            var v = (b - a) * d;
            double z = q.Z - start, r0 = s.At(z), r1 = s.Slope(z) * v.Z;
            double r2 = (s.C + 3 * z * s.D) * v.Z * v.Z, r3 = s.D * v.Z * v.Z * v.Z;
            poly[0] = q.X * q.X + q.Y * q.Y - r0 * r0;
            poly[1] = 2 * (q.X * v.X + q.Y * v.Y - r0 * r1);
            poly[2] = v.X * v.X + v.Y * v.Y - r1 * r1 - 2 * r0 * r2;
            poly[3] = -2 * (r0 * r3 + r1 * r2);
            poly[4] = -r2 * r2 - 2 * r1 * r3;
            poly[5] = -2 * r2 * r3;
            poly[6] = -r3 * r3;
            int n = UnitIntervalRoots(poly, roots);
            for (int j = 0; j < n; j++)
            {
                double t = a + roots[j] * (b - a);
                if (!(t > OriginOffset && t < best)) continue;
                var h = o + t * d;
                var r = s.At(h.Z - start);
                if (Math.Abs(h.X * h.X + h.Y * h.Y - r * r) > 1e-11 * radius * radius) continue;
                var normal = r == 0 && h.X == 0 && h.Y == 0 ? new Vector3D(0, 0, i == 0 ? -1 : 1)
                    : Normalize(new(h.X, h.Y, -r * s.Slope(h.Z - start)));
                return new(h, normal, 0, Dot(d, normal) < 0, p.Solid);
            }
        }
        return hit;
    }

    private static int UnitIntervalRoots(ReadOnlySpan<double> poly, Span<double> roots)
    {
        int degree = poly.Length - 1;
        while (degree > 0 && poly[degree] == 0) degree--;
        if (degree == 0) return 0;
        if (degree == 1)
        {
            var x = -poly[0] / poly[1];
            if (x is < 0 or > 1) return 0;
            roots[0] = x;
            return 1;
        }
        Span<double> derivative = stackalloc double[6];
        Span<double> turns = stackalloc double[6];
        double scale = Math.Abs(poly[0]), min = poly[0], max = poly[0];
        for (int i = 1; i <= degree; i++)
        {
            derivative[i - 1] = i * poly[i];
            scale += Math.Abs(poly[i]);
            min += Math.Min(0, poly[i]);
            max += Math.Max(0, poly[i]);
        }
        const double machine = 2.2204460492503131e-16;
        if (min > 8 * machine * scale || max < -8 * machine * scale) return 0;
        int k = UnitIntervalRoots(derivative[..degree], turns);
        turns[k] = 1;
        static double Eval(ReadOnlySpan<double> p, int n, double x)
        {
            double f = p[n];
            for (int i = n - 1; i >= 0; --i) f = Math.FusedMultiplyAdd(f, x, p[i]);
            return f;
        }
        int count = 0;
        double left = 0, fl = poly[0];
        for (int i = 0; i <= k && count < degree; i++)
        {
            double right = turns[i], fr = Eval(poly, degree, right);
            if (fl == 0 && (count == 0 || roots[count - 1] != left)) roots[count++] = left;
            if (count == degree) break;
            if ((fl < 0 && fr > 0) || (fl > 0 && fr < 0))
            {
                double a = left, b = right, x = (a + b) * .5;
                for (int j = 0; j < 80; j++)
                {
                    var fx = Eval(poly, degree, x);
                    if (fx == 0 || x == a || x == b) break;
                    if ((fx < 0) == (fl < 0)) a = x; else b = x;
                    var next = x - fx / Eval(derivative, degree - 1, x);
                    if (next == x) break;
                    x = next > a && next < b && j < 20 ? next : (a + b) * .5;
                }
                roots[count++] = x;
            }
            else if (Math.Abs(fr) <= 8 * machine * scale && (count == 0 || roots[count - 1] != right))
                roots[count++] = right;
            left = right; fl = fr;
        }
        return count;
    }
}

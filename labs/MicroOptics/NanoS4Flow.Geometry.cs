// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
namespace OpticalSystemDesign.MicroOptics;

// S4/pattern/intersection.c and pattern.c. Only the axis-aligned rectangles
// and circles admitted by NanoUnitCell. All points here are in micrometres.
internal static partial class NanoS4Flow
{
    private readonly record struct Pt(double X, double Y)
    {
        public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
        public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
        public static Pt operator *(double a, Pt b) => new(a * b.X, a * b.Y);
        public double Length => Pythag2(X, Y);
    }

    // predicates.c orient2d. For an axis-aligned segment the determinant
    // can be evaluated with one product using cyclic permutation.
    private static double Turn(Pt a, Pt b, Pt c)
    {
        if (a.X == b.X || a.Y == b.Y) (a, b, c) = (b, c, a);
        return (a.X - c.X) * (b.Y - c.Y) - (a.Y - c.Y) * (b.X - c.X);
    }

    private static double Area(ReadOnlySpan<Pt> v)
    {
        double a = 0;
        for (int p = v.Length - 1, q = 0; q < v.Length; p = q++)
            a += v[p].X * v[q].Y - v[q].X * v[p].Y;
        return .5 * a;
    }

    private static double CircularSectorArea(double r, double s)
    {
        if (s <= 0) return 0;
        s *= .5;
        double x = s / r;
        if (x < 1.0 / 32)
        {
            x *= x;
            return r * s * (2d / 3 + (1d / 5 + (3d / 28 + 3d / 72 * x) * x) * x) * x;
        }
        return r * s * (Math.Asin(x) / x - Math.Sqrt((1 + x) * (1 - x)));
    }

    // intersection_area_circle_triangle, TriangleContainsPoint
    private static double CircleTriangle(double radius, Pt org, Pt u, Pt v)
    {
        double ir = 1 / radius, ir2 = 1 / (radius * radius);
        ReadOnlySpan<Pt> vert = [org, org + u, org + v];
        ReadOnlySpan<Pt> local = [default, u, v];
        ReadOnlySpan<Pt> edge = [u, v - u, default(Pt) - v];
        Span<double> radii = stackalloc double[3];
        Span<Pt> xp = stackalloc Pt[6];
        Span<int> count = stackalloc int[3];
        count.Clear();
        int inside = 0, nx = 0;
        for (int i = 0; i < 3; i++)
        {
            radii[i] = vert[i].Length * ir;
            if (radii[i] <= 1) inside |= 1 << i;
        }
        bool center = Turn(org, u, default) >= 0 && Turn(org, v, default) <= 0 && Turn(u, v, default(Pt) - org) >= 0;
        if (inside == 7) return .5 * Math.Abs(Turn(default, u, v));
        for (int i = 0; i < 3; i++)
        {
            bool a = (inside & (1 << i)) != 0, b = (inside & (1 << ((i + 1) % 3))) != 0;
            if (a && b) continue;
            double len = edge[i].Length * ir, inv = 1 / (len * len);
            double dot = (vert[i].X * edge[i].X + vert[i].Y * edge[i].Y) * ir2;
            double disc = (dot * dot * inv - (radii[i] * radii[i] - 1)) * inv;
            double t0 = -dot * inv;
            if (a != b)
            {
                disc = Math.Sqrt(Math.Max(0, disc));
                double t = t0 + disc, t2 = t0 - disc;
                static double Distance(double t) => t > .5 ? Math.Abs(t - 1) : Math.Abs(t);
                if (Distance(t2) < Distance(t)) t = t2;
                xp[2 * i] = local[i] + Math.Clamp(t, 0, 1) * edge[i];
                count[i] = 1;
                nx++;
            }
            else if (disc > 0)
            {
                disc = Math.Sqrt(disc);
                double t = t0 - disc, t2 = t0 + disc;
                if (t is > 0 and < 1 && t2 is > 0 and < 1)
                {
                    // 7fd00a2 assigns the first root to both points.
                    xp[2 * i] = xp[2 * i + 1] = local[i] + t * edge[i];
                    count[i] = 2;
                    nx += 2;
                }
            }
        }
        if (nx == 0) return center ? Math.PI * radius * radius : 0;
        if (nx == 2)
        {
            for (int i = 0; i < 3; i++)
                if (count[i] == 2)
                {
                    double sector = CircularSectorArea(radius, (xp[2 * i + 1] - xp[2 * i]).Length);
                    return center ? Math.PI * radius * radius - sector : sector;
                }
        }
        else if (nx != 4 && nx != 6) return -1;
        Span<Pt> points = stackalloc Pt[6];
        Span<bool> corner = stackalloc bool[6];
        int n = 0;
        for (int i = 0; i < 3; i++)
        {
            if ((inside & (1 << i)) != 0) { points[n] = local[i]; corner[n++] = true; }
            for (int j = 0; j < count[i]; j++)
            {
                points[n] = xp[2 * i + j];
                corner[n++] = false;
            }
        }
        if (n < 3) return -1;
        double area = Area(points[..n]);
        for (int i = 0; i < n; i++)
        {
            int j = i == 0 ? n - 1 : i - 1;
            if (!corner[i] && !corner[j]) area += CircularSectorArea(radius, (points[i] - points[j]).Length);
        }
        return area;
    }

    // SegmentsIntersect, intersection_polygon_segment
    private static bool Intersect(Pt a, Pt b, Pt c, Pt d, out Pt x)
    {
        x = default;
        double c0 = Turn(a, b, c), c1 = Turn(a, b, d);
        if (Math.Sign(c0) == Math.Sign(c1)) return false;
        double c2 = Turn(c, d, a), c3 = Turn(c, d, b);
        if (Math.Sign(c2) == Math.Sign(c3)) return false;
        c1 = c0 - c1;
        c3 = c2 - c3;
        x = Math.Abs(c1) > Math.Abs(c3) ? c + (c0 / c1) * (d - c) : a + (c2 / c3) * (b - a);
        return true;
    }

    private static int RectangleCross(double w, double h, Pt p, Pt d, out double cross)
    {
        ReadOnlySpan<Pt> box = [new(-w,-h), new(w,-h), new(w,h), new(-w,h)];
        cross = 0;
        int n = 0;
        for (int i = 3, j = 0; j < 4; i = j++)
        {
            if (!Intersect(box[i], box[j], p, p + d, out _)) continue;
            var u = box[j] - box[i];
            if (u.Length != 0) cross += (u.X * d.Y - u.Y * d.X) / u.Length;
            n++;
        }
        return n;
    }

    // convex_polygon_intersection for the two quadrilaterals of
    // shape_get_intersection_area_quad. Preserve the upstream edge walk.
    private static double BoxArea(Pt org, double dx, double dy, double w, double h)
    {
        if (org.X > w || org.Y > h || org.X + dx < -w || org.Y + dy < -h) return 0;
        ReadOnlySpan<Pt> p = [org, new(org.X + dx, org.Y), new(org.X + dx, org.Y + dy), new(org.X, org.Y + dy)];
        ReadOnlySpan<Pt> q = [new(-w,-h), new(w,-h), new(w,h), new(-w,h)];
        Span<Pt> polygon = stackalloc Pt[8];
        int ip = 1, iq = 1, pp = 0, pq = 0, fp = 4, fq = 4, first = -1, n = 0;
        char inside = ' ';
        for (int iter = 0; iter <= 16; iter++)
        {
            if (Intersect(p[pp], p[ip], q[pq], q[iq], out var point))
            {
                if (first >= 0 && first != iter - 1 && ip == fp && iq == fq) break;
                if (n < 8) polygon[n++] = point;
                inside = Turn(q[pq], q[iq], p[ip]) >= 0 ? 'P' : 'Q';
                if (first < 0) { fp = ip; fq = iq; first = iter; }
            }
            var xp = p[ip] + (q[iq] - p[pp]);
            bool advanceQ = Turn(q[pq], q[iq], xp) >= 0
                ? Turn(q[pq], q[iq], p[ip]) >= 0 : Turn(p[pp], p[ip], q[iq]) < 0;
            if (advanceQ)
            {
                if (inside == 'Q' && n < 8) polygon[n++] = q[iq];
                pq = iq;
                iq = (iq + 1) % 4;
            }
            else
            {
                if (inside == 'P' && n < 8) polygon[n++] = p[ip];
                pp = ip;
                ip = (ip + 1) % 4;
            }
        }
        if (n > 0) return Area(polygon[..n]);
        static bool Contains(ReadOnlySpan<Pt> a, ReadOnlySpan<Pt> b)
        {
            foreach (var v in b)
                for (int i = 0; i < 4; i++)
                    if (Turn(a[i], a[(i + 1) % 4], v) < 0) return false;
            return true;
        }
        if (Contains(q, p)) return dx * dy;
        return Contains(p, q) ? Area(q) : 0;
    }

    // pattern_discretize_cell: disjoint regions have the host as parent.
    internal static double Fraction(NanoStructure shape, double x, double y, double dx, double dy, bool ridge)
    {
        double w = shape.Width / 2000, h = shape.Length / 2000;
        var p = new Pt(x - shape.X / 1000, y - shape.Y / 1000);
        if (ridge)
        {
            if (p.X + dx <= -w || p.X >= w) return 0;
            if (p.X >= -w && p.X + dx <= w) return 1;
            return p.X + dx >= w ? (w - p.X) / dx : 1 + (w + p.X) / dx;
        }
        if (shape.Shape == NanoShape.Box) return BoxArea(p, dx, dy, w, h) * (1 / (dx * dy));
        // The two diagonals have equal length for a rectangular lattice.
        double r = shape.Radius / 1000;
        var o = new Pt(p.X, p.Y + dy);
        return (CircleTriangle(r, o, new(0, -dy), new(dx, -dy))
            + CircleTriangle(r, o, new(dx, -dy), new(dx, 0))) * (1 / (dx * dy));
    }

    // pattern.c shape_get_normal
    internal static (double X, double Y) Normal(NanoStructure shape, double x, double y)
    {
        x -= shape.X / 1000;
        y -= shape.Y / 1000;
        if (shape.Shape == NanoShape.Box)
        {
            if (Math.Abs(x) - shape.Width / 2000 > Math.Abs(y) - shape.Length / 2000)
                (x, y) = (x > 0 ? 1 : -.1, 0);
            else (x, y) = (0, y > 0 ? 1 : -.1);
        }
        double len = double.Hypot(x, y);
        return len > 0 ? (x / len, y / len) : (x, y);
    }
}

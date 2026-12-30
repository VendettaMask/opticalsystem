// libctl v4.5.1 utils/geom.c, LGPL-2.0-or-later (MIT and S. G. Johnson).
// Non-tapered prism with Cartesian +Z axis. Coordinates in micrometres.
// See third_party/meep/libctl-NOTICES.txt and third_party/meep/README.md.
namespace OpticalSystemDesign.MicroOptics;

internal sealed class NanoPrism
{
    private const double Threshold = 1e-5;
    private readonly NanoVertex[] _nodes;
    private readonly double _cx, _cy;

    internal NanoPrism(NanoVertex[] vertices)
    {
        _cx = vertices.Average(p => p.X / 1000);
        _cy = vertices.Average(p => p.Y / 1000);
        _nodes = vertices.Select(p => new NanoVertex(p.X / 1000 - _cx, p.Y / 1000 - _cy)).ToArray();
    }

    // intersect_line_with_segment / intersect_ray_with_segment. Preserve the
    // float parameter and half-open edge test, including the collinear case.
    private enum Status { None, Crossing, Segment, OnRay }
    private static Status Intersect(NanoVertex q, NanoVertex a, NanoVertex b, double ux, double uy, bool ray)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, x = a.X - q.X, y = a.Y - q.Y;
        double det = ux * dy - dx * uy;
        if (Math.Abs(det) < 1e-10 * (dx * dx + dy * dy))
        {
            double u = b.X - q.X, v = b.Y - q.Y;
            double d1 = Math.Sqrt(x * x + y * y), d2 = Math.Sqrt(u * u + v * v);
            double tolerance = 1e-12 * Math.Sqrt(q.X * q.X + q.Y * q.Y);
            if (d1 <= tolerance || d2 <= tolerance) return Status.Segment;
            double dot = x * u + y * v;
            if (Math.Abs(dot) < (1 - Threshold) * d1 * d2) return Status.None;
            if (dot < 0) return Status.Segment;
            return ux * x + uy * y > 0 ? Status.OnRay : Status.None;
        }
        float t = (float)((ux * y - uy * x) / det);
        if (t < -Threshold || t >= 1 - Threshold || ray && (dy * x - dx * y) / det < 0)
            return Status.None;
        return Status.Crossing;
    }

    // point_in_or_on_prism, node_in_or_on_polygon (default inclusive edges).
    internal bool Contains(double x, double y)
    {
        var q = new NanoVertex(x - _cx, y - _cy);
        int n = _nodes.Length, start = -1;
        for (int i = 0; i < n; i++)
        {
            var a = _nodes[i];
            var b = _nodes[(i + 1) % n];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double inv = 1 / Math.Sqrt(dx * dx + dy * dy);
            if (Intersect(q, a, b, dx * inv, dy * inv, true) == Status.Segment) return true;
            if (Math.Abs(a.Y - q.Y) > Threshold) start = i;
        }
        if (start < 0) return false;
        int visited = 0, crossings = 0;
        while (visited < n)
        {
            var a = _nodes[start];
            int saved = (start + 1) % n;
            do
            {
                start = (start + 1) % n;
                visited++;
            } while (Math.Abs(_nodes[start].Y - q.Y) < Threshold);
            var b = _nodes[start];
            if ((a.Y - q.Y) * (b.Y - q.Y) < 0 &&
                (start == saved || _nodes[saved].X > q.X + Threshold) &&
                Intersect(q, a, b, 1, 0, start == saved) == Status.Crossing) crossings++;
        }
        return crossings % 2 == 1;
    }
}

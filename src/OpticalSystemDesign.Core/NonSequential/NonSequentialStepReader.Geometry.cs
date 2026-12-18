using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

internal sealed partial class NonSequentialStepReader
{
    private readonly List<Vector3D> vertices = [];
    private readonly List<NonSequentialMeshTriangle> triangles = [];
    private readonly Dictionary<int, int> points = [];
    private readonly Dictionary<int, int[]> edges = [];
    private readonly Dictionary<int, int> usage = [];
    private double uncertainty, chord, arcRadius;
    private int budget = 100_000_000;
    private bool hasOffSurfaceBoundary;
    public bool ExactPolyhedron { get; private set; } = true;

    internal static bool HasResolvableFacets(NonSequentialMeshGeometry mesh)
    {
        foreach (var t in mesh.Triangles)
        {
            var a = mesh.Vertices[t.A];
            double normal = Cross(mesh.Vertices[t.B] - a, mesh.Vertices[t.C] - a).Length;
            // A facet below the BVH determinant cutoff is invisible even at normal incidence.
            if (!double.IsFinite(normal) || normal <= 1e-14) return false;
        }
        return true;
    }

    private int Add(Vector3D p)
    {
        if (vertices.Count >= 200_000 || !double.IsFinite(p.Length)) throw Invalid();
        vertices.Add(p);
        return vertices.Count - 1;
    }

    private int Vertex(Node reference)
    {
        if (points.TryGetValue(reference.Reference, out int id)) return id;
        id = Add(Point(Resolve(reference).Require("VERTEX_POINT")[1]));
        points.Add(reference.Reference, id);
        return id;
    }

    // Each trimmed curve is sampled only once. Neighbouring faces index the same boundary
    // even when the exported curve is not exactly on one of its two supporting surfaces.
    private int[] Edge(Node reference)
    {
        if (edges.TryGetValue(reference.Reference, out var known)) return known;
        var e = Resolve(reference).Require("EDGE_CURVE");
        int i = Vertex(e[1]), j = Vertex(e[2]);
        var a = vertices[i]; var b = vertices[j];
        var curve = Resolve(e[3]);
        ExactPolyhedron &= curve.Tag == "LINE";
        var list = new List<int> { i };
        if (curve.Tag == "CIRCLE")
        {
            var (o, x, y, _) = Frame(curve[1]);
            double r = curve[2].Value;
            if (r <= 0) throw Invalid();
            double Angle(Vector3D p) => Math.Atan2(Dot(p - o, y), Dot(p - o, x));
            double start = Angle(a), sweep = Angle(b) - start;
            if (e[4].Flag && sweep <= 0) sweep += 2 * Math.PI;
            if (!e[4].Flag && sweep >= 0) sweep -= 2 * Math.PI;
            Vector3D Arc(double t) => o + r * (Math.Cos(t) * x + Math.Sin(t) * y);
            if ((Arc(start) - a).Length > uncertainty || (Arc(start + sweep) - b).Length > uncertainty) throw Invalid();
            double step = Math.Min(Math.PI / 24, 2 * Math.Acos(Math.Clamp(1 - chord / arcRadius, -1, 1)));
            if (!(step > 0) || Math.Abs(sweep) > 2048 * step) throw Invalid();
            int count = (int)Math.Ceiling(Math.Abs(sweep) / step);
            for (int k = 1; k < count; k++) list.Add(Add(Arc(start + sweep * k / count)));
        }
        else if (curve.Tag == "LINE")
        {
            var start = Point(curve[1]);
            var vector = Resolve(curve[2]).Require("VECTOR");
            var v = Unit(Point(vector[1], "DIRECTION"));
            double roundoff = 64 * Math.ScaleB(1d, -52) * (b - a).Length;
            ExactPolyhedron &= vector[2].Value > 0 &&
                Cross(a - start, v).Length <= roundoff && Cross(b - start, v).Length <= roundoff;
            if (Cross(a - start, v).Length > uncertainty || Cross(b - start, v).Length > uncertainty ||
                (Dot(b - a, v) > 0) != e[4].Flag || i == j) throw Invalid();
        }
        else
        {
            Spline s;
            if (curve.Tag == "B_SPLINE_CURVE_WITH_KNOTS")
                s = ReadSpline(curve[2], curve[1].Value, curve[6], curve[7], null);
            else
            {
                var p = curve.Part("B_SPLINE_CURVE");
                var k = curve.Part("B_SPLINE_CURVE_WITH_KNOTS");
                s = ReadSpline(p[1], p[0].Value, k[0], k[1], curve.Part("RATIONAL_B_SPLINE_CURVE")[0]);
            }
            Vector3D At(double t) => s.Eval(e[4].Flag ? t : s.Count - t);
            if ((At(0) - a).Length > uncertainty || (At(s.Count) - b).Length > uncertainty) throw Invalid();
            for (int k = 0; k < s.Count; k++)
            {
                if (k > 0) list.Add(Add(At(k)));
                Split(k, k + 1, 0);
            }
            void Split(double l, double r, int depth)
            {
                var left = At(l); var right = At(r);
                if ((At((l + r) / 2) - (left + right) / 2).Length <= chord &&
                    (At((3 * l + r) / 4) - (3 * left + right) / 4).Length <= chord &&
                    (At((l + 3 * r) / 4) - (left + 3 * right) / 4).Length <= chord) return;
                if (depth >= 16) throw Invalid();
                Split(l, (l + r) / 2, depth + 1);
                list.Add(Add(At((l + r) / 2)));
                Split((l + r) / 2, r, depth + 1);
            }
        }
        list.Add(j);
        return edges[reference.Reference] = list.ToArray();
    }

    private List<int> Loop(Node bound)
    {
        var items = Resolve(bound[1]).Require("EDGE_LOOP")[1].Args;
        var polygon = new List<int>();
        int last = -1;
        foreach (var item in items)
        {
            var oriented = Resolve(item).Require("ORIENTED_EDGE");
            int key = oriented[3].Reference;
            var edge = Edge(oriented[3]);
            bool forward = oriented[4].Flag;
            int first = forward ? edge[0] : edge[^1];
            if (last >= 0 && first != last) throw Invalid();
            last = forward ? edge[^1] : edge[0];
            int flag = forward == bound[2].Flag ? 1 : 2;
            if ((usage.GetValueOrDefault(key) & flag) != 0 || polygon.Count + edge.Length > 2049) throw Invalid();
            usage[key] = usage.GetValueOrDefault(key) | flag;
            for (int k = 0; k < edge.Length - 1; k++) polygon.Add(forward ? edge[k] : edge[^(k + 1)]);
        }
        if (polygon.Count < 3 || polygon[0] != last || polygon.Distinct().Count() != polygon.Count) throw Invalid();
        if (!bound[2].Flag) polygon.Reverse();
        return polygon;
    }

    private readonly record struct UV(double U, double V)
    {
        public static UV Mid(UV a, UV b) => new((a.U + b.U) / 2, (a.V + b.V) / 2);
        public static double Det(UV a, UV b, UV c) => (b.U - a.U) * (c.V - a.V) - (b.V - a.V) * (c.U - a.U);
    }

    private sealed record Chart(Func<Vector3D, UV> Project, Func<UV, Vector3D> Evaluate, bool Plane = false);

    private Chart Surface(Node face, int first)
    {
        if (face.Tag == "")
        {
            var s = face.Part("B_SPLINE_SURFACE");
            var k = face.Part("B_SPLINE_SURFACE_WITH_KNOTS");
            var w = face.Part("RATIONAL_B_SPLINE_SURFACE")[0];
            if (s[0].Value != 1 || s[2].Args.Length != 2 || w.Args.Length != 2 ||
                k[0].Args.Length != 2 || k[0].Args.Any(n => n.Value != 2)) throw Invalid();
            var p = ReadSpline(s[2][0], s[1].Value, k[1], k[3], w[0]);
            var q = ReadSpline(s[2][1], s[1].Value, k[1], k[3], w[1]);
            var v = q.P[0] - p.P[0];
            if (!q.W.SequenceEqual(p.W) || v.Length <= 0 || q.P.Where((pt, i) =>
                (pt - p.P[i] - v).Length > 1e-10 || Math.Abs(Dot(p.P[i] - p.P[0], Unit(v))) > 1e-10).Any()) throw Invalid();
            UV Project(Vector3D target)
            {
                double u = Dot(target - p.P[0], v) / Dot(v, v);
                var point = target - v * u;
                double best = double.PositiveInfinity, t = 0;
                for (int i = 0; i < p.Count; i++)
                {
                    double l = i, r = i + 1;
                    for (int j = 0; j < 60; j++)
                    {
                        double a = (2 * l + r) / 3, b = (l + 2 * r) / 3;
                        if ((p.Eval(a) - point).Length < (p.Eval(b) - point).Length) r = b; else l = a;
                    }
                    double residual = (p.Eval((l + r) / 2) - point).Length;
                    if (residual < best) { t = (l + r) / 2; best = residual; }
                }
                return new(u, t);
            }
            return new(Project, t => p.Eval(t.V) + v * t.U);
        }

        var (origin, x, y, z) = Frame(face[1]);
        if (face.Tag == "PLANE")
            return new(pt => new(Dot(pt - origin, x), Dot(pt - origin, y)), t => origin + t.U * x + t.V * y, true);
        if (face.Tag is not ("CYLINDRICAL_SURFACE" or "CONICAL_SURFACE" or "TOROIDAL_SURFACE") || face[2].Value <= 0) throw Invalid();
        double radius = face[2].Value, slope = face.Tag == "CONICAL_SURFACE" ? Math.Tan(face[3].Value) : 0;
        bool torus = face.Tag == "TOROIDAL_SURFACE";
        double minor = torus ? face[3].Value : 0;
        if (torus && !(minor > 0 && minor < radius)) throw Invalid();
        UV Map(Vector3D pt)
        {
            var d = pt - origin; double a = Dot(d, x), b = Dot(d, y), c = Dot(d, z);
            return new(Math.Atan2(b, a), torus ? Math.Atan2(c, Math.Sqrt(a * a + b * b) - radius) : c);
        }
        // Lift the periodic coordinates about the first trim vertex; a chart can span at most a half turn.
        var anchor = Map(vertices[first]);
        double Unwrap(double t, double start) => start + Math.IEEERemainder(t - start, 2 * Math.PI);
        return new(pt => { var t = Map(pt); return new(Unwrap(t.U, anchor.U), torus ? Unwrap(t.V, anchor.V) : t.V); },
            t => origin + (Math.Cos(t.U) * x + Math.Sin(t.U) * y) * (radius + (torus ? minor * Math.Cos(t.V) : slope * t.V))
                       + (torus ? minor * Math.Sin(t.V) : t.V) * z);
    }
}

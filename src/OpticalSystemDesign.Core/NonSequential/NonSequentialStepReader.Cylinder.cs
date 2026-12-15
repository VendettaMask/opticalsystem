using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

internal sealed partial class NonSequentialStepReader
{
    internal sealed record Cylinder(Vector3D Center, Vector3D X, Vector3D Y, Vector3D Z, double Radius,
        double Length, int Front, int Back, (double Start, int Face)[] Walls)
    {
        public int WallAt(Vector3D point)
        {
            var angle = Math.Atan2(point.Y, point.X);
            for (var i = Walls.Length - 1; i >= 0; --i)
                if (angle >= Walls[i].Start) return Walls[i].Face;
            return Walls[^1].Face;
        }

        public Vector3D Local(Vector3D v) => new(Dot(v, X), Dot(v, Y), Dot(v, Z));
        public Vector3D World(Vector3D v) => v.X * X + v.Y * Y + v.Z * Z;
        public Vector3D Extent
        {
            get
            {
                double Size(double x, double y, double z) =>
                    Math.BitIncrement(Radius * Math.Sqrt(x * x + y * y) + Length * .5 * Math.Abs(z));
                return new(Size(X.X, Y.X, Z.X), Size(X.Y, Y.Y, Z.Y), Size(X.Z, Y.Z, Z.Z));
            }
        }
    }

    internal Cylinder? ExactCylinder { get; private set; }

    private Cylinder? ProveCylinder(Node[] faces)
    {
        if (faces.Length < 4 || hasOffSurfaceBoundary) return null;
        var patches = faces.Select((r, i) => (Face: Resolve(r), Number: i + 1, Surface: Resolve(Resolve(r)[2]))).ToArray();
        var caps = patches.Where(p => p.Surface.Tag == "PLANE").ToArray();
        var walls = patches.Where(p => p.Surface.Tag == "CYLINDRICAL_SURFACE").ToArray();
        if (caps.Length != 2 || walls.Length != patches.Length - 2 || patches.Any(p => p.Face[1].Args.Length != 1))
            return null;

        Node[] Rim(Node face) => Resolve(Resolve(face[1][0])[1])[1].Args.Select(r => Resolve(r)[3]).ToArray();
        var low = Rim(caps[0].Face);
        var high = Rim(caps[1].Face);
        if (low.Length != walls.Length || high.Length != walls.Length ||
            low.Concat(high).Any(e => Resolve(Resolve(e)[3]).Tag != "CIRCLE")) return null;
        var lower = low.Select(e => e.Reference).ToHashSet();
        var upper = high.Select(e => e.Reference).ToHashSet();
        if (lower.Count != walls.Length || upper.Count != walls.Length || lower.Overlaps(upper)) return null;
        var near = Resolve(Resolve(low[0])[3]);
        var far = Resolve(Resolve(high[0])[3]);
        var bottom = Frame(near[1]).Origin;
        var top = Frame(far[1]).Origin;
        var length = (top - bottom).Length;
        var radius = near[2].Value;
        if (!(length > 0 && radius > 0)) return null;
        var z = Unit(top - bottom);
        var y = Unit(Cross(z, Math.Abs(z.X) < .8 ? new(1, 0, 0) : new(0, 1, 0)));
        var x = Cross(y, z);
        const double epsilon = 3e-14;
        var tol = epsilon * Math.Min(radius, length);
        for (int i = 0; i < 2; i++)
        {
            var plane = Frame(caps[i].Surface[1]);
            var outward = caps[i].Face[3].Flag ? plane.Z : -1 * plane.Z;
            if ((outward - (i == 0 ? -1 : 1) * z).Length > epsilon ||
                Math.Abs(Dot(plane.Origin - (i == 0 ? bottom : top), z)) > tol) return null;
        }

        (Vector3D A, Vector3D B, double Start, double Sweep)? Arc(Node r, Vector3D center)
        {
            var edge = Resolve(r);
            var circle = Resolve(edge[3]);
            var frame = Frame(circle[1]);
            if (circle[2].Value != radius || (frame.Origin - center).Length > tol || Cross(frame.Z, z).Length > epsilon)
                return null;
            var a = vertices[Vertex(edge[1])] - center;
            var b = vertices[Vertex(edge[2])] - center;
            if (Math.Abs(a.Length - radius) > tol || Math.Abs(b.Length - radius) > tol ||
                Math.Abs(Dot(a, z)) > tol || Math.Abs(Dot(b, z)) > tol || (a - b).Length <= tol) return null;
            if (edge[4].Flag != (Dot(frame.Z, z) > 0)) (a, b) = (b, a);
            double Angle(Vector3D v) => Math.Atan2(Dot(v, y), Dot(v, x));
            var start = Angle(a);
            var sweep = Angle(b) - start;
            return (a, b, start, sweep > 0 ? sweep : sweep + Math.Tau);
        }

        var sectors = new List<(double Start, double Sweep, int Face)>();
        foreach (var wall in walls)
        {
            var rim = Rim(wall.Face);
            var frame = Frame(wall.Surface[1]);
            if (!wall.Face[3].Flag || wall.Surface[2].Value != radius || Cross(frame.Z, z).Length > epsilon ||
                Cross(frame.Origin - bottom, z).Length > tol || rim.Length != 4) return null;
            var from = rim.Where(r => lower.Contains(r.Reference)).ToArray();
            var to = rim.Where(r => upper.Contains(r.Reference)).ToArray();
            if (from.Length != 1 || to.Length != 1 || Arc(from[0], bottom) is not { } lo ||
                Arc(to[0], top) is not { } hi || (lo.A - hi.A).Length > tol || (lo.B - hi.B).Length > tol)
                return null;
            lower.Remove(from[0].Reference);
            upper.Remove(to[0].Reference);
            foreach (var r in rim.Where(r => r.Reference != from[0].Reference && r.Reference != to[0].Reference))
            {
                var edge = Resolve(r);
                var line = Resolve(edge[3]);
                if (line.Tag != "LINE") return null;
                var vector = Resolve(line[2]);
                var v = Unit(Point(vector[1], "DIRECTION"));
                var a = vertices[Vertex(edge[1])];
                var b = vertices[Vertex(edge[2])];
                if (vector[2].Value <= 0 || Cross(v, z).Length > epsilon || Cross(a - Point(line[1]), v).Length > tol ||
                    Cross(b - a, z).Length > tol || Math.Abs((b - a).Length - length) > tol) return null;
            }
            sectors.Add((lo.Start, lo.Sweep, wall.Number));
        }
        sectors.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (int i = 0; i < sectors.Count; i++)
        {
            var next = i + 1 < sectors.Count ? sectors[i + 1].Start : sectors[0].Start + Math.Tau;
            if (Math.Abs(sectors[i].Start + sectors[i].Sweep - next) > epsilon) return null;
        }
        return new((bottom + top) / 2, x, y, z, radius, length, caps[0].Number, caps[1].Number,
            sectors.Select(s => (s.Start, s.Face)).ToArray());
    }
}

using System.Runtime.CompilerServices;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Closed, separated convex solids in a common local gradient field. Imported
/// POB vertices define the actual planes; no tessellation of the optical boundaries.</summary>
internal sealed class NonSequentialGradientPolyhedra
{
    private static readonly ConditionalWeakTable<NonSequentialMeshGeometry, NonSequentialGradientPolyhedra> Cache = new();
    private readonly Cell[] _cells;
    private sealed record Plane(Vector3D Point, Vector3D Normal, int Face, MeshFacetInteraction Interaction)
    {
        internal double Value(Vector3D p) => Dot(p - Point, Normal);
    }
    private sealed record Cell(Vector3D[] Vertices, Plane[] Planes)
    {
        public bool Includes(Vector3D p) => Planes.All(f => f.Value(p) <= 1e-9);
        public bool Separates(Cell other) => Planes.Any(f => other.Vertices.All(p => f.Value(p) > 1e-7));
    }
    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public static NonSequentialGradientPolyhedra Get(NonSequentialMeshAsset asset)
    {
        if (!asset.IsClosed || !asset.IsManifold || !asset.IsOrientable || asset.HasSelfIntersections
            || !asset.SourceFormat.StartsWith("POB/triangles/", StringComparison.Ordinal))
            throw new InvalidDataException("梯度多面体需要闭合、可定向且无自相交的 POB 流形。");
        return Cache.GetValue(asset.GetGeometry(), geometry => new(geometry));
    }

    private NonSequentialGradientPolyhedra(NonSequentialMeshGeometry mesh)
    {
        var parent = Enumerable.Range(0, mesh.Vertices.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        foreach (var t in mesh.Triangles)
        {
            parent[Root(t.B)] = Root(t.A);
            parent[Root(t.C)] = Root(t.A);
        }
        var cells = new List<Cell>();
        foreach (var group in mesh.Triangles.GroupBy(t => Root(t.A)))
        {
            var points = group.SelectMany(t => new[] { t.A, t.B, t.C }).Distinct().Select(i => mesh.Vertices[i]).ToArray();
            var center = points.Aggregate(Vector3D.Zero, (a, b) => a + b) / points.Length;
            var planes = new List<Plane>();
            foreach (var t in group)
            {
                var p = mesh.Vertices[t.A];
                var normal = Cross(mesh.Vertices[t.B] - p, mesh.Vertices[t.C] - p);
                normal /= normal.Length;
                // Older POB files may reverse only one shell. Orient independently.
                if (Dot(center - p, normal) > 0) normal = -normal;
                var plane = new Plane(p, normal, t.FaceNumber, t.Interaction);
                if (!(plane.Value(center) < -1e-9) || points.Any(q => plane.Value(q) > 1e-9))
                    throw new NotSupportedException("梯度多面体要求每个独立闭合壳体均为凸体。");
                var same = planes.Find(f => (f.Normal - normal).Length < 1e-12 && Math.Abs(f.Value(p)) < 1e-9);
                if (same is null) planes.Add(plane);
                else if (same.Interaction != plane.Interaction || same.Face != plane.Face)
                    throw new NotSupportedException("同一平面的梯度多面体分片需要一致的面号与交互类型。");
            }
            var cell = new Cell(points, planes.ToArray());
            if (cells.Any(other => !cell.Separates(other) && !other.Separates(cell)))
                throw new NotSupportedException("梯度多面体之间需要有明确分隔平面。");
            cells.Add(cell);
        }
        _cells = cells.ToArray();
    }

    public bool Includes(Vector3D p)
    {
        foreach (var cell in _cells)
            if (cell.Includes(p)) return true;
        return false;
    }

    public NonSequentialMeshHit? Intersect(Vector3D p, Vector3D v, bool fromInside)
    {
        NonSequentialMeshHit? result = null;
        foreach (var cell in _cells)
        {
            if (fromInside && !cell.Includes(p)) continue;
            double near = double.NegativeInfinity, far = double.PositiveInfinity;
            Plane? enter = null, exit = null;
            foreach (var plane in cell.Planes)
            {
                var d = Dot(v, plane.Normal);
                var residual = plane.Value(p);
                if (Math.Abs(d) < 1e-15)
                {
                    if (residual > 1e-9) { far = double.NegativeInfinity; break; }
                    continue;
                }
                var t = -residual / d;
                if (d < 0 && t > near) { near = t; enter = plane; }
                if (d > 0 && t < far) { far = t; exit = plane; }
            }
            if (far <= near || far <= 0) continue;
            var entering = !fromInside && near > 1e-8;
            var contact = entering ? enter : exit;
            var distance = entering ? near : far;
            if (contact is null || !fromInside && distance <= 1e-8 || distance >= (result?.Distance ?? double.PositiveInfinity)) continue;
            result = new(distance, p + distance * v, contact.Normal, contact.Face, entering, contact.Interaction);
        }
        return result;
    }
}

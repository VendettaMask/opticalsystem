using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static NonSequentialMeshAsset ExtrudedPolygonMesh(IReadOnlyList<NscApertureVertex> polygon,
        double length, double sx, double sy, double dx, double dy)
    {
        if (polygon.Count is < 3 or > 256 || new[] { length, sx, sy }.Any(v => !double.IsFinite(v) || v <= 0)
            || !double.IsFinite(dx) || !double.IsFinite(dy) || polygon.Any(v => !double.IsFinite(v.X) || !double.IsFinite(v.Y)))
            throw new InvalidDataException("拉伸轮廓或尺寸无效。");

        // Condition only the predicates; the mesh retains the original physical coordinates.
        var span = Math.Max(polygon.Max(v => v.X) - polygon.Min(v => v.X),
            polygon.Max(v => v.Y) - polygon.Min(v => v.Y));
        if (!(span > 0) || !double.IsFinite(span)) throw new InvalidDataException("拉伸轮廓退化。");
        var origin = polygon[0];
        var points = polygon.Select(v => new NscApertureVertex((v.X - origin.X) / span, (v.Y - origin.Y) / span)).ToArray();
        const double tolerance = 64 * 2.220446049250313e-16;
        double Cross(int a, int b, int c) => (points[b].X - points[a].X) * (points[c].Y - points[a].Y)
            - (points[b].Y - points[a].Y) * (points[c].X - points[a].X);
        bool OnSegment(int a, int b, int p) => Math.Abs(Cross(a, b, p)) <= tolerance
            && points[p].X >= Math.Min(points[a].X, points[b].X) - tolerance
            && points[p].X <= Math.Max(points[a].X, points[b].X) + tolerance
            && points[p].Y >= Math.Min(points[a].Y, points[b].Y) - tolerance
            && points[p].Y <= Math.Max(points[a].Y, points[b].Y) + tolerance;
        bool Intersects(int a, int b, int c, int d)
        {
            var abC = Cross(a, b, c); var abD = Cross(a, b, d);
            var cdA = Cross(c, d, a); var cdB = Cross(c, d, b);
            return OnSegment(a, b, c) || OnSegment(a, b, d) || OnSegment(c, d, a) || OnSegment(c, d, b)
                || (abC > tolerance && abD < -tolerance || abC < -tolerance && abD > tolerance)
                && (cdA > tolerance && cdB < -tolerance || cdA < -tolerance && cdB > tolerance);
        }
        var count = points.Length;
        for (var i = 0; i < count; i++)
        {
            var next = (i + 1) % count;
            if (Math.Max(Math.Abs(points[i].X - points[next].X), Math.Abs(points[i].Y - points[next].Y)) <= tolerance)
                throw new InvalidDataException("拉伸轮廓包含重复顶点或退化边。");
            var previous = (i + count - 1) % count;
            if (Math.Abs(Cross(previous, i, next)) <= tolerance
                && (OnSegment(previous, i, next) || OnSegment(i, next, previous)))
                throw new InvalidDataException("拉伸轮廓包含重叠边。");
            for (var j = i + 1; j < count; j++)
            {
                var end = (j + 1) % count;
                if (j == next || end == i) continue;
                if (Intersects(i, next, j, end)) throw new InvalidDataException("拉伸轮廓自相交或自接触。");
            }
        }

        // Drop straight-through vertices on both caps and walls, avoiding T-junctions.
        var ring = Enumerable.Range(0, count).ToList();
        for (var i = 0; i < ring.Count && ring.Count > 3;)
        {
            if (Math.Abs(Cross(ring[(i + ring.Count - 1) % ring.Count], ring[i], ring[(i + 1) % ring.Count])) <= tolerance)
            { ring.RemoveAt(i); i = 0; }
            else i++;
        }
        var area = Enumerable.Range(1, ring.Count - 2).Sum(i => Cross(ring[0], ring[i], ring[i + 1]));
        if (Math.Abs(area) <= tolerance) throw new InvalidDataException("拉伸轮廓没有有效面积。");
        if (area < 0) ring.Reverse();
        var boundary = ring.ToArray();
        var caps = new List<(int A, int B, int C)>();
        while (ring.Count > 3)
        {
            var clipped = false;
            for (var i = 0; i < ring.Count; i++)
            {
                var a = ring[(i + ring.Count - 1) % ring.Count]; var b = ring[i]; var c = ring[(i + 1) % ring.Count];
                if (Cross(a, b, c) <= tolerance || ring.Any(p => p != a && p != b && p != c
                    && Cross(a, b, p) >= -tolerance && Cross(b, c, p) >= -tolerance && Cross(c, a, p) >= -tolerance)) continue;
                caps.Add((a, b, c)); ring.RemoveAt(i); clipped = true; break;
            }
            if (!clipped) throw new InvalidDataException("拉伸轮廓无法可靠地划分为不重叠平面。");
        }
        if (Cross(ring[0], ring[1], ring[2]) <= tolerance) throw new InvalidDataException("拉伸轮廓存在退化面。");
        caps.Add((ring[0], ring[1], ring[2]));

        var vertices = polygon.Select(v => new Vector3D(v.X * sx, v.Y * sy, 0))
            .Concat(polygon.Select(v => new Vector3D(v.X * sx + dx, v.Y * sy + dy, length))).ToArray();
        var triangles = new List<NonSequentialMeshTriangle>();
        foreach (var (a, b, c) in caps)
        { triangles.Add(new(a, c, b, 1)); triangles.Add(new(count + a, count + b, count + c, 2)); }
        for (var i = 0; i < boundary.Length; i++)
        {
            var a = boundary[i]; var b = boundary[(i + 1) % boundary.Length];
            triangles.Add(new(a, b, count + b, 3)); triangles.Add(new(a, count + b, count + a, 3));
        }
        var mesh = NonSequentialStlImporter.FromGeometry(vertices, triangles, "Extruded polygon", "UDA/linear-prism/2");
        if (!mesh.IsClosed || !mesh.IsManifold || !mesh.IsConnected || !mesh.IsOrientable
            || mesh.HasSelfIntersections || mesh.SignedVolumeCubicMillimeters <= 0)
            throw new InvalidDataException("拉伸体未通过封闭体拓扑检查。");
        return mesh;
    }
}

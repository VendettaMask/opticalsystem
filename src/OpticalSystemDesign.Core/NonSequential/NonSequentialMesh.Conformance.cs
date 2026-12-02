using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public static partial class NonSequentialStlImporter
{
    // A polygon face may abut several shorter edges. Split the long edge at existing,
    // exactly collinear vertices; never bridge a gap, move vertices or bypass topology checks.
    private static void ConformBoundaryEdges(List<Vector3D> vertices,
        List<NonSequentialMeshTriangle> triangles, CancellationToken cancellationToken)
    {
        var boundaries = BuildEdges(triangles, cancellationToken).Where(e => e.Value.Count == 1).ToArray();
        if (boundaries.Length == 0) return;
        var ordered = Enumerable.Range(0, 3).Select(axis => Enumerable.Range(0, vertices.Count)
            .OrderBy(i => Coordinate(vertices[i], axis)).ToArray()).ToArray();
        var splits = new Dictionary<EdgeKey, int[]>();
        long work = 0;
        foreach (var (edge, _) in boundaries)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            var a = vertices[edge.A]; var d = vertices[edge.B] - a;
            var axis = Math.Abs(d.X) >= Math.Abs(d.Y) && Math.Abs(d.X) >= Math.Abs(d.Z) ? 0 : Math.Abs(d.Y) >= Math.Abs(d.Z) ? 1 : 2;
            var low = Math.Min(Coordinate(a, axis), Coordinate(vertices[edge.B], axis));
            var high = Math.Max(Coordinate(a, axis), Coordinate(vertices[edge.B], axis));
            var sorted = ordered[axis]; var left = 0; var right = sorted.Length;
            while (left < right)
            {
                var mid = left + (right - left) / 2;
                if (Coordinate(vertices[sorted[mid]], axis) <= low) left = mid + 1; else right = mid;
            }
            var points = new List<int>();
            for (var i = left; i < sorted.Length && Coordinate(vertices[sorted[i]], axis) < high; i++)
            {
                if ((++work & 0x3fff) == 0)
                { cancellationToken.ThrowIfCancellationRequested(); Services.ComputationCancellation.ThrowIfCancellationRequested(); }
                if (work > 64_000_000) throw new InvalidDataException("网格边细分超过计算预算。");
                var index = sorted[i]; var cross = Cross(d, vertices[index] - a);
                if (cross.X == 0 && cross.Y == 0 && cross.Z == 0) points.Add(index);
            }
            if (points.Count > 0)
                splits.Add(edge, points.OrderBy(i => Dot(vertices[i] - a, d)).ToArray());
        }
        if (splits.Count == 0) return;
        var result = new List<NonSequentialMeshTriangle>(triangles.Count);
        foreach (var triangle in triangles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outline = new List<int>();
            Add(triangle.A, triangle.B); Add(triangle.B, triangle.C); Add(triangle.C, triangle.A);
            if (outline.Count == 3) result.Add(triangle);
            else
            {
                // An interior point preserves every original boundary segment and facet identity.
                var center = vertices.Count;
                vertices.Add((vertices[triangle.A] + vertices[triangle.B] + vertices[triangle.C]) * (1d / 3));
                for (var i = 0; i < outline.Count; i++)
                    result.Add(triangle with { A = center, B = outline[i], C = outline[(i + 1) % outline.Count] });
            }
            ValidateTriangleBudget(result.Count);
            void Add(int from, int to)
            {
                outline.Add(from);
                if (!splits.TryGetValue(EdgeKey.Create(from, to), out var points)) return;
                outline.AddRange(from < to ? points : points.Reverse());
            }
        }
        triangles.Clear(); triangles.AddRange(result);
    }

    private static double Coordinate(Vector3D p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;
}

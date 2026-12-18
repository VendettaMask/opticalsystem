using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Core.NonSequential;

// A sufficient separation certificate, never an approximate replacement for CSG.
// The Boolean result lies within a chosen parent. Projecting every vertex gives
// an enclosing interval even for a concave mesh; separation of those intervals
// proves separation of the exact results without changing their geometry.
internal sealed class NonSequentialArrayEnvelope(Vector3D[] vertices, Vector3D[] normals)
{
    internal static NonSequentialArrayEnvelope? Create(NonSequentialDocument document, BooleanSolidParameters solid)
    {
        var candidates = new HashSet<int> { solid.Expression[0] - 'A' };
        for (var i = 1; i < solid.Expression.Length; i += 2)
        {
            var right = solid.Expression[i + 1] - 'A';
            switch (solid.Expression[i])
            {
                case '&': candidates.Add(right); break;
                case '-': break;
                case '$': candidates.Clear(); candidates.Add(right); break;
                default: candidates.IntersectWith([right]); break;
            }
        }
        foreach (var slot in candidates)
        {
            var parent = document.FindObject(solid.ParentIds[slot]);
            if (parent.Parameters is not MeshObjectParameters mesh) continue;
            var asset = document.FindMeshAsset(mesh.MeshAssetId);
            if (!asset.HasGeometry || !asset.IsClosed || !asset.IsManifold || !asset.IsOrientable || !asset.IsConnected
                || asset.HasSelfIntersections || asset.SignedVolumeCubicMillimeters <= 0) continue;
            var g = asset.GetGeometry(); if (g.Vertices.Count > 4096 || g.Triangles.Count > 8192) continue;
            var normals = new List<Vector3D>();
            foreach (var triangle in g.Triangles)
            {
                Services.ComputationCancellation.ThrowIfCancellationRequested();
                var a = g.Vertices[triangle.A]; var n = BsdfContext.Cross(g.Vertices[triangle.B] - a, g.Vertices[triangle.C] - a);
                if (n.Length == 0) continue; n /= n.Length;
                if (normals.All(other => Math.Abs(BsdfContext.Dot(n, other)) < 1 - 1e-12)) normals.Add(n);
                if (normals.Count >= 512) break;
            }
            if (normals.Count == 0) continue;
            var vertices = g.Vertices.Select(p => document.ToLocalPoint(solid.FrameId, document.ToWorldPoint(parent.Id, p))).ToArray();
            return new(vertices, normals.Select(n => document.ToLocalDirection(solid.FrameId, document.ToWorldDirection(parent.Id, n))).ToArray());
        }
        return null;
    }

    internal bool Separates(CoordinateSystem a, CoordinateSystem b)
    {
        // Cartesian arrays share a fixed orientation; ring arrays do not. The
        // translation-only certificate is valid only for identical rotations.
        var shift = b.Origin - a.Origin;
        if (a.RotationMatrix() != b.RotationMatrix()) return RotatedSeparates(a, b, shift);
        foreach (var normal in normals)
        {
            var low = double.PositiveInfinity; var high = double.NegativeInfinity;
            foreach (var p in vertices) { var d = BsdfContext.Dot(p, normal); low = Math.Min(low, d); high = Math.Max(high, d); }
            var separation = Math.Abs(BsdfContext.Dot(shift, a.ToGlobalDirection(normal)));
            var margin = 1e-7 + 1e-12 * (Math.Abs(low) + Math.Abs(high) + separation);
            if (separation > high - low + margin) return true;
        }
        return false;
    }

    private bool RotatedSeparates(CoordinateSystem a, CoordinateSystem b, Vector3D shift)
    {
        // Work relative to A's origin to avoid losing a small physical gap in
        // large global coordinates. Each interval encloses the actual rotated
        // parent mesh, including for a non-convex Boolean envelope.
        var av = vertices.Select(a.ToGlobalDirection).ToArray();
        var bv = vertices.Select(p => b.ToGlobalDirection(p) + shift).ToArray();
        foreach (var owner in new[] { a, b }) foreach (var normal in normals)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested();
            var axis = owner.ToGlobalDirection(normal);
            var alo = double.PositiveInfinity; var ahi = double.NegativeInfinity;
            var blo = double.PositiveInfinity; var bhi = double.NegativeInfinity;
            for (var i = 0; i < av.Length; i++)
            {
                if ((i & 255) == 0) Services.ComputationCancellation.ThrowIfCancellationRequested();
                var x = BsdfContext.Dot(av[i], axis); var y = BsdfContext.Dot(bv[i], axis);
                alo = Math.Min(alo, x); ahi = Math.Max(ahi, x); blo = Math.Min(blo, y); bhi = Math.Max(bhi, y);
            }
            var margin = 1e-7 + 1e-12 * (Math.Abs(alo) + Math.Abs(ahi) + Math.Abs(blo) + Math.Abs(bhi));
            if (blo - ahi > margin || alo - bhi > margin) return true;
        }
        return false;
    }
}

using System.Numerics;
using Avalonia;
using Avalonia.Media;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

// Immutable, camera-independent data. Positions are relative to Origin before conversion
// to float, so distant CAD coordinates do not discard small optical features.
internal sealed class SceneMesh(ScenePoint3Dto origin, SceneMeshVertex[] vertices, uint[] opaque,
    uint[] transparent, SceneMeshLine[] lines, SceneMeshPickFace[] pickFaces)
{
    internal ScenePoint3Dto Origin { get; } = origin;
    internal SceneMeshVertex[] Vertices { get; } = vertices;
    internal uint[] Opaque { get; } = opaque;
    internal uint[] Transparent { get; } = transparent;
    internal SceneMeshLine[] Lines { get; } = lines;
    internal SceneMeshPickFace[] PickFaces { get; } = pickFaces;
    internal float Radius { get; } = Math.Max(1, vertices.Select(v => v.Position.Length())
        .Concat(pickFaces.SelectMany(f => f.Points).Select(p => p.Length()))
        .Concat(lines.Where(l => !l.Unbounded).SelectMany(l => new[] { l.Start.Length(), l.End.Length() }))
        .DefaultIfEmpty(1).Max());
}

internal readonly record struct SceneMeshVertex(Vector3 Position, Vector3 Normal, Vector4 Color,
    Vector4 Material);
internal readonly record struct SceneMeshLine(Vector3 Start, Vector3 End, Vector4 Color,
    float Width, bool Overlay = false, bool Arrow = false, bool Dashed = false, bool BehindTransparent = false, bool Unbounded = false);
internal sealed record SceneMeshPickFace(int Number, Vector3[] Points)
{
    internal uint[] Triangles { get; } = SceneMeshMath.Triangulate(Points);
}
internal sealed record SceneMeshFrame(Matrix4x4 Transform, Vector3 ViewDirection, Size Size, bool Transparent);

internal static class SceneMeshMath
{
    internal static Vector4 Color(Color color, double opacity = 1) => new(color.R / 255f,
        color.G / 255f, color.B / 255f, (float)(color.A / 255.0 * opacity));

    internal static Point Project(Vector3 point, SceneMeshFrame frame)
    {
        var p = Vector3.Transform(point, frame.Transform);
        return new((p.X + 1) * frame.Size.Width / 2, (1 - p.Y) * frame.Size.Height / 2);
    }

    // Ear clipping on the dominant normal plane also retains concave object faces.
    // A triangle fan would fill notches that are empty in the actual CAD mesh.
    internal static uint[] Triangulate(IReadOnlyList<Vector3> points)
    {
        if (points.Count < 3 || points.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))) return [];
        var normal = Vector3.Zero;
        for (var i = 0; i < points.Count; i++) normal += Vector3.Cross(points[i], points[(i + 1) % points.Count]);
        var n = Vector3.Abs(normal);
        Vector2 Flatten(Vector3 p) => n.X >= n.Y && n.X >= n.Z ? new(p.Y, p.Z)
            : n.Y >= n.Z ? new(p.X, p.Z) : new(p.X, p.Y);
        var flat = points.Select(Flatten).ToArray();
        static double Cross(Vector2 a, Vector2 b, Vector2 c) =>
            ((double)b.X - a.X) * (c.Y - a.Y) - ((double)b.Y - a.Y) * (c.X - a.X);
        var area = 0.0;
        for (var i = 0; i < flat.Length; i++) area += (double)flat[i].X * flat[(i + 1) % flat.Length].Y
            - (double)flat[i].Y * flat[(i + 1) % flat.Length].X;
        if (Math.Abs(area) < 1e-20) return [];
        var sign = Math.Sign(area);
        var remaining = Enumerable.Range(0, points.Count).ToList();
        var triangles = new List<uint>((points.Count - 2) * 3);
        while (remaining.Count > 3)
        {
            var found = false;
            for (var i = 0; i < remaining.Count; i++)
            {
                var a = remaining[(i + remaining.Count - 1) % remaining.Count];
                var b = remaining[i]; var c = remaining[(i + 1) % remaining.Count];
                if (Cross(flat[a], flat[b], flat[c]) * sign <= 1e-15) continue;
                if (remaining.Any(p => p != a && p != b && p != c
                    && Cross(flat[a], flat[b], flat[p]) * sign >= 0
                    && Cross(flat[b], flat[c], flat[p]) * sign >= 0
                    && Cross(flat[c], flat[a], flat[p]) * sign >= 0)) continue;
                triangles.AddRange([(uint)a, (uint)b, (uint)c]);
                remaining.RemoveAt(i); found = true; break;
            }
            if (found) continue;
            // Remove duplicate/collinear boundary points; never bridge an invalid face.
            var collinear = remaining.FindIndex(b =>
            {
                var i = remaining.IndexOf(b);
                return Math.Abs(Cross(flat[remaining[(i + remaining.Count - 1) % remaining.Count]],
                    flat[b], flat[remaining[(i + 1) % remaining.Count]])) < 1e-15;
            });
            if (collinear < 0) return [];
            remaining.RemoveAt(collinear);
        }
        if (remaining.Count == 3) triangles.AddRange(remaining.Select(i => (uint)i));
        return triangles.ToArray();
    }
}

using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Four local XZ corners, in counterclockwise order as viewed from -Y.</summary>
public sealed record PrismQuadrilateral(Vector3D A, Vector3D B, Vector3D C, Vector3D D);

public readonly record struct PrismInteractions(MeshFacetInteraction First, MeshFacetInteraction Second,
    MeshFacetInteraction Third, MeshFacetInteraction Fourth, MeshFacetInteraction Fifth, MeshFacetInteraction Sixth)
{
    public MeshFacetInteraction this[int face] => face switch
    {
        1 => First, 2 => Second, 3 => Third, 4 => Fourth, 5 => Fifth, 6 => Sixth,
        _ => throw new ArgumentOutOfRangeException(nameof(face))
    };

    public static PrismInteractions From(Func<int, MeshFacetInteraction> read) =>
        new(read(1), read(2), read(3), read(4), read(5), read(6));
}

/// <summary>Convex prism in local XZ, extruded symmetrically along Y. The base centre is the origin.</summary>
public sealed record NonSequentialPrism(
    double BaseWidth = 20, double Depth = 20, double LeftAngle = 90, double RightAngle = 45, double TopWidth = 0)
{
    public const string Format = "Prism/1";
    public const string VertexFormat = "Prism/Vertices/1";
    public PrismQuadrilateral? Corners { get; init; }
    public PrismInteractions Interactions { get; init; }
    public int FrontFace => Corners is null ? 4 : 5;
    public int EdgeFace(int edge) => Corners is not null ? edge + 1
        : edge == 2 && TopWidth > 0 ? 6 : edge == 3 ? 3 : edge + 1;

    public Vector3D[] Profile()
    {
        if (Corners is { } q)
        {
            Vector3D[] points = [q.A, q.B, q.C, q.D];
            if (!(Depth > 0 && double.IsFinite(Depth)) ||
                points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Z) || p.Y != 0))
                throw new InvalidDataException("请检查顶点坐标和棱长。");
            var span = Math.Max(Depth, points.Max(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Z))));
            var tol = Math.Max(1e-9, span * 1e-12);
            if (Depth <= tol || !double.IsFinite(span * span * span))
                throw new InvalidDataException("棱镜尺寸超出可建模范围。");
            for (var i = 0; i < points.Length; i++)
            {
                var u = points[(i + 1) % 4] - points[i];
                var v = points[(i + 2) % 4] - points[(i + 1) % 4];
                if (u.X * v.Z - u.Z * v.X <= tol * Math.Max(u.Length, v.Length))
                    throw new InvalidDataException("请按逆时针顺序输入凸四边形的四个顶点。");
            }
            return points;
        }
        if (!double.IsFinite(BaseWidth) || !double.IsFinite(Depth) || BaseWidth <= 0 || Depth <= 0)
            throw new InvalidDataException("底边和棱长必须大于零。");
        if (!double.IsFinite(TopWidth) || TopWidth < 0 || TopWidth >= BaseWidth)
            throw new InvalidDataException("顶边须为零或小于底边的正数。");
        if (!double.IsFinite(LeftAngle) || !double.IsFinite(RightAngle) ||
            LeftAngle <= 0 || RightAngle <= 0 || LeftAngle + RightAngle >= 180)
            throw new InvalidDataException("两底角须大于零，且角度之和小于 180°。");

        static double Cotangent(double degrees) => degrees == 90 ? 0 : 1 / Math.Tan(degrees * (Math.PI / 180));
        var left = Cotangent(LeftAngle);
        var right = Cotangent(RightAngle);
        var height = (BaseWidth - TopWidth) / (left + right);
        var x = -BaseWidth / 2 + left * height;
        var extent = Math.Max(Math.Max(BaseWidth, Depth), Math.Max(height, Math.Abs(x)));
        var tolerance = Math.Max(1e-9, extent * 1e-12);
        if (!double.IsFinite(extent) || Math.Min(height, Math.Min(BaseWidth, Depth)) <= tolerance ||
            TopWidth > 0 && TopWidth <= tolerance || !double.IsFinite(extent * extent * extent))
            throw new InvalidDataException("棱镜尺寸超出可建模范围。");
        Vector3D a = new(-BaseWidth / 2, 0, 0), b = new(BaseWidth / 2, 0, 0), d = new(x, 0, height);
        return TopWidth == 0 ? [a, b, d] : [a, b, new(x + TopWidth, 0, height), d];
    }

    public NonSequentialMeshAsset BuildAsset()
    {
        var profile = Profile();
        var n = profile.Length;
        var vertices = new[] { -Depth / 2, Depth / 2 }
            .SelectMany(y => profile.Select(p => new Vector3D(p.X, y, p.Z))).ToArray();
        var triangles = new List<NonSequentialMeshTriangle>();
        // Keep physical face numbers stable when a triangular apex is truncated.
        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;
            var face = EdgeFace(i);
            triangles.Add(new(i, i + n, j + n, face, Interactions[face]));
            triangles.Add(new(i, j + n, j, face, Interactions[face]));
        }
        for (var i = 1; i + 1 < n; i++)
        {
            triangles.Add(new(0, i, i + 1, FrontFace, Interactions[FrontFace]));
            triangles.Add(new(n, n + i + 1, n + i, FrontFace + 1, Interactions[FrontFace + 1]));
        }
        var asset = NonSequentialStlImporter.FromGeometry(vertices, triangles, "Prism", Corners is null ? Format : VertexFormat);
        if (!asset.IsClosed || !asset.IsManifold || !asset.IsConnected || !asset.IsOrientable ||
            asset.HasSelfIntersections || asset.SignedVolumeCubicMillimeters <= 0 || asset.VertexCount != 2 * n)
            throw new InvalidDataException("棱镜尺寸超出可建模范围。");
        return asset;
    }

    // Each planar face is either a triangle or two triangles. Omit their shared diagonal
    // in the scene while retaining the exact stored vertices, winding and ray geometry.
    internal static Vector3D[][]? DisplayFaces(NonSequentialMeshGeometry geometry)
    {
        if (geometry.Triangles.Count is not (8 or 12)) return null;
        var result = new List<Vector3D[]>();
        foreach (var face in geometry.Triangles.GroupBy(t => t.FaceNumber).OrderBy(g => g.Key))
        {
            var edges = face.SelectMany(t => new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) }).ToArray();
            if (edges.Length is not (3 or 6)) return null;
            var rim = edges.Where(e => !edges.Contains((e.Item2, e.Item1))).ToList();
            if (rim.Count != (edges.Length == 3 ? 3 : 4)) return null;
            var points = new Vector3D[rim.Count];
            var start = rim[0].Item1;
            var vertex = start;
            for (int i = 0; i < points.Length; i++)
            {
                var index = rim.FindIndex(edge => edge.Item1 == vertex);
                if (index < 0) return null;
                points[i] = geometry.Vertices[vertex];
                vertex = rim[index].Item2;
                rim.RemoveAt(index);
            }
            if (vertex != start) return null;
            result.Add(points);
        }
        return result.ToArray();
    }

    // The embedded solid is the sole persisted source of geometry. Never infer a prism from imported meshes.
    public static NonSequentialPrism? FromAsset(NonSequentialMeshAsset asset)
    {
        if (asset.SourceFormat is not (Format or VertexFormat) || !asset.HasGeometry || asset.VertexCount is not (6 or 8)) return null;
        var geometry = asset.GetGeometry();
        var vertices = geometry.Vertices;
        var faces = geometry.Triangles.GroupBy(t => t.FaceNumber).ToDictionary(g => g.Key, g => g.ToArray());
        if (faces.Values.Any(f => f.Any(t => t.Interaction != f[0].Interaction))) return null;
        var interactions = PrismInteractions.From(i => faces.TryGetValue(i, out var f) ? f[0].Interaction : MeshFacetInteraction.Inherit);
        if (asset.SourceFormat == VertexFormat)
        {
            // Vertex order in the mesh is not stable. Intersect adjacent face IDs at the front cap.
            var points = new Vector3D[4];
            var sides = new HashSet<int>[4];
            for (int i = 0; i < 4; i++)
            {
                if (!faces.TryGetValue(i + 1, out var side)) return null;
                sides[i] = side.SelectMany(t => new[] { t.A, t.B, t.C })
                    .Where(k => vertices[k].Y == asset.BoundsMinimum.Y).ToHashSet();
            }
            for (int i = 0; i < 4; i++)
            {
                var shared = sides[i].Intersect(sides[(i + 3) % 4]).ToArray();
                if (shared.Length != 1) return null;
                var p = vertices[shared[0]];
                points[i] = new(p.X, 0, p.Z);
            }
            return new(Depth: asset.BoundsMaximum.Y - asset.BoundsMinimum.Y)
            {
                Corners = new(points[0], points[1], points[2], points[3]), Interactions = interactions
            };
        }
        var cap = vertices.Where(p => p.Y == asset.BoundsMinimum.Y).OrderBy(p => p.X).ToArray();
        var bottom = cap.Where(p => p.Z == 0).ToArray();
        var top = cap.Where(p => p.Z > 0).ToArray();
        if (bottom.Length != 2 || top.Length is not (1 or 2) || top[0].Z != top[^1].Z) return null;
        static double Angle(double height, double run) => Math.Round(Math.Atan2(height, run) * (180 / Math.PI), 12);
        return new(bottom[1].X - bottom[0].X, asset.BoundsMaximum.Y - asset.BoundsMinimum.Y,
            Angle(top[0].Z, top[0].X - bottom[0].X), Angle(top[0].Z, bottom[1].X - top[^1].X),
            top[^1].X - top[0].X) { Interactions = interactions };
    }
}

using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

internal sealed partial class NonSequentialStepReader
{
    public NonSequentialMeshAsset Build(string name)
    {
        var faces = Faces();
        // This is a drawing tolerance. It never participates in intersection, refraction or power.
        var corners = entities.Values.Where(n => n.Tag == "VERTEX_POINT").Select(n => Point(n[1])).ToArray();
        if (corners.Length == 0) throw Invalid();
        chord = Math.Max(1e-9, corners.Max(c => (c - corners[0]).Length) * 1e-4);
        arcRadius = entities.Values.Where(n => n.Tag == "CIRCLE").Select(n => n[2].Value).DefaultIfEmpty(0).Max();
        for (int f = 0; f < faces.Length; f++)
            Trim(Resolve(faces[f]).Require("ADVANCED_FACE"), f + 1);
        if (usage.Values.Any(v => v != 3) || usage.Count != entities.Values.Count(n => n.Tag == "EDGE_CURVE"))
            throw Invalid();
        // Do not let mesh repair silently invert an inward STEP shell for optics.
        if (ExactPolyhedron)
        {
            var o = vertices[0];
            ExactPolyhedron &= triangles.Sum(t => Dot(vertices[t.A] - o, Cross(vertices[t.B] - o, vertices[t.C] - o))) > 0;
        }
        var asset = NonSequentialStlImporter.FromGeometry(vertices, triangles, name, "STEP Display");
        if (!asset.IsClosed || !asset.IsConnected || !asset.IsManifold || !asset.IsOrientable ||
            asset.HasSelfIntersections || asset.SignedVolumeCubicMillimeters <= 0 ||
            asset.TriangleCount != triangles.Count || asset.VertexCount != vertices.Count) throw Invalid();
        if (!ExactPolyhedron) ExactCylinder = ProveCylinder(faces);
        return asset;
    }

    public bool HasBoundaryDeviation => hasOffSurfaceBoundary;

    private void Trim(Node face, int number)
    {
        var bounds = face[1].Args.Select(Resolve).ToArray();
        if (bounds.Length is < 1 or > 2) throw Invalid();
        var outer = bounds.SingleOrDefault(b => b.Tag == "FACE_OUTER_BOUND") ?? throw Invalid();
        var polygon = Loop(outer);
        var surface = Resolve(face[2]);
        var chart = Surface(surface, polygon[0]);
        ExactPolyhedron &= chart.Plane;
        // A display chord or an exporter tolerance is never a licence to approximate a
        // boundary for tracing. Optical vertices may differ only by projection roundoff.
        double roundoff = 64 * Math.ScaleB(1d, -52) * polygon.Max(i => (vertices[i] - vertices[polygon[0]]).Length);
        var uv = new Dictionary<int, UV>();
        void Project(List<int> ring)
        {
            UV? last = null;
            foreach (var i in ring)
            {
                var t = chart.Project(vertices[i]);
                if (last is UV p && surface.Tag is "CYLINDRICAL_SURFACE" or "CONICAL_SURFACE" or "TOROIDAL_SURFACE")
                    t = new(p.U + Math.IEEERemainder(t.U - p.U, 2 * Math.PI), surface.Tag == "TOROIDAL_SURFACE"
                        ? p.V + Math.IEEERemainder(t.V - p.V, 2 * Math.PI) : t.V);
                double residual = (chart.Evaluate(t) - vertices[i]).Length;
                ExactPolyhedron &= residual <= roundoff;
                if (!double.IsFinite(residual) || residual > chord) throw Invalid();
                hasOffSurfaceBoundary |= residual > uncertainty;
                uv.Add(i, t);
                last = t;
            }
        }
        Project(polygon);
        double Turn(int a, int b, int c) => UV.Det(uv[a], uv[b], uv[c]);
        double Area(List<int> poly) => Enumerable.Range(2, poly.Count - 2).Sum(k => Turn(poly[0], poly[k - 1], poly[k]));
        double sign = face[3].Flag ? 1 : -1;
        if (sign * Area(polygon) <= 0) throw Invalid();
        if (bounds.Length == 2)
        {
            if (!chart.Plane) throw Invalid();
            var hole = Loop(bounds.Single(b => b.Tag == "FACE_BOUND"));
            Project(hole);
            if (sign * Area(hole) >= 0) throw Invalid();
            var bridge = (from a in polygon from b in hole orderby (vertices[a] - vertices[b]).Length select (a, b)).First();
            int j = hole.IndexOf(bridge.b);
            polygon.InsertRange(polygon.IndexOf(bridge.a) + 1, hole.Skip(j).Concat(hole.Take(j + 1)).Append(bridge.a));
        }
        // Use a structured grid for annular blends with matching, opposing iso-parametric edges.
        if (surface.Tag == "TOROIDAL_SURFACE" && bounds.Length == 1)
        {
            var lengths = Resolve(outer[1])[1].Args.Select(r => Edge(Resolve(r)[3]).Length - 1).ToArray();
            if (!outer[2].Flag || lengths.Length != 4 || lengths[0] != lengths[2] || lengths[1] != lengths[3]) throw Invalid();
            int w = lengths[0], h = lengths[1];
            var grid = new int[w + 1, h + 1];
            for (int i = 0; i <= w; i++)
                for (int j = 0; j <= h; j++)
                {
                    var a = uv[polygon[0]]; var b = uv[polygon[w]]; var c = uv[polygon[^h]];
                    var t = new UV(a.U + ((b.U - a.U) * i / w) + ((c.U - a.U) * j / h), a.V + ((b.V - a.V) * i / w) + ((c.V - a.V) * j / h));
                    var p = chart.Evaluate(t);
                    int id = j == 0 ? polygon[i] : i == w ? polygon[w + j] : j == h ? polygon[2 * w + h - i] : i == 0 ? polygon[^j] : Add(p);
                    if ((vertices[id] - p).Length > uncertainty) throw Invalid();
                    grid[i, j] = id;
                    if (i == 0 || j == 0) continue;
                    triangles.Add(new(grid[i - 1, j - 1], grid[i, j - 1], id, number));
                    triangles.Add(new(grid[i - 1, j - 1], id, grid[i - 1, j], number));
                }
            return;
        }
        var original = ExactPolyhedron ? polygon.ToArray() : null;
        var patch = new List<(int A, int B, int C)>();
        double tolerance = Math.Abs(Area(polygon)) * 1e-13;
        while (polygon.Count > 2)
        {
            int n = polygon.Count, best = -1;
            double cost = double.PositiveInfinity;
            for (int k = 0; k < n; k++)
            {
                int a = polygon[(k + n - 1) % n], b = polygon[k], c = polygon[(k + 1) % n];
                if (sign * Turn(a, b, c) <= tolerance) continue;
                var mid = (vertices[a] + vertices[c]) / 2;
                double score = chart.Plane ? (vertices[a] - vertices[c]).Length :
                    (mid - chart.Evaluate(UV.Mid(uv[a], uv[c]))).Length + (vertices[a] - vertices[c]).Length * 1e-10;
                if (score >= cost) continue;
                if ((budget -= n) < 0) throw Invalid();
                bool blocked = false;
                foreach (int v in polygon)
                {
                    if (v == a || v == b || v == c) continue;
                    if (sign * Turn(a, b, v) >= -tolerance && sign * Turn(b, c, v) >= -tolerance && sign * Turn(c, a, v) >= -tolerance)
                    { blocked = true; break; }
                }
                if (!blocked) { cost = score; best = k; }
            }
            if (best < 0) throw Invalid();
            patch.Add((polygon[(best + n - 1) % n], polygon[best], polygon[(best + 1) % n]));
            polygon.RemoveAt(best);
        }

        // Bisect only interior edges. Both adjacent triangles use the same split, and original
        // boundary vertices stay bit-identical on the two sides of every STEP seam.
        if (!chart.Plane)
            for (int pass = 0; ; pass++)
            {
                if (pass > 18 || patch.Count > 150_000) throw Invalid();
                var marked = new Dictionary<(int, int), int>();
                (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
                void Mark(int a, int b)
                {
                    var key = Key(a, b);
                    if (!marked.TryAdd(key, 0))
                    {
                        var t = UV.Mid(uv[a], uv[b]); var p = chart.Evaluate(t);
                        var mid = (vertices[a] + vertices[b]) / 2;
                        if ((chart.Evaluate(chart.Project(mid)) - mid).Length > chord)
                        {
                            int id = Add(p); uv.Add(id, t); marked[key] = id + 1;
                        }
                    }
                }
                foreach (var (a, b, c) in patch) { Mark(a, b); Mark(b, c); Mark(c, a); }
                if (marked.Values.All(id => id == 0)) break;
                var next = new List<(int, int, int)>();
                void Split(int a, int b, int c)
                {
                    int i = marked[Key(a, b)] - 1, j = marked[Key(b, c)] - 1, k = marked[Key(c, a)] - 1;
                    if (i < 0 && j < 0 && k < 0) { next.Add((a, b, c)); return; }
                    if (i < 0 || j < 0 && k >= 0) { Split(b, c, a); return; }
                    next.Add((a, i, k < 0 ? c : k));
                    next.Add((i, b, j < 0 ? c : j));
                    if (j >= 0) next.Add((i, j, k < 0 ? c : k));
                    if (k >= 0) next.Add((c, k, j));
                }
                foreach (var (a, b, c) in patch) Split(a, b, c);
                patch = next;
            }
        if (original is not null)
        {
            // Every internal diagonal (including the hole bridge) must cancel. The only
            // remaining directed edges must be those of the original STEP bounds.
            var boundary = new HashSet<(int, int)>();
            void EdgeUse(int a, int b)
            {
                if (!boundary.Remove((b, a)) && !boundary.Add((a, b))) ExactPolyhedron = false;
            }
            for (int i = 0; i < original.Length; i++) EdgeUse(original[(i + 1) % original.Length], original[i]);
            foreach (var (a, b, c) in patch)
            {
                EdgeUse(a, b); EdgeUse(b, c); EdgeUse(c, a);
                ExactPolyhedron &= sign * Turn(a, b, c) > 0;
            }
            ExactPolyhedron &= boundary.Count == 0 && patch.Count == original.Length - 2;
        }
        foreach (var (a, b, c) in patch) triangles.Add(new(a, b, c, number));
    }
}

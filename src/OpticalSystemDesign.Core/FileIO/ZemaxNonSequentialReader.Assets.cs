using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static string? FindAsset(string? directory, string reference, string? catalogFolder = null)
    {
        if (directory is null || string.IsNullOrWhiteSpace(reference) || Path.GetFileName(reference) != reference
            || reference.Any(c => c < 32 || "/\\:<>\"|?*".Contains(c))) return null;
        var relativeFolders = catalogFolder is not null ? new[] { catalogFolder } : Path.GetExtension(reference).ToLowerInvariant() switch
        {
            ".tob" => new[] { "Objects/Tabulated Objects" },
            ".bsdf" => new[] { "ScatterData" },
            ".pob" => new[] { "Objects/Polygon Objects" },
            ".step" or ".stp" or ".zmn" => new[] { "Objects/CAD Files", "CAD Files" },
            ".uda" => new[] { "Objects/Apertures" },
            ".ies" => new[] { "Objects/Sources/IESNA", "Sources/IESNA" },
            ".dat" or ".ray" => new[] { "Objects/Sources/Source Files", "Sources/Source Files" },
            ".zas" or ".zes" or ".zqe" => new[] { "Objects/Phosphors and Fluorescence Files" },
            ".bmp" or ".png" or ".jpg" or ".jpeg" => new[] { "Objects/Bitmaps", "IMAFiles", "Images" },
            _ => Array.Empty<string>()
        };
        var current = new DirectoryInfo(directory);
        for (var depth = 0; current is not null && depth < 8; depth++, current = current.Parent)
        {
            var folders = relativeFolders.Select(folder => Path.Combine(current.FullName, folder));
            if (depth == 0 || catalogFolder != "Coatings") folders = folders.Prepend(current.FullName);
            foreach (var folder in folders)
            {
                var path = Path.Combine(folder, reference);
                if (OperatingSystem.IsWindows() && File.Exists(path)) return path;
                // Native resource references are case insensitive, including on a case-sensitive host.
                if (Directory.Exists(folder))
                {
                    var matches = Directory.EnumerateFiles(folder).Take(4097)
                        .Where(p => string.Equals(Path.GetFileName(p), reference, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (matches.Length > 1) throw new InvalidDataException($"资源名称存在大小写冲突：{reference}");
                    if (matches.Length == 1) return matches[0];
                }
            }
        }
        if (Path.GetExtension(reference).ToLowerInvariant() is ".zas" or ".zes" or ".zqe")
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (!string.IsNullOrWhiteSpace(documents))
            {
                var local = Path.Combine(documents, "Zemax", "Objects", "Phosphors and Fluorescence Files", reference);
                if (File.Exists(local)) return local;
            }
        }
        return null;
    }

    private static IReadOnlyList<NscApertureVertex> ReadPolygonAperture(string encoded)
    {
        if (encoded.Length > 128 * 1024) throw new InvalidDataException("口径文件超过读取限额。");
        var vertices = new List<NscApertureVertex>();
        var closed = false;
        var text = ZemaxZmxReader.Decode(Convert.FromBase64String(encoded));
        foreach (var raw in text.Split('\n'))
        {
            var fields = Tokens(raw.Split('!', 2)[0]);
            if (fields.Count == 0) continue;
            if (fields[0].Equals("BRK", StringComparison.OrdinalIgnoreCase))
            {
                closed |= vertices.Count > 0;
                continue;
            }
            if (fields[0].Equals("POL", StringComparison.OrdinalIgnoreCase) && fields.Count == 6 && vertices.Count == 0)
            {
                var count = Integer(fields[4]);
                var radius = Number(fields[3]);
                if (count is < 3 or > 256 || radius <= 0) throw new InvalidDataException("正多边形口径无效。");
                var cx = Number(fields[1]); var cy = Number(fields[2]); var angle = Number(fields[5]) * Math.PI / 180;
                for (var i = 0; i < count; i++)
                    vertices.Add(new(cx + radius * Math.Cos(angle + i * 2 * Math.PI / count),
                        cy + radius * Math.Sin(angle + i * 2 * Math.PI / count)));
                closed = true;
                continue;
            }
            if (fields[0].Equals("LIN", StringComparison.OrdinalIgnoreCase)) fields.RemoveAt(0);
            if (fields.Count != 2) throw new InvalidDataException("尚未支持此自定义口径记录。");
            var x = Number(fields[0]); var y = Number(fields[1]);
            // UDA uses the origin as a contour terminator, including for Extruded objects.
            if (Math.Abs(x) < 1e-6 && Math.Abs(y) < 1e-6)
            {
                closed |= vertices.Count > 0;
                continue;
            }
            if (closed || vertices.Count >= 256) throw new InvalidDataException("该自定义口径包含多个轮廓或过多顶点。");
            vertices.Add(new(x, y));
        }
        if (vertices.Count > 2 && vertices[0] == vertices[^1]) vertices.RemoveAt(vertices.Count - 1);
        return vertices;
    }

    private static (NonSequentialMeshAsset Mesh, NonSequentialSurfaceBehavior Behavior) ReadPolygon(
        string text, string reference, double scale, bool volume, NonSequentialSurfaceBehavior materialBehavior)
    {
        if (!double.IsFinite(scale) || scale <= 0) throw new InvalidDataException("多边形缩放必须为正有限值。");
        var indices = new Dictionary<int, int>(); var vertices = new List<Vector3D>();
        var triangles = new List<NonSequentialMeshTriangle>();
        var behaviors = new HashSet<NonSequentialSurfaceBehavior>();
        foreach (var line in text.Split('\n'))
        {
            var t = Tokens(line.Split('!', 2)[0]); if (t.Count == 0) continue;
            switch (t[0].ToUpperInvariant())
            {
                case "V" when t.Count == 5:
                    var number = Integer(t[1]);
                    if (number < 1 || !indices.TryAdd(number, vertices.Count)) throw new InvalidDataException("多边形顶点编号无效或重复。");
                    vertices.Add(new(Number(t[2]) * scale, Number(t[3]) * scale, Number(t[4]) * scale));
                    break;
                case "T":
                case "R":
                    var count = t[0].Equals("T", StringComparison.OrdinalIgnoreCase) ? 3 : 4;
                    if (t.Count < count + 1 || t.Count > count + 3) throw new InvalidDataException("多边形面记录长度无效。");
                    // Older shipped POB resources omit the interaction flag (the default is zero).
                    var flag = t.Count > count + 1 ? Integer(t[count + 1]) : 0;
                    var behavior = flag switch
                    {
                        -1 => NonSequentialSurfaceBehavior.Absorbing,
                        0 => materialBehavior,
                        1 => NonSequentialSurfaceBehavior.Reflective,
                        _ => throw new InvalidDataException("多边形面的交互标记无效。")
                    };
                    behaviors.Add(behavior);
                    var interaction = flag switch
                    {
                        -1 => MeshFacetInteraction.Absorb,
                        1 => MeshFacetInteraction.Reflect,
                        _ => MeshFacetInteraction.Inherit
                    };
                    var nativeFace = t.Count == count + 3 ? Integer(t[count + 2]) : 0;
                    if (nativeFace < 0 || nativeFace == int.MaxValue) throw new InvalidDataException("多边形面编号无效。");
                    // STARMESH reserves positive face identities; native zero is represented by one.
                    int Vertex(int i) => indices.TryGetValue(Integer(t[i]), out var index) ? index
                        : throw new InvalidDataException("多边形面引用了未定义顶点。");
                    triangles.Add(new(Vertex(1), Vertex(2), Vertex(3), nativeFace + 1, interaction));
                    if (count == 4) triangles.Add(new(Vertex(1), Vertex(3), Vertex(4), nativeFace + 1, interaction));
                    break;
                case "I": case "C": case "N": break;
                default: throw new InvalidDataException($"未知多边形资源记录：{t[0]}");
            }
            if (vertices.Count > 16384 || triangles.Count > 8192) throw new InvalidDataException("多边形资源超过几何预算。");
        }
        if (behaviors.Count == 0) throw new InvalidDataException("多边形资源缺少面。");
        var uniform = behaviors.Count == 1;
        var selected = uniform ? behaviors.Single() : materialBehavior;
        if (uniform)
        {
            for (var i = 0; i < triangles.Count; i++)
                triangles[i] = triangles[i] with { Interaction = MeshFacetInteraction.Inherit };
        }
        else if (!behaviors.Contains(NonSequentialSurfaceBehavior.Refractive) && selected == NonSequentialSurfaceBehavior.Refractive)
        {
            selected = NonSequentialSurfaceBehavior.Absorbing;
        }
        if (!volume && selected == NonSequentialSurfaceBehavior.Refractive) throw new InvalidDataException("开放多边形不能作为体折射介质。");
        var mesh = NonSequentialStlImporter.FromGeometry(vertices, triangles, reference, uniform ? "POB/triangles/1" : "POB/triangles/2", conformBoundaryEdges: true);
        return (mesh, selected);
    }
}

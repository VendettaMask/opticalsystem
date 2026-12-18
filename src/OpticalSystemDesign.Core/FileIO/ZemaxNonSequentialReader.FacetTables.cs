using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static NonSequentialMeshAsset ReadFacetTable(string name, string encoded, bool toroidal,
        IReadOnlyDictionary<int, double> parameters, NonSequentialSurfaceBehavior behavior)
    {
        var profile = new List<(double Y, double Z)>();
        double P(int index) => parameters.TryGetValue(index, out var value) ? value : throw new InvalidDataException("轮廓表缺少分区参数。");
        var scale = P(1);
        if (!(scale > 0)) throw new InvalidDataException("轮廓表缩放必须为正。");
        foreach (var line in ZemaxZmxReader.Decode(Convert.FromBase64String(encoded)).Split('\n'))
        {
            var columns = Tokens(line.Split('!', 2)[0]);
            if (columns.Count == 0) continue;
            if (columns.Count != 2 || profile.Count >= 247) throw new InvalidDataException("分面轮廓表格式或分区数无效。");
            profile.Add((Number(columns[0]) * scale, Number(columns[1]) * scale));
        }
        if (profile.Count < 2 || parameters.Count != profile.Count + 3) throw new InvalidDataException("轮廓表与分面数不一致。");
        // Generate the sweep in the TOB coordinate system, then apply the
        // object scale to the swept vertices, including the rotation axis.
        var radius = P(2) * scale;
        var start = P(3);
        var stop = P(4);
        bool extrude = toroidal && radius == 0;
        if (!toroidal && profile.Any(point => point.Y < 0) || stop <= start ||
            !extrude && stop - start > 360 || !toroidal && radius == 0 && behavior == NonSequentialSurfaceBehavior.Refractive)
            throw new InvalidDataException("轮廓表范围或介质无效。");
        var vertices = new List<Vector3D>();
        var indices = new Dictionary<Vector3D, int>();
        var triangles = new List<NonSequentialMeshTriangle>();
        int Vertex((double Y, double Z) section, int index, int count)
        {
            double angle = index == count && stop - start == 360 ? start : start + (stop - start) * index / count;
            var rad = angle * Math.PI / 180;
            var v = extrude ? new Vector3D(angle * scale, section.Y, section.Z)
                : toroidal ? new Vector3D((radius - section.Z) * Math.Sin(rad), section.Y, radius + (section.Z - radius) * Math.Cos(rad))
                : new Vector3D(section.Y * Math.Cos(rad), section.Y * Math.Sin(rad), section.Z);
            if (indices.TryGetValue(v, out int existing)) return existing;
            indices.Add(v, vertices.Count);
            vertices.Add(v);
            return vertices.Count - 1;
        }
        for (int zone = 0; zone + 1 < profile.Count; zone++)
        {
            var facets = extrude ? 1 : P(zone + 5);
            if (facets < 1 || facets != Math.Truncate(facets) || triangles.Count + 2 * facets > 100000)
                throw new InvalidDataException("轮廓表分面数无效或超过网格预算。");
            int count = (int)facets;
            for (int i = 0; i < count; i++)
            {
                int a = Vertex(profile[zone], i, count), b = Vertex(profile[zone], i + 1, count);
                int c = Vertex(profile[zone + 1], i + 1, count), d = Vertex(profile[zone + 1], i, count);
                if (a != b && a != c && b != c) triangles.Add(new(a, b, c));
                if (a != c && a != d && c != d) triangles.Add(new(a, c, d));
            }
        }
        return NonSequentialStlImporter.FromGeometry(vertices, triangles, name, "Zemax/TOB/faceted");
    }
}

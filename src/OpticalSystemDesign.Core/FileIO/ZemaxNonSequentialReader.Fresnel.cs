using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Core.FileIO;

public static partial class ZemaxNonSequentialReader
{
    private static FresnelLensProfile ReadFresnelProfile(string type, IReadOnlyDictionary<int, double> parameters,
        double unit, string asset, IReadOnlyDictionary<string, string> contents)
    {
        double P(int index) => parameters.TryGetValue(index, out var v) && double.IsFinite(v)
            ? v : throw new InvalidDataException($"无效菲涅耳参数 {index}。");
        if (type == "NSC_TFRR")
        {
            if (parameters.Count != 2 || P(1) <= 0 || P(2) != 1 || !contents.TryGetValue(asset, out var encoded))
                throw new InvalidDataException("旋转剖面需要有效缩放、封闭体和轮廓表。");
            var points = new List<FresnelVertex>();
            foreach (var line in ZemaxZmxReader.Decode(Convert.FromBase64String(encoded)).Split('\n'))
            {
                var cols = Tokens(line.Split('!', 2)[0]);
                if (cols.Count == 0) continue;
                if (cols.Count != 2 || points.Count >= 50000) throw new InvalidDataException("旋转剖面表格式无效。");
                points.Add(new(Number(cols[0]) * P(1) * unit, Number(cols[1]) * P(1) * unit));
            }
            if (points.Count < 4 || points[0].R != 0 || points[^1].R != 0 ||
                points[^2].Z != points[^1].Z || points[^3].R != points[^2].R ||
                points.Take(points.Count - 1).Zip(points.Skip(1).Take(points.Count - 2)).Any(pair => pair.First.R > pair.Second.R))
                throw new InvalidDataException("尚不支持该表的开放或回折边界。");
            return new(points.ToArray(), 0);
        }
        bool ideal = type == "NSC_FRE2";
        if (parameters.Count != (ideal ? 14 : 16) || P(1) <= 0 || P(2) < 0)
            throw new InvalidDataException("菲涅耳透镜尺寸或参数数量无效。");
        var radius = P(1); var thickness = P(ideal ? 3 : 5); var column = ideal ? 5 : 6;
        var coefficients = Enumerable.Range(0, 8).Select(i => P(column + 2 + i)).ToArray();
        var surface = new EvenAsphereGeometry(P(column), P(column + 1), coefficients);
        var meridian = new List<FresnelVertex> { new(0, 0) };
        void Add(double r, double z)
        {
            if (!double.IsFinite(z) || meridian.Count >= 49998 || !double.IsFinite(r)) throw new InvalidDataException("菲涅耳轮廓超出定义域或分区上限。");
            var p = new FresnelVertex(r * unit, z * unit);
            if (meridian[^1] != p) meridian.Add(p);
        }
        FresnelNormalProfile? normal = null;
        if (ideal)
        {
            if (thickness <= 0) throw new InvalidDataException("理想菲涅耳基底厚度必须为正。");
            Add(radius, 0);
            normal = new(P(column) * unit, P(column + 1),
                coefficients.Select((c, i) => c / Math.Pow(unit, 2 * i + 1)).ToArray(), P(4) != 0);
        }
        else
        {
            var groove = P(3); var pitch = Math.Tan(Math.Abs(P(4)) * Math.PI / 180);
            int segments = (int)P(16);
            if (groove == 0 || thickness == 0 || Math.Abs(P(4)) >= 90 || segments < 1 || segments > 20 || segments != P(16))
                throw new InvalidDataException("菲涅耳槽宽、拔模角或细分数量无效。");
            for (double start = 0; start < radius;)
            {
                var reference = surface.Sag(start, 0);
                double Sag(double r) => surface.Sag(r, 0) - reference;
                double FacetSag(double r, double outer)
                {
                    double step = (outer - start) / segments;
                    int segment = Math.Clamp((int)((r - start) / step), 0, segments - 1);
                    double a = start + segment * step, b = segment == segments - 1 ? outer : start + (segment + 1) * step;
                    return Sag(a) + (Sag(b) - Sag(a)) * (r - a) / (b - a);
                }
                double end, next;
                if (groove > 0)
                {
                    if (Math.Abs(Sag(radius)) <= groove) end = radius;
                    else
                    {
                        // Depth-defined Fresnel 1 stores each ridge at the midpoint of
                        // its radial construction interval measured from the preceding root.
                        // Its working normal is the chord to this constructed vertex.
                        var root = Root(start, radius, r => Math.Abs(Sag(r)) - groove);
                        var interval = radius / (1000 * 512);
                        var cell = Math.Floor((root - start) / interval);
                        end = Math.Min(radius, start + (cell + 0.5) * interval);
                    }
                    next = Math.Min(radius, end + Math.Abs(Sag(end)) * pitch);
                    if (next == radius) end = radius;
                }
                else
                {
                    next = Math.Min(radius, start - 1 / groove);
                    end = next == radius || pitch == 0 ? next : Root(start, next, r => r + Math.Abs(FacetSag(r, next)) * pitch - next);
                }
                if (!(end > start && next > start)) throw new InvalidDataException("菲涅耳槽没有正宽度。");
                for (int j = 1; j <= segments; j++)
                {
                    // Frequency fixes the endpoints of the optical facet. The draft face
                    // trims that facet without changing its slope.
                    var outer = groove < 0 ? next : end;
                    var r = Math.Min(end, j == segments ? outer : start + (outer - start) * j / segments);
                    Add(r, groove < 0 ? FacetSag(r, outer) : Sag(r));
                    if (r == end) break;
                }
                if (next < radius) Add(next, 0);
                start = next;
            }
        }
        if (meridian.Any(p => (thickness * unit - p.Z) * Math.Sign(thickness) <= 0))
            throw new InvalidDataException("菲涅耳工作面与基底相交。");
        Add(radius, thickness); Add(0, thickness);
        return new(meridian.ToArray(), P(2) * unit, normal);

        static double Root(double low, double high, Func<double, double> residual)
        {
            for (int i = 0; i < 64; i++)
            {
                var mid = low + (high - low) * 0.5;
                if (mid == low || mid == high) break;
                if (residual(mid) > 0) high = mid; else low = mid;
            }
            return (low + high) * 0.5;
        }
    }
}

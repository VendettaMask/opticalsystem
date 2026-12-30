using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public readonly record struct FreeformZPoint(double Z, double Radius);

/// <summary>A natural cubic meridian revolved about local Z. Distances are in mm.</summary>
public sealed record FreeformZParameters : NonSequentialObjectParameters
{
    public IReadOnlyList<FreeformZPoint> Points { get; }
    public bool Solid { get; init; }
    public string Material { get; init; }
    public NonSequentialSurfaceBehavior Behavior { get; init; }
    internal readonly record struct Piece(double A, double B, double C, double D)
    {
        public double At(double t) => A + t * (B + t * (C + t * D));
        public double Slope(double t) => B + t * (2 * C + t * 3 * D);
    }
    internal IReadOnlyList<Piece> Pieces { get; }
    internal double MaxRadius { get; }

    [JsonConstructor]
    public FreeformZParameters(IReadOnlyList<FreeformZPoint> points, bool solid = true,
        string material = "N-BK7", NonSequentialSurfaceBehavior behavior = NonSequentialSurfaceBehavior.Refractive)
    {
        if (points is not { Count: >= 5 and <= 124 } || points[0].Z != 0)
            throw new InvalidDataException("旋转自由曲面需要从 Z = 0 开始的 5 至 124 个控制点。");
        Points = Array.AsReadOnly(points.ToArray());
        Solid = solid;
        Material = material;
        Behavior = behavior;
        int n = Points.Count;
        var dz = new double[n - 1];
        var slope = new double[n - 1];
        var upper = new double[n];
        var c = new double[n];
        double max = 0;
        for (int i = 0; i < n; ++i)
        {
            var p = Points[i];
            if (!double.IsFinite(p.Z) || !double.IsFinite(p.Radius) || p.Radius < 0 || i > 0 && p.Z <= Points[i - 1].Z)
                throw new InvalidDataException("控制点须按 Z 严格递增，半径须为非负有限值。");
            max = Math.Max(max, p.Radius);
            if (i == 0) continue;
            dz[i - 1] = p.Z - Points[i - 1].Z;
            slope[i - 1] = (p.Radius - Points[i - 1].Radius) / dz[i - 1];
        }
        // Tridiagonal solve with zero curvature at both ends.
        for (int i = 1; i < n - 1; ++i)
        {
            var diagonal = 2 * (dz[i - 1] + dz[i]) - dz[i - 1] * upper[i - 1];
            upper[i] = dz[i] / diagonal;
            c[i] = (3 * (slope[i] - slope[i - 1]) - dz[i - 1] * c[i - 1]) / diagonal;
        }
        var pieces = new Piece[n - 1];
        for (int i = n - 2; i >= 0; --i)
        {
            c[i] -= upper[i] * c[i + 1];
            var piece = pieces[i] = new(Points[i].Radius, slope[i] - dz[i] * (2 * c[i] + c[i + 1]) / 3,
                c[i], (c[i + 1] - c[i]) / (3 * dz[i]));
            // A cubic lies in the convex hull of its Bezier controls, including any overshoot.
            max = Math.Max(max, Math.Max(Math.Abs(piece.A + dz[i] * piece.B / 3),
                Math.Abs(Points[i + 1].Radius - dz[i] * piece.Slope(dz[i]) / 3)));
            if (!double.IsFinite(piece.D) || !double.IsFinite(piece.C) || !double.IsFinite(piece.B))
                throw new InvalidDataException("控制点间距无效。");
        }
        MaxRadius = max;
        Pieces = Array.AsReadOnly(pieces);
        Validate();
    }

    internal void Validate()
    {
        if (!(MaxRadius > 0 && double.IsFinite(MaxRadius)) || !Enum.IsDefined(Behavior)
            || Behavior == NonSequentialSurfaceBehavior.Refractive && (!Solid || string.IsNullOrWhiteSpace(Material)))
            throw new InvalidDataException("旋转自由曲面的口径或交互无效，折射需要封闭实体与材料。");
    }

    internal Vector3D[][] Faces()
    {
        const int sides = 64, slices = 16;
        var faces = new List<Vector3D[]>();
        Vector3D[] Ring(double z, double radius) => Enumerable.Range(0, sides)
            .Select(i => new Vector3D(Math.Abs(radius) * Math.Cos(Math.Tau * i / sides),
                Math.Abs(radius) * Math.Sin(Math.Tau * i / sides), z)).ToArray();
        var ring = Ring(0, Points[0].Radius);
        if (Solid && Points[0].Radius > 0) faces.Add(ring.Reverse().ToArray());
        for (int k = 0; k < Pieces.Count; ++k)
            for (int j = 1; j <= slices; ++j)
            {
                double t = (Points[k + 1].Z - Points[k].Z) * j / slices;
                var next = j == slices ? Ring(Points[k + 1].Z, Points[k + 1].Radius) : Ring(Points[k].Z + t, Pieces[k].At(t));
                for (int i = 0; i < sides; ++i)
                {
                    int a = (i + 1) % sides;
                    if (ring[i] == ring[a]) faces.Add([ring[i], next[a], next[i]]);
                    else if (next[i] == next[a]) faces.Add([ring[i], ring[a], next[i]]);
                    else faces.Add([ring[i], ring[a], next[a], next[i]]);
                }
                ring = next;
            }
        if (Solid && Points[^1].Radius > 0) faces.Add(ring);
        return faces.ToArray();
    }
}

/// <summary>The centre is ring one. The number and power of rays are per emitter.</summary>
public sealed record HexagonalSourceArray(int Rings, double PitchMillimeters)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Count => checked(1 + 3 * Rings * (Rings - 1));
    internal void Validate()
    {
        if (Rings is < 1 or > 577 || !double.IsFinite(PitchMillimeters) || PitchMillimeters <= 0)
            throw new InvalidDataException("六角阵列需要正间距，单元总数不得超过一百万。");
    }

    internal IEnumerable<Vector3D> Centers()
    {
        int r = Rings - 1;
        for (int i = -r; i <= r; i++)
            for (int j = Math.Max(-r, -i - r); j <= Math.Min(r, -i + r); j++)
                yield return new Vector3D(Math.Sqrt(3) * .5 * i * PitchMillimeters, (j + .5 * i) * PitchMillimeters, 0);
    }
}

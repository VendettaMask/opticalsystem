using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Eight-dimensional Sobol emission samples, independent of subsequent branch traversal.</summary>
internal sealed class NonSequentialSobolSource : Random
{
    private static readonly uint[][] Directions = BuildDirections();
    // The second point-source angle, rectangle Y and ellipse chord use a degree-two polynomial
    // with starting numerators 1,1. The generic third dimension uses 1,3.
    private static readonly uint[] Chord = BuildChordDirections();
    private readonly uint[] _shifts = new uint[8];
    private uint _gray;
    private int _dimension;
    internal NonSequentialSobolSource(int seed)
    {
        if (seed == 1) return;
        var scramble = new Random(seed);
        for (var i = 0; i < _shifts.Length; i++) _shifts[i] = (uint)scramble.NextInt64(1L << 32);
    }
    internal void BeginRay(int index, int dimension = 0) { var n = (uint)index + 1; _gray = n ^ (n >> 1); _dimension = dimension; }
    internal static NonSequentialSobolSource ForOrder(int seed, int order)
    {
        // Random(+k) and Random(-k) share their stream. Map distinct order
        // numbers to distinct positive shifts and reserve 1 for the base sequence.
        const long span = int.MaxValue - 2L;
        var index = (seed * 16777619L - order - 2) % span;
        return new((int)(2 + (index < 0 ? index + span : index)));
    }
    public override double NextDouble()
    {
        if (_dimension >= Directions.Length) throw new NotSupportedException("此光源发射分布需要超过8个Sobol维度。");
        var dimension = _dimension++;
        return Coordinate(Directions[dimension], dimension);
    }
    private double Coordinate(uint[] coefficients, int dimension)
    {
        var value = _shifts[dimension]; var bits = _gray; var bit = 0;
        while (bits != 0) { if ((bits & 1) != 0) value ^= coefficients[bit]; bit++; bits >>= 1; }
        return value / 4294967296d;
    }
    internal static bool UsesEllipseTransform(NonSequentialObjectParameters parameters) =>
        parameters is SourceEllipseParameters
        {
            Physics.UseSobolSampling: true,
            AngularDistribution: NonSequentialSurfaceSourceAngularDistribution.VirtualPoint,
            MinimumXHalfWidthMillimeters: 0, MinimumYHalfWidthMillimeters: 0
        };

    internal static bool UsesRectangleTransform(NonSequentialObjectParameters parameters) =>
        parameters is SourceRectangleParameters
        {
            Physics.UseSobolSampling: true,
            AngularDistribution: NonSequentialSurfaceSourceAngularDistribution.VirtualPoint,
            MinimumXHalfWidthMillimeters: 0, MinimumYHalfWidthMillimeters: 0
        };

    internal Vector3D Rectangle(double width, double height)
    {
        var (u, v) = PointCoordinates();
        return new(width * (u - .5), height * (v - .5), 0);
    }

    // Reserve dimension zero for wavelength even for a monochromatic point source.
    internal (double U, double V) PointCoordinates()
    {
        _dimension = 3;
        return (Coordinate(Directions[1], 1), Coordinate(Chord, 2));
    }

    internal Vector3D Ellipse(double width, double height)
    {
        // Dimension zero is reserved for wavelength, even for monochromatic light.
        // Invert the normalized disk marginal, then sample its vertical chord.
        var (u, v) = PointCoordinates();
        var target = (u - .5) * Math.PI;
        var x = 2 * u - 1;
        for (var i = 0; i < 24; i++)
        {
            var c = Math.Sqrt(1 - x * x);
            if (c == 0) break;
            var step = (target - Math.Asin(x) - x * c) / (2 * c);
            if (Math.Abs(step) < 2e-15) break;
            x = Math.Clamp(x + step, -1, 1);
        }
        return new(width * .5 * x, height * .5 * (2 * v - 1) * Math.Sqrt(1 - x * x), 0);
    }

    private static uint[] BuildChordDirections()
    {
        var v = new uint[32]; v[0] = 1u << 31; v[1] = 1u << 30;
        for (var i = 2; i < v.Length; i++) v[i] = v[i - 2] ^ (v[i - 2] >> 2) ^ v[i - 1];
        return v;
    }
    private static uint[][] BuildDirections()
    {
        var seeds = new[] { (0, 0, Array.Empty<int>()), (1, 0, new[] { 1 }), (2, 1, new[] { 1, 3 }),
            (3, 1, new[] { 1, 3, 1 }), (3, 2, new[] { 1, 1, 1 }), (4, 1, new[] { 1, 1, 3, 3 }),
            (4, 4, new[] { 1, 3, 5, 13 }), (5, 2, new[] { 1, 1, 5, 5, 17 }) };
        var result = new uint[seeds.Length][];
        for (var d = 0; d < seeds.Length; d++)
        {
            var (degree, polynomial, initial) = seeds[d]; var v = result[d] = new uint[32];
            for (var j = 0; j < 32; j++)
            {
                if (d == 0) v[j] = 1u << (31 - j);
                else if (j < degree) v[j] = (uint)initial[j] << (31 - j);
                else
                {
                    v[j] = v[j - degree] ^ (v[j - degree] >> degree);
                    for (var k = 1; k < degree; k++) if (((polynomial >> (degree - 1 - k)) & 1) != 0) v[j] ^= v[j - k];
                }
            }
        }
        return result;
    }
}

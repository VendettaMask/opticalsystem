using System.Numerics;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.Tolerancing;

/// <summary>Standard sag add-ons calibrated on the OpticStudio ISO sampling disk.</summary>
internal static class IsoToleranceGrid
{
    private const int Radius = 128;
    private static readonly (int N, int M)[] Full = ZernikeFitEngine.StandardIndices(37)
        .Skip(4).Select(o => (o.N, o.M)).ToArray();
    private static readonly (int N, int M)[] Radial = [(4, 0), (6, 0), (8, 0), (10, 0)];
    // Relative powers observed in the saved Standard sag add-on for C (Z11, Z22, Z37, Z56).
    private static readonly int[] RadialPowers = [0, 17, 32, 33];
    private static readonly Lazy<double[][]> FullBasis = new(() => Basis(Full));
    private static readonly Lazy<double[][]> RadialBasis = new(() => Basis(Radial));

    public static IsoSurfaceFigure Endpoint(SurfaceFormMode mode, double value, bool? bPrecedesC)
    {
        // Native TDE order matters. In B,C order the first operand retains its initial
        // signed spectrum (one part in 33 per term before attenuation). C contributes Z56.
        // In C,B order the second operand excludes the radial terms already used by C.
        if (bPrecedesC == true && mode == SurfaceFormMode.IsoRotationalIrregularityPv)
            return new([(10, 0)], [Math.Abs(value) / 2], 0);
        if (mode == SurfaceFormMode.IsoIrregularityPv && bPrecedesC == true)
            return Create(mode, value, null, initialSpectrum: true);
        return Create(mode, mode == SurfaceFormMode.IsoIrregularityRms ? value : Math.Abs(value), null,
            nonRotating: mode == SurfaceFormMode.IsoIrregularityPv && bPrecedesC == false);
    }

    public static IsoSurfaceFigure Create(SurfaceFormMode mode, double magnitude, Random? random,
        bool nonRotating = false, bool initialSpectrum = false)
    {
        var radial = mode == SurfaceFormMode.IsoRotationalIrregularityPv;
        var orders = radial ? Radial : Full;
        var coefficients = new double[orders.Length];
        double piston = 0, sumSquares = 0;
        for (var i = 0; i < orders.Length; i++)
        {
            var (n, m) = orders[i];
            if (nonRotating && m == 0) continue;
            var draw = random is null ? 1 : VariableRangePerturbation.SampleDelta(random, -1, 1, true, sigmaSpan: 2);
            var value = draw * Math.Pow(.9, radial ? RadialPowers[i] : i);
            sumSquares += value * value;
            coefficients[i] = value * ZernikeFitEngine.StandardNormalization(n, m);
            if (m == 0) piston -= (n % 4 == 0 ? 1 : -1) * coefficients[i];
        }
        // The vertex is at zero. The native D statistic includes the resulting piston.
        var denominator = initialSpectrum ? orders.Length : mode == SurfaceFormMode.IsoIrregularityRms
            ? Math.Sqrt(sumSquares + piston * piston) : Span(Sag(coefficients, radial));
        if (!(denominator > 0)) throw new InvalidOperationException("Degenerate ISO surface realization.");
        var scale = magnitude / denominator;
        for (var i = 0; i < orders.Length; i++) coefficients[i] *= scale;
        return new(orders, coefficients, scale * piston);
    }

    internal static IsoSurfaceFigure CreateJoint(double total, double rotational, Random random)
    {
        if (!(total > 0) || rotational < 0 || rotational > total)
            throw new ArgumentOutOfRangeException(nameof(rotational));
        var symmetric = Create(SurfaceFormMode.IsoRotationalIrregularityPv, rotational / total, random);
        var asymmetric = Create(SurfaceFormMode.IsoIrregularityPv, 1, random, nonRotating: true);
        var c = Sag(symmetric.Coefficients, true);
        var b = Sag(asymmetric.Coefficients, false);
        // P-V of c + k*b is convex in k, and bounded below by k - PV(c).
        // Starting at k=0 inside the permitted interval selects its upper endpoint.
        double lo = 0, hi = 2;
        for (var iteration = 0; iteration < 36; iteration++)
        {
            var k = .5 * (lo + hi);
            if (Span(c, b, k) > 1) hi = k;
            else lo = k;
        }
        return new([.. symmetric.Orders, .. asymmetric.Orders],
            [.. symmetric.Coefficients.Select(x => total * x), .. asymmetric.Coefficients.Select(x => total * lo * x)],
            symmetric.Piston * total);
    }

    private static double[][] Basis((int N, int M)[] orders)
    {
        var points = new List<(double X, double Y)>();
        for (var i = -Radius; i <= Radius; i++)
        for (var j = -Radius; j <= Radius; j++)
            if (i * i + j * j <= Radius * Radius)
                points.Add(((double)i / Radius, (double)j / Radius));
        return orders.Select(o => points.Select(p =>
            FringeZernikeBasis.EvaluateOrder(o.N, o.M, p.X, p.Y).Value).ToArray()).ToArray();
    }

    private static double[] Sag(double[] coefficients, bool radial)
    {
        var basis = (radial ? RadialBasis : FullBasis).Value;
        var result = new double[basis[0].Length];
        for (var i = 0; i < coefficients.Length; i++)
        {
            if (coefficients[i] == 0) continue;
            var scale = new Vector<double>(coefficients[i]);
            var j = 0;
            for (; j <= result.Length - Vector<double>.Count; j += Vector<double>.Count)
                (new Vector<double>(basis[i], j) * scale + new Vector<double>(result, j)).CopyTo(result, j);
            for (; j < result.Length; j++) result[j] += coefficients[i] * basis[i][j];
        }
        return result;
    }

    private static double Span(double[] sag, double[]? other = null, double scale = 0)
    {
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (var i = 0; i < sag.Length; i++)
        {
            var value = sag[i] + (other is null ? 0 : scale * other[i]);
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        return max - min;
    }
}

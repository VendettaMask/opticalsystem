using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record DiodeAxis(double DivergenceDegrees = 10, double AngularExponent = 1,
    int Count = 1, double Spacing = 0, double HalfWidth = 0, double SpatialWidth = 0, double SpatialExponent = 1)
{
    internal void Validate()
    {
        if (!double.IsFinite(DivergenceDegrees) || DivergenceDegrees is < 0 or >= 90 ||
            !double.IsFinite(AngularExponent) || AngularExponent is < 0.01 or > 50 ||
            Count is < 1 or > 100000 || !double.IsFinite(Spacing) ||
            !double.IsFinite(HalfWidth) || HalfWidth < 0 || !double.IsFinite(SpatialWidth) || SpatialWidth < 0 ||
            !double.IsFinite(SpatialExponent) || SpatialExponent < 0.01)
            throw new InvalidDataException("二极管阵列的尺寸或分布参数无效。");
    }

    internal double Offset(int i) => (i - (Count - 1) * 0.5) * Spacing;
}

public sealed record SourceDiodeParameters(DiodeAxis X, DiodeAxis Y, double Astigmatism = 0,
    double PowerWatts = 1, int WavelengthNumber = 1, int LayoutRayCount = 20, int AnalysisRayCount = 10000)
    : SourceParameters(PowerWatts, WavelengthNumber, LayoutRayCount, AnalysisRayCount)
{
    internal void Validate()
    {
        X.Validate();
        Y.Validate();
        if (!double.IsFinite(Astigmatism) || Astigmatism < 0 || (long)X.Count * Y.Count > 100000)
            throw new InvalidDataException("二极管阵列的像散距离或发光点数无效。");
    }
}

internal sealed class DiodeSampler(SourceDiodeParameters source)
{
    private readonly SymmetricDistribution _angleX = new(90, source.X.DivergenceDegrees, source.X.AngularExponent);
    private readonly SymmetricDistribution _angleY = new(90, source.Y.DivergenceDegrees, source.Y.AngularExponent);
    private readonly SymmetricDistribution _positionX = new(source.X.HalfWidth, source.X.SpatialWidth, source.X.SpatialExponent);
    private readonly SymmetricDistribution _positionY = new(source.Y.HalfWidth, source.Y.SpatialWidth, source.Y.SpatialExponent);

    internal (Vector3D Origin, Vector3D Direction) Next(Random random)
    {
        double tx = source.X.DivergenceDegrees == 0 ? 0 : Math.Tan(_angleX.Next(random) * Math.PI / 180);
        double ty = source.Y.DivergenceDegrees == 0 ? 0 : Math.Tan(_angleY.Next(random) * Math.PI / 180);
        double x = source.X.Offset((int)(random.NextDouble() * source.X.Count));
        double y = source.Y.Offset((int)(random.NextDouble() * source.Y.Count));
        x += source.Astigmatism > 0 ? source.Astigmatism * tx : _positionX.Next(random);
        if (source.Astigmatism == 0) y += _positionY.Next(random);
        var direction = new Vector3D(tx, ty, 1);
        return (new(x, y, 0), direction / direction.Length);
    }

    // Rejection sampling with a piecewise constant envelope. Both the interval
    // selection and acceptance use the actual truncated super-Gaussian density.
    private sealed class SymmetricDistribution
    {
        private readonly double _width;
        private readonly double _exponent;
        private readonly double _limit;
        private readonly List<(double Start, double End, double Value, double Total)> _bins = [];
        private readonly List<(double Start, double End, double Total)> _cdf = [];
        private double _cdfTotal;

        internal SymmetricDistribution(double limit, double width, double exponent)
        {
            _width = width;
            _exponent = exponent;
            _limit = limit;
            if (width == 0 || limit == 0) return;
            double total = 0;
            for (double lo = 0, hi = Math.Min(limit, width); lo < limit; hi = Math.Min(limit, 2 * hi))
            {
                double value = Density(lo);
                if (value == 0) break;
                total += (hi - lo) * value;
                _bins.Add((lo, hi, value, total));
                lo = hi;
            }
        }

        private double Density(double x) => Math.Exp(-2 * Math.Pow(x / _width, 2 * _exponent));

        private double Rule(double lower, double upper)
        {
            ReadOnlySpan<double> nodes = [0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363];
            ReadOnlySpan<double> weights = [0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763];
            var middle = (lower + upper) / 2; var half = (upper - lower) / 2;
            double total = 0;
            for (int i = 0; i < nodes.Length; i++)
                total += weights[i] * (Density(middle - half * nodes[i]) + Density(middle + half * nodes[i]));
            return half * total;
        }

        // Inverse CDF sampling gives each axis one fixed Sobol coordinate.
        // Adaptive integration resolves the original continuous density.
        private double Quantile(double uniform)
        {
            if (_cdf.Count == 0)
            {
                var queue = new PriorityQueue<(double Start, double End, double Mass, double Error, int Depth), double>();
                double mass = 0, error = 0;
                foreach (var bin in _bins)
                {
                    var estimate = Estimate(bin.Start, bin.End, 0);
                    queue.Enqueue(estimate, -estimate.Error); mass += estimate.Mass; error += estimate.Error;
                }
                while (error > 1e-14 * mass)
                {
                    var current = queue.Dequeue();
                    if (current.Depth >= 64 || queue.Count >= 65536)
                        throw new InvalidOperationException("二极管超高斯分布积分未收敛。");
                    var middle = (current.Start + current.End) / 2;
                    var a = Estimate(current.Start, middle, current.Depth + 1);
                    var b = Estimate(middle, current.End, current.Depth + 1);
                    queue.Enqueue(a, -a.Error); queue.Enqueue(b, -b.Error);
                    mass += a.Mass + b.Mass - current.Mass;
                    error = Math.Max(0, error + a.Error + b.Error - current.Error);
                }
                foreach (var part in queue.UnorderedItems.Select(p => p.Element).OrderBy(p => p.Start))
                {
                    _cdfTotal += part.Mass;
                    _cdf.Add((part.Start, part.End, _cdfTotal));
                }
            }
            var signed = 2 * uniform - 1;
            if (signed == 0) return 0;
            var target = Math.Abs(signed) * _cdfTotal;
            int low = 0, high = _cdf.Count - 1;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (target <= _cdf[middle].Total) high = middle; else low = middle + 1;
            }
            var selected = _cdf[low];
            var partial = target - (low == 0 ? 0 : _cdf[low - 1].Total);
            var left = selected.Start; var right = selected.End;
            var value = (left + right) / 2;
            for (int iteration = 0; iteration < 64; iteration++)
            {
                var residual = Rule(selected.Start, value) - partial;
                if (Math.Abs(residual) <= 1e-15 * _cdfTotal) break;
                if (residual < 0) left = value; else right = value;
                var candidate = value - residual / Density(value);
                if (!double.IsFinite(candidate) || candidate <= left || candidate >= right) candidate = (left + right) / 2;
                if (candidate == value) break;
                value = candidate;
            }
            return Math.CopySign(value, signed);

            (double Start, double End, double Mass, double Error, int Depth) Estimate(double lower, double upper, int depth)
            {
                var middle = (lower + upper) / 2;
                var whole = Rule(lower, upper);
                var refined = Rule(lower, middle) + Rule(middle, upper);
                return (lower, upper, refined, Math.Abs(refined - whole), depth);
            }
        }

        internal double Next(Random random)
        {
            if (_limit == 0) return 0;
            if (_width == 0) return (2 * random.NextDouble() - 1) * _limit;
            if (random is NonSequentialSobolSource) return Quantile(random.NextDouble());
            while (true)
            {
                double area = random.NextDouble() * _bins[^1].Total;
                int i = 0;
                while (i + 1 < _bins.Count && area >= _bins[i].Total) i++;
                var bin = _bins[i];
                double x = bin.Start + (bin.End - bin.Start) * random.NextDouble();
                if (random.NextDouble() * bin.Value <= Density(x)) return random.NextDouble() < 0.5 ? -x : x;
            }
        }
    }
}

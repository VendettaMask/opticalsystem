using System.Globalization;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Portable LM-63 type A/C far-field intensity data with solid-angle normalization.</summary>
public sealed class PhotometricSourceDistribution
{
    public string Text { get; }
    private readonly Lazy<Distribution> _distribution;

    [JsonConstructor]
    public PhotometricSourceDistribution(string text)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        _distribution = new(() => new Distribution(Text));
    }

    public void Validate() => _ = _distribution.Value;
    internal Vector3D Next(Random random) => _distribution.Value.Next(random);

    private sealed class Distribution
    {
        private readonly double[] _vertical, _horizontal, _values;
        private readonly int _type;
        private readonly List<Cell> _cells = [];
        private readonly double _total;
        private readonly PhotometricAngularQuantiles? _angular;

        internal Distribution(string text)
        {
            if (text.Length > 16 * 1024 * 1024) throw new InvalidDataException("IES 文件超过大小限制。");
            var lines = text.Replace("\r", "").Split('\n');
            var tilt = Array.FindIndex(lines, l => l.TrimStart().StartsWith("TILT=", StringComparison.OrdinalIgnoreCase));
            if (tilt < 0 || !lines[tilt].Trim().Equals("TILT=NONE", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("IES 需要可执行的灯具倾斜数据，目前支持 TILT=NONE。");
            var numbers = string.Join(" ", lines.Skip(tilt + 1)).Split([' ', '\t', '\n', ','], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
            if (numbers.Length < 13 || numbers.Any(x => !double.IsFinite(x))) throw new InvalidDataException("IES 数值不完整。");
            int Integer(int i) => numbers[i] == Math.Truncate(numbers[i]) ? checked((int)numbers[i]) : throw new InvalidDataException("IES 计数必须为整数。");
            var nv = Integer(3); var nh = Integer(4); _type = Integer(5);
            if (nv is < 2 or > 1000 || nh is < 1 or > 999 || _type is not (1 or 3) || numbers[2] <= 0 ||
                numbers.Length != 13 + nv + nh + nv * nh)
                throw new InvalidDataException("IES 类型或数据尺寸无效，支持 LM-63 A/C 型。");
            _vertical = numbers.Skip(13).Take(nv).Select(x => x * Math.PI / 180).ToArray();
            _horizontal = numbers.Skip(13 + nv).Take(nh).Select(x => x * Math.PI / 180).ToArray();
            _values = numbers.Skip(13 + nv + nh).ToArray();
            if (_values.Any(x => x < 0) || _values.All(x => x == 0) ||
                _vertical.Zip(_vertical.Skip(1), (a, b) => b <= a).Any(x => x) ||
                _horizontal.Zip(_horizontal.Skip(1), (a, b) => b <= a).Any(x => x))
                throw new InvalidDataException("IES 角度必须递增，强度必须非负且有非零值。");
            const double halfPi = Math.PI / 2;
            int copies;
            if (_type == 1)
            {
                if (_vertical[0] < 0 || _vertical[^1] > Math.PI || _horizontal[0] != 0)
                    throw new InvalidDataException("IES C 型的角度范围无效。");
                copies = nh == 1 ? 1 : _horizontal[^1] switch
                {
                    halfPi => 4,
                    Math.PI => 2,
                    2 * Math.PI => 1,
                    _ => throw new InvalidDataException("IES C 型方位覆盖或对称性未定义。")
                };
            }
            else
            {
                if (_vertical[0] < -halfPi || _vertical[^1] > halfPi ||
                    _horizontal[0] < -halfPi || _horizontal[^1] > halfPi || nh < 2 ||
                    _horizontal[0] != 0 && _horizontal[0] != -halfPi)
                    throw new InvalidDataException("IES A 型的角度范围无效。");
                copies = _horizontal[0] == 0 ? 2 : 1;
            }
            var max = _values.Max();
            var exponent = Math.ILogB(max);
            if (exponent is > 1022 or < -1022)
            {
                for (int i = 0; i < _values.Length; i++)
                    _values[i] = Math.ScaleB(_values[i], -exponent);
                max = Math.ScaleB(max, -exponent);
            }
            // In a measured type-A table the horizontal angle is the marginal
            // and the vertical angle its conditional. A point at a pole alone
            // has zero sampled solid angle; retain continuous cell integration
            // when nodal quadrature would discard a nonzero polar intensity.
            if (_type == 3 && Enumerable.Range(0, nh).All(h =>
                (_vertical[0] > -halfPi || Value(h, 0) == 0) &&
                (_vertical[^1] < halfPi || Value(h, nv - 1) == 0)))
                _angular = new PhotometricAngularQuantiles(_horizontal, _vertical, _values, max);
            for (int h = 0; h < Math.Max(1, nh - 1); h++)
                for (int v = 0; v < nv - 1; v++)
                {
                    var h0 = nh == 1 ? 0 : _horizontal[h];
                    var h1 = nh == 1 ? 2 * Math.PI : _horizontal[h + 1];
                    var j = Math.Min(h + 1, nh - 1);
                    var ceiling = Math.Max(Math.Max(Value(h, v), Value(h, v + 1)), Math.Max(Value(j, v), Value(j, v + 1)));
                    if (ceiling == 0) continue;

                    var left = (Value(h, v) + Value(j, v)) / (2 * max);
                    var right = (Value(h, v + 1) + Value(j, v + 1)) / (2 * max);
                    var mass = copies * (h1 - h0) * Integral(_vertical[v], _vertical[v + 1], left, right);
                    if (mass <= 0 || _total + mass == _total) continue;
                    _total += mass;
                    _cells.Add(new(h, v, h0, h1, ceiling, copies, _total));
                }
            if (!double.IsFinite(_total) || _total <= 0) throw new InvalidDataException("IES 未定义有效出射立体角。");
        }

        private double Value(int h, int v) => _values[h * _vertical.Length + v];

        private double Integral(double a, double b, double fa, double fb)
        {
            var half = (b - a) / 2;
            if (half == 0) return 0;
            var middle = (a + b) / 2;
            var firstMoment = Math.Abs(half) < 0.001
                ? half * half * half * (1.0 / 3 - half * half / 30 + Math.Pow(half, 4) / 840)
                : Math.Sin(half) - half * Math.Cos(half);
            var constant = (fa + fb) * Math.Sin(half);
            var slope = (fb - fa) / half * firstMoment;
            return _type == 1 ? constant * Math.Sin(middle) + slope * Math.Cos(middle)
                : constant * Math.Cos(middle) - slope * Math.Sin(middle);
        }

        internal Vector3D Next(Random random)
        {
            if (_angular is not null && random is NonSequentialSobolSource sobol)
            {
                var (horizontalDraw, verticalDraw) = sobol.PointCoordinates();
                return _angular.Direction(horizontalDraw, verticalDraw);
            }
            var draw = random.NextDouble() * _total;
            int low = 0, high = _cells.Count - 1;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (draw < _cells[middle].Total) high = middle; else low = middle + 1;
            }
            var c = _cells[low]; var va = _vertical[c.V]; var vb = _vertical[c.V + 1];
            int next = Math.Min(c.H + 1, _horizontal.Length - 1);
            var left = (Value(c.H, c.V) + Value(next, c.V)) / (2 * c.Ceiling);
            var right = (Value(c.H, c.V + 1) + Value(next, c.V + 1)) / (2 * c.Ceiling);
            var mass = random.NextDouble() * Integral(va, vb, left, right);
            double lower = va, upper = vb;
            for (int iteration = 0; iteration < 54; iteration++)
            {
                var middle = (lower + upper) / 2;
                if (middle == lower || middle == upper) break;
                var end = left + (right - left) * (middle - va) / (vb - va);
                if (Integral(va, middle, left, end) < mass) lower = middle; else upper = middle;
            }
            var vertical = (lower + upper) / 2;
            var fraction = (vertical - va) / (vb - va);
            var first = ((1 - fraction) * Value(c.H, c.V) + fraction * Value(c.H, c.V + 1)) / c.Ceiling;
            var last = ((1 - fraction) * Value(next, c.V) + fraction * Value(next, c.V + 1)) / c.Ceiling;
            var u = random.NextDouble();
            var root = Math.Sqrt(Math.Max(0, first * first + (last - first) * u * (first + last)));
            var t = first + root > 0 ? u * (first + last) / (first + root) : 0;
            var horizontal = c.H0 + t * (c.H1 - c.H0);
            var copy = (int)(random.NextDouble() * c.Copies);
            horizontal = _type == 1 ? copy switch { 1 => 2 * Math.PI - horizontal, 2 => Math.PI - horizontal, 3 => Math.PI + horizontal, _ => horizontal }
                : copy == 1 ? -horizontal : horizontal;
            return _type == 1
                ? new(Math.Sin(vertical) * Math.Cos(horizontal), Math.Sin(vertical) * Math.Sin(horizontal), Math.Cos(vertical))
                : new(Math.Sin(horizontal) * Math.Cos(vertical), Math.Sin(vertical), Math.Cos(horizontal) * Math.Cos(vertical));
        }

        private sealed record Cell(int H, int V, double H0, double H1, double Ceiling, int Copies, double Total);
    }
}

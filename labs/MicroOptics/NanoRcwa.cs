using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal readonly record struct DiffractionPower(int M, int N, double Transmission, double Reflection, NanoDirection Direction);

/// <summary>Full-vector Fourier modal solution with transverse Bloch momentum, exp(-i omega t).
/// The longitudinal Maxwell system is integrated by a rational matrix exponential
/// and scattering doubling, without growing evanescent transfer matrices.</summary>
internal sealed class NanoRcwa
{
    private readonly record struct Harmonic(int M, int N, double X, double Y);
    private readonly record struct Term(int Index, double Weight);
    private sealed record Mode(int Axis, Term[] Terms);
    private sealed record Region(NanoMaterial Material, RcwaMatrix Shape);
    private sealed record Layer(double Depth, NanoMaterial? Host, Region[] Regions);
    private readonly Harmonic[] _waves;
    private readonly Layer[] _layers;
    private readonly Mode[][] _bases;
    private readonly int _order;
    private readonly bool _mirrorX, _mirrorY;
    private readonly NanoUnitCell _cell;
    private readonly NanoDirection _incident;

    internal NanoRcwa(NanoUnitCell cell, int order) : this(cell, order, false) { }

    internal static bool CanRefineCutoff(NanoUnitCell cell)
    {
        var (x, y) = Mirrors(cell);
        return !cell.UniformX && !cell.UniformY && (x || y) && cell.Scene.SubpixelInterfaces;
    }

    // Only isolated, symmetry-reduced cutoff samples can use the larger
    // bases. Never expose the extra cost to a 301-wavelength RCWA scan.
    internal static NanoRcwa CutoffBasis(NanoUnitCell cell, int order) => new(cell, order, true);

    private static (bool X, bool Y) Mirrors(NanoUnitCell cell)
    {
        bool normal = cell.Scene.IncidenceDegrees == 0;
        double phi = Math.Abs(cell.Scene.AzimuthDegrees) % 180;
        return ((normal || phi == 90) && cell.Objects.All(s => s.X == 0),
            (normal || phi == 0) && cell.Objects.All(s => s.Y == 0));
    }

    private NanoRcwa(NanoUnitCell cell, int order, bool cutoff)
    {
        if (!(cutoff && order is >= 7 and <= 9 && CanRefineCutoff(cell))) cell.Scene.CheckOrder(order);
        _cell = cell;
        _incident = cell.Scene.Incident;
        _order = order;
        int[] Indices(bool uniform) => uniform ? [0] : Enumerable.Range(-order, 2 * order + 1).ToArray();
        var xs = Indices(cell.UniformX);
        var ys = Indices(cell.UniformY);
        _waves = (from m in xs from n in ys select new Harmonic(m, n, m / cell.X, n / cell.Y)).ToArray();
        // One mirror plane is sufficient to separate the incident p/s
        // sectors. Only fold an axis with zero Bloch momentum. At normal
        // incidence the two incident fields are X and Y, independent of phi.
        (_mirrorX, _mirrorY) = Mirrors(cell);
        int first = cell.Scene.IncidenceDegrees != 0 && _mirrorX ? 1 : 0;
        _bases = _mirrorX || _mirrorY ? [Basis(first), Basis(1 - first)] : [Basis(-1)];
        var regions = cell.Objects.Select(s => new Region(s.Material, Profile(s, cell))).ToArray();
        _layers = cell.Interfaces.Zip(cell.Interfaces.Skip(1), (top, bottom) =>
        {
            var z = (top + bottom) / 2;
            return new Layer(top - bottom, cell.Background(z), regions.Where((_, i) =>
                Math.Abs(z - cell.Objects[i].Z) < cell.Objects[i].Height / 2).ToArray());
        }).Reverse().ToArray();
    }

    private Mode[] Basis(int polarization)
    {
        var modes = new List<Mode>();
        for (int axis = 0; axis < 2; axis++)
            for (int i = 0; i < _waves.Length; i++)
            {
                var wave = _waves[i];
                if (polarization < 0) { modes.Add(new(axis, [new Term(i, 1)])); continue; }
                bool odd = axis != polarization;
                if ((_mirrorX && wave.M < (odd ? 1 : 0)) || (_mirrorY && wave.N < (odd ? 1 : 0))) continue;
                var terms = new List<Term>();
                double norm = 1 / Math.Sqrt((_mirrorX && wave.M != 0 ? 2 : 1) * (_mirrorY && wave.N != 0 ? 2 : 1));
                for (int j = 0; j < _waves.Length; j++)
                {
                    var h = _waves[j];
                    if ((_mirrorX ? Math.Abs(h.M) : h.M) != wave.M || (_mirrorY ? Math.Abs(h.N) : h.N) != wave.N) continue;
                    bool flipped = (_mirrorX && h.M < 0) ^ (_mirrorY && h.N < 0);
                    terms.Add(new Term(j, odd && flipped ? -norm : norm));
                }
                modes.Add(new Mode(axis, terms.ToArray()));
            }
        return modes.ToArray();
    }

    private RcwaMatrix Profile(NanoStructure s, NanoUnitCell cell)
    {
        // Fourier integrals of a box and a disk. Periodic trapezoidal quadrature
        // of the Bessel integral avoids a rasterized permittivity mask.
        static double Sinc(double x) => x == 0 ? 1 : Math.Sin(x) / x;
        static double Disk(double x)
        {
            if (x < 1e-5) return 1 - x * x / 8;
            double sum = 0;
            for (int k = 0; k < 128; k++)
            {
                double theta = 2 * Math.PI * k / 128;
                sum += Math.Cos(theta - x * Math.Sin(theta));
            }
            return 2 * sum / (128 * x);
        }
        var coeffs = new Dictionary<(int, int), Complex>();
        var shape = new RcwaMatrix(_waves.Length);
        for (int i = 0; i < _waves.Length; i++)
            for (int j = 0; j < _waves.Length; j++)
            {
                int m = _waves[i].M - _waves[j].M, n = _waves[i].N - _waves[j].N;
                if (!coeffs.TryGetValue((m, n), out var value))
                {
                    double u = m / cell.X, v = n / cell.Y;
                    double area = s.Shape == NanoShape.Cylinder
                        ? Math.PI * s.Radius * s.Radius * Disk(2 * Math.PI * s.Radius * Math.Sqrt(u * u + v * v))
                        : s.Width * s.Length * Sinc(Math.PI * s.Width * u) * Sinc(Math.PI * s.Length * v);
                    value = area / (cell.X * cell.Y) * Complex.Exp(-2 * Math.PI * Complex.ImaginaryOne * (s.X * u + s.Y * v));
                    coeffs.Add((m, n), value);
                }
                shape[i, j] = value;
            }
        return shape;
    }

    private static (RcwaMatrix R, RcwaMatrix T) Scatter(RcwaMatrix p, RcwaMatrix q, double phase, double bound,
        CancellationToken cancellation)
    {
        // The [4/4] Pade approximation on a thin slice is converted directly
        // to even/odd scattering blocks in the common E +/- (Hy,-Hx) port basis.
        int steps = Math.Max(0, (int)Math.Ceiling(Math.Log2(phase * bound / .24)));
        if (steps > 32) throw new InvalidDataException("RCWA 光学厚度过大，请检查波长和尺寸单位。");
        double h = Math.ScaleB(phase, -steps);
        var eye = RcwaMatrix.Identity(p.Size);
        RcwaMatrix Port(RcwaMatrix a, RcwaMatrix b)
        {
            var square = (a * b).Scale(-h * h);
            var even = eye.Combine(3d / 28, square).Combine(1d / 1680, square * square);
            var odd = (a.Combine(1d / 42, square * a)).Scale(Complex.ImaginaryOne * (.5 * h));
            return (even - odd).Solve(even + odd);
        }
        var plus = Port(q, p);
        var minus = Port(p, q);
        var r = (plus - minus).Scale(.5);
        var t = (plus + minus).Scale(.5);
        for (int i = 0; i < steps; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var f = (eye - r * r).Solve(t);
            r += t * (r * f);
            t *= f;
        }
        return (r, t);
    }

    private void CheckOrders(int wavelength)
    {
        // Find the nearest air order outside the retained rectangle, including
        // conical incidence. An invariant axis carries only the incident momentum.
        double Nearest(double component, double period, bool uniform, bool outside)
        {
            if (uniform) return outside ? double.PositiveInfinity : component;
            double step = wavelength / period;
            double index = Math.Round(Math.Abs(component) / step);
            return Math.Abs(component) - step * (outside ? Math.Max(index, _order + 1) : index);
        }
        foreach (bool outsideX in new[] { true, false })
        {
            double x = Nearest(_incident.X, _cell.X, _cell.UniformX, outsideX);
            double y = Nearest(_incident.Y, _cell.Y, _cell.UniformY, !outsideX);
            if (NanoDirection.Propagates(x * x + y * y))
                throw new InvalidDataException("存在未纳入的传播级次，请提高傅里叶阶数或减小周期。");
        }
    }

    internal DiffractionPower[][] Orders(int wavelength, CancellationToken cancellation = default)
    {
        if (wavelength is < FirstNm or > LastNm) throw new ArgumentOutOfRangeException(nameof(wavelength));
        CheckOrders(wavelength);
        var result = new DiffractionPower[2][];
        var x = _waves.Select(h => _incident.X + h.X * wavelength).ToArray();
        var y = _waves.Select(h => _incident.Y + h.Y * wavelength).ToArray();
        var k2 = x.Zip(y, (a, b) => a * a + b * b).ToArray();
        var materials = Enum.GetValues<NanoMaterial>().Select(m => NanoOpticalConstants.Permittivity(m, wavelength)).ToArray();
        double bound = Math.Sqrt(materials.Max(v => v.Magnitude) + k2.Max());
        var stacks = _bases.Select(b => Air(b, x, y, k2)).ToArray();
        var loads = stacks.Select(a => (R: a, T: RcwaMatrix.Identity(a.Size) + a)).ToArray();
        foreach (var layer in _layers)
        {
            cancellation.ThrowIfCancellationRequested();
            Complex host = layer.Host is { } m ? materials[(int)m] : Complex.One;
            var eye = RcwaMatrix.Identity(_waves.Length);
            var epsilon = eye.Scale(host);
            foreach (var region in layer.Regions)
                epsilon = epsilon.Combine(materials[(int)region.Material] - host, region.Shape);
            var inverse = layer.Regions.Length == 0 ? eye.Scale(1 / host) : epsilon.Solve(eye);
            var epsilonX = epsilon;
            var epsilonY = epsilon;
            if (_cell.UniformX != _cell.UniformY && layer.Regions.Length != 0)
            {
                // Li's inverse rule at vertical ridge walls: D_normal is continuous.
                // Invert the convolution of 1/epsilon only for that component.
                // Tangential E (including Ez in P) keeps the direct product rule.
                var reciprocal = eye.Scale(1 / host);
                foreach (var region in layer.Regions)
                    reciprocal = reciprocal.Combine(1 / materials[(int)region.Material] - 1 / host, region.Shape);
                if (_cell.UniformX) epsilonY = reciprocal.Solve(eye);
                else epsilonX = reciprocal.Solve(eye);
            }
            for (int k = 0; k < _bases.Length; k++)
            {
                var basis = _bases[k];
                var p = RcwaMatrix.Identity(basis.Length);
                var q = new RcwaMatrix(basis.Length);
                // K = [Kx; Ky], L = [-Ky; Kx]. Eliminate Ez and Hz:
                // P = I - K [epsilon]^-1 K^T, Q = diag(epsilonX, epsilonY) - L L^T.
                for (int i = 0; i < basis.Length; i++)
                    for (int j = 0; j < basis.Length; j++)
                    {
                        int a = basis[i].Axis, b = basis[j].Axis;
                        foreach (var u in basis[i].Terms)
                            foreach (var v in basis[j].Terms)
                            {
                                double weight = u.Weight * v.Weight;
                                int l = u.Index, r = v.Index;
                                p[i, j] -= weight * (a == 0 ? x[l] : y[l]) * inverse[l, r] * (b == 0 ? x[r] : y[r]);
                                if (a == b) q[i, j] += weight * (a == 0 ? epsilonX : epsilonY)[l, r];
                                if (l == r) q[i, j] -= weight * (a == 0 ? -y[l] : x[l]) * (b == 0 ? -y[l] : x[l]);
                            }
                    }
                var (reflection, transmission) = Scatter(p, q, 2 * Math.PI * layer.Depth / wavelength, bound, cancellation);
                var load = loads[k];
                var through = (RcwaMatrix.Identity(p.Size) - reflection * load.R).Solve(transmission);
                loads[k] = (reflection + transmission * (load.R * through), load.T * through);
            }
        }
        var (sinPhi, cosPhi) = Math.SinCos(_cell.Scene.AzimuthDegrees * (Math.PI / 180));
        for (int k = 0; k < _bases.Length; k++)
        {
            var basis = _bases[k];
            var (r, t) = loads[k];
            var identity = RcwaMatrix.Identity(basis.Length);
            // Match incident tangential E from air to the unit-admittance port.
            // a = (I-G) E_inc + G b, b = r a. At normal incidence G_00 vanishes.
            var incoming = (identity - stacks[k] * r).Solve(identity - stacks[k]);
            var reflected = (identity + r) * incoming - identity;
            var transmitted = t * incoming;
            int Source(int axis) => Array.FindIndex(basis, b => b.Axis == axis &&
                _waves[b.Terms[0].Index] is { M: 0, N: 0 });
            int ix = Source(0), iy = Source(1);
            for (int pol = 0; pol < 2; pol++)
            {
                if (_bases.Length == 2 && pol != k) continue;
                // Unit electric amplitudes: X/Y at normal incidence, p/s otherwise.
                var (ex, ey) = _cell.Scene.IncidenceDegrees == 0
                    ? (pol == 0 ? (1d, 0d) : (0d, 1d))
                    : (pol == 0 ? (_incident.Normal * cosPhi, _incident.Normal * sinPhi) : (-sinPhi, cosPhi));
                var fields = new Complex[4, _waves.Length];
                for (int i = 0; i < basis.Length; i++)
                    foreach (var term in basis[i].Terms)
                    {
                        Complex Excite(RcwaMatrix a) => term.Weight *
                            ((ix < 0 ? Complex.Zero : ex * a[i, ix]) + (iy < 0 ? Complex.Zero : ey * a[i, iy]));
                        fields[basis[i].Axis, term.Index] = Excite(transmitted);
                        fields[2 + basis[i].Axis, term.Index] = Excite(reflected);
                    }
                result[pol] = Powers(fields);
            }
        }
        return result;

        DiffractionPower[] Powers(Complex[,] fields)
        {
            var orders = new List<DiffractionPower>();
            for (int i = 0; i < _waves.Length; i++)
            {
                var wave = _waves[i];
                bool zero = wave.M == 0 && wave.N == 0;
                if (!zero && !NanoDirection.Propagates(k2[i])) continue;
                double kz = zero ? _incident.Normal : Math.Sqrt(1 - k2[i]);
                double Flux(Complex ex, Complex ey)
                {
                    var ez = (x[i] * ex + y[i] * ey) / kz;
                    return kz * (Norm(ex) + Norm(ey) + Norm(ez)) / _incident.Normal;
                }
                orders.Add(new(wave.M, wave.N, Flux(fields[0, i], fields[1, i]), Flux(fields[2, i], fields[3, i]),
                    new(x[i], y[i], kz)));
            }
            return orders.ToArray();
        }
    }

    private static double Norm(Complex v) => v.Real * v.Real + v.Imaginary * v.Imaginary;

    private static RcwaMatrix Air(Mode[] basis, double[] x, double[] y, double[] k2)
    {
        // Radiation boundary. The two eigen-admittances are kz and 1/kz.
        var g = new RcwaMatrix(basis.Length);
        for (int i = 0; i < basis.Length; i++)
            for (int j = 0; j < basis.Length; j++)
                foreach (var u in basis[i].Terms)
                    foreach (var v in basis[j].Terms)
                    {
                        int m = u.Index;
                        if (m != v.Index || k2[m] == 0) continue;
                        var kz = Complex.Sqrt(new Complex(1 - k2[m], 0));
                        int a = basis[i].Axis, b = basis[j].Axis;
                        double projection = (a == 0 ? x[m] : y[m]) * (b == 0 ? x[m] : y[m]) / k2[m];
                        g[i, j] += u.Weight * v.Weight * (1 - kz) / (1 + kz) * ((a == b ? 1 : 0) - 2 * projection);
                    }
        return g;
    }

    internal NanoSpectrumSample Sample(int nm, CancellationToken token = default) =>
        SampleFromOrders(_cell.Scene, nm, Orders(nm, token));

    internal static NanoSpectrumSample SampleFromOrders(NanoScene scene, int nm, DiffractionPower[][] powers)
    {
        var orders = powers[0].Zip(powers[1], (a, b) => new NanoDiffractionOrder(a.M, a.N, a.Direction,
            .5 * (a.Transmission + b.Transmission), .5 * (a.Reflection + b.Reflection), false, false)).ToArray();
        double t = orders.Sum(o => o.Transmission);
        double r = orders.Sum(o => o.Reflection);
        if (!double.IsFinite(t + r) || t + r > 1 + 1e-7)
            throw new ArithmeticException("RCWA 功率校验未通过，请检查结构和傅里叶阶数。");
        return new NanoSpectrumSample(nm, t, r, 1 - t - r).WithOrders(scene, orders);
    }

    internal NanoSpectrumSample[] Scan(IProgress<NanoProgress>? progress, CancellationToken token)
    {
        CheckOrders(FirstNm);
        var samples = new NanoSpectrumSample[Count];
        int done = 0;
        try
        {
            Parallel.For(0, Count, new ParallelOptions
            {
                CancellationToken = token,
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6)
            }, i =>
            {
                samples[i] = Sample(FirstNm + i, token);
                int current = Interlocked.Increment(ref done);
                if (current % 5 == 0 || current == Count) progress?.Report(new(current, Count));
            });
        }
        catch (AggregateException e) when (e.InnerException is InvalidDataException or ArithmeticException)
        {
            throw new InvalidDataException(e.InnerException.Message, e.InnerException);
        }
        return samples;
    }
}

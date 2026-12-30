// Port of NanoComp/harminv v1.4.2 harminv.c (MIT 2017) and
// NanoComp/meep v1.25.0 src/bands.cpp (MIT 2005-2022), GPL-2.0-or-later.
// See third_party/meep. Complex symmetric products NEVER conjugate.
using System.Numerics;
using static System.Numerics.Complex;

namespace OpticalSystemDesign.MicroOptics;

public sealed record NanoResonance(double Frequency, double ImaginaryFrequency, double Q,
    Complex Amplitude, double Error);

public static class NanoHarminv
{
    // Meep bands.cpp::do_harminv, Scheme defaults. Frequencies in 1/µm, time in µm/c.
    public static NanoResonance[] Analyze(IReadOnlyList<Complex> data, double dt, double fmin, double fmax,
        int maxBands = 10, CancellationToken token = default)
    {
        if (data.Count < 6 || data.Count > 240001 || !(dt > 0 && fmin > 0 && fmax > fmin && dt * fmax < .5)
            || maxBands is < 1 or > 150 || data.Any(x => !double.IsFinite(x.Real + x.Imaginary)))
            throw new InvalidDataException("请检查共振频带、采样间隔与探针长度。");
        token.ThrowIfCancellationRequested();
        if (data.All(x => x == Zero)) return [];
        int count = Math.Max(maxBands, Math.Clamp((int)((fmax - fmin) * dt * data.Count * 1.1), 2, 150));
        int k = data.Count / 2 - 1;
        var z = Enumerable.Range(0, count).Select(i =>
            FromPolarCoordinates(1, -2 * Math.PI * (fmin * dt + i * ((fmax * dt - fmin * dt) / (count - 1))))).ToArray();

        // harminv_solve_once, harminv_solve_again, harminv_solve_ok_modes.
        // Repeat on the normalized roots while the rank is falling.
        Complex[] roots;
        Complex[][] b;
        Sums[] g;
        bool first = true;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            g = Generate(data, k, z, 0, token);
            var u0 = new RcwaMatrix(z.Length);
            var u1 = new RcwaMatrix(z.Length);
            for (int i = 0; i < z.Length; i++)
            for (int j = i; j < z.Length; j++)
            {
                var a = g[i]; var v = g[j];
                u0[i,j] = u0[j,i] = U(a, v, i == j);
                u1[i,j] = u1[j,i] = i == j ? a.Z * (a.D - a.G) + a.Zm * a.Gm :
                    (a.Z * v.Z * (v.G - a.G) + v.Zm * a.Z * a.Gm - a.Zm * v.Z * v.Gm) / (a.Z - v.Z);
            }
            var (d, v0) = Eigen(u0, token);
            double max = d.Max(Abs);
            if (!(max > 0)) return [];
            int[] keep = Enumerable.Range(0, z.Length).Where(i => Abs(d[i]) >= 1e-5 * max).ToArray();
            int rank = keep.Length;
            if (rank == 0) return [];
            var columns = keep.Select(i => v0[i].Select(x => x / Sqrt(d[i])).ToArray()).ToArray();
            var h1 = new RcwaMatrix(rank);
            for (int i = 0; i < rank; i++)
            {
                var y = Multiply(u1, columns[i]);
                for (int j = 0; j < rank; j++) h1[j,i] = Dot(columns[j], y);
            }
            var (u, v1) = Eigen(h1, token);
            roots = u;
            if (!first && rank >= z.Length)
            {
                b = new Complex[rank][];
                for (int i = 0; i < rank; i++)
                {
                    b[i] = new Complex[z.Length];
                    for (int j = 0; j < rank; j++)
                    for (int l = 0; l < z.Length; l++) b[i][l] += columns[j][l] * v1[i][j];
                }
                break;
            }
            first = false;
            z = u.Select(x => x / Abs(x)).ToArray();
        }

        // harminv_compute_frequency_errors and harminv_compute_amplitudes.
        var g2 = Generate(data, k, z, 2, token);
        var u2 = new RcwaMatrix(z.Length);
        for (int i = 0; i < z.Length; i++)
        for (int j = i; j < z.Length; j++)
            u2[i,j] = u2[j,i] = U(g2[i], g2[j], i == j);
        var modes = new List<NanoResonance>();
        for (int i = 0; i < roots.Length; i++)
        {
            Complex u = roots[i];
            var freq = ImaginaryOne * Log(u) / (2 * Math.PI * dt);
            double err = Abs(Log(Sqrt(Dot(b[i], Multiply(u2, b[i]))) / u)) / Abs(Log(u));
            Complex sum = 0;
            if (Math.Abs(data.Count * Math.Log(Abs(u))) < -Math.Log(1e-4))
            {
                var h = Generate(data, k, [u], 0, token)[0];
                for (int j = 0; j < z.Length; j++) sum += b[i][j] * U(g[j], h, Abs(z[j] - u) < 1e-12);
                sum /= k;
            }
            else for (int j = 0; j < z.Length; j++) sum += b[i][j] * g[j].G;
            modes.Add(new(freq.Real, freq.Imaginary, -Math.Abs(freq.Real) / (2 * freq.Imaginary), sum * sum, err));
        }
        double minError = modes.Min(x => x.Error), maxAmp = modes.Max(x => Abs(x.Amplitude));
        var accepted = modes.Where(m => Math.Abs(m.Frequency) >= fmin && Math.Abs(m.Frequency) <= fmax &&
            Math.Abs(m.Q) > 50 && m.Error < .01 && m.Error < 1e20 * minError &&
            Abs(m.Amplitude) > -1 && Abs(m.Amplitude) > -maxAmp).OrderBy(m => m.Error).ToArray();
        var rejected = new bool[accepted.Length];
        for (int i = 0; i < accepted.Length; i++)
        {
            if (rejected[i] || accepted[i].Frequency >= 0) continue;
            int other = i;
            double delta = -2 * accepted[i].Frequency * dt;
            for (int j = 0; j < accepted.Length; j++)
            {
                double diff = Math.Abs(accepted[i].Frequency + accepted[j].Frequency) * dt;
                if (!rejected[j] && diff < delta) { delta = diff; other = j; }
            }
            if (other != i && delta < 2d / data.Count)
                rejected[accepted[i].Error < accepted[other].Error ? other : i] = true;
        }
        return accepted.Where((_, i) => !rejected[i]).Take(maxBands)
            .Select(m => m with { Frequency = Math.Abs(m.Frequency) }).OrderBy(m => m.Frequency).ToArray();
    }

    private static Complex Power(Complex x, int n)
    {
        Complex value = 1;
        while (n > 1)
        {
            if ((n & 1) != 0) value *= x;
            x *= x;
            n /= 2;
        }
        return n == 0 ? value : value * x;
    }

    private readonly record struct Sums(Complex Z, Complex Zm, Complex G, Complex Gm, Complex D);

    private static Sums[] Generate(IReadOnlyList<Complex> data, int k, Complex[] roots, int p, CancellationToken token)
    {
        var result = new Sums[roots.Length];
        for (int i = 0; i < roots.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var z = roots[i];
            Complex inv = 1 / z, zm = 1 / Power(z, k - 1), power = 1, g = 0, gm = 0, d = 0;
            for (int m = 0; m < k; m++)
            {
                Complex x1 = power * data[m + p], x2 = power * data[m + p + k];
                g += x1;
                gm += x2;
                d += x1 * (m + 1) + x2 * (k - 1 - m) * zm * inv;
                power = m % 8 == 7 ? Power(inv, m + 1) : power * inv;
            }
            result[i] = new(z, zm, g, gm, d);
        }
        return result;
    }

    private static Complex U(Sums a, Sums b, bool diagonal) =>
        diagonal ? a.D : (a.Z * b.G - b.Z * a.G + b.Zm * a.Gm - a.Zm * b.Gm) / (a.Z - b.Z);

    private static Complex Dot(Complex[] a, Complex[] b)
    {
        Complex value = 0;
        for (int i = 0; i < a.Length; i++) value += a[i] * b[i];
        return value;
    }

    private static Complex[] Multiply(RcwaMatrix a, Complex[] x)
    {
        var y = new Complex[a.Size];
        for (int i = 0; i < y.Length; i++)
        for (int j = 0; j < x.Length; j++) y[i] += a[i,j] * x[j];
        return y;
    }

    // solve_eigenvects requests right vectors from ZGEEV. Use the existing
    // managed RNP port and the original complex symmetric normalization.
    private static (Complex[], Complex[][]) Eigen(RcwaMatrix a, CancellationToken token)
    {
        var (values, matrix) = a.Modes(token);
        var columns = new Complex[a.Size][];
        for (int i = 0; i < a.Size; i++)
        {
            var x = columns[i] = new Complex[a.Size];
            for (int j = 0; j < x.Length; j++) x[j] = matrix[j,i];
            Complex scale = 1 / Sqrt(Dot(x, x));
            for (int j = 0; j < x.Length; j++) x[j] *= scale;
        }
        return (values, columns);
    }
}

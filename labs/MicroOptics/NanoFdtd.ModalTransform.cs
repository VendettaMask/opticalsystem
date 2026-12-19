using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // A sharp resonance can keep radiating long after the source has stopped.
    // Estimate its transform by linear prediction on the measured modal fields.
    // The two time windows must be filtered and fitted independently: even
    // the last filter kernel of the short record must not see the held-out data.
    private Ports[] ModalTransform(Trace trace, CancellationToken token, bool shorter)
    {
        const double sigma = 325;
        double dt = Stride * _dt;
        int every = (int)Math.Round(260 / dt);
        int radius = (int)Math.Ceiling(6 * sigma / dt);
        int length = shorter ? trace.Front.Length * 3 / 4 : trace.Front.Length;
        int count = (length - 1 - radius) / every + 1;
        double delta = dt * every;

        // Shift the optical band to baseband (±1/2250 nm^-1), low-pass before
        // decimating. The same Gaussian response cancels in the air ratios.
        var series = Enumerable.Range(0, 8).Select(_ => new Complex[count]).ToArray();
        var weights = new Complex[2 * radius + 1];
        for (int k = -radius; k <= radius; k++)
            weights[k + radius] = Complex.FromPolarCoordinates(Math.Exp(-.5 * Math.Pow(k * dt / sigma, 2)),
                2 * Math.PI * k * dt / PulseWavelength);

        for (int j = 0; j < count; j++)
        {
            if ((j & 63) == 0) token.ThrowIfCancellationRequested();
            int center = j * every;
            var carrier = Complex.FromPolarCoordinates(1, 2 * Math.PI * center * dt / PulseWavelength);
            void Filter(Fields[] samples, int channel)
            {
                Complex ex = 0, ey = 0, hx = 0, hy = 0;
                for (int k = Math.Max(0, center - radius); k <= center + radius; k++)
                {
                    var w = weights[k - center + radius];
                    var f = samples[k];
                    ex += f.Ex * w; ey += f.Ey * w;
                    hx += f.Hx * w; hy += f.Hy * w;
                }
                series[channel][j] = ex * carrier;
                series[channel + 1][j] = ey * carrier;
                series[channel + 2][j] = hx * carrier;
                series[channel + 3][j] = hy * carrier;
            }
            Filter(trace.Front, 0);
            Filter(trace.Back, 4);
        }

        // The reference pulse has no material resonance. Fit only after
        // the excitation (ct <= 6000 nm) and its initial transit.
        var coefficients = _plane == 1 ? [] : FitTail(series, (int)(12000 / delta), token);
        int order = coefficients.Length;
        var numerator = series.Select(f =>
        {
            var terms = new Complex[order];
            for (int lag = 1; lag <= order; lag++)
                for (int q = 0; q < lag; q++)
                    terms[q] += coefficients[lag - 1] * f[count - lag + q];
            return terms;
        }).ToArray();

        var output = new Ports[Count];
        for (int i = 0; i < Count; i++)
        {
            token.ThrowIfCancellationRequested();
            double frequency = 1d / (FirstNm + i) - 1 / PulseWavelength;
            var z = Complex.FromPolarCoordinates(1, 2 * Math.PI * delta * frequency);
            // Sum the causal recurrence analytically. The first count terms
            // are always measured fields; only the unobserved tail is rational.
            Complex denominator = 0;
            for (int j = order - 1; j >= 0; j--) denominator = z * (denominator + coefficients[j]);
            denominator = 1 - denominator;
            Complex Dft(int channel)
            {
                var f = series[channel];
                var terms = numerator[channel];
                Complex sum = 0;
                for (int j = order - 1; j >= 0; j--) sum = sum * z + terms[j];
                sum /= denominator;
                for (int j = count - 1; j >= 0; j--) sum = sum * z + f[j];
                return sum;
            }
            // The Yee monitor samples H half a time step after E. Restore
            // its phase at the physical frequency, not the baseband offset.
            var half = _oblique == null ? Complex.FromPolarCoordinates(1, Math.PI * _dt / (FirstNm + i)) : Complex.One;
            output[i] = new(new(Dft(0), Dft(1), Dft(2) * half, Dft(3) * half),
                new(Dft(4), Dft(5), Dft(6) * half, Dft(7) * half));
        }
        return output;
    }

    // Share a recurrence across both ports and all tangential components of
    // ONE diffraction order in ONE polarization. Use covariance least squares
    // with a relative diagonal loading for nearly dependent, oversampled lags.
    private static Complex[] FitTail(Complex[][] fields, int skip, CancellationToken token)
    {
        int count = fields[0].Length;
        int order = Math.Min(100, (count - skip) * 2 / 3);
        if (order < 1) return [];
        int start = Math.Max(count / 3, order + skip);
        var gram = new Complex[order + 1, order + 1];
        foreach (var f in fields)
        {
            token.ThrowIfCancellationRequested();
            for (int lag = 0; lag <= order; lag++)
            {
                Complex c = 0;
                for (int k = start; k < count; k++) c += Complex.Conjugate(f[k - lag]) * f[k];
                gram[lag, 0] += c;
                // Sliding both lags by one only changes the endpoints.
                for (int i = 1; i + lag <= order; i++)
                {
                    c += Complex.Conjugate(f[start - i - lag]) * f[start - i]
                       - Complex.Conjugate(f[count - i - lag]) * f[count - i];
                    gram[i + lag, i] += c;
                }
            }
        }
        double scale = Enumerable.Range(0, order + 1).Max(j => gram[j, j].Real);
        if (scale <= 1e-22) return [];
        var matrix = new RcwaMatrix(order);
        var rhs = new RcwaMatrix(order);
        for (int i = 1; i <= order; i++)
        {
            for (int j = 1; j <= order; j++)
                matrix[i - 1, j - 1] = (i >= j ? gram[i, j] : Complex.Conjugate(gram[j, i])) / scale;
            matrix[i - 1, i - 1] += 1e-12;
            rhs[i - 1, 0] = gram[i, 0] / scale;
        }
        var solution = matrix.Solve(rhs);
        return Enumerable.Range(0, order).Select(i => solution[i, 0]).ToArray();
    }
}

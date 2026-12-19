using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    private const double PulseWavelength = 562.5;

    private readonly record struct Fields(Complex Ex, Complex Ey, Complex Hx, Complex Hy)
    {
        internal double Flux => (Ex * Complex.Conjugate(Hy) - Ey * Complex.Conjugate(Hx)).Real;
        public static Fields operator -(Fields a, Fields b) =>
            new(a.Ex - b.Ex, a.Ey - b.Ey, a.Hx - b.Hx, a.Hy - b.Hy);
    }

    private sealed record Trace(int M, int N, Complex[] Weights, Fields[] Front, Fields[] Back);
    private readonly record struct Ports(Fields Front, Fields Back);

    private Trace[] BuildTraces(List<(int M, int N)> orders)
    {
        int count = (_steps + Stride - 1) / Stride;
        var traces = new List<Trace>();
        foreach (var (m, n) in orders)
        {
            var weights = new Complex[_plane];
            if (m != 0 || n != 0)
            {
                for (int j = 0; j < _plane; j++)
                    weights[j] = Complex.FromPolarCoordinates(1d / _plane, -2 * Math.PI *
                        (m * (j % _nx) / (double)_nx + n * (j / _nx) / (double)_ny));
            }
            traces.Add(new(m, n, m == 0 && n == 0 ? [] : weights, new Fields[count], new Fields[count]));
        }
        return traces.ToArray();
    }

    private Fields Measure(int k, Complex[] weights)
    {
        int start = k * _plane;
        if (weights.Length == 0)
        {
            double ex = 0, ey = 0, hx = 0, hy = 0;
            for (int i = start; i < start + _plane; i++)
            {
                ex += _ex[i]; ey += _ey[i];
                hx += _hx[i] + _hx[i - _plane]; hy += _hy[i] + _hy[i - _plane];
            }
            return new(ex / _plane, ey / _plane, hx / (2 * _plane), hy / (2 * _plane));
        }
        Complex x = 0, y = 0, u = 0, v = 0;
        for (int j = 0; j < _plane; j++)
        {
            int i = start + j;
            x += _ex[i] * weights[j]; y += _ey[i] * weights[j];
            u += (_hx[i] + _hx[i - _plane]) * weights[j];
            v += (_hy[i] + _hy[i - _plane]) * weights[j];
        }
        return new(x, y, u / 2, v / 2);
    }

    private void Propagate(bool secondPolarization, Action<int>? report, CancellationToken token)
    {
        var field = secondPolarization ? _ey : _ex;
        for (int step = 0; step < _steps; step++)
        {
            if ((step & 31) == 0)
            {
                token.ThrowIfCancellationRequested();
                if ((step & 127) == 0) report?.Invoke(step);
            }
            if (_oblique == null) AdvanceH();
            if (step % Stride == 0)
                foreach (var t in _traces)
                {
                    t.Front[step / Stride] = Measure(_front, t.Weights);
                    t.Back[step / Stride] = Measure(_back, t.Weights);
                }
            double time = step * _dt - 3000;
            double pulse = time <= 3000 ? Math.Exp(-.5 * time * time / (500 * 500)) * Math.Cos(2 * Math.PI * time / PulseWavelength) : 0;
            if (_oblique != null)
            {
                _oblique.Advance(secondPolarization, pulse);
                continue;
            }
            AdvanceE();
            if (pulse != 0)
                for (int j = 0; j < _plane; j++) field[_source * _plane + j] += pulse;
        }
    }

    private Ports[] Transform(Trace trace, CancellationToken token, bool shorter = false)
    {
        if (_modalTransform) return ModalTransform(trace, token, shorter);
        var output = new Ports[Count];
        for (int i = 0; i < Count; i++)
        {
            token.ThrowIfCancellationRequested();
            double phase = 2 * Math.PI * _dt / (FirstNm + i);
            var step = Complex.FromPolarCoordinates(1, Stride * phase);
            // Only the normal incidence leapfrog staggers E and H in time.
            var half = _oblique == null ? Complex.FromPolarCoordinates(1, phase / 2) : Complex.One;
            Fields Dft(Fields[] samples)
            {
                Complex ex = 0, ey = 0, hx = 0, hy = 0, carrier = 1;
                int length = shorter ? samples.Length * 3 / 4 : samples.Length;
                for (int j = 0; j < length; j++)
                {
                    double end = (length - j) * 5d / length;
                    var weight = end >= 1 ? carrier : carrier * (.5 - .5 * Math.Cos(Math.PI * end));
                    var f = samples[j];
                    ex += f.Ex * weight; ey += f.Ey * weight;
                    hx += f.Hx * weight; hy += f.Hy * weight;
                    carrier *= step;
                }
                return new(ex, ey, hx * half, hy * half);
            }
            output[i] = new(Dft(trace.Front), Dft(trace.Back));
        }
        return output;
    }

    private static int Polarizations(NanoUnitCell cell)
    {
        // A symmetry-related polarization can swap individual orders even
        // when it leaves hemispherical power unchanged.
        bool equivalentAxes = cell.Scene.IncidenceDegrees == 0 && cell.X == cell.Y && cell.X <= FirstNm &&
            cell.Objects.All(s => s.SizeX == s.SizeY && s.X == s.Y);
        return equivalentAxes ? 1 : 2;
    }

    private static NanoSpectrumSample[] Simulate(NanoUnitCell cell, Grid plan, PolarizedPower? power,
        IProgress<NanoProgress>? progress, CancellationToken token)
    {
        bool oblique = cell.Scene.IncidenceDegrees != 0;
        var direction = cell.Scene.Incident;
        int passes = Polarizations(cell);
        var grid = new NanoFdtd(cell, plan, false, token);
        int total = grid._steps * passes;
        // Independent p and s pulses can run together on modest grids. Avoid
        // doubling the peak working set for the largest permitted structures.
        NanoFdtd? second = null;
        if (oblique && grid._ex.Length <= 100000 && Environment.ProcessorCount >= 2)
        {
            second = new NanoFdtd(cell, plan, false, token);
            int[] steps = [0, 0];
            Parallel.For(0, 2, new ParallelOptions { CancellationToken = token }, pass =>
            {
                var active = pass == 0 ? grid : second;
                active.Propagate(pass == 1, step =>
                {
                    lock (steps)
                    {
                        steps[pass] = step;
                        progress?.Report(new(steps[0] + steps[1], total));
                    }
                }, token);
            });
        }
        Ports[] incident = [], earlyIncident = [];
        var t = new double[Count];
        var r = new double[Count];
        var stable = Enumerable.Repeat(true, Count).ToArray();
        var orders = Enumerable.Range(0, Count).Select(_ => new List<NanoDiffractionOrder>()).ToArray();
        for (int pass = 0; pass < passes; pass++)
        {
            token.ThrowIfCancellationRequested();
            // The empty-air reference is translation invariant in retarded
            // time. Match dz and dt, and normalize p and s independently.
            if (pass == 0 || oblique)
            {
                var reference = new NanoFdtd(cell, plan, true, token);
                reference.Propagate(pass == 1, null, token);
                var air = reference._traces.Single();
                incident = reference.Transform(air, token);
                earlyIncident = reference.Transform(air, token, true);
            }
            if (pass != 0) grid = second ?? new NanoFdtd(cell, plan, false, token);
            if (second == null)
                grid.Propagate(pass == 1, step => progress?.Report(new(pass * grid._steps + step, total)), token);
            var fullOrders = new Dictionary<(int, int), (double T, double R)[]>();
            // Compare the full transform with an earlier end time per polarization.
            // A long-lived mode can spoil a few wavelengths without affecting the rest.
            (double[] T, double[] R) MeasurePower(Ports[] input, bool shorter)
            {
                var transmitted = new double[Count];
                var reflected = new double[Count];
                foreach (var trace in grid._traces)
                {
                    var ports = grid.Transform(trace, token, shorter);
                    var key = (trace.M, trace.N);
                    if (!shorter) fullOrders.Add(key, new (double, double)[Count]);
                    var fluxes = fullOrders[key];
                    for (int i = 0; i < Count; i++)
                    {
                        double x = direction.X + trace.M * (FirstNm + i) / cell.X;
                        double y = direction.Y + trace.N * (FirstNm + i) / cell.Y;
                        double k2 = x * x + y * y;
                        if (!NanoDirection.Propagates(k2)) continue;
                        var front = ports[i].Front;
                        if (trace.Weights.Length == 0)
                        {
                            var source = input[i].Front;
                            front -= pass == 0 || oblique ? source : new Fields(0, source.Ex, -source.Hy, 0);
                        }
                        if (input[i].Front.Flux <= 1e-15 || input[i].Back.Flux <= 1e-15)
                            throw new ArithmeticException("FDTD 入射参考功率不足，请检查网格和监视面。");
                        double rp = -front.Flux / input[i].Front.Flux, tp = ports[i].Back.Flux / input[i].Back.Flux;
                        reflected[i] += rp;
                        transmitted[i] += tp;
                        if (shorter)
                        {
                            // Opposite errors can cancel in total power while a narrow cone
                            // sees only one order. Apply the same convergence test per order.
                            stable[i] &= Math.Abs(fluxes[i].T - tp) <= .01 && Math.Abs(fluxes[i].R - rp) <= .01;
                            continue;
                        }
                        fluxes[i] = (tp, rp);
                        stable[i] &= tp >= 0 && rp >= 0;
                        if (pass == 0)
                            orders[i].Add(new(trace.M, trace.N, new(x, y, Math.Sqrt(1 - k2)), tp / passes, rp / passes, false, false));
                        else
                        {
                            int j = orders[i].FindIndex(o => o.M == trace.M && o.N == trace.N);
                            var previous = orders[i][j];
                            orders[i][j] = previous with
                            {
                                Transmission = previous.Transmission + tp / passes,
                                Reflection = previous.Reflection + rp / passes
                            };
                        }
                    }
                }
                return (transmitted, reflected);
            }
            var full = MeasurePower(incident, false);
            var early = MeasurePower(earlyIncident, true);
            power?.Passes.Add(fullOrders);
            for (int i = 0; i < Count; i++)
            {
                t[i] += full.T[i] / passes;
                r[i] += full.R[i] / passes;
                stable[i] &= Math.Abs(full.T[i] - early.T[i]) <= .01 && Math.Abs(full.R[i] - early.R[i]) <= .01
                    && Math.Min(full.T[i], full.R[i]) >= 0 && full.T[i] + full.R[i] <= 1.01;
            }
        }

        var samples = new NanoSpectrumSample[Count];
        for (int i = 0; i < Count; i++)
        {
            if (!double.IsFinite(t[i] + r[i]))
                throw new ArithmeticException("FDTD 功率未收敛，请减小网格间距并检查监视面位置。");
            samples[i] = new NanoSpectrumSample(FirstNm + i, t[i], r[i], 1 - t[i] - r[i], stable[i])
                .WithOrders(cell.Scene, orders[i]);
        }
        return samples;
    }
}

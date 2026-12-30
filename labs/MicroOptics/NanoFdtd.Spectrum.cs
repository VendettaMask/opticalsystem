// Contains portions ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    private const double PulseWavelength = 562.5;
    private readonly double _gaussianWidthNm;

    private readonly record struct Fields(Complex Ex, Complex Ey, Complex Hx, Complex Hy)
    {
        internal double Flux => (Ex * Complex.Conjugate(Hy) - Ey * Complex.Conjugate(Hx)).Real;
        public static Fields operator -(Fields a, Fields b) =>
            new(a.Ex - b.Ex, a.Ey - b.Ey, a.Hx - b.Hx, a.Hy - b.Hy);
    }

    // dft_flux::flux weights the E*conj(H) products. Preserve both
    // staggered samples until after subtracting the complex empty field.
    private readonly record struct DftPlane(Fields First, Fields Second, double Fraction)
    {
        internal double Flux => (1 - Fraction) * First.Flux + Fraction * Second.Flux;
        public static DftPlane operator -(DftPlane a, DftPlane b) =>
            new(a.First - b.First, a.Second - b.Second, a.Fraction);
    }

    private static int MagneticNeighbour(double fraction, bool first, int plane) =>
        fraction < .5 || (fraction == .5 && !first) ? -plane : 0;

    private sealed class PortTrace(int plane, double fraction, int steps)
    {
        internal readonly int Plane = plane;
        internal readonly double Fraction = fraction;
        internal readonly Fields[] First = new Fields[steps];
        internal readonly Fields[]? Second = fraction == 0 ? null : new Fields[steps];
    }

    private sealed record Trace(int M, int N, Complex[] Weights, PortTrace Front, PortTrace Back);
    private readonly record struct Ports(DftPlane Front, DftPlane Back);

    private Trace[] BuildTraces(Grid grid, List<(int M, int N)> orders)
    {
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
            traces.Add(new(m, n, m == 0 && n == 0 ? [] : weights,
                new(grid.Front, grid.FrontFraction, _steps), new(grid.Back, grid.BackFraction, _steps)));
        }
        return traces.ToArray();
    }

    // At each z plane the lateral Fourier sum and temporal DFT commute.
    // Project first to store a real-field broadband record in bounded space.
    // Keep the two z pairs separate until forming Re(E x H*) at readout.
    private Fields Measure(PortTrace port, bool first, Complex[] weights)
    {
        int start = (port.Plane + (first ? 0 : 1)) * _plane;
        int shift = MagneticNeighbour(port.Fraction, first, _plane);
        double H(double[] field, int i) => port.Fraction == 0
            ? .5 * (field[i] + field[i - _plane]) : field[i + shift];
        if (weights.Length == 0)
        {
            double ex = 0, ey = 0, hx = 0, hy = 0;
            for (int i = start; i < start + _plane; i++)
            {
                ex += _ex[i]; ey += _ey[i];
                hx += H(_hx, i); hy += H(_hy, i);
            }
            return new(ex / _plane, ey / _plane, hx / _plane, hy / _plane);
        }
        Complex x = 0, y = 0, u = 0, v = 0;
        for (int j = 0; j < _plane; j++)
        {
            int i = start + j;
            x += _ex[i] * weights[j]; y += _ey[i] * weights[j];
            u += H(_hx, i) * weights[j]; v += H(_hy, i) * weights[j];
        }
        return new(x, y, u, v);
    }

    private void Propagate(bool secondPolarization, Action<int>? report, CancellationToken token,
        Action<int>? observeFields = null)
    {
        var source = new NanoMeepGaussian(2 * Math.PI / PulseWavelength, _gaussianWidthNm);
        var field = secondPolarization ? _ey : _ex;
        for (int step = 0; step < _steps; step++)
        {
            if ((step & 31) == 0)
            {
                token.ThrowIfCancellationRequested();
                if ((step & 127) == 0) report?.Invoke(step);
            }
            double pulse = source.SheetIncrement(step, _dt, _dz).Real;
            AdvanceH();
            AdvanceE();
            if (pulse != 0)
                for (int j = 0; j < _plane; j++)
                {
                    int i = _source * _plane + j;
                    field[i] += (1 - _sourceFraction) * pulse;
                    field[i + _plane] += _sourceFraction * pulse;
                }
            // fields::update_dfts runs after E and the integer time step advance.
            observeFields?.Invoke(step + 1);
            foreach (var t in _traces)
            {
                Record(t.Front, t.Weights, step);
                Record(t.Back, t.Weights, step);
            }
        }

        void Record(PortTrace port, Complex[] weights, int step)
        {
            port.First[step] = Measure(port, true, weights);
            if (port.Second != null) port.Second[step] = Measure(port, false, weights);
        }
    }

    private Ports[] Transform(Trace trace, CancellationToken token, bool shorter = false)
    {
        var output = new Ports[Count];
        for (int i = 0; i < Count; i++)
        {
            token.ThrowIfCancellationRequested();
            double phase = 2 * Math.PI * _dt / (FirstNm + i);
            var step = Complex.FromPolarCoordinates(1, phase);
            // Meep fields::add_dft and dft_chunk::update_dft, decimation
            // one. E is measured at (n+1)dt, H at (n+1/2)dt.
            var half = Complex.FromPolarCoordinates(1, -phase / 2);
            double scale = (_dt / 1000) / Math.Sqrt(2 * Math.PI);
            Fields Dft(Fields[] samples)
            {
                Complex ex = 0, ey = 0, hx = 0, hy = 0;
                Complex carrier = step * scale;
                int length = shorter ? samples.Length * 3 / 4 : samples.Length;
                for (int j = 0; j < length; j++)
                {
                    var f = samples[j];
                    ex += f.Ex * carrier; ey += f.Ey * carrier;
                    hx += f.Hx * carrier; hy += f.Hy * carrier;
                    carrier *= step;
                }
                return new(ex, ey, hx * half, hy * half);
            }
            DftPlane Read(PortTrace port) => new(Dft(port.First),
                port.Second == null ? default : Dft(port.Second), port.Fraction);
            output[i] = new(Read(trace.Front), Read(trace.Back));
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
        IProgress<NanoProgress>? progress, CancellationToken token,
        NanoFieldMonitor? monitor = null, IProgress<NanoFieldSlice>? live = null)
    {
        var direction = cell.Scene.Incident;
        int passes = Polarizations(cell);
        var monitors = monitor == null ? [] : cell.Scene.Monitors.Select((m, index) => (m, index)).ToArray();
        var pm = monitors.FirstOrDefault(x => !x.m.IsS).m;
        var sm = monitors.FirstOrDefault(x => x.m.IsS).m;
        var grid = new NanoFdtd(cell, plan, false, token, pm);
        int total = grid._steps * (sm != null ? 2 : passes);
        // At normal incidence a 90-degree rotation of the empty field is
        // exact. Both tangential sources see the same vacuum impedance.
        var reference = new NanoFdtd(cell, plan, true, token);
        reference.Propagate(false, null, token);
        var air = reference._traces.Single();
        var incident = reference.Transform(air, token);
        var measured = new (double[] T, double[] R)[passes];
        var t = new double[Count];
        var r = new double[Count];
        var stable = Enumerable.Repeat(true, Count).ToArray();
        var orders = Enumerable.Range(0, Count).Select(_ => new List<NanoDiffractionOrder>()).ToArray();
        var fields = new List<NanoFieldSlice>();
        void Observe(NanoFdtd simulation, int pass)
        {
            bool isS = pass == 1;
            var recorders = monitors.Where(x => x.m.IsS == isS)
                .Select(x => (x.index, recorder: simulation.RealRecorder(cell, plan, x.m, x.index == 0 ? live : null, token)))
                .ToArray();
            void Record(int step)
            {
                foreach (var (_, recorder) in recorders) recorder.Record(step);
            }
            simulation.Propagate(isS, step => progress?.Report(new(pass * simulation._steps + step, total)), token,
                recorders.Length == 0 ? null : Record);
            foreach (var (index, recorder) in recorders) fields.Add(recorder.Slice() with { MonitorIndex = index });
        }
        for (int pass = 0; pass < passes; pass++)
        {
            token.ThrowIfCancellationRequested();
            if (pass != 0) grid = new NanoFdtd(cell, plan, false, token, sm);
            Observe(grid, pass);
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
                            static Fields Rotate(Fields f) => new(0, f.Ex, -f.Hy, 0);
                            front -= pass == 0 ? source :
                                new DftPlane(Rotate(source.First), Rotate(source.Second), source.Fraction);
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
            var full = measured[pass] = MeasurePower(incident, false);
            var early = MeasurePower(incident, true);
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
            var p = measured[0];
            var s = measured[^1];
            samples[i] = new NanoSpectrumSample(FirstNm + i, t[i], r[i], 1 - t[i] - r[i], stable[i])
            {
                Polarized = new(p.T[i], p.R[i], s.T[i], s.R[i]) { SharedBySymmetry = passes == 1 }
            }.WithOrders(cell.Scene, orders[i]);
        }
        // Power symmetry cannot determine a local s-polarized field.
        if (passes == 1 && sm != null) Observe(new NanoFdtd(cell, plan, false, token, sm), 1);
        foreach (var group in fields.GroupBy(f => (int)f.Monitor.WavelengthNm - FirstNm))
            samples[group.Key] = samples[group.Key] with { Field = NanoFieldSlice.Group(group) };
        return samples;
    }
}

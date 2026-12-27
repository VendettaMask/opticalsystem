// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal readonly record struct DiffractionPower(int M, int N, double Transmission, double Reflection, NanoDirection Direction);

/// <summary>Full-vector Fourier modal solution with transverse Bloch momentum, exp(-i omega t).
/// S4 SolveAll solves for the forward and backward waves in every layer
/// from the interface scattering matrices.</summary>
internal sealed partial class NanoRcwa
{
    // Only a genuinely singular air order may leave a gap in a scan.
    // Other numerical failures still propagate to the caller.
    internal sealed class GrazingOrderException() : ArithmeticException("截止未核验")
    {
        internal static NanoSpectrumSample Missing(double nm) =>
            new(nm, double.NaN, double.NaN, double.NaN, false) { RcwaCutoffUnresolved = true };
    }

    private readonly record struct Harmonic(int M, int N, double X, double Y);
    private sealed record Region(NanoMaterial Material, RcwaMatrix Shape, NanoStructure Geometry);
    private sealed record Layer(double Depth, NanoMaterial? Host, Region[] Regions)
    {
        internal Projection? CachedBasis;
    }
    private readonly NanoS4Options _options;
    private readonly Harmonic[] _waves;
    private readonly (int M, int N) _extent;
    private readonly HashSet<(int M, int N)>? _circularIndices;
    private readonly Layer[] _layers;
    private readonly int _order;
    private readonly NanoUnitCell _cell;
    private readonly NanoDirection _incident;

    internal NanoRcwa(NanoUnitCell cell, int order) : this(cell, order, false) { }

    internal static bool CanRefineCutoff(NanoUnitCell cell)
    {
        var (x, y) = Mirrors(cell);
        return !cell.UniformX && !cell.UniformY && (x || y) && cell.Scene.SubpixelInterfaces;
    }

    // Never expose the larger bases to a 301-wavelength RCWA scan.
    internal static NanoRcwa CutoffBasis(NanoUnitCell cell, int order) => new(cell, order, true);

    internal static NanoRcwa PrecisionBasis(NanoUnitCell cell, int order) =>
        new(cell, order, false, cell.Scene.Precision ?? throw new InvalidOperationException());

    private static (bool X, bool Y) Mirrors(NanoUnitCell cell)
    {
        bool normal = cell.Scene.IncidenceDegrees == 0;
        double phi = Math.Abs(cell.Scene.AzimuthDegrees) % 180;
        return ((normal || phi == 90) && cell.Objects.All(s => s.X == 0),
            (normal || phi == 0) && cell.Objects.All(s => s.Y == 0));
    }

    private NanoRcwa(NanoUnitCell cell, int order, bool cutoff, NanoPrecisionBand? precision = null)
    {
        if (precision != null)
            precision.CheckBasis(cell, order, Mirrors(cell));
        else if (!(cutoff && order is >= 7 and <= 9 && CanRefineCutoff(cell))) cell.Scene.CheckOrder(order);
        _cell = cell;
        _options = cutoff ? new() : cell.Scene.RcwaOptions;
        _incident = cell.Scene.Incident;
        _order = order;
        _waves = SetBases(cell, order, _options.Circular);
        _extent = (_waves.Max(g => Math.Abs(g.M)), _waves.Max(g => Math.Abs(g.N)));
        if (_options.Circular && !cell.UniformX && !cell.UniformY)
            _circularIndices = _waves.Select(g => (g.M, g.N)).ToHashSet();
        if (_options.HasGrid) CheckGrid();
        var regions = cell.Objects.Select(s => new Region(s.Material, Profile(s, cell), s)).ToArray();
        // S4 numbers layers from the incident port to the exit port, in µm.
        _layers = cell.Interfaces.Zip(cell.Interfaces.Skip(1), (top, bottom) =>
        {
            var z = (top + bottom) / 2;
            var host = cell.Background(z);
            var active = regions.Where((region, i) => region.Material != host &&
                Math.Abs(z - cell.Objects[i].Z) < cell.Objects[i].Height / 2).ToArray();
            return new Layer((top - bottom) / 1000, host, active);
        }).ToArray();
    }

    // S4.cpp S4_Lattice_Reciprocate, S4_Simulation_SetBases and
    // gsel.c Gsel_parallelogramic/Gcmp. The editor specifies M directly.
    private static Harmonic[] SetBases(NanoUnitCell cell, int order, bool circular, double unitNm = 1000)
    {
        double x = cell.X / unitNm, y = cell.Y / unitNm;
        if (cell.UniformX && cell.UniformY) return [new(0, 0, 0, 0)];
        if (cell.UniformX || cell.UniformY)
        {
            double period = cell.UniformX ? y : x;
            double k = period * (1 / (period * period));
            var g = new Harmonic[2 * order + 1];
            for (int i = 1; i <= order; i++)
            {
                g[2 * i - 1] = cell.UniformX ? new(0, i, 0, i * k) : new(i, 0, i * k, 0);
                g[2 * i] = cell.UniformX ? new(0, -i, 0, -i * k) : new(-i, 0, -i * k, 0);
            }
            return g;
        }
        double d = 1 / (x * y), gx = d * y, gy = d * x;
        int count = 2 * order + 1;
        int ex = order, ey = order;
        // S4/gsel.c Gsel_circular for orthogonal reciprocal vectors.
        if (circular)
        {
            double radius = Math.Sqrt(count * count * Math.Abs(gx * gy) / Math.PI) + gx + gy;
            if (!(radius / gx < 32000 && radius / gy < 32000))
                throw new InvalidDataException("S4 圆形截断的候选数超限，请检查周期比例。");
            ex = 1 + (int)(radius / gx);
            ey = 1 + (int)(radius / gy);
        }
        int cols = 2 * ex + 1, rows = 2 * ey + 1;
        if ((long)cols * rows > 1_048_576)
            throw new InvalidDataException("S4 圆形截断的候选数超限，请检查周期比例。");
        var waves = new Harmonic[cols * rows];
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
                waves[i + j * cols] = new(i - ex, j - ey, (i - ex) * gx, (j - ey) * gy);
        double Compare(Harmonic a, Harmonic b) => (a.M * a.M - b.M * b.M) * (gx * gx)
            + (a.N * a.N - b.N * b.N) * (gy * gy);
        Array.Sort(waves, (a, b) => Math.Sign(Compare(a, b)));
        if (!circular) return waves;
        // G_same removes a partially selected shell in its entirety.
        int retained = count * count;
        while (retained > 0 && retained < waves.Length)
        {
            var a = waves[retained - 1];
            var b = waves[retained];
            double max = Math.Max(double.Hypot(a.X, a.Y), double.Hypot(b.X, b.Y));
            if (Math.Abs(Compare(a, b)) >= 2 * RcwaMatrix.Eps * max) break;
            retained--;
        }
        return waves[..retained];
    }

    // S4/pattern/pattern.c pattern_get_fourier_transform. The scene
    // validator excludes intersections, so all regions have the layer host
    // as parent. Apply the material contrasts later in ClosedForm.
    private RcwaMatrix Profile(NanoStructure s, NanoUnitCell cell)
    {
        static double Sinc(double value)
        {
            double x = Math.PI * value;
            return Math.Abs(x) < 1e-9 ? 1 - x * x / 6 : Math.Sin(x) / x;
        }
        var coeffs = new Dictionary<(int, int), Complex>();
        var shape = new RcwaMatrix(_waves.Length);
        double x = cell.X / 1000, y = cell.Y / 1000;
        double radius = s.Radius / 1000, width = s.Width / 1000, length = s.Length / 1000;
        for (int j = 0; j < _waves.Length; j++)
            for (int i = 0; i < _waves.Length; i++)
            {
                int m = _waves[i].M - _waves[j].M, n = _waves[i].N - _waves[j].N;
                if (!coeffs.TryGetValue((m, n), out var value))
                {
                    double u = m * (y * (1 / (x * y))), v = n * (x * (1 / (x * y)));
                    double area, z, unit;
                    if (cell.UniformX != cell.UniformY)
                    {
                        unit = cell.UniformX ? y : x;
                        area = cell.UniformX ? length : width;
                        u = m * (unit * (1 / (unit * unit)));
                        v = n * (unit * (1 / (unit * unit)));
                        z = Sinc((u + v) * area);
                    }
                    else
                    {
                        unit = x * y;
                        bool circle = s.Shape == NanoShape.Cylinder;
                        area = circle ? Math.PI * radius * radius : width * length;
                        z = circle ? Jinc(radius * double.Hypot(u, v)) : Sinc(u * width) * Sinc(v * length);
                    }
                    double phase = -2 * Math.PI * (u * (s.X / 1000) + v * (s.Y / 1000));
                    value = (1 / unit) * area * (m == 0 && n == 0 ? 1 : z) * new Complex(Math.Cos(phase), Math.Sin(phase));
                    if (_options.Lanczos) value *= LanczosFactor(m, n);
                    coeffs.Add((m, n), value);
                }
                shape[i, j] = value;
            }
        return shape;
    }

    private void CheckOrders(double wavelength)
    {
        // Find the nearest air order outside the retained rectangle, including
        // conical incidence. An invariant axis carries only the incident momentum.
        double Nearest(double component, double period, bool uniform, bool outside, int extent)
        {
            if (uniform) return outside ? double.PositiveInfinity : component;
            double step = wavelength / period;
            double index = Math.Round(Math.Abs(component) / step);
            return Math.Abs(component) - step * (outside ? Math.Max(index, extent + 1) : index);
        }
        foreach (bool outsideX in new[] { true, false })
        {
            double x = Nearest(_incident.X, _cell.X, _cell.UniformX, outsideX, _extent.M);
            double y = Nearest(_incident.Y, _cell.Y, _cell.UniformY, !outsideX, _extent.N);
            if (NanoDirection.Propagates(x * x + y * y))
                throw new InvalidDataException("存在未纳入的传播级次，请提高傅里叶阶数或减小周期。");
        }
        if (_circularIndices == null) return;
        for (int i = -_extent.M; i <= _extent.M; i++)
            for (int j = -_extent.N; j <= _extent.N; j++)
            {
                double x = _incident.X + i * wavelength / _cell.X;
                double y = _incident.Y + j * wavelength / _cell.Y;
                if (NanoDirection.Propagates(x * x + y * y) && !_circularIndices.Contains((i, j)))
                    throw new InvalidDataException("存在未纳入的传播级次，请提高傅里叶阶数或减小周期。");
            }
    }

    internal DiffractionPower[][] Orders(double wavelength, CancellationToken cancellation = default)
    {
        if (!double.IsFinite(wavelength) || wavelength is < FirstNm or > LastNm)
            throw new ArgumentOutOfRangeException(nameof(wavelength));
        cancellation.ThrowIfCancellationRequested();
        CheckOrders(wavelength);
        int n = _waves.Length;
        double omega = 2 * Math.PI * (1000 / wavelength);
        // Simulation_MakeExcitationPlanewave, unit amplitude, zero phase.
        // At normal incidence the application reports X/Y irrespective of azimuth.
        double theta = _cell.Scene.IncidenceDegrees * (Math.PI / 180);
        double phi = theta == 0 ? 0 : _cell.Scene.AzimuthDegrees * (Math.PI / 180);
        var (s0, c0) = Math.SinCos(theta);
        var (s1, c1) = Math.SinCos(phi);
        var p = new Complex[2 * n];
        var s = new Complex[2 * n];
        p[0] = -s1;
        p[n] = c1;
        s[0] = -c0 * c1;
        s[n] = -c0 * s1;
        // Simulation_InitSolution: physical transverse momenta, radians/µm.
        var kx = new double[n];
        var ky = new double[n];
        LayerModes AirPort(Harmonic[] basis)
        {
            for (int i = 0; i < n; i++)
            {
                kx[i] = c1 * s0 * omega + 2 * Math.PI * basis[i].X;
                ky[i] = s1 * s0 * omega + 2 * Math.PI * basis[i].Y;
            }
            return Uniform(0, Complex.One, omega, kx, ky);
        }
        var air = AirPort(_waves);
        double depthScale = 1;
        // S4 divides by omega*q. If q rounds to zero, express the same
        // geometry in periods (S4 examples/1d/Liu_OE_17_21897_2009)
        // or in the scene's nm for 2D. No offset to wavelength or angle.
        if (air.Q.Contains(Complex.Zero))
        {
            double unit = _cell.UniformX ? _cell.Y : _cell.UniformY ? _cell.X : 1;
            omega = 2 * Math.PI * (unit / wavelength);
            depthScale = 1000 / unit;
            var basis = SetBases(_cell, _order, _options.Circular, unit).ToDictionary(g => (g.M, g.N));
            if (_waves.Any(g => !basis.ContainsKey((g.M, g.N)))) throw new GrazingOrderException();
            air = AirPort(_waves.Select(g => basis[(g.M, g.N)]).ToArray());
            if (air.Q.Contains(Complex.Zero))
                throw new GrazingOrderException();
        }
        var materials = Enum.GetValues<NanoMaterial>().Select(m => NanoOpticalConstants.Permittivity(m, wavelength)).ToArray();
        var layers = new LayerModes[_layers.Length + 2];
        layers[0] = layers[^1] = air;
        for (int i = 0; i < _layers.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var layer = _layers[i];
            layers[i + 1] = ComputeLayerModes(layer, layer.Depth * depthScale, omega, kx, ky, materials, cancellation);
        }

        var ab = SolveAll(layers, [p, s], cancellation);
        return [Powers(ab[0]), Powers(ab[1])];

        DiffractionPower[] Powers(Complex[] amplitudes)
        {
            var (incident, reflected) = GetZPoyntingFluxComponents(air, omega, amplitudes.AsSpan(0, 4 * n));
            var (transmitted, _) = GetZPoyntingFluxComponents(air, omega, amplitudes.AsSpan(amplitudes.Length - 4 * n));
            var orders = new List<DiffractionPower>();
            for (int i = 0; i < n; i++)
            {
                double x = kx[i] / omega, y = ky[i] / omega;
                if (i != 0 && !NanoDirection.Propagates(x * x + y * y)) continue;
                orders.Add(new(_waves[i].M, _waves[i].N, transmitted[i] / incident[0], -reflected[i] / incident[0],
                    new(x, y, air.Q[i].Real / omega)));
            }
            // The public table and comparisons use the same order at every truncation.
            return orders.OrderBy(o => o.M).ThenBy(o => o.N).ToArray();
        }
    }

    internal NanoSpectrumSample Sample(double nm, CancellationToken token = default) =>
        SampleFromOrders(_cell.Scene, nm, Orders(nm, token), retainFailedPower: _options.NeedsControl);

    internal static NanoSpectrumSample SampleFromOrders(NanoScene scene, double nm, DiffractionPower[][] powers,
        bool retainFailedPower = false)
    {
        var result = Combine(scene, nm, powers, true);
        foreach (var polarization in powers)
        {
            double power = polarization.Sum(o => o.Transmission + o.Reflection);
            if (!double.IsFinite(power) || (!retainFailedPower && power > 1 + 1e-7))
                throw new ArithmeticException("RCWA 功率校验未通过，请检查结构和傅里叶阶数。");
            if (power > 1 + 1e-7) result = result with { Resolved = false, RcwaPowerInvalid = true };
        }
        return result;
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
                try { samples[i] = Sample(FirstNm + i, token); }
                catch (GrazingOrderException) { samples[i] = GrazingOrderException.Missing(FirstNm + i); }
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

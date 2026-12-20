using System.Numerics;
using System.Runtime.CompilerServices;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

// A periodic 3-D Yee cell. +k goes from air through the structure and the substrate
// into air. Coordinates and c*dt are in nm, H is scaled by the impedance of vacuum.
internal sealed partial class NanoFdtd
{
    private const int Pml = 16;
    private readonly int _nx, _ny, _nz, _plane, _source, _front, _back, _steps;
    private readonly double _dx, _dy, _dz, _dt;
    private readonly double[] _ex, _ey, _ez, _hx, _hy, _hz;
    private readonly double[] _psiEx, _psiEy, _psiHx, _psiHy, _decayE, _decayH;
    private readonly int[] _xp, _xm, _yp, _ym;
    private readonly double[][]? _transverseWeights;
    private readonly Oscillator[] _poles;
    private readonly Interfaces _interfaces = new();
    private readonly double[][] _electric;
    private readonly NanoDirection _incident;
    private readonly Oblique? _oblique;
    private readonly bool _modalTransform;
    private readonly Trace[] _traces;
    private const int Stride = 3;

    // Lorentz ADE. Strength, resonance wavelength (nm), damping/resonance.
    // Positive oscillator strengths and damping fit the same 450–750 nm n,k
    // data as RCWA. The high-frequency relative permittivity is one.
    private readonly record struct Pole(double Strength, double Resonance, double Damping);
    private static readonly Pole[][] Fits =
    [
        [new(3.69230801, 193.623092, 0), new(.467640134, 325.117646, 1.26946679e-5)], // TiO2
        [new(1.09759195, 94.6391501, 0)], // fused silica
        [new(8.76635399, 285.496781, 0), new(1.93327988, 376.286245, .0469500477)], // Si
        [new(3.00754719, 138.469381, 0)] // Si3N4
    ];

    private sealed class Oscillator
    {
        private readonly int[] _sites;
        private readonly double[] _field, _current, _previous;
        private readonly double _a, _b, _g;

        internal Oscillator(Pole pole, double dt, double[] field, int[] sites)
        {
            _sites = sites;
            _field = field;
            _current = new double[sites.Length];
            _previous = new double[sites.Length];
            double u = 2 * Math.PI * dt / pole.Resonance;
            double damping = .5 * u * pole.Damping;
            _a = (2 - u * u) / (1 + damping);
            _b = (damping - 1) / (1 + damping);
            _g = pole.Strength * u * u / (1 + damping);
        }

        // All poles see E at the same integer time before the Ampere update.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal void Prepare()
        {
            for (int j = 0; j < _sites.Length; j++)
                _previous[j] = _a * _current[j] + _b * _previous[j] + _g * _field[_sites[j]];
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal void Apply()
        {
            for (int j = 0; j < _sites.Length; j++)
            {
                double last = _current[j], next = _previous[j];
                _field[_sites[j]] += last - next;
                _previous[j] = last;
                _current[j] = next;
            }
        }
    }

    private NanoFdtd(NanoUnitCell cell, Grid grid, bool reference, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var s = cell.Scene;
        _incident = s.Incident;
        _dz = grid.Mesh.Step;
        _dx = grid.Mesh.Dx;
        _dy = grid.Mesh.Dy;
        _nx = reference ? 1 : grid.Nx;
        _ny = reference ? 1 : grid.Ny;
        _nz = grid.Nz;
        _plane = _nx * _ny;
        // The air normalization and both polarizations must use the same
        // filtering, even though the air simulation itself has one XY site.
        _modalTransform = grid.Nx * grid.Ny > 1 &&
            (s.IncidenceDegrees != 0 || (s.SubpixelInterfaces && grid.Nx > 1 && grid.Ny > 1));
        _source = grid.Source;
        _front = grid.Front;
        _back = grid.Back;
        _dt = grid.Dt;
        _steps = grid.Mesh.Steps;
        int pml = grid.Pml, top = grid.Top, bottom = grid.Bottom;

        int length = _nz * _plane;
        _ex = new double[length]; _ey = new double[length]; _ez = new double[length];
        _electric = [_ex, _ey, _ez];
        _hx = new double[length]; _hy = new double[length]; _hz = new double[length];
        _psiEx = new double[length]; _psiEy = new double[length];
        _psiHx = new double[length]; _psiHy = new double[length];
        _decayE = new double[_nz]; _decayH = new double[_nz];
        _xp = new int[_plane]; _xm = new int[_plane]; _yp = new int[_plane]; _ym = new int[_plane];
        for (int j = 0; j < _plane; j++)
        {
            _xp[j] = (j + 1) % _nx == 0 ? 1 - _nx : 1;
            _xm[j] = j % _nx == 0 ? _nx - 1 : -1;
            _yp[j] = j + _nx >= _plane ? _nx - _plane : _nx;
            _ym[j] = j < _nx ? _plane - _nx : -_nx;
        }

        double Decay(double k)
        {
            double u = Math.Max(0, 1 - Math.Min(k, _nz - 1 - k) / pml);
            return Math.Exp(-36 * u * u * u * _dt / (Pml * _dz));
        }
        for (int k = 0; k < _nz; k++)
        {
            _decayE[k] = Decay(k);
            _decayH[k] = Decay(k + .5);
        }
        _traces = BuildTraces(reference ? [(0, 0)] : grid.Orders);
        if (s.IncidenceDegrees != 0) _oblique = new Oblique(this, grid, s, cell.Interfaces[0]);
        var poles = new List<Oscillator>();
        if (!reference)
        {
            double correction = 0;
            if (s.SubpixelInterfaces && _nx > 1 && _ny > 1)
            {
                if (_oblique == null) _transverseWeights = new double[3][];
                // The leading relative Yee phase error scales as (kh)^2.
                // Use the full correction on coarse grids. Below the optical
                // sampling target, taper it with this error estimate: the
                // mixed material and time updates remain second order.
                double spacing = Math.Max(_dx, _dy), target = OpticalStep(cell);
                correction = Math.Min(1, spacing * spacing / (target * target)) / 24;
            }
            // Start with Hz on the unit-cell centre, then move the entire
            // Yee lattice by half a step along the in-plane ray. On either
            // principal axis this centres the s-polarized E edge for both
            // odd and even grids. Rotate the offset continuously between
            // axes, keeping both pulses and every component on one lattice.
            double originX = 0, originY = 0;
            double alongX = 0, alongY = 0;
            if (_oblique != null && correction > 0)
            {
                var (sin, cos) = double.SinCosPi(s.AzimuthDegrees / 180);
                double sign = Math.Sign(s.IncidenceDegrees);
                originX = .5 * (1 - _nx % 2 + sign * cos);
                originY = .5 * (1 - _ny % 2 + sign * sin);
                alongX = cos * cos;
                alongY = sin * sin;
            }
            void AddMedium(int component, double ox, double oy, double oz)
            {
                ox += originX;
                oy += originY;
                var field = _electric[component];
                var media = correction > 0 && (_oblique == null || component == 2) ? new int[length] : null;
                List<double>? mixtures = media != null && _oblique != null ? [] : null;
                Span<double> fill = stackalloc double[Fits.Length];
                var sites = new List<int>[] { [], [], [], [] };
                for (int k = _front; k <= bottom; k++)
                    for (int j = 0; j < _plane; j++)
                    {
                        double x = (j % _nx + ox) * _dx - cell.X / 2;
                        double y = (j / _nx + oy) * _dy - cell.Y / 2;
                        int index = k * _plane + j;
                        if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
                        if (s.SubpixelInterfaces)
                        {
                            // Put the upper substrate face on the tangential E plane.
                            double normal = FillEdge(cell, x, y, (top - k - oz) * _dz, _dx, _dy, _dz, component, fill);
                            int pure = fill.IndexOf(1d);
                            if (pure >= 0)
                            {
                                if (media != null) media[index] = pure + 1;
                                sites[pure].Add(index);
                            }
                            else if (fill.ContainsAnyExcept(0d))
                            {
                                if (media != null) media[index] = ~(mixtures?.Count ?? 0);
                                mixtures?.AddRange(fill);
                                _interfaces.Add(index, component, fill, normal);
                            }
                        }
                        else if (cell.MaterialAt(x, y, (top - k - .5 - oz) * _dz) is { } material)
                            sites[(int)material].Add(index);
                    }
                if (media != null)
                {
                    if (_oblique == null)
                        _transverseWeights![component] = TransverseWeights(media, component, correction, token);
                    else
                        _oblique.LongitudinalWeights = ObliqueWeights(media, mixtures!, correction, alongX, alongY, token);
                }
                for (int i = 0; i < sites.Length; i++)
                {
                    if (sites[i].Count == 0) continue;
                    var indices = sites[i].ToArray();
                    foreach (var pole in Fits[i])
                    {
                        if (_oblique == null) poles.Add(new Oscillator(pole, _dt, field, indices));
                        else _oblique.AddPole(pole, field, indices);
                    }
                }
            }
            AddMedium(0, .5, 0, 0);
            AddMedium(1, 0, .5, 0);
            AddMedium(2, 0, 0, .5);
        }
        _poles = poles.ToArray();
    }

    // In retarded time the transverse delay couples Ez to H along the
    // incident azimuth. At a pure Ez site extend the smooth stencil in
    // that direction in proportion to the common material fraction in
    // its four neighbours. Keep the compact stencil at mixed centres
    // and across a complete material change. Air has material label zero.
    private (double[] X, double[] Y) ObliqueWeights(int[] media, List<double> mixtures,
        double correction, double alongX, double alongY, CancellationToken token)
    {
        double Fraction(int label, int medium)
        {
            if (label >= 0) return label == medium ? 1 : 0;
            int start = ~label;
            if (medium > 0) return mixtures[start + medium - 1];
            double air = 1;
            for (int p = 0; p < Fits.Length; p++) air -= mixtures[start + p];
            return Math.Max(0, air);
        }

        var x = new double[media.Length];
        var y = new double[media.Length];
        for (int i = 0; i < media.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            int j = i % _plane, m = media[i];
            if (m < 0) continue;
            double share = Math.Min(
                Math.Min(Fraction(media[i + _xm[j]], m), Fraction(media[i + _xp[j]], m)),
                Math.Min(Fraction(media[i + _ym[j]], m), Fraction(media[i + _yp[j]], m)));
            x[i] = correction * (share == 1 ? 1 : share * alongX);
            y[i] = correction * (share == 1 ? 1 : share * alongY);
        }
        return (x, y);
    }

    // At normal incidence apply the correction only to second differences of E
    // wholly inside one medium. A mixed edge (negative label) has no
    // smooth neighbourhood. Ex is differentiated along Y, Ey along X and
    // Ez along both. Use the same Ez mask on both axes.
    private double[] TransverseWeights(int[] media, int component, double correction, CancellationToken token)
    {
        var weights = new double[media.Length];
        for (int i = 0; i < media.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            int j = i % _plane, m = media[i];
            if (m < 0) continue;
            if (component != 0 && (media[i + _xp[j]] != m || media[i + _xm[j]] != m)) continue;
            if (component != 1 && (media[i + _yp[j]] != m || media[i + _ym[j]] != m)) continue;
            weights[i] = correction;
        }
        return weights;
    }

    // At full weight this is the staggered (27,-1)/24 derivative.
    // With variable weights the backward operator must be the negative
    // transpose, including at the last smooth edge before an interface.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static double Forward(double[] e, double[] w, int m, int i, int p, int pp)
    {
        double d = e[p] - e[i];
        return d + w[i] * (d - (e[i] - e[m])) + w[p] * (d - (e[pp] - e[p]));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static double Backward(double[] h, double[] w, int mm, int m, int i, int p) =>
        (1 + 2 * w[i]) * (h[i] - h[m]) - w[m] * (h[m] - h[mm]) - w[p] * (h[p] - h[i]);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void AdvanceH()
    {
        double x = _dt / _dx, y = _dt / _dy, z = _dt / _dz;
        for (int k = 0; k < _nz - 1; k++)
        {
            double b = _decayH[k];
            for (int j = 0, i = k * _plane; j < _plane; j++, i++)
            {
                int px = i + _xp[j], py = i + _yp[j];
                double zy = z * (_ey[i + _plane] - _ey[i]), zx = z * (_ex[i + _plane] - _ex[i]);
                if (b != 1)
                {
                    zy += _psiHx[i] = b * _psiHx[i] + (b - 1) * zy;
                    zx += _psiHy[i] = b * _psiHy[i] + (b - 1) * zx;
                }
                if (_transverseWeights is { } w)
                {
                    int mx = i + _xm[j], my = i + _ym[j];
                    int ppx = px + _xp[j + _xp[j]], ppy = py + _yp[j + _yp[j]];
                    _hx[i] += zy - y * Forward(_ez, w[2], my, i, py, ppy);
                    _hy[i] += x * Forward(_ez, w[2], mx, i, px, ppx) - zx;
                    _hz[i] += y * Forward(_ex, w[0], my, i, py, ppy) - x * Forward(_ey, w[1], mx, i, px, ppx);
                    continue;
                }
                _hx[i] += zy - y * (_ez[py] - _ez[i]);
                _hy[i] += x * (_ez[px] - _ez[i]) - zx;
                _hz[i] += y * (_ex[py] - _ex[i]) - x * (_ey[px] - _ey[i]);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void AdvanceE()
    {
        foreach (var pole in _poles) pole.Prepare();
        _interfaces.Update(_electric, _electric, _dt, true, true, true);
        double x = _dt / _dx, y = _dt / _dy, z = _dt / _dz;
        for (int k = 1; k < _nz - 1; k++)
        {
            double b = _decayE[k];
            for (int j = 0, i = k * _plane; j < _plane; j++, i++)
            {
                int mx = i + _xm[j], my = i + _ym[j];
                double zy = z * (_hy[i] - _hy[i - _plane]), zx = z * (_hx[i] - _hx[i - _plane]);
                if (b != 1)
                {
                    zy += _psiEx[i] = b * _psiEx[i] + (b - 1) * zy;
                    zx += _psiEy[i] = b * _psiEy[i] + (b - 1) * zx;
                }
                if (_transverseWeights is { } w)
                {
                    int px = i + _xp[j], py = i + _yp[j];
                    int mmx = mx + _xm[j + _xm[j]], mmy = my + _ym[j + _ym[j]];
                    _ex[i] += y * Backward(_hz, w[0], mmy, my, i, py) - zy;
                    _ey[i] += zx - x * Backward(_hz, w[1], mmx, mx, i, px);
                    _ez[i] += x * Backward(_hy, w[2], mmx, mx, i, px) - y * Backward(_hx, w[2], mmy, my, i, py);
                    continue;
                }
                _ex[i] += y * (_hz[i] - _hz[my]) - zy;
                _ey[i] += zx - x * (_hz[i] - _hz[mx]);
                _ez[i] += x * (_hy[i] - _hy[mx]) - y * (_hx[i] - _hx[my]);
            }
        }
        foreach (var pole in _poles) pole.Apply();
    }
}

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
    private readonly Oscillator[] _poles;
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

    private NanoFdtd(NanoUnitCell cell, Grid grid, bool reference)
    {
        var s = cell.Scene;
        _incident = s.Incident;
        _dz = grid.Mesh.Step;
        _dx = grid.Mesh.Dx;
        _dy = grid.Mesh.Dy;
        _nx = reference ? 1 : grid.Nx;
        _ny = reference ? 1 : grid.Ny;
        _nz = grid.Nz;
        _plane = _nx * _ny;
        _modalTransform = grid.Nx * grid.Ny > 1;
        _source = grid.Source;
        _front = grid.Front;
        _back = grid.Back;
        _dt = grid.Dt;
        _steps = grid.Mesh.Steps;
        int pml = grid.Pml, top = grid.Top, bottom = grid.Bottom;

        int length = _nz * _plane;
        _ex = new double[length]; _ey = new double[length]; _ez = new double[length];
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
            // Sample each electric component at its own Yee edge. No averaging
            // across interfaces or substitution of an effective slab.
            void AddMedium(double[] field, double ox, double oy, double oz)
            {
                var sites = new List<int>[] { [], [], [], [] };
                for (int k = _front; k <= bottom; k++)
                    for (int j = 0; j < _plane; j++)
                    {
                        double x = (j % _nx + ox) * _dx - cell.X / 2;
                        double y = (j / _nx + oy) * _dy - cell.Y / 2;
                        if (cell.MaterialAt(x, y, (top - k - .5 - oz) * _dz) is { } material)
                            sites[(int)material].Add(k * _plane + j);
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
            AddMedium(_ex, .5, 0, 0);
            AddMedium(_ey, 0, .5, 0);
            AddMedium(_ez, 0, 0, .5);
        }
        _poles = poles.ToArray();
    }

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
                _ex[i] += y * (_hz[i] - _hz[my]) - zy;
                _ey[i] += zx - x * (_hz[i] - _hz[mx]);
                _ez[i] += x * (_hy[i] - _hy[mx]) - y * (_hx[i] - _hx[my]);
            }
        }
        foreach (var pole in _poles) pole.Apply();
    }
}

// Contains portions ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Runtime.CompilerServices;

namespace OpticalSystemDesign.MicroOptics;

// A periodic 3-D Yee cell. +k goes from air through the structure and the substrate
// into air. Coordinates and c*dt are in nm, H is scaled by the impedance of vacuum.
internal sealed partial class NanoFdtd
{
    internal const int Pml = 16;
    private readonly int _nx, _ny, _nz, _plane, _source, _steps;
    private readonly double _dx, _dy, _dz, _dt, _sourceFraction;
    private readonly double[] _ex, _ey, _ez, _hx, _hy, _hz;
    private readonly double[] _psiEx, _psiEy, _psiHx, _psiHy;
    private readonly NanoMeepPml[] _pmlE, _pmlH;
    private readonly int[] _xp, _xm, _yp, _ym;
    private readonly Oscillator[] _poles;
    private readonly Trace[] _traces;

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
        private readonly Lorentz _response;

        internal Oscillator(Pole pole, double dt, double[] field, int[] sites)
        {
            _sites = sites;
            _field = field;
            _current = new double[sites.Length];
            _previous = new double[sites.Length];
            _response = new Lorentz(pole, dt);
        }

        // The finite-volume step retains D separately. E starts from
        // D(n+1) on material sites, so subtract P(n+1) in full.
        internal void Subtract()
        {
            for (int j = 0; j < _sites.Length; j++)
            {
                double last = _current[j], next = _previous[j];
                _field[_sites[j]] -= next;
                _previous[j] = last;
                _current[j] = next;
            }
        }

        // All poles see E at the same integer time before the Ampere update.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        internal void Prepare()
        {
            for (int j = 0; j < _sites.Length; j++)
                _previous[j] = _response.Next(_field[_sites[j]], _current[j], _previous[j]);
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

    private readonly DielectricMonitor? _dielectric;

    private NanoFdtd(NanoUnitCell cell, Grid grid, bool reference, CancellationToken token, NanoFieldMonitor? monitor = null)
    {
        token.ThrowIfCancellationRequested();
        if (cell.Scene.UsesBloch) throw new InvalidOperationException("复数网格不能使用实数宽带推进。");
        _dz = grid.Mesh.Step;
        _dx = grid.Mesh.Dx;
        _dy = grid.Mesh.Dy;
        _nx = reference ? 1 : grid.Nx;
        _ny = reference ? 1 : grid.Ny;
        _nz = grid.Nz;
        _plane = _nx * _ny;
        _source = grid.Source;
        _sourceFraction = grid.SourceFraction;
        _dt = grid.Dt;
        _gaussianWidthNm = grid.CustomWidthNm ?? 500;
        _steps = reference ? grid.AirSteps : grid.Mesh.Steps;
        int pml = grid.Pml, top = grid.Top, bottom = grid.Bottom;

        int length = _nz * _plane;
        _ex = new double[length]; _ey = new double[length]; _ez = new double[length];
        _hx = new double[length]; _hy = new double[length]; _hz = new double[length];
        _psiEx = new double[length]; _psiEy = new double[length];
        _psiHx = new double[length]; _psiHy = new double[length];
        _pmlE = NanoMeepPml.Layers(_nz, pml, _dz, _dt, false, cell.Scene.Pml);
        _pmlH = NanoMeepPml.Layers(_nz, pml, _dz, _dt, true, cell.Scene.Pml);
        _xp = new int[_plane]; _xm = new int[_plane]; _yp = new int[_plane]; _ym = new int[_plane];
        for (int j = 0; j < _plane; j++)
        {
            _xp[j] = (j + 1) % _nx == 0 ? 1 - _nx : 1;
            _xm[j] = j % _nx == 0 ? _nx - 1 : -1;
            _yp[j] = j + _nx >= _plane ? _nx - _plane : _nx;
            _ym[j] = j < _nx ? _plane - _nx : -_nx;
        }

        _traces = BuildTraces(grid, reference ? [(0, 0)] : grid.Orders);
        var poles = new List<Oscillator>();
        if (!reference)
        {
            if (monitor != null) _dielectric = new(length, monitor.WavelengthNm);
            var geometry = NanoYeeGeometry.ForPulse(cell, grid);
            void AddMedium(int axis, double[] field, double ox, double oy, double oz)
            {
                var sites = new List<int>[] { [], [], [], [] };
                for (int k = grid.Front; k <= bottom; k++)
                    for (int j = 0; j < _plane; j++)
                    {
                        int index = k * _plane + j;
                        if ((index & 1023) == 0) token.ThrowIfCancellationRequested();
                        if (geometry.Point(j % _nx - _nx / 2 + ox, j / _nx - _ny / 2 + oy,
                                     top - k - grid.TangentialOffset - oz) is { } material)
                        {
                            sites[(int)material].Add(index);
                            _dielectric?.Assign(axis, index, 1, material);
                        }
                    }
                for (int i = 0; i < sites.Length; i++)
                {
                    if (sites[i].Count == 0) continue;
                    var indices = sites[i].ToArray();
                    foreach (var pole in Fits[i]) poles.Add(new Oscillator(pole, _dt, field, indices));
                }
            }
            AddMedium(0, _ex, .5, 0, 0);
            AddMedium(1, _ey, 0, .5, 0);
            AddMedium(2, _ez, 0, 0, .5);
        }
        _poles = poles.ToArray();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void AdvanceH()
    {
        double x = _dt / _dx, y = _dt / _dy, z = _dt / _dz;
        for (int k = 0; k < _nz - 1; k++)
        {
            // Scheme k-point=(0,0,0) is periodic even across the Z PML.
            int next = k == _nz - 2 ? -k * _plane : _plane;
            var layer = _pmlH[k];
            for (int j = 0, i = k * _plane; j < _plane; j++, i++)
            {
                int px = i + _xp[j], py = i + _yp[j];
                double zy = z * (_ey[i + next] - _ey[i]), zx = z * (_ex[i + next] - _ex[i]);
                if (layer.Active)
                {
                    layer.Update(ref _hx[i], ref _hy[i], ref _hz[i], ref _psiHx[i], ref _psiHy[i],
                        zy - y * (_ez[py] - _ez[i]), x * (_ez[px] - _ez[i]) - zx,
                        y * (_ex[py] - _ex[i]) - x * (_ey[px] - _ey[i]));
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
        double x = _dt / _dx, y = _dt / _dy, z = _dt / _dz;
        for (int k = 0; k < _nz - 1; k++)
        {
            int previous = k == 0 ? (_nz - 2) * _plane : -_plane;
            var layer = _pmlE[k];
            for (int j = 0, i = k * _plane; j < _plane; j++, i++)
            {
                int mx = i + _xm[j], my = i + _ym[j];
                double zy = z * (_hy[i] - _hy[i + previous]), zx = z * (_hx[i] - _hx[i + previous]);
                if (layer.Active)
                {
                    layer.Update(ref _ex[i], ref _ey[i], ref _ez[i], ref _psiEx[i], ref _psiEy[i],
                        y * (_hz[i] - _hz[my]) - zy, zx - x * (_hz[i] - _hz[mx]),
                        x * (_hy[i] - _hy[mx]) - y * (_hx[i] - _hx[my]));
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

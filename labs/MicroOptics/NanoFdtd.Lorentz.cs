// Ported from NanoComp/meep v1.25.0 susceptibility.cpp, update_eh.cpp.
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Field = System.Runtime.Intrinsics.Vector128<double>;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // Isotropic, no_omega_0_denominator=false, electric Lorentz poles.
    // Preserve the order of operations of lorentzian_susceptibility::update_P.
    private readonly struct Lorentz
    {
        private readonly double _frequency2, _gamma1Inv, _gamma1, _sigma;

        internal Lorentz(Pole pole, double dt)
        {
            double omega = 2 * Math.PI / pole.Resonance;
            double gamma = omega * pole.Damping;
            _frequency2 = omega * omega * dt * dt;
            _gamma1Inv = 1 / (1 + gamma * dt / 2);
            _gamma1 = 1 - gamma * dt / 2;
            _sigma = pole.Strength;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal double Next(double e, double p, double previous) =>
            _gamma1Inv * (p * (2 - _frequency2) - _gamma1 * previous + _frequency2 * (_sigma * e));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Field Next(Field e, Field p, Field previous) =>
            _gamma1Inv * (p * (2 - _frequency2) - _gamma1 * previous + _frequency2 * (_sigma * e));
    }

    private sealed partial class BlochYee
    {
        // Every material in Fits has epsilon_infinity = 1. Only the Yee
        // sites with nonzero sigma need polarization history. Each row
        // covers a single axis and a contiguous interval of one material.
        private sealed class PolarizationRow
        {
            private readonly int _first, _count;
            private readonly Field[] _d, _e, _p, _previous;
            private readonly Lorentz[] _poles;

            internal PolarizationRow(int first, int count, Field[] d, Field[] e, Lorentz[] poles)
            {
                _first = first;
                _count = count;
                _d = d;
                _e = e;
                _poles = poles;
                _p = new Field[poles.Length * count];
                _previous = new Field[_p.Length];
            }

            // D(n+1) is already advanced. E(n) is still available here,
            // so all poles see the same field before subtract_P sets E(n+1).
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            internal void Update()
            {
                if (_poles.Length == 0)
                {
                    _d.AsSpan(_first, _count).CopyTo(_e.AsSpan(_first));
                    return;
                }
                for (int j = 0; j < _count; j++)
                {
                    int i = _first + j;
                    var e = _e[i];
                    var value = _d[i];
                    for (int a = 0, k = j; a < _poles.Length; a++, k += _count)
                    {
                        var p = _p[k];
                        _p[k] = _poles[a].Next(e, p, _previous[k]);
                        _previous[k] = p;
                        value -= _p[k];
                    }
                    _e[i] = value;
                }
            }
        }

        private readonly PolarizationRow[]?[]? _lorentz;

        private PolarizationRow[]?[] BuildLorentz(NanoUnitCell cell, CancellationToken token)
        {
            var result = new PolarizationRow[]?[_grid.Nz];
            var geometry = NanoYeeGeometry.ForPulse(cell, _grid);
            var poles = Fits.Select(f => f.Select(p => new Lorentz(p, _grid.Dt)).ToArray()).ToArray();
            Field[][] e = [_ex, _ey, _ez], d = [_dx, _dy, _dz];
            for (int k = _grid.Front; k <= _grid.Bottom; k++)
            {
                token.ThrowIfCancellationRequested();
                var rows = new List<PolarizationRow>();
                bool hasMedium = false;
                for (int axis = 0; axis < 3; axis++)
                {
                    double z = _grid.Top - k - _grid.TangentialOffset - (axis == 2 ? .5 : 0);
                    for (int line = 0; line < _lines; line++)
                    {
                        NanoMaterial? medium = null;
                        int first = 0;
                        for (int j = 0; j <= _lineSize; j++)
                        {
                            double ix = (_alongY ? 0 : j) - .5 * _periodX + (axis == 0 ? .5 : 0);
                            double iy = (_alongY ? j : line) - .5 * _ny + (axis == 1 ? .5 : 0);
                            var next = j == _lineSize ? null : geometry.Point(ix, iy, z);
                            if (j < _lineSize && next == medium) continue;
                            if (j > first)
                            {
                                hasMedium |= medium.HasValue;
                                int begin = Index(0, line, k) + first;
                                if (medium.HasValue) _dielectric?.Assign(axis, begin, j - first, medium.Value);
                                rows.Add(new(begin, j - first, d[axis], e[axis],
                                    medium is { } m ? poles[(int)m] : []));
                            }
                            first = j;
                            medium = next;
                        }
                    }
                }
                if (hasMedium) result[k] = rows.ToArray();
            }
            return result;
        }
    }
}

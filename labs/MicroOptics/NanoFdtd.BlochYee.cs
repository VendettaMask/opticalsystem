// Contains portions ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Field = System.Runtime.Intrinsics.Vector128<double>;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // Fixed transverse wave vector, including at the ports.
    private sealed partial class BlochYee
    {
        private readonly Grid _grid;
        private readonly FluxMonitor _frontFlux, _backFlux;
        private readonly int _nx, _ny, _row, _plane, _periodX, _parity, _lines, _lineSize;
        private readonly bool _alongY;
        private readonly double _omega;
        private readonly Complex _phaseX, _phaseY;
        private readonly Field[] _ex, _ey, _ez, _hx, _hy, _hz, _dx, _dy, _dz;
        private readonly Field[] _memoryEu, _memoryEw, _memoryHu, _memoryHw;
        private readonly NanoMeepPml[] _pmlE, _pmlH;
        private readonly double[][] _inverse;
        private readonly List<Loss>?[] _losses;
        private readonly List<Coupling>?[] _mixed;
        private readonly record struct Loss(int Axis, int I, double Half);
        private readonly record struct Coupling(int Axis, int I, double Here, double Next);

        private static Complex Phase(double angle) => Complex.FromPolarCoordinates(1, angle);

        private readonly DielectricMonitor? _dielectric;
        private readonly bool _realFields;

        internal BlochYee(NanoUnitCell cell, Grid grid, double nm, bool air, bool s, CancellationToken token,
            bool monitor = false)
        {
            _grid = grid;
            _omega = 2 * Math.PI / nm;
            _periodX = air ? 1 : grid.Nx;
            // A mirror can only fold a field in a single symmetry sector.
            // X-normal electric components and tangential magnetic components
            // change sign under X reflection. Keep both bounding Yee vertices.
            if (grid.PulseWidthNm == 0 && CanFoldX(cell, _periodX))
                _parity = s == (cell.Scene.IncidenceDegrees == 0) ? 1 : -1;
            _nx = _parity == 0 ? _periodX : _periodX / 2 + 1;
            _ny = air ? 1 : grid.Ny;
            _frontFlux = new FluxMonitor(grid.Front, grid.FrontFraction, _nx * _ny);
            _backFlux = new FluxMonitor(grid.Back, grid.BackFraction, _nx * _ny);
            var ray = cell.Scene.Incident;
            _realFields = !cell.ForceComplexFields && ray.X == 0 && ray.Y == 0;
            // A single invariant X site at kx=0 has identical X neighbours.
            // Store Y contiguously and use zero X stride for both curls.
            _alongY = _nx == 1 && ray.X == 0 && (air || cell.UniformX);
            _lines = _alongY ? 1 : _ny;
            _lineSize = _alongY ? _ny : _nx;
            _row = _alongY ? 1 : _nx + 2;
            _plane = _row * (_ny + 2);
            _phaseX = Phase(_omega * ray.X * _nx * grid.Mesh.Dx);
            _phaseY = Phase(_omega * ray.Y * _ny * grid.Mesh.Dy);
            int size = checked(_plane * grid.Nz);
            _ex = new Field[size]; _ey = new Field[size]; _ez = new Field[size];
            _hx = new Field[size]; _hy = new Field[size]; _hz = new Field[size];
            _dx = new Field[size]; _dy = new Field[size]; _dz = new Field[size];
            _inverse = grid.PulseWidthNm != 0 ? [] : [new double[size], new double[size], new double[size]];
            foreach (var values in _inverse) Array.Fill(values, 1d);
            if (monitor) _dielectric = grid.PulseWidthNm != 0 ? new(size, nm) : new(_inverse);
            _losses = new List<Loss>?[grid.Nz];
            _mixed = new List<Coupling>?[grid.Nz];
            if (grid.PulseWidthNm != 0)
                _lorentz = air ? new PolarizationRow[]?[grid.Nz] : BuildLorentz(cell, token);
            else if (!air) SetMaterials(cell, nm, token);

            int depth = grid.Pml;
            int memory = (2 * depth + 2) * _plane;
            _memoryEu = new Field[memory]; _memoryEw = new Field[memory];
            _memoryHu = new Field[memory]; _memoryHw = new Field[memory];
            _pmlE = NanoMeepPml.Layers(grid.Nz, depth, grid.Mesh.Step, grid.Dt, false, cell.Scene.Pml);
            _pmlH = NanoMeepPml.Layers(grid.Nz, depth, grid.Mesh.Step, grid.Dt, true, cell.Scene.Pml);
        }

        private void SetMaterials(NanoUnitCell cell, double nm, CancellationToken token)
        {
            // Use the complex table directly for local checks. Retain the
            // original Lorentz fit for comparison to recorded pulse runs.
            bool precision = cell.Scene.Precision != null;
            var eps = precision
                ? Enum.GetValues<NanoMaterial>().Select(m => NanoOpticalConstants.Permittivity(m, nm)).ToArray()
                : Fits.Select(poles => poles.Aggregate(Complex.One, (sum, pole) =>
                {
                    double u = pole.Resonance / nm;
                    return sum + pole.Strength / new Complex(1 - u * u, -u * pole.Damping);
                })).ToArray();
            // D conductivity is a point property on the staggered D edge.
            // Only the real constitutive tensor uses the subpixel average.
            // Meep medium.D_conductivity = omega * Im(epsilon) / Re(epsilon).
            // Keep the physical frequency even when checking the local n,k table.
            double scale = .5 * _grid.Dt * _omega;
            var loss = eps.Select(z => scale * z.Imaginary / z.Real).ToArray();
            Span<double> fill = stackalloc double[eps.Length];
            var geometry = new NanoYeeGeometry(cell, _grid.Mesh);
            var cross = new double[_ex.Length];
            // As in Meep's anisotropic averaging, evaluate the off-diagonal
            // entries once at the common vertex, a half-step behind each edge.
            for (int axis = cell.Scene.SubpixelInterfaces ? -1 : 0; axis < 3; axis++)
            {
                for (int k = _grid.Front; k <= _grid.Bottom; k++)
                {
                    token.ThrowIfCancellationRequested();
                    double iz = _grid.Top - k - (axis == 2 ? .5 : 0);
                    for (int y = 0; y < _ny; y++)
                        for (int x = 0; x < _nx; x++)
                        {
                            int i = Index(x, y, k);
                            // Centre on a Yee vertex, also when a period has an odd cell count.
                            double ix = x - _periodX / 2 + (axis == 0 ? .5 : 0);
                            double iy = y - _ny / 2 + (axis == 1 ? .5 : 0);
                            double along = geometry.Average(ix, iy, iz, axis, fill, out var xy, out var material,
                                cell.Scene.SubpixelInterfaces);

                            // For isotropic phases the inverse tensor is
                            // I/<eps> + nn^T (<1/eps> - 1/<eps>). Only the
                            // curved sidewall has a non-axial normal.
                            double mean = 1, reciprocal = 1;
                            for (int j = 0; j < eps.Length; j++)
                            {
                                if (fill[j] == 0) continue;
                                mean += fill[j] * (eps[j].Real - 1);
                                reciprocal += fill[j] * (1 / eps[j].Real - 1);
                            }
                            double difference = reciprocal - 1 / mean;
                            if (axis == -1)
                            {
                                cross[i] = xy * difference * .25;
                                continue;
                            }
                            _inverse[axis][i] = 1 / mean + along * difference;
                            if (material is { } medium && loss[(int)medium] > 0)
                                (_losses[k] ??= []).Add(new(axis, i, loss[(int)medium]));
                        }
                }
                if (axis < 0 || axis == 2) continue;
                for (int k = _grid.Front; k <= _grid.Bottom; k++)
                    for (int y = 0; y < _ny; y++)
                        for (int x = 0; x < _nx; x++)
                        {
                            int i = Index(x, y, k);
                            if (_parity != 0 && axis == 0 && x == _nx - 1) continue;
                            int next = axis == 0 ? Index((x + 1) % _nx, y, k) : Index(x, (y + 1) % _ny, k);
                            if (cross[i] != 0 || cross[next] != 0)
                                (_mixed[k] ??= []).Add(new(axis, i, cross[i], cross[next]));
                        }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int Index(int x, int y, int k) => k * _plane + (y + 1) * _row + x + (_alongY ? 0 : 1);

        private static Field Pair(Complex value) => Vector128.Create(value.Real, value.Imaginary);
        private static Complex Value(Field v) => new(v[0], v[1]);
        private static Field Rotate(Field v, Complex phase) => phase == Complex.One ? v : Pair(Value(v) * phase);

        // Only Ez and Hz require both transverse halos in a curl. An
        // off-diagonal update also needs the corner (copy X before Y).
        private void AlongX(Field[] field, int k, bool positive)
        {
            if (_parity != 0)
            {
                int edge = _nx - 1;
                for (int i = Index(0, 0, k), end = i + _ny * _row; i < end; i += _row)
                {
                    if (positive) field[i + edge + 1] = _parity * field[i + edge - 1];
                    else
                    {
                        field[i - 1] = -_parity * field[i];
                        field[i + edge] = -_parity * field[i + edge - 1];
                    }
                }
                return;
            }
            Complex phase = positive ? _phaseX : Complex.Conjugate(_phaseX);
            int src = positive ? 0 : _nx - 1, dest = positive ? _nx : -1;
            for (int y = 0; y < _ny; y++)
                field[Index(dest, y, k)] = Rotate(field[Index(src, y, k)], phase);
        }

        private void AlongY(Field[] field, int k, bool positive)
        {
            Complex phase = positive ? _phaseY : Complex.Conjugate(_phaseY);
            int start = _alongY ? 0 : -1;
            int src = Index(start, positive ? 0 : _ny - 1, k);
            int dest = Index(start, positive ? _ny : -1, k);
            for (int j = 0; j < _row; j++) field[dest + j] = Rotate(field[src + j], phase);
        }

        // Two adjacent complex samples per AVX register. AsSpan checks
        // both sites, including on staggered neighbours and odd-length rows.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ref Vector256<double> Two(Field[] field, int i) =>
            ref MemoryMarshal.Cast<Field, Vector256<double>>(field.AsSpan(i, 2))[0];

        // Only the air region can use the fused PML field update.
        private bool Vacuum(int k) => _lorentz != null ? _lorentz[k] == null : k < _grid.Front || k > _grid.Bottom;

        // The same oriented curl advances H(n+1/2) from E(n), then D(n+1)
        // from H(n+1/2). Reversing the offset also reverses the curl sign.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Curl(int k, bool magnetic)
        {
            int step = magnetic ? 1 : -1, row = _row * step;
            // fields::use_bloch(vec) selects Periodic on every lattice
            // direction, including Z with phase 1 outside the two PMLs.
            int last = _grid.Nz - 2;
            int plane = _plane * (magnetic ? (k == last ? -last : 1) : (k == 0 ? last : -1));
            var x = magnetic ? _ex : _hx;
            var y = magnetic ? _ey : _hy;
            var z = magnetic ? _ez : _hz;
            var u = magnetic ? _hx : Vacuum(k) ? _ex : _dx;
            var v = magnetic ? _hy : Vacuum(k) ? _ey : _dy;
            var w = magnetic ? _hz : Vacuum(k) ? _ez : _dz;
            var fu = magnetic ? _memoryHu : _memoryEu;
            var fw = magnetic ? _memoryHw : _memoryEw;
            double ax = _grid.Dt / _grid.Mesh.Dx, ay = _grid.Dt / _grid.Mesh.Dy, az = _grid.Dt / _grid.Mesh.Step;
            AlongY(x, k, magnetic);
            if (_alongY) step = 0;
            else
            {
                AlongX(y, k, magnetic);
                AlongX(z, k, magnetic);
            }
            AlongY(z, k, magnetic);
            var layer = magnetic ? _pmlH[k] : _pmlE[k];
            int shift = k <= _grid.Pml ? 0 : (_grid.Nz - 2 * _grid.Pml - 2) * _plane;
            for (int j = 0; j < _lines; j++)
            {
                int i = Index(0, j, k), end = i + _lineSize;
                if (Vector256.IsHardwareAccelerated)
                    for (; i + 1 < end; i += 2)
                    {
                        var zy = az * (Two(y, i + plane) - Two(y, i));
                        var zx = az * (Two(x, i + plane) - Two(x, i));
                        var du = zy - ay * (Two(z, i + row) - Two(z, i));
                        var dv = ax * (Two(z, i + step) - Two(z, i)) - zx;
                        var dw = ay * (Two(x, i + row) - Two(x, i)) - ax * (Two(y, i + step) - Two(y, i));
                        if (layer.Active)
                        {
                            layer.Update(ref Two(u, i), ref Two(v, i), ref Two(w, i),
                                ref Two(fu, i - shift), ref Two(fw, i - shift), du, dv, dw);
                            continue;
                        }
                        Two(u, i) += du;
                        Two(v, i) += dv;
                        Two(w, i) += dw;
                    }
                for (; i < end; i++)
                {
                    var zy = az * (y[i + plane] - y[i]);
                    var zx = az * (x[i + plane] - x[i]);
                    var du = zy - ay * (z[i + row] - z[i]);
                    var dv = ax * (z[i + step] - z[i]) - zx;
                    var dw = ay * (x[i + row] - x[i]) - ax * (y[i + step] - y[i]);
                    if (layer.Active)
                    {
                        layer.Update(ref u[i], ref v[i], ref w[i],
                            ref fu[i - shift], ref fw[i - shift], du, dv, dw);
                        continue;
                    }
                    u[i] += du;
                    v[i] += dv;
                    w[i] += dw;
                }
            }
        }

        private void AdvanceD(int k)
        {
            // (1 + sigma dt/2) D_new = (1 - sigma dt/2) D_old + dt curl H.
            if (_losses[k] is not { } losses)
            {
                Curl(k, false);
                return;
            }
            foreach (var site in losses)
                (site.Axis == 0 ? _dx : site.Axis == 1 ? _dy : _dz)[site.I] *= 1 - site.Half;
            Curl(k, false);
            foreach (var site in losses)
                (site.Axis == 0 ? _dx : site.Axis == 1 ? _dy : _dz)[site.I] *= 1 / (1 + site.Half);
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Electric(int k)
        {
            if (_lorentz != null)
            {
                foreach (var row in _lorentz[k]!) row.Update();
                return;
            }
            // The staggered D components share a time level before mixing.
            var ix = _inverse[0]; var iy = _inverse[1]; var iz = _inverse[2];
            for (int j = 0; j < _lines; j++)
                for (int i = Index(0, j, k), end = i + _lineSize; i < end; i++)
                {
                    _ex[i] = ix[i] * _dx[i];
                    _ey[i] = iy[i] * _dy[i];
                    _ez[i] = iz[i] * _dz[i];
                }
            if (_mixed[k] is not { } mixed) return;
            AlongX(_dx, k, false);
            AlongY(_dx, k, true);
            AlongX(_dy, k, true);
            AlongY(_dy, k, false);
            foreach (var term in mixed)
            {
                int i = term.I, a = term.Axis == 0 ? 1 : _row, b = term.Axis == 0 ? _row : 1;
                var src = term.Axis == 0 ? _dy : _dx;
                var dest = term.Axis == 0 ? _ex : _ey;
                dest[i] += term.Here * (src[i] + src[i - b]) + term.Next * (src[i + a] + src[i + a - b]);
            }
        }
    }
}

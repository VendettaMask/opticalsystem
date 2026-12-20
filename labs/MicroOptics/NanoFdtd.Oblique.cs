using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // In retarded time u = ct - sx*x - sy*y every frequency is periodic in XY.
    // For s=(sx,sy,0) the curls in that frame are
    //   d(E + s × H + P)/du = curl H,   d(H - s × E)/du = -curl E.
    // Keep the spatial Yee grid. The time derivatives now couple E to H, so
    // advance both at equal times, including the Lorentz and z-PML states.
    private sealed class Oblique
    {
        private readonly NanoFdtd _g;
        private readonly double _cos, _sin;
        private readonly Coupling[] _coupling;
        private readonly double _dxRate, _dyRate;
        private readonly Vector128<double>[] _rhs, _start, _other;
        private readonly double[] _weights;
        private readonly double[] _exterior, _inPlane;
        private readonly double[][] _base, _stage, _rate;
        private readonly double[] _sigmaE, _sigmaH, _inverseStretchE, _inverseStretchH;
        private readonly List<Dispersion> _dispersion = [];
        internal (double[] X, double[] Y)? LongitudinalWeights { private get; set; }

        internal static double TimeStep(NanoDirection ray, double x, double y, double z)
        {
            // RK4 stability interval on the imaginary axis is ±sqrt(8).
            // The fourth-order exterior stencil increases the transverse
            // curl bound by at most 7/6 (2.4 * 7/6 < sqrt(8)). The inverse
            // time matrix is bounded by
            // 1/(1-|s|). With no transverse derivatives the axial wave speed
            // only grows as 1/cos(theta). Include the fastest fitted poles.
            double cos2 = ray.Normal * ray.Normal;
            double gap = cos2 / (1 + Math.Sqrt(ray.X * ray.X + ray.Y * ray.Y));
            double w2 = Fits.SelectMany(f => f).Max(p => Math.Pow(2 * Math.PI / p.Resonance, 2));
            double strength = Fits.Max(f => f.Sum(p => p.Strength * Math.Pow(2 * Math.PI / p.Resonance, 2)));
            double bound = x == 0 && y == 0
                ? (4 * z * z + strength) / cos2
                : 4 * (x * x + y * y + z * z) / (gap * gap) + 2 * strength / gap;
            return Math.Min(8, 2.4 / Math.Sqrt(bound + w2));
        }

        internal Oblique(NanoFdtd g, Grid grid, NanoScene scene, double highestZ)
        {
            _g = g;
            (_sin, _cos) = double.SinCosPi(scene.AzimuthDegrees / 180);
            // Retain the same near-field discretization on both sides of
            // the interfaces. Blend across the air buffer to avoid a sharp
            // jump in numerical impedance outside a patterned layer.
            int padding = grid.Back - grid.Bottom;
            int top = grid.Top - (int)Math.Ceiling(highestZ / g._dz);
            _exterior = new double[g._nz];
            if (grid.Nx * grid.Ny > 1)
                for (int k = 0; k < g._nz; k++)
                {
                    double gap = Math.Max(top - 1 - k, k - grid.Bottom);
                    double t = Math.Clamp(gap / padding, 0, 1);
                    _exterior[k] = t * t * (3 - 2 * t);
                }
            bool subpixel2D = scene.SubpixelInterfaces && grid.Nx > 1 && grid.Ny > 1;
            _inPlane = _exterior;
            if (subpixel2D && g._plane > 1)
            {
                // An unpatterned substrate still carries the diffracted
                // harmonics. Recover the transverse curl gradually in its
                // interior over one shortest free-space wavelength, a
                // physical distance independent of the mesh and air margin.
                // Keep the compact stencil where a voxel meets an interface.
                _inPlane = (double[])_exterior.Clone();
                double start = Math.Max(0, scene.Structures.Max(o => o.Height / 2 - o.Z));
                for (int k = grid.Top + 1; k < grid.Bottom; k++)
                {
                    double depth = (k - grid.Top) * g._dz;
                    double gap = Math.Min(depth - start, scene.Thickness - depth);
                    if (gap < .5 * g._dz) continue;
                    double t = Math.Min(1, gap / NanoSpectrumSolver.FirstNm);
                    _inPlane[k] = t * t * (3 - 2 * t);
                }
            }
            // A two-site average attenuates each lateral harmonic G by
            // cos(G*h/2). For subpixel 2D cells integrate the cubic interpolant
            // of the time derivative across the Yee interval instead:
            // [-1,13,13,-1]/24. Its response matches sinc(G*h/2) through
            // quadratic order. Blend to point interpolation in exterior air.
            // Discretize the moving-frame equations directly in that case;
            // the carrier factors belong only to the delayed two-site rule.
            // The specimen and air reference must use the same convention.
            double Translation(double air) => subpixel2D ? (2 + air) / 3 : air;
            static double Sinc(double p) => p == 0 ? 1 : Math.Sin(p) / p;
            double px = subpixel2D || grid.Nx == 1 ? 0 : Math.PI * g._incident.X * g._dx / PulseWavelength;
            double py = subpixel2D || grid.Ny == 1 ? 0 : Math.PI * g._incident.Y * g._dy / PulseWavelength;
            _dxRate = Math.Cos(px) / g._dx;
            _dyRate = Math.Cos(py) / g._dy;
            double lo = g._incident.Normal * g._incident.Normal;
            double hi = 1 - (g._nx == 1 ? g._incident.X * g._incident.X : 0)
                - (g._ny == 1 ? g._incident.Y * g._incident.Y : 0);
            _weights = Relaxation(lo, Math.Max(lo, hi));
            _coupling = _exterior.Select(mix => new Coupling(
                new Axis(g._incident.Y, Sinc(py), Translation(mix), g._ny),
                new Axis(-g._incident.X, Sinc(px), Translation(mix), g._nx))).ToArray();
            _rhs = new Vector128<double>[g._plane];
            _start = new Vector128<double>[g._plane];
            _other = new Vector128<double>[g._plane];
            _base = [g._ex, g._ey, g._ez, g._hx, g._hy, g._hz, g._psiEx, g._psiEy, g._psiHx, g._psiHy];
            _stage = _base.Select(f => new double[f.Length]).ToArray();
            _rate = _base.Take(6).Select(f => new double[f.Length]).ToArray();
            // Complex coordinate stretch s = kappa + sigma/(i*omega).
            // Conductivity alone attenuates propagating waves, but merely
            // changes phase for evanescent waves. At a Rayleigh cutoff that
            // lets the far termination feed back into the propagating orders.
            // Grade kappa more slowly at the entrance than the cubic sigma.
            // The added optical depth stays fixed when dz is refined.
            bool stretch = grid.Orders.Count > 1;
            double InverseStretch(double z)
            {
                if (!stretch) return 1;
                double u = Math.Max(0, 1 - Math.Min(z, g._nz - 1 - z) / grid.Pml);
                return 1 / (1 + StretchLength / g._dz * u * u * u * u);
            }
            double Rate(double decay) => -Math.Log(decay) * (stretch ? 2 : 1) / g._dt;
            _sigmaE = g._decayE.Select(Rate).ToArray();
            _sigmaH = g._decayH.Select(Rate).ToArray();
            _inverseStretchE = Enumerable.Range(0, g._nz).Select(k => InverseStretch(k)).ToArray();
            _inverseStretchH = Enumerable.Range(0, g._nz).Select(k => InverseStretch(k + .5)).ToArray();
        }

        // The derivative and the retarded-time translation must have the
        // same accuracy. Linear Yee averaging alone multiplies s by cos(Gh/2)
        // even in the fourth-order air buffer, shifting a grazing channel.
        // The outer stencil [-1,9,9,-1]/16 has error O((Gh)^4).
        private readonly struct Axis(double slope, double sinc, double mix, int count)
        {
            public readonly double Angle = slope * (sinc + mix * (1 - sinc));
            public readonly double Far = count == 1 ? 0 : -slope * mix / 16;
            public double Near => .5 * Angle - Far;
            public double HalfSquare => count == 1 ? 0 : .5 * Angle * Angle;
            public double Weight1 => Near * Near + 2 * Near * Far;
            public double Weight2 => 2 * Near * Far;
            public double Weight3 => Far * Far;
        }

        private readonly struct Coupling(Axis y, Axis x)
        {
            public readonly Axis Y = y, X = x;
            public readonly double Inverse = 1 / (1 - y.Angle * y.Angle - x.Angle * x.Angle);
            public readonly double Scale = 1 / (1 - y.Angle * y.Angle - x.Angle * x.Angle + y.HalfSquare + x.HalfSquare);
        }

        private sealed class Dispersion(Pole pole, int component, int[] sites)
        {
            private readonly double _omega = 2 * Math.PI / pole.Resonance;
            private readonly double[] _p = new double[sites.Length], _j = new double[sites.Length];
            private readonly double[] _pStage = new double[sites.Length], _jStage = new double[sites.Length];

            // J is dP/du divided by the resonance frequency.
            internal void Update(double[][] input, double[][] rate, double dt, bool first, bool last)
            {
                var e = input[component];
                var curl = rate[component];
                var p = first ? _p : _pStage;
                var j = first ? _j : _jStage;
                var nextP = last ? _p : _pStage;
                var nextJ = last ? _j : _jStage;
                for (int l = 0; l < sites.Length; l++)
                {
                    int i = sites[l];
                    double current = j[l], force = pole.Strength * e[i] - p[l] - pole.Damping * current;
                    curl[i] -= _omega * current;
                    nextP[l] = _p[l] + dt * _omega * current;
                    nextJ[l] = _j[l] + dt * _omega * force;
                }
            }
        }

        internal void AddPole(Pole pole, double[] field, int[] sites) =>
            _dispersion.Add(new(pole, Array.IndexOf(_base, field), sites));

        internal void Advance(bool sPolarized, double pulse)
        {
            // For this linear autonomous system the RK4 polynomial can be
            // evaluated in nested form with a single intermediate state.
            for (int stage = 4; stage > 0; stage--)
            {
                var input = stage == 4 ? _base : _stage;
                var output = stage == 1 ? _base : _stage;
                double dt = _g._dt / stage;
                Curl(input, output, dt);
                foreach (var d in _dispersion) d.Update(input, _rate, dt, stage == 4, stage == 1);
                _g._interfaces.Update(input, _rate, dt, stage == 4, stage == 1, false);
                Integrate(output, dt);
            }
            if (pulse == 0) return;
            // A spatially uniform electric sheet in u. Apply the same inverse
            // time matrix as for the curls, including the induced Hz increment.
            double x = pulse * (sPolarized ? -_sin : _cos);
            double y = pulse * (sPolarized ? _cos : _sin);
            var source = _coupling[_g._source];
            double hz = -(source.Y.Angle * x + source.X.Angle * y) * source.Inverse;
            for (int i = _g._source * _g._plane; i < (_g._source + 1) * _g._plane; i++)
            {
                _g._ex[i] += x - source.Y.Angle * hz;
                _g._ey[i] += y - source.X.Angle * hz;
                _g._hz[i] += hz;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Curl(double[][] f, double[][] output, double dt)
        {
            var g = _g;
            var ex = f[0]; var ey = f[1]; var ez = f[2];
            var hx = f[3]; var hy = f[4]; var hz = f[5];
            var rx = _rate[0]; var ry = _rate[1]; var rz = _rate[2];
            var bx = _rate[3]; var by = _rate[4]; var bz = _rate[5];
            double z = 1 / g._dz;
            int plane = g._plane;
            for (int k = 0; k < g._nz - 1; k++)
            {
                // In smooth exterior air the second-order transverse curl
                // can open a spurious power channel right at grazing. Use
                // the fourth-order staggered derivative (27,-1)/24 there.
                // Keep the forward and backward stencils negative adjoints
                // at each k, including the periodic seam and absorbing layer.
                double mix = _exterior[k];
                double x = _dxRate + mix * (1.125 / g._dx - _dxRate);
                double y = _dyRate + mix * (1.125 / g._dy - _dyRate);
                double farX = mix / (24 * g._dx), farY = mix / (24 * g._dy);
                double transverse = _inPlane[k];
                double tx = transverse / (24 * g._dx), ty = transverse / (24 * g._dy);
                double cx = x + 3 * (tx - farX), cy = y + 3 * (ty - farY);
                double se = _sigmaE[k], sh = _sigmaH[k];
                for (int j = 0, i = k * plane; j < plane; j++, i++)
                {
                    int px = i + g._xp[j], py = i + g._yp[j];
                    int mx = i + g._xm[j], my = i + g._ym[j];
                    double zy = z * (ey[i + plane] - ey[i]), zx = z * (ex[i + plane] - ex[i]);
                    if (sh != 0)
                    {
                        zy = (zy + f[8][i]) * _inverseStretchH[k];
                        zx = (zx + f[9][i]) * _inverseStretchH[k];
                        output[8][i] = g._psiHx[i] - dt * sh * zy;
                        output[9][i] = g._psiHy[i] - dt * sh * zx;
                    }
                    // Ez is tangential to the sidewalls of the extruded
                    // material regions. Correct its transverse derivatives
                    // only in smooth neighbourhoods, and use the negative
                    // transpose on H. The in-plane components can jump
                    // across these walls, so they use a separate stencil.
                    if (mix == 0 && LongitudinalWeights is { } w)
                    {
                        int ppx = px + g._xp[j + g._xp[j]], ppy = py + g._yp[j + g._yp[j]];
                        int mmx = mx + g._xm[j + g._xm[j]], mmy = my + g._ym[j + g._ym[j]];
                        bx[i] = zy - y * Forward(ez, w.Y, my, i, py, ppy);
                        by[i] = x * Forward(ez, w.X, mx, i, px, ppx) - zx;
                        rz[i] = x * Backward(hy, w.X, mmx, mx, i, px) - y * Backward(hx, w.Y, mmy, my, i, py);
                    }
                    else
                    {
                        bx[i] = zy - y * (ez[py] - ez[i]);
                        by[i] = x * (ez[px] - ez[i]) - zx;
                        rz[i] = x * (hy[i] - hy[mx]) - y * (hx[i] - hx[my]);
                    }
                    rx[i] = ry[i] = bz[i] = 0;
                    if (transverse > 0)
                    {
                        if (g._nx > 1)
                        {
                            int pp = px + g._xp[j + g._xp[j]], mm = mx + g._xm[j + g._xm[j]];
                            by[i] -= farX * (ez[pp] - ez[mx]);
                            rz[i] -= farX * (hy[px] - hy[mm]);
                            if (k != 0)
                            {
                                ry[i] = tx * (hz[px] - hz[mm]);
                                bz[i] = tx * (ey[pp] - ey[mx]);
                            }
                        }
                        if (g._ny > 1)
                        {
                            int pp = py + g._yp[j + g._yp[j]], mm = my + g._ym[j + g._ym[j]];
                            bx[i] += farY * (ez[pp] - ez[my]);
                            rz[i] += farY * (hx[py] - hx[mm]);
                            if (k != 0)
                            {
                                rx[i] = -ty * (hz[py] - hz[mm]);
                                bz[i] -= ty * (ex[pp] - ex[my]);
                            }
                        }
                    }
                    if (k == 0) continue;
                    zy = z * (hy[i] - hy[i - plane]); zx = z * (hx[i] - hx[i - plane]);
                    if (se != 0)
                    {
                        zy = (zy + f[6][i]) * _inverseStretchE[k];
                        zx = (zx + f[7][i]) * _inverseStretchE[k];
                        output[6][i] = g._psiEx[i] - dt * se * zy;
                        output[7][i] = g._psiEy[i] - dt * se * zx;
                    }
                    rx[i] += cy * (hz[i] - hz[my]) - zy;
                    ry[i] += zx - cx * (hz[i] - hz[mx]);
                    bz[i] += cy * (ex[py] - ex[i]) - cx * (ey[px] - ey[i]);
                }
            }
        }

        // Eliminate the transverse rates first, then solve for (Hz', Ez') at
        // their own Yee sites. For example Ex' = rx - a Ay Hz', where Ay is
        // the average from Hz to Ex. The reverse map is its periodic transpose.
        // Averaging the *inverse* at the four corners would replace Ay^T Ay
        // with I and change the dispersion of every nonuniform harmonic.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Integrate(double[][] output, double dt)
        {
            var g = _g;
            var rx = _rate[0]; var ry = _rate[1]; var rz = _rate[2];
            var bx = _rate[3]; var by = _rate[4]; var bz = _rate[5];
            var ex = output[0]; var ey = output[1]; var ez = output[2];
            var hx = output[3]; var hy = output[4]; var hz = output[5];
            int n = g._plane;
            for (int k = 0; k < g._nz - 1; k++)
            {
                ref readonly var c = ref _coupling[k];
                double a = c.Y.Near, b = c.X.Near;
                for (int j = 0, i = k * n; j < n; j++, i++)
                {
                    double h = bz[i] - a * (rx[i] + rx[i + g._yp[j]]) - b * (ry[i] + ry[i + g._xp[j]]);
                    double e = rz[i] + a * (bx[i] + bx[i + g._ym[j]]) + b * (by[i] + by[i + g._xm[j]]);
                    if (c.Y.Far != 0)
                    {
                        int p = j + g._yp[j], m = j + g._ym[j];
                        h -= c.Y.Far * (rx[i + g._ym[j]] + rx[i + g._yp[j] + g._yp[p]]);
                        e += c.Y.Far * (bx[i + g._yp[j]] + bx[i + g._ym[j] + g._ym[m]]);
                    }
                    if (c.X.Far != 0)
                    {
                        int p = j + g._xp[j], m = j + g._xm[j];
                        h -= c.X.Far * (ry[i + g._xm[j]] + ry[i + g._xp[j] + g._xp[p]]);
                        e += c.X.Far * (by[i + g._xp[j]] + by[i + g._xm[j] + g._xm[m]]);
                    }
                    _rhs[j] = Vector128.Create(h, e) * dt;
                    _start[j] = _rhs[j] * c.Inverse;
                }
                var z = SolveNormalRates(in c);
                for (int j = 0, i = k * n; j < n; j++, i++)
                {
                    double h = z[j][0], e = z[j][1];
                    ex[i] = g._ex[i] + dt * rx[i] - a * (h + z[j + g._ym[j]][0]);
                    ey[i] = g._ey[i] + dt * ry[i] - b * (h + z[j + g._xm[j]][0]);
                    hx[i] = g._hx[i] + dt * bx[i] + a * (e + z[j + g._yp[j]][1]);
                    hy[i] = g._hy[i] + dt * by[i] + b * (e + z[j + g._xp[j]][1]);
                    if (c.Y.Far != 0)
                    {
                        int p = j + g._yp[j], m = j + g._ym[j];
                        ex[i] -= c.Y.Far * (z[p][0] + z[m + g._ym[m]][0]);
                        hx[i] += c.Y.Far * (z[m][1] + z[p + g._yp[p]][1]);
                    }
                    if (c.X.Far != 0)
                    {
                        int p = j + g._xp[j], m = j + g._xm[j];
                        ey[i] -= c.X.Far * (z[p][0] + z[m + g._xm[m]][0]);
                        hy[i] += c.X.Far * (z[m][1] + z[p + g._xp[p]][1]);
                    }
                    hz[i] = g._hz[i] + h;
                    ez[i] = g._ez[i] + e;
                }
            }
        }

        // C^T C minus half the squared angle, so that the relaxation
        // polynomial uses the centre of the spectrum for either stencil.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<double> Apply(Vector128<double>[] z, int j, Axis c, int[] plus, int[] minus)
        {
            int p = j + plus[j], m = j + minus[j];
            var v = (z[p] + z[m]) * c.Weight1;
            if (c.Far == 0) return v;
            p += plus[p]; m += minus[m];
            v += (z[p] + z[m]) * c.Weight2;
            v += (z[p + plus[p]] + z[m + minus[m]]) * c.Weight3;
            return v + z[j] * (2 * (c.Near * c.Near + c.Far * c.Far) - c.HalfSquare);
        }

        // S = I - a² Ay^T Ay - b² Ax^T Ax. Its eigenvalues lie in [lo,hi].
        // A constant right-hand side is solved exactly by the starting value.
        // Chebyshev semi-iteration bounds the remaining relative residual by
        // 2 (hi/lo - 1) q^m. Use a fixed polynomial for both polarizations,
        // independent of the fields, so the RK stages stay linear and symmetric.
        private static double[] Relaxation(double lo, double hi)
        {
            double ratio = (hi - lo) / (hi + lo);
            double q = (Math.Sqrt(hi) - Math.Sqrt(lo)) / (Math.Sqrt(hi) + Math.Sqrt(lo));
            double bound = 2 * (hi - lo) / lo;
            var weights = new List<double>();
            double omega = 1;
            while (bound > 1e-7)
            {
                weights.Add(omega);
                omega = 1 / (1 - (weights.Count == 1 ? .5 : .25) * ratio * ratio * omega);
                bound *= q;
            }
            return weights.ToArray();
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private Vector128<double>[] SolveNormalRates(in Coupling c)
        {
            var current = _start;
            var previous = _other;
            var g = _g;
            foreach (double weight in _weights)
            {
                for (int j = 0; j < current.Length; j++)
                {
                    var sum = _rhs[j];
                    if (c.X.HalfSquare != 0) sum += Apply(current, j, c.X, g._xp, g._xm);
                    if (c.Y.HalfSquare != 0) sum += Apply(current, j, c.Y, g._yp, g._ym);
                    var next = sum * c.Scale;
                    previous[j] = weight == 1 ? next : next + (next - previous[j]) * (weight - 1);
                }
                (current, previous) = (previous, current);
            }
            return current;
        }
    }
}

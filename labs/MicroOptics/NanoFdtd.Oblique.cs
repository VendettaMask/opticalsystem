using System.Runtime.CompilerServices;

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
        private readonly double _cos, _sin, _a, _b, _inv;
        private readonly double[][] _base, _stage, _rate;
        private readonly double[] _sigmaE, _sigmaH;
        private readonly List<Dispersion> _dispersion = [];

        internal static double TimeStep(NanoDirection ray, double x, double y, double z)
        {
            // RK4 stability interval on the imaginary axis is ±sqrt(8).
            // Bound the curl by 2|h^-1| and the inverse time matrix by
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

        internal Oblique(NanoFdtd g, double azimuth)
        {
            _g = g;
            (_sin, _cos) = Math.SinCos(azimuth * Math.PI / 180);
            _a = g._incident.Y;
            _b = -g._incident.X;
            _inv = 1 / (g._incident.Normal * g._incident.Normal);
            _base = [g._ex, g._ey, g._ez, g._hx, g._hy, g._hz, g._psiEx, g._psiEy, g._psiHx, g._psiHy];
            _stage = _base.Select(f => new double[f.Length]).ToArray();
            _rate = _base.Take(6).Select(f => new double[f.Length]).ToArray();
            _sigmaE = g._decayE.Select(v => -Math.Log(v) / g._dt).ToArray();
            _sigmaH = g._decayH.Select(v => -Math.Log(v) / g._dt).ToArray();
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
                Integrate(output, dt);
            }
            if (pulse == 0) return;
            // A spatially uniform electric sheet in u. Apply the same inverse
            // time matrix as for the curls, including the induced Hz increment.
            double x = pulse * (sPolarized ? -_sin : _cos);
            double y = pulse * (sPolarized ? _cos : _sin);
            double hz = -(_a * x + _b * y) * _inv;
            for (int i = _g._source * _g._plane; i < (_g._source + 1) * _g._plane; i++)
            {
                _g._ex[i] += x - _a * hz;
                _g._ey[i] += y - _b * hz;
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
            double x = 1 / g._dx, y = 1 / g._dy, z = 1 / g._dz;
            int plane = g._plane;
            for (int k = 0; k < g._nz - 1; k++)
            {
                double se = _sigmaE[k], sh = _sigmaH[k];
                for (int j = 0, i = k * plane; j < plane; j++, i++)
                {
                    int px = i + g._xp[j], py = i + g._yp[j];
                    int mx = i + g._xm[j], my = i + g._ym[j];
                    double zy = z * (ey[i + plane] - ey[i]), zx = z * (ex[i + plane] - ex[i]);
                    if (sh != 0)
                    {
                        zy += f[8][i]; zx += f[9][i];
                        output[8][i] = g._psiHx[i] - dt * sh * zy;
                        output[9][i] = g._psiHy[i] - dt * sh * zx;
                    }
                    bx[i] = zy - y * (ez[py] - ez[i]);
                    by[i] = x * (ez[px] - ez[i]) - zx;
                    rz[i] = x * (hy[i] - hy[mx]) - y * (hx[i] - hx[my]);
                    if (k == 0) continue;
                    zy = z * (hy[i] - hy[i - plane]); zx = z * (hx[i] - hx[i - plane]);
                    if (se != 0)
                    {
                        zy += f[6][i]; zx += f[7][i];
                        output[6][i] = g._psiEx[i] - dt * se * zy;
                        output[7][i] = g._psiEy[i] - dt * se * zx;
                    }
                    rx[i] = y * (hz[i] - hz[my]) - zy;
                    ry[i] = zx - x * (hz[i] - hz[mx]);
                    bz[i] = y * (ex[py] - ex[i]) - x * (ey[px] - ey[i]);
                }
            }
        }

        // Two symmetric blocks (Ex,Ey,Hz) and (Hx,Hy,Ez), with coupling
        // vectors (a,b) and (-a,-b). Interpolate off-diagonal inverse entries
        // in adjoint pairs between Yee edges. The diagonal is local. This is
        // the average of the four corner-aligned positive inverse matrices.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Integrate(double[][] output, double dt)
        {
            var g = _g;
            var rx = _rate[0]; var ry = _rate[1]; var rz = _rate[2];
            var bx = _rate[3]; var by = _rate[4]; var bz = _rate[5];
            var ex = output[0]; var ey = output[1]; var ez = output[2];
            var hx = output[3]; var hy = output[4]; var hz = output[5];
            double c = dt * _inv, ax = .5 * c * _a, ay = .5 * c * _b;
            double xx = dt + c * _a * _a, yy = dt + c * _b * _b, xy = .25 * c * _a * _b;
            for (int k = 0; k < g._nz - 1; k++)
                for (int j = 0, i = k * g._plane; j < g._plane; j++, i++)
                {
                    int px = i + g._xp[j], py = i + g._yp[j];
                    int mx = i + g._xm[j], my = i + g._ym[j];
                    int rightDown = px + g._ym[j], leftUp = mx + g._yp[j];
                    ex[i] = g._ex[i] + xx * rx[i] - ax * (bz[i] + bz[my])
                        + xy * (ry[i] + ry[px] + ry[my] + ry[rightDown]);
                    ey[i] = g._ey[i] + yy * ry[i] - ay * (bz[i] + bz[mx])
                        + xy * (rx[i] + rx[mx] + rx[py] + rx[leftUp]);
                    hz[i] = g._hz[i] + c * bz[i] - ax * (rx[i] + rx[py]) - ay * (ry[i] + ry[px]);
                    hx[i] = g._hx[i] + xx * bx[i] + ax * (rz[i] + rz[py])
                        + xy * (by[i] + by[mx] + by[py] + by[leftUp]);
                    hy[i] = g._hy[i] + yy * by[i] + ay * (rz[i] + rz[px])
                        + xy * (bx[i] + bx[px] + bx[my] + bx[rightDown]);
                    ez[i] = g._ez[i] + c * rz[i] + ax * (bx[i] + bx[my]) + ay * (by[i] + by[mx]);
                }
        }
    }
}

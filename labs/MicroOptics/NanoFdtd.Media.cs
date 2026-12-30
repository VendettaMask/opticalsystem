// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    private sealed partial class FiniteYee
    {
        private NanoMeepMedium?[]? _media;
        private readonly double[]?[] _cnd = new double[6][], _fcnd = new double[6][];
        private readonly MaterialRow[][] _rows = new MaterialRow[6][];
        private readonly List<Polarization>[] _responses = [[], []];
        private NanoMeepRandom? _random;
        private readonly record struct MaterialRow(int I, double U, double B0, double B1, double C0, double C1,
            double Chi2 = 0, double Chi3 = 0)
        {
            public double Product(double g, double[] b, double[] c, int s, int sb, int sc) =>
                g * U + .25 * ((b[I]+b[I-sb])*B0 + (b[I+s]+b[I+s-sb])*B1)
                      + .25 * ((c[I]+c[I-sc])*C0 + (c[I+s]+c[I+s-sc])*C1);
        }

        private int Stride(int a) => a == 0 ? 1 : a == 1 ? _row : _plane;
        private static int Orientation(int a, bool magnetic) => (a == 2) != magnetic ? -1 : 1;

        // anisotropic_averaging.cpp::set_chi1inv, add_susceptibility.
        // The off-diagonal entries sit at a common vertex (E) or centre (H).
        // The array runs downwards in z. Reverse both the tensor basis and
        // the order of its two samples along a z edge.
        private void InitializeMedia(NanoFiniteDomain domain, NanoYeeGeometry geometry, NanoFinitePlan plan, bool average,
            CancellationToken token)
        {
            _media = new NanoMeepMedium?[Fits.Length];
            foreach (var m in domain.Media!) _media[(int)m.Material] = m;
            if (domain.Media.Sum(m => m.Electric.Count(p => p.Noise > 0)) > 1 ||
                domain.Media.Sum(m => m.Magnetic.Count(p => p.Noise > 0)) > 1)
                throw new InvalidDataException("电、磁响应各支持一个带噪声的极点。");
            _random = new(domain.RandomSeed ?? unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            int length = _field[0].Length;
            double dt = _grid.Dt / 1000;
            var vertices = new byte[length];
            var sample = _media.Select(m => m?.Grid?.Sampler()).Append(null).ToArray();
            var weights = sample.Any(f => f != null) ? new[] { new double[length], new double[length],
                new double[length], new double[length] } : null;
            double[][]? averaged = average ? Enumerable.Range(0,6).Select(a =>
                a < 3 ? Enumerable.Repeat(1d,length).ToArray() : new double[length]).ToArray() : null;
            _dielectric.SetMedia(_media, vertices, _plane, weights, averaged);
            long stateSize = 0;
            for (int group = 0; group <= 3; group += 3)
            {
                bool magnetic = group == 3;
                var inverse = _media.Select(m => (m == null ? NanoTensor.Isotropic(1) :
                    magnetic ? m.Mu : m.Epsilon).Invert()).Append(NanoTensor.Isotropic(1)).ToArray();
                var tensors = _media.Select(m => m == null ? NanoTensor.Isotropic(1) :
                    magnetic ? m.Mu : m.Epsilon).ToArray();
                var faceInv = average ? new NanoTensor[length] : null;
                var poles = domain.Media.SelectMany(m => (magnetic ? m.Magnetic : m.Electric)
                    .Select(p => (Id: (int)m.Material, Pole: p, High: false))
                    .Concat((magnetic ? [] : m.Grid?.Electric ?? []).Select(p => (Id: (int)m.Material, Pole: p, High: true))))
                    .Reverse().ToArray();
                var atoms = domain.Media.Where(m => (magnetic ? m.MagneticAtom : m.ElectricAtom) != null)
                    .ToDictionary(m => (int)m.Material, _ => new List<int>[] { [], [], [] });
                double half = magnetic ? .5 : 0;
                int Mat(double x, double y, double z) =>
                    geometry.Point(x - plan.Nx/2, y - plan.Ny/2, plan.Nz/2 - z) is { } id ? (int)id : Fits.Length;
                var off = magnetic ? new byte[length] : vertices;
                for (int z = 0; z <= plan.Nz; z++)
                for (int y = 0; y <= plan.Ny; y++)
                for (int x = 0; x <= plan.Nx; x++)
                {
                    if (x == 0) token.ThrowIfCancellationRequested();
                    int key = Mat(x+half, y+half, z+half);
                    off[Index(x,y,z)] = (byte)key;
                    if (faceInv != null)
                    {
                        int i = Index(x,y,z);
                        var inv = geometry.EffectiveInverse(x+half-plan.Nx/2,y+half-plan.Ny/2,plan.Nz/2-z-half,tensors);
                        faceInv[i] = inv;
                        if (!magnetic)
                        {
                            averaged![3][i] = inv.XY;
                            averaged[4][i] = inv.XZ;
                            averaged[5][i] = inv.YZ;
                        }
                    }
                    if (!magnetic && sample[key] is { } evaluate)
                        weights![3][Index(x,y,z)] = evaluate(geometry.BlockCoordinates(x-plan.Nx/2, y-plan.Ny/2, plan.Nz/2-z));
                }
                for (int a = 0; a < 3; a++)
                {
                    int axis = group+a, b = (a+1)%3, c = (a+2)%3;
                    int s = (magnetic ? -1 : 1) * Stride(a);
                    int sign = Orientation(a, magnetic);
                    int signB = sign * Orientation(b, magnetic), signC = sign * Orientation(c, magnetic);
                    var rows = new List<MaterialRow>();
                    var polar = poles.Select(_ => new List<MaterialRow>()).ToArray();
                    int x0 = (a == 0) == magnetic ? 1 : 0, y0 = (a == 1) == magnetic ? 1 : 0;
                    int z0 = (a == 2) == magnetic ? 1 : 0;
                    // Follow LOOP_OVER_VOL_OWNED order for the stochastic updates.
                    for (int x = x0; x < plan.Nx; x++)
                    for (int y = y0; y < plan.Ny; y++)
                    for (int z = plan.Nz-1; z >= z0; z--)
                    {
                        if (z == plan.Nz-1) token.ThrowIfCancellationRequested();
                        int i = Index(x,y,z), lo = off[i], hi = off[i+s];
                        int here = Mat(x+(x0 == 0 ? .5 : 0), y+(y0 == 0 ? .5 : 0), z+(z0 == 0 ? .5 : 0));
                        if (!average && here == Fits.Length && lo == Fits.Length && hi == Fits.Length) continue;
                        var medium = here < Fits.Length ? _media[here] : null;
                        double u = 0, u0 = 0, u1 = 0;
                        var diag = inverse[here];
                        var lower = inverse[lo];
                        var upper = inverse[hi];
                        if (faceInv != null)
                        {
                            diag = geometry.EffectiveInverse(x-plan.Nx/2+(x0 == 0 ? .5 : 0),
                                y-plan.Ny/2+(y0 == 0 ? .5 : 0),plan.Nz/2-z-(z0 == 0 ? .5 : 0),tensors);
                            lower = faceInv[i];
                            upper = faceInv[i+s];
                            if (!magnetic) averaged![a][i] = diag[a,a];
                        }
                        if (!magnetic && weights != null)
                        {
                            if (sample[here] is { } evaluate)
                            {
                                var rel = geometry.BlockCoordinates(x-plan.Nx/2+(a == 0 ? .5 : 0),
                                    y-plan.Ny/2+(a == 1 ? .5 : 0),plan.Nz/2-z-(a == 2 ? .5 : 0));
                                weights[a][i] = u = evaluate(rel);
                                diag = medium!.InverseAt(u);
                            }
                            u0 = weights[3][i];
                            u1 = weights[3][i+s];
                            if (sample[lo] != null) lower = _media[lo]!.InverseAt(u0);
                            if (sample[hi] != null) upper = _media[hi]!.InverseAt(u1);
                        }
                        if (medium != null)
                        {
                            if (atoms.TryGetValue(here, out var edges)) edges[a].Add(i);
                            double sigma = magnetic ? medium.BConductivity[a] : medium.Conductivity(a,u);
                            if (sigma != 0)
                            {
                                _cnd[axis] ??= new double[length];
                                _fcnd[axis] ??= new double[length];
                                _cnd[axis]![i] = .5 * dt * sigma;
                            }
                        }
                        var chi = domain.Nonlinearity;
                        if (chi == null || (int)chi.Material != here) chi = null;
                        var row = new MaterialRow(i, diag[a,a], signB*lower[a,b], signB*upper[a,b],
                            signC*lower[a,c], signC*upper[a,c],
                            chi == null ? 0 : sign*(magnetic ? chi.HChi2 : chi.EChi2),
                            chi == null ? 0 : magnetic ? chi.HChi3 : chi.EChi3);
                        if (row != new MaterialRow(i, 1, 0, 0, 0, 0)) rows.Add(row);
                        for (int j = 0; j < poles.Length; j++)
                        {
                            var (id,p,high) = poles[j];
                            var t = p.Sigma;
                            double strength = high ? u : 1-u;
                            double left = high ? u0 : 1-u0, right = high ? u1 : 1-u1;
                            var r = new MaterialRow(i, here == id ? strength*t[a,a] : 0,
                                lo == id ? signB*left*t[a,b] : 0, hi == id ? signB*right*t[a,b] : 0,
                                lo == id ? signC*left*t[a,c] : 0, hi == id ? signC*right*t[a,c] : 0);
                            // susceptibility.cpp PR #666 excludes off-diagonal-only
                            // rows outside the dispersive medium.
                            if (r.U == 0) continue;
                            stateSize += p.Gyro ? 120 : 88;
                            if (stateSize > 512L * 1024 * 1024)
                                throw new InvalidDataException("材料极点工作区超过 512 MiB，请减少极点或网格数量。");
                            polar[j].Add(r);
                        }
                    }
                    _rows[axis] = rows.ToArray();
                    for (int j = 0; j < polar.Length; j++)
                        if (polar[j].Count != 0)
                            _responses[group/3].Add(new(axis, poles[j].Pole, polar[j].ToArray(), dt, this));
                }
                foreach (var (id, sites) in atoms)
                    if (sites.Any(s => s.Count > 0))
                        _atoms[group/3].Add(new(this, group, (magnetic ? _media[id]!.MagneticAtom :
                            _media[id]!.ElectricAtom)!, sites, ref stateSize));
            }
        }

        // step.cpp::step, update_eh.cpp::update_eh and step_generic.cpp::step_update_EDHB.
        private void UpdateMedia(int group)
        {
            foreach (var response in _responses[group/3]) response.Subtract();
            foreach (var atom in _atoms[group/3]) atom.Subtract();
            int sign = group == 0 ? 1 : -1;
            for (int a = 0; a < 3; a++)
            {
                int b = (a+1)%3, c = (a+2)%3;
                int s = sign*Stride(a), sb = sign*Stride(b), sc = sign*Stride(c);
                var g = _field[group+a];
                var g1 = _field[group+b];
                var g2 = _field[group+c];
                foreach (ref readonly var row in _rows[group+a].AsSpan())
                {
                    int i = row.I;
                    double gs = g[i], u = row.U;
                    double value = row.Product(gs, g1, g2, s, sb, sc);
                    if (row.Chi2 != 0 || row.Chi3 != 0)
                    {
                        double g1s = g1[i] + g1[i+s] + g1[i-sb] + g1[i+s-sb];
                        double g2s = g2[i] + g2[i+s] + g2[i-sc] + g2[i+s-sc];
                        double c2 = gs * row.Chi2 * (u*u);
                        double c3 = (gs*gs + .0625*(g1s*g1s + g2s*g2s)) * row.Chi3 * (u*u*u);
                        value *= (1+c2+2*c3)/(1+2*c2+3*c3);
                    }
                    _w[group+a][i] = value;
                }
            }
            for (int a = group; a < group+3; a++)
                foreach (ref readonly var row in _rows[a].AsSpan()) _field[a][row.I] = _w[a][row.I];
            foreach (var response in _responses[group/3]) response.Update();
            foreach (var atom in _atoms[group/3]) atom.Update();
        }

        private sealed class Polarization
        {
            private readonly MaterialRow[] _sites;
            private readonly NanoMeepPole _pole;
            private readonly double[] _w, _w1, _w2, _p, _prev;
            private readonly int _s, _sb, _sc, _a, _b, _c, _sign;
            private readonly double _pt, _wd, _w2dt2, _diag, _g1, _ginv, _noise, _gd;
            private readonly NanoVector _bias, _ix, _iy, _iz;
            private readonly NanoVector[]? _vector, _previous;
            private readonly NanoMeepRandom _rng;
            private readonly int[]? _draw;
            private readonly int _count;

            public Polarization(int axis, NanoMeepPole pole, MaterialRow[] sites, double dt, FiniteYee solver)
            {
                _pole = pole;
                _sites = sites;
                _rng = solver._random!;
                int group = axis < 3 ? 0 : 3;
                _a = axis-group;
                _b = (_a+1)%3;
                _c = (_a+2)%3;
                int step = group == 0 ? 1 : -1;
                _sign = Orientation(_a, group == 3);
                _s = step*solver.Stride(_a);
                _sb = step*solver.Stride(_b);
                _sc = step*solver.Stride(_c);
                _w = solver._field[axis];
                _w1 = solver._field[group+_b];
                _w2 = solver._field[group+_c];
                _p = new double[sites.Length];
                _prev = pole.Gyro ? [] : new double[sites.Length];
                _pt = Math.PI*dt;
                double omega = 2*Math.PI*pole.Frequency, gamma = 2*Math.PI*pole.Gamma;
                _wd = omega*dt;
                _w2dt2 = pole.Gyro ? _wd*_wd : omega*omega*dt*dt;
                _diag = 2 - (pole.Drude ? 0 : _w2dt2);
                _gd = gamma*dt;
                _g1 = 1-_gd/2;
                _ginv = 1/(1+gamma*dt/2);
                if (pole.Noise != 0)
                {
                    _noise = omega*pole.Noise*Math.Sqrt(gamma)*dt*dt/(1+gamma*dt/2);
                    int nx = solver._grid.Nx, ny = solver._grid.Ny, nz = solver._grid.Nz-1;
                    // structure.cpp::use_pml and choose_chunkdivision. PML
                    // blocks with trivial sigma have no internal P or RNG draws.
                    int pad = (int)(solver._grid.Mesh.PmlThicknessNm/solver._grid.Mesh.Step + 1.5);
                    nx -= 2*pad;
                    ny -= 2*pad;
                    nz -= 2*pad;
                    _count = nx*ny*nz;
                    _draw = sites.Select(r =>
                    {
                        int x = r.I % solver._row - ((_a == 0) == (group == 3) ? 1 : 0);
                        int y = r.I % solver._plane / solver._row - ((_a == 1) == (group == 3) ? 1 : 0);
                        int z = solver._grid.Nz-2-r.I/solver._plane;
                        x -= pad;
                        y -= pad;
                        z -= pad;
                        if (x < 0 || y < 0 || z < 0 || x >= nx || y >= ny || z >= nz)
                            throw new InvalidDataException("噪声介质须位于中央分块，请增大区域或减小 PML。");
                        return (x*ny + y)*nz + z;
                    }).ToArray();
                }
                if (!pole.Gyro) return;
                _vector = new NanoVector[sites.Length];
                _previous = new NanoVector[sites.Length];
                bool sat = pole.Kind == NanoPoleKind.GyroSaturated;
                _bias = sat ? pole.Bias/pole.Bias.Length : pole.Bias;
                double gd = sat ? .5 : 1 + _gd/2;
                var g = (sat ? -.5*pole.Alpha : _pt) * _bias;
                double x = g.X, y = g.Y, z = g.Z;
                double invdet = 1/gd/(gd*gd+x*x+y*y+z*z);
                _ix = invdet * new NanoVector(gd*gd+x*x, x*y+gd*z, x*z-gd*y);
                _iy = invdet * new NanoVector(y*x-gd*z, gd*gd+y*y, y*z+gd*x);
                _iz = invdet * new NanoVector(z*x+gd*y, z*y-gd*x, gd*gd+z*z);
            }

            public void Subtract()
            {
                for (int j = 0; j < _sites.Length; j++) _w[_sites[j].I] -= _p[j];
            }

            // susceptibility.cpp::{lorentzian,noisy_lorentzian}_susceptibility::update_P.
            public void Update()
            {
                if (_pole.Gyro) { UpdateGyro(); return; }
                int draw = 0;
                for (int j = 0; j < _sites.Length; j++)
                {
                    ref readonly var row = ref _sites[j];
                    double p = _p[j];
                    _p[j] = _ginv * (p*_diag - _g1*_prev[j] +
                        _w2dt2*row.Product(_w[row.I], _w1, _w2, _s, _sb, _sc));
                    _prev[j] = p;
                    if (_draw == null) continue;
                    while (draw < _draw[j]) { _rng.Gaussian(0); draw++; }
                    _p[j] += _sign*_rng.Gaussian(_noise*Math.Sqrt(row.U));
                    draw++;
                }
                while (draw++ < _count) _rng.Gaussian(0);
            }

            // susceptibility.cpp::gyrotropic_susceptibility::update_P.
            // Keep three Cartesian polarization components on each Yee edge.
            private void UpdateGyro()
            {
                Span<double> w = stackalloc double[3];
                for (int j = 0; j < _sites.Length; j++)
                {
                    int i = _sites[j].I;
                    w[_a] = _sign*_w[i];
                    w[_b] = .25*Orientation(_b, _s < 0)*(_w1[i]+_w1[i-_sb]+_w1[i+_s]+_w1[i+_s-_sb]);
                    w[_c] = .25*Orientation(_c, _s < 0)*(_w2[i]+_w2[i-_sc]+_w2[i+_s]+_w2[i+_s-_sc]);
                    var field = new NanoVector(w[0], w[1], w[2]);
                    var p = _vector![j];
                    var prev = _previous![j];
                    NanoVector r;
                    if (_pole.Kind == NanoPoleKind.GyroSaturated)
                    {
                        var q = -_wd*p + (.5*_pole.Alpha)*prev + (2*_pt*_sites[j].U)*field;
                        var t = .5*prev - _gd*p;
                        r = new(t.X+_bias.Z*q.Y-_bias.Y*q.Z,
                            t.Y+_bias.X*q.Z-_bias.Z*q.X, t.Z+_bias.Y*q.X-_bias.X*q.Y);
                    }
                    else r = _diag*p - _g1*prev + (_w2dt2*_sites[j].U)*field - _pt*prev.Cross(_bias);
                    _previous[j] = p;
                    double Product(NanoVector v) => v[_a]*r[_a] + v[_b]*r[_b] + v[_c]*r[_c];
                    _vector[j] = new(Product(_ix), Product(_iy), Product(_iz));
                    _p[j] = _sign*_vector[j][_a];
                }
            }
        }
    }
}

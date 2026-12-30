// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.

namespace OpticalSystemDesign.MicroOptics;

public sealed record NanoTransition(int From, int To, double Rate = 0, double Pump = 0,
    double Frequency = 0, double Gamma = 0, NanoVector? Sigma = null);

public sealed record NanoMultilevelAtom(NanoVector Sigma, double[] Populations, NanoTransition[] Transitions)
{
    internal int First => Transitions.Min(t => Math.Min(t.From,t.To));
    internal int Levels => Transitions.Max(t => Math.Max(t.From,t.To)) - First + 1;

    internal void Validate()
    {
        if (!Sigma.Finite || Populations == null || Populations.Any(x => !double.IsFinite(x)) ||
            Transitions is not { Length: > 0 and <= 256 } ||
            Transitions.Any(t => t == null || t.From < 0 || t.To < 0 || t.From == t.To ||
                !double.IsFinite(t.Rate+t.Pump+t.Frequency+t.Gamma) || t.Sigma is { Finite: false } ||
                t.Rate < 0 || t.Pump < 0 || t.Frequency < 0 || t.Gamma < 0) ||
            Levels is < 2 or > 64 || Populations.Length > Levels || !Transitions.Any(t => t.Frequency > 0))
            throw new InvalidDataException("请检查原子的能级、初始布居及辐射跃迁。");
    }
}

internal sealed partial class NanoFdtd
{
    private sealed partial class FiniteYee
    {
        private readonly List<Atom>[] _atoms = [[], []];

        // meepgeom.cpp::make_multilevel_sus and multilevel-atom.cpp.
        // Only centred N sites touching a nonzero sigma edge can enter P.
        // The three fields still include every adjoining Yee point.
        private sealed class Atom
        {
            private readonly int _levels, _group;
            private readonly double _dt;
            private readonly double[] _gammaInv, _minus, _n, _tmp, _e4;
            private readonly int[] _centres;
            private readonly double[][] _field;
            private readonly (int O1, int O2)[] _offsets;
            private readonly Transition[] _radiative;
            private readonly record struct Edge(int A, int I, int J, int K, int L, int M, double Strength);
            private readonly Edge[] _edges;
            private sealed record Transition(int From, int To, double Alpha, double PerpDt, double Diag,
                double G1, double GInv, NanoVector Sigma, double[][] P, double[][] Prev);

            internal Atom(FiniteYee solver, int group, NanoMultilevelAtom model, List<int>[] sites, ref long size)
            {
                _field = solver._field;
                _group = group;
                _levels = model.Levels;
                int n = _levels, first = model.First;
                _dt = solver._grid.Dt / 1000;
                int length = _field[0].Length;
                int count = model.Transitions.Count(t => t.Frequency > 0);
                size += (long)length*6*count*sizeof(double);
                CheckSize(size);
                var gamma = new double[n*n];
                _tmp = new double[n];
                var transitions = new List<Transition>();
                double[][] P() => [new double[length], new double[length], new double[length]];
                foreach (var t in model.Transitions)
                {
                    int i = t.From-first, j = t.To-first;
                    gamma[i*n+i] += t.Rate+t.Pump;
                    gamma[j*n+i] -= t.Rate+t.Pump;
                    if (t.Frequency == 0) continue;
                    double omega = 2*Math.PI*t.Frequency, perp = t.Gamma*Math.PI;
                    double correction = omega*omega*_dt*_dt + perp*perp*_dt*_dt;
                    double g = t.Gamma*2*Math.PI*(_dt*.5);
                    transitions.Add(new(i,j,1/omega,perp*_dt,2-correction,1-g,1/(1+g),
                        t.Sigma ?? new NanoVector(1,1,1), P(), P()));
                }
                _radiative = transitions.ToArray();
                _gammaInv = new double[n*n];
                _minus = new double[n*n];
                for (int i = 0; i < n*n; i++)
                {
                    int identity = i/n == i%n ? 1 : 0;
                    _gammaInv[i] = identity + gamma[i]*_dt/2;
                    _minus[i] = identity - gamma[i]*(_dt*.5);
                }
                NanoMeepLapack.Invert(_gammaInv,n);

                // vec.cpp::yee2cent_offsets and cent2yee_offsets.
                var indices = new Dictionary<int,int>();
                var edges = new List<Edge>();
                int Centre(int i)
                {
                    if (!indices.TryGetValue(i,out int j)) indices.Add(i,j = indices.Count);
                    return j*n;
                }
                _offsets = new (int,int)[3];
                for (int a = 0; a < 3; a++)
                {
                    int o1 = 0, o2 = 0;
                    for (int d = 0; d < 3; d++)
                        if ((a == d) == (group == 3))
                        {
                            if (o1 == 0) o1 = solver.Stride(d);
                            else o2 = solver.Stride(d);
                        }
                    _offsets[a] = (o1,o2);
                    if (model.Sigma[a] == 0) continue;
                    foreach (int i in sites[a])
                        edges.Add(new(a,i,Centre(i),Centre(i-o1),Centre(i-o2),Centre(i-o1-o2),model.Sigma[a]));
                }
                size += (long)indices.Count*(n+3)*sizeof(double) + 32L*edges.Count;
                CheckSize(size);
                _centres = new int[indices.Count];
                foreach (var (i,j) in indices) _centres[j] = i;
                _edges = edges.ToArray();
                _e4 = new double[_centres.Length*3];
                _n = new double[n*_centres.Length];
                for (int i = 0; i < _centres.Length; i++) model.Populations.CopyTo(_n,i*n);
            }

            private static void CheckSize(long size)
            {
                if (size > 512L*1024*1024)
                    throw new InvalidDataException("材料极点工作区超过 512 MiB，请减少极点或网格数量。");
            }

            internal void Subtract()
            {
                foreach (var tr in _radiative)
                foreach (ref readonly var edge in _edges.AsSpan())
                    _field[_group+edge.A][edge.I] -= tr.P[edge.A][edge.I];
            }

            private static double Sum(double[] values, int i, int u, int v) =>
                values[i]+values[i+u]+values[i+v]+values[i+u+v];

            // multilevel_susceptibility::update_P, real Cartesian fields.
            internal void Update()
            {
                Span<double> e8 = stackalloc double[3];
                int n = _levels;
                for (int j = 0; j < _centres.Length; j++)
                {
                    int i = _centres[j], k = j*n;
                    for (int l = 0; l < n; l++)
                    {
                        _tmp[l] = 0;
                        for (int m = 0; m < n; m++) _tmp[l] += _minus[l*n+m]*_n[k+m];
                    }
                    for (int a = 0; a < 3; a++)
                    {
                        var (u,v) = _offsets[a];
                        double now = Sum(_field[_group+a],i,u,v);
                        e8[a] = now+_e4[j*3+a];
                        _e4[j*3+a] = now;
                    }
                    foreach (var t in _radiative)
                    {
                        double edp = 0, ep = 0;
                        for (int a = 0; a < 3; a++)
                        {
                            var (u,v) = _offsets[a];
                            double p = Sum(t.P[a],i,u,v), pp = Sum(t.Prev[a],i,u,v);
                            edp += (p-pp)*e8[a];
                            ep += (p+pp)*e8[a];
                        }
                        double transfer = t.Alpha*(edp*.03125) + t.Alpha*t.PerpDt*(ep*.015625);
                        _tmp[t.From] -= transfer;
                        _tmp[t.To] += transfer;
                    }
                    for (int l = 0; l < n; l++)
                    {
                        _n[k+l] = 0;
                        for (int m = 0; m < n; m++) _n[k+l] += _gammaInv[l*n+m]*_tmp[m];
                    }
                }
                foreach (var t in _radiative)
                foreach (ref readonly var edge in _edges.AsSpan())
                {
                    int i = edge.I, a = edge.A, lp = t.To, lm = t.From;
                    double dn = .25*(_n[edge.J+lp]+_n[edge.K+lp]+_n[edge.L+lp]+_n[edge.M+lp]
                        -_n[edge.J+lm]-_n[edge.K+lm]-_n[edge.L+lm]-_n[edge.M+lm]);
                    double p = t.P[a][i];
                    t.P[a][i] = t.GInv*(p*t.Diag - t.G1*t.Prev[a][i] -
                        _dt*_dt*(t.Sigma[a]*edge.Strength*_field[_group+a][i])*dn);
                    t.Prev[a][i] = p;
                }
            }
        }
    }
}

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // Each material has epsilon_infinity = 1. Tangential fields share E.
    // Normal fields share D, so E_i = E + sum(f_j P_j) - P_i. This gives
    // the harmonic response at every frequency without replacing a Lorentz
    // oscillator by a constant index. Use the diagonal projections on a
    // curved wall; there is no off-diagonal interpolation between Yee edges.
    private sealed class Interfaces
    {
        private readonly List<Edge> _edges = [];
        private readonly List<Phase> _phases = [];
        private readonly List<State> _states = [];

        private readonly record struct Edge(int Index, int Component, int Start, int End, bool Normal, double Weight);
        private readonly record struct Phase(int Start, int End, double Fraction);
        private struct State(Pole pole)
        {
            internal readonly double Omega = 2 * Math.PI / pole.Resonance;
            internal readonly double Strength = pole.Strength, Damping = pole.Damping;
            internal double P, J, StageP, StageJ;
        }

        internal void Add(int index, int component, ReadOnlySpan<double> fill, double normal)
        {
            if (normal < 1) AddPart(index, component, fill, false, 1 - normal);
            if (normal > 0) AddPart(index, component, fill, true, normal);
        }

        private void AddPart(int index, int component, ReadOnlySpan<double> fill, bool normal, double weight)
        {
            int start = _phases.Count;
            for (int i = 0; i < fill.Length; i++)
            {
                if (fill[i] == 0) continue;
                int first = _states.Count;
                foreach (var pole in Fits[i]) _states.Add(new(pole));
                _phases.Add(new(first, _states.Count, fill[i]));
            }
            _edges.Add(new(index, component, start, _phases.Count, normal, weight));
        }

        private static double Polarization(Span<State> states, Phase phase, bool first)
        {
            double p = 0;
            for (int i = phase.Start; i < phase.End; i++) p += first ? states[i].P : states[i].StageP;
            return p;
        }

        // The leapfrog step corrects E by -delta P before adding the vacuum curl.
        // RK stages instead subtract dP/du in the coupled curl equations.
        internal void Update(double[][] input, double[][] output, double dt, bool first, bool last, bool leapfrog)
        {
            var states = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_states);
            int previous = -1, component = -1;
            double original = 0;
            foreach (var edge in _edges)
            {
                if (previous != edge.Index || component != edge.Component)
                {
                    component = edge.Component;
                    previous = edge.Index;
                    original = input[component][previous];
                }
                double e = original;
                if (edge.Normal)
                    for (int j = edge.Start; j < edge.End; j++)
                    {
                        var phase = _phases[j];
                        e += phase.Fraction * Polarization(states, phase, first);
                    }
                double change = 0;
                for (int j = edge.Start; j < edge.End; j++)
                {
                    var phase = _phases[j];
                    double local = edge.Normal ? e - Polarization(states, phase, first) : e;
                    for (int i = phase.Start; i < phase.End; i++)
                    {
                        ref var s = ref states[i];
                        double h = dt * s.Omega;
                        if (leapfrog)
                        {
                            double loss = .5 * h * s.Damping;
                            double next = ((2 - h * h) * s.P + (loss - 1) * s.J + h * h * s.Strength * local) / (1 + loss);
                            change += phase.Fraction * (next - s.P);
                            s.J = s.P;
                            s.P = next;
                        }
                        else
                        {
                            double p = first ? s.P : s.StageP, current = first ? s.J : s.StageJ;
                            change += phase.Fraction * s.Omega * current;
                            s.StageP = s.P + h * current;
                            s.StageJ = s.J + h * (s.Strength * local - p - s.Damping * current);
                            if (last) { s.P = s.StageP; s.J = s.StageJ; }
                        }
                    }
                }
                output[edge.Component][edge.Index] -= edge.Weight * change;
            }
        }
    }
}

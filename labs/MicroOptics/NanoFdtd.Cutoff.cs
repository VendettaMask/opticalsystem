using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // At a Rayleigh threshold kz vanishes. Stability of two fitted time
    // windows does not establish convergence of the absorbing boundary.
    // Resolve the branch point from the actual incident direction and pitch.
    internal static void ReviewCutoffs(NanoUnitCell cell, Grid grid, NanoSpectrumSample[] samples, CancellationToken token)
    {
        var incident = cell.Scene.Incident;
        var near = new HashSet<int>();
        double duration = grid.Mesh.Steps * grid.Dt - FlightAllowance(grid.Back, grid.Source, grid.Mesh.Step);
        foreach (var (m, n) in grid.Orders)
        {
            token.ThrowIfCancellationRequested();
            if (m == 0 && n == 0) continue;
            double x = m / cell.X, y = n / cell.Y;
            double u = incident.X * x + incident.Y * y, v = x * x + y * y;
            double root = Math.Sqrt(u * u + v * incident.Normal * incident.Normal);
            double cutoff = u > 0 ? incident.Normal * incident.Normal / (root + u) : (root - u) / v;
            // One Fourier bin either side, plus the two neighbouring samples
            // needed to distinguish an isolated notch from a shifted one.
            double width = Math.Max(2, Math.Min(cutoff, LastNm) * Math.Min(cutoff, LastNm) / duration);
            if (cutoff < FirstNm - width || cutoff > LastNm + width) continue;
            for (int i = 0; i < samples.Length; i++)
                if (Math.Abs(samples[i].Wavelength - cutoff) <= width + 1e-9) near.Add(i);
        }
        if (near.Count == 0) return;
        // Precision mode certifies the two Bloch meshes themselves. A modal
        // substitution cannot establish convergence of their outgoing ports.
        if (cell.Scene.Precision != null)
        {
            foreach (int i in near)
                samples[i] = samples[i] with { Resolved = false, Cutoff = new(samples[i], null) };
            return;
        }

        if (!cell.UniformX && !cell.UniformY)
        {
            ReviewVectorCutoffs(cell, samples, near, token);
            return;
        }

        // Decoupled TE/TM only. Never apply a planar approximation to
        // crossed patterns or to conical incidence along the ridges.
        bool planar = cell.UniformX != cell.UniformY &&
            Math.Abs(cell.UniformX ? incident.X : incident.Y) < 1e-13;
        var meshes = new List<RadiationCheck>();
        if (planar)
        {
            double target = TargetStep(cell) / 2, step = grid.Mesh.Step;
            while (step > target) step *= .5;
            foreach (double spacing in new[] { step * 2, step, step * .8 })
            {
                if (!RadiationCheck.FitsBudget(cell, spacing, near.Count)) break;
                meshes.Add(new RadiationCheck(cell, spacing));
            }
        }

        foreach (int i in near.Order())
        {
            token.ThrowIfCancellationRequested();
            int nm = (int)samples[i].Wavelength;
            var pulse = samples[i];
            samples[i] = pulse with { Resolved = false, Cutoff = new(pulse, null) };
            if (meshes.Count < 2) continue;
            try
            {
                var prior = meshes[0].Evaluate(nm, token);
                foreach (var mesh in meshes.Skip(1))
                {
                    var current = mesh.Evaluate(nm, token);
                    if (Consistent(prior.P, current.P) && Consistent(prior.S, current.S))
                    {
                        var orders = current.P.Zip(current.S, (p, s) => p with
                        {
                            Transmission = .5 * (p.Transmission + s.Transmission),
                            Reflection = .5 * (p.Reflection + s.Reflection)
                        }).ToArray();
                        double t = orders.Sum(o => o.Transmission), r = orders.Sum(o => o.Reflection);
                        samples[i] = new NanoSpectrumSample(nm, t, r, 1 - t - r)
                        {
                            Polarized = new(current.P.Sum(o => o.Transmission), current.P.Sum(o => o.Reflection),
                                current.S.Sum(o => o.Transmission), current.S.Sum(o => o.Reflection)),
                            Cutoff = new(pulse, mesh.Spacing)
                        }.WithOrders(cell.Scene, orders);
                        break;
                    }
                    prior = current;
                }
            }
            catch (ArithmeticException)
            {
                // A singular limit is not a converged result. Keep the raw
                // time trace's powers for diagnosis; leave a gap in the plot.
            }
        }
    }

    // A crossed lattice couples both tangential components. Use the full
    // vector scattering calculation with outgoing air ports. The raw pulse
    // remains available even when this independent check is accepted.
    private static void ReviewVectorCutoffs(NanoUnitCell cell, NanoSpectrumSample[] samples,
        HashSet<int> near, CancellationToken token)
    {
        // Bound the number of dense layer solves. The smallest basis must
        // contain every open order with a spare harmonic at the light line.
        const int firstOrder = 3;
        long work = (long)near.Count * (cell.Interfaces.Length - 1);
        bool fits = work <= 32 &&
            (1 + Math.Abs(cell.Scene.Incident.X)) * cell.X < firstOrder * FirstNm &&
            (1 + Math.Abs(cell.Scene.Incident.Y)) * cell.Y < firstOrder * FirstNm;
        int[] starts = fits && work <= 12 && NanoRcwa.CanRefineCutoff(cell) ? [firstOrder, 7] : [firstOrder];
        var solvers = new Dictionary<int, NanoRcwa>();
        DiffractionPower[][] Evaluate(int nm, int order)
        {
            token.ThrowIfCancellationRequested();
            if (!solvers.TryGetValue(order, out var solver))
                solvers.Add(order, solver = NanoRcwa.CutoffBasis(cell, order));
            return solver.Orders(nm, token);
        }
        foreach (int i in near.Order())
        {
            token.ThrowIfCancellationRequested();
            int nm = (int)samples[i].Wavelength;
            var pulse = samples[i];
            samples[i] = pulse with { Resolved = false, Cutoff = new(pulse, null) };
            if (!fits) continue;
            try
            {
                // Each triplet must agree pairwise. Comparing just two
                // adjacent truncations can hide an oscillating resonance.
                foreach (int start in starts)
                {
                    var low = Evaluate(nm, start);
                    var mid = Evaluate(nm, start + 1);
                    if (!StableOrders(low, mid)) continue;
                    var high = Evaluate(nm, start + 2);
                    if (!StableOrders(mid, high) || !StableOrders(low, high)) continue;
                    samples[i] = NanoRcwa.SampleFromOrders(cell.Scene, nm, high) with
                    {
                        Cutoff = new(pulse, null) { VerifiedFourierOrder = start + 2 }
                    };
                    break;
                }
            }
            catch (ArithmeticException)
            {
                // A singular radiation limit cannot validate the sample.
            }
        }
    }

    private static bool StableOrders(DiffractionPower[][] a, DiffractionPower[][] b) =>
        OrderChange(a[0], b[0]) <= .01 && OrderChange(a[1], b[1]) <= .01;

    internal static double OrderChange(DiffractionPower[] a, DiffractionPower[] b, bool requirePassive = true)
    {
        if (a.Length != b.Length || a.Length == 0) return double.PositiveInfinity;
        double before = 0, after = 0;
        var change = new PowerChange();
        for (int j = 0; j < a.Length; j++)
        {
            var x = a[j]; var y = b[j];
            if (x.M != y.M || x.N != y.N || x.Transmission < 0 || y.Transmission < 0 ||
                x.Reflection < 0 || y.Reflection < 0) return double.PositiveInfinity;
            before += x.Transmission + x.Reflection;
            after += y.Transmission + y.Reflection;
            change.Add(y.Transmission - x.Transmission, y.Reflection - x.Reflection);
        }
        if (!double.IsFinite(before) || !double.IsFinite(after)) return double.PositiveInfinity;
        return !requirePassive || (before <= 1 + 1e-7 && after <= 1 + 1e-7) ? change.Maximum : double.PositiveInfinity;
    }

    private static bool Consistent(NanoDiffractionOrder[] a, NanoDiffractionOrder[] b)
    {
        double ta = 0, tb = 0, ra = 0, rb = 0;
        if (a.Length != b.Length || a.Length == 0) return false;
        for (int j = 0; j < a.Length; j++)
        {
            var x = a[j]; var y = b[j];
            if (x.M != y.M || x.N != y.N || x.Transmission < 0 || y.Transmission < 0 ||
                x.Reflection < 0 || y.Reflection < 0 || Math.Abs(x.Transmission - y.Transmission) > .01 ||
                Math.Abs(x.Reflection - y.Reflection) > .01) return false;
            ta += x.Transmission; ra += x.Reflection;
            tb += y.Transmission; rb += y.Reflection;
        }
        return ta + ra <= 1.01 && tb + rb <= 1.01 && Math.Abs(ta - tb) <= .01 && Math.Abs(ra - rb) <= .01;
    }
}

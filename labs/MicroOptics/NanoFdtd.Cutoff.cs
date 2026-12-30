using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // At a Rayleigh threshold kz vanishes. Stability of two recorded time
    // windows does not establish convergence of the absorbing boundary.
    // Resolve the branch point from the actual incident direction and pitch.
    internal static void ReviewCutoffs(NanoUnitCell cell, Grid grid, NanoSpectrumSample[] samples, CancellationToken token)
    {
        var incident = cell.Scene.Incident;
        var near = new HashSet<int>();
        double duration = grid.Mesh.Steps * grid.Dt - grid.DelayNm;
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
        // A cutoff is a diagnostic on the propagated sample. Never replace
        // the sample or its orders with the output of another solver.
        foreach (int i in near)
        {
            token.ThrowIfCancellationRequested();
            var pulse = samples[i];
            samples[i] = pulse with { Resolved = false, Cutoff = new(pulse) };
        }
    }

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
}

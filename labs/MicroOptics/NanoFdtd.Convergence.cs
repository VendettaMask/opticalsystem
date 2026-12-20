using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // Signed order changes bound every possible detector cone. A small
    // change in total flux alone can hide a redistribution between orders.
    private struct PowerChange
    {
        private double _tGain, _tLoss, _rGain, _rLoss;

        public void Add(double dt, double dr)
        {
            _tGain += Math.Max(0, dt);
            _tLoss += Math.Max(0, -dt);
            _rGain += Math.Max(0, dr);
            _rLoss += Math.Max(0, -dr);
        }

        public readonly double Maximum => Math.Max(Math.Max(_tGain, _tLoss), Math.Max(_rGain, _rLoss));
    }

    internal sealed class PolarizedPower
    {
        internal List<Dictionary<(int M, int N), (double T, double R)[]>> Passes { get; } = [];

        internal double Change(PolarizedPower fine, int i)
        {
            if (Passes.Count != fine.Passes.Count || Passes.Count == 0) throw new InvalidOperationException();
            double worst = 0;
            for (int pass = 0; pass < Passes.Count; pass++)
            {
                var change = new PowerChange();
                foreach (var order in Passes[pass].Keys.Union(fine.Passes[pass].Keys))
                {
                    var a = Passes[pass].GetValueOrDefault(order)?[i] ?? default;
                    var b = fine.Passes[pass].GetValueOrDefault(order)?[i] ?? default;
                    change.Add(b.T - a.T, b.R - a.R);
                }
                worst = Math.Max(worst, change.Maximum);
            }
            return worst;
        }
    }

    private sealed class PhaseProgress(IProgress<NanoProgress> progress, double offset, double weight) : IProgress<NanoProgress>
    {
        public void Report(NanoProgress p) => progress.Report(new(
            (int)((offset + weight * p.Completed / p.Total) * 1000000), 1000000));
    }

    internal static NanoSpectrumSample[] Scan(NanoUnitCell cell, IProgress<NanoProgress>? progress, CancellationToken token)
    {
        var (fine, coarse) = PlanPair(cell);
        if (cell.Scene.BlochBand is { } band)
            return ScanBloch(cell, band, fine, coarse, progress, token);
        NanoSpectrumSample[]? prior = null;
        var initial = new PolarizedPower();
        var refined = new PolarizedPower();
        IProgress<NanoProgress>? finalProgress = progress;
        if (coarse != null)
        {
            static double Work(Grid g) => (double)g.Nx * g.Ny * g.Nz * g.Mesh.Steps;
            double part = Work(coarse) / (Work(coarse) + Work(fine));
            prior = Simulate(cell, coarse, initial, progress == null ? null : new PhaseProgress(progress, 0, part), token);
            token.ThrowIfCancellationRequested();
            if (progress != null) finalProgress = new PhaseProgress(progress, part, 1 - part);
        }

        var samples = Simulate(cell, fine, coarse == null ? null : refined, finalProgress, token);
        token.ThrowIfCancellationRequested();
        if (fine.Orders.Count > 1 && (cell.Scene.IncidenceDegrees != 0 || (!cell.UniformX && !cell.UniformY)))
            ReviewCutoffs(cell, fine, samples, token);
        if (coarse != null && prior != null)
        {
            for (int i = 0; i < Count; i++)
            {
                var sample = samples[i];
                var check = new NanoMeshReview(coarse.Mesh.Step, fine.Mesh.Step, prior[i],
                    sample.OriginalSample(), initial.Change(refined, i), sample.Cutoff != null);
                // A frequency-domain check cannot certify the FDTD pair. Keep
                // the two diagnostics and their acceptance decisions distinct.
                samples[i] = sample with
                {
                    MeshReview = check,
                    Resolved = sample.Cutoff != null ? sample.Resolved : check.Consistent
                };
            }
        }
        token.ThrowIfCancellationRequested();
        int total = coarse == null ? fine.Mesh.Steps * Polarizations(cell) : 1000000;
        progress?.Report(new(total, total));
        return samples;
    }
}

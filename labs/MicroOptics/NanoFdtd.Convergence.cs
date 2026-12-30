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

    internal static NanoSpectrumSample[] Scan(NanoUnitCell cell, IProgress<NanoProgress>? progress, CancellationToken token,
        IProgress<NanoFieldSlice>? live = null)
    {
        var (fine, coarse) = PlanPair(cell);
        CheckMonitor(cell, fine);
        if (cell.Scene.UsesBloch)
        {
            var band = cell.Scene.BlochBand;
            var precision = cell.Scene.Precision;
            int count = precision?.Count ?? (band == null ? Count : band.LastNm - band.FirstNm + 1);
            double[] wavelengths = Enumerable.Range(0, count)
                .Select(i => precision?.At(i) ?? (band?.FirstNm ?? FirstNm) + i).ToArray();
            return ScanBloch(cell, fine, coarse, wavelengths, progress, token, live);
        }
        var monitor = cell.Scene.FieldMonitor;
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

        var samples = Simulate(cell, fine, coarse == null ? null : refined, finalProgress, token, monitor, live);
        token.ThrowIfCancellationRequested();
        if (fine.Orders.Count > 1)
            ReviewCutoffs(cell, fine, samples, token);
        if (coarse != null && prior != null)
        {
            for (int i = 0; i < Count; i++)
            {
                var sample = samples[i];
                var check = new NanoMeshReview(coarse.Mesh.Step, fine.Mesh.Step, prior[i],
                    sample.OriginalSample(), initial.Change(refined, i), sample.Cutoff != null);
                samples[i] = sample with
                {
                    MeshReview = check,
                    Resolved = check.Consistent
                };
            }
        }
        token.ThrowIfCancellationRequested();
        int total = coarse == null ? fine.Mesh.Steps * (cell.Scene.Monitors.Any(m => m.IsS) ? 2 : Polarizations(cell)) : 1000000;
        progress?.Report(new(total, total));
        return samples;
    }
}

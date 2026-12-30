namespace OpticalSystemDesign.Core.NonSequential;

public sealed record PowerMonitor(string Name, DetectorRegion Region, double RelativeLimit = .01);
public sealed record ConvergenceOptions(IReadOnlyList<PowerMonitor> Targets, long MaxRays);
public sealed record PowerEstimate(double BatchWatts, double MeanWatts, double? RelativeError, bool Passed);
public sealed record ConvergenceCheck(int Batch, int Streak, IReadOnlyList<PowerEstimate> Estimates);
public sealed record ConvergenceReport(IReadOnlyList<PowerMonitor> Targets, int RaysPerBatch, long MaxRays,
    IReadOnlyList<ConvergenceCheck> History, string? SamplingWarning)
{
    public bool Converged => History.Count != 0 && History[^1].Streak >= 3;
    public string StopReason => Converged ? "已收敛" : "达到上限，未收敛";
}

/// <summary>One independent sample per complete source ensemble. Branches and pixels are never samples.</summary>
public sealed class NonSequentialConvergence
{
    private readonly PowerMonitor[] _targets;
    private readonly double[] _watts, _means, _m2;
    private readonly List<ConvergenceCheck> _history = [];
    private readonly long _maxRays;
    private readonly string? _warning;
    public int RaysPerBatch { get; }
    public int BatchLimit { get; }
    public ConvergenceCheck? Latest => _history.LastOrDefault();
    public bool Finished => Latest?.Streak >= 3 || _history.Count >= BatchLimit;

    public NonSequentialConvergence(NonSequentialDocument doc, ConvergenceOptions options,
        IReadOnlyList<Guid> sources, int? perSource)
    {
        if (options.Targets.Count == 0) throw new ArgumentException("请先在探测器查看器中加入功率监测目标。");
        if (doc.TraceSettings.CoherentDetection || doc.Objects.Any(o => o.Enabled &&
            o.Parameters is DetectorRectangleParameters { PsfWavelengthNumber: > 0 }))
            throw new InvalidOperationException("分批功率平均不适用于相干场或 PSF 叠加，请使用普通追迹。");
        _targets = options.Targets.Select(t =>
        {
            if (!(t.RelativeLimit > 0) || !double.IsFinite(t.RelativeLimit)) throw new ArgumentException("误差门槛必须是正数。");
            return t with { Region = t.Region.Bind(doc) };
        }).ToArray();
        _watts = new double[_targets.Length];
        _means = new double[_targets.Length];
        _m2 = new double[_targets.Length];
        _maxRays = options.MaxRays;
        RaysPerBatch = NonSequentialDocumentTracer.SourceRayCount(doc, new(SourceObjectIds: sources, RayCountOverride: perSource));
        if (RaysPerBatch <= 0 || _maxRays < RaysPerBatch)
            throw new ArgumentException($"光线预算不足一个完整批次（{RaysPerBatch:N0} 条）。");
        BatchLimit = checked((int)(_maxRays / RaysPerBatch));
        foreach (var id in sources)
            if (doc.FindObject(id).Parameters is SourceFileParameters file &&
                (!file.Randomize || (perSource ?? file.AnalysisRayCount) >= file.Data.Count))
                _warning = "文件光源重复回放，无法估计独立批次误差。";
    }

    public void Observe(NonSequentialRayBranch branch, int segment, DetectorDeposit deposit)
    {
        if (deposit.Watts == 0) return;
        for (var i = 0; i < _targets.Length; i++)
            if (_targets[i].Region.Accepts(deposit)) _watts[i] += deposit.Watts;
    }

    public ConvergenceCheck CompleteBatch()
    {
        var n = _history.Count + 1;
        var estimates = new PowerEstimate[_targets.Length];
        for (var i = 0; i < estimates.Length; ++i)
        {
            var x = _watts[i];
            _watts[i] = 0;
            var delta = x - _means[i];
            _means[i] += delta / n;
            _m2[i] += delta * (x - _means[i]);
            double? error = _warning is null && n >= 2 && _means[i] > 0
                ? Math.Sqrt(Math.Max(0, _m2[i]) / (n - 1) / n) / _means[i] : null;
            estimates[i] = new(x, _means[i], error, n >= 8 && error <= _targets[i].RelativeLimit);
        }
        var streak = estimates.All(x => x.Passed) ? (Latest?.Streak ?? 0) + 1 : 0;
        var check = new ConvergenceCheck(n, streak, estimates);
        _history.Add(check);
        return check;
    }

    public ConvergenceReport Report() => new(_targets, RaysPerBatch, _maxRays, _history.ToArray(), _warning);

    public static NonSequentialDetectorFrame Average(NonSequentialDetectorFrame frame, int count)
    {
        IReadOnlyList<double> Scale(IReadOnlyList<double> values) => values.Select(v => v / count).ToArray();
        IReadOnlyDictionary<int, IReadOnlyList<double>> Map(IReadOnlyDictionary<int, IReadOnlyList<double>> bands)
            => bands.ToDictionary(p => p.Key, p => Scale(p.Value));
        return frame with
        {
            TotalPowerWatts = frame.TotalPowerWatts / count,
            PowerByWavelength = Map(frame.PowerByWavelength),
            AngularPowerByWavelength = frame.AngularPowerByWavelength is { } angular ? Map(angular) : null,
            VolumeAbsorptionByWavelength = frame.VolumeAbsorptionByWavelength is { } volume ? Map(volume) : null,
            SpectralPowerWatts = frame.SpectralPowerWatts is { } spectrum ? Scale(spectrum) : null,
            ContinuousTristimulus = frame.ContinuousTristimulus is { } xyz ? Scale(xyz) : null,
            StokesByWavelength = frame.StokesByWavelength?.ToDictionary(p => p.Key, p => new NonSequentialStokesFrame(
                Scale(p.Value.I), Scale(p.Value.Q), Scale(p.Value.U), Scale(p.Value.V), Scale(p.Value.LongitudinalPowerWatts)))
        };
    }

    // Normalize once at the reader boundary for every consumer, including pages, camera, and region queries.
    internal static NonSequentialRayBranch Average(NonSequentialRayBranch b, int count) => b with
    {
        FinalIntensity = b.FinalIntensity / count,
        Segments = b.Segments.Select(s => s with
        {
            Intensity = s.Intensity / count,
            VolumeEntryPowerWatts = s.VolumeEntryPowerWatts / count,
            VolumeArrivalPowerWatts = s.VolumeArrivalPowerWatts / count,
            IncidentField = s.IncidentField is { } field ? field with { PowerWatts = field.PowerWatts / count } : null
        }).ToArray()
    };
}

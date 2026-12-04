namespace OpticalSystemDesign.Core.Services;

public enum ComputationStage { Computing, RayTracing, Diffraction, Polarization, PreparingResults, Illumination, PointSpreadFunctions, Convolution, Distortion }

/// <summary>Work completed in the current phase, not an estimated fraction of the entire analysis.</summary>
public readonly record struct ComputationProgressUpdate(ComputationStage Stage, long Completed = 0, long Total = 0);

public static class ComputationProgress
{
    private static readonly AsyncLocal<IProgress<ComputationProgressUpdate>?> Observer = new();

    public static IDisposable Push(IProgress<ComputationProgressUpdate>? progress)
    {
        var previous = Observer.Value;
        Observer.Value = progress;
        return new Scope(previous);
    }

    public static void Report(ComputationStage stage, long completed = 0, long total = 0) =>
        Observer.Value?.Report(new(stage, completed, total));

    // Parent phases count actual finished work and hide unrelated child-trace
    // 1/1 notifications. The observer still flows to bounded parallel workers.
    internal static CountedPhase BeginPhase(ComputationStage stage, long total) => new(stage, total);

    internal sealed class CountedPhase : IDisposable
    {
        private readonly IProgress<ComputationProgressUpdate>? _target = Observer.Value;
        private readonly IDisposable _scope;
        private readonly ComputationStage _stage;
        private readonly long _total;
        private long _completed;
        private readonly object _gate = new();
        internal CountedPhase(ComputationStage stage, long total)
        {
            _stage = stage; _total = total;
            _scope = Push(null);
            _target?.Report(new(stage, 0, total));
        }
        internal void CompleteOne()
        {
            lock (_gate) _target?.Report(new(_stage, ++_completed, _total));
        }
        internal void Complete() { lock (_gate) _target?.Report(new(_stage, _completed = _total, _total)); }
        public void Dispose() => _scope.Dispose();
    }

    private sealed class Scope(IProgress<ComputationProgressUpdate>? previous) : IDisposable
    {
        public void Dispose() => Observer.Value = previous;
    }
}

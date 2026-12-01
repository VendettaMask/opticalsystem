namespace OpticalSystemDesign.Core.Services;

public enum ComputationStage { Computing, RayTracing, Diffraction, Polarization, PreparingResults }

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

    private sealed class Scope(IProgress<ComputationProgressUpdate>? previous) : IDisposable
    {
        public void Dispose() => Observer.Value = previous;
    }
}

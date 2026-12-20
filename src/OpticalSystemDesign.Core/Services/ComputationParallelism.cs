namespace OpticalSystemDesign.Core.Services;

public static class ComputationParallelism
{
    private static readonly AsyncLocal<int> SuppressionDepth = new();
    private static readonly AsyncLocal<int?> WorkerLimit = new();

    public static IDisposable LimitWorkers(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var previous = WorkerLimit.Value;
        WorkerLimit.Value = Math.Min(previous ?? count, count);
        return new LimitScope(previous);
    }

    private sealed class LimitScope(int? previous) : IDisposable
    {
        public void Dispose() => WorkerLimit.Value = previous;
    }

    public static IDisposable SuppressNestedParallelism()
    {
        SuppressionDepth.Value++;
        return new SuppressionScope();
    }

    internal static int ResolveMaxDegreeOfParallelism(int requested) =>
        SuppressionDepth.Value > 0 ? 1 : WorkerLimit.Value is not { } limit ? requested
            : requested < 1 ? limit : Math.Min(requested, limit);

    private sealed class SuppressionScope : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            SuppressionDepth.Value = Math.Max(0, SuppressionDepth.Value - 1);
        }
    }
}

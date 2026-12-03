using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class GeometricImageBatchProgressTests
{
    [Fact]
    public void SingleSourcePixelReportsCompletedRaysInsideTheRowAndResultRows()
    {
        var updates = new List<ComputationProgressUpdate>();
        using var scope = ComputationProgress.Push(new InlineProgress(updates.Add));
        var result = Image().GenerateData();
        var tracing = updates.Where(p => p.Stage == ComputationStage.RayTracing).ToArray();
        Assert.Equal(0, tracing[0].Completed);
        Assert.Contains(tracing, p => p.Completed > 0 && p.Completed < p.Total);
        Assert.Equal(1000, tracing[^1].Total); Assert.Equal(1000, tracing[^1].Completed);
        Assert.Equal(tracing.OrderBy(p => p.Completed), tracing);
        var preparing = updates.Where(p => p.Stage == ComputationStage.PreparingResults).ToArray();
        Assert.Equal(0, preparing[0].Completed); Assert.Equal(32, preparing[^1].Completed);
        Assert.All(preparing, p => Assert.Equal(32, p.Total));
        Assert.Equal(1000, result.Values["LaunchedRays"]);
    }

    [Theory]
    [InlineData(ComputationStage.RayTracing)]
    [InlineData(ComputationStage.PreparingResults)]
    public void CancellationInsideBothExpensiveStagesStopsWithoutPublishing(ComputationStage stage)
    {
        using var cancellation = new CancellationTokenSource();
        using var scope = ComputationCancellation.Push(cancellation.Token);
        using var progress = ComputationProgress.Push(new InlineProgress(p =>
        { if (p.Stage == stage && p.Completed > 0) cancellation.Cancel(); }));
        Assert.ThrowsAny<OperationCanceledException>(() => Image().GenerateData());
    }

    private static GeometricImageAnalysis Image() => new(Optic.CreateCookeTriplet(),
        fieldHeight: 0, source: new RgbImage(new double[,,] { { { 1d } } }), detectorPixels: 32,
        detectorWidth: 1, raysInThousands: 1, display: GeometricImageDisplay.FalseColor, wavelengthNumber: 1);

    private sealed class InlineProgress(Action<ComputationProgressUpdate> report) : IProgress<ComputationProgressUpdate>
    { public void Report(ComputationProgressUpdate update) => report(update); }
}

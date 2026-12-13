using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class AnalysisDeadlineTests
{
    [Fact]
    public void DefaultRequestInheritsOuterDeadlineAndRestoresItAfterCancellation()
    {
        var runtime = new WorkbenchRuntime(Optic.CreateBlank());
        using var deadline = new CancellationTokenSource();
        var previous = ComputationCancellation.Current;
        using (ComputationCancellation.Push(deadline.Token))
        {
            deadline.Cancel();
            var error = Assert.Throws<OperationCanceledException>(() => runtime.BuildAnalysisData("FFT PSF Cross Section"));
            Assert.Equal(deadline.Token, error.CancellationToken);
            Assert.Equal(deadline.Token, ComputationCancellation.Current);
        }
        Assert.Equal(previous, ComputationCancellation.Current);
    }
}

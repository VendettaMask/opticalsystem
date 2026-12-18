using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Tests;

public sealed class AfocalEnergyRuntimeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitFixedOrCappedAutomaticKeepsThePhaseRejection(bool automatic)
    {
        var optic = AfocalEnergyWorkflowTests.Riflescope();
        var before = PupilSourceIdentity.Capture(optic)!.Fingerprint;
        var settings = new Dictionary<string, string>
        {
            ["FourierSamplingMode"] = automatic ? "Automatic" : "Fixed",
            ["FourierMaximumSampling"] = "64",
            ["PupilSampling"] = "64"
        };
        var data = new WorkbenchRuntime(optic).BuildAnalysisData("Diffraction Encircled Energy", settings);
        Assert.Equal(AnalysisOutcome.Unavailable, data.Outcome);
        Assert.False(data.Values.ContainsKey("FourierSamplingValidation"));
        Assert.Equal(FftPhaseSamplingStatus.UndersampledPhase, ((FftPupilSampling)data.Values["PupilPhaseSampling"]).Status);
        Assert.Equal(before, PupilSourceIdentity.Capture(optic)!.Fingerprint);
    }

    [Fact]
    public void AutomaticKeepsCancellationAndTheOriginalOpticalInput()
    {
        var optic = AfocalEnergyWorkflowTests.Riflescope();
        var before = PupilSourceIdentity.Capture(optic)!.Fingerprint;
        Assert.Throws<OperationCanceledException>(() => new WorkbenchRuntime(optic).BuildAnalysisData(
            "Diffraction Encircled Energy", null, new CancellationToken(true)));
        Assert.Equal(before, PupilSourceIdentity.Capture(optic)!.Fingerprint);
    }
}

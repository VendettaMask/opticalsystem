using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialPolarizedFluxTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(35)]
    public void DielectricTransmissionIsIndependentOfCommonPhaseAndIncidentModeScale(double degrees)
    {
        var theta = degrees * Math.PI / 180;
        var ci = Math.Cos(theta); var si = Math.Sin(theta);
        const double n = 1.5;
        var ct = Math.Sqrt(1 - n * n * si * si);
        var ts = 2 * Math.Sqrt(n * ci * ct) / (n * ci + ct);
        var tp = 2 * Math.Sqrt(n * ci * ct) / (ci + n * ct);
        var k = new Vector3D(si, 0, ci); var ko = new Vector3D(n * si, 0, ct);
        var s = new Vector3D(0, 1, 0); var p = new Vector3D(ci, 0, -si);
        foreach (var offset in new[] { -3e-12, 0, 3e-12 })
            foreach (var distance in new[] { 0d, .17, 3.4, 19.2, 999.99 })
            {
                var scale = 1 + offset;
                var state = new NonSequentialFieldState(new(s * (.6 * scale), default), new(default, p * (.8 * scale)), "modes");
                var phase = state.Propagate(distance * n, 460);
                var result = phase.Apply(k, ko, new(0, 0, -1), ts, tp);
                Assert.InRange(Math.Abs(result.Fraction - (.36 * ts * ts + .64 * tp * tp)), 0, 2e-15);
                Assert.InRange(Math.Abs(result.State.Power - 1), 0, 2e-15);
            }
    }
}

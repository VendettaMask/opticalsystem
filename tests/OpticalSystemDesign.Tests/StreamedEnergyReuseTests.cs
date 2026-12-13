using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Tests;

public sealed class StreamedEnergyReuseTests
{
    [Fact]
    public void CentroidOrdersAndBothEntireCurvesMatchIndependentRetraces()
    {
        var optic = new Optic("Synthetic off-axis singlet");
        optic.Aperture.Kind = ApertureKind.EntrancePupilDiameter;
        optic.Aperture.Value = 2;
        optic.RayAimingEnabled = false;
        optic.Fields.Add(new() { YAngleDegrees = 0, Weight = 1 });
        optic.Fields.Add(new() { YAngleDegrees = 8, Weight = 1 });
        optic.Wavelengths.Add(new() { Nanometers = 550, Weight = 1, IsPrimary = true });
        optic.SurfaceGroup.ImportLegacySurfaces([
            new() { Thickness = double.PositiveInfinity, SemiDiameter = 4 },
            new() { Radius = 46, Thickness = 3, Material = "N-BK7", IsStop = true, SemiDiameter = 4 },
            new() { Radius = -44, Thickness = 42, Material = "Air", SemiDiameter = 4 },
            new() { SemiDiameter = 10 }
        ]);
        const int n = 256, knots = 401;
        const double radius = 5;
        DiffractionEngine.StreamedFourierEnergy Run(long limit, long rays = AnalysisResourceLimits.MaximumAnalysisRayWork)
            => DiffractionEngine.ComputeStreamedFocalFftEnergy(optic, (.12, -.21), optic.Wavelengths[0],
                n, radius, knots, true, rays, limit);

        using var measurement = SequentialTraceMeasurement.Begin();
        var retained = Run(AnalysisResourceLimits.MaximumAggregateGridCells);
        var retainedRays = measurement.RayCount;
        var diagnostics = retained.Diagnostics;
        Assert.Equal(FftPhaseSamplingStatus.ResolvedAtNodes, retained.Phase.Status);
        Assert.True(diagnostics.TracedNodes > 0);
        Assert.Equal(diagnostics.TracedNodes, diagnostics.ReusedNodes * 2);
        Assert.InRange(diagnostics.FourierWorkingCells, 1, AnalysisResourceLimits.MaximumAggregateGridCells);

        // Force the original three independent traces by leaving room for
        // the complete FFT working set but no retained pupil.
        var baseCells = diagnostics.FourierWorkingCells - n * n;
        var independent = Run(baseCells);
        Assert.True(measurement.RayCount - retainedRays > retainedRays);
        Assert.Equal(baseCells, independent.Diagnostics.FourierWorkingCells);
        Assert.Equal(0, independent.Diagnostics.ReusedNodes);
        Assert.Equal(independent.Diagnostics.TracedNodes, diagnostics.TracedNodes + diagnostics.ReusedNodes);
        Assert.Equal(independent.Center, retained.Center);
        Assert.Equal(independent.Phase, retained.Phase);
        for (var i = 0; i < knots; i++)
        {
            var r = radius * i / (knots - 1);
            Assert.Equal(independent.Actual!.Fraction(r), retained.Actual!.Fraction(r));
            Assert.Equal(independent.Ideal!.Fraction(r), retained.Ideal!.Fraction(r));
        }
        Assert.Throws<AnalysisDataUnavailableException>(() => Run(baseCells - 1));
        Assert.Throws<AnalysisDataUnavailableException>(() =>
            Run(AnalysisResourceLimits.MaximumAggregateGridCells, independent.Diagnostics.TracedNodes - 1));
    }
}

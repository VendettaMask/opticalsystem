using System.Numerics;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Tests;

public sealed class PhysicalOpticsPropagationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(50)]
    public void GaussianFreePropagationConservesPowerAndMatchesIndependentWaistLaw(double distance)
    {
        var result = PhysicalOpticsPropagationEngine.Compute(Planes(distance), new(SourcePowerWatts: 2));
        Assert.Equal(2, result.Metrics.TotalPowerWatts, 8);
        var expected = .1 * Math.Sqrt(1 + Math.Pow(.00055 * distance / (Math.PI * .01), 2));
        Assert.InRange(Math.Abs(result.Metrics.WidthXMillimeters / expected - 1), 0, 2e-6);
        Assert.Equal(result.Metrics.WidthXMillimeters, result.Metrics.WidthYMillimeters, 10);
        Assert.InRange(Math.Abs(result.Metrics.CentroidXMillimeters), 0, 1e-12);
    }

    [Theory]
    [InlineData(.1, 0)]
    [InlineData(.2, 0)]
    [InlineData(.1, .03)]
    public void CoherentOverlapUsesNormalizedReceiverWithoutRenormalizingSource(double receiverRadius, double offset)
    {
        var receiver = new GaussianFieldMode(receiverRadius, receiverRadius, offset);
        var result = PhysicalOpticsPropagationEngine.Compute(Planes(0), new(HalfWidthMillimeters: 1,
            SourcePowerWatts: 3, Receiver: receiver));
        var expected = Math.Pow(2 * .1 * receiverRadius / (.01 + receiverRadius * receiverRadius), 2)
            * Math.Exp(-2 * offset * offset / (.01 + receiverRadius * receiverRadius));
        Assert.Equal(expected, result.TotalCoupling, 8);
        Assert.Equal(expected, result.ReceiverEfficiency, 8);
        Assert.Equal(1, result.SystemEfficiency, 8);
    }

    [Fact]
    public void SharedModeTwoPhaseFocusesActualComplexField()
    {
        var optic = Planes(20);
        optic.SurfaceGroup.Items[1].InteractionModel = new ParaxialLensInteractionModel(.05, .05, 2);
        var result = PhysicalOpticsPropagationEngine.Compute(optic, new(Sampling: 256));
        var expected = .00055 * 20 / (Math.PI * .1);
        Assert.InRange(Math.Abs(result.Metrics.WidthXMillimeters / expected - 1), 0, 1e-4);
        Assert.Equal(1, result.SystemEfficiency, 8);
        var model = (ParaxialLensInteractionModel)optic.SurfaceGroup.Items[1].InteractionModel;
        Assert.Equal(20 * (1 - Math.Sqrt(1 + .01 / 400)), model.AxialPlaneWavePhaseMillimeters(.1, 0, 1), 12);
    }

    [Fact]
    public void RealApertureReducesPowerInsteadOfNormalizingItAway()
    {
        var optic = Planes(0);
        optic.SurfaceGroup.Items[2].PhysicalAperture = new CircularAperture(.1);
        var result = PhysicalOpticsPropagationEngine.Compute(optic, new(Sampling: 512));
        Assert.InRange(Math.Abs(result.SystemEfficiency - (1 - Math.Exp(-2))), 0, .002);
        Assert.True(result.Metrics.WidthXMillimeters < .1);
        optic.SurfaceGroup.Items[2].PhysicalAperture = new CircularAperture(0);
        result = PhysicalOpticsPropagationEngine.Compute(optic, new());
        Assert.Equal(0, result.Metrics.TotalPowerWatts);
        Assert.True(double.IsNaN(result.Metrics.WidthXMillimeters));
        Assert.Throws<InvalidOperationException>(() => result.ReceiverEfficiency);
    }

    [Fact]
    public void BulkAbsorptionUsesTheActualComplexMediumIndex()
    {
        var optic = Planes(2); var material = new ConstantIndexMaterial("Passive", 1.5, 1e-5);
        foreach (var surface in optic.SurfaceGroup.Items) { surface.MaterialBefore = material; surface.MaterialAfter = material; }
        var result = PhysicalOpticsPropagationEngine.Compute(optic, new());
        Assert.InRange(Math.Abs(result.SystemEfficiency / Math.Exp(-4 * Math.PI * 1e-5 * 2 / .00055) - 1), 0, 1e-6);
    }

    [Fact]
    public void PhaseCurvatureChangesCoherentOverlapEvenWithIdenticalIntensity()
    {
        var optic = Planes(0); var plain = PhysicalOpticsPropagationEngine.Compute(optic, new(Receiver: new()));
        var curved = PhysicalOpticsPropagationEngine.Compute(optic, new(Receiver: new(CurvatureXMillimeters: 100, CurvatureYMillimeters: 100)));
        Assert.Equal(plain.Metrics.TotalPowerWatts, curved.Metrics.TotalPowerWatts, 12);
        var rayleigh = Math.PI * .01 / .00055;
        Assert.Equal(1 / (1 + Math.Pow(rayleigh / 200, 2)), curved.TotalCoupling, 8);
        Assert.Throws<InvalidOperationException>(() => PhysicalOpticsPropagationEngine.Compute(optic,
            new(Source: new(CurvatureXMillimeters: .01))));
    }

    [Fact]
    public void PhysicalInterfacesAndUnresolvedDomainsFailExplicitly()
    {
        var optic = Planes(1); optic.SurfaceGroup.Items[1].Radius = 20;
        Assert.Throws<NotSupportedException>(() => PhysicalOpticsPropagationEngine.Compute(optic, new()));
        optic = Planes(1); optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("Glass", 1.5);
        Assert.Throws<NotSupportedException>(() => PhysicalOpticsPropagationEngine.Compute(optic, new()));
        optic = Planes(1); optic.Fields[0].Y = 1;
        Assert.Throws<NotSupportedException>(() => PhysicalOpticsPropagationEngine.Compute(optic, new()));
        Assert.Throws<ArgumentException>(() => new PhysicalOpticsSettings(Sampling: 32).Validate());
        Assert.Throws<ArgumentException>(() => new PhysicalOpticsSettings(HalfWidthMillimeters: .3).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => PhysicalOpticsPropagationEngine.Compute(Planes(1e30), new()));
        Assert.Throws<InvalidOperationException>(() => PhysicalOpticsPropagationEngine.Compute(Planes(1000), new()));
        optic = Planes(1); optic.SurfaceGroup.Items[1].InteractionModel = new ParaxialLensInteractionModel(.05, .05, 1);
        Assert.Throws<NotSupportedException>(() => PhysicalOpticsPropagationEngine.Compute(optic, new()));
    }

    internal static Optic Planes(double distance)
    {
        var optic = new Optic(); optic.Aperture.Value = 2; optic.Fields.Add(new());
        optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = double.PositiveInfinity },
            new() { IsStop = true, SemiDiameter = 5, Thickness = distance }, new() { SemiDiameter = 5 }]);
        return optic;
    }
}

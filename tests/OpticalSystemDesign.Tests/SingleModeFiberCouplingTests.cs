using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;

namespace OpticalSystemDesign.Tests;

public sealed class SingleModeFiberCouplingTests
{
    [Fact]
    public void CoherentCouplingDrivesFormalDlsOnActualImageSeparation()
    {
        var optic = Relay(); var row = Row(0); row.ZemaxDataParameters[2] = .04; row.ZemaxDataParameters[3] = .04;
        var target = MeritFunctionCatalog.Evaluate(optic, row); Assert.Empty(target.Error); row.Target = target.Value; row.Weight = 1;
        optic.SurfaceGroup.Items[1].Thickness += .2; optic.SurfaceGroup.Items[1].ThicknessVariable = true; optic.SurfaceGroup.Renumber();
        optic.MeritFunctionOperands.Add(row);
        var runtime = new OpticalSystemDesign.Application.Runtime.WorkbenchRuntime(optic);
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 30);
        Assert.True(result.FinalMerit < result.InitialMerit * .001);
        Assert.InRange(Math.Abs(runtime.CurrentOptic.SurfaceGroup.Items[1].Thickness - 100), 0, .03);
    }
    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public void AplanaticUnitMagnificationMatchesIndependentTruncatedGaussianOverlap(int sampling)
    {
        var optic = Relay();
        var settings = new SingleModeFiberCouplingSettings(sampling, IgnoreSource: false,
            SourceNumericalAperture: .08, ReceiverNumericalAperture: .08);
        var result = SingleModeFiberCouplingEngine.Compute(optic, settings);
        var captured = 1 - Math.Exp(-2 * (100 / 101.0) * .01 / (.08 * .08));
        Assert.InRange(Math.Abs(result.SystemEfficiency - captured), 0, sampling == 32 ? .001 : .0004);
        Assert.InRange(Math.Abs(result.TotalCoupling - captured * captured), 0, sampling == 32 ? .002 : .0008);
        Assert.InRange(Math.Abs(result.Amplitude.Imaginary), 0, 1e-8);
        var huygens = SingleModeFiberCouplingEngine.Compute(optic, settings with { Huygens = true });
        Assert.Equal(result.Amplitude.Real, huygens.Amplitude.Real, 9);
        Assert.Equal(result.Amplitude.Imaginary, huygens.Amplitude.Imaginary, 9);
        optic.Apodization = new GaussianApodization(.05);
        Assert.Equal(result, SingleModeFiberCouplingEngine.Compute(optic, settings));
    }

    [Fact]
    public void ActualDefocusChangesPhaseAndOverlapAndNeverMutatesTheSource()
    {
        var optic = Relay(); var settings = new SingleModeFiberCouplingSettings(32, IgnoreSource: false,
            SourceNumericalAperture: .04, ReceiverNumericalAperture: .04);
        var focused = SingleModeFiberCouplingEngine.Compute(optic, settings);
        optic.SurfaceGroup.Items[1].Thickness += .2; optic.SurfaceGroup.Renumber();
        var defocused = SingleModeFiberCouplingEngine.Compute(optic, settings);
        Assert.True(defocused.TotalCoupling < focused.TotalCoupling * .7);
        Assert.True(Math.Abs(defocused.Amplitude.Imaginary) > .01);
        Assert.Equal(100.2, optic.SurfaceGroup.Items[1].Thickness);
        Assert.Null(optic.Apodization);
    }

    [Fact]
    public void OperandReturnsTheSameComplexAmplitudeAndInvalidModesFailExplicitly()
    {
        var optic = Relay(); var settings = new SingleModeFiberCouplingSettings(32, IgnoreSource: false,
            SourceNumericalAperture: .08, ReceiverNumericalAperture: .06);
        var expected = SingleModeFiberCouplingEngine.Compute(optic, settings);
        var rows = Enumerable.Range(0, 6).Select(data => Row(data)).ToArray();
        var result = MeritFunctionCatalog.EvaluateAll(optic, rows);
        Assert.All(result, value => Assert.True(string.IsNullOrEmpty(value.Error), value.Error));
        Assert.Equal(expected.TotalCoupling, result[0].Value, 11);
        Assert.Equal(expected.TotalCoupling, result[1].Value, 9);
        Assert.Equal(expected.Amplitude.Real, result[2].Value, 11);
        Assert.Equal(expected.Amplitude.Imaginary, result[4].Value, 11);
        Assert.Equal(result[2].Value * result[2].Value + result[4].Value * result[4].Value, result[0].Value, 11);
        foreach (var row in new[] { Row(6), Row(-1), Row(0, 1) })
            Assert.NotEmpty(MeritFunctionCatalog.Evaluate(optic, row).Error);
        optic.Fields[0].Y = 1;
        Assert.NotEmpty(MeritFunctionCatalog.Evaluate(optic, Row(0)).Error);
    }

    [Fact]
    public void ReceiverMismatchAndApertureClippingRetainAbsoluteInputNormalization()
    {
        var optic = Relay(); var settings = new SingleModeFiberCouplingSettings(64, IgnoreSource: false,
            SourceNumericalAperture: .04, ReceiverNumericalAperture: .04);
        var matched = SingleModeFiberCouplingEngine.Compute(optic, settings);
        var mismatch = SingleModeFiberCouplingEngine.Compute(optic, settings with { ReceiverNumericalAperture = .08 });
        Assert.True(mismatch.TotalCoupling < matched.TotalCoupling * .7);
        optic.SurfaceGroup.Items[1].PhysicalAperture = new OpticalSystemDesign.Core.Apertures.CircularAperture(2);
        var clipped = SingleModeFiberCouplingEngine.Compute(optic, settings);
        Assert.True(clipped.SystemEfficiency < .45);
        Assert.True(clipped.TotalCoupling < .2);
        optic.SurfaceGroup.Items[1].PhysicalAperture = new OpticalSystemDesign.Core.Apertures.CircularAperture(0);
        var blocked = SingleModeFiberCouplingEngine.Compute(optic, settings);
        Assert.Equal(0, blocked.TotalCoupling); Assert.Equal(0, blocked.SystemEfficiency);
        Assert.Throws<InvalidOperationException>(() => blocked.ReceiverEfficiency);
    }

    internal static MeritOperandDefinition Row(int data, int pol = 0) => new()
    { Type = "FICL", ZemaxIntegerParameters = [1, 1], ZemaxDataParameters = [1, 0, .08, .06, data, pol] };
    internal static Optic Relay()
    {
        var optic = new Optic(); optic.Aperture.Value = 20; optic.Fields.Add(new());
        optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = 100 },
            new() { IsStop = true, SemiDiameter = 10, Thickness = 100,
                InteractionModel = new DiffractivePhaseInteractionModel(new TwoPointHologramPhaseProfile(new(0,0,-100), new(0,0,100), 550, 1)) },
            new() { SemiDiameter = 20 }]);
        return optic;
    }
}

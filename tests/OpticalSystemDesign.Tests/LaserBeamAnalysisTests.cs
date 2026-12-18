using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class LaserBeamAnalysisTests
{
    [Fact]
    public async Task UnresolvedNativeOptionsSurviveBothUiMergeAndWorkerNormalization()
    {
        using var app = WorkbenchApplication.Create();
        var settings = app.Analyses.MergeSettings(FiberCouplingAnalysis.Key,
            new Dictionary<string, string> { [FiberCouplingImportPolicy.UnresolvedOptionKey] = "1" });
        Assert.Equal("1", settings[FiberCouplingImportPolicy.UnresolvedOptionKey]);
        var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, FiberCouplingAnalysis.Key, settings));
        Assert.Equal(OpticalSystemDesign.Application.Contracts.AnalysisOutcome.Unavailable, result.View.Outcome);
        Assert.Contains("原保存的光纤选项", result.View.OutcomeReason);
        Assert.Null(result.View.Table);
    }

    [Fact]
    public void FiberProgressMeasuresPupilWorkAndCancellationReturnsNoPartialResult()
    {
        using var cts = new CancellationTokenSource(); var updates = new List<ComputationProgressUpdate>();
        using (ComputationProgress.Push(new ImmediateProgress(p => { updates.Add(p); if (p.Completed == 3) cts.Cancel(); })))
            Assert.Throws<OperationCanceledException>(() => new FiberCouplingAnalysis(SingleModeFiberCouplingTests.Relay()).GenerateData(cts.Token));
        Assert.Equal(3, updates[^1].Completed); Assert.All(updates, p => { Assert.Equal(1024, p.Total); Assert.Equal(ComputationStage.RayTracing, p.Stage); });
    }

    [Fact]
    public void ABlockedFiberReportsZeroPowerAndAnUndefinedReceiverRatio()
    {
        var optic = SingleModeFiberCouplingTests.Relay();
        optic.SurfaceGroup.Items[1].PhysicalAperture = new OpticalSystemDesign.Core.Apertures.CircularAperture(0);
        var data = new FiberCouplingAnalysis(optic).GenerateData(); Assert.Equal(AnalysisOutcome.Success, data.Outcome);
        Assert.Equal(0d, data.Values["系统效率"]); Assert.Equal(0d, data.Values["总耦合效率"]);
        Assert.IsType<string>(data.Values["接收效率"]);
    }

    [Fact]
    public void QuadraticGrinGaussianMatchesAnIndependentHarmonicTransfer()
    {
        const double n = 1.5, a = -.03, length = 4, waist = .05;
        var optic = Plate(new Gradient4IndexProfile(n, x2: a, y2: a), length);
        var frequency = Math.Sqrt(-2 * a / n); var c = Math.Cos(frequency * length); var s = Math.Sin(frequency * length);
        var q0 = new Complex(0, Math.PI * waist * waist / .00055);
        var q = (c * q0 + s / (n * frequency)) / (-n * frequency * s * q0 + c);
        var expectedWaist = Math.Sqrt(.00055 * q.Imaginary / Math.PI);
        var data = optic.Paraxial.GaussianBeam(2, .55, waist, 0);
        Assert.Equal(q.Real, data.WaistToSurface, 9); Assert.Equal(q.Imaginary, data.RayleighRange, 9);
        Assert.Equal(expectedWaist, data.Waist, 11); Assert.Equal(expectedWaist * q.Magnitude / q.Imaginary, data.Size, 11);
        var front = optic.Paraxial.GaussianBeam(1, .55, waist, 0);
        Assert.Equal(waist, front.Size, 13); Assert.Equal(n * q0.Imaginary, front.RayleighRange, 11);
        var scaled = optic.Paraxial.GaussianBeam(2, .55, waist, 0, 4, true);
        Assert.Equal(2 * data.Size, scaled.Size, 12); Assert.Equal(data.RayleighRange, scaled.RayleighRange, 11);
    }

    [Fact]
    public void AxialGrinUsesItsActualEntranceFrameAndBothLocalIndices()
    {
        const double n = 1.5, b = .1, length = 2, waist = .05;
        var optic = Plate(new Gradient3IndexProfile(n, axial1: b), length);
        var beam = optic.Paraxial.GaussianBeam(2, .55, waist, 0);
        Assert.Equal(Math.Log((n + b * length) / n) / b, beam.WaistToSurface, 9);
        Assert.Equal(Math.PI * waist * waist / .00055, beam.RayleighRange, 9);
    }

    [Fact]
    public void GaussianAnalysisContainsEverySurfaceAndBothModesWithoutClippingTheBeam()
    {
        var optic = Plate(new Gradient4IndexProfile(1.5, x2: -.03, y2: -.03), 4);
        var data = new ParaxialGaussianBeamAnalysis(optic, new(MSquared: 4, SelectedSurface: 2)).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, data.Outcome); Assert.Equal(6, data.Table!.Rows.Count); Assert.Equal(2, data.ReportSections!.Count);
        var actual = optic.Paraxial.GaussianBeam(2, .55, .05, 0, 4);
        Assert.Equal(actual.Size, (double)data.Values["光束半径 (mm)"]);
        foreach (var settings in new ParaxialGaussianBeamSettings[] { new(MSquared: .5), new(EmbeddedWaist: 0), new(WavelengthNumber: 0), new(SelectedSurface: 0) })
            Assert.Equal(AnalysisOutcome.Unavailable, new ParaxialGaussianBeamAnalysis(optic, settings).GenerateData().Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FiberReportPreservesCoherentPowerNormalizationAndActualMaximum(bool huygens)
    {
        var optic = SingleModeFiberCouplingTests.Relay();
        var settings = new SingleModeFiberCouplingSettings(32, IgnoreSource: false, SourceNumericalAperture: .08, ReceiverNumericalAperture: .08, Huygens: huygens);
        var expected = SingleModeFiberCouplingEngine.Compute(optic, settings);
        var captured = 1 - Math.Exp(-2 * (100 / 101.0) * .01 / (.08 * .08));
        Assert.InRange(Math.Abs(expected.TheoreticalMaximumCoupling - captured * captured), 0, .002);
        Assert.True(expected.TotalCoupling <= expected.TheoreticalMaximumCoupling + 1e-12);
        var data = new FiberCouplingAnalysis(optic, settings).GenerateData(); Assert.Equal(AnalysisOutcome.Success, data.Outcome);
        Assert.Equal(expected.TotalCoupling, (double)data.Values["总耦合效率"]);
        Assert.Equal(expected.SystemEfficiency, (double)data.Values["系统效率"]);
        Assert.Equal(expected.ReceiverEfficiency, (double)data.Values["接收效率"]);
        optic.Fields[0].Y = 1;
        Assert.Equal(AnalysisOutcome.Unavailable, new FiberCouplingAnalysis(optic, settings).GenerateData().Outcome);
    }

    [Theory]
    [InlineData("Selfoc lens", 2)]
    [InlineData("2 Ball lens interconnect", 1)]
    [InlineData("Ball coupling", 1)]
    [InlineData("Conic interconnect", 1)]
    [InlineData("GRIN interconnect", 1)]
    [InlineData("Optical interconnect", 1)]
    public async Task ActualSavedFiberInputsComputeWithoutAConstantOrSpotSurrogate(string name, int wave)
    {
        var example = SequentialExampleCatalog.Examples.Single(e => Path.GetFileNameWithoutExtension(e.FilePath).Equals(name, StringComparison.OrdinalIgnoreCase));
        var optic = await new ZemaxZmxImporter().ImportFileAsync(example.FilePath);
        var data = new FiberCouplingAnalysis(optic, new(64, wave, IgnoreSource: false)).GenerateData();
        if (name == "Optical interconnect")
        {
            Assert.Equal(AnalysisOutcome.Unavailable, data.Outcome); Assert.Contains("off-axis", data.OutcomeReason);
            Assert.Empty(data.PlotSeries); Assert.Null(data.Table); return;
        }
        Assert.True(data.Outcome == AnalysisOutcome.Success, name + ": " + data.OutcomeReason);
        var total = (double)data.Values["总耦合效率"]; var system = (double)data.Values["系统效率"];
        Assert.InRange(total, 0, system * 1.01 + 1e-12); Assert.InRange(system, 0, 1.01);
        var maximum = (double)data.Values["理论最大耦合效率"]; Assert.InRange(total, 0, maximum + 1e-12);
        if (name == "Selfoc lens")
        {
            var gaussian = new ParaxialGaussianBeamAnalysis(optic, new(2, .005, -.872049, SelectedSurface: 3)).GenerateData();
            Assert.True(gaussian.Outcome == AnalysisOutcome.Success, gaussian.OutcomeReason);
            Assert.Equal(4, gaussian.Table!.Rows.Count);
        }
        var directory = Environment.GetEnvironmentVariable("OPTICAL_LASER_ANALYSIS_CAPTURE_DIR");
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
            File.WriteAllLines(Path.Combine(directory, name + "-fiber-values.tsv"), data.Table!.Rows.Select(r => string.Join('\t', r)));
        }
    }

    private static Optic Plate(ISpatialRefractiveIndex profile, double length)
    {
        var optic = new Optic("coaxial graded medium"); optic.Fields.Add(new()); optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        var material = new GradientIndexMaterial("graded medium", profile, 100);
        optic.SurfaceGroup.Replace([new() { Thickness=double.PositiveInfinity },new() { MaterialAfter=material,Thickness=length,SemiDiameter=1,IsStop=true },
            new() { MaterialBefore=material,Thickness=2,SemiDiameter=1 },new() { SemiDiameter=1 }]);
        return optic;
    }
    private sealed class ImmediateProgress(Action<ComputationProgressUpdate> callback) : IProgress<ComputationProgressUpdate>
    { public void Report(ComputationProgressUpdate value) => callback(value); }
}

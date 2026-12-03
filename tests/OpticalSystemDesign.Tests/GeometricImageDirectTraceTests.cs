using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class GeometricImageDirectTraceTests
{
    private static Optic Relay()
    {
        var optic = new Optic { FieldDefinition = FieldDefinitionKind.ObjectHeight };
        optic.Aperture.Value = 2;
        optic.Fields.Add(new() { X = .5, Y = 1 });
        optic.Wavelengths.Add(new() { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new() { Thickness = 20 },
            new() { IsStop = true, SemiDiameter = 1, Thickness = 20, InteractionModel = new ParaxialLensInteractionModel(.1, .1) },
            new() { SemiDiameter = 10 }]);
        return optic;
    }

    private static GeometricImageAnalysis Image(Optic optic, double width = 0,
        GeometricImageDisplay display = GeometricImageDisplay.GrayScale, double field = 2, int surface = 0) =>
        new(optic, fieldHeight: field, source: new RgbImage(new double[,,] { { { 1, 1 }, { 1, 1 } } }),
            detectorPixels: 16, detectorWidth: width, raysInThousands: 2, display: display, surfaceNumber: surface);

    [Fact]
    public void AutomaticDetectorFitsActualInterceptsAndConservesCollectedPower()
    {
        var result = Image(Relay()).GenerateData();
        var metrics = Assert.IsType<GeometricImageMetricsResult>(result.Values["Metrics"]);
        Assert.Equal("Direct geometric ray tracing", result.Values["Pipeline"]);
        Assert.InRange((double)result.Values["DetectorWidthMm"], 2, 2.11);
        Assert.Equal(metrics.Efficiency, (double)result.Values["CollectedPowerWatts"], 12);
        var series = Assert.Single(Assert.Single(result.PlotPanes!).Series);
        var pitch = (double)result.Values["DetectorWidthMm"] / 16;
        Assert.Equal(metrics.Efficiency, series.Points.Sum(p => p.Value!.Value) * pitch * pitch, 12);
    }

    [Fact]
    public void SpotScaleDoesNotClipRaysAndColorMapDoesNotChangeEnergy()
    {
        var optic = Relay();
        var small = Image(optic, .1).GenerateData();
        var spots = Image(optic, .1, GeometricImageDisplay.SpotDiagram).GenerateData();
        var wideSpots = Image(optic, 100, GeometricImageDisplay.SpotDiagram).GenerateData();
        var scatter = Assert.Single(spots.PlotSeries);
        Assert.Equal(AnalysisSeriesKind.Scatter, scatter.Kind);
        Assert.Equal(AnalysisAxisUnit.Millimeter, scatter.XUnit);
        Assert.Equal(Assert.Single(wideSpots.PlotSeries).Points, scatter.Points);
        Assert.True((double)small.Values["CollectedPowerWatts"] < (double)spots.Values["CollectedPowerWatts"]);
        Assert.Equal((double)spots.Values["CollectedPowerWatts"], scatter.Points.Sum(p => p.Value!.Value), 12);
        var gray = Image(optic).GenerateData();
        var color = Image(optic, display: GeometricImageDisplay.FalseColor).GenerateData();
        Assert.Equal(gray.Values["CollectedPowerWatts"], color.Values["CollectedPowerWatts"]);
        Assert.Equal(Assert.Single(gray.PlotSeries).Points.Select(p => p.Value), Assert.Single(color.PlotSeries).Points.Select(p => p.Value));
        Assert.Equal(AnalysisSeriesKind.Heatmap, Assert.Single(color.PlotSeries).Kind);
        Assert.All(Assert.Single(color.PlotSeries).Points, p => Assert.Null(p.Red));
    }

    [Fact]
    public void PointSourceAndIntermediateSurfaceUseDirectTracingAndTheirOwnReference()
    {
        var point = Image(Relay(), width: 4, field: 0).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, point.Outcome);
        var atStop = Image(Relay(), width: 4, surface: 1).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, atStop.Outcome);
        Assert.NotEqual(point.Values["Metrics"], atStop.Values["Metrics"]);
    }

    [Fact]
    public void BlockedSystemRemainsUnavailableAndCancellationIsObserved()
    {
        var optic = Relay();
        optic.SurfaceGroup.Items[^1].PhysicalAperture = new OffsetRadialAperture(.01, offsetX: 100);
        Assert.Throws<AnalysisDataUnavailableException>(() => Image(optic).GenerateData());
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        using var scope = ComputationCancellation.Push(cancel.Token);
        Assert.ThrowsAny<OperationCanceledException>(() => Image(Relay()).GenerateData());
    }

    [Fact]
    public async Task OrdinaryWindowDefaultsUseDirectTracing()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var settings = app.Analyses.MergeSettings("Geometric Image Analysis", null);
        Assert.Equal("100", settings["DetectorPixels"]);
        settings["RaysX1000"] = "1";
        var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Geometric Image Analysis", settings));
        Assert.True(result.View.Outcome == Application.Contracts.AnalysisOutcome.Success, result.View.OutcomeReason);
        Assert.Contains(result.View.Rows, row => row.Value == "Direct geometric ray tracing");
    }
}

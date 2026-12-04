using System.Globalization;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class SurfaceAnalysisTests
{
    [Fact]
    public void GridDataDomainIsPreservedWithoutARayDerivedRadiusAndTinyAperturesAreNotEnlarged()
    {
        var optic = Lens(); var surface = optic.SurfaceGroup.Items[1];
        surface.SemiDiameterDefinesPhysicalAperture = false; surface.PhysicalAperture = null;
        surface.SemiDiameter = 0;
        surface.Geometry = new GridSagGeometry(double.PositiveInfinity, 0, [], 5, 5, .4, .4, .3, -.2,
            false, Enumerable.Repeat(new GridSagPoint(1, 0, 0, 0), 25).ToArray());
        var data = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag, new(Sampling: 9)).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, data.Outcome);
        Assert.Equal(-.5, data.PlotSeries[0].Points.Min(p => p.X), 12);
        Assert.Equal(1.1, data.PlotSeries[0].Points.Max(p => p.X), 12);
        surface.Geometry = new PlaneGeometry(); surface.SemiDiameter = 1e-6;
        data = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, data.Outcome);
        Assert.Equal(1e-6, data.PlotSeries[0].Points.Max(p => p.X), 15);
        surface.SemiDiameter = 0;
        Assert.Equal(AnalysisOutcome.Unavailable, new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag).GenerateData().Outcome);
    }

    [Fact]
    public void PhaseSupportsTheSaved513GridAndInverseGrayWithoutChangingItsValues()
    {
        var optic = Lens();
        var inverse = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Phase,
            new(Sampling: 513, Display: SurfaceMapDisplay.InverseGray)).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, inverse.Outcome);
        var series = Assert.Single(inverse.PlotSeries);
        Assert.Equal(513 * 513, series.Points.Count);
        Assert.Equal(AnalysisColorMap.InverseGray, series.ColorMap);
        foreach (var p in series.Points.Where(p => double.IsFinite(p.Value!.Value)))
            Assert.InRange(p.Value!.Value - (5 + p.X * p.X + 2 * p.Y), -1e-12, 1e-12);
        Assert.Equal(AnalysisOutcome.Unavailable, new SurfaceAnalysis(optic, SurfaceAnalysisKind.Phase, new(Sampling: 514)).GenerateData().Outcome);
        Assert.Equal(AnalysisOutcome.Unavailable, new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag, new(Sampling: 513)).GenerateData().Outcome);
    }

    public static TheoryData<SurfaceAnalysisKind> Kinds => new(Enum.GetValues<SurfaceAnalysisKind>());
    internal static Optic Lens()
    {
        var optic = PolarizationAnalysisIntegrationTests.Plate();
        var surface = optic.SurfaceGroup.Items[1];
        surface.SemiDiameter = 2;
        surface.Geometry = new PolynomialGeometry(new Dictionary<(int, int), double> { [(2, 0)] = .02, [(0, 2)] = .05 });
        surface.InteractionModel = new PhaseInteractionModel(new PolynomialPhaseProfile(new Dictionary<(int, int), double>
            { [(0, 0)] = 10 * Math.PI, [(2, 0)] = 2 * Math.PI, [(0, 1)] = 4 * Math.PI }));
        return optic;
    }

    [Theory, MemberData(nameof(Kinds))]
    public void AllElevenCatalogCommandsComputeRealLocalData(SurfaceAnalysisKind kind)
    {
        var optic = Lens(); var key = SurfaceAnalysis.Key(kind);
        var descriptor = WorkbenchAnalysisCatalog.Descriptors.Single(d => d.CanonicalKey == key);
        Assert.Equal("表面", descriptor.RibbonCommand!.Group);
        var data = new WorkbenchRuntime(optic).BuildAnalysisData(key, new Dictionary<string, string>
        { ["Sampling"] = "33", ["Orientation"] = "X", ["Angle"] = "0" });
        Assert.Equal(AnalysisOutcome.Success, data.Outcome); Assert.NotEmpty(data.Table!.Rows);
        var series = Assert.Single(data.PlotSeries);
        Assert.Equal(AnalysisAxisUnit.Millimeter, series.XUnit);
        foreach (var row in data.Table.Rows)
        {
            var x = double.Parse(row[0], CultureInfo.InvariantCulture);
            var y = double.Parse(row[1], CultureInfo.InvariantCulture);
            var actual = double.Parse(row[2], CultureInfo.InvariantCulture);
            var expected = SurfaceAnalysis.IsPhase(kind)
                ? SurfaceAnalysis.IsSlope(kind) ? 2 * x : 5 + x * x + 2 * y
                : SurfaceAnalysis.IsSlope(kind) ? .04 * x
                : kind is SurfaceAnalysisKind.Curvature or SurfaceAnalysisKind.CurvatureCrossSection
                    ? .04 / (Math.Sqrt(1 + Math.Pow(.04 * x, 2) + Math.Pow(.1 * y, 2)) * (1 + Math.Pow(.04 * x, 2)))
                    : .02 * x * x + .05 * y * y;
            Assert.Equal(expected, actual, 11);
        }
        if (kind == SurfaceAnalysisKind.SagTable)
            Assert.All(data.Table.Rows, row => { Assert.Equal(0, double.Parse(row[0], CultureInfo.InvariantCulture)); Assert.True(double.Parse(row[1], CultureInfo.InvariantCulture) >= 0); });
        var core = new AnalysisCatalog(optic);
        Assert.Contains(key, core.Names); Assert.IsType<SurfaceAnalysis>(core.Create(key));
    }

    [Fact]
    public void ApertureMasksOffsetsSectionsAndRemovalKeepPhysicalCoordinates()
    {
        var optic = Lens(); var surface = optic.SurfaceGroup.Items[1];
        surface.PhysicalAperture = new RectangularAperture(1, .5, 3, 2);
        var data = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag, new(Sampling: 5, OffAxisCoordinates: true)).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, data.Outcome);
        Assert.Equal(-1, data.PlotSeries[0].Points.Min(p => p.X)); Assert.Equal(1, data.PlotSeries[0].Points.Max(p => p.X));
        Assert.All(data.Table!.Rows, row => Assert.InRange(double.Parse(row[0], CultureInfo.InvariantCulture), 2, 4));
        var cut = new SurfaceAnalysis(optic, SurfaceAnalysisKind.SagCrossSection, new(Sampling: 5)).GenerateData();
        Assert.Equal(AnalysisOutcome.Unavailable, cut.Outcome);
        var offAxisCut = new SurfaceAnalysis(optic, SurfaceAnalysisKind.SagCrossSection, new(Sampling: 5, OffAxisCoordinates: true)).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, offAxisCut.Outcome);
        surface.PhysicalAperture = new AnnularAperture(2, .5);
        var annulus = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag, new(Sampling: 9)).GenerateData();
        Assert.True(double.IsNaN(annulus.PlotSeries[0].Points.Single(p => p.X == 0 && p.Y == 0).Value!.Value));
        surface.PhysicalAperture = null; surface.Geometry = new StandardGeometry(10);
        var removed = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag, new(Sampling: 9, Remove: 1)).GenerateData();
        Assert.All(removed.Table!.Rows, row => Assert.Equal(0, double.Parse(row[2], CultureInfo.InvariantCulture), 12));
        var phase = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Phase, new(Sampling: 9, Remove: 1)).GenerateData();
        Assert.Equal(0, phase.PlotSeries[0].Points.Single(p => p.X == 0 && p.Y == 0).Value!.Value, 12);
    }

    [Fact]
    public void OrdinarySurfacesHaveZeroAdditionalPhaseAndInvalidRequestsDoNotInventValues()
    {
        var optic = Lens(); var surface = optic.SurfaceGroup.Items[1];
        surface.InteractionModel = new RefractiveReflectiveInteractionModel();
        var phase = new SurfaceAnalysis(optic, SurfaceAnalysisKind.Phase).GenerateData();
        Assert.Equal(AnalysisOutcome.Success, phase.Outcome);
        Assert.All(phase.Table!.Rows, row => Assert.Equal("0", row[2]));
        surface.InteractionModel = new CoordinateReferenceInteractionModel();
        Assert.Equal(AnalysisOutcome.Unavailable, new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag).GenerateData().Outcome);
        Assert.Equal(AnalysisOutcome.Unavailable, new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag, new(SurfaceIndex: 999)).GenerateData().Outcome);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => new SurfaceAnalysis(optic, SurfaceAnalysisKind.Sag).GenerateData(cancel.Token));
    }

    [Fact]
    public void InputGlyphUsesTheActualJonesOverrideAndScalarModesKeepTheSameTracedTable()
    {
        var optic = PolarizationAnalysisIntegrationTests.Plate(); optic.Polarization = new(false, 1, 0);
        var runtime = new WorkbenchRuntime(optic); var settings = PolarizationAnalysisIntegrationTests.SmallSettings();
        settings["UseSystemPolarization"] = "false"; settings["Jx"] = "1"; settings["Jy"] = "1"; settings["YPhase"] = "90";
        var ellipses = runtime.BuildAnalysisData("Polarization Pupil Map", settings);
        Assert.All(ellipses.PlotSeries.SelectMany(s => s.Points), p =>
        {
            Assert.InRange(p.X, ellipses.PlotOptions!.XMinimum!.Value, ellipses.PlotOptions.XMaximum!.Value);
            Assert.InRange(p.Y, ellipses.PlotOptions.YMinimum!.Value, ellipses.PlotOptions.YMaximum!.Value);
        });
        var input = Assert.IsType<PolarizationInputDiagram>(ellipses.PolarizationInput);
        Assert.All(input.Points, p => Assert.Equal(.5, p.X * p.X + p.Y * p.Y, 12));
        foreach (var display in new[] { "透过率", "椭圆方位" })
        {
            settings["DisplayAs"] = display;
            var map = runtime.BuildAnalysisData("Polarization Pupil Map", settings);
            Assert.Equal(ellipses.Table!.Rows, map.Table!.Rows);
            Assert.Equal(AnalysisSeriesKind.Heatmap, map.PlotSeries[0].Kind);
            if (display == "透过率") Assert.All(map.PlotSeries[0].Points, p => Assert.InRange(p.Value!.Value, 0, 100));
            else Assert.All(map.PlotSeries[0].Points, p => Assert.True(double.IsNaN(p.Value!.Value)));
        }
        Assert.Equal(new(false, 1, 0), optic.Polarization);
        settings["UseSystemPolarization"] = "true";
        var system = runtime.BuildAnalysisData("Polarization Pupil Map", settings);
        Assert.All(system.PolarizationInput!.Points, p => Assert.Equal(0, p.Y));
    }
}

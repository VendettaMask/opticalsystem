using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using AxisUnit = OpticalSystemDesign.Core.Analysis.AnalysisAxisUnit;
using Outcome = OpticalSystemDesign.Core.Analysis.AnalysisOutcome;
using ViewUnit = OpticalSystemDesign.Application.Contracts.AnalysisAxisUnit;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class AfocalAnalysisAuditTests
{
    [Theory]
    [InlineData("Geometric Bitmap Image Analysis", false)]
    [InlineData("Geometric Bitmap Image Analysis", true)]
    [InlineData("Partially Coherent Image Analysis", false)]
    [InlineData("Partially Coherent Image Analysis", true)]
    [InlineData("Extended Diffraction Image Analysis", false)]
    [InlineData("Extended Diffraction Image Analysis", true)]
    public void AfocalImagePipelinesDoNotEnterLengthBasedImagingEvenWithoutIllumination(string analysis, bool illumination)
    {
        var result = new WorkbenchRuntime(Riflescope()).BuildAnalysisData(analysis,
            new Dictionary<string, string> { ["RelativeIllumination"] = illumination.ToString() });
        Assert.Equal(Outcome.NotApplicable, result.Outcome);
        Assert.Equal(ImageSimulationEngine.AfocalImageReason, result.OutcomeReason);
        Assert.Equal("AfocalAngularImageMappingNotImplemented", result.Values[FocalImageDomain.ResultKey]);
        Assert.Empty(result.PlotSeries);
    }

    [Fact]
    public void GeometricImageTracesTheFiniteSurfaceInAnAfocalSystem()
    {
        foreach (var illumination in new[] { false, true })
        {
            var result = new WorkbenchRuntime(Riflescope()).BuildAnalysisData("Geometric Image Analysis",
                new Dictionary<string, string> { ["RelativeIllumination"] = illumination.ToString() });
            Assert.Equal(Outcome.Success, result.Outcome);
            Assert.NotEmpty(result.PlotSeries);
            Assert.All(result.PlotSeries.SelectMany(series => series.Points), point =>
            {
                Assert.True(double.IsFinite(point.X));
                Assert.True(double.IsFinite(point.Y));
            });
        }
    }

    [Fact]
    public void AfocalImageRejectsLengthBasedPixelSizeWithoutChangingSource()
    {
        var optic = Optic.CreateCookeTriplet();
        optic.ImageSpaceAfocal = true;
        var source = ImageSimulationEngine.CreateSourceImage(ImageSimulationSourcePattern.ResolutionTarget, 16, 16);
        var before = source.Values.Cast<double>().ToArray();
        var config = new ImageSimulationConfig { PixelSizeMillimeters = .01, UseRelativeIllumination = false };
        Assert.Throws<AnalysisDataUnavailableException>(() => ImageSimulationEngine.Simulate(optic, source, config));
        Assert.Throws<AnalysisDataUnavailableException>(() => ImageSimulationEngine.GenerateBasis(optic, optic.Wavelengths[0], config));
        Assert.Equal(before, source.Values.Cast<double>());
    }

    [Fact]
    public void FiniteImageSimulationRemainsAvailable()
    {
        var data = new ImageSimulationAnalysis(Optic.CreateCookeTriplet(), new ImageSimulationConfig
        {
            ImageWidth = 16,
            ImageHeight = 16,
            PsfGridRows = 2,
            PsfGridColumns = 2,
            PsfSize = 8,
            NumRays = 4,
            Components = 2,
            Padding = 0,
            FieldHeight = .1,
            DistortionGridSize = 5,
            DistortionPolynomialDegree = 3,
            AberrationMode = "None",
            UseRelativeIllumination = false
        }).GenerateData();
        Assert.Equal(Outcome.Success, data.Outcome);
        Assert.NotEmpty(data.PlotSeries.Single().Points);
    }

    [Fact]
    public void PhysicalRayIntersectionsKeepLengthUnitsWhileGridFieldTangentsAreDimensionless()
    {
        var runtime = new WorkbenchRuntime(Riflescope());
        foreach (var name in new[] { "Single Ray Trace", "Footprint Diagram", "Angle vs Image Height", "Incoherent Irradiance" })
        {
            var data = runtime.BuildAnalysisData(name, new Dictionary<string, string>
            { ["NumRays"] = "8", ["FieldDensity"] = "3", ["ResolutionX"] = "8", ["ResolutionY"] = "8" });
            Assert.Equal(Outcome.Success, data.Outcome);
            Assert.All(data.PlotSeries, s => Assert.Equal(AxisUnit.Millimeter, s.XUnit));
        }
        var grid = runtime.BuildAnalysisData("Grid Distortion", new Dictionary<string, string> { ["GridSize"] = "3" });
        Assert.All(grid.PlotSeries, s => Assert.Equal(AxisUnit.Dimensionless, s.XUnit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManualScalesAndDefocusMetadataUseOnlyTheActiveImageUnit(bool afocal)
    {
        var optic = afocal ? Riflescope() : Optic.CreateCookeTriplet();
        var settings = new SpotDiagramSettings(RayDensity: 2, FieldNumber: 1, WavelengthNumber: 1, PlotScaleMicrometers: .4);
        var data = new List<AnalysisData> { new SpotDiagramAnalysis(optic, settings).GenerateData(),
            new RayFanAnalysis(optic, numPoints: 5, plotScaleMicrometers: .4, fieldNumber: 1, wavelengthNumber: 1).GenerateData() };
        data.AddRange(Enum.GetValues<SpotDiagramVariant>().Select(variant =>
            new SpotDiagramVariantAnalysis(optic, variant, settings).GenerateData()));
        var focus = new ThroughFocusAnalysis(optic, new ThroughFocusSpotSettings(RayDensity: 2,
            FieldNumber: 1, WavelengthNumber: 1, PlotScaleMicrometers: .4, DefocusStepMicrometers: 50, FocusPlaneCount: 3)).GenerateData();
        data.Add(focus);
        foreach (var result in data)
        {
            Assert.Equal(Outcome.Success, result.Outcome);
            Assert.Equal(afocal ? 0 : .4, Convert.ToDouble(result.Values["PlotScaleMicrometers"]));
            Assert.Equal(afocal ? .4 : 0, Convert.ToDouble(result.Values["PlotScaleMilliradians"]));
        }
        Assert.Equal(afocal ? 0 : 50, Convert.ToDouble(focus.Values["DefocusStepMicrometers"]));
        Assert.Equal(afocal ? .05 : 0, Convert.ToDouble(focus.Values["DefocusStepDiopters"]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpreadAndHuygensMtfPublishTheirTrueManualScaleAndPitch(bool afocal)
    {
        var optic = afocal ? Riflescope() : Optic.CreateCookeTriplet();
        var spread = new FftLineEdgeSpreadAnalysis(optic, sampling: 16, gridSize: 32,
            graphScaleMicrometers: .4, wavelengthNumber: 1).GenerateData();
        Assert.Equal(afocal ? 0 : .4, Convert.ToDouble(spread.Values["GraphScaleMicrometers"]));
        Assert.Equal(afocal ? .4 : 0, Convert.ToDouble(spread.Values["GraphScaleMilliradians"]));
        var mtf = new HuygensMtfAnalysis(optic, numRays: 8, imageSize: 16,
            pixelPitchMillimeters: .01, wavelengthNumber: 1, fieldNumber: 1).GenerateData();
        Assert.Equal(afocal ? 0 : .01, Convert.ToDouble(mtf.Values["PixelPitchMillimeters"]));
        Assert.Equal(afocal ? .01 : 0, Convert.ToDouble(mtf.Values["PixelPitchMilliradians"]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImagingParametersDeclareTheActualAngularOrLengthScale(bool afocal)
    {
        var runtime = new WorkbenchRuntime(afocal ? Riflescope() : Optic.CreateCookeTriplet());
        foreach (var analysis in new[] { "Huygens PSF", "Huygens PSF Cross Section", "Huygens MTF" })
            Assert.Contains(afocal ? "mrad" : "µm", runtime.GetAnalysisParameters(analysis).Single(p => p.Key == "ImageDeltaMicrometers").DisplayName);
        foreach (var analysis in new[] { "MTF", "Huygens MTF" })
            Assert.Contains(afocal ? "cycles/mrad" : "cycles/mm", runtime.GetAnalysisParameters(analysis).Single(p => p.Key == "MaximumFrequency").DisplayName);
        var fieldFrequencies = runtime.GetAnalysisParameters("Geometric MTF vs Field")
            .Where(p => p.Key == "SpatialFrequency" || p.Key.StartsWith("Frequency", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(fieldFrequencies);
        Assert.All(fieldFrequencies, p => Assert.Contains(afocal ? "cycles/mrad" : "cycles/mm", p.DisplayName));
    }

    [Theory]
    [InlineData(false, UiLocalization.Chinese)]
    [InlineData(true, UiLocalization.Chinese)]
    [InlineData(false, UiLocalization.English)]
    [InlineData(true, UiLocalization.English)]
    [InlineData(false, UiLocalization.Japanese)]
    [InlineData(true, UiLocalization.Japanese)]
    public async Task PsfFooterUsesTypedExtentAndCentroidWithoutReadingFormattedRows(bool afocal, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            UiLocalization.Apply(language);
            try
            {
                var runtime = new WorkbenchRuntime(afocal ? Riflescope() : Optic.CreateCookeTriplet());
                var settings = new Dictionary<string, string>
                {
                    ["PupilSampling"] = "8",
                    ["ImageSampling"] = "16",
                    ["WavelengthNumber"] = "1",
                    ["FieldNumber"] = "1",
                    ["ImageDeltaMicrometers"] = ".02"
                };
                var raw = runtime.BuildAnalysisData("Huygens PSF", settings);
                var view = WorkbenchMapper.ToAnalysisViewDto(runtime.BuildAnalysisView("Huygens PSF", settings))
                    with
                { PresentationKind = AnalysisPresentationKind.HuygensPsf };
                var summary = Assert.IsType<PsfImageSummaryDto>(view.PsfImageSummary);
                Assert.Equal(afocal ? ViewUnit.Milliradian : ViewUnit.Micrometer, summary.CoordinateUnit);
                var suffix = afocal ? "Milliradians" : "Micrometers";
                Assert.Equal((double)raw.Values["ImageExtent" + suffix], summary.Extent);
                Assert.Equal((double)raw.Values["CentroidX" + suffix], summary.CentroidX);
                var caption = Caption(view);
                Assert.Contains(AnalysisAxisFormatting.FormatValue(summary.Extent, summary.CoordinateUnit, CultureInfo.InvariantCulture), caption);
                Assert.DoesNotContain("µm 平方", caption);
                Assert.Equal(caption, Caption(view with { Rows = [new("像的尺寸", "999999"), new("质心 X", "incorrect")] }));
            }
            finally { UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    private static string Caption(AnalysisViewDto view)
    {
        var footer = (Control)typeof(AnalysisPanel).GetMethod("BuildAnalysisTitleBlock", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [view, new OpticalDocumentSnapshot("test", "test.ZMX", 0, "", false, false, 0, 0, 0, 0, 17, 3, 3), DateTimeOffset.UnixEpoch])!;
        return footer.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text)
            .Single(t => t?.Contains(UiLocalization.Text("质心偏移（相对主光线）"), StringComparison.Ordinal) == true)!;
    }

    [Theory]
    [InlineData(false, "PSF", "BuildFftPsfPlot")]
    [InlineData(true, "PSF", "BuildFftPsfPlot")]
    [InlineData(false, "Huygens PSF", "BuildHuygensPsfPlot")]
    [InlineData(true, "Huygens PSF", "BuildHuygensPsfPlot")]
    public async Task RealPsfControlAxesUseTheTypedSeriesLabel(bool afocal, string analysis, string builder)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var runtime = new WorkbenchRuntime(afocal ? Riflescope() : Optic.CreateCookeTriplet());
            var view = WorkbenchMapper.ToAnalysisViewDto(runtime.BuildAnalysisView(analysis, new Dictionary<string, string>
            {
                ["Sampling"] = "32",
                ["PupilSampling"] = "8",
                ["ImageSampling"] = "16",
                ["ImageDeltaMicrometers"] = ".02",
                ["WavelengthNumber"] = "1",
                ["FieldNumber"] = "1",
                ["FourierSamplingMode"] = "Fixed"
            }));
            Assert.Equal(OpticalSystemDesign.Application.Contracts.AnalysisOutcome.Success, view.Outcome);
            var plot = Assert.IsType<WavefrontSurfaceControl>(typeof(AnalysisPanel).GetMethod(builder, BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [view]));
            Assert.Equal(view.Series.First().XAxisLabel, plot.XAxisLabel);
            Assert.Equal(view.Series.First().YAxisLabel, plot.YAxisLabel);
            Assert.Contains(afocal ? "mrad" : "µm", plot.XAxisLabel);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThroughFocusHeadersUseTypedDefocusEvenWhenPaneTitlesChange(bool afocal)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var runtime = new WorkbenchRuntime(afocal ? Riflescope() : Optic.CreateCookeTriplet());
            var view = WorkbenchMapper.ToAnalysisViewDto(runtime.BuildAnalysisView("Through Focus", new Dictionary<string, string>
            { ["RayDensity"] = "2", ["DefocusStepMicrometers"] = "50", ["FocusPlaneCount"] = "3", ["FieldNumber"] = "1", ["WavelengthNumber"] = "1" }));
            Assert.All(view.PlotPanes, pane => Assert.Equal(afocal ? ViewUnit.Diopter : ViewUnit.Millimeter, pane.DefocusUnit));
            var control = (Control)typeof(AnalysisPanel).GetMethod("BuildThroughFocusSpotPanePlot", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [view.PlotPanes.Select(p => p with { Title = "unparseable" }).ToArray(), view.PlotPaneColumns])!;
            var labels = control.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains(afocal ? "-0.05" : "-50", labels);
            Assert.Contains(afocal ? "+0.05" : "+50", labels);
            Assert.Contains(labels, text => text?.Contains(afocal ? "D  →" : "µm  →", StringComparison.Ordinal) == true);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MatrixSpotCaptionUsesTheActualCoordinateUnit(bool afocal)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            UiLocalization.Apply(UiLocalization.Chinese);
            var runtime = new WorkbenchRuntime(afocal ? Riflescope() : Optic.CreateCookeTriplet());
            var settings = new Dictionary<string, string>
            { ["RayDensity"] = "2", ["FieldNumber"] = "1", ["WavelengthNumber"] = "1", ["PlotScaleMicrometers"] = ".4" };
            var raw = runtime.BuildAnalysisData("Matrix Spot Diagram", settings);
            var view = WorkbenchMapper.ToAnalysisViewDto(runtime.BuildAnalysisView("Matrix Spot Diagram", settings))
                with
            { PresentationKind = AnalysisPresentationKind.MatrixSpot };
            var footer = (Control)typeof(AnalysisPanel).GetMethod("BuildAnalysisTitleBlock", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [view, new OpticalDocumentSnapshot("test", "test.ZMX", 0, "", false, false, 0, 0, 0, 0, 17, 3, 3), DateTimeOffset.UnixEpoch])!;
            var text = string.Join("\n", footer.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
            Assert.Contains(afocal ? "mrad" : "µm", text);
            var scale = (double)raw.Values[afocal ? "ScaleBarMilliradians" : "ScaleBarMicrometers"];
            Assert.Contains("缩放标尺：" + NumericDisplayFormatter.Format(scale), text);
            if (afocal) Assert.DoesNotContain("单位是 µm", text);
        }, CancellationToken.None);
    }

    [Fact]
    public void AfocalIntermediatePhysicalSurfaceKeepsLengthDefocus()
    {
        var optic = Riflescope();
        var surface = optic.SurfaceGroup.Items[2].Number;
        var data = new ThroughFocusAnalysis(optic, new ThroughFocusSpotSettings(RayDensity: 2,
            FieldNumber: 1, WavelengthNumber: 1, SurfaceNumber: surface,
            DefocusStepMicrometers: 50, FocusPlaneCount: 3)).GenerateData();
        Assert.Equal(AxisUnit.Millimeter, data.PlotSeries.Single().XUnit);
        Assert.Equal("mm", data.Values["DefocusUnit"]);
        Assert.Equal(50d, data.Values["DefocusStepMicrometers"]);
        Assert.All(data.PlotPanes!, pane => Assert.Equal(AxisUnit.Millimeter, pane.DefocusUnit));
    }

    private static Optic Riflescope()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal/Afocal Riflescope.ZMX");
            if (File.Exists(path)) return OpticalFormatCatalog.Import(File.ReadAllText(path), ".zmx");
        }
        throw new FileNotFoundException("Bundled afocal diagnostic lens not found.");
    }
}

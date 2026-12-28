using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SpotTitleLayoutTests
{
    private static string? CaptureDirectory => Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SPOT_TITLE_CAPTURE_DIR");

    public static AppBuilder BuildAvaloniaApp()
    {
        var capture = !string.IsNullOrWhiteSpace(CaptureDirectory);
        var builder = AppBuilder.Configure<global::OpticalSystemDesign.App.App>();
        if (capture) builder.UseSkia();
        return builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = !capture });
    }

    [Theory]
    [InlineData("Light", 13)]
    [InlineData("Dark", 18)]
    public async Task FieldTitlesRemainNearTheirFramesAcrossTallShortAndWrappedLayouts(string theme, double fontSize)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SpotTitleLayoutTests));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            using var application = WorkbenchApplication.Create();
            var window = new Window { Width = 980, Height = 900, FontSize = fontSize };
            try
            {
                foreach (var count in new[] { 3, 1, 4, 5, 9, 12 })
                {
                    var series = new AnalysisSeriesDto("X", "Y", [new(-0.01, -0.01), new(0.01, 0.01)],
                        Kind: AnalysisSeriesKind.Scatter, Name: "0.55 µm", LegendKey: "wavelength:0.55", LegendLabel: "0.55 µm",
                        XQuantity: AnalysisAxisQuantity.Coordinate, XUnit: AnalysisAxisUnit.Millimeter,
                        YQuantity: AnalysisAxisQuantity.Coordinate, YUnit: AnalysisAxisUnit.Millimeter);
                    var panes = Enumerable.Range(0, count).Select(index => new AnalysisPlotPaneDto(
                        index == 0 ? "On axis (Y=0 °)" : $"Field {index + 1} (Y={index * 5} °)",
                        [series], new AnalysisPlotOptionsDto(EqualAspect: true))).ToArray();
                    if (count == 9) panes[^1] = panes[^1] with { Title = "Field 9: extended field title that wraps within a narrow cell" };
                    var view = new AnalysisViewDto("Spot Diagram", [], "Layout fixture", [series],
                        new AnalysisPlotOptionsDto(), panes, 3, PresentationKind: AnalysisPresentationKind.SpotDiagram);
                    var originalData = JsonSerializer.Serialize(view);
                    var tabs = Assert.IsAssignableFrom<TabControl>(typeof(AnalysisPanel)
                        .GetMethod("BuildResultContent", BindingFlags.Static | BindingFlags.NonPublic)!
                        .Invoke(null, [view, application.Documents.GetSnapshot(), DateTimeOffset.Now, null]));
                    window.Content = tabs;
                    window.Show();
                    foreach (var (width, height) in new[] { (980, 900), (1400, 360), (420, 280), (980, 900) })
                    {
                        window.Width = width; window.Height = height;
                        Render(window);
                        var plots = tabs.GetVisualDescendants().OfType<AnalysisPlotControl>().ToArray();
                        Assert.Equal(count, plots.Length);
                        var sheet = Assert.Single(tabs.GetVisualDescendants().OfType<UniformDiagramPage>());
                        Assert.False(sheet.HasOverflow);
                        var measures = plots.Select(plot =>
                        {
                            var card = Assert.IsAssignableFrom<Grid>(plot.Parent!.Parent);
                            var title = Assert.Single(card.Children.OfType<TextBlock>());
                            var titleBounds = Bounds(title, window);
                            var frame = ((Rect)typeof(AnalysisPlotControl).GetField("_lastPlot", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .GetValue(plot)!).TransformToAABB(plot.TransformToVisual(window)!.Value);
                            return new { Title = title.Text, TitleBounds = titleBounds, Frame = frame, Gap = frame.Top - titleBounds.Bottom };
                        }).ToArray();
                        if (!string.IsNullOrWhiteSpace(CaptureDirectory))
                        {
                            Directory.CreateDirectory(CaptureDirectory);
                            var name = $"{theme}-{count}-{width}x{height}";
                            using var image = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
                            image.Render(window);
                            image.Save(Path.Combine(CaptureDirectory, name + ".png"), PngBitmapEncoderOptions.Default);
                            File.WriteAllText(Path.Combine(CaptureDirectory, name + ".json"), JsonSerializer.Serialize(measures));
                        }
                        Assert.All(measures, measure =>
                        {
                            Assert.True(measure.Frame.Width > 0);
                            Assert.Equal(measure.Frame.Width, measure.Frame.Height, 5);
                            Assert.InRange(measure.Gap, 0, 40);
                            Assert.True(measure.TitleBounds.Top >= -0.1);
                            var page = Assert.Single(tabs.GetVisualDescendants().OfType<ResponsiveAnalysisPlotHost>()).Child!;
                            var pageBounds = Bounds(page, window);
                            Assert.True(measure.TitleBounds.Right <= pageBounds.Right + 0.1);
                            Assert.True(measure.Frame.Bottom <= pageBounds.Bottom + 0.1);
                        });
                        Assert.Equal(originalData, JsonSerializer.Serialize(view));
                    }
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(266, 1, 1)]
    [InlineData(266, 2, 2)]
    [InlineData(266, 3, 3)]
    [InlineData(266, 4, 2)]
    [InlineData(266, 5, 3)]
    [InlineData(266, 6, 3)]
    [InlineData(266, 7, 4)]
    [InlineData(266, 8, 4)]
    [InlineData(266, 9, 3)]
    [InlineData(1064, 4, 2)]
    [InlineData(1550, 4, 2)]
    public async Task FieldsReflowWithTheirMetricsAndKeepTheSameAxes(int wavelength, int fieldCount, int wideColumns)
    {
        var optic = new Core.Optic("熔石英平凸透镜");
        optic.Aperture.Kind = Core.Apertures.ApertureKind.EntrancePupilDiameter;
        optic.Aperture.Value = 8;
        for (var i = 0; i < fieldCount; i++)
            optic.Fields.Add(new() { Y = i * 9d / Math.Max(1, fieldCount - 1), Weight = 1 });
        int[] wavelengths = wavelength == 1550 ? [808, 940, 1064, 1550] : [wavelength];
        foreach (var nm in wavelengths)
            optic.Wavelengths.Add(new() { Nanometers = nm, Weight = 1, IsPrimary = nm == wavelength });
        optic.SurfaceGroup.ImportLegacySurfaces([
            new() { Thickness = double.PositiveInfinity, Material = "Air", SemiDiameter = 10 },
            new() { Radius = 25, Thickness = 4, Material = "Fused Silica", IsStop = true, SemiDiameter = 5 },
            new() { Thickness = wavelength == 266 ? 47.1 : 52.6, Material = "Air", SemiDiameter = 6 },
            new() { Material = "Air", SemiDiameter = 12 }
        ]);
        var runtime = new WorkbenchRuntime(optic);
        var view = WorkbenchMapper.ToAnalysisViewDto(runtime.BuildAnalysisView("Spot Diagram",
            new Dictionary<string, string> { ["RayDensity"] = "9", ["Reference"] = "主光线", ["UseSymbols"] = "true" }))
            with
        { PresentationKind = AnalysisPresentationKind.SpotDiagram };
        Assert.Equal(fieldCount, view.PlotPanes.Count);
        Assert.All(view.PlotPanes, pane => Assert.Equal(2, pane.Metrics!.Count));
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SpotTitleLayoutTests));
        await session.Dispatch(() =>
        {
            var settings = new AppSettings { FontSize = 13, FontShape = "Bold", DiagramAspectRatio = DiagramSheetLayout.Automatic };
            DisplayTypography.Configure(settings);
            ImageExportResolution.Configure(settings);
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create();
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, settings, "Spot Diagram");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AnalysisPanel).GetField("_initialRunRequested", flags)!.SetValue(panel, true);
            panel.PresentResult(view, app.Documents.GetSnapshot() with { Name = optic.Name }, DateTimeOffset.Now);
            var window = new Window { Width = 1640, Height = 1010, Content = panel };
            try
            {
                window.Show();
                Render(window);
                var sheet = Assert.Single(panel.GetVisualDescendants().OfType<UniformDiagramPage>());
                var grid = Assert.Single(sheet.GetVisualDescendants().OfType<StandardSpotGrid>());
                var plots = grid.GetVisualDescendants().OfType<AnalysisPlotControl>().ToArray();
                Assert.Equal(fieldCount, plots.Length);
                var axes = typeof(AnalysisPlotControl).GetField("_lastRenderedViewport", flags)!;
                var initial = plots.Select(plot => axes.GetValue(plot)).ToArray();
                foreach (var width in new[] { 1640, 1240, 1640 })
                {
                    window.Width = width;
                    Render(window);
                    sheet.ValidateForExport();
                    Assert.Equal(width == 1640 ? 1600 : 1200, sheet.Width);
                    if (width == 1640) Assert.Equal(wideColumns, grid.Columns);
                    else if (fieldCount == 4) Assert.Equal(2, grid.Columns);
                    Assert.Equal(initial, plots.Select(plot => axes.GetValue(plot)).ToArray());
                    var cards = grid.GetVisualDescendants().OfType<TitledSquarePlotCard>().ToArray();
                    Assert.Equal(fieldCount, cards.Length);
                    var rows = cards.Chunk(grid.Columns).ToArray();
                    for (var row = 0; row < rows.Length; row++)
                    {
                        var first = Bounds(rows[row][0], sheet);
                        var last = Bounds(rows[row][^1], sheet);
                        Assert.InRange(Math.Abs((first.Left + last.Right) / 2 - Bounds(grid, sheet).Center.X), 0, 1.5);
                        Assert.All(rows[row], card => Assert.Equal(first.Top, Bounds(card, sheet).Top, 4));
                        if (row > 0) Assert.True(first.Top >= Bounds(rows[row - 1][0], sheet).Bottom);
                    }
                    for (var i = 0; i < cards.Length; i++)
                    {
                        var card = cards[i];
                        var rect = Bounds(card, sheet);
                        Assert.True(rect.Top >= -1 && rect.Bottom <= UniformDiagramPage.PlotHeight + 1);
                        Assert.True(rect.Left >= -1 && rect.Right <= sheet.Width + 1);
                        Assert.True(Bounds(card.Metrics, card).Top >= Bounds(plots[i], card).Bottom - 1);
                        Assert.Equal(2, card.Metrics.GetVisualDescendants().OfType<TextBlock>().Count());
                        Assert.Equal(wavelengths.Select(nm => AnalysisPlotControl.WavelengthColor(nm)),
                            plots[i].Series.Select(AnalysisPlotControl.SeriesColor));
                        for (var j = 0; j < i; j++) Assert.False(rect.Intersects(Bounds(cards[j], sheet)));
                    }
                    if (!string.IsNullOrWhiteSpace(CaptureDirectory))
                    {
                        Directory.CreateDirectory(CaptureDirectory);
                        using var capture = new RenderTargetBitmap(new PixelSize(width, 1010), new Vector(96, 96));
                        capture.Render(window);
                        var suffix = fieldCount == 4 ? "" : $"-{fieldCount}fields";
                        capture.Save(Path.Combine(CaptureDirectory, $"spot-{wavelength}-{width}{suffix}.png"), PngBitmapEncoderOptions.Default);
                        using var exported = panel.CapturePlotImage();
                        ExportImageAssertions.HasCompleteBorder(exported);
                    }
                }
            }
            finally { window.Close(); DisplayTypography.Configure(new()); ImageExportResolution.Configure(new()); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Matrix Spot Diagram", 3)]
    [InlineData("Configuration Matrix Spot Diagram", 1)]
    public async Task MatrixUsesSheetSpaceWithoutReorderingFieldsOrChangingScale(string analysis, int columns)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SpotTitleLayoutTests));
        await session.Dispatch(async () =>
        {
            var settings = new AppSettings { DiagramAspectRatio = DiagramSheetLayout.Automatic };
            DisplayTypography.Configure(settings);
            ImageExportResolution.Configure(settings);
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(SequentialExampleCatalog.Examples.Single(e =>
                e.RelativePath == "Objectives/Double Gauss 28 degree field.zmx").FilePath);
            var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, analysis,
                new Dictionary<string, string> { ["RayDensity"] = "9", ["Reference"] = "主光线", ["UseSymbols"] = "true" }));
            Assert.Equal(AnalysisOutcome.Success, result.View.Outcome);
            Assert.Equal(columns, result.View.PlotPaneColumns);
            Assert.Equal(3 * columns, result.View.PlotPanes.Count);
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, settings, analysis);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AnalysisPanel).GetField("_initialRunRequested", flags)!.SetValue(panel, true);
            panel.PresentResult(result.View, app.Documents.GetSnapshot(), DateTimeOffset.Now);
            var window = new Window { Width = 1640, Height = 1010, Content = panel };
            try
            {
                window.Show();
                Render(window);
                var page = Assert.Single(panel.GetVisualDescendants().OfType<UniformDiagramPage>());
                var plots = page.GetVisualDescendants().OfType<AnalysisPlotControl>().ToArray();
                Assert.Equal(columns * 3, plots.Length);
                var frame = typeof(AnalysisPlotControl).GetField("_lastPlot", flags)!;
                var axes = typeof(AnalysisPlotControl).GetField("_lastRenderedViewport", flags)!;
                var initial = plots.Select(p => axes.GetValue(p)).ToArray();
                var legend = Assert.Single(page.GetVisualDescendants().OfType<StackPanel>(),
                    p => p.Children.Count > 0 && p.Children.All(c => c is CheckBox));
                var firstToggle = Assert.IsType<CheckBox>(legend.Children[0]);
                foreach (var width in new[] { 1640, 1240, 1640 })
                {
                    window.Width = width;
                    Render(window);
                    page.ValidateForExport();
                    Assert.Equal(width == 1640 ? 1600 : 1200, page.Width);
                    Assert.Equal(initial, plots.Select(p => axes.GetValue(p)).ToArray());
                    var fields = page.GetVisualDescendants().OfType<TextBlock>()
                        .Where(label => label.Classes.Contains("interface-text") && label.Parent is Grid &&
                            Grid.GetColumn(label) == 0 && Grid.GetRow(label) > 0).ToArray();
                    Assert.Equal(3, fields.Length);
                    for (var row = 0; row < fields.Length; row++)
                    {
                        var label = fields[row];
                        Assert.EndsWith((row + 1).ToString(), label.Text);
                        Assert.Single(label.TextLayout.TextLines);
                        Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1, label.Text);
                    }
                    var frames = plots.Select(p => ((Rect)frame.GetValue(p)!).TransformToAABB(p.TransformToVisual(page)!.Value)).ToArray();
                    for (var i = 0; i < frames.Length; ++i)
                    {
                        var rect = frames[i];
                        Assert.True(rect.Width > 165, $"Frame {i} is only {rect.Width} wide.");
                        Assert.Equal(rect.Width, rect.Height, 4);
                        Assert.InRange(Math.Abs(rect.Width - frames[0].Width), 0, 1.1);
                        Assert.InRange(rect.Bottom, 0, UniformDiagramPage.PlotHeight);
                        Assert.True(rect.Right < Bounds(legend, page).Left);
                        if (i >= columns)
                        {
                            Assert.Equal(frames[i - columns].Center.X, rect.Center.X, 2);
                            Assert.True(frames[i - columns].Bottom < rect.Top);
                        }
                        if (i % columns != 0) Assert.True(frames[i - 1].Right < rect.Left);
                    }
                    Assert.True(Bounds(legend, page).Right > page.Width - 20);
                    if (columns > 1) Assert.True(frames[columns - 1].Right - frames[0].Left > page.Width * .63);
                    if (width == 1240) Assert.False(firstToggle.IsChecked);
                    firstToggle.IsChecked = true;
                    Render(window);
                    if (!string.IsNullOrWhiteSpace(CaptureDirectory))
                    {
                        Directory.CreateDirectory(CaptureDirectory);
                        using var bitmap = panel.CapturePlotImage(1);
                        bitmap.Save(Path.Combine(CaptureDirectory, $"matrix-{columns}cols-{page.Width}.png"), PngBitmapEncoderOptions.Default);
                    }
                    firstToggle.IsChecked = false;
                    Render(window);
                }
            }
            finally { window.Close(); DisplayTypography.Configure(new()); ImageExportResolution.Configure(new()); }
        }, CancellationToken.None);
    }

    private static Rect Bounds(Control control, Visual relativeTo) => new Rect(control.Bounds.Size)
        .TransformToAABB(control.TransformToVisual(relativeTo)!.Value);

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    }
}

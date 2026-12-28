using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class AnalysisAxisFontTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    public static AppBuilder BuildAvaloniaApp() => LaboratoryPresentationTests.BuildAvaloniaApp();

    [Fact]
    public void LegacySettingsAndResetUseLargerAxesWithoutChangingBodySize()
    {
        using var directory = new ReportTestDirectory();
        var path = Path.Combine(directory.Path, "settings.json");
        File.WriteAllText(path, """{"FontSize":19}""");
        var settings = AppSettings.Load(path);
        Assert.Equal(22, settings.AnalysisAxisFontSize);
        Assert.Equal(19, settings.FontSize);
        foreach (var (value, expected) in new[] { (double.NaN, 22), (-1d, 9), (100d, 32) })
        {
            settings.AnalysisAxisFontSize = value;
            settings.NormalizeDisplaySettings();
            Assert.Equal(expected, settings.AnalysisAxisFontSize);
        }
        settings.ResetDisplaySettings();
        Assert.Equal(22, settings.AnalysisAxisFontSize);
    }

    [Fact]
    public async Task PreviewIsLocalAndSaveFailureRestoresTheOriginalSize()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisAxisFontTests));
        await session.Dispatch(() =>
        {
            using var directory = new ReportTestDirectory();
            const string key = "OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY";
            var oldPath = Environment.GetEnvironmentVariable(key);
            var settings = new AppSettings { AnalysisAxisFontSize = 18 };
            DisplayTypography.Configure(settings);
            UiLocalization.InstallGlobalHooks();
            UiLocalization.Apply(UiLocalization.Chinese);
            var window = new DisplaySettingsWindow(settings) { Height = 770 };
            window.SelectPage(OptionsPage.Font);
            try
            {
                window.Show();
                Tick(window);
                var number = window.GetVisualDescendants().OfType<NumericUpDown>().Single(c => c.Name == "AnalysisAxisFontSize");
                var preview = window.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Name == "AnalysisAxisPreview");
                var save = (Button)typeof(DisplaySettingsWindow).GetField("_save", Private)!.GetValue(window)!;
                Assert.Equal(18m, number.Value);
                number.Value = 22;
                Assert.Equal(22, preview.FontSize);
                Assert.Equal(18, DisplayTypography.AnalysisAxisFontSize);
                var blocked = Path.Combine(directory.Path, "blocked");
                File.WriteAllText(blocked, "file");
                Environment.SetEnvironmentVariable(key, blocked);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(18, settings.AnalysisAxisFontSize);
                Assert.True(window.IsVisible);
                typeof(DisplaySettingsWindow).GetMethod("ResetControls", Private)!.Invoke(window, null);
                Assert.Equal(22m, number.Value);
                Assert.Equal(22, preview.FontSize);
                preview.BringIntoView();
                Tick(window);
                using var shot = window.CaptureRenderedFrame()!;
                Capture(shot, "settings.png");
                number.Value = 16;
                Environment.SetEnvironmentVariable(key, directory.Path);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var saved = AppSettings.Load(Path.Combine(directory.Path, "settings.json"));
                Assert.Equal(16, saved.AnalysisAxisFontSize);
                Assert.Equal(13, saved.FontSize);
            }
            finally
            {
                window.Close();
                Environment.SetEnvironmentVariable(key, oldPath);
                DisplayTypography.Configure(new());
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AxisSizeOnlyRepaintsTheSameFftPsfAndMatchesReportPixels()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisAxisFontTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            DisplayTypography.Configure(new() { AnalysisAxisFontSize = 16 });
            ImageExportResolution.Configure(new());
            using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(DoubleGaussSfrTests.StandardLens);
            var snapshot = app.Documents.GetSnapshot();
            var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, "PSF",
                new Dictionary<string, string> { ["Sampling"] = "64 x 64", ["DisplayAs"] = "伪彩色" }));
            Assert.Equal(AnalysisOutcome.Success, result.View.Outcome);
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new(), "PSF");
            typeof(AnalysisPanel).GetField("_initialRunRequested", Private)!.SetValue(panel, true);
            var time = DateTimeOffset.Now;
            panel.PresentResult(result.View, snapshot, time);
            var window = new Window { Width = 1800, Height = 940, Content = panel };
            try
            {
                window.Show();
                Tick(window);
                var plot = Assert.Single(panel.GetVisualDescendants().OfType<WavefrontSurfaceControl>());
                var bounds = plot.PlanarPlotBounds;
                Assert.True(bounds.Width > 500);
                Assert.Equal(bounds.Width, bounds.Height, 6);
                using var standard = window.CaptureRenderedFrame()!;
                using var png = panel.CapturePlotImage();
                Capture(png, "fft-psf-16.png");
                DisplayTypography.Configure(new());
                Tick(window);
                using var enlarged = window.CaptureRenderedFrame()!;
                Assert.False(Pixels(standard).SequenceEqual(Pixels(enlarged)));
                Assert.Same(plot, Assert.Single(panel.GetVisualDescendants().OfType<WavefrontSurfaceControl>()));
                Assert.Same(result.View.Series[0], plot.Series);
                Assert.Equal(13, DisplayTypography.FontSize);
                using var larger = panel.CapturePlotImage();
                Assert.Equal(png.PixelSize, larger.PixelSize);
                Assert.False(ExportImageAssertions.FramePixels(png).SequenceEqual(ExportImageAssertions.FramePixels(larger)));
                Capture(larger, "fft-psf-22.png");
                var host = new Border();
                window.Content = host;
                Tick(window);
                using var directory = new ReportTestDirectory();
                var files = await new ReportImageRenderer(host).WriteAsync(
                    new(result, null, snapshot, time, result.View.Name), directory.Path, "axis-size", CancellationToken.None);
                using var report = new Bitmap(Path.Combine(directory.Path, Assert.Single(files)));
                Assert.Equal(ExportImageAssertions.FramePixels(larger), ExportImageAssertions.FramePixels(report));
                Assert.Equal(snapshot, app.Documents.GetSnapshot());
            }
            finally { window.Close(); DisplayTypography.Configure(new()); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DefaultSizeFitsSixRealRayFanPanes()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisAxisFontTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            var settings = new AppSettings();
            DisplayTypography.Configure(settings);
            ImageExportResolution.Configure(settings);
            using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(DoubleGaussSfrTests.StandardLens);
            var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Ray Fan",
                new Dictionary<string, string> { ["NumberOfRays"] = "64", ["WavelengthNumber"] = "所有" }));
            Assert.Equal(AnalysisOutcome.Success, result.View.Outcome);
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, settings, "Ray Fan");
            typeof(AnalysisPanel).GetField("_initialRunRequested", Private)!.SetValue(panel, true);
            panel.PresentResult(result.View, app.Documents.GetSnapshot(), DateTimeOffset.Now);
            var window = new Window { Width = 1640, Height = 1010, Content = panel };
            try
            {
                window.Show();
                foreach (var width in new[] { 1640, 1240 })
                {
                    window.Width = width;
                    Tick(window);
                    Assert.Equal(22, DisplayTypography.AnalysisAxisFontSize);
                    var plots = panel.GetVisualDescendants().OfType<AnalysisPlotControl>().ToArray();
                    Assert.Equal(6, plots.Length);
                    using var image = panel.CapturePlotImage(1);
                    Capture(image, $"ray-fan-{image.PixelSize.Width}.png");
                    foreach (var plot in plots)
                    {
                        var area = (Rect)typeof(AnalysisPlotControl).GetField("_lastPlot", Private)!.GetValue(plot)!;
                        Assert.True(area.Width > 64 && area.Height > 64, area.ToString());
                        Assert.True(new Rect(plot.Bounds.Size).Contains(area));
                        foreach (var name in new[] { "_xTickLabelBounds", "_yTickLabelBounds" })
                        {
                            var labels = (List<Rect>)typeof(AnalysisPlotControl).GetField(name, Private)!.GetValue(plot)!;
                            Assert.All(labels, rect => Assert.True(new Rect(plot.Bounds.Size).Contains(rect), rect.ToString()));
                        }
                    }
                }
            }
            finally { window.Close(); DisplayTypography.Configure(new()); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CurvesKeepTheirRangeAndLabelsStayInsideTheSheet()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisAxisFontTests));
        await session.Dispatch(() =>
        {
            var series = new AnalysisSeriesDto("X", "Y", [new(-202.001, -202.001), new(205.182, 205.182)],
                XUnit: AnalysisAxisUnit.Micrometer, YUnit: AnalysisAxisUnit.Micrometer);
            var plot = new AnalysisPlotControl { Series = [series], PlotOptions = new(ShowLegend: false) };
            var window = new Window { Width = 760, Height = 440, Content = plot };
            try
            {
                window.Show();
                object? viewport = null;
                double lastHeight = 0;
                foreach (var size in new[] { 9, 16, 22, 32 })
                {
                    DisplayTypography.Configure(new() { AnalysisAxisFontSize = size });
                    Tick(window);
                    var current = typeof(AnalysisPlotControl).GetField("_lastRenderedViewport", Private)!.GetValue(plot);
                    viewport ??= current;
                    Assert.NotNull(current);
                    Assert.Equal(viewport, current);
                    var xs = Labels("_xTickLabelBounds");
                    var ys = Labels("_yTickLabelBounds");
                    Assert.True(xs.Count >= 2 && ys.Count >= 2);
                    Assert.True(xs[0].Height > lastHeight);
                    lastHeight = xs[0].Height;
                    var occupied = new List<Rect>();
                    foreach (var rect in xs.Concat(ys))
                    {
                        Assert.True(new Rect(plot.Bounds.Size).Contains(rect), rect.ToString());
                        Assert.DoesNotContain(occupied, other => other.Intersects(rect));
                        occupied.Add(rect);
                    }
                    using var shot = window.CaptureRenderedFrame()!;
                    Capture(shot, $"curve-{size}.png");
                }
                List<Rect> Labels(string name) => (List<Rect>)typeof(AnalysisPlotControl).GetField(name, Private)!.GetValue(plot)!;
            }
            finally { window.Close(); DisplayTypography.Configure(new()); }
        }, CancellationToken.None);
    }

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static byte[] Pixels(Bitmap image)
    {
        using var stream = new MemoryStream();
        image.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    private static void Capture(Bitmap image, string name)
    {
        var directory = Environment.GetEnvironmentVariable("OPTICAL_AXIS_FONT_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        image.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
    }
}

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SurfacePhaseExampleWindowTests
{
    [Theory]
    [InlineData("Achromatic singlet", 2, 65, Dto.ScalarMapDisplay.InverseGray)]
    [InlineData("Reflection hologram", 1, 65, Dto.ScalarMapDisplay.Surface)]
    [InlineData("Transmission hologram", 1, 513, Dto.ScalarMapDisplay.InverseGray)]
    public async Task NativePhaseWindowUsesItsSavedSurfaceGridAndActualPhase(string name, int surface, int sampling, Dto.ScalarMapDisplay display)
    {
        var (example, saved) = Saved(name);
        var descriptor = saved.Descriptor([]);
        Assert.Equal(WorkspaceDocumentTypes.Analysis, descriptor.TypeId);
        Assert.Equal("Surface Phase", descriptor.AnalysisName);
        Assert.Equal("相位", descriptor.Title);
        Assert.Equal(surface.ToString(), descriptor.Settings!["SurfaceIndex"]);
        Assert.Equal(sampling.ToString(), descriptor.Settings["Sampling"]);
        Assert.Equal("1", descriptor.Settings["WavelengthNumber"]);
        using var app = WorkbenchApplication.Create();
        await app.Documents.OpenAsync(example.FilePath);
        var revision = app.Events.Revision;
        var result = await app.Analyses.RunAsync(new(saved.Id!.Value, 1, saved.Kind, descriptor.Settings));
        Assert.Equal(Dto.AnalysisOutcome.Success, result.View.Outcome);
        Assert.Equal(display, result.View.SurfaceDisplay);
        var series = Assert.Single(result.View.Series);
        Assert.Equal(sampling * sampling, series.Points.Count);
        Assert.Equal(Dto.AnalysisAxisUnit.Wave, series.ValueUnit);
        Assert.Equal(display == Dto.ScalarMapDisplay.InverseGray ? Dto.AnalysisColorMap.InverseGray : Dto.AnalysisColorMap.Viridis, series.ColorMap);
        Assert.Contains(series.Points, p => p.Value is double v && double.IsNaN(v)); // Original circular aperture stays masked.
        var valid = series.Points.Where(p => p.Value.HasValue && double.IsFinite(p.Value.Value)).ToArray();
        Assert.True(valid.Max(p => p.Value) > valid.Min(p => p.Value));
        // Independent formulas from the original Binary-2 coefficients and the
        // two construction-beam distances, without calling the phase evaluator.
        foreach (var p in valid)
        {
            var radius2 = p.X * p.X + p.Y * p.Y;
            var u = radius2 / (30 * 30);
            var expected = name == "Achromatic singlet"
                ? (-2993.832387049 * u + 1135.544608547 * u * u - 59.321054543 * u * u * u) / (2 * Math.PI)
                : -(Math.Sqrt(radius2 + 100 * 100) + Math.Sqrt(radius2 + 200 * 200)) / .00055;
            Assert.InRange(p.Value!.Value - expected, -1e-7, 1e-7);
        }
        Assert.Equal(revision, app.Events.Revision);
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task RestoredWindowsRenderAtOriginalSamplingAndExportInWideAndNarrowPanes(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            var window = new Window { Width = 1000, Height = 850 };
            try
            {
                foreach (var name in new[] { "Achromatic singlet", "Reflection hologram", "Transmission hologram" })
                {
                    var (example, saved) = Saved(name);
                    await app.Documents.OpenAsync(example.FilePath);
                    using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                        new AppSettings(), saved.Kind, initialSettings: saved.Descriptor([]).Settings, rememberSettings: false);
                    window.Content = panel; window.Show(); Tick(window);
                    Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                    var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                    Assert.Equal(Dto.AnalysisOutcome.Success, view.Outcome);
                    var plot = Assert.Single(panel.GetVisualDescendants().OfType<WavefrontSurfaceControl>());
                    Assert.True(plot.HasRenderableGrid);
                    if (name != "Reflection hologram")
                    { Assert.Equal(Colors.White, plot.PlotColor(0)); Assert.Equal(Colors.Black, plot.PlotColor(1)); }
                    using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                    var directory = Environment.GetEnvironmentVariable("OPTICAL_SURFACE_PHASE_EXAMPLE_CAPTURE_DIR");
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                        image.Save(Path.Combine(directory, theme + "-" + name + "-export.png"), PngBitmapEncoderOptions.Default);
                    }
                    foreach (var size in new[] { (1000, 850), (460, 560) })
                    {
                        window.Width = size.Item1; window.Height = size.Item2; Tick(window);
                        Assert.True(plot.HasRenderableGrid);
                        if (!string.IsNullOrEmpty(directory))
                        {
                            using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
                            frame.Save(Path.Combine(directory, theme + "-" + name + "-" + size.Item1 + ".png"), PngBitmapEncoderOptions.Default);
                        }
                    }
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    private static (SequentialExample Example, ExampleWorkspaceWindow Window) Saved(string name)
    {
        var example = SequentialExampleCatalog.Examples.Single(x => Path.GetFileNameWithoutExtension(x.FilePath).Equals(name, StringComparison.OrdinalIgnoreCase));
        return (example, Assert.Single(Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout), w => w.Kind == "Surface Phase"));
    }
    private static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) =>
        (pane.Windows ?? []).Concat((pane.Children ?? []).SelectMany(Windows));
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

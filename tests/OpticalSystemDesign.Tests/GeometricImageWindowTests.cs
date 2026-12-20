using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class GeometricImageWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "ja-JP")]
    [InlineData("Pixel", "en-US")]
    [InlineData("Lumen", "zh-CN")]
    [InlineData("Isekai", "en-US")]
    public async Task RealSavedImagesRenderAndExportAtWideAndNarrowSizes(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(GeometricImageWindowTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            var window = new Window { Width = 1000, Height = 850 };
            try
            {
                foreach (var name in new[] { "MEMS DLL Sample", "Scanning mirror" })
                {
                    var example = SequentialExampleCatalog.Examples.Single(x => Path.GetFileNameWithoutExtension(x.FilePath).Equals(name, StringComparison.OrdinalIgnoreCase));
                    await app.Documents.OpenAsync(example.FilePath);
                    var saved = Assert.Single(Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout), x => x.Kind == "Geometric Image Analysis");
                    using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new AppSettings(),
                        saved.Kind, initialSettings: saved.Descriptor([]).Settings, rememberSettings: false);
                    window.Content = panel; window.Show(); Tick(window);
                    Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                    var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                    Assert.Equal(Dto.AnalysisOutcome.Success, view.Outcome);
                    using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                    var output = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_GIA_CAPTURE_DIR");
                    if (!string.IsNullOrEmpty(output))
                    {
                        Directory.CreateDirectory(output);
                        image.Save(Path.Combine(output, theme + "-" + name + "-export.png"), PngBitmapEncoderOptions.Default);
                    }
                    foreach (var size in new[] { (1000, 850), (460, 560) })
                    {
                        window.Width = size.Item1; window.Height = size.Item2; Tick(window);
                        if (!string.IsNullOrEmpty(output) && theme == "Light")
                        {
                            using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
                            frame.Save(Path.Combine(output, theme + "-" + name + "-" + size.Item1 + ".png"), PngBitmapEncoderOptions.Default);
                        }
                    }
                    if (name == "MEMS DLL Sample")
                    {
                        var host = (Border)typeof(AnalysisPanel).GetField("_settingsHost", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                        var controls = (Dictionary<string, Control>)typeof(AnalysisPanel).GetField("_parameterControls", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                        foreach (var key in new[] { "SourceDistribution", "RotationDegrees", "OddParity", "UsePolarization", "NA", "TotalWatts", "Reference", "PixelInterpolation", "RemoveVignettingFactors", "DeleteVignetted" })
                            Assert.True(controls.ContainsKey(key), key);
                        Assert.False(controls.ContainsKey("NumRays")); // Kernel controls must not masquerade as direct-trace inputs.
                        host.IsVisible = true;
                        foreach (var size in new[] { (1000, 850), (460, 560) })
                        {
                            window.Width = size.Item1; window.Height = size.Item2; Tick(window);
                            var scroll = host.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "AnalysisParameterScroll");
                            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1,
                                $"{theme} {size.Item1}: settings extent {scroll.Extent.Width} exceeds viewport {scroll.Viewport.Width}");
                            foreach (var key in new[] { "SourceFile", "NA", "Reference", "RotationDegrees" })
                            {
                                var control = controls[key]; var grid = Assert.IsType<Grid>(control.Parent);
                                var label = grid.Children.OfType<TextBlock>().First(t => Grid.GetRow(t) == Grid.GetRow(control) && Grid.GetColumn(t) == 0);
                                Assert.True(label.Bounds.Width >= 100, key + " label width");
                                Assert.True(control.Bounds.Width >= 80, key + " input width");
                                Assert.True(label.Bounds.Right <= control.Bounds.Left + 1, key + " label overlaps input");
                            }
                            if (!string.IsNullOrEmpty(output))
                            {
                                using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
                                frame.Save(Path.Combine(output, theme + "-settings-" + size.Item1 + ".png"), PngBitmapEncoderOptions.Default);
                            }
                            scroll.Offset = new Vector(0, scroll.Extent.Height); Tick(window);
                            if (!string.IsNullOrEmpty(output) && theme == "Light")
                            {
                                using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
                                frame.Save(Path.Combine(output, theme + "-settings-bottom-" + size.Item1 + ".png"), PngBitmapEncoderOptions.Default);
                            }
                            scroll.Offset = Vector.Zero;
                        }
                        host.IsVisible = false;
                    }
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    private static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) =>
        (pane.Windows ?? []).Concat((pane.Children ?? []).SelectMany(Windows));
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

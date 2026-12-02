using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Analysis;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SurfaceCoatingPhaseWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "ja-JP")]
    [InlineData("Pixel", "en-US")]
    [InlineData("Lumen", "en-US")]
    [InlineData("Isekai", "en-US")]
    public async Task SavedMirrorPhaseWindowAndExportUseTheCorrectFieldConvention(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceCoatingPhaseWindowTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            var settingsPath = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY");
            using var files = new CameraSensorFileTests.TemporaryFiles();
            Environment.SetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY", files.Path("settings"));
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            var path = Path.Combine(AppContext.BaseDirectory, "Examples", "Sequential", "Zoom systems", "Mirror zoom.zmx");
            await app.Documents.OpenAsync(path);
            static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) =>
                pane.Windows ?? pane.Children!.SelectMany(Windows).ToArray();
            var saved = Windows(SequentialExampleWorkspace.ForDocument(path)!.Layout).Single(w => w.Kind == SurfaceCoatingAnalysis.Phase);
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new AppSettings(),
                SurfaceCoatingAnalysis.Phase, initialSettings: saved.Descriptor([]).Settings, rememberSettings: false);
            var window = new Window { Width = 1000, Height = 850, Content = panel };
            try
            {
                window.Show(); Tick(window); Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
                Assert.Equal(Dto.AnalysisOutcome.Success, view.Outcome);
                Assert.Equal(2, view.Series.Count); Assert.Equal(361, view.Table!.Rows.Count);
                Assert.InRange(view.Series[0].Points[0].Y, 163, 165);
                Assert.InRange(view.Series[1].Points[^1].Y, 0, 5);
                Assert.Equal(view.Series[0].Points[0].Y, view.Series[1].Points[0].Y, 12);
                var output = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_PHASE_CAPTURE_DIR");
                if (!string.IsNullOrEmpty(output))
                {
                    Directory.CreateDirectory(output);
                    using var frame = window.CaptureRenderedFrame(); frame!.Save(Path.Combine(output, theme + "-phase-window.png"), PngBitmapEncoderOptions.Default);
                    using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                    image.Save(Path.Combine(output, theme + "-phase-export.png"), PngBitmapEncoderOptions.Default);
                }
                Assert.Equal("Phase convention", UiLocalization.Text("Phase convention", UiLocalization.English));
                Assert.Equal("相位约定", UiLocalization.Text("Phase convention", UiLocalization.Chinese));
                Assert.Equal("位相規約", UiLocalization.Text("Phase convention", UiLocalization.Japanese));
            }
            finally { window.Close(); UiLocalization.Apply(previous); Environment.SetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY", settingsPath); }
        }, CancellationToken.None);
    }

    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

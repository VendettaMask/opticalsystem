using System.Reflection;
using Avalonia;
using Avalonia.Automation;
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
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Analysis;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SurfaceAnalysisWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "ja-JP")]
    [InlineData("Pixel", "en-US")]
    [InlineData("Lumen", "zh-CN")]
    [InlineData("Isekai", "en-US")]
    public async Task RealSurfaceMenuRunsAllElevenAndExportsEachDisplayMode(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            var settingsPath = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY");
            using var files = new CameraSensorFileTests.TemporaryFiles();
            Environment.SetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY", files.Path("settings"));
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create("cooke");
            var menu = WorkbenchAnalysisCatalog.RibbonMenus.Single(m => m.Group == "表面");
            var actions = new ActionManager(); var invoked = new List<string>();
            foreach (var command in WorkbenchAnalysisCatalog.RibbonCommands)
                actions.Register(command.Id, command.Label, command.Group, () => invoked.Add(command.Id));
            var button = MainWindow.BuildAnalysisMenuButton(menu, actions);
            button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            button.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            var window = new Window { Width = 1000, Height = 850, Content = button };
            try
            {
                window.Show(); Tick(window);
                var flyout = Assert.IsType<MenuFlyout>(button.Flyout); flyout.ShowAt(button); Tick(window); Capture(window, theme + "-menu"); flyout.Hide();
                foreach (var kind in Enum.GetValues<SurfaceAnalysisKind>())
                {
                    var descriptor = WorkbenchAnalysisCatalog.Descriptors.Single(d => d.CanonicalKey == SurfaceAnalysis.Key(kind));
                    flyout.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetAutomationId(i) == "ribbon-" + descriptor.RibbonCommand!.Id)
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.Equal(descriptor.RibbonCommand!.Id, invoked[^1]);
                    using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new AppSettings(),
                        descriptor.DisplayName, initialSettings: new Dictionary<string, string> { ["Sampling"] = "33" }, rememberSettings: false);
                    window.Content = panel; Tick(window); Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                    var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
                    Assert.Equal(Dto.AnalysisOutcome.Success, view.Outcome); Assert.NotEmpty(view.Table!.Rows);
                    Assert.Equal(descriptor.PresentationKind, view.PresentationKind);
                    if (kind == SurfaceAnalysisKind.SagTable)
                        Assert.Equal(1, panel.GetVisualDescendants().OfType<AnalysisResultTabs>().Single().SelectedIndex);
                    else if (kind == SurfaceAnalysisKind.Sag)
                    {
                        Assert.True(panel.GetVisualDescendants().OfType<WavefrontSurfaceControl>().Single().HasRenderableGrid);
                        using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                    }
                    Capture(window, theme + "-" + kind);
                }
                foreach (var display in new[] { "伪彩色", "灰度", "等高线", "表面" })
                {
                    using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new AppSettings(),
                        "Surface Sag", initialSettings: new Dictionary<string, string> { ["Sampling"] = "33", ["DisplayAs"] = display }, rememberSettings: false);
                    window.Content = panel; Tick(window); Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                    Assert.True(panel.GetVisualDescendants().OfType<WavefrontSurfaceControl>().Single().HasRenderableGrid);
                    using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                    Capture(window, theme + "-display-" + display);
                    window.Width = 460; window.Height = 560; Tick(window); Capture(window, theme + "-narrow-" + display);
                    window.Width = 1000; window.Height = 850;
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); Environment.SetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY", settingsPath); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("偏振椭圆")]
    [InlineData("透过率")]
    [InlineData("椭圆方位")]
    public async Task PolarizationInputIsInsideTheDrawingAndExport(string display)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            var settings = PolarizationAnalysisIntegrationTests.SmallSettings();
            settings["DisplayAs"] = display; settings["UseSystemPolarization"] = "false"; settings["Jx"] = "1"; settings["Jy"] = "1";
            using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new AppSettings(),
                "Polarization Pupil Map", initialSettings: settings, rememberSettings: false);
            var window = new Window { Width = 1000, Height = 850, Content = panel };
            try
            {
                window.Show(); Tick(window); Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                var glyph = panel.GetVisualDescendants().OfType<PolarizationInputControl>().Single();
                Assert.All(glyph.Points, p => Assert.Equal(p.X, p.Y, 12));
                var page = glyph.GetVisualAncestors().OfType<UniformDiagramPage>().Single();
                Assert.True(glyph.Bounds.Width > 0); Assert.True(glyph.Bounds.Height > 0);
                Assert.True(page.IsVisualAncestorOf(glyph));
                using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                var output = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SURFACE_CAPTURE_DIR");
                if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); image.Save(Path.Combine(output, "pupil-export-" + display + ".png"), PngBitmapEncoderOptions.Default); }
                Capture(window, "pupil-" + display);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void Capture(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SURFACE_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory); using var image = window.CaptureRenderedFrame();
        image!.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

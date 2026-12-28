using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class CoatingLibraryPanelTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData(OpticalWorkbenchMode.Sequential)]
    [InlineData(OpticalWorkbenchMode.NonSequential)]
    public async Task DatabaseRibbonOpensOneLibraryPerWorkspace(OpticalWorkbenchMode mode)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CoatingLibraryPanelTests));
        await session.Dispatch(async () =>
        {
            using var temp = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(mode);
            var previous = UiLocalization.CurrentLanguage;
            var previousTheme = ThemeRegistry.FromActualVariant(Avalonia.Application.Current!.ActualThemeVariant);
            var settings = new AppSettings { Theme = "Light", Language = "zh-CN", WorkbenchMode = mode.ToString(), WindowWidth = 1350, WindowHeight = 880 };
            var main = new MainWindow(settings, app, new WorkspaceSessionStore(temp.Path("workspace")));
            void Tick() { Dispatcher.UIThread.RunJobs(); main.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            try
            {
                var ready = false;
                main.StartupCompleted += (_, _) => ready = true;
                main.Show();
                for (int i = 0; i < 500 && !ready; i++) { await Task.Delay(10); Tick(); }
                Assert.True(ready);
                var ribbon = main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                ribbon.SelectedItem = ribbon.Items.OfType<TabItem>().Single(t => AutomationProperties.GetName(t) == "数据库");
                Tick();
                var button = ribbon.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-show-coating-library");
                Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
                CoatingLibraryPanel Open()
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tick();
                    return main.GetVisualDescendants().OfType<CoatingLibraryPanel>().Single();
                }
                var panel = Open();
                await panel.Pending;
                await panel.Pending;
                Tick();
                Assert.True(panel.Plot.HasData);
                Assert.Same(panel, Open());
                if (Environment.GetEnvironmentVariable("OSD_COATING_DB_CAPTURE") is { } folder)
                {
                    using var frame = main.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(folder, mode + "-workspace.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally
            {
                main.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, previousTheme.SettingsValue);
                UiLocalization.Apply(previous);
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", 1210)]
    [InlineData("Dark", 760)]
    [InlineData("Pixel", 1050)]
    [InlineData("Lumen", 890)]
    [InlineData("Isekai", 1250)]
    public async Task BrowserResamplesAndInvalidatesStaleData(string theme, int width)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(CoatingLibraryPanelTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            var settings = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY");
            var previousTheme = ThemeRegistry.FromActualVariant(Avalonia.Application.Current!.ActualThemeVariant);
            using var temp = new CameraSensorFileTests.TemporaryFiles();
            Environment.SetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY", temp.Path("settings"));
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply("zh-CN");
            using var app = WorkbenchApplication.Create();
            using var panel = new CoatingLibraryPanel(app, new(temp.Path("library"), CoatingLibraryTests.Examples));
            var window = new Window { Width = width, Height = 710, Content = panel };
            T Find<T>(string name) where T : Control => panel.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task Ready()
            {
                for (int i = 0; i < 12; i++)
                {
                    Tick();
                    var current = panel.Pending;
                    await current;
                    Tick();
                    if (current == panel.Pending) break;
                }
            }
            void Capture(string suffix)
            {
                var dir = Environment.GetEnvironmentVariable("OSD_COATING_DB_CAPTURE");
                if (string.IsNullOrEmpty(dir)) return;
                using var frame = window.CaptureRenderedFrame();
                frame!.Save(Path.Combine(dir, theme + suffix + ".png"), PngBitmapEncoderOptions.Default);
            }
            try
            {
                window.Show();
                await Ready();
                Assert.True(panel.Plot.HasData, Find<TextBlock>("CoatingMessage").Text);
                Assert.Equal(width < 940, Find<ComboBox>("CoatingSelector").IsVisible);
                Assert.True(panel.Plot.Bounds.Width > 460);
                Capture("-spectrum");
                Find<TextBox>("CoatingSearch").Text = "BLUENOTCH";
                await Ready();
                Assert.False(Find<TextBox>("CoatingAngle").IsEnabled);
                var probe = Find<TextBox>("CoatingProbe");
                probe.Text = "451.125";
                Assert.False(panel.Plot.HasData);
                Find<Button>("CoatingCalculate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Ready();
                var data = panel.Plot.DisplayData!;
                var query = data.Average.Single(p => p.WavelengthNanometers == 451.125);
                Assert.Contains((100 * query.Power.Transmittance).ToString("0.0000"), Find<TextBlock>("CoatingReadoutT").Text);
                Capture("-table-source");
                var tabs = panel.GetVisualDescendants().OfType<TabControl>().Single();
                tabs.SelectedIndex = 1;
                Tick();
                var table = Find<DataGrid>("CoatingData");
                Assert.Equal(data.Average.Length, table.ItemsSource.Cast<object>().Count());
                Assert.Equal(451.125, data.Average[table.SelectedIndex].WavelengthNanometers);
                Capture("-data");
                table.SelectedIndex = 1;
                Tick();
                Assert.True(panel.Plot.HasData);
                Assert.Equal(data.Average[1].WavelengthNanometers, double.Parse(probe.Text!));
                probe.Text = "9999";
                Find<Button>("CoatingCalculate").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Ready();
                Assert.False(panel.Plot.HasData);
                Assert.False(Find<Button>("CoatingExport").IsEnabled);
                Assert.NotEmpty(Find<TextBlock>("CoatingMessage").Text!);
                Find<TextBox>("CoatingSearch").Text = "not-in-the-catalog";
                await Ready();
                Assert.False(panel.Plot.HasData);
            }
            finally
            {
                window.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, previousTheme.SettingsValue);
                UiLocalization.Apply(previous);
                Environment.SetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY", settings);
            }
        }, CancellationToken.None);
    }
}

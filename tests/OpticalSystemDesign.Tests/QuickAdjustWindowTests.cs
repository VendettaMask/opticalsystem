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
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class QuickAdjustWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => SettingsRibbonTests.BuildAvaloniaApp();

    [Fact]
    public async Task RibbonOpensOneModelessWindowAndMeritRefreshCommandIsGone()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(QuickAdjustWindowTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke", files.Path("glass"));
            const string key = "OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY";
            var root = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, files.Path("settings"));
            try
            {
                var main = new MainWindow(new AppSettings { Theme = "Light", Language = "zh-CN",
                    WindowWidth = 1600, WindowHeight = 800 }, app, new WorkspaceSessionStore(files.Path("layouts")));
                var ready = false;
                main.StartupCompleted += (_, _) => ready = true;
                try
                {
                    main.Show();
                    await Wait(main, () => ready);
                    var ribbon = main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                    ribbon.SelectedIndex = 4;
                    Tick(main);
                    var commands = ribbon.GetVisualDescendants().OfType<Button>().ToArray();
                    Assert.DoesNotContain(commands, b => AutomationProperties.GetAutomationId(b) == "ribbon-recalculate-merit");
                    var actions = (ActionManager)typeof(MainWindow).GetField("_actions",
                        BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
                    Assert.Empty(actions.Search("recalculate-merit"));
                    var button = commands.Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-quick-adjust");
                    Capture(main, "ribbon");
                    Click(button); Tick(main);
                    var window = Assert.Single(main.OwnedWindows.OfType<QuickAdjustWindow>());
                    Click(button); Tick(main);
                    Assert.Same(window, Assert.Single(main.OwnedWindows.OfType<QuickAdjustWindow>()));
                    window.Close();
                }
                finally { main.Close(); }
            }
            finally { Environment.SetEnvironmentVariable(key, root); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Lumen", "ja-JP")]
    [InlineData("Pixel", "zh-CN")]
    [InlineData("Isekai", "en-US")]
    public async Task PreviewThenApplyAndUndoFromTheWindow(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(QuickAdjustWindowTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            DisplayTypography.Configure(new() { Theme = theme, Language = language });
            UiLocalization.InstallGlobalHooks();
            UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create("cooke");
            var original = app.Prescription.GetSurfaces()[^2];
            var offset = original.Thickness + 2;
            app.Prescription.UpdateSurface(original with { Thickness = offset });
            var window = new QuickAdjustWindow(app);
            T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            try
            {
                window.Show(); Tick(window);
                var revision = app.Events.Revision;
                var run = Find<Button>("PreviewAdjustment");
                var apply = Find<Button>("ApplyAdjustment");
                var message = Find<TextBlock>("AdjustmentMessage");
                var lower = Find<TextBox>("AdjustMinimum");
                var bound = lower.Text;
                Assert.False(apply.IsEnabled);
                Assert.Single(Find<ComboBox>("EvaluationSurface").Items);
                lower.Text = "NaN";
                Click(run); Tick(window);
                Assert.False(apply.IsEnabled);
                Assert.False(string.IsNullOrEmpty(message.Text));
                lower.Text = bound;
                Click(run); await Wait(window, () => run.IsEnabled);
                Assert.True(apply.IsEnabled, message.Text);
                Assert.Equal(revision, app.Events.Revision);
                Assert.Equal(offset, app.Prescription.GetSurfaces()[^2].Thickness);
                Assert.NotEqual("—", Find<TextBlock>("FinalRms").Text);
                Capture(window, theme);
                Click(apply); Tick(window);
                Assert.False(apply.IsEnabled);
                Assert.NotEqual(offset, app.Prescription.GetSurfaces()[^2].Thickness);
                Assert.True(app.Documents.Undo()); Tick(window);
                Assert.Equal(offset, app.Prescription.GetSurfaces()[^2].Thickness);
                Find<ComboBox>("AdjustSurface").SelectedIndex = 0;
                Tick(window);
                Assert.True(Find<ComboBox>("EvaluationSurface").Items.Count > 1);
                Find<ComboBox>("AdjustParameter").SelectedItem = OptimizationVariableKind.Radius;
                Find<ComboBox>("AdjustCriterion").SelectedItem = QuickAdjustCriterion.AngularX;
                Find<ComboBox>("EvaluationSurface").SelectedIndex = 0;
                Tick(window);
                if (theme == "Light")
                {
                    Click(run); await Wait(window, () => run.IsEnabled);
                    Assert.True(apply.IsEnabled, message.Text);
                    Capture(window, "angle");
                    lower.Text = "1";
                    Assert.False(apply.IsEnabled);
                    Click(run); await Wait(window, () => run.IsEnabled);
                    Assert.True(apply.IsEnabled, message.Text);
                    app.Documents.NewBlank(); Tick(window);
                    Assert.False(apply.IsEnabled);
                    Assert.False(run.IsEnabled);
                    app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
                    Assert.False(window.IsVisible);
                }
            }
            finally
            {
                if (window.IsVisible) window.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(UiLocalization.Chinese);
                DisplayTypography.Configure(new());
            }
        }, CancellationToken.None);
    }

    private static async Task Wait(Window window, Func<bool> done)
    {
        for (var i = 0; !done() && i < 1000; i++) { await Task.Delay(15); Tick(window); }
        Tick(window);
        Assert.True(done());
    }

    private static void Click(Button button)
    {
        Assert.True(button.IsEnabled, button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_QUICK_ADJUST_CAPTURE") is not { } directory) return;
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame()!;
        frame.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

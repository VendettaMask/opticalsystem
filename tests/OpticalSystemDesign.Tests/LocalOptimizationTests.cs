using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class LocalOptimizationTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private static void Prepare(WorkbenchApplication app)
    {
        app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { RadiusVariable = true });
        app.Optimization.SetMeritFunction([new(1, true, "EFFL", 1, 1, 1, 0, 0, 0, 0, 80, 1, 0, 0, "")]);
    }

    [Fact]
    public async Task PreviewAndCancellationDoNotChangeTheLensAndProgressUsesSolverValues()
    {
        using var app = WorkbenchApplication.Create("cooke");
        Prepare(app);
        var revision = app.Events.Revision;
        var preview = await app.Optimization.PreviewLocalOptimizationAsync();
        Assert.Equal(1, preview.TargetCount);
        Assert.Equal(1, preview.VariableCount);
        Assert.Equal(revision, app.Events.Revision);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Optimization.RunLocalOptimizationAsync(
            "Damped Least Squares", 20, 1, _ => cancel.Cancel(), cancel.Token));
        Assert.Equal(revision, app.Events.Revision);
        var values = new List<double>();
        var result = await app.Optimization.RunLocalOptimizationAsync("Damped Least Squares", 3, 1, values.Add);
        Assert.Equal(preview.Merit, result.InitialMerit, 8);
        Assert.Equal(result.InitialMerit, values.First());
        Assert.Equal(result.FinalMerit, values.Last());
        Assert.True(result.FinalMerit < result.InitialMerit);
    }

    [Fact]
    public async Task RibbonOpensTheDialogWithoutRunningOrChangingTheMeritTable()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LocalOptimizationTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke", files.Path("glass"));
            var main = new MainWindow(new AppSettings { Language = UiLocalization.Chinese, WindowWidth = 1500 },
                app, new WorkspaceSessionStore(files.Path("layouts")));
            var ready = false;
            main.StartupCompleted += (_, _) => ready = true;
            try
            {
                main.Show();
                for (int i = 0; i < 600 && !ready; ++i) await Task.Delay(10);
                Assert.True(ready);
                var revision = app.Events.Revision;
                var tabs = main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => AutomationProperties.GetName(t) == "优化");
                main.UpdateLayout();
                var command = tabs.GetVisualDescendants().OfType<Button>()
                    .Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-run-optimization");
                command.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var dialog = Assert.Single(main.OwnedWindows.OfType<LocalOptimizationWindow>());
                Assert.Null(dialog.Result);
                dialog.Close();
                await Task.Yield();
                Assert.Equal(revision, app.Events.Revision);
            }
            finally { main.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OpensIdleAndRoundTripsOnlySettingsThenStartsOnDemand()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LocalOptimizationTests));
        await session.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var files = new CameraSensorFileTests.TemporaryFiles();
            Prepare(app);
            var revision = app.Events.Revision;
            var window = new LocalOptimizationWindow(app.Optimization, OptimizationArchiveInput.Default);
            T Find<T>(string name) where T : Control =>
                window.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            async Task Until(Func<bool> ready)
            {
                for (var i = 0; i < 1000 && !ready(); i++) await Task.Delay(10);
                Assert.True(ready(), Find<TextBlock>("LocalStatus").Text);
            }
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                await Until(() => Find<Button>("LocalStart").IsEnabled);
                Assert.False(Find<Button>("LocalStop").IsEnabled);
                Assert.Null(window.Result);
                Assert.Equal(Find<TextBlock>("LocalInitialMerit").Text, Find<TextBlock>("LocalCurrentMerit").Text);
                Find<ComboBox>("LocalIterations").SelectedIndex = 2;
                Find<ComboBox>("LocalCores").SelectedIndex = 0;
                Find<CheckBox>("LocalAutoUpdate").IsChecked = false;
                var settings = window.Settings;
                await window.SaveSettingsAsync(files.Path("trial.json"));
                Click("LocalReset");
                Assert.True(window.Settings.AutoIterations);
                await window.LoadSettingsAsync(files.Path("trial.json"));
                Assert.Equal(settings, window.Settings);
                Assert.Equal(revision, app.Events.Revision);
                Click("LocalStart");
                await Until(() => window.Result is not null);
                Assert.Equal(window.Result!.FinalMerit.ToString("G10", CultureInfo.InvariantCulture),
                    Find<TextBlock>("LocalCurrentMerit").Text);
                Assert.True(window.Result.Iterations <= 2);
                Assert.False(Find<Button>("LocalStop").IsEnabled);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

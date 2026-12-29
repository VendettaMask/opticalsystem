using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class AutoSaveWindowTests
{
    public static Avalonia.AppBuilder BuildAvaloniaApp() => SettingsRibbonTests.BuildAvaloniaApp();

    [Theory]
    [InlineData("KeepRecovery")]
    [InlineData("Close")]
    [InlineData("RestoreRecovery")]
    [InlineData("RestorePrevious")]
    public async Task StartupAndManualRecoveryUseDifferentListsAndOnlyOneDialog(string action)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AutoSaveWindowTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            var root = files.Path("recovery");
            using var source = WorkbenchApplication.Create("cooke");
            await using var store = new DocumentRecoveryStore(source.Documents, root);
            for (var radius = 80; radius <= 81; radius++)
            {
                source.Prescription.UpdateSurface(source.Prescription.GetSurfaces()[1] with { Radius = radius });
                Assert.True(await store.CheckpointAsync());
            }
            await store.StopAsync(false);
            await WithWindow(files, async (main, app, actions, _) =>
            {
                var startup = main.StartDocumentRecoveryAsync(root);
                await Wait(() => main.OwnedWindows.Any(w => w.Name == "RecoveryDialog"));
                var command = actions.Find("recover-document");
                Assert.True(await actions.ExecuteAsync(command));
                var dialog = Assert.Single(main.OwnedWindows);
                Assert.Equal(2, dialog.GetVisualDescendants().OfType<ListBox>().Single().ItemCount);
                if (action == "KeepRecovery") Capture(dialog, "recovery");
                if (action == "Close") dialog.Close();
                else if (action == "RestorePrevious")
                {
                    dialog.GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 1;
                    Click(dialog, "RestoreRecovery");
                }
                else Click(dialog, action);
                await startup;
                await using var observer = new DocumentRecoveryStore(source.Documents, root);
                if (action == "RestorePrevious")
                {
                    Assert.Equal(80, app.Prescription.GetSurfaces()[1].Radius);
                    Assert.Single(observer.ListCandidates(startupOnly: true));
                    return;
                }
                Assert.Empty(observer.ListCandidates(startupOnly: true));
                if (action == "RestoreRecovery")
                {
                    Assert.True(app.Documents.GetRecoveryState().IsDirty);
                    Assert.Equal(81, app.Prescription.GetSurfaces()[1].Radius);
                    Assert.Single(observer.ListCandidates());
                }
                else
                {
                    Assert.Equal(2, observer.ListCandidates().Count);
                    var manual = actions.ExecuteAsync(command);
                    await Wait(() => main.OwnedWindows.Any(w => w.Name == "RecoveryDialog"));
                    dialog = Assert.Single(main.OwnedWindows);
                    Assert.Equal(2, dialog.GetVisualDescendants().OfType<ListBox>().Single().ItemCount);
                    Click(dialog, "KeepRecovery");
                    Assert.True(await manual);
                }
            });
        }, CancellationToken.None);
    }

    [Fact]
    public async Task IntervalAndFolderResetIndependentlyAndApplyTogetherOnConfirmation()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AutoSaveWindowTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            await WithWindow(files, async (main, app, actions, settings) =>
            {
                await main.StartDocumentRecoveryAsync(files.Path("recovery"));
                var timer = Private<DispatcherTimer>(main, "_autoSaveTimer");
                Assert.Equal(TimeSpan.FromHours(2), timer.Interval);
                var path = files.Path("new copies");
                var command = actions.Find("folder-locations");
                var showing = actions.ExecuteAsync(command);
                var window = Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>());
                await Find<FolderLocationsPanel>(window, "folder-locations-panel").RefreshAsync();
                Tick(window);
                Assert.Equal(OptionsPage.Folders, window.CurrentPage);
                var folder = Find<TextBox>(window, "AutoSaveDirectory");
                Assert.Equal(ProjectAutoSave.DefaultDirectory, folder.Text);
                Assert.True(Find<Button>(window, "AutoSaveBrowse").IsEffectivelyVisible);
                folder.Text = path;
                window.SelectPage(OptionsPage.AutoSaveInterval); Tick(window);
                var hours = Find<NumericUpDown>(window, "AutoSaveHours");
                var minutes = Find<NumericUpDown>(window, "AutoSaveMinutes");
                Assert.Equal(2m, hours.Value);
                Assert.Equal(0m, minutes.Value);
                Assert.True(hours.IsEffectivelyVisible);
                Assert.False(folder.IsEffectivelyVisible);
                hours.Value = 0;
                window.SelectPage(OptionsPage.Folders); Tick(window);
                Assert.False(hours.IsEffectivelyVisible);
                Assert.False(minutes.IsEffectivelyVisible);
                Click(window, "OptionsSave");
                Assert.True(window.IsVisible);
                Assert.Equal(OptionsPage.AutoSaveInterval, window.CurrentPage);
                Assert.False(Directory.Exists(path));
                Click(window, "OptionsResetPage");
                Assert.Equal(2m, hours.Value);
                Assert.Equal(path, folder.Text);
                hours.Value = 0;
                minutes.Value = 15;
                window.SelectPage(OptionsPage.Folders);
                folder.Text = "invalid-relative-path";
                window.SelectPage(OptionsPage.AutoSaveInterval);
                Click(window, "OptionsSave");
                Assert.True(window.IsVisible);
                Assert.Equal(OptionsPage.Folders, window.CurrentPage);
                Assert.Equal(120, settings.AutoSaveIntervalMinutes);
                Click(window, "OptionsResetPage");
                Assert.Equal(0m, hours.Value);
                Assert.Equal(15m, minutes.Value);
                Assert.Equal(ProjectAutoSave.DefaultDirectory, folder.Text);
                folder.Text = path;
                Click(window, "OptionsCancel");
                Assert.True(await showing);
                Assert.False(Directory.Exists(path));
                Assert.Equal(TimeSpan.FromHours(2), timer.Interval);
                showing = actions.ExecuteAsync(actions.Find("options-autosave-interval"));
                window = Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>());
                Tick(window);
                Assert.Equal(OptionsPage.AutoSaveInterval, window.CurrentPage);
                Find<NumericUpDown>(window, "AutoSaveHours").Value = 0;
                Find<NumericUpDown>(window, "AutoSaveMinutes").Value = 15;
                window.SelectPage(OptionsPage.Folders); Tick(window);
                Find<TextBox>(window, "AutoSaveDirectory").Text = path;
                Click(window, "OptionsSave");
                Assert.True(await showing);
                Assert.Equal(TimeSpan.FromMinutes(15), timer.Interval);
                Assert.Equal(path, AppSettings.Load().AutoSaveDirectory);
                Assert.Equal(15, AppSettings.Load().AutoSaveIntervalMinutes);
                app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { Radius = 82 });
                var tick = typeof(MainWindow).GetMethod("OnAutoSaveTick", BindingFlags.NonPublic | BindingFlags.Instance)!;
                tick.Invoke(main, [null, EventArgs.Empty]);
                tick.Invoke(main, [null, EventArgs.Empty]);
                await Private<Task>(main, "_autoSaveWrite");
                Assert.Single(Directory.GetFiles(path, "*.staropt"));
                Assert.True(app.Documents.GetRecoveryState().IsDirty);
            });
        }, CancellationToken.None);
    }

    private static async Task WithWindow(CameraSensorFileTests.TemporaryFiles files,
        Func<MainWindow, WorkbenchApplication, ActionManager, AppSettings, Task> test)
    {
        const string key = "OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY";
        var oldRoot = Environment.GetEnvironmentVariable(key);
        Environment.SetEnvironmentVariable(key, files.Path("settings"));
        try
        {
            using var app = WorkbenchApplication.Create("cooke", files.Path("glass"));
            var settings = new AppSettings { Theme = "Light", Language = "zh-CN" };
            var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("layouts")));
            var ready = false;
            main.StartupCompleted += (_, _) => ready = true;
            try
            {
                main.Show();
                await Wait(() => ready);
                await test(main, app, Private<ActionManager>(main, "_actions"), settings);
            }
            finally
            {
                foreach (var child in main.OwnedWindows.ToArray()) child.Close();
                if (app.Documents.GetRecoveryState().IsDirty) await app.Documents.SaveAsync(files.Path("test.staropt"));
                // Isolated windows bypass the normal shutdown handler and its store cleanup.
                if (Private<DocumentRecoveryStore?>(main, "_recovery") is { } recovery)
                    await recovery.StopAsync(cleanExit: true);
                main.Close();
                await Wait(() => !main.IsVisible);
            }
        }
        finally { Environment.SetEnvironmentVariable(key, oldRoot); }
    }

    private static T Private<T>(MainWindow main, string field) =>
        (T)typeof(MainWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Click(Window window, string name)
    {
        Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Tick(window);
    }

    private static async Task Wait(Func<bool> done)
    {
        for (int i = 0; !done() && i < 600; i++) { await Task.Delay(15); Tick(); }
        Tick();
        Assert.True(done());
    }

    private static void Tick(Window? window = null)
    {
        Dispatcher.UIThread.RunJobs();
        window?.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_AUTOSAVE_CAPTURE") is not { } directory) return;
        Tick(window);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

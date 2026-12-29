using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class FolderLocationsTests
{
    [Fact]
    public async Task LocationsFollowActiveServicesAndDoNotCreateAbsentFolders()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank", files.Path("custom-glass"), files.Path("custom-lenses"));
        var library = new NonSequentialSourceLibrary(files.Path("sources"));
        var layout = files.Path("layouts/workspace-default.json");
        IReadOnlyList<FolderLocation> Collect() => FolderLocation.Collect(app, layout, library);
        var locations = Collect().ToDictionary(f => f.Key, f => f.DirectoryPath);
        Assert.False(locations.ContainsKey("project"));
        Assert.Equal(files.Path("custom-glass"), locations["glass"]);
        Assert.Equal(files.Path("custom-lenses"), locations["lenses"]);
        Assert.Equal(files.Path("layouts"), locations["layout"]);
        Assert.Equal(OpticalUserDirectories.RayDatabases, locations["ray-databases"]);
        Assert.Equal(new RayDatabaseFiles().Folder, locations["ray-databases"]);
        Assert.NotEqual(locations["rays"], locations["ray-databases"]);
        Assert.Equal(library.Root, locations["sources"]);
        Assert.Equal(library.Folder(NonSequentialSourceLibrary.Kind.Rays), locations["rays"]);
        Assert.Equal(library.Folder(NonSequentialSourceLibrary.Kind.Spectrum), locations["spectra"]);
        Assert.Equal(library.Folder(NonSequentialSourceLibrary.Kind.Photometry), locations["ies"]);
        Assert.Equal(Path.GetDirectoryName(AppSettings.SettingsPath), locations["settings"]);
        Assert.Equal(Path.GetFullPath(DocumentRecoveryStore.DefaultDirectory), locations["recovery"]);
        Assert.All(locations.Values, p => Assert.True(Path.IsPathFullyQualified(p)));
        Assert.False(Directory.Exists(library.Root));
        await app.Documents.SaveAsync(files.Path("saved.staropt"));
        Assert.Equal(Path.GetDirectoryName(app.Documents.CurrentPath), Collect().Single(f => f.Key == "project").DirectoryPath);
        app.Documents.NewBlank();
        Assert.DoesNotContain(Collect(), f => f.Key == "project");
    }

    [Fact]
    public async Task CanFilterCopyAndOpenAndRefreshWithoutWritingDirectories()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            var known = Directory.CreateDirectory(files.Path("data 光谱 2026")).FullName;
            var absent = files.Path("not-created");
            var opened = new List<string>();
            var w = new Window { Width = 840, Height = 600 };
            var panel = new FolderLocationsPanel(w, () => [
                new("spectra", "光源库", "光谱文件", known),
                new("missing", "程序与用户数据", "工程自动恢复", absent),
                new("optional", "程序与用户数据", "运行日志", files.Path("no-log"), true)
            ], p => { opened.Add(p); return Task.FromResult(true); });
            try
            {
                w.Content = panel;
                w.Show(); await panel.RefreshAsync(); Tick(w);
                Assert.False(Directory.Exists(absent));
                Assert.DoesNotContain(w.GetVisualDescendants().OfType<Button>(), c => c.Name == "folders-open-optional");
                Assert.False(Field<Button>(w, "folders-open-missing").IsEnabled);
                Assert.True(Field<Button>(w, "folders-copy-missing").IsEnabled);
                Click(Field<Button>(w, "folders-open-spectra"));
                Assert.Equal(known, Assert.Single(opened));
                Click(Field<Button>(w, "folders-copy-spectra"));
                Tick(w);
                Assert.Equal(known, await w.Clipboard!.TryGetTextAsync());
                var search = Field<TextBox>(w, "folders-search");
                search.Text = "DATA 光谱"; Tick(w);
                Assert.Equal(known, Assert.Single(w.GetVisualDescendants().OfType<SelectableTextBlock>()).Text);
                search.Text = "not-an-entry"; Tick(w);
                Assert.True(Field<TextBlock>(w, "folders-no-results").IsVisible);
                search.Text = ""; Tick(w);
                Directory.CreateDirectory(absent);
                await panel.RefreshAsync(); Tick(w);
                Assert.True(Field<Button>(w, "folders-open-missing").IsEnabled);
            }
            finally { w.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN", OpticalWorkbenchMode.NonSequential)]
    [InlineData("Dark", "en-US", OpticalWorkbenchMode.Sequential)]
    [InlineData("Pixel", "ja-JP", OpticalWorkbenchMode.NonSequential)]
    public async Task BothRibbonsOpenFolderLocationsWithAutoSaveOptions(string theme, string language, OpticalWorkbenchMode mode)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank", files.Path("glass"));
            var main = new MainWindow(new AppSettings
            {
                Theme = theme,
                Language = language,
                WorkbenchMode = mode.ToString(),
                WindowWidth = 1380,
                WindowHeight = 830
            }, app, new WorkspaceSessionStore(files.Path("layouts")));
            try
            {
                var ready = false;
                main.StartupCompleted += (_, _) => ready = true;
                main.Show();
                for (int i = 0; !ready && i < 500; i++) { await Task.Delay(10); Tick(main); }
                Assert.True(ready);
                var revision = app.Events.Revision;
                var tabs = main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                tabs.SelectedIndex = tabs.ItemCount - 1;
                Tick(main);
                Assert.Single(tabs.GetVisualDescendants().OfType<Button>(),
                    b => AutomationProperties.GetAutomationId(b) == "ribbon-recover-document" && b.IsEffectivelyEnabled);
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => AutomationProperties.GetName(t) == "设置" ||
                    AutomationProperties.GetName(t) == UiLocalization.Text("设置"));
                Tick(main);
                var button = tabs.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-display-settings");
                Assert.True(button.IsEffectivelyVisible);
                Capture(main, theme + "-entry");
                Click(button); Tick(main);
                var w = Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>());
                Field<ListBox>(w, "OptionsNavigation").SelectedIndex = (int)OptionsPage.Folders;
                await Field<FolderLocationsPanel>(w, "folder-locations-panel").RefreshAsync(); Tick(w);
                Assert.Equal(UiLocalization.Text("软件选项"), w.Title);
                Assert.Equal(NonSequentialSourceLibrary.Default().Root, Field<SelectableTextBlock>(w, "folders-path-sources").Text);
                Assert.DoesNotContain(w.GetVisualDescendants().OfType<NumericUpDown>(), field =>
                    field.IsEffectivelyVisible && field.Name is "AutoSaveHours" or "AutoSaveMinutes");
                Assert.True(Field<TextBox>(w, "AutoSaveDirectory").IsEffectivelyVisible);
                Assert.Same(w, Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>()));
                Capture(w, theme + "-folders");
                var navigation = Field<ListBox>(w, "OptionsNavigation");
                navigation.SelectedIndex = navigation.ItemCount - 1; Tick(w);
                Assert.Equal(OptionsPage.AutoSaveInterval, w.CurrentPage);
                Assert.Equal(2m, Field<NumericUpDown>(w, "AutoSaveHours").Value);
                Assert.Equal(0m, Field<NumericUpDown>(w, "AutoSaveMinutes").Value);
                Assert.True(Field<NumericUpDown>(w, "AutoSaveHours").IsEffectivelyVisible);
                Assert.False(Field<TextBox>(w, "AutoSaveDirectory").IsEffectivelyVisible);
                Capture(w, theme + "-interval");
                navigation.SelectedIndex = (int)OptionsPage.Folders; Tick(w);
                var search = Field<TextBox>(w, "folders-search");
                search.Text = UiLocalization.Text("光源库");
                w.Width = 880; w.Height = 362; Tick(w);
                Assert.Equal(4, w.GetVisualDescendants().OfType<SelectableTextBlock>().Count());
                Assert.False(Field<TextBox>(w, "AutoSaveDirectory").IsEffectivelyVisible);
                Capture(w, theme + "-sources");
                search.Text = "";
                w.Width = 475; w.Height = 600; Tick(w);
                foreach (var path in w.GetVisualDescendants().OfType<SelectableTextBlock>())
                {
                    Assert.True(path.Bounds.Width > 50);
                    var p = path.TranslatePoint(default, w)!.Value;
                    Assert.InRange(p.X + path.Bounds.Width, 1, w.Bounds.Width + .1);
                }
                Capture(w, theme + "-narrow");
                var compact = Field<ComboBox>(w, "OptionsCategory");
                compact.SelectedIndex = compact.ItemCount - 1; Tick(w);
                Assert.Equal(OptionsPage.AutoSaveInterval, w.CurrentPage);
                Capture(w, theme + "-interval-narrow");
                Assert.Equal(revision, app.Events.Revision);
                Click(Field<Button>(w, "OptionsCancel"));
                Assert.Empty(main.OwnedWindows.OfType<DisplaySettingsWindow>());
            }
            finally { foreach (var child in main.OwnedWindows.ToArray()) child.Close(); main.Close(); }
        }, CancellationToken.None);
    }

    private static T Field<T>(Window w, string name) where T : Control =>
        w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Tick(Window w)
    {
        Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
    private static void Capture(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_FOLDERS_CAPTURE") is not { } folder) return;
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width, (int)w.Bounds.Height), new Vector(96, 96));
        bitmap.Render(w);
        bitmap.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialSceneSettingsDockTests
{
    [Theory]
    [InlineData("Light", "zh-CN", 1500, 760, 13, 1)]
    [InlineData("Light", "zh-CN", 1100, 560, 13, 1.75)]
    [InlineData("Dark", "en-US", 1200, 620, 13, 1.5)]
    [InlineData("Lumen", "zh-CN", 1100, 620, 13, 1)]
    [InlineData("Isekai", "en-US", 1200, 620, 13, 2)]
    [InlineData("Pixel", "ja-JP", 1100, 620, 13, 1)]
    [InlineData("Light", "ja-JP", 1000, 540, 18, 2)]
    public async Task NativeSettingsPaneKeepsActionsVisibleAndDraftsAcrossActivationCloseAndReopen(
        string theme, string language, int width, int height, int font, double scale)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            DisplayTypography.Configure(new AppSettings { Theme = theme, FontSize = font }); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create("cooke"); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var factory = new WorkspaceDockFactory(app, new AppSettings { Theme = theme, FontSize = font }); var layout = factory.CreateLayout(); factory.InitLayout(layout);
            var host = new DockControl { Factory = factory, Layout = layout, InitializeFactory = false, InitializeLayout = false, IsDockingEnabled = true };
            var window = new Window { Content = host, Width = width, Height = height };
            try
            {
                window.Show(); window.SetRenderScaling(scale); var editor = factory.DocumentContent<NonSequentialObjectEditorPanel>(WorkspaceDockFactory.NonSequentialObjectDocumentId)!;
                await editor.SceneRefresh; Tick(); var revision = app.Events.Revision; Open();
                Assert.Empty(window.OwnedWindows); Assert.True(window.IsEnabled); Assert.Equal(revision, app.Events.Revision);
                var doc = Assert.Single(factory.OpenDocuments(), d => d.Id == WorkspaceDockFactory.NonSequentialSceneSettingsDocumentId);
                var pane = Assert.IsType<NonSequentialModePanel>(factory.DocumentContent<Control>(doc.Id));
                Assert.NotSame(doc.Owner, factory.OpenDocuments().Single(d => d.Id == WorkspaceDockFactory.NonSequentialObjectDocumentId).Owner);
                Assert.True(doc.CanClose && doc.CanDrag && doc.CanFloat); CheckBounds(pane);
                Field(pane, "name").Text = "Unapplied draft"; Tick(); Open(); Assert.Same(pane, factory.DocumentContent<Control>(doc.Id)); Assert.Equal("Unapplied draft", Field(pane, "name").Text);
                factory.CloseDockable(doc); Tick(); Open(); Assert.Same(pane, factory.DocumentContent<Control>(doc.Id)); Assert.Equal("Unapplied draft", Field(pane, "name").Text);
                Field(pane, "segments").Text = "bad"; Assert.False(pane.ApplySettings()); Assert.Equal("bad", Field(pane, "segments").Text);
                Field(pane, "segments").Text = "77"; Assert.True(pane.ApplySettings()); Tick(); Assert.Equal(77, app.NonSequential.GetDocument().TraceSettings.MaximumSegmentsPerRay);
                Assert.True(app.Documents.Undo()); Tick(); Assert.NotEqual(77, app.NonSequential.GetDocument().TraceSettings.MaximumSegmentsPerRay);
                Assert.True(app.Documents.Redo()); Tick(); CheckBounds(pane);
                var scroll = pane.GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Name == "nsc-scene-scroll");
                Field(pane, "seed").BringIntoView(); Tick(); Assert.True(scroll.Offset.Y > 0); CheckBounds(pane);
                Capture(window, $"{theme}-{language}-{width}-{height}-{font}-{scale}");
                app.Documents.NewBlank(); Tick(); Assert.Equal(app.NonSequential.GetDocument().Name, Field(pane, "name").Text);
                void Open() { editor.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "nsc-open-scene-settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                void CheckBounds(NonSequentialModePanel panel)
                {
                    foreach (var c in panel.GetVisualDescendants().OfType<Button>().Where(c => c.Name is "nsc-scene-apply" or "nsc-scene-reload"))
                    { var p = c.TranslatePoint(default, window)!.Value; Assert.InRange(p.X, 0, window.Bounds.Width - c.Bounds.Width + .1); Assert.InRange(p.Y, 0, window.Bounds.Height - c.Bounds.Height + .1); Assert.True(c.Bounds.Height > 0); }
                    var footer = panel.GetVisualDescendants().OfType<StackPanel>().Single(c => c.Name == "nsc-scene-footer");
                    var body = panel.GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Name == "nsc-scene-scroll");
                    Assert.True(body.TranslatePoint(default, panel)!.Value.Y + body.Bounds.Height <= footer.TranslatePoint(default, panel)!.Value.Y + .1);
                }
            }
            finally { window.Close(); factory.DisposeContent(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); DisplayTypography.Configure(new AppSettings()); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsSplitSurvivesNativeLayoutSerializationAndFloatingIsNonModal()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create(); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var manager = new PanelManager(app, new AppSettings(), new WorkspaceSessionStore(files.Path("layouts")));
            var window = new Window { Width = 1300, Height = 720, Content = manager.WorkspaceControl }; var restoredFactory = new WorkspaceDockFactory(app, new AppSettings());
            try
            {
                window.Show(); manager.Factory.OpenNonSequentialSceneSettings(); Tick();
                var pane = manager.Factory.DocumentContent<NonSequentialModePanel>(WorkspaceDockFactory.NonSequentialSceneSettingsDocumentId)!;
                Field(pane, "name").Text = "Floating draft"; var doc = manager.Factory.OpenDocuments().Single(d => d.Id == WorkspaceDockFactory.NonSequentialSceneSettingsDocumentId);
                manager.Factory.FloatDockable(doc); Tick(); Assert.True(window.IsEnabled); Assert.NotEmpty(manager.Layout.Windows!);
                Assert.Same(pane, manager.Factory.DocumentContent<Control>(doc.Id)); manager.DockAllWindows(); Tick(); Assert.Equal("Floating draft", Field(pane, "name").Text);
                manager.Show(WorkspacePanelId.SystemProperties); Tick(); Assert.Single(manager.Factory.OpenDocuments(), d => d.Id == doc.Id);
                Assert.Same(pane, manager.Factory.DocumentContent<Control>(doc.Id));
                var serializer = new WorkspaceDockLayoutSerializer(); var saved = serializer.Serialize(manager.Layout); var loaded = serializer.Deserialize(saved)!;
                restoredFactory.RegisterDescriptors(manager.Factory.SnapshotDescriptors()); restoredFactory.InitLayout(loaded);
                var restored = Assert.Single(restoredFactory.OpenDocuments(), d => d.Id == WorkspaceDockFactory.NonSequentialSceneSettingsDocumentId);
                Assert.True(restored.CanClose && restored.CanFloat && restored.CanDrag); Assert.IsType<NonSequentialModePanel>(restoredFactory.DocumentContent<Control>(restored.Id));
                Assert.True(WorkspaceDocumentTypes.IsKnown(WorkspaceDocumentTypes.NonSequentialSceneSettings)); await Task.CompletedTask;
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            }
            finally { manager.DockAllWindows(); window.Close(); restoredFactory.DisposeContent(); }
        }, CancellationToken.None);
    }

    private static TextBox Field(NonSequentialModePanel pane, string key) => pane.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "nsc-scene-" + key);
    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_SETTINGS_DOCK_EVIDENCE") is not { } folder) return;
        Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window); bitmap.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

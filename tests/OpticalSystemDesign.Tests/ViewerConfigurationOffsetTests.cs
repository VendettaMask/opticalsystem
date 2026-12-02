using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class ViewerConfigurationOffsetTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "ja-JP")]
    [InlineData("Pixel", "en-US")]
    [InlineData("Lumen", "en-US")]
    [InlineData("Isekai", "en-US")]
    public async Task NativeWindowSettingsControlOverlayOffsetsUnitsAndExports(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ViewerConfigurationOffsetTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            foreach (var name in new[] { "Scanning mirror", "Mirror zoom" })
            {
                var path = Example(name); await app.Documents.OpenAsync(path);
                var saved = Windows(SequentialExampleWorkspace.ForDocument(path)!.Layout).Single(w => w.Kind == "viewer-3d");
                var initial = saved.Descriptor([]).Settings!;
                Assert.Equal("All", initial["Configuration"]);
                Assert.Equal(name == "Scanning mirror" ? "0" : "25", initial["ConfigurationOffsetY"]);
                var revision = app.Events.Revision;
                using var viewer = new ViewerPanel(app.Visualization, app.Events, new SurfaceSelectionService(),
                    SceneDimension.ThreeDimensional, layoutSettings: initial);
                var window = new Window { Width = 1000, Height = 850, Content = viewer };
                try
                {
                    window.Show(); await Ready(window, viewer);
                    var model = Model(viewer); var scene = model.Scene!; var source = scene.ThreeDimensional!;
                    var factor = name == "Scanning mirror" ? 1 : 10;
                    Assert.True(scene.Configuration!.IncludesAll);
                    Assert.Equal(OpticSceneConfigurationArrangement.Overlay, model.ConfigurationArrangement);
                    Assert.Equal(new ScenePoint3Dto(0, name == "Scanning mirror" ? 0 : 250, 0), model.ConfigurationOffsetMillimeters);
                    Assert.Equal(name == "Scanning mirror" ? "Millimeter" : "Centimeter", viewer.CaptureParameterSettings()["ConfigurationOffsetUnit"]);
                    if (name == "Mirror zoom") AssertTranslatedBoundsFit(model, source);
                    Capture(window, theme + "-" + name);
                    using (var image = viewer.CaptureViewerImage(1))
                    {
                        if (theme != "Isekai") ExportImageAssertions.HasCompleteBorder(image);
                        else Assert.True(image.PixelSize.Width > 0 && image.PixelSize.Height > 0); // Parchment keeps transparent decorative corners.
                        Save(image, theme + "-" + name + "-export");
                    }
                    var toggle = viewer.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ViewerSettingsToggle");
                    toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                    Capture(window, theme + "-" + name + "-settings");
                    var inputs = "XYZ".Select(axis => Offset(viewer, axis)).ToArray();
                    Assert.All(inputs, n => Assert.True(n.IsEnabled));
                    inputs[0].Value = -6; inputs[1].Value = 11; inputs[2].Value = 3;
                    await Task.Delay(180); Tick(window);
                    Assert.Same(scene, model.Scene); // Display changes do not retrace or replace the source.
                    Assert.Equal(new ScenePoint3Dto(-6 * factor, 11 * factor, 3 * factor), model.ConfigurationOffsetMillimeters);
                    Assert.Equal(new ScenePoint3Dto(-12 * factor, 22 * factor, 6 * factor), model.ConfigurationDisplayOffset(3));
                    AssertTranslatedBoundsFit(model, source);
                    var captured = viewer.CaptureParameterSettings();
                    using (var restored = new ViewerPanel(app.Visualization, app.Events, new SurfaceSelectionService(),
                               SceneDimension.ThreeDimensional, layoutSettings: captured))
                    {
                        var restoredWindow = new Window { Width = 1000, Height = 850, Content = restored };
                        try
                        {
                            restoredWindow.Show(); await Ready(restoredWindow, restored);
                            Assert.Equal(captured.OrderBy(p => p.Key), restored.CaptureParameterSettings().OrderBy(p => p.Key));
                            Assert.Equal(model.ConfigurationOffsetMillimeters, Model(restored).ConfigurationOffsetMillimeters);
                        }
                        finally { restoredWindow.Close(); }
                    }
                    var arrangement = viewer.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "ViewerConfigurationArrangement");
                    arrangement.SelectedIndex = 1; Tick(window);
                    Assert.Equal(OpticSceneConfigurationArrangement.Rows, model.ConfigurationArrangement);
                    Assert.All(inputs, n => Assert.False(n.IsEnabled));
                    Assert.Equal("11", viewer.CaptureParameterSettings()["ConfigurationOffsetY"]);
                    arrangement.SelectedIndex = 0;
                    Assert.Equal(new ScenePoint3Dto(-6 * factor, 11 * factor, 3 * factor), model.ConfigurationOffsetMillimeters);
                    if (name == "Scanning mirror")
                    {
                        var inches = new Dictionary<string, string>(captured)
                        { ["ConfigurationOffsetUnit"] = "Inch", ["ConfigurationOffsetX"] = "1", ["ConfigurationOffsetY"] = "2", ["ConfigurationOffsetZ"] = "-3" };
                        using var converted = new ViewerPanel(app.Visualization, app.Events, new SurfaceSelectionService(),
                            SceneDimension.ThreeDimensional, layoutSettings: inches);
                        var values = converted.CaptureParameterSettings();
                        Assert.Equal("Millimeter", values["ConfigurationOffsetUnit"]);
                        Assert.Equal("25.4", values["ConfigurationOffsetX"]); Assert.Equal("50.8", values["ConfigurationOffsetY"]);
                        Assert.Equal("-76.2", values["ConfigurationOffsetZ"]);
                    }
                    Assert.Same(scene, model.Scene); Assert.Equal(revision, app.Events.Revision);
                    Assert.Equal(0, app.MultiConfiguration.GetNavigationState().ActiveIndex);
                    window.Width = 500; window.Height = 700; Tick(window); Capture(window, theme + "-" + name + "-narrow-settings");
                }
                finally { window.Close(); }
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TwoWindowsKeepIndependentSettingsThroughSlotsAndPrescriptionSwitches()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ViewerConfigurationOffsetTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create(); await app.Documents.OpenAsync(Example("Scanning mirror"));
            var store = new WorkspaceSessionStore(files.Path("sessions"));
            using var manager = new PanelManager(app, new AppSettings(), store); await manager.InitializeAsync();
            var window = new Window { Width = 1400, Height = 1000, Content = manager.WorkspaceControl };
            try
            {
                window.Show(); Tick(window);
                var original = manager.Factory.OpenDocuments().Single(d => d.Context is ViewerPanel);
                var viewer = (ViewerPanel)original.Context!;
                Offset(viewer, 'X').Value = 7.5m; Offset(viewer, 'Y').Value = -2;
                var second = manager.Factory.OpenDocument(new("second-configuration-view", WorkspaceDocumentTypes.Viewer3D, "三维视图 2",
                    Settings: new() { ["Configuration"] = "2", ["ConfigurationOffsetY"] = "12" }));
                var other = (ViewerPanel)second.Context!;
                await manager.SaveLayoutSlotAsync(2); await manager.SaveCurrentSessionAsync();
                var saved = (await store.LoadAsync(app.Documents.CurrentPath))!.Documents.Where(d => d.TypeId == WorkspaceDocumentTypes.Viewer3D).ToArray();
                Assert.Equal(2, saved.Length);
                Assert.Equal("All", saved.Single(d => d.Id == original.Id).Settings!["Configuration"]);
                Assert.Equal("2", saved.Single(d => d.Id == second.Id).Settings!["Configuration"]);
                Assert.Equal("-2", saved.Single(d => d.Id == original.Id).Settings!["ConfigurationOffsetY"]);
                Assert.Equal("12", saved.Single(d => d.Id == second.Id).Settings!["ConfigurationOffsetY"]);
                Offset(viewer, 'X').Value = 666;
                await manager.LoadLayoutSlotAsync(2); Tick(window);
                var fromSlot = (ViewerPanel)manager.Factory.OpenDocuments().Single(d => d.Id == original.Id).Context!;
                Assert.Equal(7.5m, Offset(fromSlot, 'X').Value);
                Assert.Equal("2", ((ViewerPanel)manager.Factory.OpenDocuments().Single(d => d.Id == second.Id).Context!).CaptureParameterSettings()["Configuration"]);
                await manager.SaveCurrentSessionAsync();
                Offset(fromSlot, 'X').Value = 9; // Switch before the 500 ms save timer fires.
                await app.Documents.OpenAsync(Example("Mirror zoom"));
                await manager.RestoreCurrentSessionAsync(); Tick(window);
                var zoom = manager.Factory.OpenDocuments().Select(d => d.Context).OfType<ViewerPanel>().Single();
                Assert.Equal("25", zoom.CaptureParameterSettings()["ConfigurationOffsetY"]);
                Assert.Equal("Centimeter", zoom.CaptureParameterSettings()["ConfigurationOffsetUnit"]);
                await app.Documents.OpenAsync(Example("Scanning mirror"));
                await manager.RestoreCurrentSessionAsync(); Tick(window);
                var scanning = manager.Factory.OpenDocuments().Select(d => d.Context).OfType<ViewerPanel>().Single();
                Assert.Equal(9m, Offset(scanning, 'X').Value); Assert.Equal(-2m, Offset(scanning, 'Y').Value);
                Assert.Equal("All", scanning.CaptureParameterSettings()["Configuration"]);
                Assert.Equal(3, app.MultiConfiguration.GetNavigationState().Count);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static void AssertTranslatedBoundsFit(OpticSceneControl model, Scene3Dto source)
    {
        var fit = model.ConfigurationOffsetFit(source)!;
        foreach (var row in model.ConfigurationRows(source))
        {
            var offset = model.ConfigurationDisplayOffset(row.Number);
            var points = row.Scene.Rays.SelectMany(r => r.Segments.SelectMany(s => new[] { s.Start, s.End }))
                .Concat(row.Scene.Surfaces.SelectMany(s => s.Rim));
            foreach (var p in points)
            {
                var projected = model.ProjectDirectionToView(new(p.X + offset.X - fit.Center.X,
                    (p.Y + offset.Y - fit.Center.Y) * model.VerticalStretch, p.Z + offset.Z - fit.Center.Z));
                Assert.InRange(Math.Abs(projected.X * fit.Scale), 0, (model.Bounds.Width - 68) / 2 + 1e-6);
                Assert.InRange(Math.Abs(projected.Y * fit.Scale), 0, (model.Bounds.Height - 68) / 2 + 1e-6);
            }
        }
    }
    private static string Example(string name) => Path.Combine(AppContext.BaseDirectory, "Examples", "Sequential", "Zoom systems", name + ".zmx");
    private static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) => pane.Windows ?? pane.Children!.SelectMany(Windows).ToArray();
    private static OpticSceneControl Model(ViewerPanel viewer) => viewer.GetVisualDescendants().OfType<OpticSceneControl>().Single();
    private static NumericUpDown Offset(ViewerPanel viewer, char axis) => viewer.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Name == "ViewerConfigurationOffset" + axis);
    private static async Task Ready(Window window, ViewerPanel viewer)
    {
        for (var i = 0; i < 400 && Model(viewer).Scene?.Configuration?.IncludesAll != true; i++) { await Task.Delay(20); Tick(window); }
        Assert.True(Model(viewer).Scene?.Configuration?.IncludesAll);
    }
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void Save(Bitmap image, string name)
    {
        var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_OFFSET_CAPTURE_DIR"); if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory); image.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
    private static void Capture(Window window, string name) { using var image = window.CaptureRenderedFrame(); Save(image!, name); }
}

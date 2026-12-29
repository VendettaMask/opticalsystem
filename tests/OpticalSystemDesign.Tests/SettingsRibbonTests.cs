using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SettingsRibbonTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseHarfBuzz();

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Pixel", "zh-CN")]
    [InlineData("Lumen", "ja-JP")]
    [InlineData("Isekai", "en-US")]
    public async Task SwitchingModeKeepsSettingsInPlaceAndDisablesOnlyInapplicableCommands(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SettingsRibbonTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke", files.Path("glass"));
            const string settingsRoot = "OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY";
            var previousRoot = Environment.GetEnvironmentVariable(settingsRoot);
            Environment.SetEnvironmentVariable(settingsRoot, files.Path("settings"));
            try
            {
                var settings = new AppSettings { Theme = theme, Language = language, WindowWidth = 1600, WindowHeight = 800 };
                var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("layouts")));
                var ready = false;
                main.StartupCompleted += (_, _) => ready = true;
                TabControl Ribbon() => main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs"));
                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    main.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                async Task AwaitMode(OpticalWorkbenchMode mode)
                {
                    for (var i = 0; i < 500; i++)
                    {
                        await Task.Delay(10);
                        Tick();
                        if (ready && app.Modes.CurrentMode == mode && !WindowLoadingOperations.IsRunning(main)) return;
                    }
                    Assert.Fail($"Workspace did not settle in {mode}.");
                }
                Button[] Commands(bool sequential)
                {
                    var tabs = Ribbon();
                    Assert.Equal(1, tabs.SelectedIndex);
                    var buttons = tabs.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("ribbon-command")).ToArray();
                    string[] ids = ["enter-sequential-mode", "enter-non-sequential-mode", "convert-to-non-sequential",
                        "show-system", "display-settings",
                        "show-lens-editor", "show-field-editor", "show-multiconfig", "scale-lens", "performance-test"];
                    Assert.Equal(ids.Select(id => "ribbon-" + id), buttons.Select(AutomationProperties.GetAutomationId));
                    Assert.Equal(new[] { !sequential, sequential, sequential, true, true, sequential, sequential, sequential,
                        sequential, sequential }, buttons.Select(b => b.IsEffectivelyEnabled));
                    foreach (var b in buttons)
                    {
                        Assert.True(b.IsEffectivelyVisible && b.Bounds.Width > 0);
                        if (b.IsEnabled) continue;
                        var source = b == buttons[0] || b == buttons[1] ? "当前工作模式" : "仅在顺序模式下可用";
                        var reason = UiLocalization.Text(source);
                        if (language != "zh-CN") Assert.NotEqual(source, reason);
                        Assert.Equal(reason, ToolTip.GetTip(b));
                        Assert.Equal(reason, AutomationProperties.GetHelpText(b));
                        Assert.True(ToolTip.GetShowOnDisabled(b));
                        var presenter = b.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
                        Assert.Equal(1, presenter.Opacity);
                    }
                    if (Environment.GetEnvironmentVariable("OPTICAL_SETTINGS_CAPTURE") is { } folder)
                    {
                        using var frame = main.CaptureRenderedFrame();
                        Assert.NotNull(frame);
                        var origin = tabs.TranslatePoint(default, main)!.Value;
                        var size = new Size(Math.Ceiling(tabs.Bounds.Width), Math.Ceiling(tabs.Bounds.Height));
                        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(size, 1), new Vector(96, 96));
                        using (var dc = bitmap.CreateDrawingContext())
                            dc.DrawImage(frame, new Rect(origin, size), new Rect(size));
                        bitmap.Save(Path.Combine(folder, $"{theme}-{app.Modes.CurrentMode}.png"), PngBitmapEncoderOptions.Default);
                    }
                    return buttons;
                }
                static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void CheckComputeSettings(Button command, bool sequential)
                {
                    Click(command);
                    Tick();
                    var dialog = Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>());
                    try
                    {
                        dialog.UpdateLayout();
                        Assert.Equal(UiLocalization.Text("软件选项"), dialog.Title);
                        var nav = dialog.GetVisualDescendants().OfType<ListBox>().Single(c => c.Name == "OptionsNavigation");
                        nav.SelectedIndex = (int)OptionsPage.Compute;
                        Tick(); dialog.UpdateLayout();
                        Assert.Equal(OptionsPage.Compute, dialog.CurrentPage);
                        Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), c =>
                            c.IsEffectivelyVisible && c.Text == UiLocalization.Text("计算设置"));
                        var controls = dialog.GetVisualDescendants().OfType<Control>().ToArray();
                        Assert.Equal(sequential, controls.Any(c => c.Name == "ComputeBackend"));
                        var toggle = controls.OfType<CheckBox>().Single(c => c.Name == "UseGpuAcceleration");
                        Assert.Equal(UiLocalization.Text("自动使用 GPU"), toggle.Content);
                        Assert.True(toggle.IsEffectivelyVisible);
                        var device = controls.OfType<TextBlock>().Single(c => c.Name == "DetectedAnalysisGpu");
                        Assert.False(string.IsNullOrWhiteSpace(device.Text));
                        Assert.InRange(device.TranslatePoint(default, dialog)!.Value.X + device.Bounds.Width, 1, dialog.Bounds.Width);
                        if (Environment.GetEnvironmentVariable("OPTICAL_SETTINGS_CAPTURE") is { } folder)
                        {
                            using var frame = new RenderTargetBitmap(PixelSize.FromSize(dialog.Bounds.Size, 2), new Vector(192, 192));
                            frame.Render(dialog);
                            frame.Save(Path.Combine(folder, $"compute-{theme}-{app.Modes.CurrentMode}.png"), PngBitmapEncoderOptions.Default);
                        }
                    }
                    finally { dialog.Close(); }
                    Tick();
                }
                try
                {
                    main.Show();
                    await AwaitMode(OpticalWorkbenchMode.Sequential);
                    Ribbon().SelectedIndex = 1;
                    Tick();
                    var first = Commands(true);
                    CheckComputeSettings(first[4], true);
                    if (theme == "Light")
                    {
                        var actions = Assert.IsType<ActionManager>(typeof(MainWindow)
                            .GetField("_actions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(main));
                        Assert.DoesNotContain(actions.Actions, action => action.Id is
                            "merit-macros" or "user-operand-programs" or "construction-hologram");
                        Ribbon().SelectedIndex = 4;
                        Tick();
                        var optimization = Ribbon().GetVisualDescendants().OfType<Button>()
                            .Where(b => b.Classes.Contains("ribbon-command")).Select(AutomationProperties.GetAutomationId).ToArray();
                        var runIndex = Array.IndexOf(optimization, "ribbon-run-optimization");
                        Assert.InRange(runIndex, 0, optimization.Length - 2);
                        Assert.Equal("ribbon-clear-optimization-variables", optimization[runIndex + 1]);
                        if (Environment.GetEnvironmentVariable("OPTICAL_SETTINGS_CAPTURE") is { } capture)
                        {
                            using var frame = main.CaptureRenderedFrame();
                            Assert.NotNull(frame);
                            frame.Save(Path.Combine(capture, "optimization-Light.png"), PngBitmapEncoderOptions.Default);
                        }
                        Ribbon().SelectedIndex = 1;
                        Tick();
                        var direct = Assert.Single(actions.Search("计算设置"), a => a.Id == "compute-settings");
                        var invocation = actions.ExecuteAsync(direct);
                        Tick();
                        var options = Assert.Single(main.OwnedWindows.OfType<DisplaySettingsWindow>());
                        Assert.Equal(OptionsPage.Compute, options.CurrentPage);
                        options.Close(false);
                        Assert.True(await invocation);
                    }
                    Click(first.Single(b => AutomationProperties.GetAutomationId(b) == "ribbon-show-field-editor"));
                    Tick();
                    Assert.Single(main.GetVisualDescendants().OfType<FieldEditorPanel>());
                    if (Environment.GetEnvironmentVariable("OPTICAL_SETTINGS_CAPTURE") is { } editorFolder)
                    {
                        using var frame = main.CaptureRenderedFrame()!;
                        frame.Save(Path.Combine(editorFolder, $"field-editor-{theme}.png"), PngBitmapEncoderOptions.Default);
                    }
                    if (language != "zh-CN") Assert.NotEqual("转换为非序列", UiLocalization.Text("转换为非序列"));
                    var positions = first.Select(b => (b.TranslatePoint(default, main), b.Bounds.Size)).ToArray();
                    var labels = first.Select(AutomationProperties.GetName).ToArray();
                    var icons = first.Select(b => b.GetVisualDescendants().OfType<LocalIcon>().Single().IconName).ToArray();
                    Click(first[1]);
                    await AwaitMode(OpticalWorkbenchMode.NonSequential);
                    var second = Commands(false);
                    CheckComputeSettings(second[4], false);
                    Assert.Equal(labels, second.Select(AutomationProperties.GetName));
                    Assert.Equal(icons, second.Select(b => b.GetVisualDescendants().OfType<LocalIcon>().Single().IconName));
                    Assert.Equal(positions, second.Select(b => (b.TranslatePoint(default, main), b.Bounds.Size)));
                    Assert.Equal(UiLocalization.Text("场景设置"), ToolTip.GetTip(second[3]));
                    Click(second[3]);
                    Tick();
                    Assert.Contains(main.GetVisualDescendants(), c => c is NonSequentialModePanel);
                    Click(second[0]);
                    await AwaitMode(OpticalWorkbenchMode.Sequential);
                    var restored = Commands(true);
                    main.Width = 720;
                    Tick();
                    var page = Assert.IsType<ScrollViewer>(Assert.IsType<TabItem>(Ribbon().SelectedItem).Content);
                    Assert.Equal(ScrollBarVisibility.Hidden, page.HorizontalScrollBarVisibility);
                    Assert.True(page.Extent.Width > page.Viewport.Width);
                    Assert.True(main.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RibbonNext").IsVisible);
                    page.Offset = new Vector(page.Extent.Width, 0);
                    Tick();
                    Assert.True(main.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RibbonPrevious").IsVisible);
                    var last = restored[^1];
                    var left = last.TranslatePoint(default, page)!.Value.X;
                    Assert.InRange(left, 0, page.Bounds.Width - last.Bounds.Width + 1);
                }
                finally { main.Close(); }
            }
            finally
            {
                Environment.SetEnvironmentVariable(settingsRoot, previousRoot);
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(UiLocalization.Chinese);
                DisplayTypography.Configure(new AppSettings());
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ConvertLensOpensTheSceneOnlyOnSuccessAndProtectsExistingObjects()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SettingsRibbonTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke", files.Path("glass"));
            const string root = "OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY";
            var previous = Environment.GetEnvironmentVariable(root);
            Environment.SetEnvironmentVariable(root, files.Path("settings"));
            try
            {
                var settings = new AppSettings { WindowWidth = 1600, WindowHeight = 900, Language = "zh-CN" };
                var main = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("layouts")));
                var ready = false;
                main.StartupCompleted += (_, _) => ready = true;
                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    main.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                async Task Until(Func<bool> condition)
                {
                    for (var i = 0; i < 500; i++)
                    {
                        await Task.Delay(10);
                        Tick();
                        if (condition() && !WindowLoadingOperations.IsRunning(main)) return;
                    }
                    Assert.Fail($"Conversion did not settle: {app.Modes.CurrentMode}, {main.OwnedWindows.FirstOrDefault()?.Title}");
                }
                void Click(Window window, string id)
                {
                    var button = window.GetVisualDescendants().OfType<Button>()
                        .Single(b => AutomationProperties.GetAutomationId(b) == id);
                    Assert.True(button.IsEffectivelyEnabled);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                static void Capture(Window window, string file)
                {
                    if (Environment.GetEnvironmentVariable("OPTICAL_SETTINGS_CAPTURE") is not { } directory) return;
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(Path.Combine(directory, file + ".png"), PngBitmapEncoderOptions.Default);
                }
                async Task<Window> ConfirmReplacement()
                {
                    Click(main, "ribbon-convert-to-non-sequential");
                    await Until(() => main.OwnedWindows.Count > 0);
                    var dialog = Assert.Single(main.OwnedWindows);
                    Assert.Equal("nsc-conversion-confirmation", AutomationProperties.GetAutomationId(dialog));
                    dialog.UpdateLayout();
                    Tick();
                    Capture(dialog, "replace-scene");
                    return dialog;
                }
                try
                {
                    main.Show();
                    await Until(() => ready);
                    main.GetVisualDescendants().OfType<TabControl>().Single(t => t.Classes.Contains("ribbon-tabs")).SelectedIndex = 1;
                    Tick();
                    var original = app.Prescription.GetSurfaces().Select(s => (s.Number, s.Radius, s.Thickness)).ToArray();
                    Click(main, "ribbon-convert-to-non-sequential");
                    await Until(() => app.Modes.CurrentMode == OpticalWorkbenchMode.NonSequential);
                    Assert.Contains(main.GetVisualDescendants(), c => c is NonSequentialObjectEditorPanel);
                    Capture(main, "converted-scene");
                    Assert.True(app.Documents.GetSnapshot().IsDirty);
                    Assert.Contains("光源", app.Documents.GetSnapshot().Status);
                    var converted = app.NonSequential.GetDocument();
                    Assert.Equal(new[] { NonSequentialObjectKind.OpticalAssembly, NonSequentialObjectKind.DetectorRectangle },
                        converted.Objects.Select(o => o.Kind));
                    Assert.Equal(original, app.Prescription.GetSurfaces().Select(s => (s.Number, s.Radius, s.Thickness)));
                    var source = app.NonSequential.AddObject(NonSequentialObjectKind.SourceRay);
                    Click(main, "ribbon-enter-sequential-mode");
                    await Until(() => app.Modes.CurrentMode == OpticalWorkbenchMode.Sequential);
                    var before = app.Documents.GetSnapshot();
                    Click(await ConfirmReplacement(), "nsc-conversion-cancel");
                    await Until(() => main.OwnedWindows.Count == 0);
                    Assert.Equal(before, app.Documents.GetSnapshot());
                    Assert.Equal(OpticalWorkbenchMode.Sequential, app.Modes.CurrentMode);
                    Assert.Contains(app.NonSequential.GetDocument().Objects, o => o.Id == source);
                    Click(await ConfirmReplacement(), "nsc-conversion-replace");
                    await Until(() => app.Modes.CurrentMode == OpticalWorkbenchMode.NonSequential);
                    Assert.DoesNotContain(app.NonSequential.GetDocument().Objects, o => o.Id == source);
                    Assert.True(app.Documents.Undo());
                    Assert.Contains(app.NonSequential.GetDocument().Objects, o => o.Id == source);
                    Assert.True(app.Documents.Redo());
                    Assert.Equal(2, app.NonSequential.GetDocument().Objects.Count);

                    Click(main, "ribbon-enter-sequential-mode");
                    await Until(() => app.Modes.CurrentMode == OpticalWorkbenchMode.Sequential);
                    app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { Thickness = -1 });
                    var invalidState = app.Documents.GetSnapshot();
                    var ids = app.NonSequential.GetDocument().Objects.Select(o => o.Id).ToArray();
                    Click(await ConfirmReplacement(), "nsc-conversion-replace");
                    await Until(() => main.OwnedWindows.Any(w => w.Title == "操作失败"));
                    Assert.Equal(OpticalWorkbenchMode.Sequential, app.Modes.CurrentMode);
                    Assert.Equal(invalidState, app.Documents.GetSnapshot());
                    Assert.Equal(ids, app.NonSequential.GetDocument().Objects.Select(o => o.Id));
                }
                finally
                {
                    foreach (var dialog in main.OwnedWindows.ToArray()) dialog.Close();
                    app.Documents.NewBlank();
                    main.Close();
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable(root, previous);
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(UiLocalization.Chinese);
                DisplayTypography.Configure(new AppSettings());
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DisabledCommandsCannotRunFromSearchOrStaleSelections()
    {
        var manager = new ActionManager();
        var enabled = true;
        var calls = 0;
        var action = manager.Register("test", "test", "test", () => calls++, () => enabled ? null : "disabled");
        Assert.Same(action, Assert.Single(manager.Search("test")));
        enabled = false;
        Assert.Empty(manager.Search("test"));
        Assert.Empty(manager.Search(""));
        Assert.False(await manager.ExecuteAsync(action));
        Assert.Equal(0, calls);
        enabled = true;
        Assert.True(await manager.ExecuteAsync(action));
        Assert.Equal(1, calls);
    }
}

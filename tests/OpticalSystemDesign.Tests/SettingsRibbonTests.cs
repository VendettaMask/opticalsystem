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
                    string[] ids = ["enter-sequential-mode", "enter-non-sequential-mode", "show-system", "compute-settings", "folder-locations",
                        "show-lens-editor", "show-multiconfig", "scale-lens", "display-settings", "performance-test", "language"];
                    Assert.Equal(ids.Select(id => "ribbon-" + id), buttons.Select(AutomationProperties.GetAutomationId));
                    Assert.Equal(new[] { !sequential, sequential, true, true, true, sequential, sequential, sequential,
                        true, sequential, theme != "Isekai" }, buttons.Select(b => b.IsEffectivelyEnabled));
                    foreach (var b in buttons)
                    {
                        Assert.True(b.IsEffectivelyVisible && b.Bounds.Width > 0);
                        if (b.IsEnabled || b == buttons[^1]) continue;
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
                    var dialog = Assert.Single(main.OwnedWindows.OfType<ComputeSettingsWindow>());
                    try
                    {
                        dialog.UpdateLayout();
                        Assert.Equal(UiLocalization.Text("计算设置"), dialog.Title);
                        if (language != "zh-CN") Assert.NotEqual("计算设置", dialog.Title);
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
                    CheckComputeSettings(first[3], true);
                    var positions = first.Select(b => (b.TranslatePoint(default, main), b.Bounds.Size)).ToArray();
                    var labels = first.Select(AutomationProperties.GetName).ToArray();
                    var icons = first.Select(b => b.GetVisualDescendants().OfType<LocalIcon>().Single().IconName).ToArray();
                    Click(first[1]);
                    await AwaitMode(OpticalWorkbenchMode.NonSequential);
                    var second = Commands(false);
                    CheckComputeSettings(second[3], false);
                    Assert.Equal(labels, second.Select(AutomationProperties.GetName));
                    Assert.Equal(icons, second.Select(b => b.GetVisualDescendants().OfType<LocalIcon>().Single().IconName));
                    Assert.Equal(positions, second.Select(b => (b.TranslatePoint(default, main), b.Bounds.Size)));
                    Assert.Equal(UiLocalization.Text("场景设置"), ToolTip.GetTip(second[2]));
                    Click(second[2]);
                    Tick();
                    Assert.Contains(main.GetVisualDescendants(), c => c is NonSequentialModePanel);
                    Click(second[0]);
                    await AwaitMode(OpticalWorkbenchMode.Sequential);
                    var restored = Commands(true);
                    main.Width = 720;
                    Tick();
                    var page = Assert.IsType<ScrollViewer>(Assert.IsType<TabItem>(Ribbon().SelectedItem).Content);
                    Assert.Equal(ScrollBarVisibility.Auto, page.HorizontalScrollBarVisibility);
                    Assert.True(page.Extent.Width > page.Viewport.Width);
                    page.Offset = new Vector(page.Extent.Width, 0);
                    Tick();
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

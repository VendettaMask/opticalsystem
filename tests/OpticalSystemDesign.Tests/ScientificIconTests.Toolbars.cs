using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.App.Laboratories.InitialStructure;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using MaterialEditor = OpticalSystemDesign.App.Laboratories.CoatingDesign.MaterialEditorWindow;
using InitialWindow = OpticalSystemDesign.App.Laboratories.InitialStructure.MainWindow;

namespace OpticalSystemDesign.Tests;

public sealed partial class ScientificIconTests
{
    [Fact]
    public async Task ChildToolbarsKeepOneTwoToneIconPerCommandAfterThemeAndDpiChanges()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create();
            var window = new NonSequentialDesignWindow(app.NonSequential) { Width = 920, Height = 740 };
            try
            {
                window.Show();
                foreach (var theme in ThemeRegistry.ConcreteThemes)
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme.SettingsValue);
                    foreach (var scale in new[] { 1d, 1.5, 2 })
                    {
                        window.SetRenderScaling(scale); Tick(window);
                        CheckToolbar(window, "nsc-design-apply-candidate", 9, $"design-{scale * 100}");
                    }
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN", 13)]
    [InlineData("Dark", "en-US", 13)]
    [InlineData("Light", "ja-JP", 18)]
    public async Task ChildToolbarsPreserveLocalizedCaptionsAndStayReachable(string theme, string language, double fontSize)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            DisplayTypography.Configure(new AppSettings { FontSize = fontSize, Theme = theme });
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            var revision = app.Events.Revision;
            try
            {
                Check(new NonSequentialTraceControlWindow(app.NonSequential, app.NonSequentialAnalysis),
                    "nsc-trace-start", 4, "trace");
                Check(new ProjectArchiveWindow(app.ProjectArchives) { Width = 700, Height = 560 },
                    "archive-add", 3, "archive");
                Check(new InitialWindow { Width = 960, Height = 760 }, "Generate", 5, "initial");
                Check(new AutonomousTopologyWindow { Width = 1020, Height = 840 }, "AutonomousRun", 16, "topology");
                Check(new MaterialEditor([]) { Width = 660 }, null, 6, "materials");
                Check(new CameraImagingWindow(app) { Width = 1260, Height = 870 }, "camera-sfr-run", 6, "camera", w =>
                {
                    var tabs = w.GetVisualDescendants().OfType<TabControl>().Single(t => t.Name == "CameraResults");
                    tabs.SelectedItem = tabs.ItemsSource!.OfType<TabItem>().Single(t => t.Name == "camera-sfr-tab");
                });
                using var panel = new MultiConfigurationPanel(app.MultiConfiguration, app.Events);
                Check(new Window { Content = panel, Width = 770, Height = 700 }, "AddMultiConfigurationOperand", 4,
                    "matrix", w => NamedButton(w, "ToggleMultiConfigurationProperties").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                Assert.Equal(revision, app.Events.Revision);
            }
            finally
            {
                UiLocalization.Apply(previous);
                DisplayTypography.Configure(new AppSettings());
            }

            void Check(Window window, string? id, int count, string name, Action<Window>? prepare = null)
            {
                try
                {
                    window.Show(); Tick(window);
                    prepare?.Invoke(window); Tick(window);
                    CheckToolbar(window, id, count, $"{name}-{language}");
                }
                finally { window.Close(); }
            }
        }, CancellationToken.None);
    }

    private static Button NamedButton(Control scope, string id) =>
        scope.GetVisualDescendants().OfType<Button>().Single(b => b.Name == id);

    private static void CheckToolbar(Window window, string? id, int count, string name)
    {
        var bar = id is not null ? Assert.IsAssignableFrom<Panel>(NamedButton(window, id).Parent)
            : window.GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Children.OfType<Button>().Count() == count);
        bar.BringIntoView(); Tick(window);
        var buttons = bar.Children.OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
        Assert.True(buttons.Length == count, $"{name}: {buttons.Length} visible commands");
        foreach (var button in buttons)
        {
            var icon = Assert.Single(button.GetVisualDescendants().OfType<LocalIcon>());
            Assert.True(LocalIconLibrary.Contains(icon.IconName), icon.IconName);
            if (button.IsEffectivelyEnabled) AssertVisibleInks(icon, name + "/" + icon.IconName);
            var caption = Assert.Single(button.GetVisualDescendants().OfType<TextBlock>());
            Assert.False(string.IsNullOrWhiteSpace(caption.Text));
            var left = icon.TranslatePoint(default, button)!.Value.X;
            var text = caption.TranslatePoint(default, button)!.Value.X;
            Assert.True(left >= -1 && left + icon.Bounds.Width <= text && text + caption.Bounds.Width <= button.Bounds.Width + 1,
                $"{name}: {caption.Text} does not fit its button");
            var location = button.TranslatePoint(default, window)!.Value;
            Assert.True(location.X >= -1 && location.X + button.Bounds.Width <= window.ClientSize.Width + 1,
                $"{name}: {caption.Text} exceeds window width");
        }
        CaptureSecondary(bar, "toolbar-" + name, crop: true);
    }
}

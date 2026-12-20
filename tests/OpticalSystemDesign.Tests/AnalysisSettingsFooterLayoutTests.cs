using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class AnalysisSettingsFooterLayoutTests
{
    public static AppBuilder BuildAvaloniaApp()
    {
        var capture = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_FOOTER_CAPTURE_DIR"));
        var builder = AppBuilder.Configure<global::OpticalSystemDesign.App.App>();
        if (capture) { builder.UseSkia(); }
        return builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = !capture });
    }

    [Theory]
    [InlineData("Spot Diagram")]
    [InlineData("Image Simulation")]
    [InlineData("Physical Optics Propagation")]
    public async Task SettingsActionsAreCompactCenteredAndGrowWithLargerText(string analysisName)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisSettingsFooterLayoutTests));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(global::Avalonia.Application.Current!, "Light");
            var previousLanguage = UiLocalization.CurrentLanguage;
            UiLocalization.Apply(UiLocalization.Chinese);
            using var application = WorkbenchApplication.Create("cooke");
            using var analysis = new AnalysisPanel(application.Analyses, application.Visualization,
                application.Documents, application.Events, new AppSettings(), analysisName)
            { IsLocked = true };
            var settings = Assert.IsType<Border>(typeof(AnalysisPanel)
                .GetField("_settingsHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(analysis));
            settings.IsVisible = true;
            var window = new Window { Width = 900, Height = 700, Content = analysis };
            try
            {
                window.Show();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var labels = new[] { "应用", "确定", "取消", "保存", "载入", "重置" };
                var buttons = settings.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Content is string text && labels.Contains(text)).ToArray();
                Assert.Equal(labels, buttons.Select(button => button.Content));
                var actions = Assert.IsType<WrapPanel>(buttons[0].Parent);
                var presets = Assert.IsType<WrapPanel>(buttons[3].Parent);
                Assert.NotSame(actions, presets);
                Assert.Same(actions.Parent, presets.Parent);
                Assert.All(buttons.Take(3), b => Assert.Same(actions, b.Parent));
                Assert.All(buttons.Skip(3), b => Assert.Same(presets, b.Parent));
                Assert.All(buttons, button =>
                {
                    Assert.Single(button.GetVisualDescendants().OfType<LocalIcon>());
                    Assert.Equal(64, button.MinWidth);
                    Assert.InRange(button.Bounds.Width, 64, 70);
                    Assert.Equal(new Thickness(2, 4), button.Margin);
                    Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
                    Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
                    AssertRenderedTextCentered(button);
                });
                Assert.True(buttons.Sum(button => button.Bounds.Width + button.Margin.Left + button.Margin.Right) < 6 * 86);
                var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_FOOTER_CAPTURE_DIR");
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                    using var bitmap = window.CaptureRenderedFrame();
                    Assert.NotNull(bitmap);
                    bitmap.Save(Path.Combine(directory, analysisName.Replace(' ', '-') + ".png"), PngBitmapEncoderOptions.Default);
                }

                if (analysisName == "Spot Diagram")
                {
                    var scroll = settings.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "AnalysisParameterScroll");
                    foreach (var width in new[] { 520, 420, 380 })
                    {
                        window.Width = width;
                        window.Height = 480;
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Assert.Equal(width, window.ClientSize.Width);
                        Point Position(Control c) => c.TranslatePoint(default, settings)!.Value;
                        foreach (var combo in scroll.GetVisualDescendants().OfType<ComboBox>())
                            Assert.InRange(Position(combo).X + combo.Bounds.Width, 1, settings.Bounds.Width);
                        Assert.Single(buttons.Take(3).Select(b => Position(b).Y).Distinct());
                        Assert.Single(buttons.Skip(3).Select(b => Position(b).Y).Distinct());
                        var reset = Position(buttons[^1]);
                        Assert.InRange(reset.Y + buttons[^1].Bounds.Height, 1, settings.Bounds.Height);
                        if (width == 380)
                        {
                            scroll.Offset = new Vector(0, scroll.Extent.Height);
                            window.UpdateLayout();
                            Assert.True(scroll.Offset.Y > 0, $"Parameters {scroll.Extent}, viewport {scroll.Viewport}, window {window.ClientSize}");
                            Assert.Equal(reset, Position(buttons[^1]));
                        }
                    }
                    window.Width = 900;
                    window.Height = 700;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }

                // MinWidth, not a fixed Width: larger display text must remain readable.
                foreach (var button in buttons) { button.FontSize = 28; }
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Assert.All(buttons, button =>
                {
                    Assert.True(button.Bounds.Width > 64, $"{button.Content} font {button.FontSize} at {button.Bounds}");
                    AssertRenderedTextCentered(button);
                });
            }
            finally
            {
                window.Close();
                UiLocalization.Apply(previousLanguage);
            }
        }, CancellationToken.None);
    }

    private static void AssertRenderedTextCentered(Button button)
    {
        var presenter = button.GetVisualDescendants().OfType<ContentPresenter>()
            .Single(control => control.Name == "PART_ContentPresenter");
        var child = Assert.IsAssignableFrom<Control>(presenter.Child);
        var center = child.TranslatePoint(new Rect(child.Bounds.Size).Center, button);
        Assert.NotNull(center);
        Assert.InRange(Math.Abs(center.Value.X - button.Bounds.Width / 2), 0, 1);
        Assert.InRange(Math.Abs(center.Value.Y - button.Bounds.Height / 2), 0, 1);
        Assert.True(child.Bounds.Width <= button.Bounds.Width - button.Padding.Left - button.Padding.Right);
    }
}

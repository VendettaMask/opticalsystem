using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class PhysicalOpticsPresentationTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Theory]
    [InlineData(1200)]
    [InlineData(680)]
    public async Task RealWindowParametersAndResultsRetainDataAcrossThemesAndLanguages(int width)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pop-ui-{Guid.NewGuid():N}.staropt");
        await StarOptProjectStore.SaveAsync(new([PhysicalOpticsPropagationTests.Planes(20)], 0), path);
        try
        {
            using var session = SafeHeadlessUnitTestSession.StartNew(typeof(PhysicalOpticsPresentationTests));
            await session.Dispatch(async () =>
            {
                using var app = WorkbenchApplication.Create("cooke"); await app.Documents.OpenAsync(path);
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.InstallGlobalHooks(); UiLocalization.Apply(UiLocalization.Chinese);
                using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                    new() { Theme = "Light" }, "Physical Optics Propagation")
                { IsLocked = true };
                var window = new Window { Width = width, Height = 850, Content = panel };
                try
                {
                    Assert.True(await panel.RunForGuiCaptureAsync()); window.Show(); Tick();
                    var view = Field<AnalysisViewDto>(panel, "_view");
                    var revision = app.Events.Revision;
                    var host = Field<Border>(panel, "_settingsHost"); host.IsVisible = true;
                    foreach (var theme in new[] { "Light", "Dark", "Pixel", "Lumen", "Isekai" })
                    {
                        ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                        foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
                        {
                            UiLocalization.Apply(language); Tick();
                            Assert.Same(view, Field<AnalysisViewDto>(panel, "_view")); Assert.Equal(revision, app.Events.Revision);
                            var viewport = host.GetVisualDescendants().OfType<ScrollContentPresenter>().First();
                            var viewportOrigin = viewport.TranslatePoint(default, window)!.Value;
                            foreach (var input in Field<Dictionary<string, Control>>(panel, "_parameterControls").Values)
                            {
                                if (input is NumericUpDown) Assert.True(input.Bounds.Width >= 120);
                                var origin = input.TranslatePoint(default, window);
                                Assert.NotNull(origin);
                                Assert.InRange(origin.Value.X, 0, width);
                                Assert.InRange(origin.Value.X + input.Bounds.Width, 0, width);
                                Assert.InRange(origin.Value.X, viewportOrigin.X, viewportOrigin.X + viewport.Bounds.Width);
                                Assert.InRange(origin.Value.X + input.Bounds.Width, viewportOrigin.X, viewportOrigin.X + viewport.Bounds.Width);
                            }
                            if (language == UiLocalization.English || theme == "Isekai")
                            {
                                var visible = panel.GetVisualDescendants().OfType<TextBlock>()
                                    .Where(text => text.IsEffectivelyVisible).Select(text => text.Text ?? "");
                                Assert.DoesNotContain(visible, text => Regex.IsMatch(text, "[\\u3400-\\u9fff]"));
                                Assert.DoesNotMatch("[\\u3400-\\u9fff]", UiLocalization.AnalysisReport(view.ReportText));
                            }
                        }
                    }
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                    UiLocalization.Apply(UiLocalization.English); Tick();
                    var evidence = Environment.GetEnvironmentVariable("OPTICAL_POP_CAPTURE_DIR");
                    if (!string.IsNullOrWhiteSpace(evidence))
                    {
                        Directory.CreateDirectory(evidence);
                        using var bitmap = window.CaptureRenderedFrame(); Assert.NotNull(bitmap);
                        bitmap.Save(Path.Combine(evidence, $"pop-settings-{width}.png"), new PngBitmapEncoderOptions());
                        host.IsVisible = false; Tick();
                        using var plot = window.CaptureRenderedFrame(); Assert.NotNull(plot);
                        plot.Save(Path.Combine(evidence, $"pop-plot-{width}.png"), new PngBitmapEncoderOptions());
                    }
                }
                finally { window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.Chinese); }
                void Tick() { window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            }, CancellationToken.None);
        }
        finally { File.Delete(path); }
    }

    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
}

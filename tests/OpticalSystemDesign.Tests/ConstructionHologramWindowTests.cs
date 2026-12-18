using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class ConstructionHologramWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    [Theory]
    [InlineData(420)]
    [InlineData(820)]
    public async Task RecordingBindingsFitNativeThemesLanguagesAndNarrowWidths(int width)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ConstructionHologramWindowTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            var added = app.Prescription.InsertSurface(1, false);
            app.Prescription.UpdateSurface(app.Prescription.GetSurfaces().Single(s => s.Number == added) with { Label = "Recording plane", Radius = double.PositiveInfinity });
            Assert.NotEmpty(app.Optimization.GetConstructionHolograms());
            UiLocalization.InstallGlobalHooks();
            var revision = app.Events.Revision; var window = new ConstructionHologramWindow(app.Optimization, app.Events) { Width = width, Height = 570 };
            try
            {
                window.Show(); Tick();
                foreach (var theme in new[] { "Light", "Dark", "Pixel", "Lumen", "Isekai" })
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                    foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
                    {
                        UiLocalization.Apply(language); Tick(); Assert.Equal(revision, app.Events.Revision);
                        foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is string))
                        {
                            var p = button.TranslatePoint(default, window)!.Value;
                            Assert.InRange(p.X + button.Bounds.Width, 0, width + 1); Assert.InRange(p.Y + button.Bounds.Height, 0, 571);
                        }
                        if (language == UiLocalization.English)
                            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible).Select(b => b.Text ?? ""), text => Regex.IsMatch(text, "[\\u3400-\\u9fff]"));
                    }
                }
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.English); Tick();
                var evidence = Environment.GetEnvironmentVariable("OPTICAL_UDOC_CAPTURE_DIR");
                if (!string.IsNullOrWhiteSpace(evidence))
                {
                    Directory.CreateDirectory(evidence); using var bitmap = window.CaptureRenderedFrame(); Assert.NotNull(bitmap);
                    bitmap.Save(Path.Combine(evidence, $"hologram-construction-{width}.png"), new PngBitmapEncoderOptions());
                }
            }
            finally { window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.Chinese); }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        }, CancellationToken.None);
    }
}

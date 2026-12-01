using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class UserOperandProgramsWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Theory]
    [InlineData(420)]
    [InlineData(820)]
    public async Task NativeProgramBindingPersistsAsLocalPreferenceAndFitsThemesAndLanguages(int width)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(UserOperandProgramsWindowTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke"); var binding = UserOperandProcessTests.Program();
            var settings = new AppSettings { UserOperandPrograms = [new(binding.Number, binding.ExecutablePath, binding.Sha256)] };
            var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
            using var editor = new OptimizationPanel(app.Prescription, app.Optimization, app.Events, restored);
            var revision = app.Events.Revision;
            Assert.Equal(binding.Sha256, Assert.Single(app.Optimization.GetUserOperandPrograms()).Sha256);
            UiLocalization.InstallGlobalHooks(); UiLocalization.Apply(UiLocalization.Chinese);
            var window = new UserOperandProgramsWindow(app.Optimization, initialNumber: 3) { Width = width, Height = 400 };
            var path = (TextBox)window.GetType().GetField("_path", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            try
            {
                window.Show(); Tick();
                foreach (var theme in new[] { "Light", "Dark", "Pixel", "Lumen", "Isekai" })
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                    foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
                    {
                        UiLocalization.Apply(language); Tick(); Assert.Equal(binding.ExecutablePath, path.Text); Assert.Equal(revision, app.Events.Revision);
                        foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.Content is string))
                        {
                            var origin = button.TranslatePoint(default, window)!.Value;
                            Assert.InRange(origin.X + button.Bounds.Width, 0, width + 1);
                            Assert.InRange(origin.Y + button.Bounds.Height, 0, window.Height + 1);
                        }
                        if (language == UiLocalization.English)
                            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible),
                                block => Regex.IsMatch(block.Text ?? "", "[\\u3400-\\u9fff]"));
                        var descriptor = app.Optimization.GetMeritOperandTypes().Single(type => type.Code == "UDOC");
                        Assert.False(descriptor.CompatibilityOnly); Assert.Equal(7, descriptor.Parameters!.Count);
                        Assert.Equal(UiLocalization.CurrentLanguage == UiLocalization.Chinese ? "程序编号（0..99）" : UiLocalization.CurrentLanguage == UiLocalization.English ? "Program (0..99)" : "プログラム（0..99）",
                            UiLocalization.Text(descriptor.Parameters[0].DisplayName));
                    }
                }
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.English); Tick();
                var evidence = Environment.GetEnvironmentVariable("OPTICAL_UDOC_CAPTURE_DIR");
                if (!string.IsNullOrWhiteSpace(evidence))
                {
                    Directory.CreateDirectory(evidence); using var bitmap = window.CaptureRenderedFrame(); Assert.NotNull(bitmap);
                    bitmap.Save(Path.Combine(evidence, $"udoc-programs-{width}.png"), new PngBitmapEncoderOptions());
                }
                window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "UserOperandProgramRemove")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick(); Assert.Empty(app.Optimization.GetUserOperandPrograms()); Assert.Equal("", path.Text); Assert.Equal(revision, app.Events.Revision);
            }
            finally { window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.Chinese); }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        }, CancellationToken.None);
    }
}

using System.Reflection;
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
public sealed class ZplMacroWindowTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Theory]
    [InlineData(820)]
    [InlineData(420)]
    public async Task NativeEditorAppliesRealSourcePreservesDraftsAndFitsThemesAndLanguages(int width)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ZplMacroWindowTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            UiLocalization.InstallGlobalHooks(); UiLocalization.Apply(UiLocalization.Chinese);
            var window = new MeritMacroWindow(app.Optimization, app.Events, 3) { Width = width, Height = 600 };
            var source = Field<TextBox>(window, "_source"); var number = Field<ComboBox>(window, "_number");
            const string text = "! 中文注释保持原样\nOPTRETURN 0, RADI(1)\nOPTRETURN 1, PVHX()";
            try
            {
                window.Show(); Tick(); source.Text = text;
                Click("MeritMacroApply"); Tick(); Assert.Equal(text, Assert.Single(app.Optimization.GetMeritMacros()).Source);
                var revision = app.Events.Revision; Click("MeritMacroApply"); Tick(); Assert.Equal(revision, app.Events.Revision);
                const string invalid = "OPTRETURN 0, UNIMPLEMENTED(2)";
                source.Text = invalid; Click("MeritMacroApply"); Tick();
                Assert.Equal(invalid, source.Text); Assert.Equal(revision, app.Events.Revision); Assert.NotEmpty(Field<TextBlock>(window, "_status").Text!);
                app.Optimization.SaveMeritMacro(4, "OPTRETURN 0, 8"); Tick(); Assert.Equal(invalid, source.Text);
                number.SelectedIndex = 4; number.SelectedIndex = 3; Tick(); Assert.Equal(invalid, source.Text);
                Click("MeritMacroReload"); Tick(); Assert.Equal(text, source.Text);
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal(text, source.Text);
                revision = app.Events.Revision;
                foreach (var theme in new[] { "Light", "Dark", "Pixel", "Lumen", "Isekai" })
                {
                    ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                    foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
                    {
                        UiLocalization.Apply(language); Tick(); Assert.Equal(text, source.Text); Assert.Equal(revision, app.Events.Revision);
                        var descriptor = app.Optimization.GetMeritOperandTypes().Single(type => type.Code == "ZPLM");
                        var expectedMacroLabel = UiLocalization.CurrentLanguage == UiLocalization.Chinese ? "宏编号（0..99）"
                            : UiLocalization.CurrentLanguage == UiLocalization.Japanese ? "マクロ（0..99）" : "Macro (0..99)";
                        Assert.Equal(expectedMacroLabel, UiLocalization.Text(descriptor.Parameters![0].DisplayName));
                        foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.Content is string))
                        {
                            var origin = button.TranslatePoint(default, window)!.Value;
                            Assert.InRange(origin.X + button.Bounds.Width, 0, width + 1);
                            Assert.InRange(origin.Y + button.Bounds.Height, 0, window.Height + 1);
                        }
                        if (language == UiLocalization.English || theme == "Isekai")
                            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible),
                                block => Regex.IsMatch(block.Text ?? "", "[\\u3400-\\u9fff]") && block.Text != "! 中文注释保持原样");
                    }
                }
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.English); Tick();
                var evidence = Environment.GetEnvironmentVariable("OPTICAL_ZPL_CAPTURE_DIR");
                if (!string.IsNullOrWhiteSpace(evidence))
                {
                    Directory.CreateDirectory(evidence); using var bitmap = window.CaptureRenderedFrame(); Assert.NotNull(bitmap);
                    bitmap.Save(Path.Combine(evidence, $"zpl-editor-{width}.png"), new PngBitmapEncoderOptions());
                }
            }
            finally { window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(UiLocalization.Chinese); }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            void Click(string name) => window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }, CancellationToken.None);
    }
    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
}

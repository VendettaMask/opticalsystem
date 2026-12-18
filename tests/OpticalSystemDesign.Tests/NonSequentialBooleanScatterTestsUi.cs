using Avalonia;
using Avalonia.Automation;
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
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialBooleanScatterTestsUi
{
    [Theory]
    [InlineData("zh-CN", "面 1 各反射级次的朗伯散射概率")]
    [InlineData("en-US", "Face 1 Lambertian scattering probability per reflected order")]
    [InlineData("ja-JP", "面 1 の反射次数ごとのランバート散乱確率")]
    public async Task EditableProbabilityLivesOnTheParentGrating(string locale, string label)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            UiLocalization.Apply(locale);
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1280, Content = editor };
            window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show();
                await app.Documents.OpenAsync(NonSequentialBooleanScatterTests.Source);
                Tick();
                SelectGrating();
                var field = Field();
                Assert.Equal(label, AutomationProperties.GetName(field));
                Assert.Equal("0.4", field.Text);
                var original = app.NonSequential.GetDesignSceneIdentity();
                field.Text = "1.1";
                Apply();
                Assert.Equal(original, app.NonSequential.GetDesignSceneIdentity());
                Field().Text = "0.25";
                Apply();
                Assert.NotEqual(original, app.NonSequential.GetDesignSceneIdentity());
                var path = files.Path("edited.staropt");
                await app.Documents.SaveAsync(path);
                await app.Documents.OpenAsync(path);
                Tick();
                SelectGrating();
                Assert.Equal("0.25", Field().Text);
                Assert.Null(app.NonSequential.GetDocument().Objects[3].Parameters.LambertianSettings);
                if (Environment.GetEnvironmentVariable("OPTICAL_BOOLEAN_SCATTER_EVIDENCE") is { Length: > 0 } folder)
                {
                    var panel = editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector");
                    using var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width),
                        (int)Math.Ceiling(panel.Bounds.Height)), new Vector(96, 96));
                    image.Render(panel);
                    image.Save(Path.Combine(folder, $"editor-{locale}.png"), PngBitmapEncoderOptions.Default);
                }
                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Apply()
                {
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tick();
                }
                void SelectGrating()
                {
                    editor.SelectObjects([app.NonSequential.GetDocument().Objects[1].Id]);
                    Tick();
                    foreach (var section in editor.OpenPropertyControls().OfType<Expander>())
                        section.IsExpanded = section.Name == "nsc-section-diffraction";
                    Tick();
                }
                TextBox Field() => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-gratingOrderScatter1");
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

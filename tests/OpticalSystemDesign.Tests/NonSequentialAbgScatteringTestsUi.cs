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
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialAbgScatteringTestsUi
{
    [Fact]
    public async Task RealInspectorRejectsInvalidPowerAndAppliesEditsToRenderedScatterPaths()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            UiLocalization.Apply("zh-CN");
            using var files = new CameraSensorFileTests.TemporaryFiles();
            var source = files.Path("scatter.zmx");
            File.Copy(NonSequentialAbgScatteringTests.Example, source);
            File.WriteAllText(files.Path("ABG_DATA.DAT"), NonSequentialAbgScatteringTests.Profile);
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1450, Content = editor };
            window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show();
                await app.Documents.OpenAsync(source);
                Tick();
                var mirrorId = app.NonSequential.GetDocument().Objects[1].Id;
                SelectMirror();
                Assert.Equal("5", Field("abgCount").Text);
                var identity = app.NonSequential.GetDesignSceneIdentity();
                Field("abgA1").Text = "99";
                Apply();
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
                Field("abgA1").Text = "0.008";
                Field("abgCount").Text = "7";
                Apply();
                Assert.NotEqual(identity, app.NonSequential.GetDesignSceneIdentity());
                var path = files.Path("editor.staropt");
                await app.Documents.SaveAsync(path);
                await app.Documents.OpenAsync(path);
                Tick();
                SelectMirror();
                Assert.Equal("7", Field("abgCount").Text);
                Assert.Equal(.008, app.NonSequential.GetDocument().Objects[1].Parameters.AbgScattering!.Rows[1].A);
                Capture(editor.OpenPropertyControls().OfType<Border>().Single(b => b.Name == "nsc-object-inspector"), "editor.png");
                var session = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                Assert.Equal(9, session.BranchCount);
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                Assert.Equal(1, scene.NonSequentialLayoutResult!.DisplayedSourceCount);
                Assert.Equal(new[] { 1, 2, 3, 4 }, scene.ThreeDimensional!.Surfaces.Select(s => s.SurfaceNumber).Distinct().Order().ToArray());
                Assert.NotEmpty(scene.ThreeDimensional.Rays);
                var model = new OpticSceneControl
                {
                    ViewMode = OpticSceneViewMode.ThreeDimensional,
                    RenderMode = OpticSceneRenderMode.Transparent,
                    FitObjectBounds = true,
                    IncludeRayPathsInObjectFit = true,
                    RayColorMode = OpticSceneRayColorMode.Wavelength,
                    ShowRays = true,
                    RayLineWidth = 2
                };
                window.Content = model;
                window.Width = 1100;
                window.Height = 780;
                model.Scene = scene;
                model.ResetView();
                model.InvalidateVisual();
                Tick();
                model.Measure(new Size(1100, 780));
                model.Arrange(new Rect(0, 0, 1100, 780));
                Capture(model, "edited-layout.png");

                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void SelectMirror()
                {
                    editor.SelectObjects([mirrorId]);
                    Tick();
                    foreach (var expander in editor.OpenPropertyControls().OfType<Expander>())
                        expander.IsExpanded = expander.Name == "nsc-section-abg";
                    Tick();
                }
                TextBox Field(string key) => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
                void Apply()
                {
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tick();
                }
                void Capture(Control panel, string name)
                {
                    if (Environment.GetEnvironmentVariable("OPTICAL_ABG_EVIDENCE") is not { Length: > 0 } folder) return;
                    using var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width),
                        (int)Math.Ceiling(panel.Bounds.Height)), new Vector(96, 96));
                    image.Render(panel);
                    image.Save(Path.Combine(folder, name), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

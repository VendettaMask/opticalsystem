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
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialBooleanEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task ImportedBooleanEditorAppliesLiveParentsPreservesDraftAndUndoAndReopensNativeProject(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1100, Content = editor };
            window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show(); await app.Documents.OpenAsync(Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Geometry Creation", "Boolean Example 4-  a lens mount.ZMX")); Tick();
                var item = app.NonSequential.GetDocument().Objects.Single(o => o.Parameters is Dto.BooleanSolidParameters);
                editor.SelectObjects([item.Id]); Tick();
                foreach (var section in editor.OpenPropertyControls().OfType<Expander>()) section.IsExpanded = section.Name == "nsc-section-geometry";
                Tick(); var expression = Field("booleanExpression"); Assert.Equal("A-B-C-D", expression.Text);
                Assert.Equal("1; 2; 3; 4", Field("booleanParents").Text);
                var revision = app.Events.Revision; expression.Text = "A-K"; Apply();
                Assert.Equal(revision, app.Events.Revision); Assert.Equal("A-K", expression.Text);
                expression.Text = "A-B-C"; Apply(); Assert.Equal("A-B-C", Value());
                Assert.True(app.Documents.Undo()); Assert.Equal("A-B-C-D", Value());
                Assert.True(app.Documents.Redo()); Assert.Equal("A-B-C", Value());
                var project = files.Path("boolean.staropt"); await app.Documents.SaveAsync(project);
                // The imported mount disables bulk absorption, which is independent of the v51 geometry.
                Assert.False(app.NonSequential.GetDocument().TraceSettings.ApplyBulkAbsorption);
                NonSequentialGaussianScatteringTests.RejectDowngrade(project, 62);
                await app.Documents.OpenAsync(project); Tick();
                Assert.False(app.NonSequential.GetDocument().TraceSettings.ApplyBulkAbsorption);
                Assert.Equal("A-B-C", Value()); editor.SelectObjects([item.Id]); Tick();
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                var surface = scene.ThreeDimensional!.Surfaces.Single(s => s.SurfaceNumber == item.ObjectNumber);
                Assert.NotEmpty(surface.Faces); Assert.Equal("Air", surface.Material);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_BOOLEAN_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder);
                    var panel = editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector");
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width), (int)Math.Ceiling(panel.Bounds.Height)), new Vector(96, 96));
                    bitmap.Render(panel); bitmap.Save(Path.Combine(folder, theme + "-" + language + "-boolean.png"), PngBitmapEncoderOptions.Default);
                }

                TextBox Field(string key) => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
                string Value() => ((Dto.BooleanSolidParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == item.Id).Parameters).Solid.Expression;
                void Apply() { editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

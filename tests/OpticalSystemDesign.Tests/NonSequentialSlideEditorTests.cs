using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialSlideEditorTests
{
    [Fact]
    public async Task OriginalSlideEditorDrawsAllObjectsAndKeepsMaskAndScatterEditsOnReopen()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(NonSequentialSlideTests.Original); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var doc = app.NonSequential.GetDocument(); Assert.Equal(4, doc.Objects.Count);
            var mask = doc.Objects.Single(o => o.Parameters.Slide is not null);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1000, Content = editor };
            try
            {
                window.Show(); editor.SelectObjects([mask.Id]); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                foreach (var expander in editor.OpenPropertyControls().OfType<Expander>()) expander.IsExpanded = true;
                window.UpdateLayout();
                editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-width").Text = "12.2";
                editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-scatterSigmaP1").Text = "0.19";
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dto.NonSequentialObjectRowDto Current() => app.NonSequential.GetDocument().Objects.Single(o => o.Id == mask.Id);
                Assert.Equal(12.2, Assert.IsType<Dto.PlaneRectangleParameters>(Current().Parameters).WidthMillimeters);
                Assert.Equal(.19, Current().Parameters.GaussianScattering!.Faces.Single().SigmaP);
                Assert.Equal(mask.Parameters.Slide!.Sha256, Current().Parameters.Slide!.Sha256);
                Assert.True(app.Documents.Undo()); Assert.Equal(.18, Current().Parameters.GaussianScattering!.Faces.Single().SigmaP);
                Assert.True(app.Documents.Redo()); var file = files.Path("editor-slide.staropt"); await app.Documents.SaveAsync(file); await app.Documents.OpenAsync(file);
                Assert.Equal(.19, Current().Parameters.GaussianScattering!.Faces.Single().SigmaP);
                await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                Assert.Equal(doc.Objects.Select(o => o.ObjectNumber), scene.ThreeDimensional!.Surfaces.Select(s => s.SurfaceNumber));
                Assert.All(scene.ThreeDimensional.Surfaces, s => Assert.NotEmpty(s.Faces)); Assert.NotEmpty(scene.ThreeDimensional.Rays);
                var model = new OpticSceneControl
                {
                    Scene = scene,
                    ViewMode = OpticSceneViewMode.ThreeDimensional,
                    RenderMode = OpticSceneRenderMode.Transparent,
                    FitObjectBounds = true,
                    IncludeRayPathsInObjectFit = true,
                    ShowRays = true
                };
                model.ResetView();
                window.Content = model; window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                if (Environment.GetEnvironmentVariable("NSC_SLIDE_EVIDENCE") is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize(1400, 1000), new Vector(96, 96));
                    bitmap.Render(model); bitmap.Save(Path.Combine(folder, "slide-edited-complete-3d.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

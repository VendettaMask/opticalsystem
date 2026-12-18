using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialGrinPrismTests
{
    private static string Example => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
        "GRINs", "GRIN prism.ZMX");

    [Fact]
    public void SplitsInBothHemispheresBeforePropagatingAndRejectsInvalidMedia()
    {
        var source = ZemaxNonSequentialReader.Read(Example);
        Assert.True(source.CanApply);
        var doc = source.OpenDocument();
        var body = doc.Objects[2];
        var mesh = Assert.IsType<MeshObjectParameters>(body.Parameters);
        Assert.Equal(new NonSequentialRadialGradient(1, 1.6, -.001), mesh.Gradient);
        Assert.Throws<InvalidDataException>(() => doc.Replace(body.Id, body with
        {
            Parameters = mesh with { Gradient = mesh.Gradient! with { Quadratic = -.1 } }
        }));
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new RealRay(new(0, 5, 0), new(0, 0, 1), 550)));
        var splits = trace.Branches.Where(b => b.ParentId == trace.Branches[0].Id)
            .ToDictionary(b => b.Segments[0].InteractionKind!.Value, b => b.Segments[0].Intensity);
        Assert.Equal(.475, splits[RayInteractionKind.Transmitted], 12);
        Assert.Equal(.475, splits[RayInteractionKind.DiffuseTransmission], 12);
        Assert.Equal(.025, splits[RayInteractionKind.Reflected], 12);
        Assert.Equal(.025, splits[RayInteractionKind.DiffuseReflection], 12);
        Assert.Contains(trace.Branches, b => b.Segments.Any(s => s.ObjectId == body.Id));
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 10);
    }
    [Fact]
    public async Task EditUndoRedoTraceRenderAndReopenRunThroughTheApplication()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1450, Height = 1100, Content = panel };
            try
            {
                window.Show(); await app.Documents.OpenAsync(Example); Tick();
                await Check("original");
                var id = app.NonSequential.GetDocument().Objects[2].Id;
                panel.SelectObjects([id]); Tick();
                foreach (var section in panel.OpenPropertyControls().OfType<Expander>())
                    section.IsExpanded = section.Name == "nsc-section-geometry";
                Tick();
                panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-grinN0").Text = "1.61";
                panel.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(1.61, Current().BaseIndex);
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal(1.6, Current().BaseIndex);
                Assert.True(app.Documents.Redo()); Tick(); Assert.Equal(1.61, Current().BaseIndex);
                var before = await Check("edited");
                var path = files.Path("grin-prism.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 79);
                await app.Documents.OpenAsync(path); Tick();
                Assert.Equal(1.61, Current().BaseIndex);
                Assert.Equal(before, await Check("reopened"));
            }
            finally { window.Close(); }
            NonSequentialRadialGradient Current()
            {
                var lens = Assert.IsType<Dto.MeshObjectParameters>(app.NonSequential.GetDocument().Objects[2].Parameters);
                Assert.Equal(28, lens.TriangleCount);
                Assert.True(Assert.IsType<Dto.DetectorRectangleParameters>(app.NonSequential.GetDocument().Objects[3].Parameters).NativeDetectorFaceZero);
                return lens.Gradient!;
            }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task<Dto.ScenePoint3Dto[]> Check(string pass)
            {
                var result = await app.NonSequentialAnalysis.TraceAsync(new());
                Assert.Equal(1, result.SourcePowerWatts, 10);
                Assert.InRange(result.DetectorPowerWatts, .1, 1);
                await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                var surfaces = scene.ThreeDimensional!.Surfaces;
                var volume = surfaces.Single(s => s.SurfaceNumber == 3);
                Assert.NotEmpty(volume.Faces);
                var segments = scene.ThreeDimensional.Rays.SelectMany(r => r.Segments).ToArray();
                Assert.Contains(segments, s => s.TargetSurfaceNumber == 3);
                Assert.True(segments.Length > 100);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_GRIN_PRISM_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder);
                    var model = new OpticSceneControl
                    {
                        ViewMode = OpticSceneViewMode.ThreeDimensional,
                        RenderMode = OpticSceneRenderMode.Transparent,
                        FitObjectBounds = true,
                        ShowRays = true
                    };
                    var display = new Window { Width = 1000, Height = 750, Content = model };
                    try
                    {
                        display.Show(); model.Scene = scene; model.ResetView(); model.InvalidateVisual();
                        Dispatcher.UIThread.RunJobs(); display.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 750), new Vector(96, 96));
                        bitmap.Render(model); bitmap.Save(Path.Combine(folder, pass + ".png"), PngBitmapEncoderOptions.Default);
                    }
                    finally { display.Close(); }
                }
                return surfaces.SelectMany(s => s.Faces).SelectMany(f => f.Points).Concat(segments.Select(s => s.End)).ToArray();
            }
        }, CancellationToken.None);
    }
}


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
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using Dto = OpticalSystemDesign.Application.Contracts;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialGradiumTests
{
    private static string Example => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
        "GRINs", "Gradium NSC.ZMX");

    [Fact]
    public void NativeAxialMomentumAndIndexMatchTheFullDataTrajectory()
    {
        var source = ZemaxNonSequentialReader.Read(Example);
        Assert.True(source.CanApply);
        var doc = source.OpenDocument();
        var body = doc.Objects[1];
        var lens = Assert.IsType<StandardLensParameters>(body.Parameters);
        Assert.Equal(new NonSequentialGradium("G41SFN", 1, .25), lens.Gradium);
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new RealRay(new(-4.568811140437608, 3.5997019086490205, 0), new(0, 0, 1), 550)));
        var steps = Assert.Single(result.Branches).Segments;
        Assert.Equal(26, steps.Count);
        Assert.Equal(10.480006750904344, steps[1].End.Z, 12);
        Assert.Equal(.9994245938515006, steps[1].OutgoingDirection.Z, 13);
        Assert.Equal(.046465404732870065, steps[^2].OutgoingDirection.X, 13);
        Assert.Equal(-.018614280961755547, steps[^1].End.X, 12);
        Assert.Equal(.01466592963606983, steps[^1].End.Y, 12);
        Assert.Equal(113.64924029522776, steps[^1].CumulativeOpticalPathLength, 10);
        Assert.Throws<InvalidDataException>(() => doc.Replace(body.Id, body with
        {
            Parameters = lens with { Gradium = lens.Gradium! with { OffsetMillimeters = 12 } }
        }));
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
                var id = app.NonSequential.GetDocument().Objects[1].Id;
                panel.SelectObjects([id]); Tick();
                foreach (var section in panel.OpenPropertyControls().OfType<Expander>())
                    section.IsExpanded = section.Name == "nsc-section-geometry";
                Tick();
                panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-gradiumOffset").Text = "1.1";
                panel.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(1.1, Current().OffsetMillimeters);
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal(1.0, Current().OffsetMillimeters);
                Assert.True(app.Documents.Redo()); Tick(); Assert.Equal(1.1, Current().OffsetMillimeters);
                var before = await Check("edited");
                var path = files.Path("gradium.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 78);
                await app.Documents.OpenAsync(path); Tick();
                Assert.Equal(1.1, Current().OffsetMillimeters);
                Assert.Equal(before, await Check("reopened"));
            }
            finally { window.Close(); }
            NonSequentialGradium Current()
            {
                var lens = Assert.IsType<Dto.StandardLensParameters>(app.NonSequential.GetDocument().Objects[1].Parameters);
                Assert.Equal("G41SFN", lens.Gradium!.Stock);
                Assert.True(Assert.IsType<Dto.DetectorRectangleParameters>(app.NonSequential.GetDocument().Objects[2].Parameters).NativeDetectorFaceZero);
                return lens.Gradium!;
            }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task<Dto.ScenePoint3Dto[]> Check(string pass)
            {
                var result = await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: files.Path(pass + ".starrdb")));
                Assert.Equal(1, result.SourcePowerWatts, 10);
                Assert.Equal(1, result.DetectorPowerWatts, 10);
                await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                var surfaces = scene.ThreeDimensional!.Surfaces;
                var volume = surfaces.Single(s => s.SurfaceNumber == 2);
                Assert.NotEmpty(volume.Faces);
                var segments = scene.ThreeDimensional.Rays.SelectMany(r => r.Segments).ToArray();
                Assert.Contains(segments, s => s.TargetSurfaceNumber == 2);
                Assert.True(segments.Length > 100);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_GRADIUM_EVIDENCE") is { } folder)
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

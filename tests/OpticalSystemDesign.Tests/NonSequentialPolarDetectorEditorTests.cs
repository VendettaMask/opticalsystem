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
public sealed class NonSequentialPolarDetectorEditorTests
{
    [Fact]
    public async Task LedEditorKeepsTheFullCapGeometryAllObjectsAndActualEditsAfterReopen()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(NonSequentialPolarDetectorTests.Original); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var doc = app.NonSequential.GetDocument(); Assert.Equal(11, doc.Objects.Count);
            var detector = doc.Objects.Single(o => o.Parameters is Dto.DetectorRectangleParameters { Polar: not null });
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1000, Content = editor };
            try
            {
                window.Show(); editor.SelectObjects([detector.Id]); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                foreach (var expander in editor.OpenPropertyControls().OfType<Expander>()) expander.IsExpanded = true; window.UpdateLayout();
                editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-polarRadius").Text = "11";
                editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-polarMaximum").Text = "170";
                editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-pixelsX").Text = "191";
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dto.DetectorRectangleParameters Current() => Assert.IsType<Dto.DetectorRectangleParameters>(app.NonSequential.GetDocument().Objects.Single(o => o.Id == detector.Id).Parameters);
                Assert.Equal(11, Current().Polar!.RadiusMillimeters); Assert.Equal(170, Current().Polar!.MaximumAngleDegrees); Assert.Equal(191, Current().PixelsX);
                Assert.True(app.Documents.Undo()); Assert.Equal(10, Current().Polar!.RadiusMillimeters); Assert.True(app.Documents.Redo());
                var file = files.Path("led-edited.staropt"); await app.Documents.SaveAsync(file); await app.Documents.OpenAsync(file);
                Assert.Equal(11, Current().Polar!.RadiusMillimeters); Assert.Equal(170, Current().Polar!.MaximumAngleDegrees); Assert.Equal(191, Current().PixelsX);
                await app.NonSequentialAnalysis.PrepareLayoutSessionAsync(); var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                // Viewer/database integration uses the file's actual layout rays;
                // the separate full-scene test retains its million analysis rays.
                await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
                    AnalysisRays: false, RayDatabasePath: files.Path("led-layout.starrdb")));
                var view = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, Dto.NonSequentialDetectorSpace.Position, Dto.NonSequentialDetectorDataType.PixelPower));
                Assert.True(view.PolarGrid); Assert.Equal(Dto.NonSequentialDetectorSpace.Angle, view.Space); Assert.Equal("deg", view.XUnit);
                Assert.Equal(0, view.XCoordinate(0)); Assert.Equal(170, view.XCoordinate(190)); Assert.Equal(0, view.YCoordinate(0)); Assert.Equal(358, view.YCoordinate(179));
                var csv = NonSequentialDetectorDisplay.ExportCsv(view); Assert.Contains("polar_deg,azimuth_deg,value", csv);
                using (var viewer = new NonSequentialDetectorViewerPanel(app.NonSequential, app.NonSequentialAnalysis))
                {
                    window.Content = viewer; window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                    viewer.OpenDetectorSettings();
                    Assert.DoesNotContain(viewer.GetVisualDescendants().OfType<ComboBox>().SelectMany(c => c.Items.Cast<object>()),
                        v => v is Dto.NonSequentialDetectorSpace.Position);
                }
                Assert.NotNull(scene.ThreeDimensional); Assert.NotEmpty(scene.ThreeDimensional.Rays);
                var physical = doc.Objects.Where(o => o.Kind != Dto.NonSequentialObjectKind.Null).ToArray();
                foreach (var obj in physical) Assert.NotEmpty(scene.ThreeDimensional.Surfaces.Single(s => s.SurfaceNumber == obj.ObjectNumber).Faces);
                Assert.True(scene.ThreeDimensional.Surfaces.Single(s => s.SurfaceNumber == detector.ObjectNumber).Faces.Count() > 2000);
                var model = new OpticSceneControl
                {
                    Scene = scene,
                    ViewMode = OpticSceneViewMode.ThreeDimensional,
                    RenderMode = OpticSceneRenderMode.Transparent,
                    FitObjectBounds = true,
                    IncludeRayPathsInObjectFit = true,
                    ShowRays = true
                }; model.ResetView(); window.Content = model; window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
                if (Environment.GetEnvironmentVariable("NSC_POLAR_EVIDENCE") is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize(1400, 1000), new Vector(96, 96));
                    bitmap.Render(model); bitmap.Save(Path.Combine(folder, "led-edited-complete-3d.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

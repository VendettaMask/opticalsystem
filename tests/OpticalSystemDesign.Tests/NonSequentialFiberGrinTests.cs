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
public sealed class NonSequentialFiberGrinTests
{
    private static string Example => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
        "Fibers", "grating-grin-fiber.ZMX");

    private static string WithCatalog(CameraSensorFileTests.TemporaryFiles files)
    {
        // Independent test fixture equivalent at the sole design wavelength.
        var file = files.Path("optics.ZMX");
        File.Copy(Example, file);
        File.WriteAllText(files.Path("COATING.DAT"), """
            MATE MGF2
            .5 1.37978 0
            .7 1.37608 0

            MATE ZNS
            .5 2.4190751 0
            .7 2.3317272 0

            MATE AL2O3
            .6 1.59 0
            1.6 1.56 0

            COAT HEAR2
            MGF2 .25
            ZNS .50
            AL2O3 .75
            """);
        return file;
    }

    [Fact]
    public void PreservesFilmsBulkModelAndBlocksUnsupportedTransport()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var file = WithCatalog(files);
        var result = ZemaxNonSequentialReader.Read(file);
        Assert.True(result.CanApply, string.Join(" ", result.Diagnostics));
        var doc = result.OpenDocument();
        var body = Assert.IsType<BoxParameters>(doc.Objects[5].Parameters);
        Assert.Equal(new NonSequentialRadialGradient(1, 1.5, -.001), body.Gradient);
        Assert.Equal(2, body.BulkScatter!.MeanFreePathMillimeters);
        Assert.False(doc.TraceSettings.TraceSurfaceScattering);
        Assert.True(doc.TraceSettings.UsePolarization);
        Assert.True(doc.TraceSettings.SplitFresnelRays);
        Assert.Equal(2, body.IdealCoatings!.Faces.Count);
        Assert.Equal(3, ((StandardLensParameters)doc.Objects[3].Parameters).LayeredCoating!.Layers.Count);
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = true };
        Assert.Throws<NotSupportedException>(() => doc.Validate());
        File.WriteAllText(files.Path("COATING.DAT"), "COAT UNKNOWN");
        Assert.False(ZemaxNonSequentialReader.Read(file).CanApply);
    }

    [Fact]
    public void MeasuredInputPolarizationsMatchNativeBranchesBeforeAndAfterGradientEdit()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var doc = ZemaxNonSequentialReader.Read(WithCatalog(files)).OpenDocument();
        // First launch of each independent full-data native trace. The stock source
        // randomizes polarization. Only its initial Jones vector is replayed here.
        Check(.0024940511207619427, .004259756787834332, .05046439865565967, .08619152307180897,
            [(11, -2.4795153750589183, .003105789544746461), (12, .3305273608026409, .0031054782382614514),
             (13, 1.7500275769468108, .003105830750274325)]);
        var prism = doc.Objects[5];
        var box = Assert.IsType<BoxParameters>(prism.Parameters);
        doc.Replace(prism.Id, prism with { Parameters = box with { Gradient = box.Gradient! with { Quadratic = -.0008 } } });
        Check(-.0837476415306742, -.03245762328860905, .04099298446899044, .015887430655381018,
            [(11, -1.4468009735449798, .0003690127703809135), (13, 1.9185018742702782, .00310527261191043)]);

        void Check(double xr, double xi, double yr, double yi, (int Detector, double Y, double Power)[] expected)
        {
            var source = doc.Objects[0];
            var point = Assert.IsType<SourcePointParameters>(source.Parameters);
            var jones = new SystemPolarization(false, double.Hypot(xr, xi), double.Hypot(yr, yi),
                Math.Atan2(xi, xr) * 180 / Math.PI, Math.Atan2(yi, yr) * 180 / Math.PI);
            doc.Replace(source.Id, source with
            {
                Parameters = point with
                {
                    AnalysisRayCount = 1,
                    PowerWatts = .01,
                    Physics = new NonSequentialSourcePhysics(jones)
                }
            });
            var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(SourceObjectId: source.Id));
            var detectors = doc.Objects.Where(o => o.Parameters is DetectorRectangleParameters).Select(o => o.Id).ToHashSet();
            var hits = result.Branches.Select(b => b.Segments.Last()).Where(s => s.ObjectId is { } id && detectors.Contains(id)).ToArray();
            Assert.Equal(expected.Length, hits.Length);
            foreach (var sample in expected)
            {
                var hit = Assert.Single(hits, h => h.ObjectId == doc.Objects[sample.Detector - 1].Id);
                Assert.Equal(0, hit.FaceNumber);
                Assert.Equal(sample.Y, hit.End.Y, 12);
                Assert.InRange(Math.Abs(sample.Power - hit.Intensity), 0, 2e-10);
            }
        }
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
                window.Show(); await app.Documents.OpenAsync(WithCatalog(files)); Tick();
                await Check("original");
                var id = app.NonSequential.GetDocument().Objects[5].Id;
                panel.SelectObjects([id]); Tick();
                foreach (var section in panel.OpenPropertyControls().OfType<Expander>())
                    section.IsExpanded = section.Name == "nsc-section-geometry";
                Tick();
                panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-grinA").Text = "-0.0008";
                panel.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(-.0008, Current().Quadratic);
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal(-.001, Current().Quadratic);
                Assert.True(app.Documents.Redo()); Tick(); Assert.Equal(-.0008, Current().Quadratic);
                var before = await Check("edited");
                var path = files.Path("fiber.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 77);
                await app.Documents.OpenAsync(path); Tick();
                Assert.Equal(-.0008, Current().Quadratic);
                Assert.Equal(before, await Check("reopened"));
            }
            finally { window.Close(); }
            NonSequentialRadialGradient Current()
            {
                var lens = Assert.IsType<Dto.BoxParameters>(app.NonSequential.GetDocument().Objects[5].Parameters);
                Assert.Equal(2, lens.IdealCoatings!.Faces.Count);
                Assert.True(Assert.IsType<Dto.DetectorRectangleParameters>(app.NonSequential.GetDocument().Objects[10].Parameters).NativeDetectorFaceZero);
                return lens.Gradient!;
            }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task<Dto.ScenePoint3Dto[]> Check(string pass)
            {
                var result = await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: files.Path(pass + ".starrdb")));
                Assert.Equal(3, result.SourcePowerWatts, 11);
                Assert.True(result.DetectorPowerWatts > 1);
                await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                var surfaces = scene.ThreeDimensional!.Surfaces;
                var volume = surfaces.Single(s => s.SurfaceNumber == 6);
                Assert.NotEmpty(volume.Faces);
                var segments = scene.ThreeDimensional.Rays.SelectMany(r => r.Segments).ToArray();
                Assert.Contains(segments, s => s.TargetSurfaceNumber == 6);
                Assert.True(segments.Length > 100);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_FIBER_EVIDENCE") is { } folder)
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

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
public sealed class NonSequentialGrinTests
{
    private static string Example => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
        "Geometry Creation", "Array Example 2-  an array of GRIN lenses.ZMX");

    private static NonSequentialDocument Read()
    {
        var result = ZemaxNonSequentialReader.Read(Example);
        Assert.True(result.CanApply, string.Join(Environment.NewLine, result.Diagnostics));
        return result.OpenDocument();
    }

    [Fact]
    public void FullNativeArrayMatchesBothRaysAndUsesLocalCellCoordinates()
    {
        var doc = Read();
        var lens = Assert.IsType<StandardLensParameters>(doc.Objects[1].Parameters);
        Assert.Equal(new NonSequentialRadialGradient(.1, 1.5, -.5), lens.Gradient);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new());
        Assert.Equal(2, trace.EnergyBalance.EscapedPowerWatts);
        Assert.Equal(0, trace.EnergyBalance.TruncatedPowerWatts);
        Assert.Equal(2, trace.Branches.Count);
        Assert.Equal(175, trace.SegmentCount);
        // Reference from OpticStudio full-data ZRD. Do not count interior integration
        // records as new interfaces or new branches.
        var first = Hits(0);
        var second = Hits(3);
        Assert.Equal([1, 2, 1, 2], first.Select(s => s.FaceNumber).ToArray());
        Assert.Equal([1, 2], second.Select(s => s.FaceNumber).ToArray());
        Assert.Equal(.823673019291535, first[0].End.Y, 12);
        Assert.Equal(1.21654156288311, first[1].End.Y, 12);
        Assert.Equal(-.08223696229155836, first[1].OutgoingDirection.Y, 12);
        Assert.Equal(.803959254474416, first[2].End.Y, 12);
        Assert.Equal(.127224542634587, first[3].End.Y, 12);
        Assert.Equal(.9206699917909866, first[3].OutgoingDirection.Y, 12);
        Assert.Equal(21.24566751154377, first[3].CumulativeOpticalPathLength, 12);
        Assert.Equal(10.21654156288311, second[1].End.Y, 12);
        Assert.Equal(-.0822369622915572, second[1].OutgoingDirection.Y, 12);
        Assert.Equal(8.49179798427297, second[1].CumulativeOpticalPathLength, 12);

        NonSequentialRaySegment[] Hits(int source) => trace.Branches.Single(b => b.SourceObjectId == doc.Objects[source].Id)
            .Segments.Where(s => s.ObjectId == doc.Objects[1].Id).ToArray();
    }

    [Fact]
    public void ReverseAxialSideAndInteriorRaysRespectTheAnalyticBoundaryAndBudgets()
    {
        var doc = Read();
        var tracer = new NonSequentialDocumentTracer();
        var materials = Optic.CreateBlank().Materials;
        var reverse = Trace(new(0, 1, 6), new(0, 0, -1));
        Assert.Equal([2, 1], reverse.Select(s => s.FaceNumber).ToArray());
        Assert.Equal(8.5, reverse[1].CumulativeOpticalPathLength, 12);
        var fromInside = Trace(new(0, 1, 2), new(1, 0, 0));
        Assert.Equal(0, Assert.Single(fromInside).FaceNumber);
        Assert.Equal(1, fromInside[0].End.X, 12);
        Assert.Equal(2, fromInside[0].End.Z, 12);
        var limited = tracer.Trace(doc, materials, new(MaximumSegmentsPerRay: 7));
        Assert.Equal(2, limited.EnergyBalance.TruncatedPowerWatts);
        Assert.All(limited.Branches, b =>
        {
            Assert.Equal(NonSequentialTerminationReason.MaximumSegments, b.TerminationReason);
            Assert.Equal(7, b.Segments.Count);
        });

        NonSequentialRaySegment[] Trace(Vector3D p, Vector3D d) => tracer.Trace(doc, materials,
            new(DirectRay: new RealRay(p, d, 550))).Branches.Single().Segments.Where(s => s.ObjectId != null).ToArray();
    }

    [Fact]
    public void CylinderSideNumberIsReportedOnlyForNativeBlocksAndTheirInstances()
    {
        var doc = Read();
        var item = doc.Objects[1];
        var lens = Assert.IsType<StandardLensParameters>(item.Parameters);
        Assert.True(lens.CylinderBlockFaceNumbers);
        Check(0);
        // Same name, geometry, material, position and template reference. A hand-built
        // standard lens has no native cylinder provenance, including on legacy load.
        var handmade = new StandardLensParameters(0, 0, 0, 0, 5, 1, "Air");
        doc.Replace(item.Id, item with { Parameters = handmade });
        Check(3);

        void Check(int reportFace)
        {
            foreach (var p in new Vector3D[] { new(-2, 1, 2), new(-2, 10, 12) })
            {
                var ray = new RealRay(p, new(1, 0, 0), 550);
                var physical = NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(ray);
                Assert.Equal(3, physical!.FaceNumber);
                var branch = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
                    new(DirectRay: ray)).Branches.Single();
                var contacts = branch.Segments.Where(s => s.ObjectId == item.Id).ToArray();
                Assert.Equal(2, contacts.Length);
                Assert.All(contacts, s => Assert.Equal(reportFace, s.FaceNumber));
                Assert.Equal(-1, contacts[0].End.X, 12);
                Assert.Equal(1, contacts[1].End.X, 12);
            }
        }
    }

    [Fact]
    public void UnsupportedNativeLawsInvalidProfilesAndIncompatibleExecutionRemainBlocked()
    {
        var raw = File.ReadAllText(Example);
        foreach (var replacement in new[] { "unknown.dll", "../GRIN1.DLL", "GRIN1.DLL ignored" })
            Assert.False(ZemaxNonSequentialReader.Parse(raw.Replace("GRIN1.DLL", replacement)).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(raw.Replace("NSOG 2 ", "NSOG 1 ")).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(raw.Replace("NSOG 12 0.", "NSOG 12 1.")).CanApply);
        var doc = Read();
        var item = doc.Objects[1];
        var lens = (StandardLensParameters)item.Parameters;
        var p = lens.Gradient!;
        foreach (var bad in new[] { p with { MaximumStep = 0 }, p with { Quadratic = -1 },
            p with { PeriodX = 1 }, p with { Linear = double.NaN } })
            Assert.Throws<InvalidDataException>(() => doc.Replace(item.Id, item with { Parameters = lens with { Gradient = bad } }));
        Assert.Throws<NotSupportedException>(() => doc.Replace(item.Id, item with { Parameters = lens with { FrontRadiusMillimeters = 20 } }));
        Assert.Equal(lens, doc.Objects[1].Parameters);
        doc.TraceSettings = doc.TraceSettings with { UsePolarization = true };
        Assert.Throws<NotSupportedException>(() => new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new()));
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
                await Check("original", 6);
                var id = app.NonSequential.GetDocument().Objects[1].Id;
                panel.SelectObjects([id]); Tick();
                foreach (var section in panel.OpenPropertyControls().OfType<Expander>())
                    section.IsExpanded = section.Name == "nsc-section-geometry";
                Tick();
                panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-grinA").Text = "-0.35";
                panel.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(-.35, Current().Quadratic);
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal(-.5, Current().Quadratic);
                Assert.True(app.Documents.Redo()); Tick(); Assert.Equal(-.35, Current().Quadratic);
                var before = await Check("edited", 4);
                var path = files.Path("grin.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 75);
                await app.Documents.OpenAsync(path); Tick();
                Assert.Equal(-.35, Current().Quadratic);
                Assert.Equal(before, await Check("reopened", 4));
            }
            finally { window.Close(); }
            NonSequentialRadialGradient Current()
            {
                var lens = Assert.IsType<Dto.StandardLensParameters>(app.NonSequential.GetDocument().Objects[1].Parameters);
                Assert.True(lens.CylinderBlockFaceNumbers);
                return lens.Gradient!;
            }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            async Task<Dto.ScenePoint3Dto[]> Check(string pass, int boundaryCount)
            {
                var result = await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: files.Path(pass + ".starrdb")));
                Assert.Equal(2, result.EscapedPowerWatts, 12);
                await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                var surfaces = scene.ThreeDimensional!.Surfaces;
                var single = surfaces.Single(s => s.SurfaceNumber == 2);
                var array = surfaces.Single(s => s.SurfaceNumber == 3);
                Assert.NotEmpty(single.Faces);
                Assert.Equal(3 * single.Faces.Count, array.Faces.Count);
                var segments = scene.ThreeDimensional.Rays.SelectMany(r => r.Segments).ToArray();
                Assert.Equal(boundaryCount, segments.Count(s => s.TargetSurfaceNumber == 2));
                Assert.True(segments.Length > 100);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_GRIN_EVIDENCE") is { } folder)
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

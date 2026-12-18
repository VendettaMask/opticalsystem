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
using Dto = OpticalSystemDesign.Application.Contracts;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialSweepTests
{
    private static string Example => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
        "Geometry Creation", "Swept Object Example 1-  a ring lens.ZMX");

    private static NonSequentialDocument Read()
    {
        var result = ZemaxNonSequentialReader.Read(Example);
        Assert.True(result.CanApply, string.Join(Environment.NewLine, result.Diagnostics));
        return result.OpenDocument();
    }

    private static NonSequentialRaySegment[] Trace(NonSequentialDocument doc, Vector3D origin, Vector3D direction) =>
        new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(DirectRay: new RealRay(origin, direction, 550))).Branches.Single().Segments
            .Where(s => s.ObjectId == doc.Objects[1].Id).ToArray();

    [Fact]
    public void AllSixFacesArePhysicalAndSignedArcEditsKeepTheirParentLive()
    {
        var doc = Read();
        var parent = doc.Objects[0];
        var item = doc.Objects[1];
        var sweep = Assert.IsType<SweptObjectParameters>(item.Parameters);
        Assert.Equal(parent.Id, sweep.ParentId);
        Assert.Throws<InvalidOperationException>(() => doc.Remove(parent.Id));
        Assert.Throws<InvalidOperationException>(() => doc.RemoveObjects(new HashSet<Guid> { parent.Id }));
        var forward = Trace(doc, new(20.5, 0, -3), new(0, 0, 1));
        var reverse = Trace(doc, new(20.5, 0, 3), new(0, 0, -1));
        Assert.Equal([3, 1], forward.Select(h => h.FaceNumber).ToArray());
        Assert.Equal([1, 3], reverse.Select(h => h.FaceNumber).ToArray());
        Assert.Equal(2 - Math.Sqrt(3.75), forward[0].End.Z, 12);
        Assert.Equal(forward[0].End.Z, reverse[1].End.Z, 12);
        Assert.Equal(forward[1].End.Z, reverse[0].End.Z, 12);
        Assert.Equal([2, 0], Trace(doc, new(24, 0, .5), new(-1, 0, 0)).Select(h => h.FaceNumber).ToArray());
        Assert.Equal([5, 2], Trace(doc, new(-4, -20, .5), new(1, 0, 0)).Select(h => h.FaceNumber).ToArray());
        Assert.Equal([4, 2], Trace(doc, new(-4, 20, .5), new(1, 0, 0)).Select(h => h.FaceNumber).ToArray());
        Assert.Empty(Trace(doc, new(-20.5, 0, -3), new(0, 0, 1)));
        doc.Replace(parent.Id, parent with { Parameters = ((StandardLensParameters)parent.Parameters) with { FrontRadiusMillimeters = 2.5 } });
        doc.Replace(item.Id, item with { Parameters = sweep with { Center = new(.25, 22, 0), AngleDegrees = -120 } });
        Assert.Empty(Trace(doc, new(22.75, 2, -3), new(0, 0, 1)));
        var hit = Trace(doc, new(-22.25, 2, -3), new(0, 0, 1));
        Assert.Equal(2.5 - Math.Sqrt(2.5 * 2.5 - .25 * .25 - .5 * .5), hit[0].End.Z, 12);
    }

    [Fact]
    public void ConicAndFlatSheetsShareExactWorldTransformsAndLiveOffsets()
    {
        var doc = Read();
        var lens = doc.Objects[0];
        var item = doc.Objects[1];
        doc.Replace(lens.Id, lens with
        {
            Parameters = ((StandardLensParameters)lens.Parameters) with
            {
                FrontRadiusMillimeters = 4,
                FrontConic = -1,
                BackRadiusMillimeters = 0
            }
        });
        doc.Replace(item.Id, item with
        {
            LocalCoordinateSystem = new(new(5, 7, 13), 10, 26, -18),
            Parameters = ((SweptObjectParameters)item.Parameters) with { Center = new(.2, 10, 3), AngleDegrees = 150 }
        });
        var hit = Trace(doc, doc.ToWorldPoint(item.Id, new(10.7, 10, -3)), doc.ToWorldDirection(item.Id, new(0, 0, 1)));
        Assert.Equal(2, hit.Length);
        Assert.Equal((.5 * .5 + .2 * .2) / 8, doc.ToLocalPoint(item.Id, hit[0].End).Z, 12);
        Assert.Equal(1, doc.ToLocalPoint(item.Id, hit[1].End).Z, 12);
    }

    [Fact]
    public void ClosedMeshHasTwoOppositeIncidencesPerEdgeAndDoesNotSetTraceAccuracy()
    {
        var doc = Read();
        var item = doc.Objects[1];
        var sweep = (SweptObjectParameters)item.Parameters;
        var direction = new Vector3D(.04, -.05, Math.Sqrt(1 - .04 * .04 - .05 * .05));
        foreach (var angle in new[] { 180, -120, 360 })
        {
            var geometry = sweep with { AngleDegrees = angle };
            doc.Replace(item.Id, item with { Parameters = geometry });
            var mesh = NonSequentialDisplayGeometry.LocalFaces(doc, doc.Objects[1]);
            var edges = new Dictionary<(Vector3D, Vector3D), int>();
            foreach (var face in mesh)
                for (var i = 0; i < face.Length; i++)
                {
                    var edge = (face[i], face[(i + 1) % face.Length]);
                    Assert.True(edges.TryAdd(edge, 1));
                }
            Assert.All(edges.Keys, edge => Assert.True(edges.ContainsKey((edge.Item2, edge.Item1))));
            var origin = new Vector3D(Math.Sign(angle) * 20.25, 0, -3);
            var original = Trace(doc, origin, direction);
            Assert.Equal(2, original.Length);
            doc.Replace(item.Id, item with { Parameters = geometry with { ChordTolerance = .001 } });
            Assert.True(NonSequentialDisplayGeometry.LocalFaces(doc, doc.Objects[1]).Length > mesh.Length);
            Assert.Equal(original, Trace(doc, origin, direction));
        }
    }

    [Fact]
    public void UnknownCadFlagsUnsupportedSectionsAndInvalidEditsCannotBeApplied()
    {
        var original = File.ReadAllText(Example);
        Assert.False(ZemaxNonSequentialReader.Parse(original.Replace("NSCS 37 0.010000 2", "NSCS 37 0.010000 3")).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(original.Replace("NSOD 16 1.000000000000E+00", "NSOD 16 0.000000000000E+00")).CanApply);
        var doc = Read();
        var item = doc.Objects[1];
        var sweep = (SweptObjectParameters)item.Parameters;
        Assert.Throws<NotSupportedException>(() => doc.Replace(item.Id, item with { Parameters = sweep with { Axis = new(1, 0, 0) } }));
        foreach (var invalid in new[] { sweep with { ParentId = item.Id }, sweep with { AngleDegrees = 0 },
            sweep with { Center = default }, sweep with { Center = new(3, 20, 0) } })
            Assert.Throws<InvalidDataException>(() => doc.Replace(item.Id, item with { Parameters = invalid }));
        Assert.Equal(sweep, doc.Objects[1].Parameters);
    }

    [Fact]
    public async Task RealSourceRunsInTheAppAndReopensWithBothIntersections()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(Example);
            Assert.DoesNotContain(app.NonSequential.GetDocument().Objects, o => o.Parameters is Dto.SourceParameters);
            var id = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            var source = app.NonSequential.GetDocument().Objects.Single(o => o.Id == id);
            app.NonSequential.UpdateObject(new(source.Id, source.Enabled, source.Visible, source.Kind, source.Name,
                null, null, 20.5, 0, -3, 0, 0, 0, new Dto.SourceRayParameters(1, 1, new(0, 0, 0), new(0, 0, 1))));
            var first = await TraceScene("first");
            var path = files.Path("source.staropt");
            await app.Documents.SaveAsync(path);
            await app.Documents.OpenAsync(path);
            Assert.Equal(first, await TraceScene("reopened"));

            async Task<Dto.ScenePoint3Dto[]> TraceScene(string pass)
            {
                var result = await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: files.Path(pass + ".starrdb")));
                Assert.Equal(1, result.EscapedPowerWatts, 12);
                await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                var rays = scene.ThreeDimensional!.Rays;
                var hits = Assert.Single(rays).Segments.Where(s => s.TargetSurfaceNumber == 2).Select(s => s.End).ToArray();
                Assert.Equal(2, hits.Length);
                Assert.Equal(2 - Math.Sqrt(3.75), hits[0].Z, 12);
                Assert.Equal(Math.Sqrt(3.75) - 1, hits[1].Z, 12);
                if (pass == "reopened" && Environment.GetEnvironmentVariable("OPTICAL_NSC_SWEEP_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder);
                    var model = new OpticSceneControl
                    {
                        ViewMode = OpticSceneViewMode.ThreeDimensional,
                        RenderMode = OpticSceneRenderMode.Transparent,
                        FitObjectBounds = true,
                        ShowRays = true
                    };
                    var window = new Window { Width = 1000, Height = 750, Content = model };
                    try
                    {
                        window.Show(); model.Scene = scene; model.ResetView(); model.InvalidateVisual();
                        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 750), new Vector(96, 96));
                        bitmap.Render(model); bitmap.Save(Path.Combine(folder, "reopened.png"), PngBitmapEncoderOptions.Default);
                    }
                    finally { window.Close(); }
                }
                return hits;
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task EditUndoRedoAndReopenPreserveLiveSolidAndFullScene()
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
                var id = app.NonSequential.GetDocument().Objects[1].Id;
                panel.SelectObjects([id]); Tick();
                foreach (var section in panel.OpenPropertyControls().OfType<Expander>())
                    section.IsExpanded = section.Name == "nsc-section-geometry";
                Tick();
                Field("sweepAngle").Text = "-120";
                Field("sweepCenterY").Text = "22";
                panel.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal(-120, Current().AngleDegrees); Assert.Equal(22, Current().Center.Y);
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal(180, Current().AngleDegrees);
                Assert.True(app.Documents.Redo()); Tick(); Assert.Equal(-120, Current().AngleDegrees);
                var before = await Points();
                var path = files.Path("sweep.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 73);
                await app.Documents.OpenAsync(path); Tick();
                Assert.Equal(-120, Current().AngleDegrees); Assert.Equal(22, Current().Center.Y);
                Assert.Equal(before, await Points());

                async Task<Dto.ScenePoint3Dto[]> Points()
                {
                    var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                    var surface = scene.ThreeDimensional!.Surfaces.Single(s => s.SurfaceNumber == 2);
                    Assert.NotEmpty(surface.Faces);
                    return surface.Faces.SelectMany(f => f.Points).ToArray();
                }
            }
            finally { window.Close(); }
            TextBox Field(string key) => panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
            SweptObjectParameters Current() => ((Dto.SweptObjectParameters)app.NonSequential.GetDocument().Objects[1].Parameters).Sweep;
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        }, CancellationToken.None);
    }
}

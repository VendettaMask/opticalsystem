using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialStepDisplayTests
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential");
    private static string Design => Path.Combine(Root, "Miscellaneous", "Freeform optimization.zmx");

    [Theory]
    [InlineData("Miscellaneous", "Freeform optimization.zmx")]
    [InlineData("Phosphors and Fluorescence", "White LED Phosphor.zmx")]
    public void VisibleIgnoredCadIsClosedAndContainsEveryNativeFace(string group, string name)
    {
        var import = ZemaxNonSequentialReader.Read(Path.Combine(Root, group, name));
        var part = Assert.Single(import.Objects, o => o.Type == "NSC_IMPT").MappedObject!;
        Assert.NotNull(part);
        Assert.True(part.Visible);
        Assert.False(part.Enabled);
        var p = Assert.IsType<MeshObjectParameters>(part.Parameters);
        var step = Assert.IsType<NonSequentialStepDisplay>(p.StepDisplay);
        Assert.Equal(86, step.Surfaces);
        Assert.True(step.BoundaryDeviation);
        Assert.Contains(import.Diagnostics, d => d.Code == "StepBoundaryDeviation" && !d.Blocking);
        var mesh = import.MappedMeshes.Single(m => m.Id == p.MeshAssetId);
        Assert.True(mesh.IsClosed && mesh.IsConnected && mesh.IsManifold && mesh.IsOrientable);
        Assert.False(mesh.HasSelfIntersections);
        Assert.Equal(Enumerable.Range(1, 86), mesh.GetGeometry().Triangles.Select(t => t.FaceNumber).Distinct().Order());
        Assert.InRange(mesh.SignedVolumeCubicMillimeters, 15.7, 15.8);
        Assert.Equal(-1.4, mesh.BoundsMinimum.X, 10);
        Assert.Equal(.8, mesh.BoundsMaximum.Z, 10);
        Assert.Equal(-1.025, mesh.BoundsMinimum.Z, 10);
        var file = Path.Combine(Root, "Objects", "CAD Files", mesh.OriginalFileName);
        Assert.Equal(File.ReadAllBytes(file), Convert.FromBase64String(step.SourceBase64));
        Assert.Equal(File.ReadAllBytes(file + ".ZMN"), Convert.FromBase64String(step.SurfaceMapBase64!));
    }

    [Fact]
    public void NeitherActivationNorRemovingSourceMetadataCanTurnADrawingIntoOpticalFacets()
    {
        var import = ZemaxNonSequentialReader.Read(Design);
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.Document!;
        var part = doc.Objects[0]; var p = (MeshObjectParameters)part.Parameters;
        Assert.Throws<InvalidDataException>(() => doc.Replace(part.Id, part with { Enabled = true }));
        Assert.Throws<InvalidDataException>(() => doc.Replace(part.Id, part with { Enabled = true, Parameters = p with { StepDisplay = null } }));
        var last = doc.Objects[^1];
        Assert.Throws<NotSupportedException>(() => doc.Replace(last.Id, last with
        { Kind = NonSequentialObjectKind.BooleanSolid, Parameters = new BooleanSolidParameters("A", [part.Id]) }));
        Assert.False(doc.FindObject(part.Id).Enabled);
        Assert.Contains(import.Diagnostics, d => d.Code == "ArchivedMeritFunction" && !d.Blocking);
        Assert.Contains(doc.OriginalDesign!.MeritFunction, r => r.Keyword == "NSTR");
        Assert.Equal(3, doc.OriginalDesign.MeritFunction.Count(r => r.Keyword == "FREZ"));
        Assert.Equal(File.ReadAllBytes(Design), Convert.FromBase64String(doc.OriginalDesign.OriginalFileBase64));
    }

    [Fact]
    public async Task VerifiedPlanarSolidCanBeActivatedEditedAndRestoredFromEmbeddedSource()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            File.Copy(Path.Combine(NonSequentialStepOpticsTests.Root, "Box.step"), files.Path("Box.step"));
            File.WriteAllText(files.Path("control.zmx"), NonSequentialStepOpticsTests.Design("Box", 2.7, ignore: true));
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(files.Path("control.zmx"));
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            try
            {
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                Dto.NonSequentialObjectRowDto Row() => app.NonSequential.GetDocument().Objects[1];
                T Field<T>(string id) where T : Control => editor.OpenPropertyControls().OfType<T>().Single(c => c.Name == "nsc-field-" + id);
                window.Show(); Tick();
                editor.SelectObjects([Row().Id]); Tick();
                Assert.False(Row().Enabled);
                var enabled = Field<CheckBox>("objectEnabled");
                Assert.True(enabled.IsEnabled);
                Assert.True(Field<ComboBox>("behavior").IsEnabled);
                enabled.IsChecked = true;
                Field<TextBox>("stepScale").Text = "1.5";
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Assert.True(Row().Enabled);
                Assert.True(app.Documents.Undo()); Assert.False(Row().Enabled);
                Assert.True(app.Documents.Redo()); Assert.True(Row().Enabled);
                var path = files.Path("optical.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 86);
                await app.Documents.OpenAsync(path);
                Assert.True(Row().Enabled);
                Assert.Equal(1.5, ((Dto.MeshObjectParameters)Row().Parameters).StepDisplay!.Scale);
                var session = await app.NonSequentialAnalysis.RefreshLayoutSessionAsync();
                var scene = (await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional)).ThreeDimensional!;
                Assert.Equal(0, session.DetectorPowerWatts);
                var faces = scene.Surfaces.Single(s => s.SurfaceNumber == 2).Faces;
                Assert.Equal(12, faces.Count);
                Assert.Equal(3, faces.SelectMany(f => f.Points).Max(p => p.X), 11);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CadScaleChangesDrawingWithoutActivatingItAndSurvivesUndoSaveAndReopen()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(Design);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            try
            {
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                Dto.NonSequentialObjectRowDto Row() => app.NonSequential.GetDocument().Objects[0];
                NonSequentialStepDisplay Step() => ((Dto.MeshObjectParameters)Row().Parameters).StepDisplay!;
                T Field<T>(string id) where T : Control => editor.OpenPropertyControls().OfType<T>().Single(c => c.Name == "nsc-field-" + id);
                async Task<double> Layout(double scale)
                {
                    var session = await app.NonSequentialAnalysis.RefreshLayoutSessionAsync();
                    var scene = (await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional)).ThreeDimensional!;
                    Assert.False(session.IsStale);
                    Assert.NotEmpty(scene.Rays);
                    Assert.Equal(new[] { 1, 2, 3, 4, 5 }, scene.Surfaces.Select(s => s.SurfaceNumber).Order());
                    Assert.All(scene.Surfaces.Where(s => s.SurfaceNumber is 1 or 2 or 3 or 4), s => Assert.NotEmpty(s.Faces));
                    // The fifth row is a null reference frame. It owns no physical faces.
                    Assert.IsType<Dto.NullObjectParameters>(app.NonSequential.GetDocument().Objects[4].Parameters);
                    Assert.Empty(scene.Surfaces.Single(s => s.SurfaceNumber == 5).Faces);
                    var faces = scene.Surfaces.Single(s => s.SurfaceNumber == 1).Faces;
                    Assert.Equal(((Dto.MeshObjectParameters)Row().Parameters).TriangleCount, faces.Count);
                    Assert.Equal(1.4 * scale, faces.SelectMany(f => f.Points).Max(p => p.X), 10);
                    return session.DetectorPowerWatts;
                }
                window.Show(); Tick();
                var original = Step();
                double before = await Layout(1);
                editor.SelectObjects([Row().Id]); Tick();
                Assert.False(Field<CheckBox>("objectEnabled").IsEnabled);
                Assert.True(Field<TextBox>("stepSource").IsReadOnly);
                Assert.True(Field<TextBox>("stepSurfaces").IsReadOnly);
                Field<TextBox>("stepScale").Text = "1.05";
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Assert.Equal(original with { Scale = 1.05 }, Step());
                Assert.True(app.Documents.Undo()); Assert.Equal(original, Step());
                Assert.True(app.Documents.Redo()); Assert.Equal(original with { Scale = 1.05 }, Step());
                Assert.Equal(before, await Layout(1.05));
                var path = files.Path("display.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 84);
                await app.Documents.OpenAsync(path);
                Assert.Equal(original with { Scale = 1.05 }, Step());
                Assert.False(Row().Enabled);
                Assert.True(Row().Visible);
                Assert.Equal(before, await Layout(1.05));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

using System.Text.Json;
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
public sealed class NonSequentialSpherePortTests
{
    private static string PathToScene => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
        "Miscellaneous", "Integrating Sphere.zmx");

    [Fact]
    public void IndependentTranslationLeavesTheMirrorInFrontOfThePortAndJointTranslationRestoresIt()
    {
        var doc = ZemaxNonSequentialReader.Read(PathToScene).OpenDocument();
        var sphere = doc.Objects[1];
        var moved = sphere with { LocalCoordinateSystem = sphere.LocalCoordinateSystem with { Origin = new(.01, 0, 0) } };
        Guid Hit(NonSequentialDocument scene, int z) => NonSequentialDocumentTracer.CompileIntersections(scene)
            .Intersect(new(new(0, 0, 0), new(0, 0, z), 550))!.ObjectId;
        var independent = doc.Clone();
        independent.Replace(sphere.Id, moved);
        Assert.Equal(sphere.Id, Hit(independent, 1));
        Assert.Equal(sphere.Id, Hit(independent, -1));
        Assert.Empty(independent.CoincidentSphericalSheets(sphere.Id));
        doc.ReplaceWithCoincidentSheets(moved);
        Assert.Equal(doc.Objects[2].Id, Hit(doc, -1));
        Assert.Equal(doc.Objects[3].Id, Hit(doc, 1));
        Assert.Equal(new[] { 0d, .01, .01, .01, 0, 0 }, doc.Objects.Select(o => o.LocalCoordinateSystem.Origin.X));
    }

    [Fact]
    public void OnlyUnchangedSpheresAndCoincidentSphericalSheetsInTheSameFrameCanMoveTogether()
    {
        var doc = ZemaxNonSequentialReader.Read(PathToScene).OpenDocument();
        var sphere = doc.Objects[1];
        var first = doc.Objects[2];
        var second = doc.Objects[3];
        var move = sphere with { LocalCoordinateSystem = sphere.LocalCoordinateSystem with { Origin = new(.1, .2, .3) } };
        Assert.Throws<InvalidDataException>(() => doc.ReplaceWithCoincidentSheets(move with { Parameters = new SphereParameters(9) }));
        Assert.Throws<InvalidDataException>(() => doc.ReplaceWithCoincidentSheets(move with { ReferenceObjectId = doc.Objects[0].Id }));
        Assert.Equal(sphere, doc.Objects[1]);
        Assert.Equal(first, doc.Objects[2]);
        var bound = first with { ReferenceObjectId = sphere.Id };
        var asphere = second with { Parameters = ((ConicSurfaceParameters)second.Parameters) with { Conic = -.5 } };
        doc.ReplaceObjects([bound, asphere]);
        Assert.Throws<InvalidDataException>(() => doc.ReplaceWithCoincidentSheets(move));
        Assert.Equal(sphere, doc.Objects[1]);
        var tilted = second with
        {
            Enabled = false,
            LocalCoordinateSystem = second.LocalCoordinateSystem with
            { Origin = new(10, 0, 0), RotationYDegrees = 90 }
        };
        doc.Replace(second.Id, tilted);
        Assert.Equal(tilted.Id, Assert.Single(doc.CoincidentSphericalSheets(sphere.Id)).Id);
        doc.ReplaceWithCoincidentSheets(move);
        Assert.Equal(bound, doc.Objects[2]);
        Assert.False(doc.Objects[3].Enabled);
        Assert.Equal(10.1, doc.Objects[3].LocalCoordinateSystem.Origin.X);
        Assert.Equal(tilted.Id, Assert.Single(doc.CoincidentSphericalSheets(sphere.Id)).Id);
    }

    [Fact]
    public async Task EditorOptInMovesBothPortsAsOneUndoAndPreservesOpticsOnReopen()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(PathToScene);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            try
            {
                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                var before = app.NonSequential.GetDocument().Objects;
                var id = before[1].Id;
                void Verify(double displacement)
                {
                    var rows = app.NonSequential.GetDocument().Objects;
                    Assert.Equal(before.Count, rows.Count);
                    for (var i = 0; i < rows.Count; i++)
                    {
                        var expected = i is 1 or 2 or 3 ? before[i] with { X = before[i].X + displacement } : before[i];
                        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(rows[i]));
                    }
                }
                window.Show();
                editor.SelectObjects([id]);
                Tick();
                Assert.Equal(new[] { 3, 4 }, app.NonSequential.CoincidentSphericalSheets(id));
                Window OpenMove()
                {
                    editor.OpenTransform("move", [id]); Tick();
                    return Assert.Single(window.OwnedWindows);
                }
                var move = OpenMove();
                CheckBox Option() => move.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "nsc-field-moveCoincidentSheets");
                Assert.False(Option().IsChecked);
                move.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "nsc-transform-delta-x").Text = "0.01";
                Option().IsChecked = true;
                move.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "nsc-transform-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Verify(.01);
                move = OpenMove();
                Assert.False(Option().IsChecked);
                move.Close();
                Assert.True(app.Documents.Undo());
                Verify(0);
                Assert.True(app.Documents.Redo());
                Verify(.01);
                var path = files.Path("integrator.staropt");
                await app.Documents.SaveAsync(path);
                await app.Documents.OpenAsync(path);
                Verify(.01);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

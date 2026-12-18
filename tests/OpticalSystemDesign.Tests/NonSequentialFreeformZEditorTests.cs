using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using Xunit.Abstractions;
using Dto = OpticalSystemDesign.Application.Contracts;
using Nsc = OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialFreeformZEditorTests(ITestOutputHelper output)
{
    [Fact]
    public async Task WineglassKeepsBothCurvesArrayAndLayoutAcrossEditUndoAndReopen()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
                "Colorimetry", "Example 4 An Array of White LEDs Illuminates a Wineglass.ZMX"));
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
                Dto.NonSequentialObjectRowDto Row(int number) => app.NonSequential.GetDocument().Objects[number - 1];
                void Select(int number) { editor.SelectObjects([Row(number).Id]); Tick(); }
                T Field<T>(string name) where T : Control =>
                    editor.OpenPropertyControls().OfType<T>().Single(c => c.Name == "nsc-field-" + name);
                void Apply()
                {
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tick();
                }
                Nsc.FreeformZParameters Curve(int number) => Assert.IsType<Dto.FreeformZParameters>(Row(number).Parameters).Profile;
                Dto.SourceEllipseParameters Emitter() => Assert.IsType<Dto.SourceEllipseParameters>(Row(4).Parameters);
                window.Show();
                Tick();
                var outer = Curve(2);
                var inner = Curve(3);
                var source = Emitter();
                Assert.Equal(5, outer.Points.Count);
                Assert.Equal(5, inner.Points.Count);
                Assert.Equal(4.548656525538, outer.Points[1].Radius);
                Assert.Equal(new Nsc.HexagonalSourceArray(10, 1), source.HexagonalArray);
                Assert.Equal(1, source.LayoutRayCount);
                Assert.Equal(100_000, source.AnalysisRayCount);
                async Task<Dto.NonSequentialTraceSessionDto> Layout(string stage)
                {
                    var session = await app.NonSequentialAnalysis.RefreshLayoutSessionAsync();
                    Assert.False(session.IsStale);
                    Assert.Equal(271, session.SourcePowerWatts, 10);
                    Assert.True(session.BranchCount >= 271);
                    var scene = (await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional)).ThreeDimensional!;
                    Assert.NotEmpty(scene.Rays);
                    var shells = scene.Surfaces.Where(s => s.SurfaceNumber is 2 or 3).ToArray();
                    Assert.Equal(2, shells.Length);
                    Assert.All(shells, shell => Assert.Equal(4098, shell.Faces.Count));
                    Assert.Equal(outer.Material, shells[0].Material);
                    Assert.Equal(inner.Material, shells[1].Material);
                    Assert.Equal(271, scene.Surfaces.Single(s => s.SurfaceNumber == 4).Faces.Count);
                    output.WriteLine(JsonSerializer.Serialize(new
                    {
                        stage,
                        radius = Curve(2).Points[1].Radius,
                        session.SourcePowerWatts,
                        session.BranchCount,
                        session.SegmentCount,
                        session.DetectorPowerWatts,
                        session.EscapedPowerWatts,
                        session.AbsorbedPowerWatts,
                        session.TruncatedPowerWatts,
                        rays = scene.Rays.Count,
                        mesh = scene.Surfaces.Select(surface => new { surface.SurfaceNumber, faces = surface.Faces.Count })
                    }));
                    return session;
                }
                await Layout("original");
                Select(4);
                Assert.True(Field<CheckBox>("hexArray").IsChecked);
                Field<TextBox>("hexPitch").Text = "0";
                Apply();
                Assert.Equal(JsonSerializer.Serialize(source), JsonSerializer.Serialize(Emitter()));
                Select(4);
                Field<TextBox>("hexRings").Text = "9";
                Field<TextBox>("hexPitch").Text = "1.1";
                Apply();
                Assert.Equal(new Nsc.HexagonalSourceArray(9, 1.1), Emitter().HexagonalArray);
                Assert.Equal(JsonSerializer.Serialize(source with { HexagonalArray = new(9, 1.1) }), JsonSerializer.Serialize(Emitter()));
                Assert.True(app.Documents.Undo());
                Assert.Equal(source.HexagonalArray, Emitter().HexagonalArray);
                Select(3);
                Field<TextBox>("freeformZ2").Text = "2.1";
                Field<CheckBox>("solid").IsChecked = false;
                Field<ComboBox>("behavior").SelectedItem = Nsc.NonSequentialSurfaceBehavior.Reflective;
                Field<ComboBox>("material").SelectedItem = outer.Material;
                Apply();
                Assert.False(Curve(3).Solid);
                Assert.Equal(2.1, Curve(3).Points[1].Z);
                Assert.Equal(outer.Material, Curve(3).Material);
                Assert.Equal(Nsc.NonSequentialSurfaceBehavior.Reflective, Curve(3).Behavior);
                Assert.True(app.Documents.Undo());
                Assert.Equal(JsonSerializer.Serialize(inner), JsonSerializer.Serialize(Curve(3)));
                Select(2);
                Assert.True(Field<CheckBox>("solid").IsChecked);
                Assert.Equal(outer.Material, Field<ComboBox>("material").SelectedItem);
                Assert.Equal(outer.Behavior, Field<ComboBox>("behavior").SelectedItem);
                Assert.True(Field<TextBox>("freeformZ1").IsReadOnly);
                Field<TextBox>("freeformZ2").Text = "0";
                Apply();
                Assert.Equal(outer.Points, Curve(2).Points);
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-revert")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Field<TextBox>("freeformRadius2").Text = "4.65";
                Apply();
                var expected = outer.Points.ToArray();
                expected[1] = expected[1] with { Radius = 4.65 };
                Assert.Equal(expected, Curve(2).Points.ToArray());
                Assert.True(app.Documents.Undo());
                Assert.Equal(outer.Points.ToArray(), Curve(2).Points.ToArray());
                Assert.True(app.Documents.Redo());
                Assert.Equal(expected, Curve(2).Points.ToArray());
                var expectedProfile = JsonSerializer.SerializeToNode(outer)!;
                expectedProfile["Points"]![1]!["Radius"] = 4.65;
                Assert.Equal(expectedProfile.ToJsonString(), JsonSerializer.Serialize(Curve(2)));
                var edited = await Layout("edited");
                var path = files.Path("wineglass.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 80);
                await app.Documents.OpenAsync(path);
                Assert.Equal(expected, Curve(2).Points.ToArray());
                Assert.Equal(inner.Points.ToArray(), Curve(3).Points.ToArray());
                Assert.Equal(Row(2).Id, Row(3).ReferenceObjectId);
                Assert.Equal(source.HexagonalArray, Emitter().HexagonalArray);
                Assert.Equal(source.AnalysisRayCount, Emitter().AnalysisRayCount);
                Assert.Equal(expectedProfile.ToJsonString(), JsonSerializer.Serialize(Curve(2)));
                Assert.Equal(JsonSerializer.Serialize(inner), JsonSerializer.Serialize(Curve(3)));
                Assert.Equal(JsonSerializer.Serialize(source), JsonSerializer.Serialize(Emitter()));
                var reopened = await Layout("reopened");
                Assert.Equal(edited.BranchCount, reopened.BranchCount);
                Assert.Equal(edited.SegmentCount, reopened.SegmentCount);
                Assert.Equal(edited.DetectorPowerWatts, reopened.DetectorPowerWatts);
                Assert.Equal(edited.EscapedPowerWatts, reopened.EscapedPowerWatts);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

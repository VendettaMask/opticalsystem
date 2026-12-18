using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialProjectorEditorTests
{
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public async Task ImportedHiddenDetectorAndActiveComponentEditUndoAndReopenWithCompleteGeometry(string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
                "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx"));
            var original = app.NonSequential.GetDocument(); Assert.Equal(8, original.Objects.Count);
            var detector = original.Objects[3]; Assert.False(detector.Visible); Assert.True(detector.Enabled);
            Assert.True(original.TraceSettings.UsePolarization);
            Assert.Equal(0, Assert.IsType<Dto.DetectorRectangleParameters>(detector.Parameters).PolarizationComponent);
            Assert.Equal(1, Assert.IsType<Dto.DetectorRectangleParameters>(original.Objects[6].Parameters).PolarizationComponent);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            try
            {
                window.Show(); editor.SelectObjects([detector.Id]); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                foreach (var expander in editor.OpenPropertyControls().OfType<Expander>()) expander.IsExpanded = true;
                window.UpdateLayout();
                editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-polarizationComponent").Text = "2";
                editor.OpenPropertyControls().OfType<CheckBox>().Single(c => c.Name == "nsc-object-visible").IsChecked = true;
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dto.NonSequentialObjectRowDto Current() => app.NonSequential.GetDocument().Objects.Single(o => o.Id == detector.Id);
                Assert.True(Current().Visible); Assert.Equal(2, Assert.IsType<Dto.DetectorRectangleParameters>(Current().Parameters).PolarizationComponent);
                Assert.True(app.Documents.Undo()); Assert.False(Current().Visible);
                Assert.Equal(0, Assert.IsType<Dto.DetectorRectangleParameters>(Current().Parameters).PolarizationComponent);
                Assert.True(app.Documents.Redo()); var file = files.Path("projector.staropt"); await app.Documents.SaveAsync(file); await app.Documents.OpenAsync(file);
                Assert.True(Current().Visible); Assert.True(Current().Enabled);
                Assert.Equal(2, Assert.IsType<Dto.DetectorRectangleParameters>(Current().Parameters).PolarizationComponent);
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var lens = app.NonSequential.GetDocument().Objects[2]; Assert.NotNull(lens.Parameters.IdealCoatings);
                editor.SelectObjects([lens.Id]); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                foreach (var expander in editor.OpenPropertyControls().OfType<Expander>()) expander.IsExpanded = true;
                window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                var fields = editor.OpenPropertyControls().OfType<TextBox>().ToArray();
                Assert.Contains("nsc-field-idealT1", fields.Select(c => c.Name));
                fields.Single(c => c.Name == "nsc-field-idealT1").Text = "0.98";
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(app.NonSequential.GetDocument().Objects[2].Parameters.IdealCoatings!.RequiresPolarizedTracing);
                Assert.Equal(.98, app.NonSequential.GetDocument().Objects[2].Parameters.IdealCoatings!.Faces.Single(f => f.FaceNumber == 1).Transmittance, 12);
                await app.Documents.SaveAsync(file); await app.Documents.OpenAsync(file);
                Assert.True(app.NonSequential.GetDocument().Objects[2].Parameters.IdealCoatings!.RequiresPolarizedTracing);
                Assert.Equal(.98, app.NonSequential.GetDocument().Objects[2].Parameters.IdealCoatings!.Faces.Single(f => f.FaceNumber == 1).Transmittance, 12);
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                Assert.NotNull(scene.ThreeDimensional); Assert.Equal(8, scene.ThreeDimensional.Surfaces.Count);
                Assert.All(scene.ThreeDimensional.Surfaces.Where(s => s.SurfaceNumber is >= 2 and <= 7), s => Assert.NotEmpty(s.Faces));
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

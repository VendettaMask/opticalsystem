using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialRingArrayEditorTests
{
    [Theory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public async Task LiveRingParametersAndLocalAxesApplyUndoAndReopenInTheNativeEditor(string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var old = UiLocalization.CurrentLanguage; UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            await app.Documents.OpenAsync(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
                "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX"));
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            try
            {
                window.Show(); var item = app.NonSequential.GetDocument().Objects.Single(o => o.Parameters is Dto.LensArrayParameters);
                editor.SelectObjects([item.Id]); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                foreach (var expander in editor.OpenPropertyControls().OfType<Expander>()) expander.IsExpanded = true;
                window.UpdateLayout();
                var radius = editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-ringRadius");
                radius.Text = "2.1";
                var axis = editor.OpenPropertyControls().OfType<CheckBox>().Single(c => c.Name == "nsc-field-drawLocalAxes");
                axis.IsChecked = true;
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dto.NonSequentialObjectRowDto Current() => app.NonSequential.GetDocument().Objects.Single(o => o.Id == item.Id);
                Assert.Equal(2.1, Assert.IsType<Dto.LensArrayParameters>(Current().Parameters).Array.Ring!.Radius, 12);
                Assert.True(Current().DrawLocalAxes); Assert.True(app.Documents.Undo());
                Assert.Equal(2, Assert.IsType<Dto.LensArrayParameters>(Current().Parameters).Array.Ring!.Radius, 12);
                Assert.True(app.Documents.Redo()); var file = files.Path("ring.staropt"); await app.Documents.SaveAsync(file);
                await app.Documents.OpenAsync(file);
                Assert.Equal(2.1, Assert.IsType<Dto.LensArrayParameters>(Current().Parameters).Array.Ring!.Radius, 12);
                Assert.True(Current().DrawLocalAxes);
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                Assert.NotNull(scene.ThreeDimensional); Assert.Contains(scene.ThreeDimensional.Surfaces, s => s.LocalFrame is { DrawAxes: true });
                await app.Documents.OpenAsync(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
                    "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX"));
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                var mirror = app.NonSequential.GetDocument().Objects.First(o => o.Parameters.MirrorSubstrate is not null);
                editor.SelectObjects([mirror.Id]); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                foreach (var expander in editor.OpenPropertyControls().OfType<Expander>()) expander.IsExpanded = true;
                window.UpdateLayout();
                editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-mirrorN").Text = "0.71";
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dto.NonSequentialObjectRowDto Mirror() => app.NonSequential.GetDocument().Objects.Single(o => o.Id == mirror.Id);
                Assert.Equal(.71, Mirror().Parameters.MirrorSubstrate!.RefractiveIndex, 12);
                Assert.True(app.Documents.Undo()); Assert.Equal(.7, Mirror().Parameters.MirrorSubstrate!.RefractiveIndex, 12);
                Assert.True(app.Documents.Redo()); var metal = files.Path("metal.staropt"); await app.Documents.SaveAsync(metal); await app.Documents.OpenAsync(metal);
                Assert.Equal(.71, Mirror().Parameters.MirrorSubstrate!.RefractiveIndex, 12);
                Assert.All(app.NonSequential.GetDocument().Objects.Where(o => o.Parameters is Dto.SourceParameters),
                    o => Assert.True(((Dto.SourceParameters)o.Parameters).Physics!.PositiveTimePhaseConvention));
            }
            finally { window.Close(); UiLocalization.Apply(old); }
        }, CancellationToken.None);
    }
}

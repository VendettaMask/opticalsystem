using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialLensletEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task ImportedArrayIsEditableUndoableAndRenderedThroughTheNormalWorkspace(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create(); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1400, Content = editor }; window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                var controlPath = files.Path("declared-geometry-control.zmx"); File.WriteAllText(controlPath, NonSequentialLensletImportTests.DeclaredControlText());
                window.Show(); await app.Documents.OpenAsync(controlPath); Tick();
                var original = app.NonSequential.GetDocument().Objects[2]; Assert.IsType<Dto.RectangularLensletArrayParameters>(original.Parameters); Select(original.Id);
                Assert.Equal("11", Field("countX").Text); var revision = app.Events.Revision;
                Field("countX").Text = "0"; Apply(); Assert.Equal(revision, app.Events.Revision); Assert.Equal("0", Field("countX").Text);
                Field("countX").Text = "7"; Apply(); Assert.Equal(7, ((Dto.RectangularLensletArrayParameters)app.NonSequential.GetDocument().Objects[2].Parameters).Array.CountX);
                Assert.True(app.Documents.Undo()); Assert.True(app.Documents.Redo()); Select(original.Id);
                var path = files.Path("edited.staropt"); await app.Documents.SaveAsync(path); await app.Documents.OpenAsync(path); Tick(); Select(original.Id);
                var array = ((Dto.RectangularLensletArrayParameters)app.NonSequential.GetDocument().Objects[2].Parameters).Array;
                Assert.Equal(7, array.CountX); Assert.Equal(2, array.IdealCoatings!.Faces.Count);
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional); Assert.NotNull(scene.ThreeDimensional);
                Assert.Contains(scene.ThreeDimensional!.Surfaces, s => s.SurfaceNumber == 3);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_LENSLET_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder); var panel = editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector");
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width), (int)Math.Ceiling(panel.Bounds.Height)), new Vector(96, 96));
                    bitmap.Render(panel); bitmap.Save(Path.Combine(folder, theme + "-" + language + "-lenslets.png"), PngBitmapEncoderOptions.Default);
                }
                void Select(Guid id) { editor.SelectObjects([id]); Tick(); foreach (var e in editor.OpenPropertyControls().OfType<Expander>()) e.IsExpanded = e.Name is "nsc-section-geometry" or "nsc-section-material"; Tick(); }
                TextBox Field(string key) => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
                void Apply() { editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

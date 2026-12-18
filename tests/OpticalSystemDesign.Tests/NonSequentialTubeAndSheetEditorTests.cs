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
public sealed class NonSequentialTubeAndSheetEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task ActualTubeAndSheetEditorsPreserveDraftsUndoSaveAndPhysicalGeometry(string theme, string language)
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
                window.Show(); await app.Documents.OpenAsync(NonSequentialTubeAndSheetTests.OriginalPath); Tick();
                var rows = app.NonSequential.GetDocument().Objects; var source = rows[0]; var sheet = rows[1];
                Select(source.Id); Assert.True(Check("surfaceOnly").IsChecked); Assert.True(Check("frontOrigin").IsChecked);
                var revision = app.Events.Revision; Field("radiusX").Text = "-1"; Apply(); Assert.Equal(revision, app.Events.Revision); Assert.Equal("-1", Field("radiusX").Text);
                Field("radiusX").Text = "3"; Check("frontOrigin").IsChecked = false; Apply();
                var changed = (Dto.SourceVolumeCylinderParameters)app.NonSequential.GetDocument().Objects[0].Parameters;
                Assert.Equal(3, changed.RadiusXMillimeters); Assert.False(changed.FrontOrigin); Assert.True(changed.SurfaceOnly);
                Assert.True(app.Documents.Undo()); Assert.Equal(2, ((Dto.SourceVolumeCylinderParameters)app.NonSequential.GetDocument().Objects[0].Parameters).RadiusXMillimeters);
                Assert.True(app.Documents.Redo()); Select(source.Id); Capture("tube");
                Select(sheet.Id); Assert.Equal("5", Field("radius").Text); Assert.Equal("-1", Field("conic").Text);
                Field("radius").Text = "8"; Apply(); Assert.Equal(8, ((Dto.CylindricalSurfaceParameters)app.NonSequential.GetDocument().Objects[1].Parameters).Surface.Radius);
                var path = files.Path("controls.staropt"); await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
                await app.Documents.OpenAsync(path); Tick(); Select(sheet.Id); Assert.Equal("8", Field("radius").Text); Capture("sheet");
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional); Assert.NotNull(scene.ThreeDimensional);
                Assert.Contains(scene.ThreeDimensional!.Surfaces, s => s.SurfaceNumber == 2);
                void Select(Guid id) { editor.SelectObjects([id]); Tick(); foreach (var e in editor.OpenPropertyControls().OfType<Expander>()) e.IsExpanded = e.Name is "nsc-section-geometry" or "nsc-section-material" or "nsc-section-source-geometry"; Tick(); }
                TextBox Field(string key) => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
                CheckBox Check(string key) => editor.OpenPropertyControls().OfType<CheckBox>().Single(c => c.Name == "nsc-field-" + key);
                void Apply() { editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                void Capture(string name)
                {
                    if (Environment.GetEnvironmentVariable("OPTICAL_NSC_SURFACE_EVIDENCE") is not { } folder) return;
                    Directory.CreateDirectory(folder); var panel = editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector");
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width), (int)Math.Ceiling(panel.Bounds.Height)), new Vector(96, 96));
                    bitmap.Render(panel); bitmap.Save(Path.Combine(folder, theme + "-" + language + "-" + name + ".png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

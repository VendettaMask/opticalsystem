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
public sealed class NonSequentialParametricGeometryEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task ActualMemsAndArrayEditorsPreserveDraftUndoFormatGateAndReopen(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1100, Content = editor };
            window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show();
                foreach (var array in new[] { false, true })
                {
                    await app.Documents.OpenAsync(Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", array
                        ? "Geometry Creation/Array Example 1-  a three-dimensional array of lenses.ZMX" : "Miscellaneous/MEMS device.zmx")); Tick(window);
                    var item = app.NonSequential.GetDocument().Objects.Single(o => array ? o.Parameters is Dto.LensArrayParameters : o.Parameters is Dto.MemsMirrorParameters);
                    editor.SelectObjects([item.Id]); Tick(window);
                    foreach (var section in editor.OpenPropertyControls().OfType<Expander>()) section.IsExpanded = section.Name == "nsc-section-geometry";
                    Tick(window);
                    var field = editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + (array ? "arrayCountX" : "memsStates"));
                    string? Angle(string key) => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-mems" + key).Text;
                    if (!array) Assert.Equal(("-10", "0", "10", "0"), (Angle("Angle0"), Angle("Angle1"), Angle("Angle2"), Angle("Axis")));
                    var original = field.Text; var revision = app.Events.Revision; field.Text = array ? "0" : "14348907";
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                    Assert.Equal(revision, app.Events.Revision); Assert.Equal(array ? "0" : "14348907", field.Text);
                    field.Text = array ? "4" : "0";
                    Capture(editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector"), theme + "-" + language + (array ? "-array" : "-mems"));
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                    int Value() => app.NonSequential.GetDocument().Objects.Single(o => o.Id == item.Id).Parameters switch
                    { Dto.LensArrayParameters p => p.Array.CountX, Dto.MemsMirrorParameters p => p.Mirrors.PackedStates.Single(), _ => -1 };
                    Assert.Equal(array ? 4 : 0, Value()); Assert.True(app.Documents.Undo()); Assert.Equal(array ? 3 : 13245761, Value());
                    Assert.True(app.Documents.Redo()); Assert.Equal(array ? 4 : 0, Value());
                    var project = files.Path(array ? "array.staropt" : "mems.staropt"); await app.Documents.SaveAsync(project);
                    NonSequentialGaussianScatteringTests.RejectDowngrade(project, 62); await app.Documents.OpenAsync(project); Tick(window);
                    Assert.Equal(array ? 4 : 0, Value());
                    var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                    var surface = scene.ThreeDimensional!.Surfaces.Single(s => s.SurfaceNumber == item.ObjectNumber);
                    Assert.True(surface.Faces.Count >= (array ? 40 : 15));
                    var current = app.NonSequential.GetDocument();
                    var expectedMaterial = array ? ((Dto.StandardLensParameters)current.Objects.Single(o => o.Id == ((Dto.LensArrayParameters)current.Objects.Single(o => o.Id == item.Id).Parameters).Array.TemplateId).Parameters).Material : "MIRROR";
                    Assert.Equal(expectedMaterial, surface.Material);
                    if (!array)
                    {
                        await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase, RayDatabasePath: files.Path("mems.starrdb"), RayCountOverride: 64));
                        var changed = Assert.IsType<Dto.MemsMirrorParameters>(current.Objects.Single(o => o.Id == item.Id).Parameters).Mirrors;
                        Assert.True(changed.DisplayZemaxAngles);
                        Assert.Equal(-10, changed.ConvertEditorAngle(changed.Angle0));
                        // The all-zero edit sends light to object 8 in the native saved and reopened scenes.
                        var powers = current.Objects.Where(o => o.Parameters is Dto.DetectorRectangleParameters)
                            .Select(o => app.NonSequentialAnalysis.GetDetectorView(new(o.Id)).Values.Sum()).ToArray();
                        Assert.Equal(3, powers.Length);
                        Assert.Equal(0, powers[0]); Assert.Equal(0, powers[1]); Assert.True(powers[2] > 0);
                    }
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
    private static void Tick(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void Capture(Control control, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_GEOMETRY_EVIDENCE") is not { } folder) return;
        Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(control.Bounds.Width), (int)Math.Ceiling(control.Bounds.Height)), new Vector(96, 96));
        bitmap.Render(control); bitmap.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

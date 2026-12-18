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
public sealed class NonSequentialAnnularLensEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task RealRingEditorPreservesLiveMaterialDraftUndoAndVersionedReopen(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1400, Content = editor }; window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show(); await app.Documents.OpenAsync(NonSequentialAnnularLensTests.OriginalPath); Tick();
                var rows = app.NonSequential.GetDocument().Objects; var master = rows[0]; var ring = rows[1]; var originalMaterial = ((Dto.StandardLensParameters)master.Parameters).Material;
                Select(ring.Id); Assert.Equal("6", Field("innerRadius").Text); Assert.Equal("1", Field("materialSource").Text);
                Assert.False(Material().IsEffectivelyEnabled);
                var revision = app.Events.Revision; Field("materialSource").Text = "2"; Apply();
                Assert.Equal(revision, app.Events.Revision); Assert.Equal("2", Field("materialSource").Text);
                Field("materialSource").Text = "1"; Apply();
                Select(master.Id); var selectedMaterial = Material().ItemsSource!.Cast<string>().First(s => s == "N-BK7" || s.EndsWith(":N-BK7", StringComparison.Ordinal));
                Material().SelectedItem = selectedMaterial; Apply();
                Assert.All(app.NonSequential.GetDocument().Objects.Where(o => o.Parameters is Dto.StandardLensParameters), o => Assert.Equal(selectedMaterial, ((Dto.StandardLensParameters)o.Parameters).Material));
                Assert.True(app.Documents.Undo()); Assert.Equal(originalMaterial, ((Dto.StandardLensParameters)app.NonSequential.GetDocument().Objects[1].Parameters).Material);
                Assert.True(app.Documents.Redo());
                // The imported NSCD disables bulk absorption, which requires v62 even with no source.
                Assert.False(app.NonSequential.GetDocument().TraceSettings.ApplyBulkAbsorption);
                var project = files.Path("rings.staropt"); await app.Documents.SaveAsync(project); NonSequentialGaussianScatteringTests.RejectDowngrade(project, 62);
                await app.Documents.OpenAsync(project); Tick(); Select(ring.Id);
                Assert.False(app.NonSequential.GetDocument().TraceSettings.ApplyBulkAbsorption);
                Assert.Equal(selectedMaterial, Material().SelectedItem); Assert.False(Material().IsEffectivelyEnabled);
                Field("materialSource").Text = "0"; Apply(); Assert.True(Material().IsEffectivelyEnabled);
                Assert.Null(((Dto.StandardLensParameters)app.NonSequential.GetDocument().Objects[1].Parameters).MaterialSourceId);
                Assert.True(app.Documents.Undo()); Select(ring.Id);
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                Assert.Equal(selectedMaterial, scene.ThreeDimensional!.Surfaces.Single(s => s.SurfaceNumber == 2).Material);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_ANNULAR_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder); var panel = editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector");
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(panel.Bounds.Width), (int)Math.Ceiling(panel.Bounds.Height)), new Vector(96, 96));
                    bitmap.Render(panel); bitmap.Save(Path.Combine(folder, theme + "-" + language + "-annular.png"), PngBitmapEncoderOptions.Default);
                }
                void Select(Guid id) { editor.SelectObjects([id]); Tick(); foreach (var e in editor.OpenPropertyControls().OfType<Expander>()) e.IsExpanded = e.Name is "nsc-section-geometry" or "nsc-section-material"; Tick(); }
                TextBox Field(string key) => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
                ComboBox Material() => editor.OpenPropertyControls().OfType<ComboBox>().Single(c => c.Name == "nsc-field-material");
                void Apply() { editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
                void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

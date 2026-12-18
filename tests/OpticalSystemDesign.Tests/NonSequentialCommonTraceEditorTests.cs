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
public sealed class NonSequentialCommonTraceEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task NativeGratingAndBulkEditorsApplyUndoAndReopenTheirActualTraceSettings(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show();
                foreach (var bulk in new[] { false, true })
                {
                    await app.Documents.OpenAsync(Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
                        bulk ? "Scattering/Bulk scatter.ZMX" : "Ray splitting/Ronchi test.zmx")); Tick(window);
                    var item = app.NonSequential.GetDocument().Objects.Single(o => bulk ? o.Parameters.BulkScatter is not null : o.Parameters.Grating is not null);
                    editor.SelectObjects([item.Id]); Tick(window);
                    foreach (var section in editor.OpenPropertyControls().OfType<Expander>())
                        section.IsExpanded = section.Name == (bulk ? "nsc-section-bulk" : "nsc-section-diffraction");
                    Tick(window);
                    var key = bulk ? "bulkMeanPath" : "gratingFrequency";
                    var field = editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
                    var revision = app.Events.Revision; field.Text = bulk ? "0" : "NaN";
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                    Assert.Equal(revision, app.Events.Revision); Assert.Equal(bulk ? "0" : "NaN", field.Text);
                    field.Text = bulk ? "6" : "0.275"; field.BringIntoView(); Tick(window);
                    Capture(editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector"), theme + "-" + language + (bulk ? "-bulk" : "-grating"));
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                    double Value() => app.NonSequential.GetDocument().Objects.Single(o => o.Id == item.Id).Parameters is { } p
                        ? bulk ? p.BulkScatter!.MeanFreePathMillimeters : p.Grating!.LinesPerMicrometer : double.NaN;
                    Assert.Equal(bulk ? 6 : .275, Value(), 12); Assert.True(app.Documents.Undo()); Assert.Equal(bulk ? 5 : .27, Value(), 12);
                    Assert.True(app.Documents.Redo()); Assert.Equal(bulk ? 6 : .275, Value(), 12);
                    var project = files.Path(bulk ? "bulk.staropt" : "grating.staropt"); await app.Documents.SaveAsync(project);
                    // The imported AGF bindings and incident-power efficiency
                    // convention are now frozen by the v59 payload contract.
                    var saved = (await OpticalSystemDesign.Core.Serialization.StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
                    Assert.NotEmpty(saved.MaterialSnapshots);
                    if (!bulk) Assert.True(saved.Objects.Single(o => o.Parameters.Grating is not null).Parameters.Grating!.EfficienciesIncludeInterfaceLoss);
                    // The Ronchi model also contains polarization-dependent ideal coatings.
                    NonSequentialGaussianScatteringTests.RejectDowngrade(project, bulk ? 62 : 63);
                    await app.Documents.OpenAsync(project); Tick(window);
                    Assert.Equal(bulk ? 6 : .275, Value(), 12);
                    await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
                        RayDatabasePath: files.Path(bulk ? "bulk.starrdb" : "grating.starrdb"), RayCountOverride: 64));
                    var detector = app.NonSequential.GetDocument().Objects.First(o => o.Parameters is Dto.DetectorRectangleParameters);
                    var view = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: Dto.NonSequentialDetectorDataType.PixelPower));
                    Assert.True(view.Values.Sum() > 0);
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
    private static void Tick(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void Capture(Control control, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_COMMON_EVIDENCE") is not { } folder) return;
        Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(control.Bounds.Width), (int)Math.Ceiling(control.Bounds.Height)), new Vector(96, 96));
        bitmap.Render(control); bitmap.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

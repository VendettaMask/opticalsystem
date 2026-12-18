using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialHuygensPsfEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task NativeEditorAndViewerRetainPsfIdentityAndSeparateScalarPhaseFromJonesAxes(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential); await app.Documents.OpenAsync(NonSequentialHuygensPsfTests.Example);
            var id = app.NonSequential.GetDocument().Objects.Last().Id;
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show(); Tick(window); editor.SelectObjects([id]); Tick(window);
                TextBox Field() => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-psfWave");
                Assert.Equal("1", Field().Text); Field().BringIntoView(); Tick(window);
                Assert.False(editor.OpenPropertyControls().OfType<CheckBox>().Single(c => c.Name == "nsc-field-normalizeCoherent").IsEnabled);
                Assert.Equal(UiLocalization.Text("PSF 波长编号（0 为关闭）"), AutomationProperties.GetName(Field()));
                Capture(editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector"), theme + "-" + language + "-inspector");
                Field().Text = "0"; editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                Assert.Equal(0, ((Dto.DetectorRectangleParameters)app.NonSequential.GetDocument().Objects.Last().Parameters).PsfWavelengthNumber);
                Assert.True(app.Documents.Undo()); Tick(window);
                await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
                    RayDatabasePath: files.Path("psf.starrdb"), RayCountOverride: 128));
                using var viewer = new NonSequentialDetectorViewerPanel(app.NonSequential, app.NonSequentialAnalysis);
                window.Content = viewer; Tick(window);
                viewer.OpenDetectorSettings();
                T Find<T>(string name) where T : Control => viewer.GetVisualDescendants().OfType<T>().Single(c =>
                    AutomationProperties.GetName(c) == name || AutomationProperties.GetName(c) == UiLocalization.Text(name));
                Find<ComboBox>("探测器").SelectedIndex = 1;
                Find<ComboBox>("探测器数据类型").SelectedItem = Dto.NonSequentialDetectorDataType.CoherentPower;
                await viewer.RefreshViewAsync(); Tick(window);
                var plot = Find<AnalysisPlotControl>("非序列探测器热图");
                Assert.Contains(Assert.Single(plot.Series).Points, p => p.Value > 0);
                Capture(window, theme + "-" + language + "-power");
                Find<ComboBox>("探测器数据类型").SelectedItem = Dto.NonSequentialDetectorDataType.FieldPhase;
                Assert.Equal(global::OpticalSystemDesign.Core.NonSequential.NonSequentialFieldComponent.Scalar, Find<ComboBox>("探测器复场分量").SelectedItem);
                Assert.Single(Find<ComboBox>("探测器复场分量").Items);
                Assert.False(Find<ComboBox>("探测器偏振模态").IsEnabled);
                await viewer.RefreshViewAsync(); Tick(window);
                Assert.Contains(Assert.Single(plot.Series).Points, p => p.Value is { } v && double.IsFinite(v));
                Capture(window, theme + "-" + language + "-phase");
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
    private static void Tick(Window window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void Capture(Control control, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_PSF_EVIDENCE") is not { } directory) return;
        Directory.CreateDirectory(directory); using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(control.Bounds.Width), (int)Math.Ceiling(control.Bounds.Height)), new Vector(96, 96));
        bitmap.Render(control); bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

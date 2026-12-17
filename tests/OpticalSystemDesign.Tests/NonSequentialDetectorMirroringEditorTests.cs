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
using OpticalSystemDesign.Core.NonSequential;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialDetectorMirroringEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task EditorAndViewerUseTypedMirroringThroughApplyUndoAndDatabaseReplay(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles();
            var input = files.Path("mirror.zmx");
            await File.WriteAllTextAsync(input, NonSequentialDetectorMirroringTests.Prescription);
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(input);
            var id = app.NonSequential.GetDocument().Objects.Last().Id;
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            window.BindThemeResource(Window.BackgroundProperty, ThemeResourceBindings.Surface);
            try
            {
                window.Show(); Tick(window); editor.SelectObjects([id]); Tick(window);
                editor.SelectPropertyTab("sampling"); Tick(window);
                var choice = editor.OpenPropertyControls().OfType<ComboBox>().Single(c => c.Name == "nsc-field-mirroring");
                Assert.True(choice.IsEffectivelyVisible);
                Assert.Equal(7, choice.Items.Count);
                Assert.Equal(UiLocalization.Text("镜像对称"), AutomationProperties.GetName(choice));
                choice.SelectedItem = NonSequentialDetectorMirroring.XYCopyPower;
                choice.BringIntoView(); Tick(window);
                choice.GetVisualAncestors().OfType<ScrollViewer>().First().ScrollToEnd(); Tick(window);
                Assert.Contains(choice.GetVisualDescendants().OfType<TextBlock>(), c => c.Text == UiLocalization.Text("双向对称（复制功率）"));
                Capture(editor.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector"), theme + "-" + language + "-inspector");
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                NonSequentialDetectorMirroring Mode() => ((Dto.DetectorRectangleParameters)app.NonSequential.GetDocument().Objects.Last().Parameters).Mirroring;
                Assert.Equal(NonSequentialDetectorMirroring.XYCopyPower, Mode());
                Assert.True(app.Documents.Undo()); Assert.Equal(NonSequentialDetectorMirroring.None, Mode());
                Assert.True(app.Documents.Redo()); Assert.Equal(NonSequentialDetectorMirroring.XYCopyPower, Mode());
                await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
                    RayDatabasePath: files.Path("mirror.starrdb")));
                var data = app.NonSequentialAnalysis.GetDetectorView(new(id, DataType: Dto.NonSequentialDetectorDataType.PixelPower));
                Assert.Equal(4, data.Values.Count(v => v > 0)); Assert.Equal(4, data.Values.Sum(), 12);
                using var viewer = new NonSequentialDetectorViewerPanel(app.NonSequential, app.NonSequentialAnalysis);
                window.Content = viewer; Tick(window);
                viewer.OpenDetectorSettings();
                T Find<T>(string name) where T : Control => viewer.GetVisualDescendants().OfType<T>().Single(c =>
                    AutomationProperties.GetName(c) == name || AutomationProperties.GetName(c) == UiLocalization.Text(name));
                Find<ComboBox>("探测器数据类型").SelectedItem = Dto.NonSequentialDetectorDataType.PixelPower;
                Assert.Equal(UiLocalization.Text("全部波长"), Find<ComboBox>("探测器波长").SelectedItem?.ToString());
                await viewer.RefreshViewAsync(); Tick(window);
                var plot = Find<AnalysisPlotControl>("非序列探测器热图");
                Assert.Equal(4, Assert.Single(plot.Series).Points.Count(p => p.Value > 0));
                Assert.Contains(viewer.GetVisualDescendants().OfType<TextBlock>(), c => c.Text?.Contains(
                    UiLocalization.Format("镜像探测器统计（{0}）：", UiLocalization.Text("双向对称（复制功率）"))) == true);
                Capture(window, theme + "-" + language + "-power");
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    private static void Tick(Window window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }

    private static void Capture(Control control, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_MIRROR_EVIDENCE") is not { } directory) return;
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(control.Bounds.Width), (int)Math.Ceiling(control.Bounds.Height)), new Vector(96, 96));
        bitmap.Render(control); bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

using Avalonia;
using Avalonia.Automation;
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
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialDetectorInterpolationEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Light", "ja-JP")]
    public async Task EditorApplyUndoReplayAndSaveReopenRetainActualInterpolation(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles(); var input = files.Path("interpolation.staropt");
            await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0,
                NonSequentialDocument: NonSequentialDetectorInterpolationTests.Scene(0, 0, false)), input);
            using var app = WorkbenchApplication.Create(); await app.Documents.OpenAsync(input);
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var id = app.NonSequential.GetDocument().Objects.Last().Id;
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1300, Height = 900, Content = editor };
            try
            {
                window.Show(); Tick(window); editor.SelectObjects([id]); Tick(window);
                var toggle = editor.OpenPropertyControls().OfType<CheckBox>().Single(c => c.Name == "nsc-field-pixelInterpolation");
                Assert.Equal(UiLocalization.Text("使用像素插值"), AutomationProperties.GetName(toggle));
                Assert.False(toggle.IsChecked); toggle.IsChecked = true;
                toggle.BringIntoView(); Tick(window);
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_INTERPOLATION_EVIDENCE") is { } directory)
                {
                    Directory.CreateDirectory(directory);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(1300, 900), new Vector(96, 96));
                    bitmap.Render(window); bitmap.Save(Path.Combine(directory, theme + "-" + language + ".png"), PngBitmapEncoderOptions.Default);
                }
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                bool Value() => ((Dto.DetectorRectangleParameters)app.NonSequential.GetDocument().Objects.Last().Parameters).UsePixelInterpolation;
                Assert.True(Value()); Assert.True(app.Documents.Undo()); Assert.False(Value());
                Assert.True(app.Documents.Redo()); Assert.True(Value());
                await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
                    RayDatabasePath: files.Path("interpolation.starrdb")));
                var view = app.NonSequentialAnalysis.GetDetectorView(new(id, DataType: Dto.NonSequentialDetectorDataType.PixelPower));
                Assert.Equal(4, view.Values.Count(v => v > 0)); Assert.All(view.Values, v => Assert.Equal(.25, v, 12));
                var saved = files.Path("edited.staropt"); await app.Documents.SaveAsync(saved);
                await app.Documents.OpenAsync(saved); Assert.True(Value());
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    private static void Tick(Window window)
    { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

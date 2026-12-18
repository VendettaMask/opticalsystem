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
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialLensRimEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN", "前机械半径 (mm)")]
    [InlineData("Dark", "en-US", "Front mechanical radius (mm)")]
    [InlineData("Light", "ja-JP", "前面機械半径 (mm)")]
    public async Task FourRadiiAreLocalizedEditableAndUndoTogether(string theme, string language, string caption)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("rim.zmx"); await File.WriteAllTextAsync(path, NonSequentialLensRimTests.Prescription);
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create(); await app.Documents.OpenAsync(path);
            var id = app.NonSequential.GetDocument().Objects[1].Id;
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1000, Content = panel };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); panel.SelectObjects([id]);
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                TextBox Text(string name) => panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + name);
                Assert.Equal(caption, AutomationProperties.GetName(Text("semiDiameter")));
                foreach (var key in new[] { "semiDiameter", "backMechanical", "frontClear", "backClear" })
                {
                    Assert.True(Text(key).IsEffectivelyVisible); Assert.True(Text(key).Bounds.Width > 30);
                }
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_LENS_COLOR_EVIDENCE") is { } directory)
                {
                    Directory.CreateDirectory(directory); Text("backClear").BringIntoView();
                    Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    var inspector = panel.OpenPropertyControls().OfType<Border>().Single(c => c.Name == "nsc-object-inspector");
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(inspector.Bounds.Width), (int)Math.Ceiling(inspector.Bounds.Height)), new Vector(96, 96));
                    bitmap.Render(inspector); bitmap.Save(Path.Combine(directory, theme + "-" + language + ".png"), PngBitmapEncoderOptions.Default);
                }
                Text("backMechanical").Text = "7"; Text("frontClear").Text = "4.25"; Text("backClear").Text = "3.25";
                panel.OpenPropertyControls().OfType<Button>().Single(b => b.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var p = Assert.IsType<Dto.StandardLensParameters>(app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters);
                Assert.Equal(6, p.SemiDiameterMillimeters); Assert.Equal(7, p.BackMechanicalRadius);
                Assert.Equal(4.25, p.FrontClearRadius); Assert.Equal(3.25, p.BackClearRadius);
                Assert.True(app.Documents.Undo());
                var old = (Dto.StandardLensParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters;
                Assert.Equal(5, old.BackMechanicalRadius); Assert.Equal(4, old.FrontClearRadius); Assert.Equal(3, old.BackClearRadius);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

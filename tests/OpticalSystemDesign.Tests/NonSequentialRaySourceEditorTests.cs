using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialRaySourceEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task RaySourceCountFieldsApplyAndUndoInTheNativeEditor(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            var id = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); panel.SelectObjects([id]);
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                TextBox Text(string name) => panel.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == name);
                Text("nsc-field-layout").Text = "7"; Text("nsc-field-analysis").Text = "513";
                panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var p = Assert.IsType<Dto.SourceRayParameters>(app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters);
                Assert.Equal(7, p.LayoutRayCount); Assert.Equal(513, p.AnalysisRayCount);
                Assert.True(app.Documents.Undo());
                Assert.Equal(1, ((Dto.SourceRayParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters).AnalysisRayCount);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
}

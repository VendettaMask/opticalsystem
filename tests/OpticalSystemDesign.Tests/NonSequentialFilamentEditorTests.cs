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
public sealed class NonSequentialFilamentEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Lumen", "ja-JP")]
    public async Task FilamentFieldsApplyFractionalNegativeTurnsAndUndoWithoutChangingTheSourceIdentity(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create();
            var id = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceFilament);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            try
            {
                window.Show(); Tick(window); panel.SelectObjects([id]); Tick(window);
                Text("nsc-field-length").Text = "7.5";
                Text("nsc-field-radius").Text = "3";
                Text("nsc-field-turns").Text = "-2.5";
                panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick(window);
                var edited = app.NonSequential.GetDocument().Objects.Single(o => o.Id == id);
                Assert.Equal(Dto.NonSequentialObjectKind.SourceFilament, edited.Kind);
                var parameters = Assert.IsType<Dto.SourceFilamentParameters>(edited.Parameters);
                Assert.Equal(7.5, parameters.LengthMillimeters); Assert.Equal(3, parameters.RadiusMillimeters);
                Assert.Equal(-2.5, parameters.Turns); Assert.Equal(1, parameters.PowerWatts);
                Assert.True(app.Documents.Undo());
                Assert.Equal(8, ((Dto.SourceFilamentParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters).Turns);
                TextBox Text(string name) => panel.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == name);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    }
}

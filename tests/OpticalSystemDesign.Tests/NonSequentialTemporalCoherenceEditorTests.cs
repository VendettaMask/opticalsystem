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
public sealed class NonSequentialTemporalCoherenceEditorTests
{
    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    [InlineData("Lumen", "ja-JP")]
    public async Task CoherenceLengthHasAnEditableLocalizedFieldAndOneStepUndo(string theme, string language)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create(); var id = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceRay);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            try
            {
                window.Show(); Tick(); panel.SelectObjects([id]); Tick();
                foreach (var section in panel.OpenPropertyControls().OfType<Expander>().ToArray()) section.IsExpanded = true;
                Tick();
                panel.SelectPropertyTab("polarization");
                var field = panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-coherenceLength");
                Assert.True(field.IsEffectivelyVisible); field.Text = "160";
                panel.OpenPropertyControls().OfType<Button>().Single(b => b.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                var p = Assert.IsType<Dto.SourceRayParameters>(app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters);
                Assert.Equal(160, p.Physics!.CoherenceLengthMillimeters);
                Assert.True(app.Documents.Undo());
                Assert.Equal(0, ((Dto.SourceRayParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters).Physics?.CoherenceLengthMillimeters ?? 0);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }
        }, CancellationToken.None);
    }
}

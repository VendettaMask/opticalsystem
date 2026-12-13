using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialCrystalEditorTests
{
    [Theory]
    [InlineData("zh-CN", "局部晶轴 X")]
    [InlineData("en-US", "Local crystal axis X")]
    [InlineData("ja-JP", "局所結晶軸 X")]
    public async Task InspectorAppliesCrystalAxisAndReflectionInEachLanguage(string language, string label)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1100, Content = editor };
            try
            {
                UiLocalization.Apply(language);
                window.Show();
                var original = NonSequentialExampleCatalog.Examples.Single(e =>
                    e.RelativePath.StartsWith("Birefringence/Wollaston", StringComparison.Ordinal)).FilePath;
                await app.Documents.OpenAsync(original);
                Tick();
                var item = app.NonSequential.GetDocument().Objects[1];
                editor.SelectObjects([item.Id]);
                Tick();
                foreach (var section in editor.GetVisualDescendants().OfType<Expander>())
                    section.IsExpanded = section.Name == "nsc-section-crystal";
                Tick();
                Assert.Equal(label, UiLocalization.Text("局部晶轴 X"));
                var controls = editor.GetVisualDescendants().OfType<Control>().ToArray();
                var axis = controls.OfType<TextBox>().Single(c => c.Name == "nsc-field-crystalAxisX");
                Assert.Equal("0", axis.Text);
                Assert.True(controls.OfType<CheckBox>().Single(c => c.Name == "nsc-field-crystalSplit").IsChecked);
                axis.Text = "0.25";
                controls.OfType<CheckBox>().Single(c => c.Name == "nsc-field-crystalReflect").IsChecked = false;
                controls.OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                var edited = app.NonSequential.GetDocument().Objects[1].Parameters.Waveplate!;
                Assert.Equal(.25, edited.LocalAxis.X);
                Assert.True(edited.SplitEigenmodes);
                Assert.False(edited.TraceReflections);
                Assert.True(app.Documents.Undo());
                Assert.Equal(item.Parameters.Waveplate, app.NonSequential.GetDocument().Objects[1].Parameters.Waveplate);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }

            void Tick()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
        }, CancellationToken.None);
    }
}

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialRayFileEditorTests
{
    [Fact]
    public async Task FileSourceEditsPowerArrayAndPrepropagationWithoutLosingEmbeddedData()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create();
            var id = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceFile);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential,app.Events);
            var window = new Window { Width=1400, Height=900, Content=panel };
            try
            {
                window.Show(); Tick(); panel.SelectObjects([id]); Tick();
                TextBox Text(string name) => panel.GetVisualDescendants().OfType<TextBox>().Single(c=>c.Name=="nsc-field-"+name);
                Assert.True(Text("rayFile").IsReadOnly);
                Text("power").Text = "2";
                Text("fileXCount").Text = "2";
                Text("fileYCount").Text = "3";
                Text("prePropagation").Text = "-0.2";
                panel.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Dto.SourceFileParameters Current() => Assert.IsType<Dto.SourceFileParameters>(
                    app.NonSequential.GetDocument().Objects.Single(o=>o.Id==id).Parameters);
                var edited = Current();
                Assert.Equal(2,edited.PowerWatts);
                Assert.Equal(6,edited.Columns*edited.Rows);
                Assert.Equal(-.2,edited.PrePropagation);
                Assert.True(app.Documents.Undo());
                Assert.Equal(1,Current().PowerWatts);
                Assert.Equal(edited.Data.ContentBase64,Current().Data.ContentBase64);
            }
            finally { window.Close(); }
            void Tick()
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            }
        },CancellationToken.None);
    }
}

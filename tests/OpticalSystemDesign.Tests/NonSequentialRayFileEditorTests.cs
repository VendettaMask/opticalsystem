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
public sealed class NonSequentialRayFileEditorTests
{
    [Fact]
    public async Task InspectorShowsOnlySourceKindsAndResetsTheSelectionWhenSwitchingObjects()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("blank");
            var file = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceFile);
            var point = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourcePoint);
            var lens = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.StandardLens);
            var expected = app.NonSequential.GetObjectKinds()
                .Where(kind => app.NonSequential.GetDefaultParameters(kind) is Dto.SourceParameters).ToArray();
            var revision = app.Events.Revision;
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            var previous = UiLocalization.CurrentLanguage;
            try
            {
                window.Show();
                foreach (var language in new[] { UiLocalization.Chinese, UiLocalization.English, UiLocalization.Japanese })
                {
                    UiLocalization.Apply(language);
                    Select(lens, Dto.NonSequentialObjectKind.StandardLens, "标准透镜");
                    var picker = Select(file, Dto.NonSequentialObjectKind.SourceFile, "文件光源");
                    Assert.Equal(expected, picker.Items.Cast<Dto.NonSequentialObjectKind>());
                    Assert.Equal(UiLocalization.Text("光源类型"), Avalonia.Automation.AutomationProperties.GetName(picker));
                    var table = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                    Assert.Contains(table.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == UiLocalization.Text("文件光源"));
                    picker.SelectedItem = Dto.NonSequentialObjectKind.SourceGaussian;
                    Select(point, Dto.NonSequentialObjectKind.SourcePoint, "点光源");
                    Select(file, Dto.NonSequentialObjectKind.SourceFile, "文件光源");
                }
                Assert.Equal(revision, app.Events.Revision);
                Select(file, Dto.NonSequentialObjectKind.SourceFile, "文件光源").SelectedItem = Dto.NonSequentialObjectKind.SourceGaussian;
                panel.OpenPropertyControls().OfType<Button>().Single(b => b.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.IsType<Dto.SourceGaussianParameters>(app.NonSequential.GetDocument().Objects.Single(o => o.Id == file).Parameters);
                Assert.True(app.Documents.Undo());
                Assert.IsType<Dto.SourceFileParameters>(app.NonSequential.GetDocument().Objects.Single(o => o.Id == file).Parameters);
            }
            finally { window.Close(); UiLocalization.Apply(previous); }

            ComboBox Select(Guid id, Dto.NonSequentialObjectKind kind, string label)
            {
                panel.SelectObjects([id]);
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                panel.SelectPropertyTab("basic");
                var picker = panel.OpenPropertyControls().OfType<ComboBox>().Single(c => c.Name == "nsc-object-kind");
                Assert.Equal(kind, picker.SelectedItem);
                Assert.Contains(picker.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == UiLocalization.Text(label));
                return picker;
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FileSourceEditsPowerArrayAndPrepropagationWithoutLosingEmbeddedData()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create();
            var id = app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourceFile);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 900, Content = panel };
            try
            {
                window.Show(); Tick(); panel.SelectObjects([id]); Tick();
                TextBox Text(string name) => panel.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + name);
                Assert.True(Text("rayFile").IsReadOnly);
                Assert.Contains(panel.OpenPropertyControls().OfType<Button>(), b => b.Name == "nsc-source-library-pick");
                Text("power").Text = "2";
                Text("fileXCount").Text = "2";
                Text("fileYCount").Text = "3";
                Text("prePropagation").Text = "-0.2";
                panel.OpenPropertyControls().OfType<Button>().Single(b => b.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Dto.SourceFileParameters Current() => Assert.IsType<Dto.SourceFileParameters>(
                    app.NonSequential.GetDocument().Objects.Single(o => o.Id == id).Parameters);
                var edited = Current();
                Assert.Equal(2, edited.PowerWatts);
                Assert.Equal(6, edited.Columns * edited.Rows);
                Assert.Equal(-.2, edited.PrePropagation);
                Assert.True(app.Documents.Undo());
                Assert.Equal(1, Current().PowerWatts);
                Assert.Equal(edited.Data.ContentBase64, Current().Data.ContentBase64);
            }
            finally { window.Close(); }
            void Tick()
            {
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            }
        }, CancellationToken.None);
    }
}

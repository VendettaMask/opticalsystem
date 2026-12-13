using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialTextConfigurationTests
{
    private static string Example => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
        "Geometry Creation", "Boolean Example 1-  basic operations.ZMX");

    [Fact]
    public void EveryColumnControlsAnalyticHitsAndKeepsTheParentsShared()
    {
        var import = ZemaxNonSequentialReader.Read(Example);
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.OpenDocument();
        var materials = Optic.CreateBlank().Materials;
        var parent = doc.Objects[1];
        doc.Replace(parent.Id, parent with { LocalCoordinateSystem = parent.LocalCoordinateSystem with { Origin = new(0, 0, 1.25) } });
        double[][] intervals = [[-1, 2.25], [-1, .25], [.25, 1], [-1, .25, 1, 2.25], [1, 2.25]];
        for (var i = 0; i < intervals.Length; i++)
        {
            doc.SelectTextConfiguration(i);
            var target = doc.Objects[2];
            Assert.NotEmpty(NonSequentialDisplayGeometry.LocalFaces(doc, target));
            var ray = new RealRay(new(0, 2.5, -3), new(0, 0, 1), 550);
            var segments = new NonSequentialDocumentTracer().Trace(doc, materials, new(DirectRay: ray))
                .Branches.Single().Segments.Where(s => s.ObjectId == target.Id).ToArray();
            Assert.Equal(intervals[i].Length, segments.Length);
            foreach (var (z, segment) in intervals[i].Zip(segments))
            {
                Assert.Equal(z, segment.End.Z, 12);
                Assert.Equal(z + 3, segment.CumulativeOpticalPathLength, 12);
            }
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => doc.SelectTextConfiguration(5));
        Assert.Equal(4, doc.TextConfigurations!.ActiveIndex);
    }

    [Fact]
    public void InvalidInactiveColumnsAndUnsupportedTargetsStillBlock()
    {
        var source = File.ReadAllText(Example);
        foreach (var invalid in new[] { "c+a", "a*b", "" })
            Assert.False(ZemaxNonSequentialReader.Parse(source.Replace("\"a$b\"", $"\"{invalid}\"")).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(source.Replace("MNUM 5 1", "MNUM 6 1")).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(source.Replace("\"a+b\" 0 3", "\"a+b\" 0 4")).CanApply);
        var active = ZemaxNonSequentialReader.Parse(source.Replace("MNUM 5 1", "MNUM 5 4")).OpenDocument();
        Assert.Equal("A^B", ((BooleanSolidParameters)active.Objects[2].Parameters).Expression);
    }

    [Fact]
    public async Task DropdownAndPerColumnEditsSurviveUndoRedoAndReopen()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1450, Height = 1100, Content = panel };
            try
            {
                window.Show(); await app.Documents.OpenAsync(Example); Tick();
                var picker = panel.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "nsc-text-configuration");
                Assert.True(picker.IsVisible);
                Assert.Equal(5, picker.ItemCount);
                picker.SelectedIndex = 3; Tick();
                Assert.Equal("A^B", Current());
                Assert.Equal("A XOR B", app.NonSequential.GetDocument().Objects[0].Name);
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal("A+B", Current());
                Assert.True(app.Documents.Redo()); Tick(); Assert.Equal(3, picker.SelectedIndex);
                panel.SelectObjects([app.NonSequential.GetDocument().Objects[2].Id]); Tick();
                panel.GetVisualDescendants().OfType<TextBox>().Single(c => c.Name == "nsc-field-booleanExpression").Text = "B-A";
                panel.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "nsc-apply")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
                Assert.Equal("B-A", Current());
                Assert.True(app.Documents.Undo()); Tick(); Assert.Equal("A^B", Current());
                Assert.True(app.Documents.Redo()); Tick(); Assert.Equal("B-A", Current());
                var path = files.Path("columns.staropt");
                await app.Documents.SaveAsync(path);
                NonSequentialGaussianScatteringTests.RejectDowngrade(path, 72);
                await app.Documents.OpenAsync(path); Tick();
                Assert.Equal(3, picker.SelectedIndex);
                foreach (var (index, expression) in new[] { "A+B", "A-B", "A&B", "B-A", "A$B" }.Index())
                {
                    picker.SelectedIndex = index; Tick(); Assert.Equal(expression, Current());
                }
            }
            finally { window.Close(); }
            string Current() => ((Dto.BooleanSolidParameters)app.NonSequential.GetDocument().Objects[2].Parameters).Solid.Expression;
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        }, CancellationToken.None);
    }
}

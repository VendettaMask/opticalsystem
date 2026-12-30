using Avalonia;
using Avalonia.Input;
using OpticalSystemDesign.App.Controls;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialRegionWindowTests
{
    [Fact]
    public async Task DetectorRegionFeedsTraceWindowAndRepresentativeSelection()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            app.NonSequential.AddObject(NonSequentialObjectKind.SourceRay);
            var id = app.NonSequential.AddObject(NonSequentialObjectKind.DetectorRectangle);
            var obj = app.NonSequential.GetDocument().Objects.Single(o => o.Id == id);
            app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(obj) with { Z = 12 });
            var service = app.NonSequentialAnalysis;
            await service.TraceAsync(new(RayDatabasePath: files.Path("input.starrdb")));
            Core.NonSequential.RegionPath? selected = null;
            using var panel = new NonSequentialDetectorViewerPanel(app.NonSequential, service, app.Documents)
                { HighlightPath = p => selected = p };
            var viewer = new Window { Width = 700, Height = 650, Content = panel };
            var trace = new NonSequentialTraceControlWindow(app.NonSequential, service);
            void Tick()
            {
                Dispatcher.UIThread.RunJobs();
                viewer.UpdateLayout(); trace.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            static T Find<T>(Control c, string name) where T : Control =>
                c.GetVisualDescendants().OfType<T>().Single(item => item.Name == name);
            void Click(Control parent,string name)
            {
                Find<Button>(parent,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick();
            }
            try
            {
                viewer.Show();
                await panel.RefreshViewAsync();
                Tick();
                Find<ToggleButton>(panel,"nsc-regions").IsChecked = true;
                Tick();
                Find<ComboBox>(panel, "nsc-region-shape").SelectedIndex = 1;
                Tick();
                var plot = panel.GetVisualDescendants().OfType<AnalysisPlotControl>().Single(p => p.IsEffectivelyVisible);
                var centre = (from px in Enumerable.Range(0, (int)plot.Bounds.Width / 4)
                              from py in Enumerable.Range(0, (int)plot.Bounds.Height / 4)
                              let pos = new Point(px * 4, py * 4)
                              let data = plot.HeatmapDataPoint(pos)
                              where data.HasValue
                              orderby Math.Abs(data.Value.X) + Math.Abs(data.Value.Y)
                              select pos).First();
                var start = plot.TranslatePoint(centre - new Vector(18,18),viewer)!.Value;
                var end = plot.TranslatePoint(centre + new Vector(18,18),viewer)!.Value;
                viewer.MouseMove(start); viewer.MouseDown(start, MouseButton.Left);
                viewer.MouseMove(end); viewer.MouseUp(end, MouseButton.Left); Tick();
                Click(panel,"nsc-region-monitor");
                Assert.Equal(Core.NonSequential.DetectorRegionShape.Rectangle, Assert.Single(NonSequentialMonitors.For(service)).Region.Shape);
                Click(panel,"nsc-region-trace");
                await NonSequentialExecutionTests.UntilAsync(() => Find<Button>(panel,"nsc-region-highlight").IsVisible);
                Click(panel,"nsc-region-highlight");
                Assert.Equal(1, Assert.Single(selected!.Examples).FinalIntensity, 10);
                using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, service, app.Documents);
                var host = new Window { Content = editor, Width = 1140, Height = 740 };
                try
                {
                    host.Show(); await editor.SceneRefresh; Tick();
                    var scene = editor.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                    var original = scene.Scene;
                    editor.HighlightAnalysisPath(selected);
                    Assert.Same(selected, scene.AnalysisPath);
                    Assert.Equal(obj.ObjectNumber, scene.AnalysisObjectNumbers![id]);
                    Tick();
                    Click(editor, "nsc-restore-layout");
                    Assert.Null(scene.AnalysisPath);
                    Assert.Null(scene.AnalysisObjectNumbers);
                    Assert.Same(original, scene.Scene);
                }
                finally { host.Close(); }
                trace.Show(); Tick();
                Find<CheckBox>(trace,"nsc-converge").IsChecked = true;
                Tick();
                Assert.True(Find<CheckBox>(trace,"nsc-trace-save-database").IsChecked);
                Assert.False(Find<Button>(trace,"nsc-trace-append").IsVisible);
                var limit = Find<NumericUpDown>(trace,"nsc-limit-0");
                Assert.Equal(1, limit.Value);
                limit.Value = 2;
                Find<CheckBox>(trace,"nsc-trace-save-database").IsChecked = false;
                Find<NumericUpDown>(trace,"nsc-budget").Value = 15;
                Click(trace,"nsc-trace-start");
                await NonSequentialExecutionTests.UntilAsync(() => service.GetCurrentSession()?.Convergence != null);
                Tick();
                var report = service.GetCurrentSession()!.Convergence!;
                Assert.Equal(.02, report.Targets[0].RelativeLimit);
                Assert.True(report.Converged);
                Assert.Equal(10, report.History.Count);
            }
            finally { trace.Close(); viewer.Close(); }
        }, CancellationToken.None);
    }
}

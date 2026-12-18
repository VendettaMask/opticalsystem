using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialLayoutPreviewTests
{
    [Fact]
    public async Task ReturningToModelAndShowingRaysRefreshesChangedSource()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourcePoint);
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = 1500, Height = 1000, Content = panel };
            try
            {
                window.Show(); Tick(window); await panel.SceneRefresh; Tick(window);
                var original = app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id;
                panel.ShowObjectTable(true);
                MoveSource(80); Tick(window); await panel.SceneRefresh; Tick(window);
                Assert.True(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
                Assert.Equal(original, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
                panel.ShowObjectTable(false); await panel.SceneRefresh; Tick(window);
                var model = window.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                Assert.All(model.Scene!.ThreeDimensional!.Rays, ray => Assert.Equal(80, ray.Points[0].X));
                Assert.False(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);

                var settings = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "nsc-view-settings");
                var flyout = Assert.IsType<Flyout>(settings.Flyout); flyout.ShowAt(settings); Tick(window);
                var toggle = Assert.IsAssignableFrom<Control>(flyout.Content).GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "nsc-show-layout-rays");
                Assert.True(toggle.IsChecked);
                toggle.IsChecked = false;
                MoveSource(160); Tick(window); await panel.SceneRefresh; Tick(window);
                Assert.False(model.ShowRays);
                Assert.True(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
                toggle.IsChecked = true; await panel.SceneRefresh; Tick(window);
                Assert.True(model.ShowRays); Assert.NotEmpty(model.Scene!.ThreeDimensional!.Rays);
                Assert.All(model.Scene.ThreeDimensional.Rays, ray => Assert.Equal(160, ray.Points[0].X));
                Assert.False(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
                Assert.Null(app.NonSequentialAnalysis.GetCurrentSession()); flyout.Hide();

                void MoveSource(double x) => app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(app.NonSequential.GetDocument().Objects[0]) with { X = x });
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedSceneCancelsPendingPreviewAndPublishesReplacement(bool import)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourcePoint);
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var analysis = DispatchProxy.Create<Dto.INonSequentialAnalysisService, DelayedLayout>();
            var delayed = (DelayedLayout)analysis; delayed.Inner = app.NonSequentialAnalysis;
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, analysis, app.Documents);
            var window = new Window { Width = 1500, Height = 1000, Content = panel };
            try
            {
                window.Show(); Tick(window);
                await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                if (import)
                    app.NonSequential.ApplyZemaxNscImport(NonSequentialColorFringesTests.Import(), app.NonSequential.GetDesignSceneIdentity());
                else
                    app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(app.NonSequential.GetDocument().Objects[0]) with { X = 100 });
                Tick(window);
                await panel.SceneRefresh; Tick(window);
                await panel.SceneRefresh; Tick(window);
                Assert.True(delayed.FirstToken.IsCancellationRequested);
                Assert.True(delayed.Calls >= 2);
                var scene = Assert.IsType<Dto.SceneDto>(window.GetVisualDescendants().OfType<OpticSceneControl>().Single().Scene);
                Assert.Equal(app.Events.Revision, scene.SourceRevision);
                Assert.NotEmpty(scene.ThreeDimensional!.Rays);
                if (!import) Assert.All(scene.ThreeDimensional.Rays, ray => Assert.Equal(100, ray.Points[0].X));
                Assert.False(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
                Assert.Null(app.NonSequentialAnalysis.GetCurrentSession());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DisposingEditorCancelsPendingPreview()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourcePoint);
            var analysis = DispatchProxy.Create<Dto.INonSequentialAnalysisService, DelayedLayout>();
            var delayed = (DelayedLayout)analysis; delayed.Inner = app.NonSequentialAnalysis;
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, analysis, app.Documents);
            await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            panel.Dispose(); await panel.SceneRefresh;
            Assert.True(delayed.FirstToken.IsCancellationRequested);
            Assert.Null(app.NonSequentialAnalysis.GetCurrentLayoutSession());
            Assert.Null(app.NonSequentialAnalysis.GetCurrentSession());
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 250)]
    [InlineData(false, 0)]
    public async Task ObjectEditorShowsActualLayoutRaysWithoutRunningDetectorAnalysis(bool colorFringes, int layoutRayCount)
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank");
            if (colorFringes)
                app.NonSequential.ApplyZemaxNscImport(NonSequentialColorFringesTests.Import(), app.NonSequential.GetDesignSceneIdentity());
            else
                app.NonSequential.AddObject(Dto.NonSequentialObjectKind.SourcePoint);
            if (layoutRayCount > 0)
            {
                var row = app.NonSequential.GetDocument().Objects[0];
                app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(row) with
                { Parameters = Assert.IsType<Dto.SourceEllipseParameters>(row.Parameters) with { LayoutRayCount = layoutRayCount } });
            }
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var identity = app.NonSequential.GetDesignSceneIdentity();
            var revision = app.Events.Revision;
            var source = Assert.IsAssignableFrom<Dto.SourceParameters>(app.NonSequential.GetDocument().Objects[0].Parameters);
            using var panel = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events, app.Visualization, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Width = 1500, Height = 1000, Content = panel };
            try
            {
                window.Show(); Tick(window);
                var model = window.GetVisualDescendants().OfType<OpticSceneControl>().Single();
                Assert.True(model.ShowRays);
                await panel.SceneRefresh; Tick(window);
                await panel.SceneRefresh; Tick(window);
                var scene = Assert.IsType<Dto.SceneDto>(model.Scene);
                var paths = Assert.IsType<Dto.Scene3Dto>(scene.ThreeDimensional).Rays;
                Assert.NotEmpty(paths);
                Assert.All(paths, ray => Assert.NotEmpty(ray.Segments));
                Assert.Equal(revision, scene.SourceRevision);
                var layout = Assert.IsType<Dto.NonSequentialTraceSessionDto>(app.NonSequentialAnalysis.GetCurrentLayoutSession());
                Assert.False(layout.IsStale);
                Assert.True(layout.BranchCount > 0);
                if (layoutRayCount > 0) Assert.Equal(layoutRayCount, layout.BranchCount);
                Assert.Null(app.NonSequentialAnalysis.GetCurrentSession());
                Assert.Equal(identity, app.NonSequential.GetDesignSceneIdentity());
                Assert.Equal(revision, app.Events.Revision);
                Assert.Equal(source, app.NonSequential.GetDocument().Objects[0].Parameters);

                var status = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "nsc-task-status");
                foreach (var language in new[] { UiLocalization.English, UiLocalization.Japanese, UiLocalization.Chinese })
                {
                    UiLocalization.Apply(language);
                    Assert.Equal(UiLocalization.Format("布局光线：{0} 条分支 · {1} 段；分析尚未运行", layout.BranchCount, layout.SegmentCount), status.Text);
                }

                var withRays = Render(model);
                model.ShowRays = false; model.InvalidateVisual(); Tick(window);
                var withoutRays = Render(model);
                Assert.False(withRays.AsSpan().SequenceEqual(withoutRays), "The actual scene renderer must paint the traced paths.");
                model.ShowRays = true;
                panel.SelectObjects([app.NonSequential.GetDocument().Objects[0].Id]);
                panel.IsolateSelection(); panel.ShowAllObjects(); Tick(window);
                Assert.Equal(layout.Id, app.NonSequentialAnalysis.GetCurrentLayoutSession()!.Id);
                Assert.Null(app.NonSequentialAnalysis.GetCurrentSession());
                if (colorFringes && layoutRayCount == 250 && Environment.GetEnvironmentVariable("OPTICAL_NSC_LAYOUT_PREVIEW_EVIDENCE") is { } evidence)
                {
                    Directory.CreateDirectory(evidence);
                    File.WriteAllBytes(Path.Combine(evidence, "color-fringes-with-rays.png"), withRays);
                    File.WriteAllBytes(Path.Combine(evidence, "color-fringes-without-rays.png"), withoutRays);
                    File.WriteAllText(Path.Combine(evidence, "color-fringes-preview.json"), System.Text.Json.JsonSerializer.Serialize(new
                    {
                        scene.SourceRevision,
                        layout.BranchCount,
                        layout.SegmentCount,
                        layout.IsStale,
                        RenderedPaths = paths.Count,
                        DetectorAnalysisCreated = app.NonSequentialAnalysis.GetCurrentSession() is not null,
                        source.LayoutRayCount,
                        source.AnalysisRayCount,
                        SourceIdentityPreserved = identity == app.NonSequential.GetDesignSceneIdentity(),
                        AppAssembly = typeof(NonSequentialObjectEditorPanel).Assembly.Location
                    }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                }
            }
            finally { window.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    private static byte[] Render(OpticSceneControl model)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(model.Bounds.Width), (int)Math.Ceiling(model.Bounds.Height)), new Vector(96, 96));
        bitmap.Render(model);
        using var stream = new MemoryStream(); bitmap.Save(stream, PngBitmapEncoderOptions.Default); return stream.ToArray();
    }
    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    }

    public class DelayedLayout : DispatchProxy
    {
        public Dto.INonSequentialAnalysisService Inner { get; set; } = null!;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken FirstToken { get; private set; }
        public int Calls { get; private set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(Dto.INonSequentialAnalysisService.PrepareLayoutSessionAsync) && ++Calls == 1)
            {
                FirstToken = (CancellationToken)args![0]!; Started.SetResult();
                return WaitForCancellation(FirstToken);
            }
            return method.Invoke(Inner, args);
        }
        private static async Task<Dto.NonSequentialTraceSessionDto> WaitForCancellation(CancellationToken token)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The pending preview must be cancelled.");
        }
    }
}

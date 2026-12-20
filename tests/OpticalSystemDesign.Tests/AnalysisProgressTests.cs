using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class AnalysisProgressTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Theory]
    [InlineData("Spot Diagram")]
    [InlineData("Polarization Pupil Map")]
    [InlineData("Huygens PSF")]
    [InlineData("Geometric Image Analysis")]
    [InlineData("Image Simulation")]
    public async Task RealComputationReportsCountedWorkWithoutChangingTheResult(string key)
    {
        using var app = WorkbenchApplication.Create("cooke");
        var settings = app.Analyses.MergeSettings(key, null);
        if (key == "Huygens PSF") { settings["PupilSampling"] = "16 x 16"; settings["ImageSampling"] = "32 x 32"; }
        if (key == "Image Simulation")
        {
            settings["ImageWidth"] = "16"; settings["ImageHeight"] = "16"; settings["NumRays"] = "8 x 8";
            settings["PsfSize"] = "8 x 8"; settings["PsfGridRows"] = "1"; settings["PsfGridColumns"] = "1";
            settings["EigenPsfComponents"] = "1"; settings["FieldHeight"] = "1"; settings["AberrationMode"] = "几何的";
        }
        var request = new AnalysisRequestDto(Guid.NewGuid(), 1, key, settings);
        var updates = new List<AnalysisProgressDto>();
        var progress = new InlineProgress(update => { lock (updates) updates.Add(update); });
        var before = app.Events.Revision;
        var actual = await app.Analyses.RunAsync(request, progress: progress);
        var baseline = await app.Analyses.RunAsync(request with { Generation = 2 });
        Assert.Equal(baseline.View.ReportText, actual.View.ReportText);
        Assert.Equal(baseline.View.Series.SelectMany(s => s.Points), actual.View.Series.SelectMany(s => s.Points));
        Assert.Equal(before, app.Events.Revision);
        Assert.Equal(AnalysisComputationStage.Preparing, updates[0].Stage);
        Assert.Contains(updates, update => update.Total > 0 && update.Completed == update.Total);
        Assert.All(updates.Where(update => update.Total > 0), update => Assert.InRange(update.Completed, 0, update.Total));
        Assert.Equal(AnalysisComputationStage.PreparingResults, updates[^1].Stage);
    }

    [Fact]
    public async Task CancellationFromRealWorkNeverPublishesAnAnalysisResult()
    {
        using var app = WorkbenchApplication.Create("cooke");
        using var cancellation = new CancellationTokenSource();
        var progress = new InlineProgress(update =>
        {
            if (update.Stage == AnalysisComputationStage.RayTracing && update.Completed > 0) cancellation.Cancel();
        });
        var request = new AnalysisRequestDto(Guid.NewGuid(), 1, "Spot Diagram", app.Analyses.MergeSettings("Spot Diagram", null));
        var revision = app.Events.Revision;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Analyses.RunAsync(request, cancellation.Token, progress));
        Assert.Equal(revision, app.Events.Revision);
    }

    [Theory]
    [InlineData("Light", "zh-CN", 420, 1)]
    [InlineData("Dark", "en-US", 900, 1.5)]
    [InlineData("Pixel", "zh-CN", 420, 2)]
    [InlineData("Lumen", "ja-JP", 900, 1)]
    [InlineData("Isekai", "en-US", 420, 1.5)]
    public async Task BusyCardShowsRealProgressAndCancelPreservesPreviousResult(string theme, string language, int width, double scale)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisProgressTests));
        await session.Dispatch(async () =>
        {
            var previousLanguage = UiLocalization.CurrentLanguage;
            DisplayTypography.Configure(new AppSettings());
            UiLocalization.Apply(language);
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            using var app = WorkbenchApplication.Create("cooke");
            var service = new HeldAnalysisService(app.Analyses);
            using var panel = new AnalysisPanel(service, app.Visualization, app.Documents, app.Events,
                new AppSettings(), "First Order", rememberSettings: false);
            var window = new Window { Width = width, Height = 650, Content = panel };
            DisplayTypography.Apply(window);
            try
            {
                await panel.RunForGuiCaptureAsync();
                window.Show(); window.SetRenderScaling(scale); Tick(window);
                var oldView = Read<AnalysisViewDto>(panel, "_view");
                service.Hold = true;
                var run = panel.RunForGuiCaptureAsync();
                await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(650); Tick(window);
                var overlay = panel.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "AnalysisProgressOverlay");
                Assert.True(overlay.IsVisible);
                service.Progress!.Report(new(AnalysisComputationStage.RayTracing, 1, 4));
                await Dispatcher.UIThread.InvokeAsync(() => { }); Tick(window);
                await Task.Delay(200); Tick(window);
                var progress = overlay.GetVisualDescendants().OfType<ProgressBar>().Single();
                Assert.False(progress.IsIndeterminate); Assert.Equal(1, progress.Value); Assert.Equal(4, progress.Maximum);
                var message = overlay.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "AnalysisProgressMessage");
                Assert.Contains("25%", message.Text);
                foreach (var (stage, label) in new[] {
                    (AnalysisComputationStage.Illumination,"正在积分照度…"),
                    (AnalysisComputationStage.PointSpreadFunctions,"正在计算点扩散函数…"),
                    (AnalysisComputationStage.Convolution,"正在合成图像…"),
                    (AnalysisComputationStage.Distortion,"正在映射探测器…") })
                {
                    service.Progress.Report(new(stage, 2, 4));
                    await Dispatcher.UIThread.InvokeAsync(() => { }); await Task.Delay(150); Tick(window);
                    Assert.StartsWith(UiLocalization.Text(label), message.Text);
                    Assert.Contains("50%", message.Text);
                    var phaseCapture = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_PROGRESS_CAPTURE_DIR");
                    if (phaseCapture is not null)
                    {
                        Directory.CreateDirectory(phaseCapture); using var frame = window.CaptureRenderedFrame();
                        Assert.NotNull(frame); frame.Save(Path.Combine(phaseCapture, $"{theme}-{language}-{width}-{stage}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                var cancel = overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CancelAnalysis");
                var toggle = overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleTaskProgress");
                var card = Named<Border>(window, "AnalysisProgressCard");
                var signal = card.GetVisualDescendants().OfType<LocalIcon>().Single(i => i.IconName == "action-run");
                object? Resource(string key)
                {
                    Assert.True(card.TryFindResource(key, card.ActualThemeVariant, out var value));
                    return value;
                }
                void CheckExpandedTheme()
                {
                    ScientificIconTests.AssertVisibleInks(signal, signal.IconName);
                    Assert.Equal(Resource(ThemeResourceBindings.Surface), card.Background);
                    Assert.Equal(Resource(ThemeChromeResources.CornerRadius(ThemeChromeRole.SurfaceCard)), card.CornerRadius);
                    Assert.Equal(Resource(ThemeChromeResources.BorderThickness(ThemeChromeRole.SurfaceCard)), card.BorderThickness);
                    Assert.Equal(Resource(ThemeResourceBindings.TextPrimary), Named<TextBlock>(window, "TaskTitle").Foreground);
                    Assert.Equal(Resource(ThemeResourceBindings.TextSecondary), message.Foreground);
                    Assert.Equal(Resource(ThemeResourceBindings.TextAccent), progress.Foreground);
                }
                CheckExpandedTheme();
                var buttonTheme = (cancel.Foreground, cancel.Background, cancel.BorderBrush);
                var expanded = overlay.Bounds;
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                Assert.True(overlay.Bounds.Height < expanded.Height);
                Assert.Equal(Resource(ThemeResourceBindings.TaskSurface), card.Background);
                Assert.Equal(Resource(ThemeResourceBindings.TaskSignal), progress.Foreground);
                ScientificIconTests.AssertVisibleInks(signal, signal.IconName);
                Assert.Equal(UiLocalization.Text("展开"), toggle.Content);
                Assert.Equal(2, progress.Value);
                Assert.Equal(4, progress.Maximum);
                Assert.True(cancel.IsEnabled);
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(window);
                Assert.Equal(expanded, overlay.Bounds);
                CheckExpandedTheme();
                Assert.Equal(buttonTheme, (cancel.Foreground, cancel.Background, cancel.BorderBrush));
                Assert.Equal(UiLocalization.Text("收起"), toggle.Content);
                var bounds = new Rect(cancel.Bounds.Size).TransformToAABB(cancel.TransformToVisual(window)!.Value);
                Assert.InRange(bounds.Left, 0, width); Assert.InRange(bounds.Right, bounds.Left, width);
                var status = Read<OperationStatusBar>(panel, "_operationStatus");
                Assert.DoesNotContain(status.Children.OfType<Button>(), b => b.IsVisible);
                Assert.DoesNotContain(status.Children.OfType<ProgressBar>(), b => b.IsVisible);
                var capture = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_PROGRESS_CAPTURE_DIR");
                if (capture is not null)
                {
                    Directory.CreateDirectory(capture);
                    using var image = window.CaptureRenderedFrame();
                    Assert.NotNull(image);
                    Assert.InRange(Math.Abs(image.PixelSize.Width - window.ClientSize.Width * scale), 0, 1);
                    image.Save(Path.Combine(capture, $"{theme}-{language}-{width}.png"), PngBitmapEncoderOptions.Default);
                }
                window.MouseMove(bounds.Center); window.MouseDown(bounds.Center, MouseButton.Left); window.MouseUp(bounds.Center, MouseButton.Left);
                await run.WaitAsync(TimeSpan.FromSeconds(10)); Tick(window);
                Assert.False(overlay.IsVisible);
                Assert.Same(oldView, Read<AnalysisViewDto>(panel, "_view"));
                Assert.Equal(OperationStatusKind.Stale, Read<OperationStatusBar>(panel, "_operationStatus").Kind);
                service.Progress.Report(new(AnalysisComputationStage.RayTracing, 4, 4));
                Tick(window); Assert.False(overlay.IsVisible);
                service.Hold = false;
                await panel.RunForGuiCaptureAsync(); Tick(window);
                Assert.Equal(OperationStatusKind.Synced, Read<OperationStatusBar>(panel, "_operationStatus").Kind);
            }
            finally { window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); UiLocalization.Apply(previousLanguage); }
        }, CancellationToken.None);
    }

    private static T Read<T>(object owner, string name) => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    [Fact]
    public async Task FirstRunShowsProgressBeforeAnyResultExists()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisProgressTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create("cooke");
            var service = new HeldAnalysisService(app.Analyses) { Hold = true };
            using var panel = new AnalysisPanel(service, app.Visualization, app.Documents, app.Events,
                new AppSettings(), "Polarization Pupil Map", rememberSettings: false);
            var run = panel.RunForGuiCaptureAsync();
            var window = new Window { Width = 500, Height = 630, Content = panel };
            try
            {
                window.Show(); await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(700); Tick(window);
                var overlay = panel.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "AnalysisProgressOverlay");
                Assert.True(overlay.IsVisible);
                Assert.InRange(overlay.Bounds.Height, 100, window.Height);
                Assert.InRange(overlay.Bounds.Width, 100, window.Width);
                var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_PROGRESS_CAPTURE_DIR");
                if (directory is not null)
                {
                    Directory.CreateDirectory(directory);
                    using var image = window.CaptureRenderedFrame(); Assert.NotNull(image);
                    image.Save(Path.Combine(directory, "first-run.png"), PngBitmapEncoderOptions.Default);
                }
                overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CancelAnalysis").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(await run.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AutomaticFirstRunKeepsFeedbackWithoutRestartingOnUnchangedSettings()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisProgressTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create();
            var source = SequentialExampleCatalog.Examples.Single(e => e.RelativePath.EndsWith("/Rochon prism.zmx"));
            await app.Documents.OpenAsync(source.FilePath);
            var service = new HeldAnalysisService(app.Analyses) { Hold = true };
            using var panel = new AnalysisPanel(service, app.Visualization, app.Documents, app.Events,
                new AppSettings(), "Polarization Pupil Map", rememberSettings: false);
            var window = new Window { Width = 400, Height = 630, Content = panel };
            try
            {
                window.Show(); await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(1300); Tick(window);
                Assert.Equal(1, service.RunCount);
                var overlay = panel.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "AnalysisProgressOverlay");
                Assert.True(overlay.IsVisible);
                overlay.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CancelAnalysis").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TaskCardHonoursDelayAndRejectsRepeatedCancellationAndLateUpdates()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisProgressTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var status = new OperationStatusBar();
            var body = new Border();
            var window = new Window { Width = 320, Height = 270, Content = status.WithProgress(body, "优化") };
            var calls = 0;
            try
            {
                window.Show(); Tick(window);
                var overlay = Named<Border>(window, "AnalysisProgressOverlay");
                status.Start("正在计算…", () => calls++);
                status.ReportProgress(1, 2, "50%");
                status.MarkSynced("已同步");
                await Task.Delay(550); Tick(window);
                Assert.False(overlay.IsVisible);
                status.Start("正在计算…", () => calls++);
                await Task.Delay(650); Tick(window);
                Assert.True(Named<ProgressBar>(window, "AnalysisProgress").IsIndeterminate);
                var elapsed = Named<TextBlock>(window, "AnalysisElapsed");
                for (var i = 0; i < 60 && elapsed.Text == "00:00"; i++) await Task.Delay(25);
                Assert.Matches(@"^\d{2}:\d{2}$", elapsed.Text);
                Assert.NotEqual("00:00", elapsed.Text);
                Click(window, "ToggleTaskProgress");
                Click(window, "CancelAnalysis");
                status.RequestCancellation();
                status.ReportProgress(2, 2, "100%");
                Assert.Equal(1, calls);
                Assert.False(Named<Button>(window, "CancelAnalysis").IsEnabled);
                Assert.Equal(UiLocalization.Text("正在取消…"), Named<TextBlock>(window, "AnalysisProgressMessage").Text);
                status.MarkFailed("error"); Tick(window);
                Assert.False(overlay.IsVisible); Assert.Equal(0, body.Bounds.Top);
                Assert.Equal(OperationStatusKind.Failed, status.Kind);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ImageSimulationKeepsReportingIntoTheSameCollapsedStrip()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisProgressTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create("cooke");
            var service = new HeldAnalysisService(app.Analyses) { Hold = true };
            using var panel = new AnalysisPanel(service, app.Visualization, app.Documents, app.Events,
                new AppSettings(), "Image Simulation", rememberSettings: false);
            var window = new Window { Width = 520, Height = 460, Content = panel };
            try
            {
                var run = panel.RunForGuiCaptureAsync();
                window.Show(); await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(650); Tick(window);
                Assert.Equal(UiLocalization.Text("图像模拟"), Named<TextBlock>(window, "TaskTitle").Text);
                Click(window, "ToggleTaskProgress");
                service.Progress!.Report(new(AnalysisComputationStage.Convolution, 240, 480));
                await Task.Delay(220); Tick(window);
                Assert.Contains("50%", Named<TextBlock>(window, "AnalysisProgressMessage").Text);
                var bar = Named<ProgressBar>(window, "AnalysisProgress");
                Assert.Equal(480, bar.Maximum); Assert.Equal(240, bar.Value);
                Capture(window, "image-strip");
                Click(window, "ToggleTaskProgress");
                Capture(window, "image-card");
                Click(window, "ToggleTaskProgress");
                Click(window, "CancelAnalysis");
                Assert.False(await run.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.False(Named<Border>(window, "AnalysisProgressOverlay").IsVisible);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ToleranceRunMovesAboveTheGridAndCancelsWithoutStartingAnotherRun()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisProgressTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create("cooke");
            var service = DispatchProxy.Create<ITolerancingService, LoadingFeedbackTests.DelegatingProxy>();
            var calls = 0;
            ((LoadingFeedbackTests.DelegatingProxy)service).Handler = (method, args) =>
            {
                if (method.Name != nameof(ITolerancingService.RunAsync)) return method.Invoke(app.Tolerancing, args);
                calls++;
                return HoldUntilCancelled<TolerancingResultDto>((CancellationToken)args![1]!);
            };
            using var panel = new TolerancingPanel(app.Documents, app.Prescription, service, app.Events);
            var window = new Window { Width = 900, Height = 460, Content = panel };
            try
            {
                window.Show(); Tick(window);
                var options = (TolerancingRunOptions)typeof(TolerancingPanel)
                    .GetMethod("CurrentRunOptions", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null)!;
                options = options with { MonteCarloRuns = 20 };
                var run = panel.RunAsync(options);
                var overlay = Named<Border>(window, "AnalysisProgressOverlay");
                Assert.False(overlay.IsVisible);
                await Task.Delay(650); Tick(window);
                Assert.True(overlay.IsEffectivelyVisible);
                Assert.True(Named<ProgressBar>(window, "AnalysisProgress").IsIndeterminate);
                Assert.Contains("Monte Carlo", Named<TextBlock>(window, "AnalysisProgressMessage").Text);
                var summary = Read<TextBlock>(panel, "_summary");
                Assert.False(summary.IsEffectivelyVisible);
                Assert.Contains("Monte Carlo", panel.ResultMessage);
                Assert.False(await panel.RunAsync(options)); Assert.Equal(1, calls);
                Capture(window, "tolerance-card");
                var grid = Read<DataGrid>(panel, "_operandGrid");
                Click(window, "ToggleTaskProgress");
                Assert.True(grid.Bounds.Top >= overlay.Bounds.Bottom);
                Capture(window, "tolerance-strip");
                Click(window, "CancelAnalysis");
                Assert.False(await run.WaitAsync(TimeSpan.FromSeconds(10))); Tick(window);
                Assert.False(overlay.IsVisible);
                Assert.True(summary.IsEffectivelyVisible);
                Assert.Equal(0, grid.Bounds.Top);
                var next = panel.RunAsync(options with { MonteCarloRuns = 0 });
                await Task.Delay(650); Tick(window);
                Assert.Equal(UiLocalization.Text("收起"), Named<Button>(window, "ToggleTaskProgress").Content);
                Assert.DoesNotContain("Monte Carlo", Named<TextBlock>(window, "AnalysisProgressMessage").Text);
                Click(window, "CancelAnalysis");
                Assert.False(await next.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LocalOptimizationShowsMeritAndSharesCancellationWithStop()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisProgressTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create("cooke");
            app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { RadiusVariable = true });
            app.Optimization.SetMeritFunction([new(1, true, "EFFL", 1, 1, 1, 0, 0, 0, 0, 80, 1, 0, 0, "")]);
            var service = DispatchProxy.Create<IOptimizationService, LoadingFeedbackTests.DelegatingProxy>();
            ((LoadingFeedbackTests.DelegatingProxy)service).Handler = (method, args) =>
            {
                if (method.Name != nameof(IOptimizationService.RunLocalOptimizationAsync)) return method.Invoke(app.Optimization, args);
                ((Action<double>)args![3]!)(1.2345);
                return HoldUntilCancelled<OptimizationRunResultDto>((CancellationToken)args[4]!);
            };
            var window = new LocalOptimizationWindow(service, OptimizationArchiveInput.Default);
            try
            {
                window.Show(); Tick(window);
                var start = Named<Button>(window, "LocalStart");
                for (int i = 0; i < 300 && !start.IsEnabled; i++) await Task.Delay(20);
                Assert.True(start.IsEnabled);
                Click(window, "LocalStart");
                await Task.Delay(700); Tick(window);
                Assert.True(Named<Border>(window, "AnalysisProgressOverlay").IsEffectivelyVisible);
                Assert.Contains(Named<TextBlock>(window, "LocalCurrentMerit").Text!, Named<TextBlock>(window, "AnalysisProgressMessage").Text);
                Capture(window, "optimization-card");
                Click(window, "ToggleTaskProgress");
                Capture(window, "optimization-strip");
                Click(window, "CancelAnalysis");
                for (int i = 0; i < 100 && !start.IsEnabled; i++) await Task.Delay(20);
                Assert.True(start.IsEnabled);
                Assert.False(Named<Button>(window, "LocalStop").IsEnabled);
                Assert.False(Named<Border>(window, "AnalysisProgressOverlay").IsVisible);
                Assert.Null(window.Result);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    private static async Task<T> HoldUntilCancelled<T>(CancellationToken token)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
        throw new InvalidOperationException();
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Click(Window window, string name)
    {
        var button = Named<Button>(window, name);
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Tick(window);
    }

    private static void Capture(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_PROGRESS_CAPTURE_DIR") is not { } directory) return;
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private sealed class InlineProgress(Action<AnalysisProgressDto> callback) : IProgress<AnalysisProgressDto>
    { public void Report(AnalysisProgressDto value) => callback(value); }

    private sealed class HeldAnalysisService(IAnalysisService inner) : IAnalysisService
    {
        public int RunCount;
        public bool Hold;
        public IProgress<AnalysisProgressDto>? Progress;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> AnalysisNames => inner.AnalysisNames;
        public string CanonicalKey(string name) => inner.CanonicalKey(name);
        public void SaveMeritAnalysisSettings(string name, IReadOnlyDictionary<string, string> settings) => inner.SaveMeritAnalysisSettings(name, settings);
        public IReadOnlyList<AnalysisParameterDescriptor> GetParameters(string name, IReadOnlyDictionary<string, string>? settings = null) => inner.GetParameters(name, settings);
        public Dictionary<string, string> MergeSettings(string name, IReadOnlyDictionary<string, string>? settings) => inner.MergeSettings(name, settings);
        public async Task<AnalysisResultDto> RunAsync(AnalysisRequestDto request, CancellationToken cancellationToken = default, IProgress<AnalysisProgressDto>? progress = null)
        {
            RunCount++;
            if (Hold)
            {
                Progress = progress; progress?.Report(new(AnalysisComputationStage.Computing)); Started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return await inner.RunAsync(request, cancellationToken, progress);
        }
    }
}

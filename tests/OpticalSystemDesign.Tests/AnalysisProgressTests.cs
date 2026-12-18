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
                var cancel = overlay.GetVisualDescendants().OfType<Button>().Single();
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
                overlay.GetVisualDescendants().OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
                overlay.GetVisualDescendants().OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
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

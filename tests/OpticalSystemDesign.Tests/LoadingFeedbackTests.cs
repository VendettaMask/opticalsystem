using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class LoadingFeedbackTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Theory]
    [InlineData("Light", "zh-CN", 420, 1, 13)]
    [InlineData("Dark", "en-US", 900, 1.5, 18)]
    [InlineData("Pixel", "zh-CN", 420, 2, 13)]
    [InlineData("Lumen", "ja-JP", 900, 1, 13)]
    [InlineData("Isekai", "en-US", 420, 1.5, 13)]
    public async Task SlowLoadShowsNativeFeedbackAndFastLoadNeverFlashes(string theme, string language, int width, double scale, double font)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LoadingFeedbackTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            DisplayTypography.Configure(new AppSettings { Theme = theme, FontSize = font });
            var content = new Button { Content = "Original content" };
            var window = new Window { Width = width, Height = 480 };
            var host = WindowLoadingOperations.Wrap(window, content); window.Content = host;
            DisplayTypography.Apply(window);
            try
            {
                window.Show(); window.SetRenderScaling(scale); Tick(window);
                var overlay = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoadingOverlay");
                await host.RunAsync("正在打开文件…", () => Task.CompletedTask);
                await Task.Delay(550); Tick(window);
                Assert.False(overlay.IsVisible); Assert.True(content.IsHitTestVisible);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var loading = host.RunAsync("正在打开文件…", () => release.Task);
                Assert.True(host.IsRunning); Assert.False(content.IsHitTestVisible);
                Assert.False(overlay.IsVisible);
                await Task.Delay(650); Tick(window);
                Assert.True(overlay.IsVisible);
                var progress = Assert.Single(overlay.GetVisualDescendants().OfType<ProgressBar>());
                Assert.True(progress.IsIndeterminate);
                var message = overlay.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "LoadingMessage");
                Assert.Equal(UiLocalization.Text("正在打开文件…"), message.Text);
                Assert.Equal(font, message.FontSize);
                var card = overlay.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoadingCard");
                var bounds = new Rect(card.Bounds.Size).TransformToAABB(card.TransformToVisual(window)!.Value);
                Assert.InRange(bounds.Left, 0, width); Assert.InRange(bounds.Right, bounds.Left, width);
                Assert.True(bounds.Width >= Math.Min(300, width - 32));
                var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_LOADING_CAPTURE_DIR");
                if (directory is not null)
                {
                    Directory.CreateDirectory(directory);
                    using var image = window.CaptureRenderedFrame(); Assert.NotNull(image);
                    image.Save(Path.Combine(directory, $"{theme}-{language}-{width}.png"), PngBitmapEncoderOptions.Default);
                }
                release.SetResult(); await loading; Tick(window);
                Assert.False(overlay.IsVisible); Assert.True(content.IsHitTestVisible);
            }
            finally
            {
                window.Close(); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(UiLocalization.Chinese); DisplayTypography.Configure(new AppSettings());
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OverlapFailureAndCloseNeverLeaveStaleOrPrematurelyHiddenFeedback()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LoadingFeedbackTests));
        await session.Dispatch(async () =>
        {
            var window = new Window { Width = 640, Height = 480 };
            var content = new Border(); var host = WindowLoadingOperations.Wrap(window, content); window.Content = host;
            window.Show();
            try
            {
                var old = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var latest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var first = host.RunAsync("正在打开文件…", () => old.Task);
                await Task.Delay(650); Tick(window);
                var second = host.RunAsync("正在载入示例…", () => latest.Task);
                var overlay = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoadingOverlay");
                old.SetResult(); await first; Tick(window);
                Assert.True(overlay.IsVisible); Assert.True(host.IsRunning);
                Assert.Equal(UiLocalization.Text("正在载入示例…"), overlay.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "LoadingMessage").Text);
                latest.SetException(new IOException("test failure"));
                await Assert.ThrowsAsync<IOException>(() => second);
                Assert.False(overlay.IsVisible); Assert.True(content.IsHitTestVisible);
                var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var closing = host.RunAsync("正在打开文件…", () => pending.Task);
                window.Close(); pending.SetResult(); await closing;
                Assert.False(overlay.IsVisible); Assert.False(host.IsRunning);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CachedReaderAlsoRunsOffTheUiThread()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LoadingFeedbackTests));
        await session.Dispatch(async () =>
        {
            using var workspace = new WorkspaceCoordinator(new OpticContext(Optic.CreateCookeTriplet()));
            var uiThread = Environment.CurrentManagedThreadId; var readerThread = uiThread;
            var optic = Optic.CreateCookeTriplet();
            var documents = new OpticalDocumentService(workspace, (_, _) =>
            {
                readerThread = Environment.CurrentManagedThreadId;
                return Task.FromResult(new LoadedOpticalDocument(optic, [optic], 0));
            }, (_, _, _) => Task.CompletedTask);
            await documents.OpenAsync(Path.Combine(Path.GetTempPath(), "cached-loading.staropt"));
            Assert.NotEqual(uiThread, readerThread);
            Assert.EndsWith("cached-loading.staropt", documents.CurrentPath);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MainWindowFileEntryShowsFeedbackAndReleasesItAfterRealOpen()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LoadingFeedbackTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke");
            var path = files.Path("loading.staropt"); await app.Documents.SaveAsync(path); app.Documents.NewBlank();
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var saves = 0;
            var documents = DispatchProxy.Create<IOpticalDocumentService, DelegatingProxy>();
            ((DelegatingProxy)(object)documents).Handler = (method, args) =>
            {
                if (method.Name == nameof(IOpticalDocumentService.SaveAsync)) saves++;
                return method.Name == nameof(IOpticalDocumentService.OpenAsync) ? DelayedOpen() : method.Invoke(app.Documents, args);
            };
            async Task DelayedOpen() { await release.Task; await app.Documents.OpenAsync(path); }
            var application = DispatchProxy.Create<IWorkbenchApplication, DelegatingProxy>();
            ((DelegatingProxy)(object)application).Handler = (method, args) => method.Name == "get_Documents" ? documents : method.Invoke(app, args);
            var main = new MainWindow(new AppSettings(), application, new WorkspaceSessionStore(files.Path("workspace")));
            var ready = false; main.StartupCompleted += (_, _) => ready = true;
            try
            {
                main.Show();
                for (var i = 0; i < 300 && !ready; i++) { await Task.Delay(10); Tick(main); }
                Assert.True(ready);
                var open = (Task)typeof(MainWindow).GetMethod("OpenWorkbenchFileAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, [path])!;
                await Task.Delay(650); Tick(main);
                Assert.True(WindowLoadingOperations.IsRunning(main));
                Assert.True(main.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoadingOverlay").IsVisible);
                main.KeyPress(Key.S, RawInputModifiers.Control, PhysicalKey.None, null);
                main.KeyRelease(Key.S, RawInputModifiers.Control, PhysicalKey.None, null);
                Tick(main); Assert.Equal(0, saves);
                if (Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_LOADING_CAPTURE_DIR") is { } directory)
                {
                    Directory.CreateDirectory(directory);
                    using var image = main.CaptureRenderedFrame(); Assert.NotNull(image);
                    image.Save(Path.Combine(directory, "main-window-opening.png"), PngBitmapEncoderOptions.Default);
                }
                release.SetResult(); await open;
                for (var i = 0; i < 300 && WindowLoadingOperations.IsRunning(main); i++) { await Task.Delay(10); Tick(main); }
                Assert.False(WindowLoadingOperations.IsRunning(main));
                Assert.Equal(path, app.Documents.CurrentPath);
            }
            finally { release.TrySetResult(); main.Close(); }
        }, CancellationToken.None);
    }

    public class DelegatingProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!, args);
    }
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class DocumentOpenModeTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<global::OpticalSystemDesign.App.App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Fact]
    public async Task FileOpenSelectsThePopulatedWorkspaceAndLeavesItIntactOnFailure()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(DocumentOpenModeTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke");
            var lens = files.Path("lens.staropt");
            await app.Documents.SaveAsync(lens);
            var scene = files.Path("native.staropt");
            using (var writer = WorkbenchApplication.Create("blank"))
            {
                writer.NonSequential.AddObject(NonSequentialObjectKind.SourceRay);
                writer.NonSequential.AddObject(NonSequentialObjectKind.DetectorRectangle);
                await writer.Documents.SaveAsync(scene);
            }
            var settings = new AppSettings { Language = "zh-CN" };
            var window = new MainWindow(settings, app, new WorkspaceSessionStore(files.Path("sessions")));
            var ready = false;
            window.StartupCompleted += (_, _) => ready = true;
            Task Open(string path) => (Task)typeof(MainWindow).GetMethod("OpenWorkbenchFileAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [path])!;
            async Task Settle()
            {
                for (var i = 0; i < 300; i++)
                {
                    await Task.Delay(10);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    if (ready && !WindowLoadingOperations.IsRunning(window)) return;
                }
                Assert.Fail("Desktop did not finish opening the document.");
            }

            try
            {
                window.Show();
                await Settle();
                Assert.Equal(OpticalWorkbenchMode.Sequential, app.Modes.CurrentMode);
                await Open(scene);
                await Settle();
                Assert.Equal(2, app.NonSequential.GetDocument().Objects.Count);
                Assert.Equal(OpticalWorkbenchMode.NonSequential, app.Modes.CurrentMode);
                Assert.Contains(Path.GetFileName(scene), window.Title);
                Assert.Contains("非序列模式", window.Title);
                Assert.Contains(window.GetVisualDescendants(), node => node is Avalonia.Controls.TextBlock
                    { Text: { } text } && text.Contains("2 个对象") && text.Contains("波长"));
                Assert.Contains(window.GetVisualDescendants(), node => node is NonSequentialObjectEditorPanel);
                Assert.False(app.Documents.GetSnapshot().IsDirty);

                await Assert.ThrowsAnyAsync<IOException>(() => Open(files.Path("missing.staropt")));
                await Settle();
                Assert.Equal(scene, app.Documents.CurrentPath);
                Assert.Equal(OpticalWorkbenchMode.NonSequential, app.Modes.CurrentMode);

                await Open(lens);
                await Settle();
                Assert.Equal(OpticalWorkbenchMode.Sequential, app.Modes.CurrentMode);
                Assert.Contains(window.GetVisualDescendants(), node => node is LensEditorPanel);
                Assert.DoesNotContain(window.GetVisualDescendants(), node => node is NonSequentialObjectEditorPanel);
                Assert.False(app.Documents.GetSnapshot().IsDirty);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

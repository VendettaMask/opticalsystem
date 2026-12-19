using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Platform.Storage;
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
    public async Task SaveAsCanCancelOrSwitchToACopyWithoutChangingTheOriginal()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(DocumentOpenModeTests));
        await session.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("cooke");
            var original = files.Path("Lens.v1.staropt");
            var copy = files.Path("Lens.v2.staropt");
            await app.Documents.SaveAsync(original);
            var before = await File.ReadAllBytesAsync(original);
            var window = new MainWindow(new AppSettings(), app, new WorkspaceSessionStore(files.Path("sessions")));
            try
            {
                var picker = DispatchProxy.Create<IStorageProvider, AnalysisImageExportTests.StorageProxy>();
                var proxy = (AnalysisImageExportTests.StorageProxy)(object)picker;
                var file = DispatchProxy.Create<IStorageFile, AnalysisImageExportTests.StorageProxy>();
                ((AnalysisImageExportTests.StorageProxy)(object)file).Handler = method =>
                    method.Name == "get_Path" ? new Uri(copy) : null;
                int calls = 0;
                proxy.Handler = method => method.Name switch
                {
                    "TryGetFolderFromPathAsync" => Task.FromResult<IStorageFolder?>(null),
                    "SaveFilePickerAsync" => Task.FromResult<IStorageFile?>(++calls == 1 ? null : file),
                    _ => throw new InvalidOperationException(method.Name)
                };
                proxy.Arguments = args =>
                {
                    var options = Assert.IsType<FilePickerSaveOptions>(Assert.Single(args!));
                    Assert.StartsWith("Lens.v1", options.SuggestedFileName);
                    Assert.EndsWith(".staropt", options.SuggestedFileName);
                    Assert.NotEqual(Path.GetFileName(original), options.SuggestedFileName);
                    Assert.True(options.ShowOverwritePrompt);
                };
                app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { Label = "trial" });
                Assert.False(await window.TrySaveProjectAsync(picker, saveAs: true));
                Assert.Equal(original, app.Documents.CurrentPath);
                Assert.True(app.Documents.GetSnapshot().IsDirty);
                Assert.True(await window.TrySaveProjectAsync(picker, saveAs: true));
                Assert.Equal(copy, app.Documents.CurrentPath);
                Assert.False(app.Documents.GetSnapshot().IsDirty);
                app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { Label = "revised" });
                Assert.True(await window.TrySaveProjectAsync(picker));
                Assert.Equal(2, calls);
                Assert.Equal(before, await File.ReadAllBytesAsync(original));
                using var reader = WorkbenchApplication.Create("blank");
                await reader.Documents.OpenAsync(copy);
                Assert.Equal("revised", reader.Prescription.GetSurfaces()[1].Label);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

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
            void CheckSaveButtons()
            {
                var buttons = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToArray();
                Assert.Single(buttons, b => AutomationProperties.GetAutomationId(b) == "ribbon-save");
                Assert.Single(buttons, b => AutomationProperties.GetAutomationId(b) == "ribbon-save-as");
            }

            try
            {
                window.Show();
                await Settle();
                Assert.Equal(OpticalWorkbenchMode.Sequential, app.Modes.CurrentMode);
                CheckSaveButtons();
                await Open(scene);
                await Settle();
                Assert.Equal(2, app.NonSequential.GetDocument().Objects.Count);
                Assert.Equal(OpticalWorkbenchMode.NonSequential, app.Modes.CurrentMode);
                CheckSaveButtons();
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

                const string prescription = "MODE SEQ\nENPD 2\nSURF 0\nDISZ INFINITY\nSURF 1\nSTOP\nDISZ 5\nSURF 2\n";
                foreach (var (fileName, header) in new[]
                {
                    ("[MS-L7](10X大NA大视场).ZMX", ""),
                    ("Objective v2.1.zmx", "NAME Internal lens title\n")
                })
                {
                    var path = files.Path(fileName);
                    await File.WriteAllTextAsync(path, header + prescription);
                    await Open(path);
                    await Settle();
                    Assert.Equal($"{fileName} - 顺序模式 - Optical System Design", window.Title);
                    var title = Assert.Single(window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>(),
                        text => text.Name == "MainWindowTitle");
                    Assert.Equal(window.Title, title.Text);
                }
                Assert.Equal("Internal lens title", app.Documents.GetSnapshot().Name);
                app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { Label = "Stop" });
                await Settle();
                Assert.Equal("Objective v2.1.zmx * - 顺序模式 - Optical System Design", window.Title);

                await Open(lens);
                await Settle();
                Assert.Equal(OpticalWorkbenchMode.Sequential, app.Modes.CurrentMode);
                Assert.Equal($"{app.Documents.GetSnapshot().Name} - 顺序模式 - Optical System Design", window.Title);
                Assert.Contains(window.GetVisualDescendants(), node => node is LensEditorPanel);
                Assert.DoesNotContain(window.GetVisualDescendants(), node => node is NonSequentialObjectEditorPanel);
                Assert.False(app.Documents.GetSnapshot().IsDirty);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}

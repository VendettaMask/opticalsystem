using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace IndependentAcceptance;

internal static class UiTests
{
    public static void HeadlessMainWindowCreatesAnIsolatedWorkspace()
    {
        var workspace = Path.Combine(Path.GetTempPath(),
            $"opticalsystem-independent-ui-{Guid.NewGuid():N}", "workspace");
        try
        {
            using var session = HeadlessUnitTestSession.StartNew(
                typeof(global::OpticalSystemDesign.App.App));
            session.Dispatch(() =>
            {
                var settings = new AppSettings
                {
                    Language = "zh-CN", Theme = "Light",
                    WindowWidth = 1280, WindowHeight = 800
                };
                using var application = WorkbenchApplication.Create("cooke");
                var constructor = typeof(MainWindow).GetConstructor(
                    BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new[] { typeof(AppSettings), typeof(IWorkbenchApplication), typeof(WorkspaceSessionStore) },
                    null);
                Check.True(constructor is not null,
                    "MainWindow exposes the isolated (settings, application, session-store) constructor");
                var window = (MainWindow)constructor!.Invoke(
                    new object?[] { settings, application, new WorkspaceSessionStore(workspace) });
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Check.True(window.IsVisible, "headless MainWindow becomes visible");
                    Check.True(window.Bounds.Width > 0 && window.Bounds.Height > 0,
                        "headless MainWindow has a non-empty laid-out size");
                    Check.True(window.GetVisualDescendants().Count() > 100,
                        "headless MainWindow builds a nontrivial visual tree");
                    Check.True(window.Title?.Contains("Optical System Design", StringComparison.Ordinal) == true,
                        "headless MainWindow keeps its product title");
                }
                finally
                {
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }, CancellationToken.None).GetAwaiter().GetResult();
        }
        finally
        {
            var root = Directory.GetParent(workspace)!.FullName;
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    public static void HeadlessUndoRibbonRevertsAPrescriptionEdit()
    {
        var workspace = Path.Combine(Path.GetTempPath(),
            $"opticalsystem-independent-ui-undo-{Guid.NewGuid():N}", "workspace");
        try
        {
            using var session = HeadlessUnitTestSession.StartNew(
                typeof(global::OpticalSystemDesign.App.App));
            session.Dispatch(() =>
            {
                var settings = new AppSettings
                {
                    Language = "zh-CN", Theme = "Light",
                    WindowWidth = 1280, WindowHeight = 800
                };
                using var application = WorkbenchApplication.Create("cooke");
                var constructor = typeof(MainWindow).GetConstructor(
                    BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new[] { typeof(AppSettings), typeof(IWorkbenchApplication), typeof(WorkspaceSessionStore) },
                    null)!;
                var window = (MainWindow)constructor.Invoke(
                    new object?[] { settings, application, new WorkspaceSessionStore(workspace) });
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var original = application.Prescription.GetSurfaces()[1];
                    var editedRadius = original.Radius + 3d;
                    application.Prescription.UpdateSurface(original with { Radius = editedRadius });
                    Dispatcher.UIThread.RunJobs();
                    Check.Near(editedRadius, application.Prescription.GetSurfaces()[1].Radius, 1e-12,
                        "test prescription edit reaches the live application state");
                    var undo = window.GetVisualDescendants().OfType<Button>()
                        .First(button => AutomationProperties.GetAutomationId(button) == "ribbon-undo");
                    Check.True(undo.IsEnabled,
                        "undo ribbon button becomes enabled after a real prescription edit");
                    undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    Check.Near(original.Radius, application.Prescription.GetSurfaces()[1].Radius, 1e-12,
                        "clicking the real undo ribbon button restores the previous surface radius");
                }
                finally
                {
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }, CancellationToken.None).GetAwaiter().GetResult();
        }
        finally
        {
            var root = Directory.GetParent(workspace)!.FullName;
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}

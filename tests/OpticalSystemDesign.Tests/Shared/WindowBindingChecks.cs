using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Logging;
using Avalonia.Threading;

namespace OpticalSystemDesign.Tests;

internal static class WindowBindingChecks
{
    internal static Task CheckBindings(Func<Window, Task> run) => CheckBindings(async () =>
    {
        var window = new Window { Width = 1280, Height = 780 };
        try { await run(window); }
        finally { if (window.IsVisible) window.Close(); }
    });

    internal static async Task CheckBindings(Func<Task> run)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            var previous = Logger.Sink;
            var capture = new BindingWarnings();
            Logger.Sink = capture;
            try
            {
                await run();
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(capture.Messages);
            }
            finally
            {
                Logger.Sink = previous;
            }
        }, CancellationToken.None);
    }

    internal static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private sealed class BindingWarnings : ILogSink
    {
        internal List<string> Messages { get; } = [];
        public bool IsEnabled(LogEventLevel level, string area) => area == LogArea.Binding && level >= LogEventLevel.Warning;
        public void Log(LogEventLevel level, string area, object? source, string template) =>
            Log(level, area, source, template, []);
        public void Log(LogEventLevel level, string area, object? source, string template, params object?[] values)
        {
            if (IsEnabled(level, area))
                Messages.Add($"{source?.GetType().Name} {template} {string.Join(" ", values)}");
        }
    }
}

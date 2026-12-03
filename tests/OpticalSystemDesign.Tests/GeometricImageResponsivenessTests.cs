using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using Xunit.Abstractions;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class GeometricImageResponsivenessTests(ITestOutputHelper output)
{
    [Fact]
    public async Task AllSavedMillionRayDiodeImagesCompleteAndRenderTogether()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(GeometricImageWindowTests));
        await session.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create();
            var example = SequentialExampleCatalog.Examples.Single(x => Path.GetFileNameWithoutExtension(x.FilePath)
                .Equals("Diode source simulation", StringComparison.OrdinalIgnoreCase));
            await app.Documents.OpenAsync(example.FilePath);
            var saved = Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout)
                .Where(x => x.Kind == "Geometric Image Analysis").ToArray();
            Assert.Equal(3, saved.Length);
            var panels = saved.Select(s => new AnalysisPanel(app.Analyses, app.Visualization, app.Documents,
                app.Events, new AppSettings(), s.Kind, initialSettings: s.Descriptor([]).Settings, rememberSettings: false)).ToArray();
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*") };
            for (var i = 0; i < panels.Length; i++) { Grid.SetColumn(panels[i], i); grid.Children.Add(panels[i]); }
            var window = new Window { Content = grid, Width = 1500, Height = 700 };
            try
            {
                // Start explicitly before attaching, so no automatic duplicate run is scheduled.
                var clock = Stopwatch.StartNew();
                var runs = panels.Select(p => p.RunForGuiCaptureAsync()).ToArray();
                window.Show();
                var heartbeats = 0;
                var lastTick = clock.Elapsed;
                var longestGap = TimeSpan.Zero;
                var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) =>
                {
                    longestGap = TimeSpan.FromTicks(Math.Max(longestGap.Ticks, (clock.Elapsed - lastTick).Ticks));
                    lastTick = clock.Elapsed; heartbeats++;
                });
                timer.Start();
                try { Assert.All(await Task.WhenAll(runs).WaitAsync(TimeSpan.FromMinutes(2)), Assert.True); }
                finally { timer.Stop(); }
                output.WriteLine($"Three full saved traces and result setup: {clock.Elapsed.TotalSeconds:F3} s; UI heartbeats: {heartbeats}");
                output.WriteLine($"Longest UI heartbeat gap: {longestGap.TotalSeconds:F3} s");
                Assert.True(heartbeats > 0);
                for (var i = 0; i < panels.Length; i++)
                {
                    var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panels[i])!;
                    Assert.Equal(Dto.AnalysisOutcome.Success, view.Outcome);
                    var expectedPixels = i == 0 ? 500 : 1000;
                    Assert.Equal(expectedPixels * expectedPixels, Assert.Single(view.Series).Points.Count);
                    Assert.Same(view.Series[0], Assert.Single(Assert.Single(view.PlotPanes).Series));
                    var started = clock.Elapsed;
                    using var image = panels[i].CapturePlotImage();
                    Assert.NotNull(image);
                    output.WriteLine($"Pane {i + 1}, {expectedPixels}² pixels, original drawing export: {(clock.Elapsed - started).TotalSeconds:F3} s");
                    Assert.True(clock.Elapsed - started < TimeSpan.FromSeconds(5), "A detector image must not submit one drawing primitive per pixel.");
                    var path = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_GIA_CAPTURE_DIR");
                    if (!string.IsNullOrEmpty(path))
                    {
                        Directory.CreateDirectory(path);
                        image.Save(Path.Combine(path, $"diode-{i + 1}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                output.WriteLine($"Complete: {clock.Elapsed.TotalSeconds:F3} s");
            }
            finally { window.Close(); foreach (var panel in panels) panel.Dispose(); }
        }, CancellationToken.None);
    }

    private static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) =>
        (pane.Windows ?? []).Concat((pane.Children ?? []).SelectMany(Windows));
}

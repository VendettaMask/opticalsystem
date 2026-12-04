using System.Globalization;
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
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class SurfaceShapeExampleWindowTests
{
    [Fact]
    public void NoPackagedSurfaceWindowRemainsAnUnsupportedPlaceholder()
    {
        var count = 0;
        foreach (var example in SequentialExampleCatalog.Examples)
            foreach (var window in Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout))
            {
                Assert.False(window.Kind == "unavailable" && window.Title?.StartsWith("Surface ", StringComparison.Ordinal) == true,
                    example.RelativePath + ": " + window.Title);
                if (window.Kind is "Surface Sag" or "Surface Curvature" or "Surface Phase")
                {
                    Assert.Equal(WorkspaceDocumentTypes.Analysis, window.Descriptor([]).TypeId);
                    count++;
                }
            }
        Assert.Equal(9, count);
    }

    [Theory]
    [InlineData("Reflection hologram", "Surface Sag", 1, 65, "表面")]
    [InlineData("Grid Sag Example", "Surface Sag", 2, 129, "伪彩色")]
    [InlineData("Grid Sag Example", "Surface Sag", 3, 129, "伪彩色")]
    [InlineData("Grid sag surface", "Surface Sag", 2, 257, "表面")]
    [InlineData("Irregular surface", "Surface Sag", 3, 65, "反相灰度")]
    [InlineData("Irregular surface", "Surface Curvature", 3, 65, "伪彩色")]
    public async Task EachSavedShapeWindowComputesItsOwnActualSurface(string name, string kind, int surface, int sampling, string display)
    {
        var example = Example(name);
        var saved = Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout)
            .Single(w => w.Kind == kind && w.Settings!["SurfaceIndex"] == surface.ToString(CultureInfo.InvariantCulture));
        var descriptor = saved.Descriptor([]);
        Assert.Equal(WorkspaceDocumentTypes.Analysis, descriptor.TypeId);
        Assert.Equal(sampling.ToString(), descriptor.Settings!["Sampling"]); Assert.Equal(display, descriptor.Settings["DisplayAs"]);
        using var app = WorkbenchApplication.Create(); await app.Documents.OpenAsync(example.FilePath);
        var revision = app.Events.Revision;
        var result = await app.Analyses.RunAsync(new(saved.Id!.Value, 1, saved.Kind, descriptor.Settings));
        Assert.Equal(revision, app.Events.Revision);
        Assert.True(result.View.Outcome == Dto.AnalysisOutcome.Success, result.View.OutcomeReason);
        var series = Assert.Single(result.View.Series); Assert.Equal(sampling * sampling, series.Points.Count);
        if (kind == "Surface Sag")
        {
            var configurations = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(example.FilePath);
            var index = int.TryParse(descriptor.Settings["Configuration"], out var configuration) ? configuration - 1 : configurations.ActiveConfigurationIndex;
            var optic = configurations.Configurations[index];
            var geometry = optic.SurfaceGroup.Items[surface].Geometry;
            Assert.Equal(Dto.AnalysisAxisUnit.Millimeter, series.ValueUnit);
            foreach (var p in series.Points.Where(p => double.IsFinite(p.Value!.Value)))
                Assert.InRange(p.Value!.Value - geometry.Sag(p.X, p.Y), -1e-10, 1e-10);
            if (name == "Reflection hologram") Assert.All(result.View.Table!.Rows, row => Assert.Equal("0", row[2]));
            else if (name == "Grid Sag Example" && surface == 2)
            {
                var grid = Assert.IsType<GridSagGeometry>(geometry);
                Assert.Equal(.019, grid.Points[12].Sag, 12); // Original central GARR node.
                Assert.Equal(.019, series.Points.Single(p => p.X == 0 && p.Y == 0).Value!.Value, 12);
            }
            if (geometry is GridSagGeometry)
                Assert.All(series.Points.Where(p => !double.IsFinite(geometry.Sag(p.X, p.Y))), p => Assert.True(double.IsNaN(p.Value!.Value)));
            if (name == "Grid Sag Example")
            {
                var grid = Assert.IsType<GridSagGeometry>(geometry);
                var step = (series.Points.Max(p => p.X) - series.Points.Min(p => p.X)) / (sampling - 1);
                var coverage = series.Points.Where(p => double.IsFinite(p.Value!.Value)).Max(p => Math.Abs(p.X - grid.DecenterX));
                Assert.True(coverage >= (grid.Columns - 1) * grid.SpacingX / 2 - 2 * step,
                    "The saved grid must not collapse to a tiny automatic-aperture fallback.");
            }
        }
        else
        {
            Assert.Equal("X", descriptor.Settings["Orientation"]);
            Assert.Equal(Dto.AnalysisAxisUnit.InverseMillimeter, series.ValueUnit);
            Assert.Contains(series.Points, p => p.Value is double v && double.IsFinite(v) && Math.Abs(v) > 1e-5);
        }
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task AllRestoredShapeWindowsRenderAndExport(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create(); var window = new Window { Width = 1000, Height = 850 };
            try
            {
                foreach (var name in new[] { "Reflection hologram", "Grid Sag Example", "Grid sag surface", "Irregular surface" })
                {
                    var example = Example(name); await app.Documents.OpenAsync(example.FilePath);
                    var sample = SequentialExampleWorkspace.ForDocument(example.FilePath)!;
                    Assert.DoesNotContain(Windows(sample.Layout), w => w.Kind == "unavailable" && w.Title?.StartsWith("Surface ", StringComparison.Ordinal) == true);
                    foreach (var saved in Windows(sample.Layout).Where(w => w.Kind is "Surface Sag" or "Surface Curvature"))
                    {
                        using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
                            new AppSettings(), saved.Kind, initialSettings: saved.Descriptor([]).Settings, rememberSettings: false);
                        window.Content = panel; window.Show(); Tick(window);
                        Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                        var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                        Assert.True(view.Outcome == Dto.AnalysisOutcome.Success, view.OutcomeReason);
                        Assert.True(Assert.Single(panel.GetVisualDescendants().OfType<WavefrontSurfaceControl>()).HasRenderableGrid);
                        using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                        var output = Environment.GetEnvironmentVariable("OPTICAL_SURFACE_SHAPE_EXAMPLE_CAPTURE_DIR");
                        var stem = theme + "-" + name + "-" + saved.Kind + "-S" + saved.Settings!["SurfaceIndex"];
                        if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); image.Save(Path.Combine(output, stem + "-export.png"), PngBitmapEncoderOptions.Default); }
                        foreach (var size in new[] { (1000, 850), (460, 560) })
                        {
                            window.Width = size.Item1; window.Height = size.Item2; Tick(window);
                            if (!string.IsNullOrEmpty(output))
                            {
                                using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
                                frame.Save(Path.Combine(output, stem + "-" + size.Item1 + ".png"), PngBitmapEncoderOptions.Default);
                            }
                        }
                    }
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }
    private static SequentialExample Example(string name) => SequentialExampleCatalog.Examples.Single(x => Path.GetFileNameWithoutExtension(x.FilePath).Equals(name, StringComparison.OrdinalIgnoreCase));
    private static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) => (pane.Windows ?? []).Concat((pane.Children ?? []).SelectMany(Windows));
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

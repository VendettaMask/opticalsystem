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
using OpticalSystemDesign.Core.Materials;
using Dto = OpticalSystemDesign.Application.Contracts;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class GrinProfileExampleWindowTests
{
    [Theory]
    [InlineData("zh-CN", "梯度折射率分布", "最小折射率（0 为自动）")]
    [InlineData("en-US", "GRIN Profile", "Minimum index (0 = auto)")]
    [InlineData("ja-JP", "屈折率分布", "最小屈折率（0 = 自動）")]
    public async Task ActualEmbeddedLabelsFollowAllThreeLanguages(string language, string title, string limit)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            try
            {
                UiLocalization.Apply(language);
                Assert.Equal(title, UiLocalization.Text("梯度折射率分布"));
                Assert.Equal(limit, UiLocalization.Text("最小折射率（0 为自动）"));
            }
            finally { UiLocalization.Apply(previous); }
            return Task.CompletedTask;
        }, CancellationToken.None);
    }

    [Fact]
    public void AllEightOriginalGrinWindowsHaveCanonicalDescriptorsAndRetainTheirIdsAndSuffixes()
    {
        var all = SequentialExampleCatalog.Examples.SelectMany(e => Windows(SequentialExampleWorkspace.ForDocument(e.FilePath)!.Layout)).ToArray();
        Assert.Equal(464, all.Length);
        Assert.DoesNotContain(all, w => w.Kind == "unavailable" && w.Title?.StartsWith("Grin Profile", StringComparison.OrdinalIgnoreCase) == true);
        var profiles = all.Where(w => w.Kind == "GRIN Profile").ToArray(); Assert.Equal(8, profiles.Length);
        Assert.All(profiles, w => { Assert.NotNull(w.Id); Assert.Equal(WorkspaceDocumentTypes.Analysis, w.Descriptor([]).TypeId); });
        Assert.Equal(8, profiles.Select(w => w.Id).Distinct().Count());
        Assert.Equal(3, profiles.Count(w => w.Suffix == "2")); Assert.Single(profiles, w => w.Suffix == "3");
        Assert.Equal("1.2", profiles.Single(w => w.Id == Guid.Parse("678d84ca-4707-4d59-99df-2c79bdf89690")).Settings!["FixedZ"]);
        var y = profiles.Single(w => w.Id == Guid.Parse("b6a2dfa0-6eae-4cdd-8aee-fec9a7965cd3"));
        Assert.Equal("0.25", y.Settings!["FixedX"]); Assert.Equal("0.0", y.Settings["FixedZ"]);
    }

    [Theory]
    [InlineData("Grid GRIN")]
    [InlineData("Selfoc lens")]
    [InlineData("GRIN interconnect")]
    [InlineData("Optical interconnect")]
    public async Task EachSavedWindowComputesItsOwnLocalMaterialWithoutEditingTheDocument(string name)
    {
        var example = Example(name); var optic = await new ZemaxZmxImporter().ImportFileAsync(example.FilePath);
        using var app = WorkbenchApplication.Create(); await app.Documents.OpenAsync(example.FilePath);
        var revision = app.Events.Revision;
        foreach (var saved in Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout).Where(w => w.Kind == "GRIN Profile"))
        {
            var settings = saved.Descriptor([]).Settings!;
            var result = await app.Analyses.RunAsync(new(saved.Id!.Value, 1, saved.Kind, settings));
            Assert.True(result.View.Outcome == Dto.AnalysisOutcome.Success, result.View.OutcomeReason);
            Assert.Equal(revision, app.Events.Revision);
            var series = Assert.Single(result.View.Series); Assert.Equal(201, series.Points.Count);
            Assert.Equal(Dto.AnalysisAxisQuantity.RefractiveIndex, series.YQuantity);
            Assert.Equal(Dto.AnalysisAxisUnit.Dimensionless, series.YUnit); Assert.Equal(Dto.AnalysisAxisUnit.Millimeter, series.XUnit);
            Assert.NotEmpty(result.View.ReportText); Assert.Equal(series.Points.Count, result.View.Table!.Rows.Count);
            var material = Assert.IsType<GradientIndexMaterial>(optic.SurfaceGroup.Items[int.Parse(settings["SurfaceIndex"])].MaterialAfter);
            var wavelength = optic.Wavelengths[int.Parse(settings["WavelengthNumber"]) - 1].Nanometers;
            Assert.Equal(Number(settings, "MinimumCoordinate"), series.Points[0].X, 13);
            Assert.Equal(Number(settings, "MaximumCoordinate"), series.Points[^1].X, 13);
            foreach (var p in series.Points)
            {
                var position = new Vector3D(settings["Axis"] == "X" ? p.X : Number(settings, "FixedX"),
                    settings["Axis"] == "Y" ? p.X : Number(settings, "FixedY"), settings["Axis"] == "Z" ? p.X : Number(settings, "FixedZ"));
                var expected = material.Profile is GridGradientIndexProfile grid ? grid.InterfaceRefractiveIndex(position, wavelength)
                    : material.RefractiveIndex(position, wavelength);
                Assert.Equal(expected, p.Y, 12);
            }
            // The actual Z sections of the radial-only interconnect materials
            // are constant. Do not invent axial variation to make a plot curved.
            if (settings["Axis"] != "Z") Assert.True(series.Points.Max(p => p.Y) - series.Points.Min(p => p.Y) > 1e-6);
        }
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task AllEightProfilesRenderAndExportThroughTheStandardAnalysisWindow(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            Assert.Equal(language == "en-US" ? "GRIN Profile" : "梯度折射率分布", UiLocalization.Text("梯度折射率分布"));
            using var app = WorkbenchApplication.Create(); var window = new Window { Width = 1000, Height = 850 };
            try
            {
                foreach (var name in new[] { "Grid GRIN", "Selfoc lens", "GRIN interconnect", "Optical interconnect" })
                {
                    var example = Example(name); await app.Documents.OpenAsync(example.FilePath);
                    foreach (var saved in Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout).Where(w => w.Kind == "GRIN Profile"))
                    {
                        using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new AppSettings(), saved.Kind,
                            initialSettings: saved.Descriptor([]).Settings, rememberSettings: false);
                        window.Content = panel; window.Show(); Tick(window);
                        Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                        var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                        Assert.True(view.Outcome == Dto.AnalysisOutcome.Success, view.OutcomeReason);
                        var plot = Assert.Single(panel.GetVisualDescendants().OfType<AnalysisPlotControl>());
                        Assert.Equal(201, Assert.Single(plot.Series).Points.Count);
                        using var image = panel.CapturePlotImage(); Assert.NotNull(image);
                        var output = Environment.GetEnvironmentVariable("OPTICAL_GRIN_PROFILE_CAPTURE_DIR"); var stem = theme + "-" + name + "-" + saved.Settings!["Axis"];
                        if (!string.IsNullOrEmpty(output)) { Directory.CreateDirectory(output); image.Save(Path.Combine(output, stem + "-export.png"), PngBitmapEncoderOptions.Default); }
                        foreach (var size in new[] { (1000, 850), (460, 560) })
                        {
                            window.Width = size.Item1; window.Height = size.Item2; Tick(window);
                            if (!string.IsNullOrEmpty(output))
                            { using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame); frame.Save(Path.Combine(output, stem + "-" + size.Item1 + ".png"), PngBitmapEncoderOptions.Default); }
                        }
                    }
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    private static double Number(IReadOnlyDictionary<string, string> settings, string key) => double.Parse(settings.GetValueOrDefault(key, "0"), CultureInfo.InvariantCulture);
    private static SequentialExample Example(string name) => SequentialExampleCatalog.Examples.Single(e => Path.GetFileNameWithoutExtension(e.FilePath).Equals(name, StringComparison.OrdinalIgnoreCase));
    private static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) => (pane.Windows ?? []).Concat((pane.Children ?? []).SelectMany(Windows));
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

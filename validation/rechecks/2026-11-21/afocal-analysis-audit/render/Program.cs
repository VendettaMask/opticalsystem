using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Tests;

var root = Path.GetFullPath(args[0]);
var source = Path.GetFullPath(args[1]);
var finiteMatrixOnly = args.Length > 2 && args[2] == "finite-matrix";
Directory.CreateDirectory(root);
Environment.SetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_SETTINGS_DIRECTORY", Path.Combine(root, ".settings"));
var captures = new List<object>();
using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
await session.Dispatch(async () =>
{
    using var app = WorkbenchApplication.Create();
    await app.Documents.OpenAsync(source);
    foreach (var (theme, language, width, analysis) in new[] {
        ("Light", UiLocalization.Chinese, 1440, "Huygens PSF"),
        ("Dark", UiLocalization.English, 1100, "Huygens PSF"),
        ("Isekai", UiLocalization.English, 1000, "Huygens PSF"),
        ("Light", UiLocalization.Japanese, 900, "Huygens PSF"),
        ("Light", UiLocalization.Chinese, 1100, "Huygens PSF Cross Section"),
        ("Light", UiLocalization.Chinese, 1100, "Huygens MTF"),
        ("Light", UiLocalization.Chinese, 1100, "PSF"),
        ("Light", UiLocalization.Chinese, 1100, "Through Focus"),
        ("Light", UiLocalization.Chinese, 1100, "Matrix Spot Diagram"),
        ("Light", UiLocalization.Chinese, 1100, "Image Simulation") }
        .Where(item => !finiteMatrixOnly || item.Item4 == "Matrix Spot Diagram"))
    {
        ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
        UiLocalization.Apply(language);
        using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events,
            new AppSettings { Theme = theme }, analysis,
            initialSettings: new Dictionary<string, string> { ["PupilSampling"] = "16", ["ImageSampling"] = "32",
                ["WavelengthNumber"] = "1", ["FieldNumber"] = "1", ["ImageDeltaMicrometers"] = ".01",
                ["Sampling"] = "32", ["RayDensity"] = "2", ["FocusPlaneCount"] = "3",
                ["RelativeIllumination"] = "false", ["FourierSamplingMode"] = "Fixed" });
        var run = (Task<bool>)typeof(AnalysisPanel).GetMethod("RunForGuiCaptureAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(panel, null)!;
        Assert.True(await run);
        var view = (AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
        if (analysis == "Image Simulation") Assert.Equal(AnalysisOutcome.NotApplicable, view.Outcome);
        else Assert.Equal(AnalysisOutcome.Success, view.Outcome);
        if (analysis == "Huygens PSF")
        {
            var summary = Assert.IsType<PsfImageSummaryDto>(view.PsfImageSummary);
            Assert.Equal(AnalysisAxisUnit.Milliradian, summary.CoordinateUnit);
            Assert.True(summary.Extent > 0);
        }
        var stem = analysis.Replace(' ', '-') + "-" + theme + "-" + language;
        var window = new Window { Width = width, Height = 960, Content = panel };
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            using (var bitmap = new RenderTargetBitmap(new PixelSize(width, 960), new Vector(96, 96)))
            {
                bitmap.Render(window); bitmap.Save(Path.Combine(root, stem + "-live.png"), PngBitmapEncoderOptions.Default);
            }
            if (analysis != "Image Simulation")
                using (var bitmap = panel.CapturePlotImage()) AnalysisPanel.SavePlotImage(bitmap, Path.Combine(root, stem + "-export.png"));
            var axes = panel.GetLogicalDescendants().OfType<WavefrontSurfaceControl>().Select(p => new { p.XAxisLabel, p.YAxisLabel }).ToArray();
            if (analysis is "PSF" or "Huygens PSF") Assert.All(axes, p => Assert.Contains("mrad", p.XAxisLabel));
            captures.Add(new { analysis, theme, language, width, outcome = view.Outcome.ToString(), axes, view.PsfImageSummary,
                text = panel.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)).ToArray() });
        }
        finally { window.Close(); }
    }
}, CancellationToken.None);
File.WriteAllText(Path.Combine(root, "capture-summary.json"), JsonSerializer.Serialize(captures, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Captured {captures.Count} real panels; actual plot exports and domain assertions completed.");

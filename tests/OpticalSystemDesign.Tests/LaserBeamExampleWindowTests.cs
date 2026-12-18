using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class LaserBeamExampleWindowTests
{
    [Fact]
    public void EverySavedGaussianAndFiberWindowUsesACanonicalDescriptorAndOriginalParameters()
    {
        var all = SequentialExampleCatalog.Examples.SelectMany(e => Windows(SequentialExampleWorkspace.ForDocument(e.FilePath)!.Layout)).ToArray();
        Assert.Equal(464, all.Length);
        Assert.DoesNotContain(all, w => w.Kind == "unavailable" && (w.Title?.Contains("Gaussian", StringComparison.Ordinal) == true || w.Title?.Contains("Fiber Coupling", StringComparison.Ordinal) == true));
        var gaussian = Assert.Single(all, w => w.Kind == "Paraxial Gaussian Beam Data");
        Assert.Equal(Guid.Parse("1a53d454-70ee-4bc5-b171-950deadbaddb"), gaussian.Id);
        Assert.Equal("0.005", gaussian.Settings!["EmbeddedWaist"]); Assert.Equal("-0.872049", gaussian.Settings["SurfaceOneToWaist"]);
        Assert.Equal("2", gaussian.Settings["WavelengthNumber"]); Assert.Equal("3", gaussian.Settings["SurfaceIndex"]);
        var fibers = all.Where(w => w.Kind == "Fiber Coupling").ToArray(); Assert.Equal(6, fibers.Length);
        Assert.All(fibers, w => { Assert.Equal(WorkspaceDocumentTypes.Analysis, w.Descriptor([]).TypeId); Assert.Equal("64", w.Settings!["Sampling"]); Assert.Equal("false", w.Settings["IgnoreSource"]); });
        Assert.Single(fibers, w => w.Settings!.ContainsKey("_ImportedFiberOption132"));
        var commands = WorkbenchAnalysisCatalog.RibbonMenus.Single(m => m.Group == "激光与光纤").CommandIds;
        Assert.Contains("analysis-gaussian-beam", commands); Assert.Contains("analysis-fiber-coupling", commands);
    }

    [Theory]
    [InlineData("Light", "zh-CN")]
    [InlineData("Dark", "en-US")]
    public async Task SavedTextAnalysesRenderActualResultsAtWideAndNarrowSizes(string theme, string language)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage; ThemeApplicationService.Apply(Avalonia.Application.Current!, theme); UiLocalization.Apply(language);
            using var app = WorkbenchApplication.Create(); var window = new Window { Width = 1000, Height = 850 };
            var output = Environment.GetEnvironmentVariable("OPTICAL_LASER_ANALYSIS_CAPTURE_DIR");
            try
            {
                foreach (var name in new[] { "Selfoc lens", "2 Ball lens interconnect", "Ball coupling", "Conic interconnect", "GRIN interconnect", "Optical interconnect" })
                {
                    var example = SequentialExampleCatalog.Examples.Single(e => Path.GetFileNameWithoutExtension(e.FilePath).Equals(name, StringComparison.OrdinalIgnoreCase));
                    await app.Documents.OpenAsync(example.FilePath); var revision = app.Events.Revision;
                    foreach (var saved in Windows(SequentialExampleWorkspace.ForDocument(example.FilePath)!.Layout).Where(w => w.Kind is "Paraxial Gaussian Beam Data" or "Fiber Coupling"))
                    {
                        using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new AppSettings(), saved.Kind,
                            initialSettings: saved.Descriptor([]).Settings, rememberSettings: false);
                        window.Content = panel; window.Show(); Tick(window); Assert.True(await panel.RunForGuiCaptureAsync()); Tick(window);
                        var view = (Dto.AnalysisViewDto)typeof(AnalysisPanel).GetField("_view", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
                        Assert.Equal(revision, app.Events.Revision); Assert.Equal(Dto.AnalysisPresentationKind.TextReport, view.PresentationKind);
                        if (saved.Settings!.ContainsKey("_ImportedFiberOption132"))
                        { Assert.Equal(Dto.AnalysisOutcome.Unavailable, view.Outcome); Assert.Contains("原保存的光纤选项", view.OutcomeReason); Assert.Null(view.Table); }
                        else
                        {
                            Assert.True(view.Outcome == Dto.AnalysisOutcome.Success, view.OutcomeReason);
                            Assert.NotEmpty(view.Table!.Rows);
                            var report = panel.GetVisualDescendants().OfType<TextBox>().First(t => t.IsReadOnly && (t.Text?.Contains(saved.Kind == "Fiber Coupling" ? UiLocalization.Text("总耦合效率") : UiLocalization.Text("光束半径 (mm)"), StringComparison.Ordinal) == true));
                            Assert.NotEmpty(report.Text!);
                            if (language == "en-US") Assert.DoesNotContain(report.Text!, c => c is >= '\u4e00' and <= '\u9fff');
                        }
                        foreach (var size in new[] { (1000, 850), (460, 560) })
                        {
                            window.Width = size.Item1; window.Height = size.Item2; Tick(window);
                            if (!string.IsNullOrEmpty(output))
                            {
                                Directory.CreateDirectory(output); using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
                                frame.Save(Path.Combine(output, theme + "-" + name + "-" + saved.Kind + "-" + size.Item1 + ".png"), PngBitmapEncoderOptions.Default);
                                File.WriteAllText(Path.Combine(output, theme + "-" + name + "-" + saved.Kind + ".txt"), view.ReportText);
                            }
                        }
                    }
                }
            }
            finally { window.Close(); UiLocalization.Apply(previous); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("zh-CN", "近轴高斯光束数据", "单模光纤耦合")]
    [InlineData("en-US", "Paraxial Gaussian Beam Data", "Single-mode fiber coupling")]
    [InlineData("ja-JP", "近軸ガウシアンビームデータ", "単一モード光ファイバー結合")]
    public async Task ActualEmbeddedTitlesTranslateInEveryLanguage(string language, string gaussian, string fiber)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(SurfaceAnalysisWindowTests));
        await session.Dispatch(() =>
        {
            var previous = UiLocalization.CurrentLanguage;
            try
            {
                UiLocalization.Apply(language); Assert.Equal(gaussian, UiLocalization.Text("近轴高斯光束数据")); Assert.Equal(fiber, UiLocalization.Text("单模光纤耦合"));
                if (language == "en-US") Assert.Equal("Beam: Embedded fundamental mode", UiLocalization.AnalysisReport("光束：嵌入基模"));
            }
            finally { UiLocalization.Apply(previous); }
            return Task.CompletedTask;
        }, CancellationToken.None);
    }
    private static IEnumerable<ExampleWorkspaceWindow> Windows(ExampleWorkspacePane pane) => (pane.Windows ?? []).Concat((pane.Children ?? []).SelectMany(Windows));
    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
}

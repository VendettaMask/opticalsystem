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
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialPstPanelTests
{
    [Fact]
    public async Task ActualPstResultUsesNativeAccessibleTablesAcrossThemesLanguagesAndNarrowWindows()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(AnalysisResultBookTabsTests));
        await session.Dispatch(async () =>
        {
            var oldLanguage = UiLocalization.CurrentLanguage;
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            var id = app.NonSequential.AddObject(NonSequentialObjectKind.DetectorRectangle);
            int number = app.NonSequential.GetDocument().Objects.Select((o, i) => (o.Id, Number: i + 1)).Single(o => o.Id == id).Number;
            var result = await app.Analyses.RunAsync(new(Guid.NewGuid(), 1, NonSequentialPstScanAnalysis.Key,
                new Dictionary<string, string>
                {
                    ["DetectorNumber"] = number.ToString(),
                    ["EntranceZ"] = "-1",
                    ["EntranceRadius"] = "1",
                    ["ThetaEnd"] = "30",
                    ["Rays"] = "64",
                    ["RefinePeak"] = "false"
                }));
            Assert.Equal(OpticalSystemDesign.Application.Contracts.AnalysisOutcome.Success, result.View.Outcome);
            try
            {
                foreach (string theme in new[] { "Light", "Dark", "Isekai", "Pixel", "Lumen" })
                    foreach (string language in new[] { "zh-CN", "en-US", "ja-JP" })
                    {
                        ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
                        UiLocalization.Apply(language);
                        using var panel = new AnalysisPanel(app.Analyses, app.Visualization, app.Documents, app.Events, new(), NonSequentialPstScanAnalysis.Key);
                        typeof(AnalysisPanel).GetField("_initialRunRequested", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, true);
                        panel.PresentResult(result.View, app.Documents.GetSnapshot(), new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.FromHours(8)));
                        var window = new Window { Width = 1200, Height = 850, Content = panel };
                        void Tick()
                        {
                            for (int i = 0; i < 3; i++) { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
                        }
                        void Capture(string name)
                        {
                            var folder = Environment.GetEnvironmentVariable("NSC_PST_CAPTURE")
                                ?? Path.Combine(AppContext.BaseDirectory, "nsc-pst-captures");
                            Directory.CreateDirectory(folder);
                            using var bitmap = window.CaptureRenderedFrame();
                            Assert.NotNull(bitmap);
                            bitmap.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
                        }
                        try
                        {
                            window.Show(); Tick();
                            var tabs = panel.GetVisualDescendants().OfType<AnalysisResultTabs>().Single();
                            Assert.Equal(3, tabs.Items.Count);
                            tabs.SelectedIndex = 0; Tick();
                            if (theme == "Light" && language == "zh-CN")
                            {
                                Capture("light-zh-plot");
                                using var one = panel.CapturePlotImage(1);
                                using var two = panel.CapturePlotImage(2);
                                Assert.Equal(one.PixelSize.Width * 2, two.PixelSize.Width);
                                Assert.Equal(one.PixelSize.Height * 2, two.PixelSize.Height);
                            }
                            tabs.SelectedIndex = 1; Tick();
                            var sections = panel.GetVisualDescendants().OfType<TabControl>()
                                .Single(t => !ReferenceEquals(t, tabs) && t.Items.Count == 4);
                            foreach (var section in sections.Items.Cast<TabItem>())
                            {
                                sections.SelectedItem = section; Tick();
                                var grid = Assert.IsType<DataGrid>(section.Content);
                                Assert.True(grid.Bounds.Width > 100);
                                Assert.True(grid.Bounds.Height > 50);
                                Assert.NotEmpty(grid.ItemsSource.Cast<object>());
                            }
                            if (theme == "Dark" && language == "en-US") Capture("dark-en-stability");
                            window.Width = 620; window.Height = 480; Tick();
                            Assert.True(sections.Bounds.Width <= window.ClientSize.Width);
                            Assert.True(sections.Bounds.Height > 50);
                            Assert.Equal(4, sections.GetVisualDescendants().OfType<TabItem>().Count());
                            if (theme == "Pixel" && language == "ja-JP") Capture("pixel-ja-narrow");
                        }
                        finally { window.Close(); }
                    }
            }
            finally { UiLocalization.Apply(oldLanguage); ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light"); }
        }, CancellationToken.None);
    }
}

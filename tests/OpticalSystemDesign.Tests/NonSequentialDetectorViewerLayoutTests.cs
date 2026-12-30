using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialDetectorViewerLayoutTests
{
    [Theory]
    [InlineData("Light", "zh-CN", 1160, 800)]
    [InlineData("Dark", "en-US", 920, 700)]
    [InlineData("Pixel", "zh-CN", 580, 610)]
    [InlineData("Lumen", "ja-JP", 1020, 740)]
    [InlineData("Isekai", "en-US", 1200, 810)]
    public async Task DetectorSheetAndSettingsShareTheAnalysisWorkspace(string theme, string language, int width, int height)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await session.Dispatch(async () =>
        {
            var previous = UiLocalization.CurrentLanguage;
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.Apply(language);
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create("blank");
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                {
                    var id = app.NonSequential.AddObject(NonSequentialObjectKind.SourceRay);
                    var row = app.NonSequential.GetDocument().Objects.Single(o => o.Id == id);
                    app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(row) with { X = x * 1.6, Y = y * 1.6, Z = 0 });
                }
            var detector = app.NonSequential.AddObject(NonSequentialObjectKind.DetectorRectangle);
            var d = app.NonSequential.GetDocument().Objects.Single(o => o.Id == detector);
            app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(d) with
            {
                Z = 10,
                Parameters = new DetectorRectangleParameters(10, 10, 50, 50, true, true)
            });
            using var panel = new NonSequentialDetectorViewerPanel(app.NonSequential, app.NonSequentialAnalysis, app.Documents);
            var window = new Window { Content = panel, Width = width, Height = height };
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            T Find<T>(string name) where T : Control => panel.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
            void Click(string name) { Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
            void Capture(string name)
            {
                if (Environment.GetEnvironmentVariable("OPTICAL_DETECTOR_CAPTURE") is not { } path) return;
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
                bitmap.Render(window);
                bitmap.Save(Path.Combine(path, $"{theme}-{name}.png"), PngBitmapEncoderOptions.Default);
            }
            try
            {
                window.Show(); Tick(); await panel.RefreshViewAsync(); Tick();
                var settings = Find<Border>("DetectorSettings");
                var tabs = Find<AnalysisResultTabs>("DetectorResults");
                Assert.False(settings.IsVisible);
                Assert.Equal(Avalonia.Controls.Dock.Bottom, tabs.TabStripPlacement);
                Assert.Equal(4, tabs.ItemCount);
                Assert.True(Find<TextBlock>("DetectorEmpty").IsEffectivelyVisible);
                Capture("empty");
                await app.NonSequentialAnalysis.TraceAsync(new(NonSequentialTraceOutputMode.RayDatabase));
                Tick(); await panel.RefreshViewAsync(); Tick();
                var plot = panel.GetVisualDescendants().OfType<AnalysisPlotControl>().Single(c => c.IsEffectivelyVisible);
                Assert.Equal(25, Assert.Single(plot.Series).Points.Count(p => p.Value > 0));
                Assert.Contains(panel.GetVisualDescendants().OfType<Control>(), c => c.Name == "AnalysisCompanyLogo");
                var sheet = panel.GetVisualDescendants().OfType<UniformDiagramPage>().Single();
                var size = sheet.Bounds;
                Assert.False(sheet.HasOverflow);
                sheet.ValidateForExport();
                Capture("plot");
                Click("DetectorSettingsButton");
                Assert.True(settings.IsEffectivelyVisible);
                Assert.Equal(size, sheet.Bounds);
                Assert.InRange(settings.Bounds.Width, 1, Math.Min(552, panel.Bounds.Width - 24));
                var ok = Find<Button>("DetectorOk");
                Assert.InRange(ok.TranslatePoint(default, window)!.Value.Y + ok.Bounds.Height, 1, height + 1);
                Capture("settings");
                var data = settings.GetVisualDescendants().OfType<ComboBox>().Single(c =>
                    AutomationProperties.GetName(c) == "探测器数据类型" || AutomationProperties.GetName(c) == UiLocalization.Text("探测器数据类型"));
                Assert.InRange(data.Bounds.Width, 125, 190);
                if (theme == "Light")
                {
                    window.Width = 450;
                    Tick();
                    Assert.True(settings.Bounds.Width <= panel.Bounds.Width - 24);
                    Assert.False(settings.GetVisualDescendants().OfType<ScrollViewer>().First().AllowAutoHide);
                    Assert.True(data.Bounds.Width > 210);
                    Assert.InRange(ok.TranslatePoint(default, window)!.Value.Y + ok.Bounds.Height, 1, height + 1);
                    Capture("narrow-settings");
                    window.Width = width;
                    Tick();
                    Assert.Equal(size, sheet.Bounds);
                }
                Find<CheckBox>("DetectorAutoApply").IsChecked = false;
                var original = data.SelectedItem;
                data.SelectedItem = NonSequentialDetectorDataType.PixelPower;
                Assert.NotEmpty(plot.Series);
                Click("DetectorCancel");
                Assert.False(settings.IsVisible);
                Assert.Equal(original, data.SelectedItem);
                Click("DetectorSettingsButton");
                var map = settings.GetVisualDescendants().OfType<ComboBox>()
                    .Single(c => c.Items.Contains(AnalysisColorMap.Jet));
                map.SelectedItem = AnalysisColorMap.Jet;
                Assert.False(plot.UseSeriesColorMap);
                Click("DetectorApply");
                for (var i = 0; i < 150 && plot.Series.Count == 0; i++) { await Task.Delay(20); Tick(); }
                Assert.Equal(AnalysisColorMap.Jet, Assert.Single(plot.Series).ColorMap);
                Assert.True(plot.UseSeriesColorMap);
                Click("DetectorOk");
                Assert.False(settings.IsVisible);
                Capture("rainbow");
                tabs.SelectedIndex = 1; Tick();
                var grid = Find<DataGrid>("DetectorPixels");
                Assert.Equal(512, grid.ItemsSource!.Cast<object>().Count());
                Capture("data");
                tabs.SelectedIndex = 2; Tick();
                Assert.Contains("50 × 50", Find<TextBox>("DetectorReport").Text);
                Capture("report");
                tabs.SelectedIndex = 3; Tick();
                var profile = panel.GetVisualDescendants().OfType<AnalysisPlotControl>().Single(c => c.IsEffectivelyVisible);
                Assert.Equal(50, Assert.Single(profile.Series).Points.Count);
                Capture("profile");
                tabs.SelectedIndex = 0; Tick();
                Assert.True(plot.IsEffectivelyVisible);
                Assert.False(settings.IsVisible);
                var current = app.NonSequentialAnalysis.GetCurrentSession()!;
                var saved = files.Path("comparison.starrdb");
                File.Copy(current.RayDatabasePath, saved);
                Click("DetectorSettingsButton");
                panel.SelectDatabaseFile(saved);
                await panel.RefreshViewAsync(); Tick();
                Assert.Equal(1, Find<ComboBox>("DetectorDatabase").SelectedIndex);
                Assert.Equal(25, Assert.Single(plot.Series).Points.Count(p => p.Value > 0));
                Assert.Equal(current.Id, app.NonSequentialAnalysis.GetCurrentSession()!.Id);
                Click("DetectorOk");
                tabs.SelectedIndex = 2; Tick();
                Assert.Contains("comparison.starrdb", Find<TextBox>("DetectorReport").Text);
                tabs.SelectedIndex = 0; Tick();
                Click("DetectorSettingsButton");
                Find<ComboBox>("DetectorDatabase").SelectedIndex = 0;
                Click("DetectorCancel");
                Assert.Equal(1, Find<ComboBox>("DetectorDatabase").SelectedIndex);
            }
            finally
            {
                window.Close();
                ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
                UiLocalization.Apply(previous);
            }
        }, CancellationToken.None);
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Manufacturing;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class ManufacturabilityPanelLayoutTests
{
    public static AppBuilder BuildAvaloniaApp()
    {
        var capture = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_MANUFACTURING_CAPTURE_DIR"));
        var builder = AppBuilder.Configure<global::OpticalSystemDesign.App.App>();
        if (capture) builder.UseSkia();
        return builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = !capture });
    }

    [Theory]
    [InlineData("Light", "zh-CN", 1440, 900, 13)]
    [InlineData("Dark", "en-US", 1280, 800, 13)]
    [InlineData("Light", "ja-JP", 680, 760, 18)]
    public async Task DfmLinksTheSelectedLensToBothPlotsAndClearsOldResults(
        string theme, string language, int width, int height, double size)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ManufacturabilityPanelLayoutTests));
        await session.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.InstallGlobalHooks();
            UiLocalization.Apply(language);
            DisplayTypography.Configure(new AppSettings { FontSize = size });
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new ManufacturabilityPanel(app.Prescription, app.Events);
            var window = new Window { Width = width, Height = height, Content = panel };
            try
            {
                window.Show();
                Tick(window);
                var view = Named<LensDfmView>(panel, "LensDfmView");
                await view.CurrentAssessment;
                Tick(window);
                var list = Named<ListBox>(view, "DfmLensList");
                var combo = Named<ComboBox>(view, "DfmCompactSelector");
                var table = Named<DataGrid>(view, "DfmResults");
                var od = Named<NumericUpDown>(view, "DfmDiameter");
                Assert.True(list.ItemCount >= 2);
                Assert.Equal(width >= 990, list.IsVisible);
                Assert.NotEqual(list.IsVisible, combo.IsVisible);
                var original = app.Prescription.GetSurfaces().Select(s => s.MechanicalSemiDiameter).ToArray();
                Capture(window, $"dfm-open-{theme}-{language}-{width}.png");
                if (list.IsVisible) list.SelectedIndex = 1;
                else combo.SelectedIndex = 1;
                Tick(window);
                Assert.Equal(1, combo.SelectedIndex);
                Assert.Equal(1, list.SelectedIndex);
                combo.SelectedIndex = 0;
                var element = OpticalManufacturingModel.BuildElements(app.Prescription.GetSurfaces())[0];
                var requested = (decimal)(2 * Math.Max(element.FrontSurface.SemiDiameter, element.BackSurface.SemiDiameter)) + 0.3m;
                od.Value = requested;
                Assert.False(Named<Button>(view, "DfmCsv").IsEnabled);
                Named<Button>(view, "DfmReassess").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await view.CurrentAssessment;
                Tick(window);
                Assert.Equal(requested, od.Value);
                Assert.Equal(original, app.Prescription.GetSurfaces().Select(s => s.MechanicalSemiDiameter));
                Assert.True(Named<Button>(view, "DfmCsv").IsEnabled);
                var section = Named<LensDfmPlot>(view, "DfmSection");
                var curve = Named<LensDfmPlot>(view, "DfmThickness");
                Assert.True(section.Bounds.Height > 120 && curve.Bounds.Height > 120);
                Assert.Equal(width < 720, curve.TranslatePoint(default, view)!.Value.Y > section.TranslatePoint(default, view)!.Value.Y + 50);
                var filter = Named<ComboBox>(view, "DfmFilter");
                Assert.NotEmpty(table.ItemsSource.Cast<object>());
                Capture(window, $"dfm-{theme}-{language}-{width}.png");
                if (width >= 990)
                {
                    window.MouseMove(curve.TranslatePoint(new Point(curve.Bounds.Width * 0.6, curve.Bounds.Height / 2), window)!.Value);
                    Tick(window);
                    Assert.True(curve.HighlightedRadius > 0);
                    Assert.Equal(curve.HighlightedRadius, section.HighlightedRadius);
                    window.MouseMove(new Point(1, 1));
                    var row = table.GetVisualDescendants().OfType<DataGridRow>()
                        .First(r => r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("r = ") == true));
                    table.SelectedItem = row.DataContext;
                    Tick(window);
                    Assert.True(section.HighlightedRadius > 0);
                    Assert.Equal(section.HighlightedRadius, curve.HighlightedRadius);
                    Capture(window, $"dfm-linked-{theme}-{language}-{width}.png", 1.5);
                }
                filter.SelectedIndex = 2;
                Tick(window);
                Assert.True(table.ItemsSource.Cast<object>().Count() > 20);
                if (width < 720)
                {
                    var scroll = Named<ScrollViewer>(view, "DfmDetailScroll");
                    scroll.Offset = new Vector(0, scroll.Extent.Height);
                    Tick(window);
                    Capture(window, $"dfm-rows-{theme}-{language}-{width}.png");
                }
                UiLocalization.Apply(language == "en-US" ? "zh-CN" : "en-US");
                Tick(window);
                Assert.Equal(requested, od.Value);
                app.Documents.NewBlank();
                Tick(window);
                await view.CurrentAssessment;
                Tick(window);
                Assert.True(Named<TextBlock>(view, "DfmEmpty").IsVisible);
                Assert.False(Named<Button>(view, "DfmCsv").IsEnabled);
                Assert.Equal(0, list.ItemCount);
            }
            finally
            {
                window.Close();
                DisplayTypography.Configure(new AppSettings());
                UiLocalization.Apply(UiLocalization.Chinese);
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("Light", "zh-CN", 1440, 960, 13)]
    [InlineData("Dark", "en-US", 1440, 960, 13)]
    [InlineData("Light", "ja-JP", 680, 760, 18)]
    public async Task LayoutKeepsEveryMetricAndFindingAndReflowsAtNarrowWidths(
        string theme, string language, int width, int height, double fontSize)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ManufacturabilityPanelLayoutTests));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, theme);
            UiLocalization.InstallGlobalHooks();
            UiLocalization.Apply(language);
            DisplayTypography.Configure(new AppSettings { FontSize = fontSize });
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new ManufacturabilityPanel(app.Prescription, app.Events);
            var window = new Window { Width = width, Height = height, Content = panel };
            try
            {
                window.Show();
                Tick(window);
                Named<TabControl>(panel, "ManufacturingPages").SelectedIndex = 1;
                Tick(window);
                var report = OpticalManufacturingModel.Evaluate(app.Prescription.GetSurfaces(), new ManufacturabilitySettings());
                Assert.Equal(report.GeometryMetrics.Count, Named<DataGrid>(panel, "ManufacturingMetrics").ItemsSource.Cast<object>().Count());
                Assert.Equal(report.Findings.Count, Cards(panel).Length);
                Assert.Equal(report.Elements.Count.ToString(), Named<TextBlock>(panel, "ManufacturingElementCount").Text);
                Assert.Equal(report.WarningCount.ToString(), Named<TextBlock>(panel, "ManufacturingWarningCount").Text);
                if (language == UiLocalization.English)
                {
                    var displayed = Named<DataGrid>(panel, "ManufacturingMetrics").ItemsSource.Cast<ManufacturabilityGeometryMetric>().ToArray();
                    Assert.Contains(displayed, item => item.Item == "Mechanical diameter");
                    Assert.DoesNotContain(Cards(panel).SelectMany(card => card.GetVisualDescendants()).OfType<SelectableTextBlock>(),
                        text => text.Text?.Contains("建议不小于", StringComparison.Ordinal) == true);
                }
                var metrics = Named<Border>(panel, "ManufacturingMetricSection");
                var findings = Named<Border>(panel, "ManufacturingFindingSection");
                var metricsPosition = metrics.TranslatePoint(default, panel)!.Value;
                var findingsPosition = findings.TranslatePoint(default, panel)!.Value;
                if (width >= 1120)
                {
                    Assert.True(findingsPosition.X >= metricsPosition.X + metrics.Bounds.Width);
                    var note = Named<TextBlock>(panel, "ManufacturingScreeningNote");
                    Assert.True(note.TranslatePoint(default, panel)!.Value.Y + note.Bounds.Height <= panel.Bounds.Height);
                }
                else
                    Assert.True(findingsPosition.Y >= metricsPosition.Y + metrics.Bounds.Height);
                Assert.True(metrics.Bounds.Width > 0 && metrics.Bounds.Height >= 300);
                Assert.True(findings.Bounds.Width > 0 && findings.Bounds.Height > 200);
                var action = Named<Button>(panel, "ReevaluateManufacturing");
                Assert.Contains("accent", action.Classes);
                var actionPosition = action.TranslatePoint(default, panel)!.Value;
                Assert.True(actionPosition.X + action.Bounds.Width <= panel.Bounds.Width);
                Capture(window, $"manufacturability-{theme}-{language}-{width}.png");
                if (width < 1120)
                {
                    var scroll = Named<ScrollViewer>(panel, "ManufacturingPageScroll");
                    scroll.Offset = new Vector(0, scroll.Extent.Height);
                    Tick(window);
                    Capture(window, $"manufacturability-{theme}-{language}-{width}-findings.png");
                }
            }
            finally
            {
                window.Close();
                DisplayTypography.Configure(new AppSettings());
                UiLocalization.Apply(UiLocalization.Chinese);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReassessmentAndDocumentSwitchUpdateCardsWithoutStaleCounts()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ManufacturabilityPanelLayoutTests));
        await session.Dispatch(() =>
        {
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new ManufacturabilityPanel(app.Prescription, app.Events);
            var window = new Window { Width = 1440, Height = 960, Content = panel };
            try
            {
                window.Show(); Tick(window);
                Named<TabControl>(panel, "ManufacturingPages").SelectedIndex = 1;
                Tick(window);
                Named<NumericUpDown>(panel, "MinimumCenterThickness").Value = 20;
                Named<Button>(panel, "ReevaluateManufacturing").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick(window);
                var expected = OpticalManufacturingModel.Evaluate(app.Prescription.GetSurfaces(),
                    new ManufacturabilitySettings(MinimumCenterThickness: 20));
                Assert.Equal(expected.WarningCount.ToString(), Named<TextBlock>(panel, "ManufacturingWarningCount").Text);
                Assert.Equal(expected.Findings.Count, Cards(panel).Length);
                Assert.True(expected.WarningCount > 0);
                UiLocalization.Apply(UiLocalization.English); Tick(window);
                Assert.Equal(UiLocalization.Text("部分项目需要工艺评审"), Named<TextBlock>(panel, "ManufacturingSummary").Text);
                app.Documents.NewBlank(); Tick(window);
                Assert.Equal("0", Named<TextBlock>(panel, "ManufacturingElementCount").Text);
                Assert.Empty(Cards(panel));
                Assert.Empty(Named<DataGrid>(panel, "ManufacturingMetrics").ItemsSource.Cast<object>());
            }
            finally { window.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    private static Border[] Cards(Control panel) => panel.GetVisualDescendants().OfType<Border>()
        .Where(card => card.Classes.Contains("manufacturing-finding")).ToArray();

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Tick(Window window)
    {
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
    }

    private static void Capture(Window window, string name, double scale = 1)
    {
        var directory = Environment.GetEnvironmentVariable("OPTICAL_SYSTEM_DESIGN_MANUFACTURING_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)(window.Width * scale), (int)(window.Height * scale)),
            new Vector(96 * scale, 96 * scale));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
    }
}

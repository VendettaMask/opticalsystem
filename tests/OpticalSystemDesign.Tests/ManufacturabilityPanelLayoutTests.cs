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
    [InlineData("Light", "zh-CN", 1192, 690, 13)]
    [InlineData("Dark", "en-US", 1440, 960, 13)]
    [InlineData("Light", "ja-JP", 680, 760, 18)]
    public async Task GeometryScreeningKeepsEveryMetricAndMovesThresholdsToSettings(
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
                var pages = Named<TabControl>(panel, "ManufacturingPages");
                Assert.Equal(2, pages.ItemCount);
                foreach (var tab in pages.Items.Cast<TabItem>())
                {
                    Assert.Equal(DisplayTypography.Body, tab.FontSize);
                    Assert.InRange(tab.Bounds.Height, 30, DisplayTypography.Scale(38));
                }
                pages.SelectedIndex = 1;
                Tick(window);
                var report = OpticalManufacturingModel.Evaluate(app.Prescription.GetSurfaces(), new ManufacturabilitySettings());
                var grid = Named<DataGrid>(panel, "ManufacturingMetrics");
                Assert.Equal(report.GeometryMetrics.Count, grid.ItemsSource.Cast<object>().Count());
                Assert.True(grid.Columns.Sum(column => column.ActualWidth) <= grid.Bounds.Width + 1,
                    "The notes column should fit without horizontal scrolling.");
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Control>(), c => c.Name is
                    "ManufacturingSummary" or "ManufacturingFindings" or "ManufacturingFindingSection" or
                    "ManufacturingElementCount" or "ManufacturingPassCount" or "ManufacturingWarningCount" or "ManufacturingErrorCount");
                Assert.Empty(panel.GetVisualDescendants().OfType<NumericUpDown>());
                if (language == UiLocalization.English)
                    Assert.Contains(grid.ItemsSource.Cast<ManufacturabilityGeometryMetric>(), item => item.Item == "Mechanical diameter");
                Assert.True(grid.Bounds.Width >= width - 40);
                Assert.True(grid.Bounds.Height >= height - 170);
                var note = Named<TextBlock>(panel, "ManufacturingScreeningNote");
                Assert.True(note.TranslatePoint(default, panel)!.Value.Y + note.Bounds.Height <= panel.Bounds.Height);
                Assert.Contains("accent", Named<Button>(panel, "ReevaluateManufacturing").Classes);
                var scale = width == 1192 ? 1.75 : 1;
                Capture(window, $"manufacturability-{theme}-{language}-{width}.png", scale);
                var dialog = Settings(panel, window);
                Assert.Equal(5, dialog.GetVisualDescendants().OfType<NumericUpDown>().Count());
                var accept = Named<Button>(dialog, "ManufacturingAccept");
                Assert.True(accept.TranslatePoint(default, dialog)!.Value.Y + accept.Bounds.Height <= dialog.ClientSize.Height);
                Capture(dialog, $"thresholds-{theme}-{language}-{width}.png", scale);
                dialog.Close();
                Tick(window);
                if (width == 1192)
                {
                    window.Width = 680;
                    Tick(window);
                    Assert.InRange(grid.Bounds.Width, 640, 680);
                    window.Width = width;
                    Tick(window);
                    Assert.True(grid.Bounds.Width >= width - 40);
                    Assert.Equal(report.GeometryMetrics.Count, grid.ItemsSource.Cast<object>().Count());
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
    public async Task ThresholdsApplyOnlyOnConfirmationAndNeverChangePrescriptionGeometry()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(ManufacturabilityPanelLayoutTests));
        await session.Dispatch(() =>
        {
            UiLocalization.InstallGlobalHooks();
            UiLocalization.Apply(UiLocalization.Chinese);
            using var app = WorkbenchApplication.Create("cooke");
            using var panel = new ManufacturabilityPanel(app.Prescription, app.Events);
            var window = new Window { Width = 1192, Height = 690, Content = panel };
            try
            {
                window.Show(); Tick(window);
                Named<TabControl>(panel, "ManufacturingPages").SelectedIndex = 1;
                Tick(window);
                var table = Named<DataGrid>(panel, "ManufacturingMetrics");
                ManufacturabilityGeometryMetric[] Rows() => table.ItemsSource.Cast<ManufacturabilityGeometryMetric>().ToArray();
                var original = Rows();
                var first = Settings(panel, window);
                Named<NumericUpDown>(first, "MinimumCenterThickness").Value = 20;
                Click(first, "ManufacturingCancel");
                Tick(window);
                Assert.Equal(original, Rows());

                var dialog = Settings(panel, window);
                var center = Named<NumericUpDown>(dialog, "MinimumCenterThickness");
                Assert.Equal(1m, center.Value);
                center.Text = "";
                Click(dialog, "ManufacturingAccept");
                Tick(dialog);
                Assert.True(Named<TextBlock>(dialog, "ManufacturingInputError").IsVisible);
                center.Value = 20;
                Named<NumericUpDown>(dialog, "MinimumEdgeThickness").Value = 12;
                Named<NumericUpDown>(dialog, "MaximumDiameterThicknessRatio").Value = 5;
                Named<NumericUpDown>(dialog, "MinimumRadiusDiameterRatio").Value = 4;
                Named<NumericUpDown>(dialog, "MaximumEdgeSlope").Value = 1;
                Click(dialog, "ManufacturingAccept");
                Tick(window);
                Assert.Empty(window.OwnedWindows);
                var updated = Rows();
                Assert.Equal(original.Select(r => r.Value), updated.Select(r => r.Value));
                foreach (var limit in new[] { "CT < 20 mm", "ETmin < 12 mm", "D/CT > 5", "|R|/D < 4", "θ > 1°" })
                    Assert.Contains(updated, r => r.LimitHint?.Contains(limit, StringComparison.Ordinal) == true);
                var reopen = Settings(panel, window);
                Assert.Equal(20m, Named<NumericUpDown>(reopen, "MinimumCenterThickness").Value);
                Click(reopen, "ManufacturingDefaults");
                Assert.Equal(1m, Named<NumericUpDown>(reopen, "MinimumCenterThickness").Value);
                reopen.Close();
                Tick(window);
                Click(panel, "ReevaluateManufacturing");
                Assert.Equal(updated, Rows());
                var reset = Settings(panel, window);
                Click(reset, "ManufacturingDefaults");
                Click(reset, "ManufacturingAccept");
                Tick(window);
                Assert.Equal(original, Rows());
                UiLocalization.Apply(UiLocalization.English); Tick(window);
                Assert.Contains(Rows(), row => row.Item == "Mechanical diameter");
                app.Documents.NewBlank(); Tick(window);
                Assert.Empty(Rows());
                Assert.True(Named<TextBlock>(panel, "ManufacturingEmpty").IsVisible);
            }
            finally { window.Close(); UiLocalization.Apply(UiLocalization.Chinese); }
        }, CancellationToken.None);
    }

    private static void Click(Control owner, string name) =>
        Named<Button>(owner, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static ManufacturingSettingsWindow Settings(Control panel, Window owner)
    {
        Click(panel, "ManufacturingSettings");
        Tick(owner);
        var dialog = Assert.Single(owner.OwnedWindows.OfType<ManufacturingSettingsWindow>());
        Tick(dialog);
        return dialog;
    }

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
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)(window.ClientSize.Width * scale), (int)(window.ClientSize.Height * scale)),
            new Vector(96 * scale, 96 * scale));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
    }
}

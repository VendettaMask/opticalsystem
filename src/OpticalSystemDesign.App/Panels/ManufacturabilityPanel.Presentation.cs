using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Manufacturing;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class ManufacturabilityPanel
{
    private readonly TextBlock _empty = new()
    {
        Name = "ManufacturingEmpty",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(20),
        IsVisible = false
    };

    private Control BuildPage()
    {
        var settings = SettingsPanelChrome.CreateToggleButton();
        settings.Name = "ManufacturingSettings";
        settings.Click += OpenSettings;
        var evaluate = new Button
        {
            Name = "ReevaluateManufacturing",
            Content = new LocalIconLabel("manufacturability-review", "重新评估"),
            MinHeight = UiDensity.StandardControlHeight,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Classes = { "accent" }
        };
        evaluate.Click += (_, _) => Refresh();
        var commands = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { settings, evaluate }
        };
        settings.Margin = new Thickness(0, 0, 8, 0);
        var title = new TextBlock
        {
            Text = "几何加工指标",
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 12, 0)
        };
        ToolTip.SetTip(title, UiLocalization.Text("逐元件查看尺寸、面型与边缘几何"));
        var toolbar = new Grid { ColumnDefinitions = new("*,Auto"), Children = { title, commands } };
        Grid.SetColumn(commands, 1);
        var header = new Border
        {
            Padding = new Thickness(12, 6, 8, 6),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = toolbar
        };
        header.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        var body = new Grid { RowDefinitions = new("Auto,*"), Children = { header, _metricGrid, _empty } };
        Grid.SetRow(_metricGrid, 1);
        Grid.SetRow(_empty, 1);
        var metrics = new Border
        {
            Name = "ManufacturingMetricSection",
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Child = body
        };
        metrics.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        metrics.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        _basis.Name = "ManufacturingScreeningNote";
        _basis.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        _basis.FontSize = DisplayTypography.BodySmall;
        _basis.Margin = new Thickness(4, 6, 4, 0);
        var page = new Grid
        {
            RowDefinitions = new("*,Auto"),
            Margin = new Thickness(10, 5, 10, 6),
            Children = { metrics, _basis }
        };
        Grid.SetRow(_basis, 1);
        return page;
    }

    private async void OpenSettings(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (_disposed || TopLevel.GetTopLevel(this) is not Window owner) return;
        var dialog = new ManufacturingSettingsWindow(_settings);
        if (await dialog.ShowDialog<ManufacturabilitySettings?>(owner) is not { } settings || _disposed) return;
        _settings = settings;
        Refresh();
    }

    private void OnLanguageChanged(object? sender, EventArgs args)
    {
        if (!_disposed && _report is { } report)
            PresentReport(report);
    }

    private void PresentReport(ManufacturabilityReport report)
    {
        _metricGrid.ItemsSource = report.GeometryMetrics.Select(metric => metric with
        {
            Item = ManufacturingText(metric.Item),
            Value = ManufacturingText(metric.Value),
            Note = ManufacturingText(metric.Note)
        }).ToArray();
        _empty.IsVisible = report.GeometryMetrics.Count == 0;
        if (!_empty.IsVisible) return;
        _empty.Text = UiLocalization.Text("没有识别到可评估的玻璃元件");
        _empty.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
    }

    private void PresentFailure(string message)
    {
        _empty.Text = message;
        _empty.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        _empty.IsVisible = true;
    }

    private static string ManufacturingText(string source)
    {
        var translated = UiLocalization.Text(source);
        if (translated != source || UiLocalization.CurrentLanguage == UiLocalization.Chinese) return translated;
        return source.Replace("标准面", UiLocalization.Text("标准面"), StringComparison.Ordinal)
            .Replace("超出实数矢高范围", UiLocalization.Text("超出实数矢高范围"), StringComparison.Ordinal);
    }
}

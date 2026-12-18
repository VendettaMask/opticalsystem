using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.StrayLight;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class StrayLightWindow
{
    private readonly DataGrid _origins = Table("stray-origins");
    private readonly StrayLightPlot _route = new(false) { Name = "stray-route", Full = true, MinHeight = 135 };
    private readonly Button _showOrigins = new() { Name = "stray-show-origins", Content = "查看来源光路", IsEnabled = false };
    private readonly TextBlock _routeInfo = Info("stray-route-info");
    private readonly ComboBox _scanDirection = new() { Name = "stray-direction", MinWidth = 148 };
    private bool _syncDirection;
    private sealed record SourceRow(string Name, StrayContribution Source)
    {
        public double Power => Source.Watts;
        public double Pst => Source.Pst;
        public long Hits => Source.Hits;
        public double Wavelength => Source.WavelengthNanometers;
        public double SamplePower => Source.RepresentativeWatts;
    }

    private string SourceName(StrayContribution s)
    {
        if (s.Source == "Other" && s.Origin == StrayOrigin.Mechanical) return Text("其他机械件");
        if (s.Source == "Other" && s.Origin == StrayOrigin.Ghost) return Text("其他鬼像光路");
        if (s.PartNumber is int number && Model?.Parts.FirstOrDefault(p => p.Number == number) is { } part)
            return $"{number}   {PartName(part.Kind)}";
        return s.Origin switch
        {
            StrayOrigin.Ghost => Text("鬼像") + "   " + s.Source.Replace(" -> ", " → "),
            StrayOrigin.OffField => Text("视场外直达光"),
            _ => Text("旁路光")
        };
    }

    private Control BuildScanView()
    {
        Command(_showOrigins, "ray-path-analysis");
        _showOrigins.Click += (_, _) => _tabs.SelectedIndex = 2;
        var top = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { _details, _showOrigins } };
        Grid.SetColumn(_showOrigins, 1);
        return Stack(top, _curve, _rows);
    }

    private Control BuildOrigins()
    {
        _route.BindThemeResource(ForegroundProperty, ThemeResourceBindings.TextPrimary);
        _route.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Surface);
        Column(_origins, "光路来源", "Name");
        var share = new DataGridTemplateColumn
        {
            Width = new DataGridLength(165),
            CellTemplate = new FuncDataTemplate<SourceRow>((_, _) =>
            {
                var fill = new Border { Height = 6, CornerRadius = new(2), HorizontalAlignment = HorizontalAlignment.Left };
                fill.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TextAccent);
                var bar = new Border { Width = 76, Height = 6, CornerRadius = new(2), Child = fill, VerticalAlignment = VerticalAlignment.Center };
                bar.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);
                bar.DataContextChanged += (_, _) => fill.Width = bar.DataContext is SourceRow row ? 76 * Math.Clamp(row.Source.Fraction, 0, 1) : 0;
                var percent = Preserve(new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
                percent.Bind(TextBlock.TextProperty, new Binding("Source.Fraction") { StringFormat = "{0:P2}" });
                Grid.SetColumn(percent, 1);
                return new Grid { ColumnDefinitions = new("76,*"), Margin = new(8, 0), ColumnSpacing = 4, Children = { bar, percent } };
            })
        };
        BindLanguage(share, () => share.Header = Text("杂散功率占比"));
        _origins.Columns.Add(share);
        Column(_origins, "杂散光 (W)", "Power");
        Column(_origins, "PST", "Pst");
        Column(_origins, "杂散命中数", "Hits");
        Column(_origins, "代表光线 (W)", "SamplePower");
        Column(_origins, "波长 (nm)", "Wavelength");
        _origins.SelectionChanged += (_, _) => ShowRoute();
        _scanDirection.SelectionChanged += (_, _) =>
        {
            if (_syncDirection || _scanDirection.SelectedIndex < 0 || _scanDirection.SelectedIndex >= Results.Count) return;
            Selected = Results[_scanDirection.SelectedIndex];
            ShowSelected();
        };
        _routeInfo.VerticalAlignment = VerticalAlignment.Center;
        var bar = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12, Margin = new(12, 5), Children = { _scanDirection, _routeInfo } };
        Grid.SetColumn(_routeInfo, 1);
        var header = Band(bar, ThemeResourceBindings.SubtleSurface, new(0, 1, 0, 1));
        var grid = new Grid { RowDefinitions = new("Auto,3*,2*"), RowSpacing = 4, Children = { header, _route, _origins } };
        Grid.SetRow(_route, 1);
        Grid.SetRow(_origins, 2);
        return grid;
    }

    private IReadOnlyList<DirectionResult>? _scanDirectionRows;
    private void RefreshOrigins(DirectionResult? selected)
    {
        _syncDirection = true;
        try
        {
            if (!ReferenceEquals(_scanDirectionRows, Results))
            {
                _scanDirectionRows = Results;
                _scanDirection.ItemsSource = Results.Select(r => $"θ {r.Theta:G6}°    φ {r.Phi:G6}°").ToArray();
            }
            _scanDirection.IsEnabled = Results.Count > 0;
            _scanDirection.SelectedIndex = selected == null ? -1 : Results.ToList().FindIndex(r => ReferenceEquals(r, selected));
        }
        finally { _syncDirection = false; }
        _showOrigins.IsEnabled = selected?.Sources.Count > 0;
        var previous = (_origins.SelectedItem as SourceRow)?.Source;
        var rows = selected?.Sources.Select(s => new SourceRow(SourceName(s), s)).ToArray() ?? [];
        _origins.ItemsSource = rows;
        _origins.SelectedItem = rows.FirstOrDefault(r => ReferenceEquals(r.Source, previous)) ?? rows.FirstOrDefault();
        ShowRoute();
    }

    private void ShowRoute()
    {
        var row = Selected;
        var source = (_origins.SelectedItem as SourceRow)?.Source;
        _routeInfo.Text = row == null ? Text("请先完成扫描。") :
            source == null ? Text("未采到杂散光，请增加光线数并检查截断功率。") :
            $"{SourceName(source)}   ·   {source.Fraction:P2}   ·   " + Text("显示该组功率最大的到达光线");
        _route.Fit();
        _route.Update(Model, [], row != null && source != null ? row with { Paths = [source.Representative] } : null);
    }
}

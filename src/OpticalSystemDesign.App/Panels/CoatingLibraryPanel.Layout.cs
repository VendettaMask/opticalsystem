using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Laboratories.CoatingDesign;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Modules;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class CoatingLibraryPanel
{
    private Control BuildLayout()
    {
        var browse = BuildBrowser();
        var details = BuildDetails();
        var panes = new ResponsiveTwoPaneGrid(browse, details, "270,10,*", "Auto,8,*", 940)
            { Margin = new(10) };
        panes.SizeChanged += (_, _) =>
        {
            _list.IsVisible = !panes.IsNarrow;
            _picker.IsVisible = panes.IsNarrow;
        };
        var root = new Grid { RowDefinitions = new("*,Auto") };
        root.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace);
        root.Children.Add(_status.WithProgress(panes, T("膜层库")));
        Add(root, _status, 1);
        return root;
    }

    private Control BuildBrowser()
    {
        _source.ItemsSource = new[] { T("全部膜系"), T("当前工程"), T("我的膜层"), T("内置示例") };
        _source.SelectedIndex = 0;
        _picker.IsVisible = false;
        _list.ItemTemplate = new FuncDataTemplate<Choice>((item, _) =>
        {
            if (item is null) return null;
            var name = Label(item.Entry.Name);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.FontWeight = FontWeight.SemiBold;
            var subtitle = Label(item.Subtitle, true);
            subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            var row = new StackPanel { Spacing = 3, MaxWidth = 219, Children = { name, subtitle } };
            ToolTip.SetTip(row, $"{item.Entry.Name}\n{item.Entry.Location}");
            return row;
        });
        var refresh = new Button { Name = "CoatingRefresh", Content = new LocalIconLabel("action-recalculate", T("刷新")) };
        refresh.Click += (_, _) => Reload();
        var import = new Button { Name = "CoatingImport", Content = new LocalIconLabel("file-import", T("导入膜系")) };
        ToolTip.SetTip(import, _library.DirectoryPath);
        import.Click += async (_, _) => await ImportAsync();
        var buttons = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Children = { import, refresh } };
        var search = new ResponsiveTwoPaneGrid(_source, _search, "135,6,*", "Auto,6,Auto", 350);
        var controls = new ResponsiveTwoPaneGrid(search, buttons, "*,8,Auto", "Auto,6,Auto", 620);
        var browser = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 8, Margin = new(9) };
        Add(browser, controls, 0);
        Add(browser, _list, 1);
        Add(browser, _picker, 1);
        return SettingsPanelChrome.CreateCard(browser, default, verticalAlignment: VerticalAlignment.Stretch);
    }

    private Control BuildDetails()
    {
        _description.TextTrimming = TextTrimming.CharacterEllipsis;
        _notice.TextWrapping = TextWrapping.Wrap;
        var heading = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6 };
        heading.Children.Add(new StackPanel { Spacing = 3, Children = { _title, _description } });
        _export.Content = new LocalIconLabel("file-export", T("导出 CSV"));
        Grid.SetColumn(_export, 1);
        heading.Children.Add(_export);
        var scan = new WrapPanel { ItemSpacing = 12, LineSpacing = 5 };
        scan.Children.Add(Field("起始 (nm)", _start));
        scan.Children.Add(Field("终止 (nm)", _end));
        scan.Children.Add(Field("步长 (nm)", _step));
        scan.Children.Add(Field("入射角 (°)", _angle));
        var query = new WrapPanel { ItemSpacing = 8, LineSpacing = 5 };
        query.Children.Add(Field("查询波长 (nm)", _probe));
        query.Children.Add(_system);
        query.Children.Add(_calculate);
        query.Children.Add(Field("偏振", _pol));
        _settings.Children.Add(scan);
        _settings.Children.Add(query);
        _settings.Children.Add(_notice);

        var summary = new WrapPanel { ItemSpacing = 22, LineSpacing = 4, Margin = new(0, 4) };
        for (int i = 0; i < _metrics.Length; i++)
            summary.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, Children = { _curves[i], _metrics[i] }
            });
        Add(_results, summary, 0);
        _tabs.Items.Add(new TabItem { Header = T("光谱"), Content = _plot });
        _tabs.Items.Add(new TabItem { Header = T("逐波长数据"), Content = _data });
        _layerTab.Content = _layers;
        _tabs.Items.Add(_layerTab);
        _tabs.SelectedIndex = 0;
        _data.AttachedToVisualTree += (_, _) =>
        {
            if (_data.SelectedItem is { } selected) _data.ScrollIntoView(selected, null);
        };
        Add(_results, _tabs, 1);
        ConfigureTables();

        var main = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 8, Margin = new(12) };
        Add(main, heading, 0);
        Add(main, _settings, 1);
        Add(main, _results, 2);
        Add(main, _message, 2);
        var scroll = new ScrollViewer { Content = main, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, e) => main.Height = Math.Max(e.NewSize.Height - 24, e.NewSize.Width < 600 ? 640 : 510);
        return SettingsPanelChrome.CreateCard(scroll, default, verticalAlignment: VerticalAlignment.Stretch);
    }

    private static TextBlock Label(string text, bool muted = false)
    {
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        if (muted) label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.MutedText);
        return label;
    }

    private static void Add(Grid grid, Control child, int row)
    {
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    private static StackPanel Field(string name, Control box) =>
        new() { Orientation = Orientation.Horizontal, Spacing = 5, Children = { Label(T(name)), box } };

    private static TextBox Input(string name) => new() { Name = name, Width = name == "CoatingProbe" ? 105 : 84 };

    private static CheckBox Curve(string label, CoatingQuantity q) => new()
    {
        Name = $"CoatingCurve{q}", Content = T(label), IsChecked = q == CoatingQuantity.T, VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Metric(string name) => new()
    {
        Name = $"CoatingReadout{name}", VerticalAlignment = VerticalAlignment.Center, FontSize = DisplayTypography.SectionTitle,
        FontWeight = FontWeight.SemiBold, Foreground = SpectrumPlot.CurveBrush(Enum.Parse<CoatingQuantity>(name))
    };

    private static DataGrid Table(string name) => new()
    {
        Name = name, AutoGenerateColumns = false, IsReadOnly = true, CanUserSortColumns = false,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal
    };

    private static readonly string[] Columns = ["λ (nm)", "T (%)", "R (%)", "A (%)", "Ts (%)", "Tp (%)", "Rs (%)", "Rp (%)", "As (%)", "Ap (%)", "θ (°)"];

    private void ConfigureTables()
    {
        static void Column(DataGrid grid, string title, string property, string? format = null) =>
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = title, Binding = new Binding(property) { StringFormat = format },
                MinWidth = 105, Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        for (var i = 0; i < Columns.Length; i++)
            Column(_data, Columns[i], $"Values[{i}]", i == 0 ? "G10" : "0.0000##");
        _data.Columns.Add(new DataGridTemplateColumn
        {
            Header = T("采样来源"), MinWidth = 105, DisplayIndex = 4,
            CellTemplate = new FuncDataTemplate<CoatingResultRow>((row, _) =>
                row?.Values.Length > Columns.Length ? Label(T(row.Values[^1] == 1 ? "原始采样" : "插值")) : null)
        });
        Column(_layers, T("位置"), nameof(LibraryFilm.Side));
        Column(_layers, T("层号"), nameof(LibraryFilm.Number));
        Column(_layers, T("材料"), nameof(LibraryFilm.Material));
        Column(_layers, T("厚度 (nm)"), nameof(LibraryFilm.ThicknessNm), "0.######");
        Column(_layers, "Δn", nameof(LibraryFilm.IndexOffset), "G8");
        Column(_layers, "Δk", nameof(LibraryFilm.ExtinctionOffset), "G8");
    }

    internal static CoatingResultSnapshot BuildTable(CoatingPolarizedPlotData data, CoatingDefinition definition, CancellationToken token)
    {
        var rows = new CoatingResultRow[data.Average.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = data.Average[i].Power;
            var s = data.S[i].Power;
            var p = data.P[i].Power;
            var nm = data.Average[i].WavelengthNanometers;
            double[] values = [nm, 100 * a.Transmittance, 100 * a.Reflectance, 100 * a.Absorptance,
                100 * s.Transmittance, 100 * p.Transmittance, 100 * s.Reflectance, 100 * p.Reflectance,
                100 * s.Absorptance, 100 * p.Absorptance, data.Angles[0].AngleDegrees];
            rows[i] = new(definition.NativeNm is { } knots
                ? [.. values, Array.BinarySearch(knots, nm) >= 0 ? 1 : 0] : values);
        }
        string[] ids = ["wavelength_nm", "T_percent", "R_percent", "A_percent", "Ts_percent", "Tp_percent",
            "Rs_percent", "Rp_percent", "As_percent", "Ap_percent", "angle_deg"];
        if (definition.NativeNm is null) return new(Columns, ids, new CoatingQuantity?[ids.Length], rows);
        return new([.. Columns, "Source"], [.. ids, "is_source_sample"], new CoatingQuantity?[ids.Length + 1], rows);
    }
}

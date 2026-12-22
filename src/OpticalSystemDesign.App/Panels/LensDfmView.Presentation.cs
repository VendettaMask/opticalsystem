using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using T = OpticalSystemDesign.App.Services.ThemeResourceBindings;
using L = OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class LensDfmView
{
    private static TextBlock Label(string text, string color, bool strong = false)
    {
        var label = new TextBlock
        {
            Text = L.Text(text),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = strong ? FontWeight.SemiBold : FontWeight.Normal
        };
        label.BindThemeResource(TextBlock.ForegroundProperty, color);
        return label;
    }

    private static Button Command(string name, string icon, string text) => new()
    {
        Name = name,
        Content = new LocalIconLabel(icon, text),
        VerticalAlignment = VerticalAlignment.Center,
        MinHeight = 34,
        Margin = new Thickness(0, 2, 8, 5)
    };

    private static NumericUpDown Numeric(string name, decimal min, decimal max) => new()
    {
        Name = name,
        Width = 108,
        Minimum = min,
        Maximum = max,
        Increment = 0.1m,
        FormatString = "0.####",
        MinHeight = 34,
        ClipValueToMinMax = true
    };

    private static Control Field(string caption, Control control)
    {
        AutomationProperties.SetName(control, L.Text(caption));
        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            Margin = new Thickness(0, 2, 16, 5),
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Label(caption, T.TextSecondary), control }
        };
    }

    private static void Put(Grid grid, Control child, int row, int column = 0)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        grid.Children.Add(child);
    }

    private static void AddDock(DockPanel panel, Control control, Avalonia.Controls.Dock dock)
    {
        DockPanel.SetDock(control, dock);
        panel.Children.Add(control);
    }

    private static Border Surface(Control content)
    {
        var box = new Border { Child = content, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
        box.BindThemeResource(Border.BackgroundProperty, T.Surface);
        box.BindThemeResource(Border.BorderBrushProperty, T.Border);
        return box;
    }

    private static Border PlotPanel(string name, Control plot, TextBlock? note = null)
    {
        var panel = new DockPanel();
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(14, 8, 14, 2) };
        header.Children.Add(Label(name, T.TextPrimary, true));
        if (note != null)
        {
            note.HorizontalAlignment = HorizontalAlignment.Right;
            note.FontSize = DisplayTypography.BodySmall;
            Put(header, note, 0, 1);
        }
        AddDock(panel, header, Avalonia.Controls.Dock.Top);
        panel.Children.Add(plot);
        var box = Surface(panel);
        box.CornerRadius = default;
        box.BorderThickness = new Thickness(0, 1, 0, 0);
        box.BindThemeResource(Border.BackgroundProperty, T.PlotBackground);
        return box;
    }

    private static string Identity(LensDfmElementDto lens) =>
        $"L{lens.Number}   {lens.Material}    ·    S{lens.Front} – S{lens.Back}";

    private static string GradeColor(LensDfmElementDto lens) => lens.Grade switch
    {
        "D" => T.TextError,
        "B" or "C" => T.TextWarning,
        "A" when !lens.Preliminary => T.TextSuccess,
        _ => T.TextSecondary
    };

    private static ListBoxItem Item(LensDfmElementDto lens)
    {
        var details = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var material = Label(lens.Material, T.TextPrimary, true);
        material.TextTrimming = TextTrimming.CharacterEllipsis;
        material.TextWrapping = TextWrapping.NoWrap;
        details.Children.Add(material);
        var sub = Label($"L{lens.Number}    S{lens.Front} – S{lens.Back}", T.TextSecondary);
        sub.FontSize = DisplayTypography.BodySmall;
        details.Children.Add(sub);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("42,*,Auto"), Margin = new Thickness(1, 4) };
        var thumbnail = new LensDfmPlot(false, true) { Height = 46, Margin = new Thickness(0, 1, 9, 1) };
        thumbnail.SetLens(lens);
        grid.Children.Add(thumbnail);
        Put(grid, details, 0, 1);
        var badge = Label(lens.Grade ?? "—", GradeColor(lens), true);
        badge.FontSize = DisplayTypography.SectionTitle;
        badge.Margin = new Thickness(6, 0, 2, 0);
        Put(grid, badge, 0, 2);
        var item = new ListBoxItem { Content = grid, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 4) };
        ToolTip.SetTip(item, Identity(lens));
        AutomationProperties.SetName(item, Identity(lens));
        return item;
    }

    private static string Format(double? x) => x is double v && double.IsFinite(v)
        ? v.ToString(v != 0 && Math.Abs(v) < 0.001 ? "0.###E+0" : "0.###", CultureInfo.CurrentCulture) : "—";

    private void Stat(string caption, double? number, string? id = null)
    {
        var color = Current!.Checks.FirstOrDefault(c => c.Id == id && IsRisk(c)) is { } issue ? ColorOf(issue) : T.TextPrimary;
        var value = Label(Format(number), number == null ? T.TextMuted : color, true);
        value.FontSize = DisplayTypography.LargeTitle;
        var unit = Label(number == null ? "" : "mm", T.TextSecondary);
        unit.FontSize = DisplayTypography.BodySmall;
        var title = Label(caption, T.TextSecondary);
        title.FontSize = DisplayTypography.BodySmall;
        var content = new StackPanel
        {
            Spacing = 3,
            Margin = new Thickness(13, 8, 4, 4),
            Children = { title, new WrapPanel { Children = { value, unit } } }
        };
        unit.Margin = new Thickness(5, 4, 0, 0);
        var cell = new Border { Child = content, BorderThickness = new Thickness(_stats.Children.Count == 0 ? 0 : 1, 0, 0, 0) };
        cell.BindThemeResource(Border.BorderBrushProperty, T.Border);
        _stats.Children.Add(cell);
    }

    private static bool IsRisk(LensDfmCheckDto c) => c.State is LensDfmState.Warning or LensDfmState.HighRisk
        or LensDfmState.Critical or LensDfmState.Invalid;
    private static bool IsMissing(LensDfmCheckDto c) => c.State is LensDfmState.Unknown or LensDfmState.Unsupported;
    private static string ColorOf(LensDfmCheckDto c) => c.State switch
    {
        LensDfmState.Critical or LensDfmState.Invalid => T.TextError,
        LensDfmState.HighRisk or LensDfmState.Warning => T.TextWarning,
        LensDfmState.Pass => T.TextSuccess,
        _ => T.TextSecondary
    };

    private sealed record Row(string State, string Item, string Face, string Value, string Limit, string Note,
        string Color, double? Radius);

    private void BuildTable()
    {
        _table.AutoGenerateColumns = false;
        _table.IsReadOnly = true;
        _table.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        _table.HeadersVisibility = DataGridHeadersVisibility.Column;
        _table.BorderThickness = default;
        _table.ColumnHeaderHeight = UiDensity.TableHeaderHeight;
        _table.RowHeight = double.NaN;
        _table.Styles.Add(new Style(s => s.OfType<DataGridRow>())
        {
            Setters = { new Setter(MinHeightProperty, Math.Max(UiDensity.CompactTableRowHeight, DisplayTypography.Scale(35))) }
        });
        _table.Styles.Add(new Style(s => s.OfType<DataGridCell>().Descendant().OfType<TextBlock>())
        {
            Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap),
                new Setter(TextBlock.MarginProperty, new Thickness(8, 5)) }
        });
        _table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "状态",
            Width = new DataGridLength(DisplayTypography.Scale(102)),
            CellTemplate = new FuncDataTemplate<Row>((r, _) =>
            {
                var label = Label(r.State, r.Color, true);
                label.Margin = new Thickness(9, 0);
                return label;
            })
        });
        void Column(string title, string key, double width, bool fill = false) =>
            _table.Columns.Add(new DataGridTextColumn
            {
                Header = title,
                Binding = new Binding(key),
                MinWidth = DisplayTypography.Scale(width),
                Width = fill ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(DisplayTypography.Scale(width))
            });
        Column("检查项目", nameof(Row.Item), 185);
        Column("表面", nameof(Row.Face), 72);
        Column("计算值", nameof(Row.Value), 132);
        Column("参考范围", nameof(Row.Limit), 125);
        Column("说明", nameof(Row.Note), 300, true);
        _table.SelectionChanged += (_, _) =>
        {
            HighlightAt((_table.SelectedItem as Row)?.Radius);
        };
    }

    private void HighlightAt(double? radius)
    {
        var points = Current?.Profile;
        Highlight(radius.HasValue && points?.Count > 0 ? points.MinBy(p => Math.Abs(p.Radius - radius.Value)) : null);
    }

    private void PopulateTable()
    {
        var lens = Current;
        if (lens == null) return;
        var checks = lens.Checks.Where(c => _filter.SelectedIndex switch { 0 => IsRisk(c), 1 => IsMissing(c), _ => true })
            .OrderByDescending(c => c.HardLimit ? 10 : IsRisk(c) ? (int)c.State : IsMissing(c) ? -1 : -2).ToArray();
        _table.ItemsSource = checks.Select(ToRow).ToArray();
        _tableNote.Text = checks.Length == 0 ? L.Text("没有符合条件的项目") :
            checks.Any(c => c.Radius.HasValue) ? L.Text("选择带半径的项目可在图中定位。") : "";
    }

    private static Row ToRow(LensDfmCheckDto c)
    {
        var state = c.State switch
        {
            LensDfmState.Pass => L.Text("正常"),
            LensDfmState.Warning => L.Text("需评审"),
            LensDfmState.HighRisk => L.Text("高风险"),
            LensDfmState.Critical => L.Text("极高风险"),
            LensDfmState.Invalid => L.Text("无效"),
            LensDfmState.Unknown => L.Text("缺少数据"),
            LensDfmState.Unsupported => L.Text("暂不支持"),
            _ => L.Text("不适用")
        };
        var unit = c.Unit switch { "1" or "" => "", "deg" => "°", _ => " " + c.Unit };
        var limit = c.Lower.HasValue && c.Upper.HasValue ? $"{Format(c.Lower)} – {Format(c.Upper)}"
            : c.Lower.HasValue ? "≥ " + Format(c.Lower) : c.Upper.HasValue ? "≤ " + Format(c.Upper) : "—";
        var value = c.Value.HasValue ? Format(c.Value) + unit : "—";
        var note = string.Join("  ·  ", new[] { c.Radius.HasValue ? $"r = {Format(c.Radius)} mm" : "",
            c.Estimated ? L.Text("估算") : "", Advice(c) }.Where(s => s.Length > 0));
        return new(state, CheckName(c.Id), c.Surface.HasValue ? $"S{c.Surface}" : "—",
            value, limit, note, ColorOf(c), c.Radius);
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private static Button Command(string id, string title, string icon) => new()
    {
        Name = "grating-" + id,
        Content = Text(title),
        ContentTemplate = LocalIconLabel.Template(icon),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalContentAlignment = HorizontalAlignment.Center
    };

    private static TextBlock Label(string title) => new()
    {
        Text = Text(title),
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap
    };

    private static ComboBox Choices(string name, params string[] captions)
    {
        var choice = new ComboBox { Name = "grating-" + name, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var caption in captions) choice.Items.Add(new ComboBoxItem { Content = Text(caption) });
        choice.SelectedIndex = 0;
        return choice;
    }

    private static TextBlock Heading(string title)
    {
        var text = Label(title);
        text.FontWeight = FontWeight.SemiBold;
        text.Margin = new Thickness(0, 7, 0, 3);
        text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
        return text;
    }

    private static Border Band(Control child, string resource, Thickness padding, Thickness edge)
    {
        var band = new Border { Child = child, Padding = padding, BorderThickness = edge };
        band.BindThemeResource(Border.BackgroundProperty, resource);
        band.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return band;
    }

    private static Grid Pair(Control left, Control right, string widths = "*,133")
    {
        var grid = new Grid { ColumnDefinitions = new(widths), ColumnSpacing = 8, Children = { left, right } };
        Grid.SetColumn(right, 1);
        return grid;
    }

    private static Grid Rows(string sizes, params Control[] children)
    {
        var grid = new Grid { RowDefinitions = new(sizes) };
        for (int i = 0; i < children.Length; i++) { Grid.SetRow(children[i], i); grid.Children.Add(children[i]); }
        return grid;
    }

    private TextBox Input(string id, string title)
    {
        var box = new TextBox { Name = "grating-" + id, TextAlignment = TextAlignment.Right };
        AutomationProperties.SetName(box, Text(title));
        _inputs.Add(id, box);
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Recalculate(id);
        };
        return box;
    }

    private Control Field(string id, string title) => Pair(Label(title), Input(id, title));

    private Control Inputs()
    {
        _solve.Classes.Add("accent");
        _solve.HorizontalAlignment = HorizontalAlignment.Stretch;
        var form = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                Heading("入射条件"), _mode,
                Field("lambda", "真空波长 (nm)"), Field("angle", "入射角 α (°)"),
                Field("n1", "入射侧折射率"), Field("n2", "透射侧折射率"),
                Heading("一维二元光栅"), Field("period", "周期 d (μm)"), Field("density", "线密度 (条/mm)"),
                Field("height", "槽深 h (nm)"), Field("duty", "高台占空比 (%)"), Field("delta", "折射率差 Δn"),
                Heading("级次与反算"), Field("limit", "最大级次 |m|"), Field("order", "目标级次 m"),
                Field("target", "反算目标角 β (°)"), _solve
            }
        };
        var scroll = new ScrollViewer
        {
            Content = form,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(12, 2, 20, 12)
        };
        return Band(scroll, ThemeResourceBindings.Surface, new(0), new(0, 0, 1, 0));
    }

    private static DataGrid Table(string id, bool scan)
    {
        var grid = new DataGrid
        {
            Name = "grating-" + id,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserSortColumns = false,
            SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            CanUserResizeColumns = true,
            RowHeight = UiDensity.DenseTableRowHeight,
            ColumnHeaderHeight = UiDensity.TableHeaderHeight,
            FrozenColumnCount = 1
        };
        grid.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        void Add(string title, string key, double min)
        {
            var column = new DataGridTextColumn
            {
                Binding = new Binding(key) { Mode = BindingMode.OneWay },
                Width = new DataGridLength(min, DataGridLengthUnitType.Star),
                MinWidth = min,
                IsReadOnly = true
            };
            BindLanguage(column, () => column.Header = Text(title));
            grid.Columns.Add(column);
        }
        if (scan) { Add("λ₀ (nm)", nameof(Row.Lambda), 107); Add("h (nm)", nameof(Row.Depth), 107); }
        else Add("级次 m", nameof(Row.M), 75);
        Add("传播状态", nameof(Row.Status), 142);
        Add("衍射角 β (°)", nameof(Row.Angle), 120);
        Add("标量效率 η (%)", nameof(Row.Efficiency), 156);
        if (!scan) { Add("Y", nameof(Row.Y), 100); Add("Z", nameof(Row.Z), 100); }
        return grid;
    }

    private Control Toolbar()
    {
        var title = Heading("光栅设计与仿真");
        title.Margin = new Thickness(3, 0, 12, 0);
        var load = Command("open", "打开设计", "file-open");
        load.Click += async (_, _) => await PickFileAsync("open");
        var examples = Command("examples", "设计示例", "optical-examples");
        var menu = new MenuFlyout();
        foreach (var (name, design) in MicroOptics.MicroOpticsExamples.Gratings())
        {
            var item = new MenuItem { Header = Text(name), Icon = DropDownIcons.Create("optical-examples") };
            BindLanguage(item, () => item.Header = Text(name));
            item.Click += (_, _) =>
            {
                LoadDesign(design);
                _gratingTabs.SelectedIndex = design.Scan == MicroOptics.GratingScan.Depth ? 1 : 0;
            };
            menu.Items.Add(item);
        }
        examples.Flyout = menu;
        var tools = new WrapPanel { Children = { title, examples, load, _save, _export } };
        foreach (var control in tools.Children.OfType<Button>()) control.Margin = new Thickness(3, 2);
        return Band(tools, ThemeResourceBindings.RibbonPageBackground, new(10, 5), new(0, 0, 0, 1));
    }

    private TabControl _gratingTabs = null!;
    private Control BuildPage()
    {
        var range = new WrapPanel { Children = { _axis } };
        void RangeField(string id, string title)
        {
            var box = Input(id, title);
            box.Width = 80;
            var entry = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Margin = new(9, 0, 0, 3),
                Children = { Label(title), box }
            };
            range.Children.Add(entry);
        }
        RangeField("start", "起点 (nm)"); RangeField("end", "终点 (nm)"); RangeField("count", "点数");
        _scanNote.Margin = new Thickness(0, 6, 0, 0);
        var options = Band(new StackPanel { Children = { range, _scanNote } }, ThemeResourceBindings.SubtleSurface,
            new(10, 7), new(0, 1, 0, 1));
        var tabs = _gratingTabs = new TabControl
        {
            Name = "grating-tabs",
            SelectedIndex = 0,
            Items =
            {
                new TabItem { Header = Text("结构与衍射级次"), Content = Rows("56*,44*", _section, _orders) },
                new TabItem { Header = Text("参数扫描"), Content = Rows("Auto,3*,2*", options, _sweep, _scan) }
            }
        };
        _summary.Name = "grating-summary";
        _summary.FontWeight = FontWeight.SemiBold;
        _summary.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
        _notice.Name = "grating-notice";
        _notice.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextWarning);
        _limit.Name = "grating-limit";
        var readout = Band(new StackPanel { Spacing = 4, Children = { _summary, _limit } },
            ThemeResourceBindings.SubtleSurface, new(14, 9), new(0, 0, 0, 1));
        var views = Band(Rows("Auto,*", readout, tabs), ThemeResourceBindings.Surface, new(0), new(0));
        var body = Pair(Inputs(), views, "311,*");
        body.ColumnSpacing = 0;
        var status = Band(_notice, ThemeResourceBindings.StatusBarBackground, new(12, 4), new(0, 1, 0, 0));
        status.MinHeight = 30;
        return Rows("Auto,*,Auto", Toolbar(), body, status);
    }
}

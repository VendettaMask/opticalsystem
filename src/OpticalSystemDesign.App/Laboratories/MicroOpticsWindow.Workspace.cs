using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private NanoScene _scene = NanoScene.Example;
    internal NanoScene Scene => _scene;
    private readonly NanoViewport[] _views = [new("3D"), new("XY"), new("XZ"), new("YZ")];
    private readonly NanoSpectrum _spectrum = new() { Name = "nano-spectrum" };
    private readonly NanoSpectrum _expandedSpectrum = new() { Name = "nano-expanded-spectrum" };
    private readonly TextBlock _message = Label("就绪");
    private readonly StackPanel _viewTabs = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _outputTabs = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _content = new(), _output = new(), _canvas = new();
    private readonly List<string> _log = [];
    private readonly Stack<NanoScene> _history = new();
    private readonly Stack<NanoScene> _redo = new();
    private readonly TextBox _messages = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    private readonly Grid _panes = new() { ColumnDefinitions = new("17*,6,63.5*,6,19.5*") };
    private readonly Grid _center = new() { RowDefinitions = new("64*,7,36*") };
    private readonly Grid _sidebar = new() { RowDefinitions = new("73*,5,27*") };
    private Control _workspace = null!, _gratingPage = null!, _four = null!;
    private bool _inGrating;
    private int _activeView, _resultPage;
    // Select a visible pillar near the foreground of the example on first open.
    private int _object = 0, _column = 4, _row = 1;
    private string _selection = "object";
    private readonly DataGrid _previewTable = new()
    {
        Name = "nano-preview-table",
        IsReadOnly = true,
        AutoGenerateColumns = false,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        CanUserSortColumns = false,
        RowHeight = UiDensity.DenseTableRowHeight,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight
    };

    private static TextBlock Caption(string text, double size = 13, bool bold = false) => new()
    {
        Text = Text(text),
        FontSize = DisplayTypography.Scale(size),
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private static Border Frame(Control child, Thickness? edge = null) =>
        Band(child, ThemeResourceBindings.Surface, new(0), edge ?? new Thickness(1));

    private static Button Flat(string name, string title, Control child, Action action, string? background = null)
    {
        var button = new Button
        {
            Name = "nano-" + name,
            Content = child,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Padding = new(0),
            MinWidth = 0,
            MinHeight = 0,
            BorderThickness = new(0),
            Background = Brushes.Transparent
        };
        if (background != null) button.BindThemeResource(Button.BackgroundProperty, background);
        AutomationProperties.SetName(button, Text(title));
        AutomationProperties.SetAutomationId(button, button.Name);
        button.Click += (_, _) => action();
        return button;
    }

    private static ScrollViewer ScrollTools(Control content)
    {
        var scroll = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        EnableHorizontalWheel(scroll);
        return scroll;
    }

    private static void EnableHorizontalWheel(ScrollViewer scroll)
    {
        scroll.PointerWheelChanged += (_, e) =>
        {
            if (scroll.Extent.Width <= scroll.Viewport.Width || e.Delta.Y == 0) return;
            scroll.Offset = new Vector(Math.Clamp(scroll.Offset.X - e.Delta.Y * 85, 0,
                scroll.Extent.Width - scroll.Viewport.Width), 0);
            e.Handled = true;
        };
    }

    private Control BuildStudio()
    {
        _gratingPage = BuildPage();
        var ribbon = BuildStudioRibbon();
        var orthos = Rows("1.48*,*,1.06*", _views.Skip(1).Select(v => Frame(v)).ToArray());
        orthos.RowSpacing = 4;
        var four = Pair(Frame(_views[0]), orthos, "2*,*");
        four.ColumnSpacing = 5;
        _four = four;
        foreach (var viewport in _views)
            viewport.Selected = (i, a, b) => { _column = a; _row = b; SelectNode("object", i, false); };
        BuildAnglePage();
        foreach (var (key, label) in new[] { ("Wavelength", "波长 (nm)"), ("Method", "计算方法"),
            ("Transmission", "透射率"), ("Reflection", "反射率"), ("PowerBalance", "1 − T − R"),
            ("DetectedTransmission", "接收 T"), ("DetectedReflection", "接收 R"),
            ("Polarized.PT", "p · T"), ("Polarized.PR", "p · R"),
            ("Polarized.ST", "s · T"), ("Polarized.SR", "s · R"),
            ("OrderP", "p 阶数差上限"), ("OrderS", "s 阶数差上限"),
            ("LowT", "低阶 T"), ("MiddleT", "中阶 T"), ("HighT", "高阶 T"),
            ("LowR", "低阶 R"), ("MiddleR", "中阶 R"), ("HighR", "高阶 R"),
            ("DirectT", "直接法 T"), ("DirectR", "直接法 R"), ("DirectChange", "分解方法差上限"),
            ("BlochReview.P.DurationFs", "p 总时长 (fs)"), ("BlochReview.S.DurationFs", "s 总时长 (fs)"),
            ("MeshCheck", "网格核验"), ("PowerChange", "功率差上限"),
            ("PPowerChange", "p 网格差上限"), ("SPowerChange", "s 网格差上限"),
            ("CoarseT", "粗网格 T"), ("CoarseR", "粗网格 R"),
            ("PulseT", "时域 T"), ("PulseR", "时域 R"), ("PulseCheck", "时域检查") })
            _previewTable.Columns.Add(new DataGridTextColumn
            {
                Header = Text(label),
                Binding = new Binding(key)
                {
                    StringFormat = key is "Wavelength" or "Method" or "PulseCheck" or "MeshCheck" ? "{0}" :
                        key is "PowerChange" or "OrderP" or "OrderS" or "DirectChange" || IsPolarizedMeshColumn(key) ? "{0:P3}" : "{0:G6}"
                },
                IsVisible = !IsPulseColumn(key) && !IsMeshColumn(key) && !IsPolarizedMeshColumn(key) && !IsOrderColumn(key) &&
                    !key.StartsWith("BlochReview.", StringComparison.Ordinal),
                MinWidth = key is "Method" or "MeshCheck" or "PowerChange" or "OrderP" or "OrderS" or "DirectChange" || IsPolarizedMeshColumn(key) ||
                    key.StartsWith("BlochReview.", StringComparison.Ordinal) ? 144 : 96,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        var upper = Rows("Auto,*", TabsBand(_viewTabs), _canvas);
        upper.RowSpacing = 4;
        var lower = Rows("Auto,*", TabsBand(_outputTabs), Frame(_output, new(1, 0, 1, 1)));
        Put(_center, upper, 0, 0); Put(_center, Divider(false), 0, 1); Put(_center, lower, 0, 2);
        Put(_sidebar, Dock("模型树", _outline, "tree"), 0, 0);
        Put(_sidebar, Divider(false), 0, 1);
        Put(_sidebar, Dock("结果", _results, "results"), 0, 2);
        Put(_panes, _sidebar, 0, 0); Put(_panes, Divider(true), 1, 0);
        Put(_panes, _center, 2, 0); Put(_panes, Divider(true), 3, 0);
        Put(_panes, Dock("对象属性", _editor, "properties"), 4, 0);
        _panes.Margin = new Thickness(8, 7, 8, 6);
        _panes.ColumnDefinitions[0].MinWidth = 166;
        _panes.ColumnDefinitions[2].MinWidth = 354;
        _panes.ColumnDefinitions[4].MinWidth = 230;
        _center.RowDefinitions[0].MinHeight = 185;
        _center.RowDefinitions[2].MinHeight = 111;
        _workspace = _panes;
        _content.Content = _workspace;
        var footer = Footer();
        var host = Rows("Auto,*,28", ribbon, _content, footer);
        SelectView(0); SelectOutput(0);
        SelectNode("object", 0, center: false);
        SizeChanged += (_, e) => FitStudioHeight(e.NewSize.Height);
        SetToolPage("建模");
        return host;
    }

    private static void Put(Grid grid, Control child, int column, int row)
    {
        Grid.SetColumn(child, column); Grid.SetRow(child, row); grid.Children.Add(child);
    }
    private static GridSplitter Divider(bool columns) => new()
    {
        Background = Brushes.Transparent,
        ResizeDirection = columns ? GridResizeDirection.Columns : GridResizeDirection.Rows,
        ResizeBehavior = GridResizeBehavior.PreviousAndNext,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        MinHeight = 0,
        MinWidth = 0
    };

    private Border TabsBand(StackPanel tabs)
    {
        var band = Frame(ScrollTools(tabs));
        band.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        band.Height = 32;
        return band;
    }

    private void Tabs(StackPanel host, string prefix, string[] labels, int selected, Action<int> change)
    {
        host.Children.Clear();
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var text = Caption(labels[i], 13, i == selected);
            text.Margin = new Thickness(13, 1, 13, 1);
            if (i == selected) text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
            var edge = new Border { BorderThickness = new Thickness(0, 0, 0, i == selected ? 2 : 0), Child = text };
            edge.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.TextAccent);
            var button = Flat(prefix + i, labels[i], edge, () => change(index),
                i == selected ? ThemeResourceBindings.Surface : null);
            if (labels[i] == "场分布")
                ControlAvailability.Set(button, false, Text("当前输出光谱与角度，尚未保存场分布。"));
            host.Children.Add(button);
        }
    }

    private void SelectView(int index)
    {
        _activeView = index;
        _canvas.Content = index == 0 ? _four : _expandedSpectrum;
        Tabs(_viewTabs, "view-tab-", ["结构视图", "场分布", "光谱"], index, SelectView);
    }

    private void SelectOutput(int index)
    {
        _resultPage = index;
        _center.RowDefinitions[2].MinHeight = index == 3 ? 162 : 111;
        _output.Content = index switch { 1 => _previewTable, 2 => _messages, 3 => _anglePage, _ => _spectrum };
        Tabs(_outputTabs, "output-tab-", ["光谱分析", "数据表", "运行日志", "角度探测"], index, SelectOutput);
    }

    private readonly TextBlock _modeInfo = Caption("", 12);

    private Control Footer()
    {
        var led = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Margin = new(12, 0, 1, 0) };
        led.BindThemeResource(Avalonia.Controls.Shapes.Shape.FillProperty, ThemeResourceBindings.TextSuccess);
        _message.FontSize = DisplayTypography.BodySmall;
        _message.TextWrapping = TextWrapping.NoWrap;
        _message.TextTrimming = TextTrimming.CharacterEllipsis;
        var foot = Frame(Pair(Pair(led, _message, "Auto,*"), _modeInfo, "*,Auto"), new(0, 1, 0, 0));
        foot.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.StatusBarBackground);
        _modeInfo.Margin = new(0, 0, 14, 0);
        return foot;
    }

    private void Report(string message, string? solver = null)
    {
        _message.Text = Text(message);
        ToolTip.SetTip(_message, _message.Text);
        _log.Add($"{DateTime.Now:HH:mm:ss}   {solver}   {_message.Text}");
        if (_log.Count > 150) _log.RemoveAt(0);
        _messages.Text = string.Join(Environment.NewLine, _log);
    }

    private void UpdateStudioTitle() => Title = string.Format(Text("{0}   —   {1}   —   Optical System Design"),
        Text(_inGrating ? "光栅设计与仿真" : _scene.Name), Text("微纳光学设计"));

    internal void ShowGrating(bool show)
    {
        _inGrating = show;
        _content.Content = show ? _gratingPage : _workspace;
        UpdateStudioTitle();
        _modeInfo.Text = show ? Text("一维二元光栅") : ModeLabel;
        _message.Text = show ? Text("标量衍射") : Text(_spectrumStatus);
        ToolTip.SetTip(_message, _message.Text);
        SetToolPage(show ? "分析" : "建模");
    }
}

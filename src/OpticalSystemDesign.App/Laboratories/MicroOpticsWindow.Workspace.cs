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
    private readonly NanoFieldPlot _fieldPlot = new() { Name = "nano-field-plot" };
    private Control _fieldPage = null!, _tracePage = null!;
    private readonly ComboBox _mapPicker = new() { Name = "nano-map-picker", IsVisible = false, Margin = new(0, 0, 8, 0) };
    private (NanoFieldSlice Field, string Title)[] _recordedMaps = [];
    private readonly NanoTimePlot _timePlot = new() { Name = "nano-time-plot" };
    private readonly TextBlock _probeInfo = Caption("");
    private readonly DataGrid _decayTable = new()
    {
        Name = "nano-decay-table", IsVisible = false, IsReadOnly = true, AutoGenerateColumns = false,
        CanUserSortColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
        RowHeight = UiDensity.DenseTableRowHeight, ColumnHeaderHeight = UiDensity.TableHeaderHeight
    };
    private readonly CheckBox _pauseFields = new()
    {
        Name = "nano-pause-fields", Content = Text("暂停显示"), IsEnabled = false, Margin = new(8, 0)
    };
    private bool CanShowField => _scene is { Solver: NanoSolver.Fdtd, FieldMonitor: not null };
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
            ("BlochReview.P.IncidentMismatch", "p 空场差"), ("BlochReview.S.IncidentMismatch", "s 空场差"),
            ("BlochReview.P.MonitorT", "p 整面 T"), ("BlochReview.P.MonitorR", "p 整面 R"),
            ("BlochReview.S.MonitorT", "s 整面 T"), ("BlochReview.S.MonitorR", "s 整面 R"),
            ("MeshCheck", "网格核验"), ("PowerChange", "功率差上限"),
            ("PPowerChange", "p 网格差上限"), ("SPowerChange", "s 网格差上限"),
            ("CoarseT", "粗网格 T"), ("CoarseR", "粗网格 R"),
            ("PulseT", "时域 T"), ("PulseR", "时域 R"), ("PulseCheck", "时域检查"), ("PulseReason", "时域未通过原因") })
            _previewTable.Columns.Add(new DataGridTextColumn
            {
                Header = Text(label),
                Binding = new Binding(key)
                {
                    StringFormat = key is "Wavelength" or "Method" or "PulseCheck" or "PulseReason" or "MeshCheck" ? "{0}" :
                        key is "PowerChange" or "OrderP" or "OrderS" or "DirectChange" || IsPolarizedMeshColumn(key) ||
                        key.EndsWith(".IncidentMismatch", StringComparison.Ordinal) ? "{0:P3}" : "{0:G6}"
                },
                IsVisible = !IsPulseColumn(key) && !IsMeshColumn(key) && !IsPolarizedMeshColumn(key) && !IsOrderColumn(key) &&
                    !key.StartsWith("BlochReview.", StringComparison.Ordinal),
                MinWidth = key == "PulseReason" ? 340 : key is "Method" or "MeshCheck" or "PowerChange" or "OrderP" or "OrderS" or "DirectChange" || IsPolarizedMeshColumn(key) ||
                    key.StartsWith("BlochReview.", StringComparison.Ordinal) ? 144 : 96,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        var fieldMode = Choices("field-mode", "场幅值", "相位 (°)", "实部", "虚部", "折射率 n");
        ToolTip.SetTip((Control)fieldMode.Items[4]!, Text("折射率取自选定波长的网格介电常数。洛伦兹材料可悬停读取消光系数。"));
        fieldMode.Name = "nano-field-mode";
        AutomationProperties.SetName(fieldMode, Text("场分布"));
        fieldMode.SelectedIndex = 0;
        ToolTip.SetTip(fieldMode, Text("相位图用灰色标记幅值不超过本帧峰值百万分之一的位置。"));
        ToolTip.SetTip(_pauseFields, Text("只暂停瞬时场显示，仿真和场采集继续进行。"));
        fieldMode.SelectionChanged += (_, _) => _fieldPlot.SetMode(fieldMode.SelectedIndex);
        var aspect = new CheckBox { Name = "nano-field-aspect", Content = Text("等比例"), Margin = new(10, 0) };
        aspect.IsCheckedChanged += (_, _) => _fieldPlot.SetAspect(aspect.IsChecked == true);
        AutomationProperties.SetName(_mapPicker, Text("场监视器"));
        _mapPicker.SelectionChanged += (_, _) =>
        {
            int i = _mapPicker.SelectedIndex;
            if (i < 0 || i >= _recordedMaps.Length) return;
            var (field, title) = _recordedMaps[i];
            _fieldPlot.Show(field, title);
            PublishTrace(field);
            BuildTree();
            if (field.FieldMesh != null) Report(MeshStatus(field), ModeLabel);
        };
        var fieldTools = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new(8, 2), Children = { _mapPicker, fieldMode, aspect, _pauseFields }
        };
        _fieldPage = Rows("Auto,*", ScrollTools(fieldTools), _fieldPlot);
        _tracePage = BuildTracePage();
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
            if (prefix == "view-tab-" && i == 1 && !CanShowField)
                ControlAvailability.Set(button, false, Text("请在监视器中启用场监视器，选择 FDTD 后运行。"));
            host.Children.Add(button);
        }
    }

    private void SelectView(int index)
    {
        if (index == 1 && !CanShowField || index == 2 && _scene.Finite != null) index = 0;
        _activeView = index;
        _canvas.Content = index switch { 0 => _four, 1 => _fieldPage, _ => _expandedSpectrum };
        Tabs(_viewTabs, "view-tab-", _scene.Finite == null ? ["结构视图", "场分布", "光谱"] : ["结构视图", "场分布"], index, SelectView);
    }

    private Control BuildTracePage()
    {
        var mode = Choices("probe-mode", "场幅值", "实部", "虚部", "衰减窗口");
        mode.Name = "nano-probe-mode";
        AutomationProperties.SetName(mode, Text("时域探针"));
        foreach (var (path, label) in new[] { ("Step", "时间步"), ("TimeFs", "窗口终点 (fs)"),
            ("PeakSquared", "窗口峰值 |F|²"), ("MaximumSquared", "历史峰值 |F|²"), ("Ratio", "衰减比") })
            _decayTable.Columns.Add(new DataGridTextColumn
            {
                Header = Text(label), Binding = new Binding(path) { StringFormat = path == "Step" ? "{0}" : "{0:G7}" },
                MinWidth = path == "Step" ? 90 : 145, Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        mode.SelectionChanged += (_, _) =>
        {
            _decayTable.IsVisible = mode.SelectedIndex == 3;
            _timePlot.IsVisible = !_decayTable.IsVisible;
            if (_timePlot.IsVisible) _timePlot.SetMode(mode.SelectedIndex);
        };
        _probeInfo.Margin = new(12, 0, 8, 0);
        ToolTip.SetTip(_probeInfo, Text("衰减比为本窗口和历史的场幅值平方峰值之比。仅作单点诊断，不改变光谱收敛判定。"));
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new(8, 2), Children = { mode, _probeInfo }
        };
        return Rows("Auto,*", ScrollTools(tools), new Grid { Children = { _timePlot, _decayTable } });
    }

    private void SetMaps(IEnumerable<(NanoFieldSlice Field, string Title)> maps, string status)
    {
        _mapPicker.SelectedIndex = -1;
        _recordedMaps = maps.OrderBy(m => m.Field.MonitorIndex).ToArray();
        _mapPicker.ItemsSource = _recordedMaps.Select(x =>
        {
            var m = x.Field.Monitor;
            var pol = x.Field.DipoleAxis == null ? m.IsS ? "s · " : "p · " : "";
            return $"{x.Field.MonitorIndex + 1} · {pol}{m.Component} · {m.WavelengthNm:G6} nm";
        }).ToArray();
        _mapPicker.IsVisible = _recordedMaps.Length > 1;
        if (_recordedMaps.Length > 0) _mapPicker.SelectedIndex = 0;
        else
        {
            _fieldPlot.Show(null, Text(status));
            PublishTrace(null);
        }
    }

    private void PublishTrace(NanoFieldSlice? field)
    {
        var trace = field?.Trace;
        _timePlot.ShowTrace(trace);
        _decayTable.ItemsSource = trace?.Windows;
        if (trace == null)
        {
            _probeInfo.Text = "";
            if (_outputTabs.Children.Count == 5) SelectOutput(_resultPage == 4 ? 0 : _resultPage);
            return;
        }
        var p = trace.Probe;
        var m = field!.Monitor;
        string pol = field.DipoleAxis is { } axis
            ? $"{Text(axis >= NanoFieldComponent.Hx ? "磁偶极子" : "电偶极子")} {axis}" : m.IsS ? "s" : "p";
        if (field.Source is { Dimensions: > 0 } profile)
            pol = $"{Text(profile.Dimensions == 1 ? "线源" : profile.Dimensions == 2 ? "面源" : "体源")} {field.DipoleAxis}";
        if (field.Source?.VacuumMode == true) pol = $"{Text("真空零级模式源 (+Z)")} {field.DipoleAxis}";
        if (field.Excitations is { } sources) pol = $"{Text("光源")} × {sources.Count}";
        string summary = trace.Windows.Count == 0 ? Text("无完整窗口") :
            Text("末窗衰减比") + "  " + (trace.Windows[^1].Ratio?.ToString("G4") ?? "—");
        if (trace.Resonances is { } modes)
        {
            summary = modes.Length == 0 ? Text("未检出符合条件的共振") :
                string.Join("   ", modes.Select(x => $"{1000 / x.Frequency:G7} nm   Q {x.Q:G6}"));
        }
        _probeInfo.Text = $"{m.Component} ({pol})  ·  ({p.XNm:G5}, {p.YNm:G5}, {p.ZNm:G5}) nm  ·  Δt {trace.DtFs:G5} fs  ·  {summary}";
        ToolTip.SetTip(_probeInfo, summary);
        SelectOutput(_resultPage);
    }

    private void SelectOutput(int index)
    {
        if (_scene.Finite != null)
        {
            bool trace = _timePlot.Trace != null;
            _resultPage = index == 4 && trace ? 4 : 2;
            _center.RowDefinitions[2].MinHeight = _resultPage == 4 ? 162 : 111;
            _output.Content = _resultPage == 4 ? _tracePage : _messages;
            Tabs(_outputTabs, "finite-output-", trace ? ["运行日志", "时域探针"] : ["运行日志"],
                _resultPage == 4 ? 1 : 0, i => SelectOutput(i == 1 ? 4 : 2));
            return;
        }
        _resultPage = index;
        _center.RowDefinitions[2].MinHeight = index is 3 or 4 ? 162 : 111;
        _output.Content = index switch { 1 => _previewTable, 2 => _messages, 3 => _anglePage, 4 => _tracePage, _ => _spectrum };
        string[] labels = ["光谱分析", "数据表", "运行日志", "角度探测"];
        if (_timePlot.Trace != null) labels = [.. labels, "时域探针"];
        Tabs(_outputTabs, "output-tab-", labels, index, SelectOutput);
    }

    private readonly TextBlock _modeInfo = Caption("", 12);

    private Control Footer()
    {
        var led = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Margin = new(12, 0, 1, 0) };
        led.BindThemeResource(Avalonia.Controls.Shapes.Shape.FillProperty, ThemeResourceBindings.TextSuccess);
        _message.FontSize = DisplayTypography.BodySmall;
        _message.TextWrapping = TextWrapping.NoWrap;
        _message.TextTrimming = TextTrimming.CharacterEllipsis;
        _footerStop.Height = 26;
        _footerStop.MinHeight = 0;
        _footerStop.Padding = new(10, 0);
        _footerStop.Content = Text("停止");
        BindLanguage(_footerStop, () => _footerStop.Content = Text("停止"));
        _footerStop.Click += (_, _) => StopSpectrum();
        _stopCommands.Add(_footerStop);
        var foot = Frame(Pair(Pair(led, _message, "Auto,*"), Pair(_footerStop, _modeInfo, "Auto,Auto"), "*,Auto"), new(0, 1, 0, 0));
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
        if (show && IsRunning) return;
        _inGrating = show;
        if (show) _hasSweep = true;
        UpdateFdtdExport();
        _content.Content = show ? _gratingPage : _workspace;
        UpdateStudioTitle();
        _modeInfo.Text = show ? Text("一维二元光栅") : ModeLabel;
        _message.Text = show ? Text("标量衍射") : Text(_spectrumStatus);
        ToolTip.SetTip(_message, _message.Text);
        SetToolPage(show ? "分析" : "建模");
    }
}

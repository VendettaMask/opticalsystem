using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using Nsc = OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class NonSequentialDetectorViewerPanel
{
    internal Action<Nsc.RegionPath>? HighlightPath { get; init; }
    internal Action<Nsc.RegionPath>? ClearHighlight { get; init; }
    private Nsc.RegionPath? _highlighted;
    private readonly ToggleButton _regions = new() { Content = "区域分析", Name = "nsc-regions" };
    private readonly ComboBox _shape = new() { ItemsSource = new[] { "整幅", "矩形", "圆形", "多边形" },
        SelectedIndex = 0, Width = 106, Name = "nsc-region-shape" };
    private readonly TextBlock _regionInfo = new() { TextWrapping = TextWrapping.Wrap, Name = "nsc-region-info" };
    private readonly ComboBox _paths = new() { MinWidth = 120, MaxWidth = 520, IsVisible = false, Name = "nsc-region-paths" };
    private readonly Button _showPath = new() { Content = "三维高亮", IsVisible = false, Name = "nsc-region-highlight" };
    private readonly List<Nsc.DetectorPoint> _vertices = [];
    private NonSequentialDetectorViewRequestDto? _regionRequest;
    private Nsc.RegionTrace? _regionTrace;
    private CancellationTokenSource? _regionCancel;
    private bool _drawing;
    private Nsc.DetectorRegionShape Shape => (Nsc.DetectorRegionShape)Math.Max(0, _shape.SelectedIndex);

    private ToggleButton BuildRegionToggle()
    {
        _regions.IsCheckedChanged += (_, _) =>
        {
            if (_regions.IsChecked == true)
            {
                _tabs.SelectedIndex = 0;
                if (_lastView is not null) ShowRegionPower();
            }
            else ResetRegion();
        };
        return _regions;
    }

    private Control BuildRegionTools()
    {
        var trace = new Button { Content = "光路溯源", Name = "nsc-region-trace" };
        var monitor = new Button { Content = "加入监测", Name = "nsc-region-monitor" };
        var reset = new Button { Content = "清除选区" };
        _shape.SelectionChanged += (_, _) => ResetRegion();
        reset.Click += (_, _) => { _shape.SelectedIndex = 0; ResetRegion(); };
        trace.Click += async (_, _) => await TraceRegionAsync();
        monitor.Click += (_, _) =>
        {
            if (SelectedRegion() is not { } region || _lastView is not { } view) return;
            if (!string.IsNullOrWhiteSpace(_regionRequest?.PathFilterExpression))
            {
                _regionInfo.Text = "当前结果有路径筛选。请清除筛选后添加完整功率监测。";
                return;
            }
            var points = string.Join(" ", _vertices.Select(p => $"({p.X},{p.Y})"));
            var wave = region.Nanometers is double nm ? $"{nm:G7} nm" : "全部波长";
            var channel = region.Channel switch
            {
                Nsc.DetectorChannel.Angle => "角度",
                Nsc.DetectorChannel.Absorption => "体吸收",
                Nsc.DetectorChannel.Volume => "体入射",
                _ => "位置"
            };
            var name = $"{view.DetectorName} · {wave} · {channel} " +
                (region.Slice > 0 ? $"Z{region.Slice} " : "") + $"{_shape.SelectedItem} {points}";
            var targets = NonSequentialMonitors.For(_service);
            if (!targets.Any(t => t.Region.DetectorId == region.DetectorId && t.Name == name))
                targets.Add(new(name, region));
            _regionInfo.Text = $"已加入监测 · 共 {targets.Count} 项。在追迹控制中选择“收敛追迹”可修改门槛。";
        };
        _showPath.Click += (_, _) =>
        {
            if (_regionTrace is { } trace && _paths.SelectedIndex is int i && i >= 0 && i < trace.Paths.Count)
            {
                _highlighted = trace.Paths[i];
                HighlightPath?.Invoke(_highlighted);
            }
        };
        _paths.SelectionChanged += (_, _) => ToolTip.SetTip(_paths, _paths.SelectedItem);
        _plot.HeatmapOverlay = DrawRegion;
        _plot.AddHandler(PointerPressedEvent, RegionPressed, RoutingStrategies.Tunnel);
        _plot.AddHandler(PointerMovedEvent, RegionMoved, RoutingStrategies.Tunnel);
        _plot.AddHandler(PointerReleasedEvent, RegionReleased, RoutingStrategies.Tunnel);
        _plot.PointerCaptureLost += (_, _) => _drawing = false;
        var tools = new StackPanel
        {
            Margin = new Thickness(8, 4), Spacing = 3, IsVisible = false,
            Children =
            {
                new WrapPanel { ItemSpacing = 5, LineSpacing = 4, Children = { _shape, reset, trace, monitor } },
                _regionInfo, new WrapPanel { ItemSpacing = 6, Children = { _paths, _showPath } }
            }
        };
        _regions.IsCheckedChanged += (_, _) => tools.IsVisible = _regions.IsChecked == true;
        return tools;
    }

    private void ClearPaths()
    {
        _regionCancel?.Cancel();
        if (_highlighted is { } selected) ClearHighlight?.Invoke(selected);
        _highlighted = null;
        _regionTrace = null;
        _paths.ItemsSource = null;
        _paths.IsVisible = _showPath.IsVisible = false;
    }

    private void ResetRegion()
    {
        ClearPaths();
        _vertices.Clear();
        _drawing = false;
        _regionInfo.Text = UiLocalization.Text(Shape switch
        {
            Nsc.DetectorRegionShape.Polygon => "依次单击顶点，至少三点。完成后直接溯源或加入监测。",
            Nsc.DetectorRegionShape.Rectangle => _lastView?.PolarGrid == true
                ? "沿方位角增大方向拖动，反向跨越 0°。" : "拖动选择矩形区域。",
            Nsc.DetectorRegionShape.Circle => "从圆心拖动至边界，半径按像素计算。",
            _ => "统计原始功率。色表、平滑和对数显示不影响结果。"
        });
        _plot.InvalidateVisual();
    }

    private Nsc.DetectorPoint? PixelAt(PointerEventArgs e)
    {
        if (_lastView is not { } view || _plot.HeatmapDataPoint(e.GetPosition(_plot)) is not { } pt) return null;
        int Index(double v, double lo, double hi, int count, bool polar) =>
            Math.Clamp((int)Math.Floor((v - lo) / (hi - lo) * (polar ? count - 1 : count) + (polar ? .5 : 0)), 0, count - 1);
        if (pt.X < view.XMinimum || pt.X > view.XMaximum || pt.Y < view.YMinimum || pt.Y > view.YMaximum) return null;
        var y = (int)Math.Floor((pt.Y - view.YMinimum) / (view.YMaximum - view.YMinimum) * view.PixelsY + .5);
        return new(Index(pt.X, view.XMinimum, view.XMaximum, view.PixelsX, view.PolarGrid),
            view.PolarGrid ? y % view.PixelsY : Index(pt.Y, view.YMinimum, view.YMaximum, view.PixelsY, false));
    }

    private void RegionPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_regions.IsChecked != true || Shape == Nsc.DetectorRegionShape.Entire ||
            !e.GetCurrentPoint(_plot).Properties.IsLeftButtonPressed || PixelAt(e) is not { } point) return;
        e.Handled = true;
        ClearPaths();
        if (Shape == Nsc.DetectorRegionShape.Polygon) _vertices.Add(point);
        else
        {
            _vertices.Clear();
            _vertices.AddRange([point, point]);
            _drawing = true;
            e.Pointer.Capture(_plot);
        }
        ShowRegionPower();
    }

    private void RegionMoved(object? sender, PointerEventArgs e)
    {
        if (!_drawing || PixelAt(e) is not { } point) return;
        e.Handled = true;
        _vertices[1] = point;
        _plot.InvalidateVisual();
    }

    private void RegionReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_drawing) return;
        RegionMoved(sender, e);
        _drawing = false;
        e.Handled = true;
        e.Pointer.Capture(null);
        ShowRegionPower();
    }

    private Nsc.DetectorRegion? SelectedRegion()
    {
        if (_lastView is not { IsStale: false } view || _regionRequest is not { } request)
        {
            _regionInfo.Text = UiLocalization.Text("请先获取有效的探测器结果。");
            return null;
        }
        if (Shape != Nsc.DetectorRegionShape.Entire &&
            _vertices.Distinct().Count() < (Shape == Nsc.DetectorRegionShape.Polygon ? 3 : 1))
        {
            _regionInfo.Text = UiLocalization.Text("请先完成选区。");
            return null;
        }
        var doc = _documentService.GetDocument();
        var row = doc.Objects.SingleOrDefault(o => o.Id == view.DetectorId && o.Enabled);
        if (row?.Parameters is not (DetectorRectangleParameters or DetectorVolumeParameters) ||
            request.WavelengthNumber > doc.Wavelengths.Count)
        {
            _regionInfo.Text = UiLocalization.Text("结果已过期");
            return null;
        }
        var region = NonSequentialMonitors.Entire(row);
        return region with
        {
            Shape = Shape, Points = _vertices.ToArray(), Slice = request.VolumeSlice,
            Channel = view.DataType == NonSequentialDetectorDataType.VolumeAbsorption ? Nsc.DetectorChannel.Absorption
                : view.Space == NonSequentialDetectorSpace.Angle ? Nsc.DetectorChannel.Angle : region.Channel,
            WavelengthNumber = request.WavelengthNumber,
            Nanometers = request.WavelengthNumber == 0 ? null : doc.Wavelengths[request.WavelengthNumber - 1].Nanometers
        };
    }

    private void ShowRegionPower()
    {
        _plot.InvalidateVisual();
        if (SelectedRegion() is not { } region || _lastView is not { } view) return;
        double watts = 0;
        if (view.RegionPower.Count != view.PixelsX * view.PixelsY) return;
        for (var y = 0; y < view.PixelsY; y++)
            for (var x = 0; x < view.PixelsX; x++)
                if (region.Contains(x, y)) watts += view.RegionPower[y * view.PixelsX + x];
        _regionInfo.Text = $"选区原始功率 {watts:G8} W";
    }

    private async Task TraceRegionAsync()
    {
        if (SelectedRegion() is not { } selection || _regionRequest is not { } request) return;
        ClearPaths();
        if (string.IsNullOrEmpty(_lastView?.ResultSource))
        {
            ShowRegionPower();
            _regionInfo.Text += " · 未保存光路。请打开匹配的光线库或勾选保存后重新追迹。";
            return;
        }
        using var source = new CancellationTokenSource();
        _regionCancel = source;
        _regionInfo.Text = UiLocalization.Text("正在读取光路…");
        try
        {
            var result = await Task.Run(() => _service.TraceRegion(request, selection, source.Token), source.Token);
            if (_disposed || source.IsCancellationRequested) return;
            _regionTrace = result;
            _regionInfo.Text = $"原始功率 {result.Watts:G8} W · {result.Hits:N0} 次命中 · {result.Paths.Count:N0} 类光路" +
                (string.IsNullOrWhiteSpace(result.SavedFilter) ? "" : " · 仅统计库中已保存的分支") +
                (request.DataType is >= NonSequentialDetectorDataType.CoherentPower and not NonSequentialDetectorDataType.VolumeAbsorption
                    ? " · 占比按入射功率计算" : "");
            _paths.ItemsSource = result.Paths.Select(p => $"{p.Fraction:P3} · {p.Watts:G7} W · {p.Contributions:N0} 条 · {p.Path}").ToArray();
            _paths.IsVisible = result.Paths.Count != 0;
            _showPath.IsVisible = _paths.IsVisible && HighlightPath is not null;
            _paths.SelectedIndex = result.Paths.Count > 0 ? 0 : -1;
        }
        catch (OperationCanceledException) { if (!source.IsCancellationRequested) _regionInfo.Text = "场景已改变，请刷新。"; }
        catch (Exception ex)
        {
            if (source.IsCancellationRequested) return;
            ShowRegionPower();
            _regionInfo.Text += " · " + ex.Message;
        }
        finally { if (_regionCancel == source) _regionCancel = null; }
    }

    private void DrawRegion(DrawingContext dc, Func<double, double> x, Func<double, double> y)
    {
        if (_regions.IsChecked != true || _lastView is not { } v || _vertices.Count == 0) return;
        Point Map(double u, double w) => new(x(v.XMinimum + (u + (v.PolarGrid ? 0 : .5)) * (v.XMaximum - v.XMinimum)
            / Math.Max(1, v.PixelsX - (v.PolarGrid ? 1 : 0))),
            y(v.YMinimum + (w + (v.PolarGrid ? 0 : .5)) * (v.YMaximum - v.YMinimum) / v.PixelsY));
        var a = _vertices[0]; var b = _vertices[^1];
        foreach (var pen in new[] { new Pen(Brushes.Black, 3), new Pen(Brushes.White, 1.4) })
        {
            if (Shape == Nsc.DetectorRegionShape.Rectangle)
            {
                void Box(double low, double high) => dc.DrawRectangle(null, pen,
                    new Rect(Map(Math.Min(a.X,b.X) - .5, high + .5), Map(Math.Max(a.X,b.X) + .5, low - .5)).Normalize());
                if (v.PolarGrid && a.Y > b.Y) { Box(a.Y, v.PixelsY - 1); Box(0, b.Y); }
                else Box(Math.Min(a.Y,b.Y), Math.Max(a.Y,b.Y));
            }
            else if (Shape == Nsc.DetectorRegionShape.Circle)
            {
                var dy = Math.Abs(b.Y - a.Y);
                if (v.PolarGrid) dy = Math.Min(dy, v.PixelsY - dy);
                var r = Math.Sqrt(Math.Pow(b.X - a.X, 2) + (double)dy * dy);
                var radii = Map(a.X + r, a.Y + r) - Map(a.X, a.Y);
                for (var j = v.PolarGrid ? -1 : 0; j <= (v.PolarGrid ? 1 : 0); j++)
                    dc.DrawEllipse(null, pen, Map(a.X, a.Y + j * v.PixelsY), Math.Abs(radii.X), Math.Abs(radii.Y));
            }
            else
            {
                var previous = b;
                foreach (var point in _vertices)
                {
                    dc.DrawLine(pen, Map(previous.X, previous.Y), Map(point.X, point.Y));
                    dc.DrawEllipse(null, pen, Map(point.X, point.Y), 3, 3);
                    previous = point;
                }
            }
        }
    }
}

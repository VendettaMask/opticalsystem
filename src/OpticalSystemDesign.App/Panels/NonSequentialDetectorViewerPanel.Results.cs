using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class NonSequentialDetectorViewerPanel
{
    private readonly IOpticalDocumentService? _documents;
    private readonly AnalysisResultTabs _tabs = new() { Name = "DetectorResults", TabStripPlacement = Avalonia.Controls.Dock.Bottom };
    private readonly Border _caption = new();
    private readonly Border _profileCaption = new();
    private readonly TextBlock _empty = UiLocalization.Preserve(new TextBlock
    {
        Name = "DetectorEmpty",
        FontSize = DisplayTypography.CardTitle,
        MaxWidth = 710,
        Margin = new Thickness(28),
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    });
    private readonly TextBlock _notice = UiLocalization.Preserve(new TextBlock
    {
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(10, 0),
        MaxWidth = 480,
        TextTrimming = TextTrimming.CharacterEllipsis
    });
    private readonly TextBox _report = UiLocalization.Preserve(new TextBox
    {
        Name = "DetectorReport",
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        Padding = new Thickness(16),
        Classes = { ProductFonts.NumericClass }
    });
    private readonly DataGrid _pixels = new()
    {
        Name = "DetectorPixels",
        IsReadOnly = true,
        AutoGenerateColumns = false,
        CanUserSortColumns = false,
        CanUserResizeColumns = true,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal
    };
    private readonly Button _copy = AnalysisPanel.IconButton("clipboard-copy-text", "复制文本");
    private readonly Button _csv = AnalysisPanel.IconButton("file-export-text", "导出 CSV");
    private readonly Button _png = AnalysisPanel.IconButton("file-export-image", "导出 PNG");
    private readonly TextBlock _pageLabel = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _previous = new() { Content = new LocalIcon { IconName = "action-previous", Width = 16, Height = 16 }, MinWidth = 34 };
    private readonly Button _next = new() { Content = new LocalIcon { IconName = "action-next", Width = 16, Height = 16 }, MinWidth = 34 };
    private const int PixelsPerPage = 512;
    private int _pageIndex;
    private UniformDiagramPage? CurrentSheet => (_tabs.SelectedItem as TabItem)?.Content is ResponsiveAnalysisPlotHost host
        ? host.Child as UniformDiagramPage : null;

    private Control BuildViewer()
    {
        var settings = SettingsPanelChrome.CreateToggleButton();
        settings.Name = "DetectorSettingsButton";
        var refresh = AnalysisPanel.IconButton("action-recalculate", "刷新结果");
        var commands = new WrapPanel
        {
            Classes = { "analysis-actions" },
            Children = { settings, refresh, _copy, _csv, _png, BuildRegionToggle(), _notice }
        };
        foreach (var command in new[] { refresh, _copy, _csv, _png })
            command.Margin = new Thickness(2, 0);
        refresh.Click += async (_, _) => await RefreshViewAsync();
        _copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(_report.Text ?? "");
        };
        _csv.Click += async (_, _) =>
        {
            try { await ExportCsvAsync(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            { ShowNotice(e.Message); }
        };
        _png.Click += async (_, _) => await ExportPngAsync();

        _empty.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        var main = new UniformDiagramPage(new Grid { Children = { _plot, _empty } }, _caption, preservePlotGeometry: true);
        var profile = new UniformDiagramPage(_profilePlot, _profileCaption);
        _tabs.ItemsSource = new[]
        {
            AnalysisPanel.AnalysisResultTab("绘图", new ResponsiveAnalysisPlotHost { Child = main }),
            AnalysisPanel.AnalysisResultTab("数据", BuildPixelTable()),
            AnalysisPanel.AnalysisResultTab("文本", _report),
            AnalysisPanel.AnalysisResultTab("剖面", new ResponsiveAnalysisPlotHost { Child = profile })
        };
        _tabs.SelectedIndex = 0;
        _tabs.BindThemeResource(TabControl.BackgroundProperty, ThemeResourceBindings.PlotBackground);
        _tabs.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, _tabs)) return;
            UpdateCommands();
            if (_tabs.SelectedIndex == 1) UpdatePixels();
        };
        _settingsHost = BuildSettings();
        settings.Click += async (_, _) =>
        {
            if (_settingsHost.IsVisible) await CloseSettingsAsync();
            else
            {
                _settingsHost.IsVisible = true;
                _settingsHost.UpdateLayout();
            }
        };
        KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Escape || !_settingsHost.IsVisible) return;
            e.Handled = true;
            await CloseSettingsAsync();
            settings.Focus();
        };
        _applyTimer.Tick += async (_, _) => await RefreshViewAsync();
        var overlay = new Grid { ClipToBounds = true, Children = { _tabs, _settingsHost } };
        var region = BuildRegionTools();
        DockPanel.SetDock(region, Avalonia.Controls.Dock.Top);
        return new AnalysisBookWorkspace(commands, new DockPanel { Children = { region, overlay } });
    }

    private void UpdateCommands()
    {
        _copy.IsEnabled = _csv.IsEnabled = _lastView is not null;
        _png.IsEnabled = _lastView is not null && CurrentSheet is not null;
    }

    private void ShowNotice(string message)
    {
        _notice.Text = message;
        ToolTip.SetTip(_notice, string.IsNullOrWhiteSpace(message) ? null : message);
    }

    private void ClearResult(string message, bool loading = false)
    {
        ResetRegion();
        _regionRequest = null;
        _lastView = null;
        _displayFrame = null;
        _trueColor.IsVisible = false;
        _plot.Series = _profilePlot.Series = Array.Empty<AnalysisSeriesDto>();
        _plot.IsVisible = false;
        _empty.IsVisible = true;
        _empty.Text = message;
        _statistics = _cursorValue = "";
        _report.Text = message;
        _pixels.ItemsSource = null;
        _pageIndex = 0;
        _pageLabel.Text = "";
        _next.IsEnabled = _previous.IsEnabled = false;
        _profileCaption.Child = null;
        _caption.Child = null;
        var title = _detector.SelectedItem?.ToString() ?? UiLocalization.Text("探测器查看器");
        _caption.Child = MakeCaption(title, null, new TextBlock());
        if (!loading)
        {
            _tabs.SelectedIndex = 0;
            foreach (var tab in _tabs.Items.OfType<TabItem>().Skip(1)) tab.IsEnabled = false;
        }
        ShowNotice("");
        UpdateCommands();
    }

    private Control MakeCaption(string title, string? detail, Control statistics, TextBlock? pixel = null)
    {
        var path = _documents?.CurrentPath;
        var summary = new StackPanel { Spacing = 3, Margin = new Thickness(16, 8), VerticalAlignment = VerticalAlignment.Center };
        var heading = UiLocalization.Preserve(new TextBlock
        {
            Text = title,
            FontSize = DisplayTypography.CardTitle,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        ToolTip.SetTip(heading, title);
        summary.Children.Add(heading);
        if (!string.IsNullOrEmpty(detail))
        {
            var line = UiLocalization.Preserve(new TextBlock
            {
                Text = detail,
                FontSize = DisplayTypography.Caption,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            line.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
            summary.Children.Add(line);
        }
        summary.Children.Add(statistics);
        if (pixel is not null) summary.Children.Add(pixel);
        return PlotCaption.Create(summary, string.IsNullOrEmpty(path) ? _documentName : Path.GetFileName(path),
            string.IsNullOrEmpty(path) ? UiLocalization.Text("探测器查看器") : _documentName, "AnalysisCompanyLogo");
    }

    private void Present(NonSequentialDetectorViewDto view)
    {
        _plot.IsVisible = true;
        _empty.IsVisible = false;
        foreach (var tab in _tabs.Items.OfType<TabItem>().Skip(1)) tab.IsEnabled = true;
        _applied = ReadSettings();
        var time = _applied.Database is { } file ? Path.GetFileName(file)
            : _session?.UpdatedUtc.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss");
        var detail = string.Join("   ·   ", new[] { time, $"{view.PixelsX} × {view.PixelsY}",
            DataName(view.DataType), _wavelength.SelectedItem?.ToString() }.Where(x => !string.IsNullOrEmpty(x)));
        var title = $"{UiLocalization.Text("探测器查看器")}   {view.DetectorName}";
        if (view.IsStale) title += UiLocalization.Text(" · 结果已过期");
        _caption.Child = null;
        _profileCaption.Child = null;
        // Each page owns its summary controls, including while the tab is detached.
        _caption.Child = MakeCaption(title, detail, SummaryText(), PixelText());
        _profileCaption.Child = MakeCaption($"{view.DetectorName}   {_profilePlot.PlotOptions?.Title}", detail, SummaryText());
        _report.Text = string.Join(Environment.NewLine, new[]
        {
            title, detail, "", _statistics, _cursorValue, "",
            $"{UiLocalization.Text("数据来源")}  {(_applied.Database ?? (_session is { IsTemporaryDatabase: true } ? UiLocalization.Text("当前追迹结果") : view.ResultSource))}",
            $"{UiLocalization.Text("路径筛选")}  {(string.IsNullOrWhiteSpace(_filter.Text) ? "—" : _filter.Text)}",
            $"X   {view.XMinimum:G8} … {view.XMaximum:G8} {view.XUnit}",
            $"Y   {view.YMinimum:G8} … {view.YMaximum:G8} {view.YUnit}"
        });
        _pixels.ItemsSource = null;
        if (_tabs.SelectedIndex == 1) UpdatePixels();
        ShowNotice("");
        UpdateCommands();

        TextBlock SummaryText()
        {
            var text = UiLocalization.Preserve(new TextBlock
            {
                Text = _statistics,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 3,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = DisplayTypography.CompactBody
            });
            ToolTip.SetTip(text, text.Text);
            return text;
        }
        TextBlock PixelText()
        {
            var text = UiLocalization.Preserve(new TextBlock { Text = _cursorValue, FontSize = DisplayTypography.Caption });
            text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
            return text;
        }
    }

    private void InspectPixel()
    {
        if (_reloadingChoices || EditingManually || _lastView is not { } view) return;
        UpdateCursorValue();
        Present(view);
    }

    private sealed record PixelRow(int X, int Y, string U, string V, string Raw, string Display);

    private Control BuildPixelTable()
    {
        void Column(string label, string property, int width)
        {
            _pixels.Columns.Add(new DataGridTextColumn
            {
                Header = label,
                Binding = new Binding(property),
                Width = new DataGridLength(width, DataGridLengthUnitType.Star),
                MinWidth = width
            });
        }
        Column("X", nameof(PixelRow.X), 64);
        Column("Y", nameof(PixelRow.Y), 64);
        Column("X", nameof(PixelRow.U), 112);
        Column("Y", nameof(PixelRow.V), 112);
        Column("", nameof(PixelRow.Raw), 134);
        Column("", nameof(PixelRow.Display), 134);
        _previous.Click += (_, _) => { _pageIndex--; UpdatePixels(); };
        _next.Click += (_, _) => { _pageIndex++; UpdatePixels(); };
        AutomationProperties.SetName(_previous, UiLocalization.Text("上一页"));
        AutomationProperties.SetName(_next, UiLocalization.Text("下一页"));
        var pager = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(10, 5),
            Spacing = 10,
            Children = { _previous, _pageLabel, _next }
        };
        DockPanel.SetDock(pager, Avalonia.Controls.Dock.Bottom);
        return new DockPanel { Children = { pager, _pixels } };
    }

    private void UpdatePixels()
    {
        if (_lastView is not { } view || _displayFrame is not { } frame) return;
        _pixels.Columns[0].Header = UiLocalization.Text("像素 X");
        _pixels.Columns[1].Header = UiLocalization.Text("像素 Y");
        _pixels.Columns[2].Header = _plot.Series[0].XAxisLabel;
        _pixels.Columns[3].Header = _plot.Series[0].YAxisLabel;
        _pixels.Columns[4].Header = $"{UiLocalization.Text("原始值")} ({view.ValueUnit})";
        _pixels.Columns[5].Header = $"{UiLocalization.Text("显示值")} ({frame.ValueUnit})";
        var total = view.Values.Count;
        _pageIndex = Math.Clamp(_pageIndex, 0, Math.Max(0, (total - 1) / PixelsPerPage));
        var start = _pageIndex * PixelsPerPage;
        var count = Math.Min(PixelsPerPage, total - start);
        _previous.IsEnabled = start > 0;
        _next.IsEnabled = start + count < total;
        _pageLabel.Text = $"{start + 1:N0} – {start + count:N0} / {total:N0}";
        static string Format(double n) => double.IsFinite(n) ? n.ToString("G10") : "—";
        _pixels.ItemsSource = Enumerable.Range(start, count).Select(i =>
        {
            var x = i % view.PixelsX;
            var y = i / view.PixelsX;
            return new PixelRow(x, y, Format(view.XCoordinate(x)), Format(view.YCoordinate(y)),
                Format(view.Values[i]), Format(frame.Values[i]));
        }).ToArray();
    }
}

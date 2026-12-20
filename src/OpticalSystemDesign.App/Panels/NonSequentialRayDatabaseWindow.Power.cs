using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class NonSequentialRayDatabaseWindow
{
    private readonly TextBox _powerId = new() { Name = "nsc-power-id", Width = 112, Text = "1" };
    private readonly TextBlock _powerSummary = UiLocalization.Preserve(new TextBlock
    { Name = "nsc-power-summary", TextWrapping = TextWrapping.Wrap });
    private readonly OperationStatusBar _powerOperation = new();
    private readonly SelectableTextBlock _powerDetail = UiLocalization.Preserve(new SelectableTextBlock
    { Name = "nsc-power-selection", TextWrapping = TextWrapping.Wrap });
    private readonly DataGrid _powerTable = new()
    {
        Name = "nsc-power-table",
        AutoGenerateColumns = false,
        IsReadOnly = true,
        CanUserResizeColumns = true,
        CanUserReorderColumns = false,
        CanUserSortColumns = false,
        SelectionMode = DataGridSelectionMode.Single,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        RowHeight = UiDensity.CompactTableRowHeight,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight,
        GridLinesVisibility = DataGridGridLinesVisibility.All,
        FrozenColumnCount = 1
    };
    private CancellationTokenSource? _powerCancellation;
    private NonSequentialBranchPowerDto? _powerReport;
    private string? _powerError;

    private TabItem CreatePowerTab()
    {
        var tab = new TabItem { Name = "nsc-power-tab" };
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var run = new Button { ContentTemplate = LocalIconLabel.Template("ray-path-analysis"), Name = "nsc-power-run", MinWidth = 88 };
        var help = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var controls = new WrapPanel { Children = { label, _powerId, run } };
        foreach (var child in controls.Children) child.Margin = new Thickness(0, 0, 8, 4);
        _powerTable.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        void Add(string text, string member)
        {
            var column = new DataGridTextColumn
            {
                Binding = new Binding(member) { Mode = BindingMode.OneWay },
                Width = DataGridLength.Auto
            };
            UiLocalization.BindLanguage(column, () => column.Header = UiLocalization.Text(text));
            _powerTable.Columns.Add(column);
        }
        Add("读数位置", nameof(PowerRow.Location));
        Add("对象编号", nameof(PowerRow.ObjectNumber));
        Add("物理功率 (W)", nameof(PowerRow.Physical));
        Add("相位对照读数 (W)", nameof(PowerRow.Comparison));
        Add("对照减物理 (W)", nameof(PowerRow.Difference));
        _powerTable.SelectionChanged += (_, _) => PresentPowerDetail();
        _powerTable.SizeChanged += (_, _) => PresentPowerDetail();
        var content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto"),
            RowSpacing = 8,
            Margin = new Thickness(4, 8, 4, 0)
        };
        foreach (Control child in new Control[] { controls, _powerSummary, _powerTable, _powerDetail, help, _powerOperation })
        {
            Grid.SetRow(child, content.Children.Count);
            content.Children.Add(child);
        }
        tab.Content = _powerOperation.WithProgress(content, "功率对照");
        UiLocalization.BindLanguage(tab, () =>
        {
            tab.Header = UiLocalization.Text("功率对照");
            label.Text = UiLocalization.Text("分支 ID");
            AutomationProperties.SetName(_powerId, label.Text);
            AutomationProperties.SetName(_powerTable, UiLocalization.Text("功率对照"));
            run.Content = UiLocalization.Text("读取分支功率");
            help.Text = UiLocalization.Text("仅显示该分支的入射功率、探测贡献及非零像元。相位对照读数用于复核舍入差异，不计入能量收支或优化。");
            PresentPower();
        });
        _powerId.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty) ResetPower();
        };
        _branchId.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty && !string.IsNullOrWhiteSpace(_branchId.Text))
                _powerId.Text = _branchId.Text;
        };
        run.Click += async (_, _) => await ReadPowerAsync();
        _service.SessionChanged += OnPowerSessionChanged;
        return tab;
    }

    private void OnPowerSessionChanged(object? sender, NonSequentialTraceSessionDto? session)
    {
        void Refresh()
        {
            if (_closed) return;
            if (session is not null && _inspected is { } current &&
                string.Equals(session.RayDatabasePath, current.Path, StringComparison.OrdinalIgnoreCase))
            {
                _inspected = current with { IsStale = session.IsStale || current.SceneHash != session.SceneHash };
                PresentDatabaseSummary();
            }
            ResetPower();
        }
        if (Dispatcher.UIThread.CheckAccess()) Refresh();
        else Dispatcher.UIThread.Post(Refresh);
    }

    private void ResetPower()
    {
        if (_closed) return;
        _powerCancellation?.Cancel();
        _powerCancellation = null;
        _powerReport = null;
        _powerError = null;
        _powerTable.ItemsSource = null;
        _powerDetail.Text = null;
        _powerDetail.IsVisible = false;
        _powerOperation.MarkIdle(UiLocalization.Text("功率对照"));
        PresentPower();
    }

    private void ClosePowerTab()
    {
        _service.SessionChanged -= OnPowerSessionChanged;
        _powerCancellation?.Cancel();
        _powerOperation.Dispose();
    }

    internal async Task ReadPowerAsync()
    {
        if (_closed) return;
        ResetPower();
        if (!long.TryParse(_powerId.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
        {
            _powerError = "请输入有效分支 ID。";
            PresentPower();
            return;
        }
        using var stop = new CancellationTokenSource();
        _powerCancellation = stop;
        _powerOperation.Start("正在读取分支功率…", stop.Cancel);
        try
        {
            var report = await Task.Run(() => _service.GetRayDatabaseBranchPower(_path, id, stop.Token), stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            if (_closed || _powerCancellation != stop) return;
            _powerReport = report;
            _powerOperation.MarkSynced(UiLocalization.Text("已完成"));
            PresentPower();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            if (!_closed && _powerCancellation == stop) _powerOperation.MarkIdle(UiLocalization.Text("已取消计算"));
        }
        catch (Exception error)
        {
            if (_closed || _powerCancellation != stop) return;
            _powerError = error.Message;
            _powerOperation.MarkFailed(UiLocalization.Text("功率对照"));
            PresentPower();
        }
        finally { if (_powerCancellation == stop) _powerCancellation = null; }
    }

    private void PresentPower()
    {
        if (_closed) return;
        if (_powerReport is not { } result)
        {
            _powerSummary.Text = UiLocalization.Text(_powerError ?? "选择光线或输入分支 ID，读取确定性、无分裂的非相干偏振光路。");
            return;
        }
        var report = result.Readings;
        var rows = report.Segments.Select(s => new PowerRow(UiLocalization.Format("光段 {0}", s.SegmentIndex + 1),
            result.ObjectNumbers[s.ObjectId], s.PhysicalPowerWatts, s.ComparisonPowerWatts)).ToList();
        int number = result.ObjectNumbers[report.DetectorId];
        rows.Add(new(UiLocalization.Text("探测贡献"), number, report.PhysicalPowerWatts, report.ComparisonPowerWatts));
        rows.AddRange(report.Pixels.Select(p => new PowerRow(UiLocalization.Format("波长 {0} · 像元 {1}",
            p.WavelengthNumber, p.PixelNumber), number, p.PhysicalPowerWatts, p.ComparisonPowerWatts)));
        var selected = _powerTable.SelectedIndex;
        _powerTable.ItemsSource = rows;
        _powerTable.SelectedIndex = selected >= 0 && selected < rows.Count ? selected : report.Segments.Count;
        PresentPowerDetail();
        _powerSummary.Text = UiLocalization.Format("分支 {0} · {1} nm · 光段数 {2}", report.BranchId,
            report.WavelengthNanometers.ToString("G12", CultureInfo.InvariantCulture), report.Segments.Count);
    }

    private void PresentPowerDetail()
    {
        _powerDetail.IsVisible = _powerTable.SelectedItem is PowerRow
            && _powerTable.Bounds.Width < _powerTable.Columns.Sum(c => c.ActualWidth);
        if (!_powerDetail.IsVisible || _powerTable.SelectedItem is not PowerRow row) return;
        _powerDetail.Text = string.Join(Environment.NewLine,
            UiLocalization.Text("物理功率 (W)") + "  " + row.Physical,
            UiLocalization.Text("相位对照读数 (W)") + "  " + row.Comparison,
            UiLocalization.Text("对照减物理 (W)") + "  " + row.Difference);
    }

    private sealed record PowerRow(string Location, int ObjectNumber, double Watts, double Reading)
    {
        public string Physical => Watts.ToString("G17", CultureInfo.InvariantCulture);
        public string Comparison => Reading.ToString("G17", CultureInfo.InvariantCulture);
        public string Difference => (Reading - Watts).ToString("G9", CultureInfo.InvariantCulture);
    }
}

using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using Nsc = OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.App.Panels;

internal static class NonSequentialMonitors
{
    private static readonly ConditionalWeakTable<INonSequentialAnalysisService, List<Nsc.PowerMonitor>> Lists = new();
    internal static List<Nsc.PowerMonitor> For(INonSequentialAnalysisService service) => Lists.GetOrCreateValue(service);
    internal static Nsc.DetectorRegion Entire(NonSequentialObjectRowDto row)
        => row.Parameters switch
        {
            DetectorRectangleParameters d => new(row.Id, d.PixelsX, d.PixelsY,
                d.Polar is null ? Nsc.DetectorChannel.Position : Nsc.DetectorChannel.Angle, Polar: d.Polar is not null),
            DetectorVolumeParameters v => new(row.Id, v.Volume.PixelsX, v.Volume.PixelsY, Nsc.DetectorChannel.Volume),
            _ => throw new ArgumentException()
        };
}

internal sealed partial class NonSequentialTraceControlWindow
{
    private readonly CheckBox _converge = new() { Name = "nsc-converge", Content = "收敛追迹" };
    private readonly StackPanel _monitorRows = new() { Spacing = 5 };
    private readonly NumericUpDown _budget = new() { Name = "nsc-budget", Minimum = 1, Maximum = int.MaxValue,
        Value = 20, Increment = 100000, FormatString = "N0" };
    private readonly TextBlock _batchHint = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _checks = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _balance = new() { Name = "nsc-balance", Content = "能量收支" };
    private List<Nsc.PowerMonitor> Targets => NonSequentialMonitors.For(_service);

    private void AddConvergenceControls(Expander advanced)
    {
        var detectors = _documentService.GetDocument().Objects.Where(o => o.Enabled &&
            o.Parameters is DetectorRectangleParameters or DetectorVolumeParameters).ToArray();
        var pick = new ComboBox { ItemsSource = detectors.Select(d => $"{d.ObjectNumber} · {d.Name}").ToArray(),
            SelectedIndex = detectors.Length > 0 ? 0 : -1, HorizontalAlignment = HorizontalAlignment.Stretch };
        var add = new Button { Name = "nsc-monitor-all", Content = "加入整幅", IsEnabled = detectors.Length != 0 };
        add.Click += (_, _) =>
        {
            if (pick.SelectedIndex < 0) return;
            var d = detectors[pick.SelectedIndex];
            var selection = NonSequentialMonitors.Entire(d);
            if (!Targets.Any(t => t.Region == selection)) Targets.Add(new($"{d.ObjectNumber} · {d.Name} · 整幅", selection));
            RefreshMonitors();
        };
        DockPanel.SetDock(add, Avalonia.Controls.Dock.Right);
        var options = new StackPanel
        {
            IsVisible = false, Spacing = 6, Children =
            {
                Row("总光线上限", _budget), _batchHint,
                new DockPanel { Children = { add, pick } },
                new TextBlock { Text = "监测功率 · 允许相对标准误差 (%)", TextWrapping = TextWrapping.Wrap },
                _monitorRows, _checks
            }
        };
        _balance.Click += (_, _) => ShowPowerDetails();
        _fields.Children.Add(new WrapPanel { ItemSpacing = 16, Children = { _converge, _balance } });
        _fields.Children.Add(options);
        _converge.IsCheckedChanged += (_, _) =>
        {
            var enabled = _converge.IsChecked == true;
            if (enabled) _saveDatabase.IsChecked = true;
            advanced.IsVisible = !enabled;
            options.IsVisible = enabled;
            _start.Content = UiLocalization.Text(enabled ? "开始收敛追迹" : "清空并追迹");
            RefreshMonitors();
            RefreshControls();
        };
        _source.SelectionChanged += (_, _) => UpdateBudget(true);
        _budget.ValueChanged += (_, _) => UpdateBudget();
        UpdateBudget(true);
    }

    private void UpdateBudget(bool initialize = false)
    {
        var source = (_source.SelectedItem as SourceChoice)?.Id;
        long rays = 0;
        foreach (var item in _documentService.GetDocument().Objects)
            if (item.Enabled && (source is null || item.Id == source) && item.Parameters is SourceParameters p)
                rays += (long)p.AnalysisRayCount * (p switch
                {
                    SourceFileParameters file => file.Rows * file.Columns,
                    SourceEllipseParameters ellipse => ellipse.HexagonalArray?.Count ?? 1,
                    _ => 1
                });
        if (initialize && rays > 0) _budget.Value = Math.Min(int.MaxValue, 20L * rays);
        var batches = rays > 0 ? (long)(_budget.Value ?? 0) / rays : 0;
        _batchHint.Text = $"每批 {rays:N0} 条 · 最多 {batches:N0} 批 · 第 8 批起连续 3 次达标停止" +
            (batches < 10 ? $"\n预算不足 10 批，最早需 {10 * rays:N0} 条。" : "");
    }

    private void RefreshMonitors()
    {
        _checks.Text = "";
        _monitorRows.Children.Clear();
        foreach (var i in Enumerable.Range(0, Targets.Count))
        {
            var t = Targets[i];
            var threshold = new NumericUpDown { Name = $"nsc-limit-{i}", Minimum = .000001m, Maximum = 100000m,
                Increment = .1m, Width = 103, Value = (decimal)t.RelativeLimit * 100 };
            var remove = new Button { Content = "移除" };
            threshold.ValueChanged += (_, _) =>
            {
                if (threshold.Value is decimal v && v > 0 && i < Targets.Count)
                    Targets[i] = Targets[i] with { RelativeLimit = (double)(v / 100m) };
            };
            remove.Click += (_, _) => { Targets.RemoveAt(i); RefreshMonitors(); };
            DockPanel.SetDock(threshold, Avalonia.Controls.Dock.Right); DockPanel.SetDock(remove, Avalonia.Controls.Dock.Right);
            _monitorRows.Children.Add(new DockPanel { Children =
                { remove, threshold, new TextBlock { Text = t.Name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center } } });
        }
        if (Targets.Count == 0)
            _monitorRows.Children.Add(new TextBlock { Text = "加入整幅或在探测器查看器中圈选区域。", TextWrapping = TextWrapping.Wrap });
    }

    private static string Describe(Nsc.ConvergenceCheck check, IReadOnlyList<Nsc.PowerMonitor> targets)
    {
        var lines = new List<string> { UiLocalization.Format("第 {0} 批 · 连续达标 {1}/3", check.Batch, check.Streak) };
        for (int i = 0; i < check.Estimates.Count; i++)
        {
            var e = check.Estimates[i];
            var error = e.RelativeError is double value ? value.ToString("P3", CultureInfo.CurrentCulture) : UiLocalization.Text("误差不可估计");
            var state = check.Batch < 8 ? "采样中" : e.Passed ? "达标" : "未达标";
            lines.Add($"{targets[i].Name}  {e.MeanWatts:G7} W  ·  {error}  ·  {UiLocalization.Text(state)}");
        }
        return string.Join("\n", lines);
    }

    private void ShowPowerDetails()
    {
        if (_service.GetCurrentSession() is not { } session) return;
        var numbers = _documentService.GetDocument().Objects.ToDictionary(x => x.Id, x => $"{x.ObjectNumber} {x.Name}");
        string Name(Guid? id) => id is Guid key ? numbers.GetValueOrDefault(key) ?? key.ToString() : "系统";
        var grid = new DataGrid
        {
            Name = "nsc-energy-table", IsReadOnly = true, CanUserSortColumns = true, AutoGenerateColumns = false,
            ItemsSource = session.PowerRows?.Select(r => new
            {
                Source = Name(r.Source), Wave = r.WavelengthNm == 0 ? "连续谱" : r.WavelengthNm.ToString("G9"),
                Object = Name(r.ObjectId), r.Face, r.Incidences, r.Incident, r.Reflected, r.Transmitted, r.Absorbed,
                r.Detected, r.Observed, r.Escaped, r.Truncated, r.Repeated, r.Gain
            }).ToArray()
        };
        string[] keys = ["Source","Wave","Object","Face","Incidences","Incident","Reflected","Transmitted","Absorbed",
            "Detected","Observed","Escaped","Truncated","Repeated","Gain"];
        string[] labels = ["光源","波长 (nm)","对象","面","次数","发射 / 入射","反射","透射","吸收","探测","非吸收读数","逃逸","截断","重复入射","增益"];
        for (var i = 0; i < keys.Length; i++)
            grid.Columns.Add(new DataGridTextColumn { Header = UiLocalization.Text(labels[i]), Binding = new Avalonia.Data.Binding(keys[i])
                { StringFormat = i >= 5 ? "{0:G8}" : null }, MinWidth = 78 });
        var tabs = new TabControl();
        var pages = new List<TabItem> { new() { Header = "功率 (W)", Content = grid } };
        if (session.Convergence is { } report)
            pages.Add(new TabItem { Header = "收敛记录", Content = new ScrollViewer { Content = new SelectableTextBlock
                { Text = UiLocalization.Text(report.StopReason) + "\n" + report.SamplingWarning + "\n" +
                    string.Join("\n\n", report.History.Select(h => Describe(h, report.Targets))), TextWrapping = TextWrapping.Wrap } } });
        tabs.ItemsSource = pages; tabs.SelectedIndex = 0;
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8),
            Text = (session.IsStale ? "场景已改变，以下为历史结果。 " : "") +
                (session.PowerRows is null ? "逐面明细未记录。" :
                 "系统行按光源和发射波长汇总。逐面行按入射波长统计，重复入射和非吸收读数已包含在入射功率内。") };
        DockPanel.SetDock(note, Avalonia.Controls.Dock.Top);
        var dialog = new Window { Title = "能量收支", Width = 1060, Height = 540, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel { Children = { note, tabs } } };
        ThemeChrome.ApplyDialogDecoration(dialog);
        _ = dialog.ShowDialog(this);
    }
}

using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private Button CreateMeritCommand()
    {
        var button = CommandButton("原始评价函数");
        button.Name = "nsc-evaluate-original-merit";
        button.ContentTemplate = LocalIconLabel.Template("merit-function-editor");
        UiLocalization.BindLanguage(button, () =>
        {
            AutomationProperties.SetName(button, UiLocalization.Text("原始评价函数"));
            ToolTip.SetTip(button, UiLocalization.Text("用当前场景计算原件中的评价行。仅查看结果，不执行优化或 LightningTrace。"));
        });
        button.Click += async (_, _) =>
        {
            if (_disposed || _meritWindow is not null || _document?.OriginalDesign is not { MeritFunction.Count: > 0 } original ||
                TopLevel.GetTopLevel(this) is not Window owner) return;
            try
            {
                _meritWindow = new NonSequentialMeritWindow(_service.EvaluateOriginalMeritAsync, _events, original.FileName);
                await _meritWindow.ShowDialog(owner);
            }
            catch (Exception error) { if (!_disposed) _summary.Text = error.Message; }
            finally { _meritWindow = null; }
        };
        return button;
    }
}

internal sealed class NonSequentialMeritWindow : Window
{
    private readonly OperationStatusBar _operation = new();
    private readonly TextBlock _summary = UiLocalization.Preserve(new TextBlock
    { Name = "nsc-merit-summary", TextWrapping = TextWrapping.Wrap });
    private readonly SelectableTextBlock _detail = UiLocalization.Preserve(new SelectableTextBlock
    { Name = "nsc-merit-detail", TextWrapping = TextWrapping.Wrap });
    private readonly DataGrid _grid = new()
    {
        Name = "nsc-merit-rows",
        AutoGenerateColumns = false,
        IsReadOnly = true,
        CanUserResizeColumns = true,
        CanUserSortColumns = false,
        CanUserReorderColumns = false,
        SelectionMode = DataGridSelectionMode.Single,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        RowHeight = UiDensity.CompactTableRowHeight,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight,
        GridLinesVisibility = DataGridGridLinesVisibility.All,
        FrozenColumnCount = 1
    };
    private readonly IWorkspaceEventStream _events;
    private readonly long _revision;
    private CancellationTokenSource? _cancellation;
    private ZemaxNscMeritResult? _result;
    private bool _closed;

    internal NonSequentialMeritWindow(Func<CancellationToken, Task<ZemaxNscMeritResult>> evaluate,
        IWorkspaceEventStream events, string fileName)
    {
        _events = events;
        _revision = events.Revision;
        Width = 980;
        Height = 560;
        MinWidth = 380;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Workspace);
        _grid.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        _grid.BindThemeResource(DataGrid.BorderBrushProperty, ThemeResourceBindings.Border);
        AddColumn("评价行号", nameof(MeritRow.Number));
        AddColumn("评价操作数", nameof(MeritRow.Keyword));
        AddColumn("状态", nameof(MeritRow.Status));
        AddColumn("数值", nameof(MeritRow.Value));
        AddColumn("单位", nameof(MeritRow.Unit));
        AddColumn("目标值", nameof(MeritRow.Target));
        AddColumn("权重", nameof(MeritRow.Weight));
        AddColumn("源行", nameof(MeritRow.Line));
        AddColumn("说明", nameof(MeritRow.Detail), new DataGridLength(DisplayTypography.Scale(440)));
        _grid.SelectionChanged += (_, _) => _detail.Text = (_grid.SelectedItem as MeritRow)?.Detail;
        var close = new Button { Content = "关闭", IsCancel = true, MinWidth = 80 };
        close.Click += (_, _) => Close();
        var footer = new DockPanel();
        DockPanel.SetDock(close, Avalonia.Controls.Dock.Right);
        footer.Children.Add(close);
        footer.Children.Add(_operation);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), RowSpacing = 8, Margin = new Thickness(12) };
        var detail = new ScrollViewer { Content = _detail, MaxHeight = 100 };
        Grid.SetRow(_grid, 1);
        Grid.SetRow(detail, 2);
        Grid.SetRow(footer, 3);
        content.Children.Add(_summary);
        content.Children.Add(_grid);
        content.Children.Add(detail);
        content.Children.Add(footer);
        Content = _operation.WithProgress(content, "原始评价函数");
        UiLocalization.BindLanguage(this, () =>
        {
            Title = UiLocalization.Text("原始评价函数（只读）") + " · " + fileName;
            AutomationProperties.SetName(_grid, UiLocalization.Text("原始评价函数"));
            AutomationProperties.SetName(_detail, UiLocalization.Text("说明"));
            PresentResult();
        });
        Opened += async (_, _) => await EvaluateAsync(evaluate);
        Closed += (_, _) =>
        {
            _closed = true;
            _cancellation?.Cancel();
            _operation.Dispose();
        };
        ThemeChrome.ApplyDialogDecoration(this);
        DisplayTypography.Apply(this);
        UiLocalization.Attach(this);
    }

    private void AddColumn(string title, string property, DataGridLength? width = null)
    {
        var column = new DataGridTextColumn
        {
            IsReadOnly = true,
            Binding = new Binding(property) { Mode = BindingMode.OneWay },
            Width = width ?? DataGridLength.Auto
        };
        UiLocalization.BindLanguage(column, () => column.Header = UiLocalization.Text(title));
        _grid.Columns.Add(column);
    }

    internal void InvalidateSnapshot()
    {
        if (_closed || _events.Revision == _revision) return;
        _cancellation?.Cancel();
        _result = null;
        _grid.ItemsSource = null;
        _summary.Text = UiLocalization.Text("场景已改变。请重新打开原始评价函数。");
        _detail.Text = null;
        _operation.MarkStale(UiLocalization.Text("结果需更新"));
    }

    private async Task EvaluateAsync(Func<CancellationToken, Task<ZemaxNscMeritResult>> evaluate)
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _operation.Start("正在计算原始评价函数…", cancellation.Cancel);
        try
        {
            var result = await evaluate(cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_closed) return;
            if (_events.Revision != _revision) { InvalidateSnapshot(); return; }
            _result = result;
            PresentResult();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed && _events.Revision == _revision) _operation.MarkIdle(UiLocalization.Text("已取消计算"));
        }
        catch (Exception error)
        {
            if (_closed || _events.Revision != _revision) return;
            _operation.MarkFailed(UiLocalization.Text("评价计算失败"));
            _detail.Text = error.Message;
        }
        finally { _cancellation = null; }
    }

    private void PresentResult()
    {
        if (_closed || _result is not { } result) return;
        var selected = Math.Max(0, _grid.SelectedIndex);
        _summary.Text = UiLocalization.Format("共 {0} 行 · 追迹 {1} 次 · 未支持 {2} 行 · 已阻断 {3} 行",
            result.Rows.Count, result.TraceCount, result.Rows.Count(row => row.Status == "Unsupported"),
            result.Rows.Count(row => row.Status == "Blocked"));
        _grid.ItemsSource = result.Rows.Select(MeritRow.From).ToArray();
        if (selected < result.Rows.Count) _grid.SelectedIndex = selected;
        if (result.Complete) _operation.MarkSynced(UiLocalization.Text("已完成"));
        else _operation.MarkStale(UiLocalization.Text("部分评价行未计算"));
    }

    private sealed record MeritRow(int Number, int Line, string Keyword, string Status, string? Value, string Unit,
        string? Target, string? Weight, string Detail)
    {
        internal static MeritRow From(ZemaxNscMeritRow row)
        {
            var status = row.Status switch
            {
                "Evaluated" => UiLocalization.Text("已求值"),
                "Comment" => UiLocalization.Text("注释"),
                "Unsupported" => UiLocalization.Text("未支持"),
                "Blocked" => UiLocalization.Text("已阻断"),
                _ => row.Status
            };
            var comment = row.Status == "Comment";
            return new(row.Number, row.Line, row.Keyword, status, row.Value?.ToString("G17", CultureInfo.InvariantCulture),
                row.Unit, comment ? null : row.Target.ToString("G17", CultureInfo.InvariantCulture),
                comment ? null : row.Weight.ToString("G17", CultureInfo.InvariantCulture),
                row.Keyword == "BLNK" ? row.Detail : UiLocalization.Text(row.Detail));
        }
    }
}

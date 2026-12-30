using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class TolerancingPanel
{
    private sealed class AllocationInput(ToleranceOperandDto row)
    {
        public int Row => row.Index;
        public string Code => ToleranceOperandEditorRow.CodeFor(row.Kind);
        public int Surface => row.SurfaceNumber;
        public string Cost { get; set; } = "1";
        public string Floor { get; set; } = "10";
        public string Range => $"{row.Minimum:G8} … {row.Maximum:G8}";
        public string Suggested { get; set; } = "";
        public string Retained { get; set; } = "";
        public string Expense { get; set; } = "";
    }

    private async Task ShowAllocationAsync()
    {
        if (_disposed || _operationStatus.Kind == OperationStatusKind.Running
            || TopLevel.GetTopLevel(this) is not Window owner || !CommitOperandEdit()) return;
        var source = _operands.Select(row => row.ToDto()).ToArray();
        var request = CreateRequest(CurrentRunOptions(), source);
        var input = source.Where(o => o.Enabled && !o.Kind.IsCompensator() && o.Kind is not
            (ToleranceOperandKind.TestWavelength or ToleranceOperandKind.Statistics or ToleranceOperandKind.RandomSeed
             or ToleranceOperandKind.MechanicalPivot or ToleranceOperandKind.Unmapped)).Select(o => new AllocationInput(o)).ToArray();
        var revision = _events.Revision;
        var budget = new TextBox { Width = 135, Text = CurrentResult?.SensitivityStatistics?.RssEstimatedChange };
        var preview = new Button { Content = UiLocalization.Text("分配并复算") };
        var apply = new Button { Content = UiLocalization.Text("应用已验证范围"), IsEnabled = false };
        var close = new Button { Content = UiLocalization.Text("关闭") };
        var summary = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        var table = CreateGrid();
        table.ItemsSource = input;
        void Column(string header, string key, double width, bool editable = false) =>
            table.Columns.Add(new DataGridTextColumn
            {
                Header = UiLocalization.Text(header), Binding = editable ? TwoWay(key) : new Binding(key),
                Width = Pixels(width), IsReadOnly = !editable
            });
        Column("行", nameof(AllocationInput.Row), 48);
        Column("类型", nameof(AllocationInput.Code), 78);
        Column("表面", nameof(AllocationInput.Surface), 58);
        Column("原范围", nameof(AllocationInput.Range), 170);
        Column("成本权重", nameof(AllocationInput.Cost), 94, true);
        Column("最小保留 %", nameof(AllocationInput.Floor), 106, true);
        Column("保留比例", nameof(AllocationInput.Retained), 86);
        Column("建议范围", nameof(AllocationInput.Suggested), 182);
        Column("相对增量成本", nameof(AllocationInput.Expense), 104);
        var inputs = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children = { new TextBlock { Text = UiLocalization.Text("RSS 变化预算") + " (" + request.Criterion.Unit() + ")",
                VerticalAlignment = VerticalAlignment.Center }, budget, preview }
        };
        var note = new TextBlock
        {
            Text = UiLocalization.Text("双击编辑成本权重和最小保留百分比。填 100 可锁定该行。相对增量成本 = 权重 × (1 / 保留比例 − 1)。"),
            TextWrapping = TextWrapping.Wrap
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { apply, close } };
        var body = new Grid { RowDefinitions = new("Auto,Auto,*,Auto,Auto"), RowSpacing = 10,
            Margin = new Thickness(16), Children = { inputs, note, table, summary, buttons } };
        for (var i = 0; i < body.Children.Count; i++) Grid.SetRow(body.Children[i], i);
        var dialog = new Window
        {
            Title = UiLocalization.Text("公差成本分配"), Width = 1010, Height = 610, MinWidth = 510, MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = body
        };
        ThemeChrome.ApplyDialogDecoration(dialog);
        using var cancellation = new CancellationTokenSource();
        ToleranceAllocationResult? verified = null;
        void Reset()
        {
            verified = null;
            apply.IsEnabled = false;
            summary.Text = "";
        }
        double Value(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : double.NaN;
        bool Matches() => !_disposed && _events.Revision == revision
            && _operands.Select(r => r.ToDto()).SequenceEqual(source);
        budget.TextChanged += (_, _) => Reset();
        table.BeginningEdit += (_, _) => Reset();
        preview.Click += async (_, _) =>
        {
            if (!table.CommitEdit(DataGridEditingUnit.Cell, true) || !table.CommitEdit(DataGridEditingUnit.Row, true)) return;
            Reset();
            preview.IsEnabled = table.IsEnabled = budget.IsEnabled = false;
            summary.Text = UiLocalization.Text("正在复算所有公差端点…");
            try
            {
                if (!Matches()) throw new InvalidOperationException("处方或公差已改变，请重新打开分配窗口。");
                var rules = input.Select(row => new ToleranceCostRule(row.Row, Value(row.Cost), Value(row.Floor) / 100)).ToArray();
                var result = await ToleranceAllocation.VerifyAsync(_tolerancing, request, Value(budget.Text), .1, rules, cancellation.Token);
                if (!dialog.IsVisible || !Matches() || result.SourceRevision != revision) return;
                var map = result.Rows.ToDictionary(r => r.Row);
                foreach (var item in input)
                {
                    var row = map[item.Row];
                    item.Suggested = $"{row.Minimum:G8} … {row.Maximum:G8}";
                    item.Retained = row.Fraction.ToString("P2");
                    item.Expense = row.AddedCost.ToString("G6");
                }
                table.ItemsSource = null;
                table.ItemsSource = input;
                summary.Text = string.Format(CultureInfo.CurrentCulture,
                    UiLocalization.Text("原 RSS {0:G7}    线性预估 {1:G7}    复算 RSS {2:G7}    相对增量成本 {3:G7}"),
                    result.OriginalRss, result.LinearRss, result.VerifiedRss, result.Rows.Sum(row => row.AddedCost));
                verified = result;
                apply.IsEnabled = result.Rows.Any(row => row.Fraction < 1);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (dialog.IsVisible) summary.Text = error.Message; }
            finally { preview.IsEnabled = table.IsEnabled = budget.IsEnabled = true; }
        };
        apply.Click += (_, _) =>
        {
            if (verified is null || !Matches())
            {
                Reset();
                summary.Text = UiLocalization.Text("处方或公差已改变，请重新打开分配窗口。");
                return;
            }
            ApplyInverseOperands(verified.Operands);
            MarkDirty();
            dialog.Close();
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Closed += (_, _) => cancellation.Cancel();
        await dialog.ShowDialog(owner);
    }
}

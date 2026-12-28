using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.App.ViewModels;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class OptimizationPanel : UserControl, IDisposable, IDisplaySettingsAware
{
    private readonly IOptimizationService _optimization;
    private readonly IWorkspaceEventStream _events;
    private readonly ObservableCollection<MeritOperandEditorRow> _rows = new();
    private readonly DataGrid _grid;
    private CopiedOperands? _clipboard;

    // Internal references follow the copied block even after the originals are removed.
    // External references follow their existing targets through insertions and deletions.
    private sealed class CopiedOperands(MeritOperandEditorRow[] selected)
    {
        internal readonly MeritOperandRowDto[] Rows = selected.Select(row => row.ToDto()).ToArray();
        private readonly Dictionary<int, int> _offsets = selected.Select((row, offset) => (row.Index, offset))
            .ToDictionary(pair => pair.Index, pair => pair.offset);
        private readonly Dictionary<int, int> _external = selected.SelectMany(row => row.ReferencedRows())
            .Except(selected.Select(row => row.Index)).ToDictionary(number => number);

        internal int Target(int number, int start) => _offsets.TryGetValue(number, out var offset)
            ? start + offset + 1 : _external.GetValueOrDefault(number, number);

        internal bool RemapExternal(Func<int, int> map)
        {
            foreach (var key in _external.Keys)
            {
                var next = map(_external[key]);
                if (next == 0) return false;
                _external[key] = next;
            }
            return true;
        }
    }
    private readonly OperandRowAppearance _rowAppearance;
    private readonly string[] _operandCodes;
    private readonly IReadOnlyDictionary<string, MeritOperandTypeDto> _operandTypes;
    private readonly DataGridColumn[] _parameterColumns = new DataGridColumn[8];
    private readonly TextBlock _summary = new()
    {
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly OperationStatusBar _operationStatus = new();
    private bool _refreshing;
    private bool _disposed;

    public OptimizationPanel(
        IPrescriptionService prescription,
        IOptimizationService optimization,
        IWorkspaceEventStream events,
        AppSettings? settings = null)
    {
        _optimization = optimization;
        _events = events;
        foreach (var binding in settings?.UserOperandPrograms ?? [])
        {
            if (binding is null) continue;
            try { _optimization.RestoreUserOperandProgram(binding); }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException) { }
        }
        var operandTypes = optimization.GetMeritOperandTypes();
        _operandCodes = operandTypes.Select(type => type.Code).ToArray();
        _operandTypes = operandTypes.ToDictionary(type => type.Code, StringComparer.OrdinalIgnoreCase);
        _grid = CreateGrid();
        _rowAppearance = new(_grid);

        OperandRowContextMenu.Attach(_grid, _events, item => (item as MeritOperandEditorRow)?.Index,
            insert: index => InsertOperand(index), delete: indices => RemoveOperands(indices.Select(i => _rows[i]).ToArray()),
            copy: indices => _clipboard = new(indices.Select(i => _rows[i]).ToArray()),
            paste: indices => InsertOperand(indices.Length == 0 ? 0 : indices[^1] + 1, _clipboard),
            pasteCount: _ => _clipboard?.Rows.Length ?? 0,
            isEmpty: () => _rows.Count == 0, move: MoveOperand, rowClipboardShortcuts: true);

        _summary.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.MutedText);
        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 5),
            Child = new WrapPanel { ItemSpacing = 12, Children = { _summary, _operationStatus } }
        };
        footer.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        footer.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        var root = new DockPanel { Children = { footer, _grid } };
        root.BindThemeResource(Panel.BackgroundProperty, ThemeResourceBindings.Workspace);
        Content = root;

        _events.Changed += OnWorkspaceChanged;
        Refresh();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _events.Changed -= OnWorkspaceChanged;
        _operationStatus.Dispose();
        _rowAppearance.Dispose();
    }

    public void RefreshDisplaySettings() => Refresh();

    private DataGrid CreateGrid()
    {
        var grid = new DataGrid
        {
            ItemsSource = _rows,
            Background = Brushes.Transparent,
            AutoGenerateColumns = false,
            CanUserReorderColumns = true,
            CanUserResizeColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.All,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            SelectionMode = DataGridSelectionMode.Extended,
            IsReadOnly = false,
            RowHeight = UiDensity.CompactTableRowHeight,
            ColumnHeaderHeight = UiDensity.TableHeaderHeight,
            FrozenColumnCount = 2,
            BorderThickness = new Avalonia.Thickness(1)
        };
        grid.BindThemeResource(DataGrid.BorderBrushProperty, ThemeResourceBindings.Border);
        grid.Columns.Add(TextColumn("#", nameof(MeritOperandEditorRow.Index), 44, true));
        grid.Columns.Add(TypeColumn());
        for (var index = 0; index < _parameterColumns.Length; index++)
        {
            _parameterColumns[index] = ParameterColumn(index);
            grid.Columns.Add(_parameterColumns[index]);
        }
        grid.Columns.Add(TextColumn("目标", nameof(MeritOperandEditorRow.Target), 88));
        grid.Columns.Add(TextColumn("权重", nameof(MeritOperandEditorRow.Weight), 82));
        grid.Columns.Add(TextColumn("当前值", nameof(MeritOperandEditorRow.ValueDisplay), 104, true));
        grid.Columns.Add(TextColumn("贡献", nameof(MeritOperandEditorRow.ContributionDisplay), 104, true));
        grid.Columns.Add(TextColumn("注释", nameof(MeritOperandEditorRow.Comment), 260));
        grid.Columns.Add(TextColumn("状态", nameof(MeritOperandEditorRow.Error), 200, true));
        grid.CellEditEnded += (_, args) =>
        {
            if (args.EditAction == DataGridEditAction.Commit)
            {
                PersistRows();
            }
        };
        grid.SelectionChanged += (_, _) =>
            UpdateParameterHeaders(grid.SelectedItem as MeritOperandEditorRow);
        return grid;
    }

    private DataGridTemplateColumn TypeColumn() => new()
    {
        Header = "类型",
        Width = new DataGridLength(92),
        CellTemplate = new FuncDataTemplate<MeritOperandEditorRow>((row, _) =>
        {
            var picker = new ComboBox
            {
                ItemsSource = _operandCodes,
                Classes = { OperandRowAppearance.TypeEditorClass },
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            picker.Bind(ComboBox.SelectedItemProperty, new Binding(nameof(MeritOperandEditorRow.Type))
            { Mode = BindingMode.OneWay });
            picker.SelectionChanged += (_, _) =>
            {
                if (row is null || picker.SelectedItem is not string type || row.Type == type)
                {
                    return;
                }

                row.Type = type;
                row.Enabled = !row.IsBlank;
                row.ApplyTypeMetadata(_operandTypes.GetValueOrDefault(type));
                UpdateParameterHeaders(row);
                PersistRows();
            };
            return picker;
        })
    };

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
            {
                if (args.FileSwitched) { _clipboard = null; LastResult = null; }
                Refresh();
            }
        });
    }

    private void Refresh()
    {
        if (_disposed || _refreshing)
        {
            return;
        }

        _refreshing = true;
        try
        {
            var selected = _grid.SelectedItems.OfType<MeritOperandEditorRow>().Select(row => row.Index).ToHashSet();
            var data = _optimization.GetMeritFunction();
            _rows.Clear();
            foreach (var operand in data)
            {
                _rows.Add(new MeritOperandEditorRow(
                    operand,
                    _operandTypes.GetValueOrDefault(operand.Type)));
            }

            OperandRowContextMenu.SelectRows(_grid, _rows.Where(row => selected.Contains(row.Index)));
            var activeRows = _rows.Where(row => row.Enabled && !row.IsBlank).ToArray();
            var merit = activeRows
                .Where(row => double.IsFinite(row.Contribution))
                .Sum(row => row.Contribution);
            var errors = activeRows.Count(row => !string.IsNullOrWhiteSpace(row.Error));
            _summary.Text = _rows.Count == 0
                ? "评价函数为空。右键单击表格插入操作数，或使用优化向导。"
                : $"操作数：{activeRows.Length}　评价函数：{NumericDisplayFormatter.Format(merit)}"
                  + (errors > 0 ? $"　错误：{errors}" : string.Empty);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void InsertOperand(int index, CopiedOperands? copy = null)
    {
        if (_disposed || _refreshing || !_grid.CommitEdit(DataGridEditingUnit.Cell, true)
            || !_grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
        var sources = copy?.Rows ?? [new MeritOperandRowDto(index + 1, true, "RSCE",
            0, 1, 0, 0, 0, 0, 0, 0, 1, 0, 0, string.Empty)];
        if (index < _rows.Count)
        {
            int Shift(int number) => number > index && number <= _rows.Count ? number + sources.Length : number;
            foreach (var row in _rows) row.RemapRowReferences(Shift);
            _clipboard?.RemapExternal(Shift);
        }
        var inserted = new List<MeritOperandEditorRow>(sources.Length);
        foreach (var source in sources)
        {
            var position = index + inserted.Count;
            var row = new MeritOperandEditorRow(source with { Index = position + 1 }, _operandTypes.GetValueOrDefault(source.Type));
            if (copy is not null) row.RemapRowReferences(number => copy.Target(number, index));
            _rows.Insert(position, row);
            inserted.Add(row);
        }
        OperandRowContextMenu.SelectRows(_grid, inserted);
        PersistRows();
        // The workspace notification rebuilds the editor rows after persistence.
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && index < _rows.Count && _grid.SelectedItems.Contains(_rows[index]))
                _grid.ScrollIntoView(_rows[index], null);
        });
    }


    private void RemoveOperands(MeritOperandEditorRow[] selected)
    {
        if (_disposed || _refreshing || selected.Length == 0) return;
        var removed = selected.Select(row => row.Index).ToHashSet();
        if (_rows.Any(row => !removed.Contains(row.Index) && row.ReferencedRows().Any(removed.Contains)))
        {
            _operationStatus.MarkFailed(UiLocalization.Text("该操作数正被其他行引用，请先修改引用。"));
            return;
        }

        var nextIndex = removed.Min() - 1;
        var newNumbers = new int[_rows.Count + 1];
        foreach (var operand in selected) _rows.Remove(operand);
        for (var i = 0; i < _rows.Count; i++) newNumbers[_rows[i].Index] = i + 1;
        int Shift(int number) => number > 0 && number < newNumbers.Length ? newNumbers[number] : number;
        foreach (var row in _rows) row.RemapRowReferences(Shift);
        if (_clipboard?.RemapExternal(Shift) == false) _clipboard = null;
        _grid.SelectedIndex = Math.Min(nextIndex, _rows.Count - 1);
        PersistRows();
    }

    private void MoveOperand(int index, int offset)
    {
        var next = index + offset;
        if (index < 0 || index >= _rows.Count || next < 0 || next >= _rows.Count) return;
        int Shift(int number) => number == index + 1 ? next + 1 : number == next + 1 ? index + 1 : number;
        foreach (var row in _rows) row.RemapRowReferences(Shift);
        _clipboard?.RemapExternal(Shift);
        _rows.Move(index, next);
        _grid.SelectedIndex = next;
        PersistRows();
    }

    private void PersistRows()
    {
        if (_refreshing || _disposed)
        {
            return;
        }

        for (var index = 0; index < _rows.Count; index++)
        {
            _rows[index].Index = index + 1;
        }

        _optimization.SetMeritFunction(_rows.Select(row => row.ToDto()).ToArray());
    }


    private static DataGridTextColumn TextColumn(string header, string property, double width, bool readOnly = false) => new()
    {
        Header = header,
        Binding = property == nameof(MeritOperandEditorRow.Error)
            ? UiLocalization.TranslateBinding(new Binding(property))
            : new Binding(property) { Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay },
        Width = new DataGridLength(width),
        IsReadOnly = readOnly
    };

    private static DataGridTemplateColumn ParameterColumn(int parameterIndex)
    {
        var property = $"Parameter{parameterIndex + 1}";
        return new DataGridTemplateColumn
        {
            Header = $"参数 {parameterIndex + 1}",
            Width = new DataGridLength(88),
            CellTemplate = new FuncDataTemplate<MeritOperandEditorRow>((row, _) =>
            {
                var value = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Right
                };
                value.Bind(TextBlock.TextProperty, new Binding(property));
                if (row is not null)
                {
                    ToolTip.SetTip(value, row.ParameterLabel(parameterIndex));
                }

                return value;
            }),
            CellEditingTemplate = new FuncDataTemplate<MeritOperandEditorRow>((row, _) =>
            {
                var editor = new TextBox
                {
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                    IsReadOnly = row is null || !row.IsParameterEditable(parameterIndex)
                };
                editor.Bind(TextBox.TextProperty, new Binding(property) { Mode = BindingMode.TwoWay });
                if (row is not null)
                {
                    ToolTip.SetTip(editor, row.ParameterLabel(parameterIndex));
                }

                return editor;
            })
        };
    }

    private void UpdateParameterHeaders(MeritOperandEditorRow? row)
    {
        for (var index = 0; index < _parameterColumns.Length; index++)
        {
            var label = row?.ParameterLabel(index) ?? $"参数 {index + 1}";
            _parameterColumns[index].Header = string.IsNullOrWhiteSpace(label) ? "—" : UiLocalization.Text(label);
            _parameterColumns[index].IsVisible = row is null ? index < 7
                : !string.IsNullOrWhiteSpace(label) && (row.IsParameterEditable(index)
                    || !label.Equals("Unused", StringComparison.OrdinalIgnoreCase));
        }
    }

}

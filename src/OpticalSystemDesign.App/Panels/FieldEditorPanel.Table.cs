using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.ViewModels;
using OpticalSystemDesign.Application.Formatting;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class FieldEditorPanel
{
    private readonly DataGrid _grid = new()
    {
        Name = "FieldDataGrid", AutoGenerateColumns = false, CanUserReorderColumns = false,
        CanUserResizeColumns = true, CanUserSortColumns = false, SelectionMode = DataGridSelectionMode.Single,
        GridLinesVisibility = DataGridGridLinesVisibility.All, HeadersVisibility = DataGridHeadersVisibility.Column,
        IsReadOnly = false, FrozenColumnCount = 1, BorderThickness = new Thickness(0)
    };

    private sealed record NumericCell(Func<FieldEditorRow, double> Read, Action<FieldEditorRow, double> Set,
        double Minimum, double Maximum);

    private void ConfigureTable()
    {
        _grid.BindThemeResource(DataGrid.BackgroundProperty, ThemeResourceBindings.Surface);
        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "#", Width = new DataGridLength(40), IsReadOnly = true,
            CellTemplate = new FuncDataTemplate<FieldEditorRow>((row, _) => new TextBlock
            {
                Text = (row!.Index + 1).ToString(CultureInfo.InvariantCulture), FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            })
        });
        AddColumn("标注", 100);
        Number("X", 94, r => r.X, (r, v) => r.X = v);
        Number("Y", 94, r => r.Y, (r, v) => r.Y = v);
        Number("权重", 70, r => r.Weight, (r, v) => r.Weight = v, min: 0);
        Number("VDX", 68, r => r.VignetteDecenterX, (r, v) => r.VignetteDecenterX = v, "X 瞳孔偏移");
        Number("VDY", 68, r => r.VignetteDecenterY, (r, v) => r.VignetteDecenterY = v, "Y 瞳孔偏移");
        Number("VCX", 68, r => r.VignetteFactorX, (r, v) => r.VignetteFactorX = v, "X 渐晕", -1, 1);
        Number("VCY", 68, r => r.VignetteFactorY, (r, v) => r.VignetteFactorY = v, "Y 渐晕", -1, 1);
        Number("VAN (°)", 76, r => r.VignetteAngleDegrees, (r, v) => r.VignetteAngleDegrees = v, "瞳孔旋转 (°)");
        _grid.SelectionChanged += (_, _) => { if (!_busy) RefreshSelection(); };
        _grid.PreparingCellForEdit += (_, args) =>
        {
            if (Editor(args.EditingElement) is not { } input) return;
            input.Focus();
            input.SelectAll();
        };
        _grid.CellEditEnding += (_, args) =>
        {
            if (_busy || _disposed || args.EditAction != DataGridEditAction.Commit) return;
            if (args.Row.DataContext is FieldEditorRow row && Editor(args.EditingElement) is { } input)
                args.Cancel = !CommitCell(row, args.Column.Tag as NumericCell, input.Text ?? "");
        };
        _grid.CellEditEnded += (_, args) =>
        {
            if (args.EditAction == DataGridEditAction.Cancel) _error.IsVisible = false;
        };

        static TextBox? Editor(Control control) => control as TextBox ?? control.FindDescendantOfType<TextBox>();
        void Number(string title, int width, Func<FieldEditorRow, double> read, Action<FieldEditorRow, double> set,
            string? hint = null, double min = -1_000_000, double max = 1_000_000) =>
            AddColumn(title, width, new(read, set, min, max), hint);
    }

    private void AddColumn(string title, int width, NumericCell? number = null, string? hint = null)
    {
        object header = title;
        if (hint is not null)
        {
            var caption = new TextBlock { Text = title };
            ToolTip.SetTip(caption, hint);
            header = caption;
        }
        string Raw(FieldEditorRow row) => number is null ? row.Label : number.Read(row).ToString("R", CultureInfo.CurrentCulture);
        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = header, Tag = number, Width = new DataGridLength(1, DataGridLengthUnitType.SizeToHeader),
            MinWidth = width,
            CellTemplate = new FuncDataTemplate<FieldEditorRow>((row, _) =>
            {
                var text = UiLocalization.Preserve(new TextBlock
                {
                    Text = number is null ? row!.Label : NumericDisplayFormatter.Format(number.Read(row!)),
                    TextAlignment = number is null ? TextAlignment.Left : TextAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(8, 0)
                });
                if (number is not null) text.Classes.Add(ProductFonts.NumericClass);
                ToolTip.SetTip(text, Raw(row!));
                return text;
            }),
            CellEditingTemplate = new FuncDataTemplate<FieldEditorRow>((row, _) =>
            {
                var editor = UiLocalization.Preserve(new TextBox
                {
                    Text = Raw(row!), MinWidth = 0, Padding = new Thickness(5, 0),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    TextAlignment = number is null ? TextAlignment.Left : TextAlignment.Right
                });
                if (number is not null) editor.Classes.Add(ProductFonts.NumericClass);
                return editor;
            })
        });
    }

    // Only the edited cell is parsed. Rounded display strings never travel back to the prescription.
    private bool CommitCell(FieldEditorRow row, NumericCell? number, string text)
    {
        if (row.Index >= _rows.Length || !ReferenceEquals(row, _rows[row.Index])) return false;
        var candidate = new FieldEditorRow(row.ToDto());
        if (number is null) candidate.Label = text;
        else
        {
            if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                || !double.IsFinite(value) || value < number.Minimum || value > number.Maximum)
            {
                ShowError(string.Format(UiLocalization.Text("请输入 {0} 到 {1} 之间的数值，或按 Esc 还原。"),
                    number.Minimum, number.Maximum));
                return false;
            }
            number.Set(candidate, value);
        }
        var updated = candidate.ToDto();
        if (updated != row.ToDto() && !Write(() => _prescription.UpdateField(updated, _revision))) return false;
        if (number is null) row.Label = candidate.Label;
        else number.Set(row, number.Read(candidate));
        _error.IsVisible = false;
        _map.InvalidateVisual();
        return true;
    }
}

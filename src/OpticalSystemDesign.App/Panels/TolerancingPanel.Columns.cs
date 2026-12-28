using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class TolerancingPanel
{
    private readonly DataGridTextColumn _firstTerm = OptionalNumber("Zernike 起始项", nameof(ToleranceOperandEditorRow.FirstTerm), 146);
    private readonly DataGridTextColumn _lastTerm = OptionalNumber("Zernike 终止项", nameof(ToleranceOperandEditorRow.LastTerm), 146);
    private readonly DataGridTextColumn _fringeWavelength = OptionalNumber("条纹检测波长 (µm)", nameof(ToleranceOperandEditorRow.FringeWavelength), 192);
    private readonly DataGridTemplateColumn _isoUnit = new()
    {
        Header = "ISO 面形单位",
        Width = Pixels(174),
        MinWidth = 132,
        IsVisible = false,
        CellTemplate = new FuncDataTemplate<ToleranceOperandEditorRow>((row, _) =>
        {
            var picker = Choice<IsoSurfaceFormUnit>(row, nameof(row.IsoUnit), unit => unit switch
            {
                IsoSurfaceFormUnit.Fringes => "双程条纹",
                IsoSurfaceFormUnit.Micrometers => "µm",
                _ => "nm"
            });
            picker.Bind(IsVisibleProperty, new Binding(nameof(row.HasIsoUnit)) { Source = row });
            return picker;
        })
    };

    private static DataGridTextColumn OptionalNumber(string header, string property, int width) =>
        new() { Header = header, Binding = TwoWay(property), Width = Pixels(width), MinWidth = width, IsVisible = false };

    private static ComboBox Choice<T>(ToleranceOperandEditorRow row, string property, Func<T, string> caption)
        where T : struct, Enum
    {
        var picker = new ComboBox
        {
            ItemsSource = Enum.GetValues<T>().Where(v => v is not ToleranceDistribution.UserDefined
                || row.Kind == ToleranceOperandKind.Statistics).ToArray(),
            MinWidth = 0,
            Classes = { OperandRowAppearance.TypeEditorClass },
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        UiLocalization.BindChoices(picker, caption);
        picker.Bind(ComboBox.SelectedItemProperty, new Binding(property) { Source = row, Mode = BindingMode.TwoWay });
        return picker;
    }

    private static DataGridTemplateColumn CreateTypeColumn() => new()
    {
        Header = "类型",
        Width = Pixels(160),
        MinWidth = 142,
        CellTemplate = new FuncDataTemplate<ToleranceOperandEditorRow>((row, _) =>
        {
            var picker = Choice<ToleranceOperandKind>(row, nameof(row.Kind), KindName);
            picker.ItemTemplate = new FuncDataTemplate<ToleranceOperandKind>((kind, _) =>
            {
                var text = UiLocalization.Preserve(new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis });
                UiLocalization.BindLanguage(text, () =>
                    text.Text = $"{ToleranceOperandEditorRow.CodeFor(kind)}  {UiLocalization.Text(KindName(kind))}");
                return text;
            });
            return picker;
        }),
        CellEditingTemplate = new FuncDataTemplate<ToleranceOperandEditorRow>((row, _) =>
        {
            var editor = new TextBox { Classes = { OperandRowAppearance.TypeEditorClass }, Background = Brushes.Transparent };
            editor.Bind(TextBox.TextProperty, new Binding(nameof(row.Code))
            { Source = row, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
            return editor;
        })
    };

    private static DataGridTemplateColumn CreateStatisticsColumn() => new()
    {
        Header = "统计",
        Width = Pixels(144),
        MinWidth = 110,
        CellTemplate = new FuncDataTemplate<ToleranceOperandEditorRow>((row, _) =>
        {
            var cell = new ContentControl
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ContentTemplate = new FuncDataTemplate<(ToleranceOperandKind Kind, string? Label)>((source, _) =>
                {
                    var (kind, label) = source;
                    if (label is not null) return new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                    if (kind.UsesIsoStatistics())
                        return Choice<IsoSurfaceFormStatistics>(row, nameof(row.IsoStatistics), ToleranceOperandEditorRow.IsoStatisticsText);
                    if (kind == ToleranceOperandKind.IsoPower)
                        return new TextBlock { Text = "截断正态", VerticalAlignment = VerticalAlignment.Center };
                    var picker = Choice<ToleranceDistribution>(row, nameof(row.Distribution),
                        value => ToleranceOperandEditorRow.DistributionName(value));
                    if (kind == ToleranceOperandKind.Statistics)
                        ToolTip.SetTip(picker, "自定义分布在备注中填写 .UDD 文件名，正态分布在参数列填写 σ 倍数。");
                    return picker;
                })
            };
            cell.Bind(ContentControl.ContentProperty, new Binding(nameof(row.StatisticsCell)) { Source = row });
            return cell;
        })
    };

    private static DataGridTemplateColumn CreateFreezeColumn() => new()
    {
        Header = "冻结求解",
        Width = Pixels(92),
        CellTemplate = new FuncDataTemplate<ToleranceOperandEditorRow>((row, _) =>
        {
            var check = new CheckBox { HorizontalAlignment = HorizontalAlignment.Center };
            check.Bind(IsVisibleProperty, new Binding(nameof(row.CanFreezeSolve)) { Source = row });
            check.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(row.FreezeSolve)) { Source = row, Mode = BindingMode.TwoWay });
            ToolTip.SetTip(check, "仅在公差试算中冻结该行涉及的曲率或间隔求解，不修改处方。");
            return check;
        })
    };

    private void AddSurfaceFormColumns()
    {
        _operandGrid.Columns.Add(_firstTerm);
        _operandGrid.Columns.Add(_lastTerm);
        _operandGrid.Columns.Add(_isoUnit);
        _operandGrid.Columns.Add(_fringeWavelength);
        _operandGrid.BeginningEdit += (_, args) =>
        {
            if (args.Row.DataContext is not ToleranceOperandEditorRow row) return;
            if (args.Column == _firstTerm || args.Column == _lastTerm)
                args.Cancel = !row.Kind.UsesZernikeTerms();
            else if (args.Column == _fringeWavelength)
                args.Cancel = !ToleranceOperandEditorRow.UsesFringes(row.Kind, row.IsoUnit);
            else if (args.Column is DataGridTextColumn { Binding: Binding binding }
                && binding.Path == nameof(row.Minimum))
                args.Cancel = row.Kind.SurfaceFormModeFor().HasValue;
        };
    }

    private void RefreshSurfaceFormColumns(IEnumerable<ToleranceOperandEditorRow>? added = null)
    {
        // Wizard generation and file loads append one row at a time.
        var rows = added ?? _operands;
        var terms = added is not null && _firstTerm.IsVisible;
        var iso = added is not null && _isoUnit.IsVisible;
        var wavelength = added is not null && _fringeWavelength.IsVisible;
        foreach (var row in rows)
        {
            terms |= row.Kind.UsesZernikeTerms();
            iso |= row.HasIsoUnit;
            wavelength |= row.FringeWavelength.HasValue;
            if (terms && iso && wavelength) break;
        }
        _firstTerm.IsVisible = _lastTerm.IsVisible = terms;
        _isoUnit.IsVisible = iso;
        _fringeWavelength.IsVisible = wavelength;
    }
}

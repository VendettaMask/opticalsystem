using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.App.Panels;

internal sealed partial class ToleranceResultsPanel
{
    private readonly ComboBox _fitOperand = new()
    {
        DisplayMemberBinding = new Binding(nameof(TolerancingSensitivityRowDto.Perturbation)),
        HorizontalAlignment = HorizontalAlignment.Stretch
    };
    private readonly SelectableTextBlock _fitDescription = new() { TextWrapping = TextWrapping.Wrap };
    private readonly DataGrid _fitGrid = Grid(
        Column("扰动 Δ", nameof(FitPoint.Delta), 85, fill: true),
        Column("实算评价值", nameof(FitPoint.Value), 110, fill: true),
        Column("拟合评价值", nameof(FitPoint.Estimate), 110, fill: true),
        Column("实算 − 拟合", nameof(FitPoint.Error), 110, fill: true));

    private Control PolynomialPage()
    {
        Avalonia.Automation.AutomationProperties.SetName(_fitOperand, UiLocalization.Text("公差操作数"));
        _fitGrid.CanUserSortColumns = false;
        _fitOperand.SelectionChanged += (_, _) => ShowFit();
        return Page(new StackPanel { Spacing = 8, Children = { _fitOperand, _fitDescription } }, _fitGrid);
    }

    private void RefreshPolynomial(TolerancingResultDto? result)
    {
        var rows = result?.SensitivityRows.Where(r => r.Polynomial != null).ToArray() ?? [];
        _polynomialTab.IsVisible = rows.Length > 0;
        _fitOperand.ItemsSource = rows;
        _fitOperand.SelectedIndex = rows.Length > 0 ? 0 : -1;
        ShowFit();
    }

    private void ShowFit()
    {
        var fit = (_fitOperand.SelectedItem as TolerancingSensitivityRowDto)?.Polynomial;
        _fitDescription.Text = fit == null ? "" : FitDescription(fit);
        _fitGrid.ItemsSource = fit?.Samples.Select(sample => new FitPoint(
            NumberText(sample.Delta), NumberText(sample.Criterion), NumberText(sample.Fitted),
            NumberText(sample.Criterion - sample.Fitted))).ToArray();
    }

    private static string NumberText(double value) => value.ToString("G12", CultureInfo.InvariantCulture);

    internal static string FitDescription(SensitivityPolynomial fit)
    {
        if (fit.RmsResidual is not { } residual)
            return UiLocalization.Text(fit.Minimum == fit.Maximum
                ? "公差上下限相同，无法拟合。" : "采样值或拟合系数无效，无法拟合。");
        var formula = fit.Terms == 3 ? "P(Δ) = A + BΔ + CΔ²" : "P(Δ) = A + BΔ + CΔ² + DΔ³ + EΔ⁴";
        var coefficients = string.Join(Environment.NewLine, fit.Coefficients
            .Select((value, i) => $"{(char)('A' + i)} = {NumberText(value)}")
            .Chunk(3).Select(line => string.Join("    ", line)));
        return $"{formula}    Δ ∈ [{NumberText(fit.Minimum)}, {NumberText(fit.Maximum)}]    RMS = {NumberText(residual)}" +
            Environment.NewLine + coefficients;
    }

    private sealed record FitPoint(string Delta, string Value, string Estimate, string Error);
}

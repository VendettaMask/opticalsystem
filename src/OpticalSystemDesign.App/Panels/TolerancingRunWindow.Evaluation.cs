using Avalonia.Controls;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class TolerancingRunWindow
{
    private readonly NumericUpDown _rmsRings = Number(3, 1, 20, 1);
    private readonly NumericUpDown _comparisonRings = Number(0, 0, 20, 1);
    private readonly ComboBox _fieldMode = Picker(0, "原始视场", "Y 对称", "XY 对称");
    private readonly CheckBox _rmsFields = Check("逐视场验收（所有视场同时合格）", false);
    private readonly Dictionary<ToleranceFieldMode, IReadOnlyList<FieldRowDto>> _evaluationFields = new();

    private Control EvaluationSection() => Section("公差视场与采样",
        Row("视场分布", _fieldMode), Row("RMS 采样环数", _rmsRings),
        Row("复核环数（0=关闭）", _comparisonRings), _rmsFields,
        Note("每环使用两倍于环数的方位采样。复核使用相同的公差端点，报告两次计算的灵敏度和排名变化。"));

    private void ApplyEvaluation(ToleranceEvaluationSettingsDto? settings)
    {
        settings ??= new();
        _fieldMode.SelectedIndex = (int)settings.Fields;
        _rmsRings.Value = settings.Sampling;
        _comparisonRings.Value = settings.CheckSampling;
        _rmsFields.IsChecked = settings.SeparateFields;
    }

    private void UpdateEvaluationControls()
    {
        var rms = ((ToleranceCriterion)_criterion.SelectedIndex).IsRms();
        ControlAvailability.Set(_comparisonRings, rms && _mode.SelectedIndex != 3, "仅在 RMS 灵敏度分析中复核采样。");
        ControlAvailability.Set(_rmsFields, rms, "仅适用于 RMS 评价。");
        ControlAvailability.Set(_fieldMode, !IsJointScope && _criterion.SelectedIndex != (int)ToleranceCriterion.SystemMerit,
            "多重结构和自定义评价函数使用原始视场。");
    }

    private ToleranceEvaluationSettingsDto? BuildEvaluation()
    {
        var rms = ((ToleranceCriterion)_criterion.SelectedIndex).IsRms();
        var settings = new ToleranceEvaluationSettingsDto(IntValue(_rmsRings, 3),
            EffectiveFieldMode, rms && _rmsFields.IsChecked == true,
            rms && _mode.SelectedIndex != 3 ? IntValue(_comparisonRings, 0) : 0);
        return settings == new ToleranceEvaluationSettingsDto() ? null : settings;
    }

    private ToleranceFieldMode EffectiveFieldMode =>
        IsJointScope || _criterion.SelectedIndex == (int)ToleranceCriterion.SystemMerit
            ? ToleranceFieldMode.UserDefined : (ToleranceFieldMode)_fieldMode.SelectedIndex;
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class TolerancingRunWindow
{
    private readonly ComboBox _mtfMethod = Picker(0, "衍射 MTF（单频）", "几何 MTF（含衍射缩放）");
    private readonly ComboBox _mtfDirection = Picker(3, "T/S 平均", "切向 T", "弧矢 S", "T/S 较小值（两方向均达标）");
    private readonly NumericUpDown _mtfFrequency = Number(50, 0.000001m, 1_000_000, 5);
    private readonly ComboBox _mtfSampling = Picker(0, "1", "2", "3", "4", "5");
    private readonly NumericUpDown _mtfWave = Number(0, 0, 1, 1);
    private readonly CheckBox _separateFields = Check("逐视场验收（所有视场同时合格）", true);
    private readonly TextBlock _acceptanceLabel = new() { Text = "合格上限（0=不计算）", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly StackPanel _fieldLimitRows = new() { Spacing = 8 };
    private readonly StackPanel _compensatorRows = new() { Spacing = 10 };
    private readonly TextBlock _settingsError = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly List<FieldLimitControls> _fieldControls = new();
    private readonly List<CompensatorControls> _compControls = new();
    private IReadOnlyList<SurfaceRowDto> _contextSurfaces = Array.Empty<SurfaceRowDto>();
    private Border? _mtfCard;
    private Border? _fieldCard;
    private Control? _systemMeritNote;

    private void InitializeMtfControls(IReadOnlyList<FieldRowDto>? fields,
        IReadOnlyList<SurfaceRowDto>? surfaces, IReadOnlyList<WavelengthRowDto>? wavelengths)
    {
        _contextSurfaces = surfaces ?? Array.Empty<SurfaceRowDto>();
        _mtfWave.Maximum = wavelengths?.Count ?? 1;
        _evaluationFields[ToleranceFieldMode.UserDefined] = fields ?? [];
        var radius = (fields ?? []).Select(f => double.Hypot(f.X, f.Y)).DefaultIfEmpty().Max();
        foreach (var mode in new[] { ToleranceFieldMode.YSymmetric, ToleranceFieldMode.XYSymmetric })
            _evaluationFields[mode] = ToleranceCriteria.EvaluationFields(mode, radius);
        _fieldMode.SelectionChanged += (_, _) => UpdateMtfControls();
        UpdateFieldRows();
        _separateFields.IsCheckedChanged += (_, _) => UpdateMtfControls();
        _settingsError.Classes.Add("error");
        Avalonia.Automation.AutomationProperties.SetName(_mtfFrequency, "MTF 空间频率");
        Avalonia.Automation.AutomationProperties.SetName(_mtfDirection, "MTF 方向");
    }

    private ToleranceFieldMode? _displayedFieldMode;
    private readonly Dictionary<ToleranceFieldMode, FieldLimitControls[]> _fieldRowsByMode = new();

    private void UpdateFieldRows()
    {
        var mode = EffectiveFieldMode;
        if (_displayedFieldMode == mode || !_evaluationFields.TryGetValue(mode, out var fields)) return;
        if (_displayedFieldMode is { } previous) _fieldRowsByMode[previous] = _fieldControls.ToArray();
        _displayedFieldMode = mode;
        _fieldControls.Clear();
        _fieldLimitRows.Children.Clear();
        if (_fieldRowsByMode.TryGetValue(mode, out var saved))
        {
            _fieldControls.AddRange(saved);
            foreach (var row in saved) _fieldLimitRows.Children.Add(row.Container);
            return;
        }
        foreach (var field in fields)
        {
            var use = Check($"视场 {field.Index + 1}  X={field.X:0.###}  Y={field.Y:0.###}", false);
            var limit = Number(0.2m, 0, 1, 0.01m);
            Avalonia.Automation.AutomationProperties.SetName(limit, $"视场 {field.Index + 1} MTF 下限");
            var container = Row(use, limit);
            _fieldControls.Add(new(field.Index + 1, use, limit, container));
            use.IsCheckedChanged += (_, _) => UpdateMtfControls();
            _fieldLimitRows.Children.Add(container);
        }
    }

    private Control MtfSection() => _mtfCard = Section("指定频率 MTF",
        Row("计算方法", _mtfMethod), Row("方向", _mtfDirection), Row("空间频率 (cycles/mm)", _mtfFrequency),
        Row("瞳孔采样", _mtfSampling), Row("波长编号（0=多波长）", _mtfWave),
        Note("使用正式 MTF 方法评价。FFT 不自动回退为几何方法；计算失败计入不合格。最终评估应提高采样并检查结果是否收敛。"));

    private Control FieldLimitsSection() => _fieldCard = Section("分视场验收",
        _separateFields, Note("勾选某个视场以单独设置下限；未勾选的视场沿用统一下限。反向极限也使用这些单独下限；反向增量按各视场名义值减去允许下降量。"), _fieldLimitRows);

    private Control CompensationTab()
    {
        var add = Button("添加补偿器", "action-add");
        add.Click += (_, _) => AddCompensator(new(
            _contextSurfaces.FirstOrDefault(surface => surface.Number > 0 && surface.Number < _contextSurfaces.Count - 1 && string.IsNullOrEmpty(surface.Material))?.Number ?? 1,
            ToleranceCompensatorKind.Thickness, -0.1, 0.1));
        return Page(Section("补偿方式", Row("方法", _compensation), Row("每阶段循环数", _cycles)),
            StageObjectivesSection(),
            Section("附加可调量", Note("公差表中的 COMP 仍参与补偿。可增加空气间隔、单面或镜组 X/Y 偏心与倾斜。偏差相对名义值，范围必须包含 0。"),
                add, _compensatorRows),
            Note("按阶段编号依次调整。同阶段变量一起优化，完成后锁定。启用多阶段时，公差表 COMP 最后执行。"),
            Note("全部视场共用补偿量。镜组各面一起移动，倾斜支点以首面坐标输入。"));
    }

    private void AddCompensator(ToleranceCompensatorDto definition)
    {
        var surface = Number(definition.SurfaceNumber, 1, Math.Max(1, _contextSurfaces.Count - 2), 1);
        var lastPhysicalSurface = Math.Max(1, _contextSurfaces.Count - 2);
        var end = Number(definition.EndSurfaceNumber > 0 ? definition.EndSurfaceNumber
            : Math.Min(definition.SurfaceNumber + 1, lastPhysicalSurface), 1, lastPhysicalSurface, 1);
        var kind = Picker((int)definition.Kind, "空气间隔 (mm)", "X 偏心 (mm)", "Y 偏心 (mm)", "X 倾斜 (°)", "Y 倾斜 (°)",
            "镜组 X 偏心 (mm)", "镜组 Y 偏心 (mm)", "镜组 X 倾斜 (°)", "镜组 Y 倾斜 (°)",
            "曲率 (1/mm)", "圆锥系数", "非球面参数");
        var parameter = Number(Math.Max(1, definition.ParameterIndex), 1, 1000, 1);
        var parameterRow = Row("参数编号", parameter);
        var minimum = Number(ToDecimal(definition.Minimum), -1_000_000, 0, 0.01m);
        var maximum = Number(ToDecimal(definition.Maximum), 0, 1_000_000, 0.01m);
        var stage = Number(definition.Stage, 1, 8, 1);
        var configuration = Number(definition.Configuration, 0, Math.Max(1, _configurationControls.Count), 1);
        var configurationRow = Row("补偿配置（0=共用）", configuration);
        configurationRow.IsVisible = IsJointScope;
        Avalonia.Automation.AutomationProperties.SetName(stage, "补偿阶段");
        var remove = Button("删除", "action-delete");
        var endRow = Row("镜组终止面", end);
        var pivotX = Number(ToDecimal(definition.Pivot?.X ?? 0), -1_000_000, 1_000_000, 0.1m);
        var pivotY = Number(ToDecimal(definition.Pivot?.Y ?? 0), -1_000_000, 1_000_000, 0.1m);
        var pivotZ = Number(ToDecimal(definition.Pivot?.Z ?? 0), -1_000_000, 1_000_000, 0.1m);
        var pivotRows = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Row("支点 X (mm)", pivotX), Row("支点 Y (mm)", pivotY), Row("支点 Z (mm)", pivotZ),
                Note("同一镜组共用一个支点。全部为 0 时沿用该组已设置的支点，未设置时使用首面顶点。")
            }
        };
        void UpdateGroupFields()
        {
            var selectedKind = (ToleranceCompensatorKind)kind.SelectedIndex;
            endRow.IsVisible = selectedKind.IsElement();
            parameterRow.IsVisible = selectedKind == ToleranceCompensatorKind.Parameter;
            pivotRows.IsVisible = selectedKind.IsElementTilt();
        }
        kind.SelectionChanged += (_, _) => UpdateGroupFields();
        UpdateGroupFields();
        Avalonia.Automation.AutomationProperties.SetName(end, "镜组终止面");
        Avalonia.Automation.AutomationProperties.SetName(pivotX, "支点 X (mm)");
        Avalonia.Automation.AutomationProperties.SetName(pivotY, "支点 Y (mm)");
        Avalonia.Automation.AutomationProperties.SetName(pivotZ, "支点 Z (mm)");
        var card = Section("附加补偿器", Row("可调量", kind), Row("表面编号", surface), endRow, parameterRow,
            Row("最小偏差", minimum), Row("最大偏差", maximum), Row("补偿阶段", stage), configurationRow, pivotRows, remove);
        var controls = new CompensatorControls(surface, end, kind, minimum, maximum, pivotX, pivotY, pivotZ, stage, configuration, configurationRow, parameter);
        _compControls.Add(controls); _compensatorRows.Children.Add(card);
        remove.Click += (_, _) => { _compControls.Remove(controls); _compensatorRows.Children.Remove(card); };
    }

    private void ApplyMtfSettings(ToleranceMtfSettingsDto? settings, IReadOnlyList<ToleranceCompensatorDto>? compensators)
    {
        settings ??= new();
        _mtfMethod.SelectedIndex = (int)settings.Method;
        _mtfDirection.SelectedIndex = (int)settings.Direction;
        _mtfFrequency.Value = ToDecimal(settings.Frequency);
        _mtfSampling.SelectedIndex = settings.Sampling - 1;
        _mtfWave.Value = settings.Wave;
        _separateFields.IsChecked = settings.SeparateFields;
        foreach (var field in _fieldControls)
        {
            var limit = settings.FieldLimits?.FirstOrDefault(item => item.FieldNumber == field.Number);
            field.Use.IsChecked = limit is not null;
            field.Limit.Value = ToDecimal(limit?.Minimum ?? 0.2);
        }
        _compControls.Clear(); _compensatorRows.Children.Clear();
        foreach (var compensator in compensators ?? Array.Empty<ToleranceCompensatorDto>()) AddCompensator(compensator);
    }

    private ToleranceMtfSettingsDto BuildMtfSettings() => new(DoubleValue(_mtfFrequency, 50), _mtfSampling.SelectedIndex + 1,
        IntValue(_mtfWave, 0), (ToleranceMtfMethod)_mtfMethod.SelectedIndex, (ToleranceMtfDirection)_mtfDirection.SelectedIndex,
        _separateFields.IsChecked == true, _separateFields.IsChecked == true
            ? _fieldControls.Where(field => field.Use.IsChecked == true).Select(field => new ToleranceFieldLimitDto(field.Number, DoubleValue(field.Limit, 0.2))).ToArray()
            : Array.Empty<ToleranceFieldLimitDto>());
    private IReadOnlyList<ToleranceCompensatorDto> BuildAdditionalCompensators() => _compControls
        .Where(row => IsJointScope || IntValue(row.Configuration, 0) == 0).Select(row =>
    {
        var kind = (ToleranceCompensatorKind)row.Kind.SelectedIndex;
        var pivot = new TolerancePivotDto(DoubleValue(row.PivotX, 0), DoubleValue(row.PivotY, 0), DoubleValue(row.PivotZ, 0));
        return new ToleranceCompensatorDto(IntValue(row.Surface, 1), kind,
            DoubleValue(row.Minimum, 0), DoubleValue(row.Maximum, 0), kind.IsElement() ? IntValue(row.EndSurface, -1) : -1,
            kind.IsElementTilt() && (pivot.X != 0 || pivot.Y != 0 || pivot.Z != 0) ? pivot : null,
            IntValue(row.Stage, 1), IntValue(row.Configuration, 0),
                kind == ToleranceCompensatorKind.Parameter ? IntValue(row.Parameter, 1) : 0);
    }).ToArray();

    private void UpdateMtfControls()
    {
        UpdateEvaluationControls();
        UpdateFieldRows();
        var mtf = _criterion.SelectedIndex == (int)ToleranceCriterion.Mtf;
        if (_mtfCard is not null) _mtfCard.IsVisible = mtf;
        if (_fieldCard is not null) _fieldCard.IsVisible = mtf;
        if (_systemMeritNote is not null)
            _systemMeritNote.IsVisible = _criterion.SelectedIndex == (int)ToleranceCriterion.SystemMerit;
        var unit = ((ToleranceCriterion)_criterion.SelectedIndex).Unit();
        _acceptanceLabel.Text = mtf ? "MTF 合格下限（0=不计算）" : "合格上限（0=不计算）" + (unit.Length > 0 ? $" ({unit})" : "");
        _yieldLimit.Maximum = mtf ? 1 : 1_000_000;
        foreach (var field in _fieldControls)
        {
            ControlAvailability.Set(field.Use, mtf && _separateFields.IsChecked == true, "启用逐视场 MTF 验收后可设置单独下限。");
            ControlAvailability.Set(field.Limit, mtf && _separateFields.IsChecked == true && field.Use.IsChecked == true, "勾选此视场后可设置单独下限；否则沿用统一下限。");
        }
    }

    private void ShowSettingsError(string message)
    {
        _settingsError.Text = message;
        _settingsError.IsVisible = message.Length > 0;
    }

    private void SubmitOptions(bool applyOnly = false)
    {
        TolerancingRunOptions options;
        try { options = BuildOptions(); }
        catch (ArgumentException error) { ShowSettingsError(error.Message); return; }
        if (options.AdditionalCompensators?.Any(row => row.Minimum >= row.Maximum) == true)
        { ShowSettingsError("补偿器范围必须包含 0，且最小偏差小于最大偏差。"); return; }
        if (options.AdditionalCompensators?.Any(row => row.Kind.IsElement() && row.EndSurfaceNumber <= row.SurfaceNumber) == true)
        { ShowSettingsError("镜组终止面必须在起始面之后。"); return; }
        if (options.Evaluation is { CheckSampling: > 0 } check && check.CheckSampling <= check.Sampling)
        { ShowSettingsError("复核环数应大于主采样环数。"); return; }
        ApplyOnly = applyOnly;
        Close(options);
    }

    private sealed record FieldLimitControls(int Number, CheckBox Use, NumericUpDown Limit, Control Container);
    private sealed record CompensatorControls(NumericUpDown Surface, NumericUpDown EndSurface, ComboBox Kind,
        NumericUpDown Minimum, NumericUpDown Maximum, NumericUpDown PivotX, NumericUpDown PivotY, NumericUpDown PivotZ, NumericUpDown Stage, NumericUpDown Configuration, Control ConfigurationRow, NumericUpDown Parameter);
}
